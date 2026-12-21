package main

import (
	"context"
	"os"
	"strings"
	"testing"
	"time"
)

func TestMarketSeed(t *testing.T) {
	stocks := seedStocks()
	if err := marketCheckRoster(stocks, 5582); err != nil {
		t.Fatal(err)
	}
	m := map[string]string{}
	for _, s := range stocks {
		m[s.Code] = s.Name
	}
	for _, s := range []string{"sh600519", "sh688825", "sh605001", "sz000001", "sz302132", "sz001248", "sz002001", "sz301660", "bj920097"} {
		if m[s] == "" {
			t.Fatalf("missing %s", s)
		}
	}
	for _, code := range []string{"", "sz123", "hk00700", "sh900901", "sz200002", "sh000001", "sh689009", "sh510300", "sh6000,a", "bj832999", "bj9200a1"} {
		if isMarketSymbol(code) {
			t.Errorf("invalid symbol %q accepted", code)
		}
	}
	if marketCheckRoster(stocks[:5581], 5582) == nil {
		t.Error("partial list accepted")
	}
	stocks[0] = stocks[1]
	if marketCheckRoster(stocks, 5582) == nil {
		t.Error("duplicate accepted")
	}
}

func TestMarketRosterJSON(t *testing.T) {
	p, e := marketRosterPage([]byte("[{\"symbol\":\"bj920001\",\"name\":\" 测 试Ａ\",\"other\":3}]"))
	if e != nil || len(p) != 1 || p[0].Name != "测试A" || p[0].Code != "bj920001" {
		t.Fatal(e, p)
	}
	for _, bad := range []string{"null", "<html>", "[]", "[{}]"} {
		if _, e := marketRosterPage([]byte(bad)); e == nil {
			t.Fatal("malformed page accepted")
		}
	}
}

func TestMarketTicks(t *testing.T) {
	code := "sh600000"
	ids := []string{code, "bj920001"}
	for _, src := range []string{"腾讯", "新浪"} {
		cols := make([]string, 33)
		var row string
		if src == "腾讯" {
			cols[0], cols[1], cols[2], cols[3], cols[4], cols[6], cols[30] = "1", "测试", "600000", "12.5", "12.4", "314", "20261218112345"
			row = "v_" + code + "=\"" + strings.Join(cols, "~") + "\";"
		} else {
			cols[0], cols[2], cols[3], cols[8], cols[30], cols[31] = "测试", "12.4", "12.5", "31400", "2026-12-18", "11:23:45"
			row = "var hq_str_" + code + "=\"" + strings.Join(cols, ",") + "\";"
		}
		body := []byte("garbage;" + row + "\r\n" + row + strings.ReplaceAll(row, code, "sh600001"))
		r, e := marketTicks(body, ids, src)
		if e != nil || len(r) != 1 || r[0].Code != code || r[0].Name != "测试" || r[0].Price != 12.5 || r[0].Prev != 12.4 || r[0].Volume != 31400 || !r[0].At.Equal(time.Date(2026, 12, 18, 11, 23, 45, 0, cst)) {
			t.Fatal(src, e, r)
		}
		for _, bad := range []string{"NaN", "+Inf", "0", "-1", ""} {
			if _, e := marketTicks([]byte(strings.Replace(row, "12.5", bad, 1)), ids, src); e == nil {
				t.Fatal("invalid price", bad)
			}
		}
		if _, e := marketTicks([]byte(strings.Replace(row, "2026", "no-year", 1)), ids, src); e == nil {
			t.Fatal("invalid time")
		}
	}
}

// Opt-in integration checks. A closed market may return historical prices.
func TestMarketOnline(t *testing.T) {
	if os.Getenv("LITESTOCK_MARKET_ONLINE") != "1" {
		t.Skip("set LITESTOCK_MARKET_ONLINE=1 for public network checks")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 180*time.Second)
	defer cancel()
	codes := []string{"sh600000", "sz000001", "bj920097"}
	for _, source := range []string{"腾讯", "新浪"} {
		ticks, e := quotes(ctx, codes, source)
		if e != nil || len(ticks) != len(codes) {
			t.Errorf("%s, %v, %v", source, e, ticks)
			continue
		}
		for _, q := range ticks {
			t.Logf("%s %s %s %.2f %s", source, q.Code, q.Name, q.Price, q.At)
		}
	}
	if os.Getenv("LITESTOCK_ROSTER_ONLINE") == "1" {
		list, src, e := universe(ctx)
		if e != nil {
			t.Fatal(e)
		}
		t.Logf("%s: %d", src, len(list))
	}
}
