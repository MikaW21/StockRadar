package main

import (
	"math"
	"time"
)

// A single-stock snapshot extends Row without adding fields to the market table.
// It only reads data the local scanner already has. No keys or chats enter the core.
type inspection struct {
	Row
	Amount, Open, High, Low, MA5, MA10 float64
	Net, VolumeMultiple                *float64
	FlowAt, Through                    string
}

type inspectionResult struct {
	Rows   []inspection
	Events []Event
}

func (r *inspection) addIndicators(p *equity, n time.Time, target string, flowEnabled bool) {
	q := p.tick
	if q.At.IsZero() || q.Price <= 0 || q.Prev <= 0 || q.Volume <= 0 {
		return
	}
	if flowEnabled && p.hasFlow(n) {
		net := p.flow.Net
		r.Net = &net
		r.FlowAt = flowStamp(p.flow)
	}
	if !p.matched() || p.end() < target {
		return
	}
	a := p.calc()
	r.Hist, r.Through = p.hist.Via, a.End
	r.MA5, r.MA10, r.MA = a.ma(q.Price, 5), a.ma(q.Price, 10), a.ma(q.Price, 20)
	// Use only completed sessions before the tick date, including after the
	// scanner has already appended today's close to the cache.
	prior := p.completed()
	if len(prior) < 5 {
		return
	}
	sum := 0.0
	for _, b := range prior[len(prior)-5:] {
		if !(b.Volume > 0 && b.Volume <= 1e13) {
			return
		}
		sum += b.Volume
	}
	ratio := q.Volume / (sum / 5)
	if ratio > 0 && !math.IsInf(ratio, 0) {
		r.VolumeMultiple = &ratio
	}
}
