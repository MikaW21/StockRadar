package main

import (
	"encoding/json"
	"fmt"
	"net/url"
	"strings"
	"testing"
)

func TestWatchMarketPagesAndSnapshot(t *testing.T) {
	e := createEngine(t.TempDir())
	list := []Stock{{"sh600519", "同名"}, {"bj920001", "同名"}, {"sz000001", "其他"}}
	for i := 2; i <= 74; i++ {
		list = append(list, Stock{fmt.Sprintf("sz%06d", i), "同名"})
	}
	e.applyRoster(list)
	q := url.Values{"board": {"深市主板"}, "q": {" 同名 "}, "sort": {"code"}, "order": {"desc"}, "page": {"2"}}
	poll := e.view(q)
	bytes, _ := json.Marshal(poll)
	if poll.Count != 73 || len(poll.Rows) != 30 || strings.Contains(string(bytes), "\"Matches\"") {
		t.Fatal("normal poll must stay paginated", poll.Count)
	}
	q.Set("watch", "market")
	snap := e.view(q)
	if len(snap.Matches) != 73 || snap.Pulse.Matches != nil {
		t.Fatal("incorrect export scope", len(snap.Matches))
	}
	for i, r := range snap.Matches {
		if r.Code != fmt.Sprintf("sz%06d", 74-i) || r.Name != "同名" {
			t.Fatal(i, r)
		}
	}
	for i, r := range poll.Rows {
		if r.Code != snap.Matches[30+i].Code || r.Name != snap.Matches[30+i].Name {
			t.Fatal("order differs from visible page", i, r)
		}
	}
	e.stocks["sz000074"].Name = "更名"
	if snap.Matches[0].Name != "同名" || e.view(q).Count != 72 {
		t.Fatal("export changed after refresh")
	}
	q.Set("q", "无匹配")
	none := e.view(q)
	if len(none.Matches) != 0 || none.Count != 0 || len(none.Rows) != 0 {
		t.Fatal("empty search must not export all stocks")
	}
}

func TestWatchPulseOrderAndThreshold(t *testing.T) {
	n := sigTime(10, 0, 0)
	e, _ := sigFixture(extraRules()[0])
	var list []Stock
	for i := 1; i <= 65; i++ {
		list = append(list, Stock{fmt.Sprintf("sh60%04d", i), "样本"})
	}
	e.applyRoster(append(list, Stock{"sz000001", "样本"}, Stock{"sh600080", "其他"}))
	e.latest = n
	for i, code := range e.names {
		p := e.stocks[code]
		p.tick = sigQuote(code, n, 11).t
		p.tick.Amount = float64(100-i) * 1e7
		p.flow = testFlow(code, n, float64(i+1)*1e7)
	}
	q := url.Values{"hot": {"flow"}, "hp": {"2"}, "find": {"样本"}, "scope": {"沪市主板"}, "minNet": {"30000"}}
	poll := e.pulseView(n, q, expected(n))
	if poll.Total != 36 || len(poll.Rows) != 6 || poll.Matches != nil {
		t.Fatal(poll.Total, len(poll.Rows))
	}
	q.Set("watch", "pulse")
	snap := e.pulseView(n, q, expected(n))
	if len(snap.Matches) != 36 {
		t.Fatal(len(snap.Matches))
	}
	for i, r := range snap.Matches {
		if r.Code != fmt.Sprintf("sh60%04d", 65-i) || r.Name != "样本" {
			t.Fatal(i, r)
		}
	}
	for i, r := range poll.Rows {
		if r.Code != snap.Matches[30+i].Code {
			t.Fatal("page does not match snapshot", i)
		}
	}
	q.Set("hot", "amount")
	amount := e.pulseView(n, q, expected(n))
	if len(amount.Matches) != 36 || amount.Matches[0].Code != "sh600030" || snap.Matches[0].Code != "sh600065" {
		t.Fatal("sort or threshold mismatch")
	}
	q.Set("watch", "market")
	if e.pulseView(n, q, expected(n)).Matches != nil {
		t.Fatal("wrong list returned")
	}
}

func TestWatchLateAlertRefresh(t *testing.T) {
	e := createEngine(t.TempDir())
	e.applyRoster([]Stock{{"sz000001", "甲"}, {"sh600519", "乙"}})
	first := Event{Code: "sz000001", Name: "甲", Time: "2026-12-18 10:02:00"}
	late := Event{Code: "sh600519", Name: "乙", Time: "2026-12-18 10:01:00"}
	for i := 0; i < 4999; i++ {
		e.events = append(e.events, Event{Code: "sz000001", Time: "2026-12-18 10:00:00"})
	}
	e.keep([]Event{first})
	before := e.view(nil)
	e.keep([]Event{late})
	after := e.view(nil)
	if len(e.events) != 5000 || before.Events[0] != after.Events[0] || after.Events[1] != late || after.EventRevision <= before.EventRevision {
		t.Fatal("late alert must refresh the list even with the same first row and length")
	}
	e.keep(nil)
	if e.view(nil).EventRevision != after.EventRevision {
		t.Fatal("empty update should not request a new list")
	}
}
