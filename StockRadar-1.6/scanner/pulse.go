package main

import (
	"context"
	"fmt"
	"math"
	"time"
)

// Price and flow arrive independently. A single observation of cumulative
// inflow must not be counted again when the price scanner catches up.
func (p *equity) hasFlow(t time.Time) bool {
	f := p.flow
	if f.At.IsZero() || f.Date != date(p.tick.At) || f.Date != date(f.At) || p.tick.Volume <= 0 {
		return false
	}
	return session(t) == 0 || validTick(p.tick, t) && session(f.At) == session(t) && f.Date == date(t) && t.Sub(f.At) >= -5*time.Second && t.Sub(f.At) <= 90*time.Second
}
func (p *equity) flowEvents(s Settings, t time.Time) (out []Event) {
	if s.FlowMode == "关闭" || !validTick(p.tick, t) || !p.hasFlow(t) {
		return
	}
	f := p.flow
	for _, r := range s.Rules {
		if r.Kind != "flow" || !r.accepts(p.Stock) {
			continue
		}
		threshold := r.Band * 1e4
		if p.flowMarks == nil {
			p.flowMarks = map[string]*Watch{}
		}
		if p.flowMarks[r.ID] == nil {
			p.flowMarks[r.ID] = &Watch{}
		}
		if !p.flowMarks[r.ID].step(r, f.At, f.Net >= threshold, s.Period) {
			continue
		}
		out = append(out, Event{Time: stamp(f.At), Code: p.Code, Name: p.Name, ID: r.ID, Kind: r.Kind, Rule: r.label(), Price: p.tick.Price, Left: f.Net, Right: threshold, Diff: 100 * (f.Net/threshold - 1), Source: "东方财富 / " + p.via, Detail: fmt.Sprintf("主力净流入 %.2f 万元 · 股价时间 %s", f.Net/1e4, clock(p.tick.At))})
	}
	return
}
func (e *engine) ingestFlows(items []FlowQuote, t time.Time) {
	if e.paused || e.conf.FlowMode == "关闭" {
		return
	}
	var events []Event
	for _, f := range items {
		p := e.stocks[f.Code]
		if p == nil || !f.At.After(p.flow.At) || f.At.After(t.Add(5*time.Second)) || f.Date != date(f.At) || math.IsNaN(f.Net) || math.IsInf(f.Net, 0) {
			continue
		}
		p.flow = f
		events = append(events, p.flowEvents(e.conf, t)...)
		if len(e.conf.combinations) > 0 {
			events = append(events, e.comboEvents(p, t, e.target(t), true)...)
		}
	}
	e.keep(events)
}

func (p *equity) divergence(n int) Divergence {
	if d, ok := p.divisions[n]; ok {
		return d
	}
	bars := p.hist.Bars
	day := date(p.tick.At)
	for len(bars) > 0 && bars[len(bars)-1].Date >= day {
		bars = bars[:len(bars)-1]
	}
	if len(bars) < n+25 {
		return Divergence{}
	}
	var closes [historyDepth]float64
	for i, b := range bars {
		closes[i] = b.Close
	}
	d, _ := detectDivergence(closes[:len(bars)], p.tick.Price, n, "either")
	if p.divisions == nil {
		p.divisions = map[int]Divergence{}
	}
	p.divisions[n] = d
	return d
}
func matchesDiv(d Divergence, mode string) bool {
	switch mode {
	case "macd":
		return d.MACD
	case "rsi":
		return d.RSIWeak
	case "both":
		return d.MACD && d.RSIWeak
	case "either":
		return d.MACD || d.RSIWeak
	}
	return false
}
func divText(d Divergence) string {
	return fmt.Sprintf("%d 日前高 %.2f · DIF %.3f → %.3f · RSI %.1f → %.1f", d.Ago, d.Peak, d.PrevDIF, d.DIF, d.PrevRSI, d.RSI)
}
func (p *equity) tryDivergence(r Rule, s Settings) *Event {
	if !r.accepts(p.Stock) || len(p.calc().Sum) < r.N+26 {
		return nil
	}
	d := p.divergence(r.N)
	if !p.watch(r.ID).step(r, p.tick.At, matchesDiv(d, r.Mode), s.Period) {
		return nil
	}
	return &Event{Time: stamp(p.tick.At), Code: p.Code, Name: p.Name, ID: r.ID, Kind: r.Kind, Rule: r.label(), Price: p.tick.Price, Left: p.tick.Price, Right: d.Peak, Diff: (p.tick.Price/d.Peak - 1) * 100, Source: p.via + " / " + p.hist.Via, Detail: divText(d) + " · 盘中暂估"}
}

// An independent serial queue prevents a slow flow service from delaying
// price alerts. Finish each batch before the next and back off on outages.
func (e *engine) flowRound(ctx context.Context) (int, int) {
	e.Lock()
	if e.paused || e.flowBusy || e.conf.FlowMode == "关闭" {
		e.Unlock()
		return 0, 0
	}
	e.flowBusy = true
	mode := e.conf.FlowMode
	all := append([]string(nil), e.names...)
	e.Unlock()
	netctx, cancel := context.WithTimeout(ctx, 55*time.Second)
	defer cancel()
	covered := make(map[string]bool, len(all))
	want := make(map[string]bool, len(all))
	for _, id := range all {
		want[id] = true
	}
	accept := func(rows []FlowQuote) {
		t := now()
		e.Lock()
		defer e.Unlock()
		if e.paused || e.conf.FlowMode != mode {
			cancel()
			return
		}
		for _, f := range rows {
			if want[f.Code] && (session(t) == 0 || session(t) == session(f.At) && t.Sub(f.At) <= 90*time.Second) {
				covered[f.Code] = true
			}
		}
		e.ingestFlows(rows, t)
	}
	report := func() error {
		req, stop := context.WithTimeout(netctx, 16*time.Second)
		defer stop()
		return walkReportFlows(req, accept)
	}
	var lastErr error
	if mode != "分批优先" {
		lastErr = report()
	}
	var codes []string
	for _, id := range all {
		if !covered[id] {
			codes = append(codes, id)
		}
	}
	bad := 0
	for i := 0; i < len(codes) && netctx.Err() == nil; i += flowBatchSize {
		if i > 0 && !sleep(netctx, 410*time.Millisecond) {
			break
		}
		e.Lock()
		paused := e.paused || e.conf.FlowMode != mode
		e.Unlock()
		if paused {
			break
		}
		req, stop := context.WithTimeout(netctx, 6*time.Second)
		rows, err := fetchFlows(req, codes[i:min(i+flowBatchSize, len(codes))])
		stop()
		if err != nil {
			lastErr = err
			bad++
			if bad >= 3 {
				break
			}
			continue
		}
		bad = 0
		accept(rows)
	}
	e.Lock()
	paused := e.paused || e.conf.FlowMode != mode
	e.Unlock()
	if mode == "分批优先" && !paused && len(covered) < len(all)*99/100 && netctx.Err() == nil {
		if err := report(); err != nil {
			lastErr = err
		}
	}
	got := len(covered)
	t := now()
	// A dated closing balance has no intraday precision. Only fill after
	// market close, on weekends or before the market opens.
	closing := 0
	if got < len(all)*9/10 && !paused && ctx.Err() == nil && (!weekday(t) || seconds(t) >= 54600 || seconds(t) < 33300) {
		req, stop := context.WithTimeout(ctx, 30*time.Second)
		rows, err := fetchClosingFlows(req)
		stop()
		if err == nil && len(rows) > 0 {
			e.Lock()
			for _, f := range rows {
				if p := e.stocks[f.Code]; p != nil && f.At.After(p.flow.At) && !covered[f.Code] {
					closing++
				}
			}
			e.ingestFlows(rows, now())
			e.Unlock()
		} else if lastErr == nil {
			lastErr = err
		}
	}
	e.Lock()
	defer e.Unlock()
	e.flowBusy = false
	if e.conf.FlowMode != mode {
		return 0, 0
	}
	e.flowLast = now()
	e.flowReceived = got + closing
	oldError := e.flowError
	e.flowError = ""
	if !e.paused && ctx.Err() == nil {
		switch {
		case closing > 0:
			e.flowError = fmt.Sprintf("实时资金源覆盖不足，已用东财盘后数据补充 %d 只。", closing)
		case got < len(all)*9/10:
			e.flowError = fmt.Sprintf("资金源本轮覆盖 %d/%d，只对有效数据提醒。%s", got, len(all), shortErr(lastErr))
		}
		if e.flowError != "" && oldError == "" {
			e.note("%s", e.flowError)
		}
		if e.flowError == "" && oldError != "" {
			e.note("东方财富资金快照已恢复。")
		}
	}
	return got + closing, len(all)
}

func (e *engine) runFlows(ctx context.Context) {
	var last, next time.Time
	failures := 0
	force := true
	for ctx.Err() == nil {
		n := now()
		e.Lock()
		paused, period := e.paused || e.conf.FlowMode == "关闭", e.conf.Period
		e.Unlock()
		changed := date(n) != date(last) || session(n) != session(last) || seconds(n) >= 54600 && seconds(last) < 54600
		if !paused && (force || changed || !n.Before(next)) {
			last = n
			force = false
			got, total := e.flowRound(ctx)
			end := now()
			if got < total*8/10 {
				failures++
				next = end.Add(time.Duration(30<<min(failures-1, 3)) * time.Second)
				if failures >= 4 && session(n) == 0 {
					next = end.Add(30 * time.Minute)
				}
			} else {
				failures = 0
				if session(n) == 0 {
					next = end.Add(24 * time.Hour)
				} else {
					next = n.Add(time.Duration(period) * time.Second)
					if next.Before(end.Add(2 * time.Second)) {
						next = end.Add(2 * time.Second)
					}
				}
			}
		}
		select {
		case <-ctx.Done():
			return
		case <-e.flowRefresh:
			force = true
		case <-time.After(time.Second):
		}
	}
}
