package main

import (
	"context"
	"testing"
	"time"
)

func TestNoticeDeliverySignal(t *testing.T) {
	e := createEngine(t.TempDir())
	r := e.conf.Rules[0]
	r.Popup = false
	r.Notice = "{\"Sound\":true}"
	e.conf.Rules = []Rule{r}
	ev := Event{ID: r.ID, Name: "测试", Code: "sh600000", Price: 12, Time: stamp(now())}
	e.keep([]Event{ev})
	select {
	case <-e.popupReady:
	case <-time.After(time.Second):
		t.Fatal("missing desktop wakeup")
	}
	b := e.handle(context.Background(), command{ID: 21, Action: "popups"}).(popupBatch)
	if b.PopupCount != 1 || b.Events[0] != ev {
		t.Fatal("sound-only event was lost")
	}
	if len(e.takePopups().Events) != 0 {
		t.Fatal("repeated batch")
	}
	e.conf.Rules[0].Notice = ""
	e.keep([]Event{ev})
	if len(e.popups) > 0 || len(e.popupReady) > 0 {
		t.Fatal("muted rule notified desktop")
	}
}
