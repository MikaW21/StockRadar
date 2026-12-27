package main

import (
	"fmt"
	"math"
)

// All low signals use completed daily bars plus exactly one provisional daily
// bar. The current low establishes the price extreme. K and D use the last
// traded price as the provisional close, not a synthetic close at the low.
type kdPoint struct{ K, D float64 }

type LowMatch struct {
	Days                                         int
	Average                                      float64
	Title, Detail, Date                          string
	Low, Prior, K, D, PriorK, PriorD, Ratio, Gap float64
}

// Keep a single example per category even if several rules qualify. A joint
// rule contributes to both counters only when its own full test is true.
func (p *equity) lowMatches(rules []Rule) (kd, vol *LowMatch, kdReady, volReady bool) {
	for _, r := range rules {
		if !r.lowRule() || !r.accepts(p.Stock) {
			continue
		}
		x := p.lowReading(r)
		if !x.Ready {
			continue
		}
		kdReady = kdReady || r.useKD()
		volReady = volReady || r.useVolume()
		if !x.Hit {
			continue
		}
		m := &LowMatch{Title: r.label(), Detail: x.detail(r), Date: x.Date, Low: x.Low, Prior: x.Prior, K: x.Current.K, D: x.Current.D, PriorK: x.Past.K, PriorD: x.Past.D, Ratio: x.Ratio, Gap: x.Gap, Days: r.M, Average: x.Average}
		if kd == nil && r.useKD() {
			kd = m
		}
		if vol == nil && r.useVolume() {
			vol = m
		}
		if kd != nil && vol != nil {
			break
		}
	}
	return
}

type lowReading struct {
	Ready, Hit                      bool
	Ago                             int
	Date                            string
	Prior, Low, Gap, Average, Ratio float64
	Past, Current                   kdPoint
}

func (r Rule) lowRule() bool   { return r.Kind == "kd" || r.Kind == "vol" || r.Kind == "kdvol" }
func (r Rule) useKD() bool     { return r.Kind == "kd" || r.Kind == "kdvol" }
func (r Rule) useVolume() bool { return r.Kind == "vol" || r.Kind == "kdvol" }
func (r Rule) level() bool     { return r.Kind == "flow" || r.Kind == "div" || r.lowRule() }

func newLowRules() []Rule {
	return []Rule{
		{ID: token(), Kind: "kd", Scope: "全部A股", Enabled: true, N: 20, Mode: "both", Cool: 30},
		{ID: token(), Kind: "vol", Scope: "全部A股", Enabled: true, N: 20, M: 5, Zone: 3, Band: 1.5, Cool: 30},
	}
}
func addLowRules(s *Settings) int {
	added := 0
	for _, r := range newLowRules() {
		exists := false
		for _, old := range s.Rules {
			if old.Kind == r.Kind {
				exists = true
				break
			}
		}
		if !exists && len(s.Rules) < 24 {
			s.Rules = append(s.Rules, r)
			added++
		}
	}
	return added
}

func (r Rule) lowLabel() string {
	var name string
	if r.useKD() {
		mode := map[string]string{"both": "K 与 D", "either": "K 或 D", "k": "K", "d": "D"}[r.Mode]
		name = fmt.Sprintf("%d 日新低 · %s 底背离", r.N, mode)
		if r.Raise > 0 {
			name += fmt.Sprintf(" ≥ %g 点", r.Raise)
		}
	}
	if r.useVolume() {
		if r.useKD() {
			name += " · "
		} else {
			name = fmt.Sprintf("%d 日", r.N)
		}
		name += fmt.Sprintf("低位 +%g%% 内 · %d 日均量 × %g", r.Zone, r.M, r.Band)
	}
	return name
}

func nextKD(prev kdPoint, prior []Bar, high, low, close float64) kdPoint {
	// KDJ(9,3,3). Start at 50, use the last 8 completed bars and this one.
	for _, b := range prior[len(prior)-8:] {
		high = max(high, b.High)
		low = min(low, b.Low)
	}
	rsv := 50.0
	if high > low {
		rsv = 100 * (close - low) / (high - low)
	}
	k := (2*prev.K + rsv) / 3
	return kdPoint{k, (2*prev.D + k) / 3}
}

func (p *equity) kdSeries() []kdPoint {
	if p.kd != nil {
		return p.kd
	}
	rows := p.hist.Bars
	p.kd = make([]kdPoint, len(rows))
	prev := kdPoint{50, 50}
	for i := 8; i < len(rows); i++ {
		b := rows[i]
		prev = nextKD(prev, rows[:i], b.High, b.Low, b.Close)
		p.kd[i] = prev
	}
	return p.kd
}
func (p *equity) completed() []Bar {
	day := date(p.tick.At)
	b := p.hist.Bars
	for len(b) > 0 && b[len(b)-1].Date >= day {
		b = b[:len(b)-1]
	}
	return b
}
func (p *equity) lowReady(r Rule, b []Bar) bool {
	q := p.tick
	if !p.fullBars || !(q.Price > 0 && q.Low > 0 && q.Low <= q.Price && q.High >= q.Price && q.High <= 1e7 && q.Volume > 0 && q.Volume <= 1e13) || len(b) < r.N || r.N < 5 {
		return false
	}
	if r.useKD() && len(b) < r.N+25 {
		return false
	}
	if r.useVolume() {
		if r.M < 1 || len(b) < r.M {
			return false
		}
		for _, bar := range b[len(b)-r.M:] {
			if !(bar.Volume > 0 && bar.Volume <= 1e13) {
				return false
			}
		}
	}
	return true
}
func (p *equity) lowReading(r Rule) lowReading {
	b := p.completed()
	n := len(b)
	if !p.lowReady(r, b) {
		return lowReading{}
	}
	q := p.tick
	idx := n - 1
	// Break ties in favour of the more recent trough.
	for i := n - 2; i >= n-r.N; i-- {
		if b[i].Low < b[idx].Low {
			idx = i
		}
	}
	prior := b[idx].Low
	out := lowReading{Ready: true, Hit: true, Ago: n - idx, Date: b[idx].Date, Prior: prior, Low: q.Low, Gap: (q.Price/min(prior, q.Low) - 1) * 100}
	if r.useKD() {
		kd := p.kdSeries()
		out.Past = kd[idx]
		out.Current = nextKD(kd[n-1], b, q.High, q.Low, q.Price)
		k := out.Current.K-out.Past.K+1e-9 >= r.Raise
		d := out.Current.D-out.Past.D+1e-9 >= r.Raise
		var rebound float64
		for _, bar := range b[idx+1:] {
			rebound = max(rebound, bar.High)
		}
		match := r.Mode == "both" && k && d || r.Mode == "either" && (k || d) || r.Mode == "k" && k || r.Mode == "d" && d
		separate := r.AllowContinuousLows || (n-idx >= 3 && rebound+1e-9 >= prior*1.01)
		out.Hit = q.Low < prior && separate && match
	}
	if r.useVolume() {
		for _, bar := range b[n-r.M:] {
			out.Average += bar.Volume
		}
		out.Average /= float64(r.M)
		out.Ratio = q.Volume / out.Average
		out.Hit = out.Hit && out.Gap <= r.Zone+1e-9 && out.Ratio+1e-9 >= r.Band
	}
	return out
}
func (d lowReading) detail(r Rule) string {
	message := ""
	if r.useKD() {
		message = fmt.Sprintf("前低 %s %.2f → 今低 %.2f · K %.2f → %.2f · D %.2f → %.2f", d.Date, d.Prior, d.Low, d.Past.K, d.Current.K, d.Past.D, d.Current.D)
	}
	if r.useVolume() {
		if message != "" {
			message += " · "
		}
		message += fmt.Sprintf("距区间低点 +%.2f%% · 累计量为前 %d 日均量的 %.2f 倍", math.Max(0, d.Gap), r.M, d.Ratio)
	}
	return message
}
func (p *equity) tryLow(r Rule, s Settings) *Event {
	if !r.accepts(p.Stock) {
		return nil
	}
	d := p.lowReading(r)
	if !d.Ready {
		if w := p.marks[r.ID]; w != nil {
			w.Part = 0
		}
		return nil
	}
	if !p.watch(r.ID).step(r, p.tick.At, d.Hit, s.Period) {
		return nil
	}
	l, v := d.Low, d.Prior
	if r.Kind == "vol" {
		l, v = p.tick.Volume, d.Average
	}
	return &Event{Time: stamp(p.tick.At), Code: p.Code, Name: p.Name, ID: r.ID, Kind: r.Kind, Rule: r.label(), Price: p.tick.Price,
		Left: l, Right: v, Diff: 100 * (l/v - 1), Source: p.via + " / " + p.hist.Via, Detail: d.detail(r) + " · 日线暂估"}
}
