package main

import (
	"context"
	"math"
	"os"
	"strings"
	"testing"
	"time"
)

func TestTHSForwardAdjustedBars(t *testing.T) {
	s := `quotebridge_v6_line_hs_920001_01_all({"name":"纬达光电","total":"3","sortYear":[[2024,1],[2025,2]],"priceFactor":100,"dates":"1231,0102,0103","price":"1689,23,123,22,1638,11,113,31,1580,46,222,60"});`
	bars, err := parseTHSDay("bj920001", []byte(s))
	if err != nil || len(bars) != 3 || bars[0].Date != "2024-12-31" || bars[1].Date != "2025-01-02" || bars[2].Close != 16.40 {
		t.Fatalf("THS %v %v", bars, err)
	}
	for _, bad := range [][2]string{{"hs_920001", "hs_920002"}, {"01_all", "00_all"}, {"0103", "0102"}, {"0103", "0101"}, {"0103", "0132"}, {"0103", "0104"}, {"222,60", "221,222"}, {"222,60", "222"}, {"2025,2", "2025,1"}, {"纬达光电", ""}, {"\":100", "\":0"}} {
		broken := strings.Replace(s, bad[0], bad[1], 1)
		if _, e := parseTHSDay("bj920001", []byte(broken)); e == nil {
			t.Fatalf("accepted %s", broken)
		}
	}
}

func TestTencentForwardAdjustedBars(t *testing.T) {
	s := `{"code":0,"data":{"sh600000":{"qt":{"sh600000":["1","浦发银行","600000"]},"day":[["2025-01-02","10","12.5","14","10","100"]],"qfqday":[["2025-01-02","10","10.5","12","10","100",{"cqr":"2025-01-02"}],["2025-01-03","10.5",11.7,"12","10","100"]]}}}`
	bars, err := parseTencentDay("sh600000", []byte(s))
	if err != nil || len(bars) != 2 || bars[0].Close != 10.50 || bars[1].Close != 11.70 {
		t.Fatalf("Tencent %v %v", bars, err)
	}
	for _, bad := range [][2]string{{"sh600000", "sh600001"}, {`"600000"`, `"600001"`}, {"2025-01-03", "2025-01-02"}, {"11.7", "-1"}, {"11.7", `"NaN"`}, {"11.7", `"+Inf"`}, {"11.7", "null"}, {"2025-01-03", "2099-01-05"}, {"code\":0", "code\":1"}} {
		broken := strings.Replace(s, bad[0], bad[1], 1)
		if _, e := parseTencentDay("sh600000", []byte(broken)); e == nil {
			t.Fatalf("accepted %s", broken)
		}
	}
	ipo := `{"code":0,"data":{"sh600001":{"day":[["2025-01-02","30","31.9","40","28","3048"]]}}}`
	if b, e := parseTencentDay("sh600001", []byte(ipo)); e != nil || len(b) != 1 || b[0].Close != 31.9 {
		t.Fatalf("new listing %v %v", b, e)
	}
}

func TestHistoryLive(t *testing.T) {
	if os.Getenv("LITESTOCK_HISTORY_LIVE") != "1" {
		t.Skip("network smoke test disabled")
	}
	for _, tc := range []struct {
		code   string
		backup bool
	}{{"sh600000", false}, {"sz000001", false}, {"bj920001", false}, {"bj920211", false}, {"bj920097", false}, {"sh600000", true}, {"sz000001", true}} {
		t.Run(tc.code+historySource(tc.code, tc.backup), func(t *testing.T) {
			t.Parallel()
			ctx, cancel := context.WithTimeout(context.Background(), 17*time.Second)
			defer cancel()
			b, err := getHistory(ctx, tc.code, tc.backup)
			if err != nil || len(b) == 0 {
				t.Fatal(err)
			}
			t.Logf("%s %s %d 日, %s %.3f 至 %s %.3f", tc.code, historySource(tc.code, tc.backup), len(b), b[0].Date, b[0].Close, b[len(b)-1].Date, b[len(b)-1].Close)
			if tc.code == "sh600000" || tc.code == "sz000001" || tc.code == "bj920001" {
				if len(b) < 251 {
					t.Errorf("expected full history")
				}
			}
			if tc.code == "bj920211" && b[len(b)-1].Date == "2026-12-18" && math.Abs(b[0].Close-226.44) > 0.001 {
				t.Errorf("unexpected adjusted first close")
			}
		})
	}
}
