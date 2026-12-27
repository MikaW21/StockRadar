package main

import (
	"encoding/json"
	"fmt"
	"regexp"
	"strings"
	"time"
)

// Store the expression as text in the wire format to keep Rule comparable.
// Parse it once on configuration, never on the hot path for each symbol.
type comboCondition struct {
	Kind  string
	N     int
	Value float64
}

var comboTime = regexp.MustCompile("^[0-2][0-9]:[0-5][0-9]$")

func (r Rule) monitors(t time.Time) bool {
	if r.Begin == "" && r.End == "" {
		return true
	}
	local := t.In(cst).Format("15:04")
	return r.Begin <= local && local <= r.End
}

func (r Rule) parseCombo() ([]comboCondition, error) {
	var rows []comboCondition
	if r.Title == "" || r.Mode != "all" && r.Mode != "any" {
		return nil, fmt.Errorf("请填写组合名称并选择全部或任意满足")
	}
	if len(r.Combo) > 4096 || json.Unmarshal([]byte(r.Combo), &rows) != nil || len(rows) < 1 || len(rows) > 8 {
		return nil, fmt.Errorf("每个组合需要 1 至 8 条有效条件")
	}
	for i, c := range rows {
		ok := false
		switch c.Kind {
		case "above", "below", "cross":
			ok = c.N >= 2 && c.N <= 250
		case "break":
			ok = c.N >= 2 && c.N <= 250
		case "kd":
			ok = c.N >= 5 && c.N <= 120
		case "volume":
			ok = c.N >= 2 && c.N <= 60 && c.Value >= 0.01 && c.Value <= 100
		case "gain", "limit":
			ok = c.Value >= -100 && c.Value <= 1000
		case "net", "amount":
			ok = c.Value >= 0.01 && c.Value <= 10000000
		case "price", "ceiling":
			ok = c.Value >= 0.01 && c.Value <= 1000000
		case "macd":
			ok = true
		}
		if !ok {
			return nil, fmt.Errorf("%s 的第 %d 条条件超出范围", r.Title, i+1)
		}
	}
	return rows, nil
}

// MACD(12,26,9). Only completed daily closes enter the previous day's
// baseline. Apply the current tick as a single provisional daily close.
func macdCross(b []Bar, price float64) bool {
	fast, slow, signal := b[0].Close, b[0].Close, 0.0
	for _, row := range b[1:] {
		fast += (row.Close - fast) * 2 / 13
		slow += (row.Close - slow) * 2 / 27
		signal += (fast - slow - signal) * 2 / 10
	}
	if fast-slow > signal+1e-9 {
		return false
	}
	fast += (price - fast) * 2 / 13
	slow += (price - slow) * 2 / 27
	return fast-slow > signal+1e-9
}

// Presence and match are separate: absent inputs must never pass a test
// (for example, missing volume is not zero). Coverage does not run MACD.
func (p *equity) condition(c comboCondition, history, flow, coverage bool) (bool, bool) {
	q := p.tick
	if q.Price <= 0 || q.Prev <= 0 || q.Volume <= 0 {
		return false, false
	}
	switch c.Kind {
	case "gain":
		return true, 100*(q.Price/q.Prev-1)+1e-9 >= c.Value
	case "limit":
		return true, 100*(q.Price/q.Prev-1) <= c.Value+1e-9
	case "price":
		return true, q.Price >= c.Value
	case "ceiling":
		return true, q.Price <= c.Value
	case "amount":
		return q.Amount > 0, q.Amount >= c.Value*1e4
	case "net":
		return flow, p.flow.Net >= c.Value*1e4
	}
	if !history {
		return false, false
	}
	b := p.completed()
	n := len(b)
	switch c.Kind {
	case "above", "below", "cross":
		ma := p.calc().ma(q.Price, c.N)
		if ma <= 0 {
			return false, false
		}
		if c.Kind == "above" {
			return true, q.Price > ma+1e-9
		}
		if c.Kind == "below" {
			return true, q.Price+1e-9 < ma
		}
		if n < c.N {
			return false, false
		}
		yesterday := p.calc().Sum[c.N] / float64(c.N)
		return true, b[n-1].Close <= yesterday+1e-9 && q.Price > ma+1e-9
	case "volume":
		if n < c.N {
			return false, false
		}
		sum := 0.0
		for _, row := range b[n-c.N:] {
			if row.Volume <= 0 {
				return false, false
			}
			sum += row.Volume
		}
		return true, q.Volume*float64(c.N)+1e-9 >= sum*c.Value
	case "break":
		if n < c.N || !p.fullBars {
			return false, false
		}
		if coverage {
			return true, false
		}
		for _, row := range b[n-c.N:] {
			if row.High >= q.Price {
				return true, false
			}
		}
		return true, true
	case "macd":
		if n < 35 {
			return false, false
		}
		return true, !coverage && macdCross(b, q.Price)
	case "kd":
		kd := Rule{Kind: "kd", N: c.N, Mode: "both"}
		if coverage {
			return p.lowReady(kd, b), false
		}
		reading := p.lowReading(kd)
		return reading.Ready, reading.Hit
	}
	return false, false
}

func (c comboCondition) caption() string {
	switch c.Kind {
	case "above":
		return fmt.Sprintf("高于 MA%d", c.N)
	case "below":
		return fmt.Sprintf("低于 MA%d", c.N)
	case "cross":
		return fmt.Sprintf("日线上穿 MA%d", c.N)
	case "volume":
		return fmt.Sprintf("累计量 ≥ %d 日均量 × %g", c.N, c.Value)
	case "break":
		return fmt.Sprintf("突破前 %d 日最高价", c.N)
	case "gain":
		return fmt.Sprintf("涨跌幅 ≥ %g%%", c.Value)
	case "limit":
		return fmt.Sprintf("涨跌幅 ≤ %g%%", c.Value)
	case "net":
		return fmt.Sprintf("主力净流入 ≥ %g 万元", c.Value)
	case "amount":
		return fmt.Sprintf("成交额 ≥ %g 万元", c.Value)
	case "price":
		return fmt.Sprintf("价格 ≥ %g 元", c.Value)
	case "ceiling":
		return fmt.Sprintf("价格 ≤ %g 元", c.Value)
	case "macd":
		return "MACD 日线金叉"
	case "kd":
		return fmt.Sprintf("%d 日 KD 底背离", c.N)
	}
	return ""
}

func (p *equity) comboReady(r Rule, s Settings, t time.Time, history bool) bool {
	rows := s.combinations[r.ID]
	if len(rows) == 0 || !r.accepts(p.Stock) {
		return false
	}
	any := r.Mode == "any"
	for _, c := range rows {
		flow := c.Kind == "net" && s.FlowMode != "关闭" && p.hasFlow(t)
		ready, _ := p.condition(c, history, flow, true)
		if ready == any {
			return any
		}
	}
	return !any
}

// ALL advances the confirmation clock only as fast as its slowest feed.
// ANY advances on the newest matching input. Repeated polls of the same
// price or flow sample cannot satisfy a confirmation interval by themselves.
func (e *engine) comboEvents(p *equity, t time.Time, target string, flowOnly bool) []Event {
	if e.paused || !validTick(p.tick, t) {
		return nil
	}
	var out []Event
	history := p.end() == target && p.matched()
	for _, r := range e.conf.Rules {
		rows := e.conf.combinations[r.ID]
		if len(rows) == 0 || !r.accepts(p.Stock) {
			continue
		}
		any := r.Mode == "any"
		at, newest := time.Time{}, time.Time{}
		matched, ready := 0, 0
		usesFlow := false
		for _, c := range rows {
			sample := p.tick.At
			net := c.Kind == "net"
			flow := false
			if net {
				usesFlow = true
				sample = p.flow.At
				flow = e.conf.FlowMode != "关闭" && p.hasFlow(t)
			}
			available, condition := p.condition(c, history, flow, false)
			if !available || !r.monitors(sample) {
				continue
			}
			ready++
			if !condition {
				continue
			}
			matched++
			if sample.After(newest) {
				newest = sample
			}
			if at.IsZero() || any && sample.After(at) || !any && sample.Before(at) {
				at = sample
			}
		}
		if flowOnly && !usesFlow {
			continue
		}
		if ready == 0 || !any && ready != len(rows) {
			if w := p.marks[r.ID]; w != nil {
				w.Part = 0
			}
			continue
		}
		hit := matched > 0 && (any || matched == len(rows))
		if !hit {
			// A new negative observation from either feed breaks confirmation,
			// even if its timestamp trails the other feed. Keep the cooldown.
			if w := p.marks[r.ID]; w != nil {
				*w = Watch{Fired: w.Fired}
			}
			continue
		}
		w := p.watch(r.ID)
		// Start at the last input to arrive. Starting at the oldest tick
		// could backdate confirmation by up to a full scan interval.
		if w.Last == 0 || w.Part != session(newest) || newest.Unix()-w.Last > int64(max(90, e.conf.Period*2+10)) {
			at = newest
		}
		if !w.step(r, at, true, e.conf.Period) {
			continue
		}
		detail := make([]string, 0, matched)
		flowHit := false
		for _, c := range rows {
			flow := c.Kind == "net" && e.conf.FlowMode != "关闭" && p.hasFlow(t) && r.monitors(p.flow.At)
			ok, met := p.condition(c, history, flow, false)
			if ok && met && (c.Kind == "net" || r.monitors(p.tick.At)) {
				detail = append(detail, c.caption())
				flowHit = flowHit || c.Kind == "net"
			}
		}
		via := p.via
		if flowHit {
			via += " / 东方财富"
		}
		out = append(out, Event{Time: stamp(at), ID: r.ID, Name: p.Name, Code: p.Code, Kind: r.Kind,
			Price: p.tick.Price, Rule: r.label(), Source: via, Detail: strings.Join(detail, " · ")})
	}
	return out
}
