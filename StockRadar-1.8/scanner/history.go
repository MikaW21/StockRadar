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

// Bar holds forward-adjusted daily prices and the traded share count.
// The newest bar may still be forming. The scanner excludes today's date from
// the historical part of each average and validates yesterday's reference price.
type Bar struct {
	Date              string
	Close             float64
	High, Low, Volume float64
}

const historyDepth = 260

func historySource(code string, backup bool) string {
	if strings.HasPrefix(code, "bj") {
		if backup {
			return "无备用日线"
		}
		return "同花顺"
	}
	if backup {
		return "同花顺"
	}
	return "腾讯"
}

func getHistory(ctx context.Context, code string, backup bool) ([]Bar, error) {
	if len(code) != 8 || (code[:2] != "sh" && code[:2] != "sz" && code[:2] != "bj") || strings.Trim(code[2:], "0123456789") != "" {
		return nil, fmt.Errorf("无效证券代码")
	}
	src := historySource(code, backup)
	var bars []Bar
	var err error
	switch src {
	case "腾讯":
		// The qfq endpoint returns 'day' for listings with no adjustment in
		// range. Do not use it for Beijing, where it may return only one day.
		url := "https://ifzq.gtimg.cn/appstock/app/fqkline/get?param=" + code + ",day,,," + strconv.Itoa(historyDepth) + ",qfq"
		var b []byte
		b, err = fetch(ctx, url, "https://gu.qq.com/")
		if err == nil {
			bars, err = parseTencentDay(code, b)
		}
	case "同花顺":
		url := "https://d.10jqka.com.cn/v6/line/hs_" + code[2:] + "/01/all.js"
		var b []byte
		b, err = fetch(ctx, url, "https://stockpage.10jqka.com.cn/")
		if err == nil {
			bars, err = parseTHSDay(code, b)
		}
	default:
		return nil, fmt.Errorf("北交所暂无独立备用前复权日线")
	}
	if err != nil {
		return nil, fmt.Errorf("%s %s 日线异常: %w", src, code, err)
	}
	return bars, nil
}

func checkDayBars(rows []Bar) ([]Bar, error) {
	if len(rows) == 0 {
		return nil, fmt.Errorf("无可用日线")
	}
	today := time.Now().In(cst).Format("2006-01-02")
	prev := ""
	for _, b := range rows {
		t, err := time.Parse("2006-01-02", b.Date)
		if err != nil || b.Date > today || b.Date < "1990-01-01" || b.Date <= prev || t.Weekday() == time.Sunday || t.Weekday() == time.Saturday {
			return nil, fmt.Errorf("日线日期无效、重复或乱序")
		}
		if b.Close <= 0 || b.Close > 1e7 || math.IsNaN(b.Close) || math.IsInf(b.Close, 0) {
			return nil, fmt.Errorf("无效收盘价")
		}
		// Close-only rows from 1.0–2.1 remain usable for moving averages.
		if (b.High != 0 || b.Low != 0 || b.Volume != 0) && !(b.High >= b.Close && b.High <= 1e7 && b.Low > 0 && b.Low <= b.Close && b.Volume >= 0 && b.Volume <= 1e13) {
			return nil, fmt.Errorf("日线高低价或成交量无效")
		}
		prev = b.Date
	}
	return rows, nil
}

// Some Tencent rows carry a trailing object describing a corporate action.
// Decode only the relevant scalar fields, never concatenate raw + qfq rows.
func parseTencentDay(code string, b []byte) ([]Bar, error) {
	var reply struct {
		Code *int
		Data map[string]struct {
			QfqDay [][]json.RawMessage
			Day    [][]json.RawMessage
			Qt     map[string][]json.RawMessage
		}
	}
	if json.Unmarshal(b, &reply) != nil || reply.Code == nil || *reply.Code != 0 {
		return nil, fmt.Errorf("无效日线响应")
	}
	item, ok := reply.Data[code]
	if !ok || len(code) != 8 || strings.HasPrefix(code, "bj") {
		return nil, fmt.Errorf("证券不匹配")
	}
	if len(item.Qt) > 0 {
		qt := item.Qt[code]
		var name, num string
		if len(qt) < 3 || json.Unmarshal(qt[1], &name) != nil || strings.TrimSpace(name) == "" || json.Unmarshal(qt[2], &num) != nil || num != code[2:] {
			return nil, fmt.Errorf("日线标的不符")
		}
	}
	rows := item.QfqDay
	if rows == nil {
		rows = item.Day
	}
	if len(rows) > historyDepth {
		rows = rows[len(rows)-historyDepth:]
	}
	bars := make([]Bar, 0, len(rows))
	for _, row := range rows {
		var d string
		if len(row) < 6 || json.Unmarshal(row[0], &d) != nil {
			return nil, fmt.Errorf("日线字段缺失")
		}
		if item.QfqDay == nil && len(row) > 6 && bytes.Contains(row[6], []byte(`"cqr"`)) {
			return nil, fmt.Errorf("无法确认复权信息")
		}
		var prices [4]float64
		for i, v := range row[1:5] {
			x, err := strconv.ParseFloat(strings.Trim(string(v), `"`), 64)
			if err != nil || math.IsNaN(x) || math.IsInf(x, 0) || x <= 0 || x > 1e7 {
				return nil, fmt.Errorf("日线价格无法解析")
			}
			prices[i] = x
		}
		open, close, high, low := prices[0], prices[1], prices[2], prices[3]
		if low > min(open, close) || high < max(open, close) {
			return nil, fmt.Errorf("日线价格区间错误")
		}
		volume := candleNumber(string(row[5]))
		if !strings.HasPrefix(code, "sh688") {
			volume *= 100
		}
		bars = append(bars, Bar{Date: d, Close: close, High: high, Low: low, Volume: math.Round(volume)})
	}
	return checkDayBars(bars)
}

// THS 01 = 前复权. all.js is JSON wrapped with a symbol-specific callback.
// Decode as data only, never execute the returned JavaScript. Each daily price
// group holds [low, open-low, high-low, close-low] in priceFactor units.
// sortYear supplies each year's day count, so the four-digit MMDD dates never
// need to be guessed from the PC clock (important around New Year/halts).
func parseTHSDay(code string, b []byte) ([]Bar, error) {
	if len(code) != 8 {
		return nil, fmt.Errorf("证券代码无效")
	}
	prefix := "quotebridge_v6_line_hs_" + code[2:] + "_01_all("
	b = bytes.TrimSpace(bytes.TrimSuffix(bytes.TrimSpace(b), []byte(";")))
	if !bytes.HasPrefix(b, []byte(prefix)) || b[len(b)-1] != ')' {
		return nil, fmt.Errorf("证券代码或复权类型不匹配")
	}
	var obj struct {
		Name, MarketType, Price, Dates, Volumn string
		SortYear                               [][]int
		Total                                  json.Number
		PriceFactor                            json.Number
	}
	if json.Unmarshal(b[len(prefix):len(b)-1], &obj) != nil || strings.TrimSpace(obj.Name) == "" {
		return nil, fmt.Errorf("日线响应格式错误")
	}
	if !matchesTHSMarket(code, obj.MarketType) {
		return nil, fmt.Errorf("证券市场不匹配")
	}
	total, e := obj.Total.Int64()
	if e != nil || total < 1 || total > 30000 {
		return nil, fmt.Errorf("日线数量异常")
	}
	factor, e := obj.PriceFactor.Int64()
	if e != nil || factor <= 0 || factor > 1000000 {
		return nil, fmt.Errorf("日线价格倍率异常")
	}
	dates := strings.Split(obj.Dates, ",")
	prices := strings.Split(obj.Price, ",")
	volumes := strings.Split(obj.Volumn, ",")
	if obj.Volumn != "" && len(volumes) != len(dates) {
		return nil, fmt.Errorf("日线成交量与价格数量不符")
	}
	if len(dates) != int(total) || len(prices) != len(dates)*4 {
		return nil, fmt.Errorf("日线数据不完整")
	}
	bars := make([]Bar, 0, historyDepth)
	idx, lastYear := 0, 0
	for _, yc := range obj.SortYear {
		if len(yc) != 2 || yc[0] < 1990 || yc[0] > 9999 || yc[0] <= lastYear || yc[1] < 0 || yc[1] > 366 || idx+yc[1] > len(dates) {
			return nil, fmt.Errorf("日线年份索引错误")
		}
		lastYear = yc[0]
		year := strconv.Itoa(lastYear)
		end := idx + yc[1]
		// Older forward-adjusted closes can go negative after decades of
		// distributions. They are outside the requested window.
		if idx < len(dates)-historyDepth {
			idx = min(end, len(dates)-historyDepth)
		}
		for ; idx < end; idx++ {
			d := dates[idx]
			if len(d) != 4 {
				return nil, fmt.Errorf("日线日期缺失")
			}
			var px [4]int64
			for k := range px {
				v, err := strconv.ParseInt(prices[4*idx+k], 10, 32)
				if err != nil {
					return nil, fmt.Errorf("价格字段错误")
				}
				px[k] = v
			}
			if px[1] < 0 || px[3] < 0 || px[1] > px[2] || px[3] > px[2] {
				return nil, fmt.Errorf("日线价格区间错误")
			}
			var volume float64
			if obj.Volumn != "" {
				volume = candleNumber(volumes[idx])
			}
			bars = append(bars, Bar{Date: year + "-" + d[:2] + "-" + d[2:], Close: float64(px[0]+px[3]) / float64(factor),
				High: float64(px[0]+px[2]) / float64(factor), Low: float64(px[0]) / float64(factor), Volume: volume})
		}
	}
	if idx != len(dates) {
		return nil, fmt.Errorf("日线索引不完整")
	}
	return checkDayBars(bars)
}
