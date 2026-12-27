package main

import (
	"context"
	"encoding/json"
	"fmt"
	"math"
	"strconv"
	"strings"
)

// This third source is for a single chart selected by the user. It never
// starts a market-wide download or changes the inputs of any alert rules.
func eastmoneyDailyChart(ctx context.Context, code string) ([]Candle, error) {
	if !isMarketSymbol(code) {
		return nil, fmt.Errorf("无效的日线证券代码")
	}
	market := "0."
	if strings.HasPrefix(code, "sh") {
		market = "1."
	}
	const base = "https://push2his.eastmoney.com/api/qt/stock/kline/get?secid="
	const fields = "&end=20500101&fields1=f1,f2,f3,f4,f5,f6&fields2=f51,f52,f53,f54,f55,f56,f57,f58,f59,f60,f61"
	query := market + code[2:] + "&klt=101&fqt=1&lmt=" + strconv.Itoa(historyDepth) + fields
	body, err := fetch(ctx, base+query, "https://quote.eastmoney.com/")
	if err != nil {
		return nil, fmt.Errorf("东方财富日 K 线请求失败：%s", shortErr(err))
	}
	return parseEastmoneyDaily(body, code)
}

func parseEastmoneyDaily(body []byte, code string) ([]Candle, error) {
	var reply struct {
		RC   *int
		Data struct {
			Code, Name string
			Market     *int
			Klines     []string
		}
	}
	if !isMarketSymbol(code) || len(body) > 512<<10 || json.Unmarshal(body, &reply) != nil ||
		reply.RC == nil || *reply.RC != 0 || reply.Data.Code != code[2:] ||
		strings.TrimSpace(reply.Data.Name) == "" || reply.Data.Market == nil ||
		len(reply.Data.Klines) == 0 || len(reply.Data.Klines) > historyDepth {
		return nil, fmt.Errorf("东方财富日 K 线缺失或标的不符")
	}
	want := 0 // Shenzhen and Beijing
	if strings.HasPrefix(code, "sh") {
		want = 1
	}
	if *reply.Data.Market != want {
		return nil, fmt.Errorf("东方财富日 K 线市场不符")
	}
	bars := make([]Candle, 0, len(reply.Data.Klines))
	for _, line := range reply.Data.Klines {
		fields := strings.Split(line, ",")
		if len(fields) != 11 {
			return nil, fmt.Errorf("东方财富日 K 线字段不全")
		}
		// f52–f56 are O,C,H,L and lots, including STAR and Beijing.
		// Converting rounded lots back to shares is an approximation.
		var v [5]float64
		for i, s := range fields[1:6] {
			n, err := strconv.ParseFloat(s, 64)
			if err != nil || n < 0 || math.IsInf(n, 0) || math.IsNaN(n) {
				return nil, fmt.Errorf("东方财富日 K 线数值异常")
			}
			v[i] = n
		}
		bars = append(bars, Candle{Time: fields[0], Open: v[0], Close: v[1], High: v[2], Low: v[3], Volume: math.Round(v[4] * 100)})
	}
	return checkCandles(bars, "day", "2006-01-02")
}
