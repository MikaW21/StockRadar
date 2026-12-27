package main

import (
	"context"
	"encoding/json"
	"fmt"
	"testing"
	"time"
)

func readPopups(t *testing.T, e *engine, want int) []Event {
	t.Helper()
	raw, err := json.Marshal(e.handle(context.Background(), command{Action: "popups"}))
	var got popupBatch
	if err != nil || json.Unmarshal(raw, &got) != nil || got.PopupCount != want ||
		got.Events == nil || len(got.Events) != min(want, popupLimit) {
		t.Fatalf("want %d popups, got %d (%d samples), %v", want, got.PopupCount, len(got.Events), err)
	}
	return got.Events
}

func TestPopupOutbox(t *testing.T) {
	e := createEngine(t.TempDir())
	for _, r := range e.conf.Rules {
		if r.Popup {
			t.Fatal("existing users must opt in per rule")
		}
	}
	r := sigRule("up")
	entry := Event{Time: stamp(sigTime(10, 0, 0)), Code: "sz000001", ID: r.ID, Rule: r.label()}
	e.conf.Rules = []Rule{r}
	e.keep([]Event{entry})
	readPopups(t, e, 0)
	r.Popup = true
	muted, disabled := r, r
	muted.ID, muted.Popup = "muted", false
	disabled.ID, disabled.Enabled = "disabled", false
	cfg := Settings{Period: 30, Source: "自动", Rules: []Rule{r, muted, disabled}}
	if err := e.configure(cfg); err != nil {
		t.Fatal(err)
	}
	readPopups(t, e, 0)
	// Same labels, different IDs. Both disabled rules and unselected rules
	// are excluded. A change in a rule label does not break matching by ID.
	for _, id := range []string{"muted", "disabled", "unknown"} {
		x := entry
		x.ID = id
		e.keep([]Event{x})
	}
	entry.Rule = "示例策略"
	e.keep([]Event{entry})
	e.saveEvents()
	restored := createEngine(e.dir)
	if !restored.conf.Rules[0].Popup || restored.conf.Rules[1].Popup || len(restored.events) != 5 {
		t.Fatal("per-rule settings or event history lost")
	}
	readPopups(t, restored, 0)
	if readPopups(t, e, 1)[0] != entry {
		t.Fatal("wrong rule match")
	}
	readPopups(t, e, 0)
	if len(e.events) != 5 {
		t.Fatal("draining the outbox changed history")
	}
}

func TestPopupLargeBurst(t *testing.T) {
	r := sigRule("up")
	r.Popup = true
	e, _ := sigFixture(r)
	for _, n := range []int{31, 5500} {
		start := sigTime(10, 0, 0)
		events := make([]Event, n)
		for i := range events {
			events[i] = Event{ID: r.ID, Code: fmt.Sprintf("sz%06d", i), Time: stamp(start.Add(time.Duration(i) * time.Second))}
		}
		// The last batch is intentionally late. The history cap and page size
		// do not limit how many signals are counted in a burst.
		e.keep(events[n/2:])
		e.keep(events[:n/2])
		view := e.view(nil)
		if len(view.Events) != 12 {
			t.Fatal("overview changed")
		}
		e.handle(context.Background(), command{Action: "events"})
		for i, v := range readPopups(t, e, n) {
			if v.Time != stamp(start.Add(time.Duration(n-i-1)*time.Second)) {
				t.Fatalf("wrong sample at %d: %v", i, v)
			}
		}
		readPopups(t, e, 0)
	}
}

func TestPopupReconfigureAndPause(t *testing.T) {
	t.Setenv("STOCKRADAR_MARKET_OFFLINE", "")
	r := sigRule("up")
	r.Popup = true
	e, _ := sigFixture(r)
	e.dir = t.TempDir()
	b := r
	b.ID = "second"
	set := func(a Rule) {
		t.Helper()
		if err := e.configure(Settings{Period: 30, Source: "自动", Rules: []Rule{a, b}}); err != nil {
			t.Fatal(err)
		}
	}
	for _, kind := range []string{"mute", "disable", "edit"} {
		set(r)
		e.keep([]Event{{ID: r.ID}, {ID: b.ID}})
		changed := r
		switch kind {
		case "mute":
			changed.Popup = false
		case "disable":
			changed.Enabled = false
		case "edit":
			changed.N++
		}
		set(changed)
		set(r)
		if readPopups(t, e, 1)[0].ID != b.ID {
			t.Fatal("correct batch not preserved after", kind)
		}
	}
	e.keep([]Event{{ID: r.ID}})
	e.handle(context.Background(), command{Action: "pause"})
	e.keep([]Event{{ID: r.ID}})
	e.handle(context.Background(), command{Action: "resume"})
	readPopups(t, e, 0)
	nowSec := time.Now().Unix()
	e.queuePopups([]Event{{ID: r.ID}}, nowSec-popupTTL)
	readPopups(t, e, 0)
	e.queuePopups([]Event{{ID: r.ID}}, nowSec-popupTTL-5)
	e.keep([]Event{{ID: b.ID}})
	if readPopups(t, e, 1)[0].ID != b.ID {
		t.Fatal("stale event replaced fresh signal")
	}
}

func TestPopupSwitchRetainsSignalState(t *testing.T) {
	r := sigRule("up")
	r.Cool = 30
	e, p := sigFixture(r)
	e.dir = t.TempDir()
	step := func(second int, px float64) {
		tick := sigTime(10, 0, second)
		e.keep(sigStep(e, sigQuote(p.Code, tick, px), tick))
	}
	set := func(on bool) {
		t.Helper()
		r.Popup = on
		if err := e.configure(Settings{Period: 30, Source: "自动", Rules: []Rule{r}}); err != nil {
			t.Fatal(err)
		}
	}
	step(0, 9.9)
	set(true)
	step(5, 10.1)
	if readPopups(t, e, 1)[0].Code != p.Code {
		t.Fatal("lost baseline on opt-in")
	}
	set(false)
	set(true)
	step(10, 9.9)
	step(15, 10.1)
	readPopups(t, e, 0)
	if len(e.events) != 1 {
		t.Fatal("cooldown reset by delivery change")
	}
}
