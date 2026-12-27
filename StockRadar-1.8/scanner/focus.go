package main

import (
	"context"
	"math"
	"sort"
	"strings"
	"time"
)

// Accelerating a symbol must never count a repeated quote as a confirmation.
// The common ingestion path checks the original exchange timestamp.
func needsConfirmation(p *equity, t time.Time) bool {
	for _, marks := range []map[string]*Watch{p.marks, p.flowMarks} {
		for _, w := range marks {
			if w.Since != 0 && w.Hit && t.Unix()-w.Last <= 90 && w.Part != 0 {
				return true
			}
		}
	}
	return false
}

func (p *equity) thresholdGap(s Settings, t time.Time) float64 {
	gap := math.Inf(1)
	if !validTick(p.tick, t) {
		return gap
	}
	for _, r := range s.Rules {
		if !r.accepts(p.Stock) {
			continue
		}
		switch r.Kind {
		case "up", "down", "near", "gold", "dead":
			if !p.matched() {
				continue
			}
			d, _, ref := p.calc().diff(p.tick.Price, r)
			if ref <= 0 || r.met(d) {
				continue
			}
			if r.Kind == "near" {
				d = math.Abs(d)
			}
			if r.Kind == "down" || r.Kind == "dead" {
				d = -d
			}
			gap = min(gap, math.Abs(d-r.Band))
		case "flow":
			if s.FlowMode != "关闭" && r.Band > 0 && p.hasFlow(t) && p.flow.Net < r.Band*1e4 {
				// Within 5% of the configured net inflow threshold.
				gap = min(gap, (1-p.flow.Net/(r.Band*1e4))*4)
			}
		}
	}
	return gap
}

func (e *engine) orderedIDs(t time.Time) []string {
	top := e.watched
	if e.conf.Fast {
		top = e.focusIDs(t)
	}
	selected := make(map[string]bool, len(top))
	ids := make([]string, 0, len(e.names))
	for _, id := range top {
		if !selected[id] && e.stocks[id] != nil {
			ids = append(ids, id)
			selected[id] = true
		}
	}
	for _, id := range e.names {
		if !selected[id] {
			ids = append(ids, id)
		}
	}
	return ids
}

func (e *engine) focusIDs(t time.Time) []string {
	var charts, turnover, net []*equity
	type candidate struct {
		code string
		gap  float64
	}
	var pending []*equity
	var near []candidate
	explicit := make(map[string]bool)
	for _, r := range e.conf.Rules {
		if r.Enabled && r.Codes != "" {
			for _, code := range strings.Split(r.Codes, ",") {
				explicit[code] = true
			}
		}
	}
	ids := make([]string, 0, flowBatchSize)
	selected := map[string]bool{}
	add := func(id string) {
		if len(ids) < flowBatchSize && !selected[id] && e.stocks[id] != nil {
			ids = append(ids, id)
			selected[id] = true
		}
	}
	for _, id := range e.watched {
		add(id)
	}
	for _, id := range e.names {
		p := e.stocks[id]
		if needsConfirmation(p, t) {
			pending = append(pending, p)
		} else if gap := p.thresholdGap(e.conf, t); gap <= 0.2 {
			near = append(near, candidate{id, gap})
		}
		if p.preferredUntil.After(t) {
			charts = append(charts, p)
		}
		if p.tick.Amount > 0 && date(p.tick.At) == date(t) {
			turnover = append(turnover, p)
		}
		if p.flow.Net > 0 && p.flow.Date == date(t) {
			net = append(net, p)
		}
	}
	sort.SliceStable(pending, func(i, j int) bool { return pending[i].tick.At.Before(pending[j].tick.At) })
	for _, p := range pending {
		add(p.Code)
	}
	sort.SliceStable(charts, func(i, j int) bool { return charts[i].preferredUntil.After(charts[j].preferredUntil) })
	for _, p := range charts {
		add(p.Code)
	}
	for _, id := range e.names {
		if explicit[id[2:]] {
			for _, r := range e.conf.Rules {
				if r.Codes != "" && r.accepts(e.stocks[id].Stock) {
					add(id)
					break
				}
			}
		}
	}
	sort.SliceStable(near, func(i, j int) bool { return near[i].gap < near[j].gap })
	for _, p := range near {
		add(p.code)
	}
	sort.SliceStable(turnover, func(i, j int) bool { return turnover[i].tick.Amount > turnover[j].tick.Amount })
	sort.SliceStable(net, func(i, j int) bool { return net[i].flow.Net > net[j].flow.Net })
	for i := 0; i < 50; i++ {
		if i < len(turnover) {
			add(turnover[i].Code)
		}
		if i < len(net) {
			add(net[i].Code)
		}
	}
	return ids
}

func (e *engine) runFocus(ctx context.Context) {
	tick := time.NewTicker(time.Second)
	defer tick.Stop()
	var retryFlow, retryPrice time.Time
	var last time.Time
	var errorsFlow, errorsPrice int
	for {
		select {
		case <-ctx.Done():
			return
		case tickTime := <-tick.C:
			if tickTime.Before(last) {
				continue
			}
		}
		t := now()
		if session(t) == 0 {
			continue
		}
		e.Lock()
		if e.paused || !e.conf.Fast {
			e.Unlock()
			continue
		}
		period := e.conf.fastPeriod()
		last = t.Add(period - time.Second/2)
		ids := e.focusIDs(t)
		src, alt := e.conf.Source, t.Before(e.sinaUntil)
		backup, flow := e.conf.Backup, e.conf.FlowMode
		e.Unlock()
		if len(ids) == 0 {
			continue
		}
		request, cancel := context.WithTimeout(ctx, period-400*time.Millisecond)
		done := make(chan int, 1)
		if flow != "关闭" && !t.Before(retryFlow) {
			go func() {
				rows, err := fetchFlows(request, ids)
				cur := now()
				count := 0
				if err == nil {
					e.Lock()
					if e.conf.Fast && !e.paused && e.conf.FlowMode == flow && session(cur) > 0 {
						e.ingestFlows(rows, cur)
						for _, q := range rows {
							if p := e.stocks[q.Code]; p != nil && p.hasFlow(cur) && q.At.Equal(p.flow.At) {
								count++
							}
						}
					}
					e.Unlock()
				}
				done <- count
			}()
		} else {
			done <- -1
		}
		fresh := -1
		if !t.Before(retryPrice) {
			items, _ := batch(request, ids, src, t, alt, backup)
			cur := now()
			e.Lock()
			if e.conf.Fast && !e.paused && src == e.conf.Source && backup == e.conf.Backup && session(cur) > 0 {
				n, _, alerts := e.ingest(items, cur)
				e.keep(alerts)
				fresh = n
			}
			e.Unlock()
		}
		flows := <-done
		cancel()
		// Failed accelerators back off independently of normal market coverage.
		backoff := func(count int, failures *int, until *time.Time) {
			if count < 0 {
				return
			}
			if count > 0 {
				*failures = 0
				*until = time.Time{}
				return
			}
			*failures = min(4, *failures+1)
			*until = t.Add(time.Duration(5<<*failures) * time.Second)
		}
		backoff(fresh, &errorsPrice, &retryPrice)
		backoff(flows, &errorsFlow, &retryFlow)
		e.Lock()
		e.focus = FocusState{At: clock(t), Requested: len(ids), Quotes: max(fresh, 0), Flows: max(flows, 0)}
		e.Unlock()
	}
}

type FocusState struct {
	At                       string
	Requested, Quotes, Flows int
}
