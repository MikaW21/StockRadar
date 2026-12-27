package main

import (
	"context"
	"errors"
	"fmt"
	"io"
	"net/http"
	"strings"
	"sync/atomic"
	"testing"
	"time"
)

type feedTransport func(*http.Request) (*http.Response, error)

func (f feedTransport) RoundTrip(req *http.Request) (*http.Response, error) { return f(req) }
func TestAutoFallbackDuringRound(t *testing.T) {
	previous := httpc
	defer func() { httpc = previous }()
	var tencent, sina atomic.Int32
	httpc = &http.Client{Transport: feedTransport(func(r *http.Request) (*http.Response, error) {
		if r.URL.Host == "qt.gtimg.cn" {
			tencent.Add(1)
			return nil, errors.New("offline")
		}
		if r.URL.Host != "hq.sinajs.cn" {
			return nil, errors.New("unexpected test host")
		}
		sina.Add(1)
		var b strings.Builder
		tm := now()
		cols := make([]string, 33)
		cols[0], cols[2], cols[3], cols[8], cols[30], cols[31] = "测试", "15", "16", "1000", date(tm), clock(tm)
		for _, id := range strings.Split(strings.TrimPrefix(r.URL.Path, "/list="), ",") {
			fmt.Fprintf(&b, "var hq_str_%s=%q;", id, strings.Join(cols, ","))
		}
		return &http.Response{StatusCode: 200, Body: io.NopCloser(strings.NewReader(b.String())), Header: make(http.Header)}, nil
	})}
	e := createEngine(t.TempDir())
	e.applyRoster(seedStocks()[:601])
	e.scan(context.Background())
	if e.received != 601 || tencent.Load() != 1 || sina.Load() != 4 || e.sinaUntil.Before(now()) {
		t.Fatal(e.received, tencent.Load(), sina.Load(), e.log)
	}
	e.conf.Source = "腾讯"
	e.applyRoster(seedStocks()[:1])
	e.scan(context.Background())
	if e.received != 0 || tencent.Load() != 2 || sina.Load() != 4 || e.errors == 0 {
		t.Fatal("failed to respect manual source")
	}
}
func TestBadCodeCannotExpandScope(t *testing.T) {
	e := createEngine(t.TempDir())
	for _, c := range []string{"，,、", "999999", "000001"} {
		s := defaults()
		s.Rules[0].Scope = "沪市主板"
		s.Rules[0].Codes = c
		if e.configure(s) == nil {
			t.Fatal("accepted invalid filter", c)
		}
	}
	s := defaults()
	s.Rules = nil
	if err := e.configure(s); err != nil || e.conf.Rules == nil {
		t.Fatal("empty list", err)
	}
}
func TestEventOrderingAndWindow(t *testing.T) {
	e := createEngine(t.TempDir())
	for i := 0; i < 3; i++ {
		list := make([]Event, 1900)
		for j := range list {
			list[j] = Event{Code: "sz000001", Time: stamp(sigTime(9, 31, 0).Add(time.Duration(i+3*j) * time.Second))}
		}
		e.keep(list)
	}
	if len(e.events) != 5000 || e.eventRevision != 3 {
		t.Fatal(len(e.events), e.eventRevision)
	}
	for i := 1; i < len(e.events); i++ {
		if e.events[i].Time >= e.events[i-1].Time {
			t.Fatal(i)
		}
	}
}
