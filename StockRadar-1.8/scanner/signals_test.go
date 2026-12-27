package main

import (
	"context"
	"math"
	"os"
	"path/filepath"
	"testing"
	"time"
)

// All dates and prices are synthetic. These tests never contact the network.
func sigTime(h, m, s int) time.Time { return time.Date(2026, 12, 18, h, m, s, 0, cst) }
func sigBars(n int) []Bar {
	a := make([]Bar, n)
	d := sigTime(0, 0, 0)
	for i := n - 1; i >= 0; i-- {
		for {
			d = d.AddDate(0, 0, -1)
			if weekday(d) {
				break
			}
		}
		a[i] = Bar{Date: date(d), Close: 10}
	}
	return a
}
func sigRule(kind string) Rule {
	return Rule{Kind: kind, ID: "sig", Enabled: true, Scope: "全部A股", N: 5, M: 20}
}
func sigFixture(r Rule) (*engine, *equity) {
	p := &equity{Stock: Stock{Code: "sh600000", Name: "合成报价"}}
	p.setHistory(History{Code: p.Code, Bars: sigBars(30)})
	e := &engine{
		conf:    Settings{Period: 30, Source: "自动", Rules: []Rule{r}},
		names:   []string{p.Code},
		stocks:  map[string]*equity{p.Code: p},
		targets: map[string]string{},
	}
	return e, p
}
func sigQuote(code string, at time.Time, price float64) result {
	return result{src: "腾讯", t: Tick{Code: code, At: at, Price: price, Prev: 10, Volume: 100}}
}
func sigStep(e *engine, q result, at time.Time) []Event {
	_, _, ev := e.ingest([]result{q}, at)
	return ev
}
func TestSignalsMovingAverage(t *testing.T) {
	bars := []Bar{
		{Date: "2026-12-14", Close: 10.20},
		{Date: "2026-12-15", Close: 10.50},
		{Date: "2026-12-16", Close: 10.30},
		{Date: "2026-12-17", Close: 10.60},
		{Date: "2026-12-18", Close: 99},  // unfinished day must not be counted
		{Date: "2026-12-21", Close: 999}, // future rows must not leak into a historical calculation
	}
	a := indicator(bars, "2026-12-18")
	if a.End != "2026-12-17" || a.Close != 10.60 || math.Abs(a.ma(10.80, 5)-10.48) > 1e-10 || a.ma(10.80, 6) != 0 {
		t.Fatal(a)
	}
	if indicator(nil, "2026-12-18").ma(13, 2) != 0 {
		t.Fatal("empty series")
	}
	if indicator(sigBars(249), "2026-12-18").ma(11, 250) != 10.004 {
		t.Fatal("MA250 boundary")
	}
}
func TestSignalsCrosses(t *testing.T) {
	for _, tc := range []struct {
		kind     string
		from, to float64
	}{
		{"up", 9.9, 10.1}, {"down", 10.1, 9.9}, {"gold", 9.9, 10.1}, {"dead", 10.1, 9.9}, {"near", 10.4, 10.02},
	} {
		t.Run(tc.kind, func(t *testing.T) {
			r := sigRule(tc.kind)
			if tc.kind == "near" {
				r.Band = 0.5
			}
			e, p := sigFixture(r)
			for i, px := range []float64{tc.to, tc.to, tc.from, tc.to, tc.to, tc.to} {
				at := sigTime(10, i, 0)
				q := sigQuote(p.Code, at, px)
				ev := sigStep(e, q, at)
				if i != 3 {
					if len(ev) > 0 {
						t.Fatalf("unexpected alert at tick %d", i)
					}
					continue
				}
				if len(ev) != 1 || ev[0].Price != px || ev[0].ID != r.ID || ev[0].Time != "2026-12-18 10:03:00" || ev[0].Code != p.Code || ev[0].Source != "腾讯" {
					t.Fatalf("wrong alert: %+v", ev)
				}
				if r.pair() && (math.Abs(ev[0].Left-(40+px)/5) > 1e-10 || math.Abs(ev[0].Right-(190+px)/20) > 1e-10) {
					t.Fatalf("pair %v", ev)
				}
			}
		})
	}
}
func TestSignalsThreshold(t *testing.T) {
	r := sigRule("up")
	r.Band = 0.5
	if r.met(.5) || r.met(.49999) || !r.met(.501) {
		t.Fatal("up")
	}
	r.Kind = "dead"
	if r.met(-.5) || r.met(-.49999) || !r.met(-.501) {
		t.Fatal("down")
	}
	r.Kind = "near"
	if !r.met(-.5) || !r.met(.5) || r.met(.501) || r.met(-.501) {
		t.Fatal("near")
	}
}
func TestSignalsHoldAndCooldown(t *testing.T) {
	r := sigRule("up")
	r.Hold = 20
	r.Cool = 2
	var w Watch
	for _, tc := range []struct {
		s         int
		hit, fire bool
	}{
		{0, false, false}, {10, true, false}, {20, false, false}, {25, true, false},
		{44, true, false}, {45, true, true}, {50, true, false},
		{55, false, false}, {65, true, false}, {85, true, false}, // cooldown
		{130, false, false}, {145, true, false}, {165, true, true}, // exact cooldown
	} {
		if ok := w.step(r, sigTime(10, 0, tc.s), tc.hit, 30); ok != tc.fire {
			t.Fatalf("second %d state %+v", tc.s, w)
		}
	}
}
func TestSignalsFrozenOrOutOfOrder(t *testing.T) {
	r := sigRule("up")
	r.Hold = 15
	e, p := sigFixture(r)
	start := sigTime(10, 0, 0)
	for _, tc := range []struct {
		sample, arrival int
		px              float64
		count           int
	}{
		{0, 0, 9.9, 0}, {10, 10, 10.2, 0}, {10, 24, 10.2, 0}, {8, 26, 9.9, 0}, {10, 27, 9.9, 0}, {28, 28, 10.2, 1}, {28, 29, 10.2, 0},
	} {
		q := sigQuote(p.Code, start.Add(time.Duration(tc.sample)*time.Second), tc.px)
		ev := sigStep(e, q, start.Add(time.Duration(tc.arrival)*time.Second))
		if len(ev) != tc.count {
			t.Fatalf("tick %+v, signals %+v", tc, ev)
		}
	}
}
func TestSignalsSessionBoundaries(t *testing.T) {
	for _, tc := range []struct {
		at   time.Time
		part int
	}{
		{sigTime(9, 29, 59), 0}, {sigTime(9, 30, 0), 1}, {sigTime(11, 30, 0), 1}, {sigTime(11, 31, 0), 0},
		{sigTime(12, 59, 59), 0}, {sigTime(13, 0, 0), 2}, {sigTime(15, 0, 0), 2}, {sigTime(15, 1, 0), 0},
		{sigTime(10, 0, 0).AddDate(0, 0, 1), 0}, {sigTime(14, 0, 0).AddDate(0, 0, 2), 0},
	} {
		if session(tc.at) != tc.part || session(tc.at.UTC()) != tc.part {
			t.Fatal(tc)
		}
	}
}
func TestSignalsStaleAndInvalidQuotes(t *testing.T) {
	base := sigTime(10, 0, 0)
	good := sigQuote("sh600000", base, 10).t
	for _, tc := range []struct {
		age int
		ok  bool
	}{{0, true}, {90, true}, {91, false}, {-5, true}, {-6, false}, {86400, false}} {
		q := good
		q.At = base.Add(-time.Duration(tc.age) * time.Second)
		if validTick(q, base) != tc.ok {
			t.Fatalf("age %d", tc.age)
		}
	}
	for _, at := range []time.Time{sigTime(9, 26, 0), sigTime(12, 0, 0), sigTime(15, 9, 0), base.AddDate(0, 0, 1)} {
		q := good
		q.At = at
		if validTick(q, at) {
			t.Fatal("closed", at)
		}
	}
	for i := 0; i < 3; i++ {
		q := good
		switch i {
		case 0:
			q.Price = 0
		case 1:
			q.Volume = 0
		case 2:
			q.Prev = 0
		}
		if validTick(q, base) {
			t.Fatalf("invalid quote %v", q)
		}
	}
}
func TestSignalsNoCrossAfterSuspension(t *testing.T) {
	for _, to := range []time.Time{sigTime(11, 29, 0), sigTime(13, 0, 0), sigTime(10, 0, 0).AddDate(0, 0, 3)} {
		r := sigRule("up")
		w := Watch{}
		if w.step(r, sigTime(11, 26, 0), false, 30) || w.step(r, to, true, 30) {
			t.Fatal("gap treated as crossing", to)
		}
	}
}
func TestSignalsHistoryAndSplitGate(t *testing.T) {
	for _, reason := range []string{"insufficient", "gap", "split", "disabled", "paused", "new_listing", "wrong_board", "unknown_code", "zero_volume", "st"} {
		t.Run(reason, func(t *testing.T) {
			r := sigRule("up")
			e, p := sigFixture(r)
			at := sigTime(10, 0, 0)
			sigStep(e, sigQuote(p.Code, at, 9.9), at)
			q := sigQuote(p.Code, at.Add(time.Minute), 10.2)
			switch reason {
			case "insufficient":
				p.setHistory(History{Bars: sigBars(3)})
			case "gap":
				p.setHistory(History{Bars: sigBars(30)[:29]})
			case "split":
				q.t.Prev = 5
			case "disabled":
				e.conf.Rules[0].Enabled = false
			case "paused":
				e.paused = true
			case "new_listing":
				p.setHistory(History{})
			case "wrong_board":
				e.conf.Rules[0].Scope = "北交所"
			case "unknown_code":
				q.t.Code = "sz000001"
			case "zero_volume":
				q.t.Volume = 0
			case "st":
				p.Name = "*ST样本"
				e.conf.Rules[0].SkipST = true
			}
			if ev := sigStep(e, q, q.t.At); len(ev) != 0 {
				t.Fatal(reason, ev)
			}
			if reason == "split" && (!p.need("2026-12-17") || p.matched()) {
				t.Fatal("split should invalidate prior adjustments")
			}
		})
	}
}
func TestSignalsTargetsAndHoliday(t *testing.T) {
	if expected(sigTime(15, 9, 59)) != "2026-12-17" || expected(sigTime(15, 10, 0)) != "2026-12-18" || expected(sigTime(10, 0, 0).AddDate(0, 0, 3)) != "2026-12-18" {
		t.Fatal("post-close/weekend boundary")
	}
	// The exchange's last confirmed session before the National Day break.
	e, p := sigFixture(sigRule("up"))
	p.setHistory(History{Bars: []Bar{{Date: "2026-09-25", Close: 10}, {Date: "2026-09-28", Close: 10}, {Date: "2026-09-29", Close: 10}, {Date: "2026-09-30", Close: 10}}})
	reopen := time.Date(2026, 10, 8, 10, 0, 0, 0, cst)
	e.targets[expected(reopen)] = "2026-09-30"
	prior := time.Date(2026, 9, 30, 15, 0, 0, 0, cst)
	if len(sigStep(e, sigQuote(p.Code, prior, 10.1), reopen.AddDate(0, 0, -1))) != 0 || len(p.marks) != 0 {
		t.Fatal("holiday stale sample")
	}
	sigStep(e, sigQuote(p.Code, reopen, 9.9), reopen)
	at := reopen.Add(time.Minute)
	if len(sigStep(e, sigQuote(p.Code, at, 10.1), at)) != 1 {
		t.Fatal("holiday gap rejected after confirmation")
	}
}
func TestSignalsRoll(t *testing.T) {
	_, p := sigFixture(sigRule("up"))
	p.setHistory(History{Bars: sigBars(255)})
	p.tick = sigQuote(p.Code, sigTime(15, 0, 0), 10.2).t
	end := p.end()
	if _, ok := p.roll(sigTime(15, 9, 59), end); ok {
		t.Fatal("early close")
	}
	if _, ok := p.roll(sigTime(15, 10, 0), "2026-12-16"); ok {
		t.Fatal("gap")
	}
	p.tick.Prev = 5
	if _, ok := p.roll(sigTime(15, 10, 0), end); ok {
		t.Fatal("adjustments")
	}
	p.tick.Prev = 10
	h, ok := p.roll(sigTime(15, 10, 0), end)
	if !ok || h.Checked != "2026-12-18" || p.end() != h.Checked || len(h.Bars) != 255 || h.Bars[254].Close != 10.2 {
		t.Fatal("roll at close")
	}
	if _, ok := p.roll(sigTime(15, 12, 30), end); ok {
		t.Fatal("duplicate bar")
	}
}
func TestSignalsDuplicateCloseRefresh(t *testing.T) {
	e, p := sigFixture(sigRule("up"))
	at := sigTime(15, 0, 0)
	items := []result{sigQuote(p.Code, at, 10.2)}
	if _, saves, _ := e.ingest(items, at); len(saves) != 0 {
		t.Fatal("early save")
	}
	if _, saves, _ := e.ingest(items, sigTime(15, 10, 10)); len(saves) != 1 || p.end() != "2026-12-18" {
		t.Fatal("unchanged final quote did not roll")
	}
	if _, saves, _ := e.ingest(items, sigTime(15, 13, 0)); len(saves) != 0 {
		t.Fatal("duplicate closing bar")
	}
}
func TestSignalsSettingsAndScope(t *testing.T) {
	s := defaults()
	r := &s.Rules[0]
	r.Codes = "600000，000001、920097; 688825"
	if s.validate() != nil || r.Codes != "000001,600000,688825,920097" || !r.accepts(Stock{"sz000001", "合成"}) || r.accepts(Stock{"sz000002", "合成"}) {
		t.Fatal(*r)
	}
	r.Scope = "科创板"
	if !r.accepts(Stock{"sh688825", "合成"}) || r.accepts(Stock{"sh600000", "合成"}) {
		t.Fatal("scope")
	}
	for _, edit := range []func(*Rule){
		func(r *Rule) { r.Kind = "unknown" }, func(r *Rule) { r.N = 1 }, func(r *Rule) { r.N = 251 },
		func(r *Rule) { r.Kind = "near"; r.Band = 0 }, func(r *Rule) { r.Kind = "gold"; r.M = r.N },
		func(r *Rule) { r.Codes = "600001;12" }, func(r *Rule) { r.Band = -1 },
		func(r *Rule) { r.Hold = -1 }, func(r *Rule) { r.Cool = 1500 },
	} {
		x := defaults()
		edit(&x.Rules[0])
		if x.validate() == nil {
			t.Fatal(x)
		}
	}
}
func TestSignalsCacheRoundtrip(t *testing.T) {
	e, p := sigFixture(sigRule("up"))
	e.dir = t.TempDir()
	if err := os.MkdirAll(filepath.Join(e.dir, "bars"), 0700); err != nil {
		t.Fatal(err)
	}
	h := p.hist
	e.persistBars(h)
	p.setHistory(History{})
	e.loadBars(context.Background())
	if p.end() != "2026-12-17" || len(p.hist.Bars) != 30 {
		t.Fatal("cache restoration")
	}
	p.setHistory(History{})
	h.Bars[2].Date = h.Bars[1].Date
	e.persistBars(h)
	e.loadBars(context.Background())
	if len(p.hist.Bars) != 0 {
		t.Fatal("duplicate history accepted")
	}
}
func TestSignalsRuleChangeClearsBaseline(t *testing.T) {
	e, p := sigFixture(sigRule("up"))
	e.dir = t.TempDir()
	at := sigTime(10, 0, 0)
	sigStep(e, sigQuote(p.Code, at, 9.9), at)
	newRule := sigRule("up")
	newRule.N = 10
	if err := e.configure(Settings{Source: "自动", Period: 30, Rules: []Rule{newRule}}); err != nil {
		t.Fatal(err)
	}
	at = at.Add(time.Minute)
	if ev := sigStep(e, sigQuote(p.Code, at, 10.2), at); len(ev) > 0 {
		t.Fatal(ev)
	}
}
func sigUniverse() (*engine, []result) {
	e, _ := sigFixture(sigRule("up"))
	e.applyRoster(seedStocks())
	items := make([]result, len(e.names))
	history := sigBars(250)
	for i, id := range e.names {
		e.stocks[id].setHistory(History{Code: id, Bars: history})
		items[i] = sigQuote(id, sigTime(9, 35, 0), 9.95)
	}
	return e, items
}
func TestSignalsFullUniverseRepeated(t *testing.T) {
	e, items := sigUniverse()
	if len(items) != 5582 {
		t.Fatal(len(items))
	}
	for i := 0; i < 12; i++ {
		at := sigTime(9, 35+i, 0)
		want := 0
		for j := range items {
			items[j].t.At = at
			if j%33 == 0 && i%2 != 0 {
				want++
				items[j].t.Price = 10.05
			} else {
				items[j].t.Price = 9.95
			}
		}
		fresh, saves, events := e.ingest(items, at)
		if fresh != len(items) || len(saves) != 0 || len(events) != want {
			t.Fatalf("pass %d got %d fresh, %d saved, %d alerts, wanted %d", i, fresh, len(saves), len(events), want)
		}
	}
}
func BenchmarkSignals5582(b *testing.B) {
	e, items := sigUniverse()
	e.ingest(items, sigTime(9, 35, 0))
	b.ReportAllocs()
	b.ResetTimer()
	for i := 0; i < b.N; i++ {
		at := sigTime(9, 35, i%6500+1)
		if i > 0 && i%6500 == 0 {
			for _, p := range e.stocks {
				p.tick = Tick{}
				p.reset()
			}
		}
		for j := range items {
			items[j].t.At = at
			if j%100 == 0 && i%2 == 0 {
				items[j].t.Price = 10.05
			} else {
				items[j].t.Price = 9.95
			}
		}
		e.ingest(items, at)
	}
}
