package main

import (
	"context"
	"os"
	"sync"
	"testing"
	"time"
)

func TestIntegratedFeed(t *testing.T) {
	if os.Getenv("STOCKRADAR_ONE_SCAN") != "1" {
		t.Skip("optional one scan")
	}
	dir := t.TempDir()
	e := createEngine(dir)
	ctx, cancel := context.WithTimeout(context.Background(), 95*time.Second)
	defer cancel()
	var wg sync.WaitGroup
	wg.Add(1)
	go func() { defer wg.Done(); e.scan(ctx) }()
	for _, s := range []string{"sh600000", "sh600519", "sh688981", "sz000001", "sz300750", "bj920211", "bj920001", "bj920097"} {
		if !e.fillOne(ctx, s, expected(now()), false) {
			t.Log("missing", s)
		}
	}
	wg.Wait()
	t.Logf("elapsed %d ms requested %d got %d sources %s latest %v", e.delay, len(e.names), e.received, e.source, e.latest)
	if e.received < len(e.names)*9/10 {
		t.Fatal(e.log)
	}
	warnings := 0
	for _, s := range e.names {
		p := e.stocks[s]
		if p.end() != "" {
			t.Logf("%s %s %s: %.2f prev %.2f hist end %s prev %.3f MA20 %.3f", s, p.Name, p.via, p.tick.Price, p.tick.Prev, p.end(), p.calc().Close, p.calc().ma(p.tick.Price, 20))
			if !p.matched() && len(p.hist.Bars) > 1 {
				warnings++
			}
		}
	}
	if warnings > 0 {
		t.Errorf("%d prev mismatch", warnings)
	}
}
