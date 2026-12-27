package main

import (
	"bytes"
	"context"
	_ "embed"
	"encoding/json"
	"fmt"
	"math"
	"strconv"
	"strings"
	"sync"
	"time"
	"unicode"
	"unicode/utf8"
)

// The snapshot contains stock identifiers and names only. Never use it as
// price data. The caller retains the latest complete roster if refresh fails.
//
//go:embed market_seed.tsv
var marketSeed string

const (
	sinaRef    = "https://finance.sina.com.cn/"
	sinaRoster = "https://vip.stock.finance.sina.com.cn/quotes_service/api/json_v2.php/Market_Center."
)

func isMarketSymbol(s string) bool {
	if len(s) != 8 {
		return false
	}
	for i := 2; i < 8; i++ {
		if s[i] < '0' || s[i] > '9' {
			return false
		}
	}
	return s[:4] == "sh60" || s[:5] == "sh688" || s[:4] == "sz00" || s[:4] == "sz30" || s[:5] == "bj920"
}

func marketName(s string) string {
	s = strings.Map(func(c rune) rune {
		if unicode.IsSpace(c) || unicode.IsControl(c) {
			return -1
		}
		if c >= 'Ａ' && c <= 'Ｚ' {
			return c - 'Ａ' + 'A'
		}
		return c
	}, s)
	if s == "" || len(s) > 100 || strings.ContainsAny(s, "\ufffd<>") {
		return ""
	}
	return s
}

func seedStocks() []Stock {
	out := make([]Stock, 0, 5600)
	for _, line := range strings.Split(marketSeed, "\n") {
		code, name, ok := strings.Cut(line, "\t")
		name = strings.TrimSpace(name)
		if ok && isMarketSymbol(code) && name != "" {
			out = append(out, Stock{Code: code, Name: name})
		}
	}
	return out
}

func marketRosterPage(b []byte) ([]Stock, error) {
	var rows []struct{ Symbol, Name string }
	if !utf8.Valid(b) {
		b = []byte(decodeGBK(b))
	}
	if err := json.Unmarshal(b, &rows); err != nil || len(rows) == 0 || len(rows) > 100 {
		return nil, fmt.Errorf("列表格式异常")
	}
	out := make([]Stock, len(rows))
	for i, r := range rows {
		code, name := strings.ToLower(strings.TrimSpace(r.Symbol)), marketName(r.Name)
		if name == "" || !isMarketSymbol(code) {
			return nil, fmt.Errorf("代码或简称异常 (%s)", code)
		}
		out[i] = Stock{Code: code, Name: name}
	}
	return out, nil
}

func marketCheckRoster(stocks []Stock, want int) error {
	if len(stocks) != want || len(stocks) < 4800 || len(stocks) > 15000 {
		return fmt.Errorf("名单不完整：%d/%d", len(stocks), want)
	}
	seen := make(map[string]bool, len(stocks))
	counts := map[string]int{}
	for _, s := range stocks {
		if !isMarketSymbol(s.Code) || s.Name == "" || seen[s.Code] {
			return fmt.Errorf("名单含重复或异常证券 %s", s.Code)
		}
		seen[s.Code] = true
		counts[s.Code[:2]]++
	}
	if counts["sh"] < 1800 || counts["sz"] < 2100 || counts["bj"] < 250 {
		return fmt.Errorf("沪深北覆盖异常 %d / %d / %d", counts["sh"], counts["sz"], counts["bj"])
	}
	return nil
}

// Do not stitch together pages from different sources or accept a truncated
// roster. Sort by symbol (not a price/ranking that changes during trading).
func universe(ctx context.Context) ([]Stock, string, error) {
	const src = "新浪"
	b, err := fetch(ctx, sinaRoster+"getHQNodeStockCount?node=hs_a", sinaRef)
	if err != nil {
		return nil, src, err
	}
	n, err := strconv.Atoi(strings.Trim(strings.TrimSpace(string(b)), "\""))
	if err != nil || n < 4800 || n > 15000 {
		return nil, src, fmt.Errorf("沪深北数量异常")
	}
	ctx, cancel := context.WithCancel(ctx)
	defer cancel()
	total := (n + 99) / 100
	pages := make([][]Stock, total)
	jobs := make(chan int)
	failed := make(chan error, 1)
	var wg sync.WaitGroup
	for j := 0; j < 2; j++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			for i := range jobs {
				u := sinaRoster + fmt.Sprintf("getHQNodeData?page=%d&num=100&sort=symbol&asc=1&node=hs_a&symbol=&_s_r_a=page", i+1)
				body, e := fetch(ctx, u, sinaRef)
				if e == nil {
					pages[i], e = marketRosterPage(body)
				}
				if e != nil {
					select {
					case failed <- fmt.Errorf("名单第 %d 页：%w", i+1, e):
					default:
					}
					cancel()
					return
				}
			}
		}()
	}
	tick := time.NewTicker(550 * time.Millisecond)
	defer tick.Stop()
send:
	for i := range pages {
		select {
		case <-ctx.Done():
			break send
		case <-tick.C:
		}
		select {
		case <-ctx.Done():
			break send
		case jobs <- i:
		}
	}
	close(jobs)
	wg.Wait()
	select {
	case e := <-failed:
		return nil, src, e
	default:
	}
	if ctx.Err() != nil {
		return nil, src, ctx.Err()
	}
	stocks := make([]Stock, 0, n)
	for _, p := range pages {
		stocks = append(stocks, p...)
	}
	if err := marketCheckRoster(stocks, n); err != nil {
		return nil, src, err
	}
	return stocks, src, nil
}

// A partial response contains only those ticks whose source fields were
// present and valid. The caller compares returned codes to requested codes,
// handles the missing batch and checks freshness against the trading clock.
func quotes(ctx context.Context, codes []string, source string) ([]Tick, error) {
	if len(codes) == 0 || len(codes) > 300 {
		return nil, fmt.Errorf("行情请求每批应为 1 至 300 只")
	}
	for _, code := range codes {
		if !isMarketSymbol(code) {
			return nil, fmt.Errorf("错误的股票代码")
		}
	}
	var u, ref string
	switch source {
	case "腾讯":
		u, ref = "https://qt.gtimg.cn/q=", "https://gu.qq.com/"
	case "新浪":
		u, ref = "https://hq.sinajs.cn/list=", sinaRef
	default:
		return nil, fmt.Errorf("未知数据源")
	}
	b, e := fetch(ctx, u+strings.Join(codes, ","), ref)
	if e != nil {
		return nil, e
	}
	return marketTicks(b, codes, source)
}

func marketTicks(b []byte, codes []string, source string) ([]Tick, error) {
	want := make(map[string]bool, len(codes))
	for _, code := range codes {
		want[code] = true
	}
	out := make([]Tick, 0, len(codes))
	b = bytes.TrimPrefix(b, []byte{0xef, 0xbb, 0xbf})
	// Decode before splitting; 0x7e (~) can occur inside a GBK character.
	text := decodeGBK(b)
	if utf8.Valid(b) {
		text = string(b)
	}
	for _, s := range strings.Split(text, ";") {
		left, right, ok := strings.Cut(strings.TrimSpace(s), "=")
		right = strings.TrimSpace(right)
		if !ok || len(right) < 2 || right[0] != '"' || right[len(right)-1] != '"' {
			continue
		}
		body := right[1 : len(right)-1]
		var code, name, px, prev, vol, date, layout string
		var open, high, low, amount float64
		switch source {
		case "腾讯":
			code, ok = strings.CutPrefix(strings.TrimSpace(left), "v_")
			if !ok || !want[code] || !isMarketSymbol(code) {
				continue
			}
			f := strings.SplitN(body, "~", 39)
			if len(f) < 31 || code[2:] != f[2] {
				continue
			}
			name, px, prev, vol, date, layout = f[1], f[3], f[4], f[6], f[30], "20060102150405"
			if len(f) >= 38 {
				open, high, low = quoteField(f[5]), quoteField(f[33]), quoteField(f[34])
				if parts := strings.Split(f[35], "/"); len(parts) == 3 {
					amount = quoteField(parts[2])
				}
				if amount == 0 {
					amount = quoteField(f[37]) * 10000
				}
			}
		case "新浪":
			code, ok = strings.CutPrefix(strings.TrimSpace(left), "var hq_str_")
			if !ok || !want[code] || !isMarketSymbol(code) {
				continue
			}
			f := strings.SplitN(body, ",", 33)
			if len(f) < 32 {
				continue
			}
			name, px, prev, vol, date, layout = f[0], f[3], f[2], f[8], f[30]+" "+f[31], "2006-01-02 15:04:05"
			open, high, low, amount = quoteField(f[1]), quoteField(f[4]), quoteField(f[5]), quoteField(f[9])
		default:
			continue
		}
		name = marketName(name)
		p, e1 := strconv.ParseFloat(px, 64)
		y, e2 := strconv.ParseFloat(prev, 64)
		v, e3 := strconv.ParseFloat(vol, 64)
		at, e4 := time.ParseInLocation(layout, date, cst)
		if name == "" || e1 != nil || e2 != nil || e3 != nil || e4 != nil || !(p > 0 && y > 0 && v >= 0) || math.IsInf(p+y+v, 0) {
			continue
		}
		// The STAR board is already in shares in Tencent's response.
		if source == "腾讯" && !strings.HasPrefix(code, "sh688") {
			v *= 100
		}
		if math.IsInf(v, 0) {
			continue
		}
		if low <= 0 || low > min(p, open) || high < max(p, open) || high > 1e7 {
			open, high, low = 0, 0, 0
		}
		if amount > 1e14 {
			amount = 0
		}
		out = append(out, Tick{Code: code, Name: name, Price: p, Prev: y, At: at, Volume: v, Amount: amount, Open: open, High: high, Low: low})
		delete(want, code)
	}
	if len(out) == 0 {
		return nil, fmt.Errorf("%s未返回有效行情", source)
	}
	return out, nil
}

func quoteField(s string) float64 {
	if v, err := strconv.ParseFloat(s, 64); err == nil && v > 0 && v < 1e15 {
		return v
	}
	return 0
}
