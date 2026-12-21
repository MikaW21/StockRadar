package main

import (
	"bufio"
	"context"
	"encoding/json"
	"io"
	"net/http"
	"net/url"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestPipeSettingsAndEvents(t *testing.T) {
	root := t.TempDir()
	t.Setenv("LOCALAPPDATA", root)
	t.Setenv("STOCKRADAR_MARKET_DIR", "")
	dir, err := marketDir()
	if err != nil || dir != filepath.Join(root, "StockRadar", "Market16") {
		t.Fatal(dir, err)
	}
	t.Setenv("STOCKRADAR_MARKET_DIR", filepath.Join(root, "隔离测试"))
	dir, err = marketDir()
	if err != nil || dir != filepath.Join(root, "隔离测试") {
		t.Fatal(dir, err)
	}
	e := createEngine(dir)
	c := defaults()
	c.Notify, c.Sound = true, true
	c.Rules[0].Codes = "600000，000001"
	c.Rules[0].N = 71
	v := e.handle(context.Background(), command{Action: "configure", Config: &c})
	view, ok := v.(overview)
	if !ok || view.Config.Notify || view.Config.Sound || view.Config.Rules[0].Codes != "000001,600000" {
		t.Fatal("bad config", v)
	}
	if createEngine(dir).conf.Rules[0].N != 71 {
		t.Fatal("configuration changes lost")
	}
	c.Rules[0].N = 0
	if _, ok := e.handle(context.Background(), command{Action: "configure", Config: &c}).(failure); !ok {
		t.Fatal("invalid setting accepted")
	}
	events := make([]Event, 510)
	for i := range events {
		events[i] = Event{Code: "sz000001", Time: stamp(now().Add(time.Duration(-i) * time.Second))}
	}
	e.keep(events)
	out := e.handle(context.Background(), command{Action: "events"})
	b, err := json.Marshal(out)
	var got struct{ Events []Event }
	if err != nil || json.Unmarshal(b, &got) != nil || len(got.Events) != 500 || got.Events[0] != events[0] {
		t.Fatal("event page missing")
	}
}

func TestPipeNoHTTPServer(t *testing.T) {
	t.Setenv("STOCKRADAR_MARKET_OFFLINE", "")
	orig := httpc
	defer func() { httpc = orig }()
	httpc = &http.Client{Transport: feedTransport(func(r *http.Request) (*http.Response, error) {
		<-r.Context().Done()
		return nil, r.Context().Err()
	})}
	for _, end := range []string{"", "{\"Action\":\"quit\"}\n{\"Action\":\"state\"}\n"} {
		e := createEngine(t.TempDir())
		request := strings.Join([]string{
			"\ufeff{\"Action\":\"state\",\"Query\":\"q=" + url.QueryEscape("平安银行") + "&hot=amount\"}",
			"{\"Action\":\"pause\"}",
			"{\"Action\":\"candles\",\"Query\":\"code=sz000001&period=day\"}",
			"{\"Action\":\"resume\"}",
			"invalid JSON",
			strings.Repeat("x", 300<<10),
			"{\"Action\":\"state\",\"Query\":\"q=600000\"}",
			"{\"Action\":\"events\"}",
			"{\"Action\":\"candles\",\"Query\":\"code=sz000001&period=day\"}",
			end,
		}, "\n")
		var output strings.Builder
		serve(e, nil, strings.NewReader(request), &output)
		scanner := bufio.NewScanner(strings.NewReader(output.String()))
		var rows []struct {
			overview
			Error string
		}
		for scanner.Scan() {
			var data struct {
				overview
				Error string
			}
			if err := json.Unmarshal(scanner.Bytes(), &data); err != nil {
				t.Fatal(err)
			}
			rows = append(rows, data)
		}
		if scanner.Err() != nil || len(rows) != 9 {
			t.Fatal(len(rows), scanner.Err())
		}
		if rows[0].Count != 1 || rows[0].Rows[0].Code != "sz000001" || rows[0].Total < 4800 {
			t.Fatal("search")
		}
		if !rows[1].Paused || rows[2].Error == "" || rows[3].Paused || rows[4].Error == "" || rows[5].Error == "" ||
			rows[6].Count != 1 || rows[7].Events == nil || rows[8].Error == "" {
			t.Fatal("command response mismatch")
		}
	}
}

func TestPipeCandles(t *testing.T) {
	orig := httpc
	defer func() { httpc = orig }()
	httpc = &http.Client{Transport: feedTransport(func(r *http.Request) (*http.Response, error) {
		b := "{\"code\":0,\"data\":{\"sz000001\":{\"qfqday\":[[\"2025-01-03\",10,11,12,9,4321]]}}}"
		return &http.Response{StatusCode: 200, Body: io.NopCloser(strings.NewReader(b)), Header: make(http.Header)}, nil
	})}
	e := createEngine(t.TempDir())
	out := e.handle(context.Background(), command{Action: "candles", Query: "code=sz000001&period=day"})
	b, err := json.Marshal(out)
	var series struct {
		Bars   []Candle
		Source string
	}
	if err != nil || json.Unmarshal(b, &series) != nil || series.Source == "" || len(series.Bars) != 1 || series.Bars[0].Volume != 432100 {
		t.Fatal("missing candle", out)
	}
}
