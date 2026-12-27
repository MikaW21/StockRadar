package main

import (
	"context"
	"io"
	"net/http"
	"strings"
	"testing"
)

const eastDailySample = `{"rc":0,"data":{"code":"000001","market":0,"name":"测试","klines":["2025-01-02,10.02,10.11,10.22,9.97,12345,0,0,0,0,0","2025-01-03,10.12,10.13,10.23,10.08,12346,0,0,0,0,0"]}}`

func TestEastDailyValidation(t *testing.T) {
	for _, code := range []string{"sz000001", "sh600519", "sh688981", "sz300750", "bj920001"} {
		s := strings.ReplaceAll(eastDailySample, "000001", code[2:])
		if code[:2] == "sh" {
			s = strings.ReplaceAll(s, `"market":0`, `"market":1`)
		}
		b, err := parseEastmoneyDaily([]byte(s), code)
		if err != nil || len(b) != 2 || b[0] != (Candle{"2025-01-02", 10.02, 10.22, 9.97, 10.11, 1234500}) || b[1].Volume != 1234600 {
			t.Fatalf("%s: unexpected OHLCV %+v %v", code, b, err)
		}
	}
	for _, pair := range [][2]string{
		{"000001", "000002"}, {`"market":0`, `"market":1`}, {`"market":0`, `"market":null`},
		{`"rc":0`, `"rc":1`}, {`"rc":0`, `"rc":null`}, {"测试", ""}, {"2025-01-03", "2025-01-02"},
		{"2025-01-03", "2025-01-04"}, {"2025-01-02", "2099-02-03"}, {"2025-01-02", "2025-01-02 09:30"},
		{"10.22", "10.01"}, {"9.97", "10.12"}, {"12345", "NaN"}, {"10.02", "Inf"}, {"12345", "-1"}, {"12345", "1e13"},
		{"12345,", ""}, {"10.11", "invalid"},
	} {
		if b, err := parseEastmoneyDaily([]byte(strings.Replace(eastDailySample, pair[0], pair[1], 1)), "sz000001"); err == nil || b != nil {
			t.Fatalf("accepted bad source data %q", pair)
		}
	}
}

func TestEastDailyOnlyAfterFailures(t *testing.T) {
	saved := httpc
	t.Cleanup(func() { httpc = saved })
	var hosts []string
	httpc = &http.Client{Transport: candleTestTransport(func(r *http.Request) (*http.Response, error) {
		hosts = append(hosts, r.URL.Host)
		status, body := 501, "unavailable"
		if r.URL.Host == "d.10jqka.com.cn" {
			status = 403
		}
		if r.URL.Host == "push2his.eastmoney.com" {
			q := r.URL.Query()
			if q.Get("secid") != "0.000001" || q.Get("klt") != "101" || q.Get("fqt") != "1" || q.Get("lmt") != "260" {
				t.Fatalf("Unexpected chart query %v", q)
			}
			status, body = 200, eastDailySample
		}
		return &http.Response{StatusCode: status, Body: io.NopCloser(strings.NewReader(body))}, nil
	})}
	for _, choice := range []string{"腾讯", "同花顺"} {
		hosts = nil
		bars, src, err := fetchChosenCandles(context.Background(), "sz000001", "day", choice)
		want := "ifzq.gtimg.cn,d.10jqka.com.cn,push2his.eastmoney.com"
		if choice == "同花顺" {
			want = "d.10jqka.com.cn,ifzq.gtimg.cn,push2his.eastmoney.com"
		}
		if err != nil || len(bars) != 2 || !strings.HasPrefix(src, "东方财富") || !strings.Contains(src, "前复权") || strings.Join(hosts, ",") != want {
			t.Fatalf("daily failover %v %+v %v %v", src, bars, hosts, err)
		}
	}
	hosts = nil
	if _, _, err := fetchCandles(context.Background(), "sz000001", "5"); err == nil || len(hosts) != 2 || hosts[1] != "quotes.sina.cn" {
		t.Fatal("minute candles used daily endpoint", hosts)
	}
	hosts = nil
	if _, err := eastmoneyDailyChart(context.Background(), "sz000001&bad=1"); err == nil || len(hosts) != 0 {
		t.Fatal("invalid symbol fetched")
	}
}
