package main

import (
	"fmt"
	"net/url"
	"strings"
	"testing"
	"time"
)

func testFlow(code string, t time.Time, net float64) FlowQuote {
	return FlowQuote{Code: code, At: t, Date: date(t), Net: net}
}

func TestFlowFirstHitAndCooldown(t *testing.T) {
	start := sigTime(10, 0, 0)
	for _, flowFirst := range []bool{false, true} {
		r := extraRules()[0]
		e, p := sigFixture(r)
		p.setHistory(History{})
		step := func(sec int, net float64) {
			n := start.Add(time.Duration(sec) * time.Second)
			f := []FlowQuote{testFlow(p.Code, n, net)}
			if flowFirst {
				e.ingestFlows(f, n)
			}
			e.keep(sigStep(e, sigQuote(p.Code, n, 10), n))
			e.ingestFlows(f, n)
		}
		step(0, 3e8)
		if len(e.events) != 1 || e.events[0].Left != 3e8 || e.events[0].Right != 3e8 || e.events[0].Kind != "flow" {
			t.Fatal(e.events)
		}
		p.suspend(e.conf.Rules)
		step(3, 3.1e8)
		if len(e.events) != 1 {
			t.Fatal("resuming repeated a level notification")
		}
		p.setHistory(History{Code: p.Code, Bars: sigBars(40)})
		step(5, 4e8)
		step(10, 1)
		step(15, 4e8)
		if len(e.events) != 1 {
			t.Fatal("duplicated within cooldown", e.events)
		}
		step(1810, 0)
		step(1820, 4e8)
		if len(e.events) != 2 {
			t.Fatal("no renewed crossing", e.events)
		}
	}
}
func TestFlowGuardAndHold(t *testing.T) {
	a := sigTime(10, 0, 0)
	for _, when := range []time.Time{a.Add(-91 * time.Second), a.Add(6 * time.Second), a.AddDate(0, 0, -1), sigTime(0, 0, 0), sigTime(9, 20, 0)} {
		e, p := sigFixture(extraRules()[0])
		sigStep(e, sigQuote(p.Code, a, 12), a)
		e.ingestFlows([]FlowQuote{testFlow(p.Code, when, 5e8)}, a)
		if len(e.events) != 0 || p.hasFlow(a) {
			t.Fatalf("invalid flow at %v", when)
		}
	}
	r := extraRules()[0]
	r.Hold = 15
	e, p := sigFixture(r)
	sigStep(e, sigQuote(p.Code, a, 10), a)
	e.ingestFlows([]FlowQuote{testFlow(p.Code, a, 4e8)}, a)
	b := a.Add(30 * time.Second)
	if len(sigStep(e, sigQuote(p.Code, b, 11), b)) > 0 || len(e.events) > 0 {
		t.Fatal("stalled flow advanced hold")
	}
	e.ingestFlows([]FlowQuote{testFlow(p.Code, b, 5e8)}, b)
	if len(e.events) != 1 || e.events[0].Price != 11 {
		t.Fatal(e.events)
	}
	e.paused = true
	e.ingestFlows([]FlowQuote{testFlow(p.Code, b.Add(time.Second), 2)}, b)
	if p.flow.Net != 5e8 {
		t.Fatal("updated while paused")
	}
}
func TestDivergenceIntegration(t *testing.T) {
	a := sigTime(10, 0, 0)
	r := extraRules()[1]
	for _, tc := range []struct {
		price float64
		hold  int
		want  int
	}{{120, 0, 0}, {120.4, 0, 1}, {120.4, 15, 1}} {
		r.Hold = tc.hold
		e, p := sigFixture(r)
		closes := divSeries(0, 112, 1, 9)
		hist := sigBars(len(closes))
		for i, x := range closes {
			hist[i].Close = x
		}
		p.setHistory(History{Code: p.Code, Bars: hist})
		for _, sec := range []int{0, 5, 16, 30} {
			n := a.Add(time.Duration(sec) * time.Second)
			q := sigQuote(p.Code, n, tc.price)
			q.t.Prev = closes[len(closes)-1]
			e.keep(sigStep(e, q, n))
			if sec < tc.hold && len(e.events) > 0 {
				t.Fatal("early alert")
			}
		}
		v := e.pulseView(a.Add(30*time.Second), url.Values{"hot": {"div"}}, expected(a))
		if len(e.events) != tc.want || v.Total != tc.want {
			t.Fatal(e.events, v)
		}
		if tc.want == 1 && (!strings.Contains(e.events[0].Detail, "DIF") || e.events[0].Right != 120) {
			t.Fatal(e.events)
		}
	}
}
func TestPulseDateAndOrder(t *testing.T) {
	a := sigTime(10, 0, 0)
	e, _ := sigFixture(extraRules()[0])
	e.applyRoster([]Stock{{"sh600000", "甲"}, {"sz000001", "乙"}, {"bj920001", "丙"}, {"sh600519", "丁"}})
	for i, id := range e.names {
		q := sigQuote(id, a, float64(i)+9)
		q.t.Amount = float64(i+1) * 2e8
		sigStep(e, q, a)
		if i == 3 {
			continue
		}
		e.ingestFlows([]FlowQuote{testFlow(id, a, []float64{1e8, 2e8, -1e8}[i])}, a)
	}
	v := e.pulseView(a, url.Values{"hot": {"amount"}}, expected(a))
	if v.Total != 4 || v.Rows[0].Net != nil || v.Flows != 3 || v.Positive != 3e8 || v.Rising != 2 || v.Amount != 2e9 {
		t.Fatal(v)
	}
	v = e.pulseView(a, url.Values{"hot": {"flow"}}, expected(a))
	if v.Total != 2 || *v.Rows[0].Net != 2e8 {
		t.Fatal(v)
	}
	v = e.pulseView(a, url.Values{"hot": {"flow"}, "minNet": {"15000"}}, expected(a))
	if v.Total != 1 {
		t.Fatal(v)
	}
	v = e.pulseView(a.Add(91*time.Second), url.Values{"hot": {"flow"}}, expected(a))
	if v.Total != 0 {
		t.Fatal("stale intraday data")
	}
	v = e.pulseView(a.AddDate(0, 0, 1), url.Values{"hot": {"amount"}, "find": {"甲"}}, expected(a))
	if v.Date != date(a) || v.Total != 1 {
		t.Fatal(v)
	}
}
func TestFocusPriority(t *testing.T) {
	a := sigTime(10, 0, 0)
	e, _ := sigFixture(extraRules()[1])
	var list []Stock
	for i := 0; i < 260; i++ {
		list = append(list, Stock{fmt.Sprintf("sh60%04d", i), "样本"})
	}
	e.applyRoster(list)
	e.conf.Rules[0].Codes = "600122"
	e.stocks[e.names[130]].preferredUntil = a.Add(time.Minute)
	for i, id := range e.names {
		p := e.stocks[id]
		p.tick.At = a
		p.tick.Amount = float64(i + 1)
		p.flow = testFlow(id, a, float64(len(e.names)-i))
	}
	ids := e.focusIDs(a)
	if len(ids) != 102 || ids[0] != e.names[130] || ids[1] != "sh600122" || ids[2] != e.names[259] || ids[3] != e.names[0] {
		t.Fatal(ids)
	}
}
func TestQuoteDetails(t *testing.T) {
	for _, code := range []string{"sh688981", "sz000001"} {
		fields := make([]string, 39)
		fields[1], fields[2], fields[3], fields[4], fields[5], fields[6], fields[30] = "测试", code[2:], "11", "10", "10.1", "333", "20261218100503"
		fields[33], fields[34], fields[35], fields[37] = "11.2", "9.9", "11/333/354641", "35"
		q, err := marketTicks([]byte("v_"+code+"=\""+strings.Join(fields, "~")+"\";"), []string{code}, "腾讯")
		if err != nil || q[0].High != 11.2 || q[0].Low != 9.9 || q[0].Amount != 354641 || q[0].Open != 10.1 || (q[0].Volume == 333) != (code == "sh688981") {
			t.Fatal(q, err)
		}
	}
}
