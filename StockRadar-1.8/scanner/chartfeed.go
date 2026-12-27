package main

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"math"
	"strconv"
	"strings"
	"time"
)

// Time is a trading date or a bar's scheduled end in Beijing time. A final
// live candle may still be changing. Volume is in shares, not lots.
type Candle struct {
	Time                           string
	Open, High, Low, Close, Volume float64
}

func validCandlePeriod(period string) bool {
	switch period {
	case "1", "5", "15", "30", "60", "day":
		return true
	}
	return false
}

// Select one complete series. Providers can differ on opening auctions,
// empty intervals and volume rounding, so never splice rows across feeds.
func fetchCandles(ctx context.Context, code, period string) ([]Candle, string, error) {
	return fetchChosenCandles(ctx, code, period, "")
}

func fetchChosenCandles(ctx context.Context, code, period, choice string) ([]Candle, string, error) {
	if !isMarketSymbol(code) || !validCandlePeriod(period) {
		return nil, "", fmt.Errorf("股票代码或 K 线周期无效")
	}
	if period != "day" {
		return preferredCandles(ctx, code, period, choice)
	}
	// Leave time in the existing nine-second chart deadline for an independent
	// daily provider. This request is only made when the user opens a chart.
	first, cancel := context.WithTimeout(ctx, 6*time.Second)
	bars, source, err := preferredCandles(first, code, period, choice)
	cancel()
	if err == nil || ctx.Err() != nil {
		return bars, source, err
	}
	bars, err = eastmoneyDailyChart(ctx, code)
	if err != nil {
		return nil, "", fmt.Errorf("前复权日线暂时不可用。%w", err)
	}
	return bars, "东方财富 · 前复权 · 手数折股", nil
}

func preferredCandles(ctx context.Context, code, period, choice string) ([]Candle, string, error) {
	depth := strconv.Itoa(historyDepth)
	if strings.HasPrefix(code, "bj") {
		return secondaryCandles(ctx, code, period, depth)
	}
	secondaryFirst := period == "day" && choice == "同花顺" || period != "day" && choice == "新浪"
	if secondaryFirst {
		first, cancel := context.WithTimeout(ctx, 4*time.Second)
		bars, source, err := secondaryCandles(first, code, period, depth)
		cancel()
		if err == nil {
			return bars, source, nil
		}
		if ctx.Err() != nil {
			return nil, "", ctx.Err()
		}
	}
	{
		url := "https://ifzq.gtimg.cn/appstock/app/kline/mkline?param=" + code + ",m" + period + ",," + depth
		source := "腾讯 · 不复权"
		if period == "day" {
			url = "https://ifzq.gtimg.cn/appstock/app/fqkline/get?param=" + code + ",day,,," + depth + ",qfq"
			source = "腾讯 · 前复权"
		}
		first, cancel := context.WithTimeout(ctx, 4*time.Second)
		b, err := fetch(first, url, "https://gu.qq.com/")
		cancel()
		if err == nil {
			var bars []Candle
			if bars, err = parseTencentCandles(b, code, period); err == nil {
				return bars, source, nil
			}
		}
		if secondaryFirst {
			return nil, "", err
		}
		if ctx.Err() != nil {
			return nil, "", ctx.Err()
		}
	}
	return secondaryCandles(ctx, code, period, depth)
}

func secondaryCandles(ctx context.Context, code, period, depth string) ([]Candle, string, error) {
	if period == "day" {
		b, err := fetch(ctx, "https://d.10jqka.com.cn/v6/line/hs_"+code[2:]+"/01/last.js", "https://stockpage.10jqka.com.cn/")
		if err != nil {
			return nil, "", fmt.Errorf("同花顺日 K 线请求失败：%w", err)
		}
		bars, err := parseTHSCandles(b, code)
		return bars, "同花顺 · 前复权", err
	}
	url := "https://quotes.sina.cn/cn/api/json_v2.php/CN_MarketDataService.getKLineData?symbol=" + code + "&scale=" + period + "&ma=no&datalen=" + depth
	b, err := fetch(ctx, url, sinaRef)
	if err != nil {
		return nil, "", fmt.Errorf("新浪分钟 K 线请求失败：%w", err)
	}
	bars, err := parseSinaCandles(b, period)
	return bars, "新浪 · 不复权", err
}

func candleNumber(v string) float64 {
	x, err := strconv.ParseFloat(strings.Trim(v, `"`), 64)
	if err != nil {
		return math.NaN() // rejected by the OHLCV range checks below
	}
	return x
}

func parseTencentCandles(b []byte, code, period string) ([]Candle, error) {
	var reply struct {
		Code *int
		Data map[string]map[string]json.RawMessage
	}
	if json.Unmarshal(b, &reply) != nil || reply.Code == nil || *reply.Code != 0 || reply.Data[code] == nil {
		return nil, fmt.Errorf("腾讯 K 线响应与标的不匹配")
	}
	entry := reply.Data[code]
	if qt := entry["qt"]; qt != nil {
		var quote map[string][]json.RawMessage
		var num string
		if json.Unmarshal(qt, &quote) != nil || len(quote[code]) < 3 || json.Unmarshal(quote[code][2], &num) != nil || num != code[2:] {
			return nil, fmt.Errorf("腾讯 K 线证券代码不符")
		}
	}
	key, layout := "m"+period, "200601021504"
	if period == "day" {
		key, layout = "qfqday", "2006-01-02"
		if entry[key] == nil {
			key = "day" // no adjustment in this range
		}
	}
	var rows [][]json.RawMessage
	if json.Unmarshal(entry[key], &rows) != nil {
		return nil, fmt.Errorf("腾讯 K 线周期缺失")
	}
	// Tencent uses shares for STAR Market, lots elsewhere, including for
	// minute bars. Historical lot counts can have two decimal places.
	mult := 100.0
	if strings.HasPrefix(code, "sh688") {
		mult = 1
	}
	bars := make([]Candle, 0, len(rows))
	for _, row := range rows {
		var stamp string
		if len(row) < 6 || json.Unmarshal(row[0], &stamp) != nil ||
			key == "day" && len(row) > 6 && bytes.Contains(row[6], []byte(`"cqr"`)) {
			return nil, fmt.Errorf("腾讯 K 线字段或复权信息异常")
		}
		volume := candleNumber(string(row[5]))
		if volume < 0 {
			return nil, fmt.Errorf("腾讯 K 线成交量为负")
		}
		// Tencent uses O,C,H,L.
		bars = append(bars, Candle{Time: stamp,
			Open: candleNumber(string(row[1])), High: candleNumber(string(row[3])),
			Low: candleNumber(string(row[4])), Close: candleNumber(string(row[2])),
			Volume: math.Round(mult * volume)})
	}
	return checkCandles(bars, period, layout)
}

func parseSinaCandles(b []byte, period string) ([]Candle, error) {
	var rows []struct {
		Day                            string
		Open, High, Low, Close, Volume json.Number
	}
	if json.Unmarshal(b, &rows) != nil {
		return nil, fmt.Errorf("新浪分钟 K 线格式异常")
	}
	bars := make([]Candle, 0, len(rows))
	for _, r := range rows {
		bars = append(bars, Candle{Time: r.Day,
			Open: candleNumber(r.Open.String()), High: candleNumber(r.High.String()),
			Low: candleNumber(r.Low.String()), Close: candleNumber(r.Close.String()),
			Volume: candleNumber(r.Volume.String())})
	}
	return checkCandles(bars, period, "2006-01-02 15:04:05")
}

// Both the full history and the recent OHLC feed may identify the board
// instead of its exchange. The Beijing feed often omits marketType.
func matchesTHSMarket(code, market string) bool {
	return isMarketSymbol(code) && (market == "" || market == "HS_stock_"+code[:2] ||
		market == "HS_stock_kcb" && strings.HasPrefix(code, "sh688") ||
		market == "HS_stock_gem" && strings.HasPrefix(code, "sz30"))
}

func parseTHSCandles(b []byte, code string) ([]Candle, error) {
	// Parse the named JSONP callback as data only.
	prefix := "quotebridge_v6_line_hs_" + code[2:] + "_01_last("
	b = bytes.TrimSpace(bytes.TrimSuffix(bytes.TrimSpace(b), []byte(";")))
	var reply struct{ Name, MarketType, Data string }
	if !bytes.HasPrefix(b, []byte(prefix)) || b[len(b)-1] != ')' ||
		json.Unmarshal(b[len(prefix):len(b)-1], &reply) != nil || strings.TrimSpace(reply.Name) == "" ||
		!matchesTHSMarket(code, reply.MarketType) {
		return nil, fmt.Errorf("同花顺日 K 线响应异常")
	}
	var bars []Candle
	for _, s := range strings.Split(strings.TrimSuffix(reply.Data, ";"), ";") {
		r := strings.SplitN(s, ",", 7)
		if len(r) < 6 {
			return nil, fmt.Errorf("同花顺日 K 线字段不足")
		}
		bars = append(bars, Candle{Time: r[0], Open: candleNumber(r[1]), High: candleNumber(r[2]),
			Low: candleNumber(r[3]), Close: candleNumber(r[4]), Volume: candleNumber(r[5])})
	}
	return checkCandles(bars, "day", "20060102")
}

func checkCandles(bars []Candle, period, layout string) ([]Candle, error) {
	if len(bars) == 0 || !validCandlePeriod(period) {
		return nil, fmt.Errorf("暂无该周期的 K 线")
	}
	now := time.Now().In(cst)
	step, _ := strconv.Atoi(period)
	var prev time.Time
	for i := range bars {
		c := &bars[i]
		t, err := time.ParseInLocation(layout, c.Time, cst)
		if err != nil || !t.After(prev) || t.Year() < 1990 || t.After(now.Add(time.Duration(step)*time.Minute)) ||
			t.Weekday() == time.Saturday || t.Weekday() == time.Sunday || t.Second() != 0 {
			return nil, fmt.Errorf("K 线时间异常或顺序错误")
		}
		prev = t
		if step > 0 {
			m := t.Hour()*60 + t.Minute()
			// Some 1-minute feeds include a separate 09:30 auction bar.
			if !(m == 570 && step == 1 || m > 570 && m <= 690 && (m-570)%step == 0 ||
				m > 780 && m <= 900 && (m-780)%step == 0) {
				return nil, fmt.Errorf("K 线时间与周期不符")
			}
			c.Time = t.Format("2006-01-02 15:04")
		} else {
			c.Time = t.Format("2006-01-02")
		}
		if !(c.Low > 0 && c.Low <= min(c.Open, c.Close) && max(c.Open, c.Close) <= c.High &&
			c.High <= 1e7 && c.Volume >= 0 && c.Volume <= 1e13) {
			return nil, fmt.Errorf("K 线价格区间或成交量异常")
		}
	}
	if len(bars) > historyDepth {
		bars = bars[len(bars)-historyDepth:]
	}
	return bars, nil
}
