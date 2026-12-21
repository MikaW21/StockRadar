package main

import (
	"context"
	"io"
	"net/http"
	"os"
	"strings"
	"testing"
	"time"
)

func TestTencentCandleFormat(t *testing.T) {
	s := `{"code":0,"data":{"sh600000":{"qt":{"sh600000":["1","浦发银行","600000"]},"m5":[["202501020935","10",10.2,"10.5","9.88","883.11",{}],["202501020940","10.20","10.1","10.2","10","500"]]}}}`
	b, err := parseTencentCandles([]byte(s), "sh600000", "5")
	want := Candle{"2025-01-02 09:35", 10, 10.5, 9.88, 10.2, 88311}
	if err != nil || len(b) != 2 || b[0] != want || b[1].Volume != 50000 {
		t.Fatalf("unexpected Tencent candles %+v %v", b, err)
	}
	for _, change := range [][2]string{
		{"sh600000", "sh600001"}, {`"600000"`, `"600001"`}, {"m5", "m15"},
		{"0940", "0935"}, {"0940", "0936"}, {"0940", "1230"}, {"0940", "1300"},
		{"20250102", "20250104"}, {"20250102", "20990102"},
		{"10.5", "9.80"}, {"9.88", "10.4"}, {"9.88", "-1"}, {"10.5", "NaN"},
		{"883.11", "-1"}, {"883.11", "Inf"}, {"883.11", ""}, {`"500"`, "null"},
	} {
		bad := strings.Replace(s, change[0], change[1], 1)
		if _, err := parseTencentCandles([]byte(bad), "sh600000", "5"); err == nil {
			t.Fatalf("accepted bad candles with %v", change)
		}
	}
	star := `{"code":0,"data":{"sh688981":{"day":[["2025-01-02",11,11,11,11,5]],"qfqday":[["2025-01-02","10","10","10","10","19001",{"cqr":"2025-01-02"}]]}}}`
	b, err = parseTencentCandles([]byte(star), "sh688981", "day")
	if err != nil || len(b) != 1 || b[0].Close != 10 || b[0].Volume != 19001 || b[0].Time != "2025-01-02" {
		t.Fatalf("expected adjusted STAR candle in shares, got %+v %v", b, err)
	}
}

const sampleSinaMinute = `[{"day":"2025-01-02 09:31:00","open":10,"high":"10.5","low":"9.88","close":"10.2","volume":"88311"}]`

func TestCandleAlternatives(t *testing.T) {
	if !matchesTHSMarket("sh688981", "HS_stock_kcb") || !matchesTHSMarket("sz300750", "HS_stock_gem") ||
		!matchesTHSMarket("bj920001", "") || matchesTHSMarket("sh600000", "HS_stock_kcb") ||
		matchesTHSMarket("sz300750", "HS_stock_kcb") || matchesTHSMarket("bj920001", "HS_stock_sh") {
		t.Fatal("incorrect THS board validation")
	}
	b, err := parseSinaCandles([]byte(sampleSinaMinute), "1")
	if err != nil || len(b) != 1 || b[0] != (Candle{"2025-01-02 09:31", 10, 10.5, 9.88, 10.2, 88311}) {
		t.Fatalf("bad Sina bar %+v %v", b, err)
	}
	if _, err = parseSinaCandles([]byte(sampleSinaMinute), "5"); err == nil {
		t.Fatal("accepted wrong period")
	}
	s := `quotebridge_v6_line_hs_920001_01_last({"name":"纬达光电","data":"20250102,9.42,9.56,9.17,9.17,1021950,9571312.00,1.135,,,0","marketType":"HS_stock_bj"});`
	b, err = parseTHSCandles([]byte(s), "bj920001")
	if err != nil || len(b) != 1 || b[0] != (Candle{"2025-01-02", 9.42, 9.56, 9.17, 9.17, 1021950}) {
		t.Fatalf("bad THS bar %+v %v", b, err)
	}
	for _, bad := range []string{strings.Replace(s, "920001", "920002", 1), strings.Replace(s, "01_last", "00_last", 1), s + "extra()"} {
		if _, err := parseTHSCandles([]byte(bad), "bj920001"); err == nil {
			t.Fatal("accepted malformed response")
		}
	}
}

type candleTestTransport func(*http.Request) (*http.Response, error)

func (f candleTestTransport) RoundTrip(req *http.Request) (*http.Response, error) { return f(req) }

func TestCandleFeedFallback(t *testing.T) {
	saved := httpc
	t.Cleanup(func() { httpc = saved })
	var hosts []string
	httpc = &http.Client{Transport: candleTestTransport(func(req *http.Request) (*http.Response, error) {
		hosts = append(hosts, req.URL.Host)
		body := "<html>unavailable</html>"
		if req.URL.Host == "quotes.sina.cn" {
			body = sampleSinaMinute
		}
		return &http.Response{StatusCode: 200, Body: io.NopCloser(strings.NewReader(body))}, nil
	})}
	for _, args := range [][2]string{{"sh600000", "5&x=y"}, {"sh600000/", "5"}, {"sz000001", "0"}} {
		if _, _, err := fetchCandles(context.Background(), args[0], args[1]); err == nil || len(hosts) != 0 {
			t.Fatal("invalid code or period not rejected before fetch")
		}
	}
	b, src, err := fetchCandles(context.Background(), "sh600000", "1")
	if err != nil || len(b) != 1 || !strings.HasPrefix(src, "新浪") || strings.Join(hosts, ",") != "ifzq.gtimg.cn,quotes.sina.cn" {
		t.Fatalf("fallback %+v %q %v requests %v", b, src, err, hosts)
	}
}

func TestCandleFeedLive(t *testing.T) {
	if os.Getenv("LITESTOCK_CHART_LIVE") != "1" {
		t.Skip("network smoke test disabled")
	}
	for _, code := range []string{"sh600519", "sh688981", "sz000001", "sz300750", "bj920001"} {
		for _, period := range []string{"1", "5", "15", "30", "60", "day"} {
			t.Run(code+"/"+period, func(t *testing.T) {
				ctx, cancel := context.WithTimeout(context.Background(), 10*time.Second)
				defer cancel()
				b, src, err := fetchCandles(ctx, code, period)
				if err != nil || len(b) < 2 {
					t.Fatalf("%s %d bars %v", src, len(b), err)
				}
				t.Logf("%s %d bars last %+v", src, len(b), b[len(b)-1])
			})
		}
	}
}
