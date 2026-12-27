package main

import (
	"testing"
	"time"
)

func TestInspectionEvidence(t *testing.T) {
	at := time.Date(2026, 12, 18, 10, 30, 0, 0, cst)
	p := &equity{Stock: Stock{"sh600000", "样本"}}
	p.tick = Tick{Code: p.Code, Prev: 10, Price: 11, At: at, Volume: 2300}
	p.flow = FlowQuote{At: at.Add(-time.Second), Date: date(at), Net: -123456}
	h := History{Via: "测试"}
	for i := 20; i > 0; i-- {
		h.Bars = append(h.Bars, Bar{Date: date(at.AddDate(0, 0, -i)), Close: 10, Volume: 1000})
	}
	h.Bars = append(h.Bars, Bar{Date: date(at), Close: 11, Volume: 99999})
	p.setHistory(h)
	var row inspection
	row.addIndicators(p, at, date(at), true)
	if row.MA5 != 10.2 || row.MA10 != 10.1 || row.MA != 10.05 || row.Through != "2026-12-17" ||
		row.VolumeMultiple == nil || *row.VolumeMultiple != 2.3 || row.Net == nil || *row.Net != -123456 || row.FlowAt != stamp(p.flow.At) {
		t.Fatalf("inconsistent snapshot: %+v", row)
	}
	var off, stale, partial, mismatched inspection
	off.addIndicators(p, at, date(at), false)
	stale.addIndicators(p, at.Add(5*time.Minute), "2026-12-21", true)
	if off.Net != nil || stale.Net != nil || stale.MA != 0 || stale.VolumeMultiple != nil {
		t.Fatal("stale or disabled data leaked into inspection")
	}
	h.Bars[len(h.Bars)-2].Volume = 0
	p.setHistory(h)
	partial.addIndicators(p, at, date(at), true)
	p.tick.Prev = 9
	mismatched.addIndicators(p, at, date(at), true)
	if partial.VolumeMultiple != nil || partial.MA <= 0 || mismatched.MA != 0 {
		t.Fatal("missing volume or inconsistent prices not handled")
	}
}

func TestInspectionKeepsQuoteAndEventSeparate(t *testing.T) {
	e := createEngine(t.TempDir())
	code := e.names[0]
	at := time.Date(2026, 12, 18, 10, 30, 0, 0, cst)
	e.stocks[code].tick = Tick{Code: code, At: at, Price: 10, Prev: 9, Open: 9.1, Low: 9.05, High: 10.12, Amount: 1234}
	e.events = []Event{{Code: e.names[1]}, {Code: code, Time: "2026-12-17 10:30:00"}}
	snap := e.inspect(code).(inspectionResult)
	if len(snap.Rows) != 1 || snap.Rows[0].At != stamp(at) || snap.Rows[0].Open != 9.1 ||
		snap.Rows[0].Amount != 1234 || len(snap.Events) != 1 || snap.Events[0].Time != e.events[1].Time {
		t.Fatalf("wrong quote or event: %+v", snap)
	}
}
