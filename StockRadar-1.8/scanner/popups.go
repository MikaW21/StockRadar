package main

import (
	"encoding/json"
	"slices"
	"sort"
	"time"
)

const (
	popupLimit = 100
	popupTTL   = 90 // seconds since enqueue, independent of quote timestamps
)

// The outbox is never persisted or populated from the historical event list.
// Group by rule and second so disabling a rule or expiring a burst also removes
// its count. Only the newest 100 in each group can be among the newest 100 overall.
type popupKey struct {
	id string
	at int64
}

type popupBatch struct {
	Events     []Event
	PopupCount int
}

func (s Settings) allowsPopup(id string) bool {
	for _, r := range s.Rules {
		if r.ID == id {
			if !r.Enabled || r.Popup || r.Notice == "" {
				return r.Enabled && r.Popup
			}
			var n struct{ Sound, Speech bool }
			return json.Unmarshal([]byte(r.Notice), &n) == nil && (n.Sound || n.Speech)
		}
	}
	return false
}

func (b *popupBatch) sample(v Event) {
	i := sort.Search(len(b.Events), func(i int) bool {
		x := b.Events[i]
		if x.Time != v.Time {
			return x.Time < v.Time
		}
		if x.Code != v.Code {
			return x.Code > v.Code
		}
		return x.ID > v.ID
	})
	if i == popupLimit {
		return
	}
	if len(b.Events) == popupLimit {
		b.Events = b.Events[:popupLimit-1]
	}
	b.Events = slices.Insert(b.Events, i, v)
}

// Caller holds the engine lock, just as for keep.
func (e *engine) queuePopups(events []Event, at int64) {
	if e.paused {
		return
	}
	for key := range e.popups {
		if key.at > at || at-key.at >= popupTTL {
			delete(e.popups, key)
		}
	}
	allowed := make(map[string]bool)
	for _, v := range events {
		if _, ok := allowed[v.ID]; !ok {
			allowed[v.ID] = e.conf.allowsPopup(v.ID)
		}
		if !allowed[v.ID] {
			continue
		}
		if e.popups == nil {
			e.popups = make(map[popupKey]*popupBatch)
		}
		key := popupKey{v.ID, at}
		b := e.popups[key]
		if b == nil {
			b = &popupBatch{}
			e.popups[key] = b
		}
		b.PopupCount++
		b.sample(v)
	}
	if len(e.popups) > 0 && e.popupReady != nil {
		signal(e.popupReady)
	}
}

func (e *engine) takePopups() popupBatch {
	e.Lock()
	pending, paused := e.popups, e.paused
	e.popups = nil
	e.Unlock()

	out := popupBatch{Events: []Event{}}
	if paused {
		return out
	}
	at := time.Now().Unix()
	for key, b := range pending {
		if key.at > at || at-key.at >= popupTTL {
			continue
		}
		out.PopupCount += b.PopupCount
		for _, v := range b.Events {
			out.sample(v)
		}
	}
	return out
}
