package main

import (
	"context"
	"os"
	"strings"
	"testing"
	"time"
)

func TestFlowQuotes(t *testing.T) {
	const payload = `{"rc":0,"data":{"diff":[
		{"f12":"600519","f13":1,"f62":-137194160.0,"f124":1797581513},
		{"f12":"600519","f13":1,"f62":123,"f124":1797581513},
		{"f12":"920001","f13":0,"f62":93276.0,"f124":1797579117},
		{"f12":"000001","f13":0,"f62":0.0,"f124":1797579246},
		{"f12":"000002","f13":0,"f62":100,"f124":1797579246},
		{"f12":"600000","f13":1,"f62":"-","f124":1797579246}
	]}}`
	now := time.Date(2026, 12, 20, 12, 0, 0, 0, cst)
	rows, err := parseFlows([]byte(payload), []string{"sh600519", "sz000001", "bj920001", "sh600000"}, now)
	if err != nil || len(rows) != 3 {
		t.Fatal(rows, err)
	}
	if rows[0].Code != "sh600519" || rows[0].Net != -137194160 || rows[0].Date != "2026-12-18" ||
		rows[0].At.Format("15:04:05") != "16:11:53" || rows[1].Code != "bj920001" ||
		rows[1].Net != 93276 || rows[2].Code != "sz000001" || rows[2].Net != 0 {
		t.Fatal(rows)
	}
}

func TestBadFlowQuote(t *testing.T) {
	const valid = `{"rc":0,"data":{"diff":[{"f12":"000001","f13":0,"f62":12345,"f124":1797579246}]}}`
	now := time.Date(2026, 12, 20, 12, 0, 0, 0, cst)
	codes := []string{"sz000001"}
	for _, change := range [][2]string{
		{"12345", "null"}, {"12345", `"-"`}, {"12345", `"NaN"`}, {"12345", "1e999"}, {"f62", "f63"},
		{"1797579246", "1797579246000"}, {"1797579246", "0"}, {"1797579246", "1797665646"},
		{"f124", "f125"}, {"f13", "f15"}, {`"f13":0`, `"f13":1`}, {"rc", "err"}, {`"rc":0`, `"rc":1`},
		{"000001", "000002"}, {valid, "<html>"},
	} {
		if _, err := parseFlows([]byte(strings.Replace(valid, change[0], change[1], 1)), codes, now); err == nil {
			t.Errorf("accepted %v", change)
		}
	}
	for _, invalid := range [][]string{nil, make([]string, flowBatchSize+1), {"sz000001", "sh60000&"}} {
		if _, err := fetchFlows(context.Background(), invalid); err == nil {
			t.Fatal("invalid code list")
		}
	}
}

func TestClosingFlows(t *testing.T) {
	const valid = `{"success":true,"result":{"pages":1,"count":2,"data":[
		{"SECUCODE":"600519.SH","TRADE_DATE":"2026-12-18 00:00:00","PRIME_INFLOW":-137194160},
		{"SECUCODE":"000001.SZ","TRADE_DATE":"2026-12-18 00:00:00","PRIME_INFLOW":0}
	]}}`
	now := time.Date(2026, 12, 20, 12, 0, 0, 0, cst)
	rows, count, err := parseFlowPage([]byte(valid), 1, now, true)
	if err != nil || count != 2 || len(rows) != 2 || rows[0].Code != "sh600519" ||
		rows[0].Net != -137194160 || rows[1].Code != "sz000001" || rows[1].Net != 0 ||
		rows[0].Date != "2026-12-18" || !rows[0].At.Equal(time.Date(2026, 12, 18, 0, 0, 0, 0, cst)) {
		t.Fatal(rows, count, err)
	}
	for _, change := range [][2]string{
		{"12-18", "12-19"}, {"12-18", "12-21"}, {"00:00:00", "10:00:00"},
		{"PRIME_INFLOW", "NET"}, {"SECUCODE", "OTHER"}, {"true", "false"},
		{`"pages":1`, `"pages":2`}, {`"count":2`, `"count":4`},
	} {
		if _, _, err := parseFlowPage([]byte(strings.ReplaceAll(valid, change[0], change[1])), 1, now, true); err == nil {
			t.Errorf("accepted %v", change)
		}
	}
}

func TestReportFlows(t *testing.T) {
	const data = `{"success":true,"result":{"pages":1,"count":4,"data":[
		{"SECURITY_CODE":"000001","SECUCODE":"000001.SZ","QUOTE_TIME":1797579246,"NET_FLOW":-24194272.0,"PRIME_INFLOW":77,"TRADE_DATE":"2026-12-17 00:00:00"},
		{"SECURITY_CODE":"920001","SECUCODE":"920001.BJ","QUOTE_TIME":1797579117,"NET_FLOW":93276.0},
		{"SECURITY_CODE":"600000","SECUCODE":"600519.SH","QUOTE_TIME":1797581513,"NET_FLOW":1.0},
		{"SECURITY_CODE":"600001","SECUCODE":"600001.SH","QUOTE_TIME":1797581513,"NET_FLOW":"-","PRIME_INFLOW":121222}
	]}}`
	now := time.Date(2026, 12, 20, 12, 0, 0, 0, cst)
	rows, count, err := parseFlowPage([]byte(data), 1, now, false)
	if err != nil || count != 4 || len(rows) != 2 || rows[0].Date != "2026-12-18" ||
		rows[0].At.Unix() != 1797579246 || rows[0].Net != -24194272 || rows[1].Code != "bj920001" || rows[1].Net != 93276 {
		t.Fatal(rows, count, err)
	}
	if _, _, err := parseFlowPage([]byte(strings.ReplaceAll(data, "QUOTE_TIME", "MISSING")), 1, now, false); err == nil {
		t.Fatal("report data substituted for timestamped quotes")
	}
}

func TestReportFlowsOnline(t *testing.T) {
	if os.Getenv("LITESTOCK_FLOW_ONLINE") != "1" {
		t.Skip("set LITESTOCK_FLOW_ONLINE=1 to check report quote columns")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
	defer cancel()
	rows, err := fetchReportFlows(ctx)
	if err != nil || len(rows) == 0 {
		t.Fatal(err)
	}
	coverage := map[string]int{}
	for _, q := range rows {
		coverage[q.Date+" "+q.Code[:2]]++
	}
	t.Logf("report quotes %d %v", len(rows), coverage)
}

func TestClosingFlowsOnline(t *testing.T) {
	if os.Getenv("LITESTOCK_FLOW_ONLINE") != "1" {
		t.Skip("set LITESTOCK_FLOW_ONLINE=1 to check the end-of-day report")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 30*time.Second)
	defer cancel()
	rows, err := fetchClosingFlows(ctx)
	if err != nil || len(rows) == 0 {
		t.Fatal(err)
	}
	t.Logf("daily report %s: %d records", rows[0].Date, len(rows))
}

func TestFlowsOnline(t *testing.T) {
	if os.Getenv("LITESTOCK_FLOW_ONLINE") != "1" {
		t.Skip("set LITESTOCK_FLOW_ONLINE=1 to check a market snapshot")
	}
	ctx, cancel := context.WithTimeout(context.Background(), 90*time.Second)
	defer cancel()
	stocks := seedStocks()
	covered, failed, consecutive := 0, 0, 0
	dates := map[string]int{}
	for i := 0; i < len(stocks) && ctx.Err() == nil; i += flowBatchSize {
		var codes []string
		for _, s := range stocks[i:min(i+flowBatchSize, len(stocks))] {
			codes = append(codes, s.Code)
		}
		rows, err := fetchFlows(ctx, codes)
		if err != nil {
			failed++
			consecutive++
			t.Logf("batch %d: %v", i/flowBatchSize+1, err)
			if consecutive >= 4 {
				break
			}
		} else {
			consecutive = 0
		}
		for _, r := range rows {
			dates[r.Date]++
		}
		covered += len(rows)
		time.Sleep(450 * time.Millisecond)
	}
	t.Logf("%d/%d, %d failed batches, %v", covered, len(stocks), failed, dates)
	if covered == 0 {
		t.Fatal("no valid flow data")
	}
}
