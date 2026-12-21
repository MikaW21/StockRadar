package main

import (
	"encoding/json"
	"testing"
	"time"
)

func comboTestEngine(t *testing.T, mode string, rows ...comboCondition) (*engine, *equity) {
	t.Helper()
	raw, err := json.Marshal(rows)
	if err != nil {
		t.Fatal(err)
	}
	r := Rule{Kind: "combo", ID: "combo1", Enabled: true, Popup: true, Title: "组合测试", Scope: "全部A股", Mode: mode, Combo: string(raw)}
	e, p := sigFixture(r)
	if err := e.conf.validate(); err != nil {
		t.Fatal(err)
	}
	return e, p
}

func TestCombinationTimeConfirmationAndPause(t *testing.T) {
	e, p := comboTestEngine(t, "all", comboCondition{"cross", 20, 0}, comboCondition{"gain", 0, 2})
	r := &e.conf.Rules[0]
	r.Begin, r.End = "10:01", "11:30"
	r.Hold, r.Cool = 15, 30
	check := func(min, sec int, price float64, want int) {
		t.Helper()
		at := sigTime(10, min, sec)
		ev := sigStep(e, sigQuote(p.Code, at, price), at)
		if len(ev) != want {
			t.Fatalf("minute %d second %d: %+v", min, sec, ev)
		}
		if want != 0 && (ev[0].ID != r.ID || ev[0].Rule != r.Title || ev[0].Detail == "") {
			t.Fatal(ev)
		}
	}
	check(0, 55, 10.3, 0)
	check(1, 1, 10.1, 0)
	check(1, 6, 10.2, 0)
	check(1, 19, 10.2, 0)
	check(1, 21, 10.2, 1)
	check(1, 21, 10.2, 0)
	p.suspend(e.conf.Rules)
	check(1, 25, 10.2, 0)
	check(2, 0, 10.1, 0)
	check(2, 1, 10.4, 0)
	check(2, 21, 10.4, 0)
	check(31, 0, 10, 0)
	check(32, 0, 10.4, 0)
	check(32, 15, 10.4, 1)
}

func TestCombinationIndependentDailyAndPrice(t *testing.T) {
	for _, mode := range []string{"all", "any"} {
		e, p := comboTestEngine(t, mode, comboCondition{"volume", 5, 1.5}, comboCondition{"gain", 0, 2})
		p.setHistory(History{})
		at := sigTime(10, 0, 0)
		ev := sigStep(e, sigQuote(p.Code, at, 10.3), at)
		if (len(ev) == 1) != (mode == "any") {
			t.Fatal(mode, ev)
		}
	}
	e, p := comboTestEngine(t, "all", comboCondition{"volume", 5, 1.5}, comboCondition{"break", 20, 0}, comboCondition{"macd", 0, 0})
	b := sigBars(60)
	for i := range b {
		b[i].High, b[i].Low, b[i].Volume = 10.1, 9.8, 50
	}
	p.setHistory(History{Bars: b})
	at := sigTime(10, 0, 0)
	if ev := sigStep(e, sigQuote(p.Code, at, 10.2), at); len(ev) != 1 {
		t.Fatal(ev)
	}
}

func TestCombinationAsyncFlow(t *testing.T) {
	e, p := comboTestEngine(t, "all", comboCondition{"net", 0, 3000}, comboCondition{"gain", 0, 1})
	e.conf.Rules[0].Hold = 15
	at := sigTime(10, 0, 0)
	flow := func(when time.Time) {
		e.ingestFlows([]FlowQuote{{At: when, Date: date(when), Code: p.Code, Net: 3e7}}, when)
	}
	flow(at.Add(-2 * time.Minute))
	if len(sigStep(e, sigQuote(p.Code, at, 10.2), at)) > 0 || p.marks["combo1"] != nil {
		t.Fatal("accepted stale flow")
	}
	flow(at)
	at = at.Add(20 * time.Second)
	if len(sigStep(e, sigQuote(p.Code, at, 10.2), at)) > 0 {
		t.Fatal("used frozen flow to confirm")
	}
	flow(at)
	if len(e.events) != 1 || len(e.takePopups().Events) != 1 {
		t.Fatal(e.events)
	}
}

func TestFilterAndCombinationValidation(t *testing.T) {
	e, p := comboTestEngine(t, "any", comboCondition{"gain", 0, 1})
	for _, raw := range []string{"[]", "garbage", "[null]", "[{\"Kind\":\"bad\"}]", "[{\"Kind\":\"above\",\"N\":251}]"} {
		e.conf.Rules[0].Combo = raw
		if e.conf.validate() == nil {
			t.Fatal(raw)
		}
	}
	r := sigRule("up")
	r.SkipST = true
	r.SkipBJ = true
	if r.accepts(Stock{Code: "bj920001", Name: "股票"}) || r.accepts(Stock{Code: "sh600000", Name: "*ST样本"}) {
		t.Fatal("exclusions failed")
	}
	r.Codes = "600001"
	if r.accepts(p.Stock) {
		t.Fatal("code filter failed")
	}
	r.Begin, r.End = "10:00", "11:30"
	w := Watch{}
	if w.step(r, sigTime(9, 45, 0), false, 30) || w.step(r, sigTime(10, 0, 0), true, 30) {
		t.Fatal("out of range baseline")
	}
	w.step(r, sigTime(10, 0, 10), false, 30)
	if !w.step(r, sigTime(10, 0, 20), true, 30) {
		t.Fatal("in range")
	}
	r.Begin = "13:00"
	e.conf.Rules[0] = r
	if e.conf.validate() == nil {
		t.Fatal("inverted time range accepted")
	}
}

func TestCombinationSlowFeedDoesNotBackdateHold(t *testing.T) {
	e, p := comboTestEngine(t, "all", comboCondition{"net", 0, 3000}, comboCondition{"gain", 0, 1})
	e.conf.Rules[0].Hold = 15
	at := sigTime(10, 0, 0)
	sigStep(e, sigQuote(p.Code, at, 10.2), at)
	flow := func(when time.Time) {
		e.ingestFlows([]FlowQuote{{At: when, Date: date(when), Code: p.Code, Net: 3e7}}, when)
	}
	flow(at.Add(30 * time.Second))
	for _, seconds := range []int{32, 46} {
		tick := at.Add(time.Duration(seconds) * time.Second)
		if len(sigStep(e, sigQuote(p.Code, tick, 10.25), tick)) != 0 {
			t.Fatal("frozen first flow should not count as 30 seconds of confirmation")
		}
	}
	flow(at.Add(47 * time.Second))
	if len(e.events) != 1 {
		t.Fatal("both fresh confirmed samples expected")
	}
}
