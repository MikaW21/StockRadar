package main

import (
	"context"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os"
	"strings"
	"sync/atomic"
	"testing"
	"time"
)

func TestScanPriorityAndSpeed(t *testing.T) {
	if chunk := scanChunk(5582, 0); chunk > 300 || (5582+chunk-1)/chunk > 20 || scanChunk(5582, 1) != 200 {
		t.Fatal("market packing", chunk)
	}
	r := sigRule("up")
	r.Hold = 15
	e, _ := sigFixture(r)
	e.conf.Fast = true
	stocks := seedStocks()[:240]
	e.applyRoster(stocks)
	at := sigTime(10, 0, 0)
	e.setWatched("invalid," + stocks[231].Code + "," + stocks[231].Code)
	e.conf.Rules[0].Codes = ""
	for i, id := range e.names {
		p := e.stocks[id]
		p.setHistory(History{Code: id, Bars: sigBars(30)})
		p.tick = sigQuote(id, at, 9).t
		p.tick.Amount = float64(250 - i)
	}
	e.stocks[e.names[234]].tick.Price = 9.99
	e.stocks[e.names[236]].watch(r.ID).Since = at.Unix() - 5
	e.stocks[e.names[236]].watch(r.ID).Last = at.Unix()
	e.stocks[e.names[236]].watch(r.ID).Hit = true
	e.stocks[e.names[236]].watch(r.ID).Part = 1
	ids := e.focusIDs(at)
	if len(ids) > 200 || len(ids) < 3 || ids[0] != stocks[231].Code || ids[1] != stocks[236].Code || ids[2] != stocks[234].Code {
		t.Fatalf("priority incorrect %v", ids)
	}
	all := e.orderedIDs(at)
	if len(all) != len(stocks) || all[0] != ids[0] {
		t.Fatal("invalid full-round ordering", all)
	}
	for _, stock := range stocks {
		if !contains(all, stock.Code) {
			t.Fatal("missing", stock)
		}
	}
}

func TestSourceSettingsAndQuality(t *testing.T) {
	e := createEngine(t.TempDir())
	cfg := defaults()
	cfg.Source = "腾讯"
	cfg.SourceOptions = SourceOptions{Backup: "新浪", DailySource: "同花顺", MinuteSource: "新浪", FlowMode: "关闭", FastSeconds: 3}
	if err := e.configure(cfg); err != nil {
		t.Fatal(err)
	}
	if got := createEngine(e.dir).conf; got.SourceOptions != cfg.SourceOptions || got.fastPeriod() != 3*time.Second {
		t.Fatal("missing source options", got)
	}
	cfg.FastSeconds = 1
	if cfg.validate() == nil {
		t.Fatal("unbounded polling")
	}
	cfg.FastSeconds = 0
	cfg.MinuteSource = "unknown"
	if cfg.validate() == nil {
		t.Fatal("unexpected minute source")
	}
	a := feedProbe{Source: "腾讯", Count: 6, Fresh: 6, Latest: "2026-12-18 10:11:00", Age: 2, Millis: 180}
	b := feedProbe{Source: "新浪", Count: 6, Fresh: 6, Latest: "2026-12-18 10:10:57", Age: 5, Millis: 10}
	if preferredQuote(a, b, true) != "腾讯" || preferredQuote(a, b, false) != "新浪" {
		t.Fatal("freshness or latency")
	}
	b.Fresh = 0
	a.Fresh = 0
	if preferredQuote(a, b, true) != "" {
		t.Fatal("stale set treated as live")
	}
	b.Latest = "2026-12-17 15:00:00"
	if preferredQuote(a, b, false) != "腾讯" {
		t.Fatal("previous day selected")
	}
}

func TestProbeAndManualBackup(t *testing.T) {
	saved := httpc
	defer func() { httpc = saved }()
	var sent atomic.Int32
	httpc = &http.Client{Transport: feedTransport(func(r *http.Request) (*http.Response, error) {
		sent.Add(1)
		if r.URL.Host == "qt.gtimg.cn" {
			return nil, errors.New("test outage")
		}
		if r.URL.Host != "hq.sinajs.cn" {
			return nil, errors.New("unexpected URL")
		}
		fields := make([]string, 33)
		at := now()
		fields[0], fields[2], fields[3], fields[8], fields[30], fields[31] = "样本", "10", "10.2", "100", date(at), clock(at)
		var body strings.Builder
		for _, id := range strings.Split(strings.TrimPrefix(r.URL.Path, "/list="), ",") {
			fmt.Fprintf(&body, "var hq_str_%s=%q;", id, strings.Join(fields, ","))
		}
		return &http.Response{StatusCode: 200, Body: io.NopCloser(strings.NewReader(body.String()))}, nil
	})}
	e := createEngine(t.TempDir())
	ctx := context.Background()
	t.Setenv("STOCKRADAR_MARKET_OFFLINE", "1")
	if _, ok := e.probe(ctx, true).(failure); !ok || sent.Load() != 0 {
		t.Fatal("offline leak")
	}
	t.Setenv("STOCKRADAR_MARKET_OFFLINE", "")
	p := e.probe(ctx, true).(probeReport)
	if p.Preferred != "新浪" || p.Probes[1].Count != 6 || sent.Load() != 2 {
		t.Fatalf("probe failed %+v", p)
	}
	if !e.probe(ctx, true).(probeReport).ProbeCached || sent.Load() != 2 {
		t.Fatal("extra network call")
	}
	if q, _ := batch(ctx, probeCodes, "腾讯", now(), false, "新浪"); len(q) != 6 || q[0].src != "新浪" {
		t.Fatal("manual fallback", q)
	}
	if q, _ := batch(ctx, probeCodes, "腾讯", now(), false, ""); len(q) != 0 {
		t.Fatal("manual source lock")
	}
}

func TestSourceProbeOnline(t *testing.T) {
	if os.Getenv("STOCKRADAR_ONE_SCAN") != "1" {
		t.Skip("optional live probe")
	}
	e := createEngine(t.TempDir())
	out := e.handle(context.Background(), command{Action: "probe"})
	t.Logf("quotes %+v", out)
	if p, ok := out.(probeReport); !ok || len(p.Probes) != 2 {
		t.Fatal("probe failed", out)
	}
}

func TestProbeCancellationAndJoining(t *testing.T) {
	t.Setenv("STOCKRADAR_MARKET_OFFLINE", "")
	e := createEngine(t.TempDir())
	e.probeReady = make(chan struct{})
	c, cancel := context.WithCancel(context.Background())
	cancel()
	if _, ok := e.probe(c, true).(failure); !ok {
		t.Fatal("cancellation ignored")
	}
	e.lastProbe = probeReport{Preferred: "新浪"}
	e.tested = now()
	close(e.probeReady)
	if p, ok := e.probe(context.Background(), true).(probeReport); !ok || p.Preferred != "新浪" {
		t.Fatal("did not share existing sample")
	}
}

func TestFlowDisabledWhileRunning(t *testing.T) {
	e := createEngine(t.TempDir())
	now := sigTime(10, 2, 0)
	code := "sh600000"
	e.ingestFlows([]FlowQuote{testFlow(code, now, 100)}, now)
	if e.stocks[code].flow.At.IsZero() {
		t.Fatal("missing baseline")
	}
	config := e.conf
	config.FlowMode = "关闭"
	if err := e.configure(config); err != nil {
		t.Fatal(err)
	}
	e.ingestFlows([]FlowQuote{testFlow(code, now, 200)}, now)
	if !e.stocks[code].flow.At.IsZero() {
		t.Fatal("accepted a late disabled flow")
	}
	if _, n := e.flowRound(context.Background()); n != 0 {
		t.Fatal("disabled flow requested")
	}
}
