package main

import (
	"math"
	"net/url"
	"sort"
	"strconv"
	"strings"
	"time"
)

type PulseRow struct {
	KD, Spike                                     *LowMatch `json:",omitempty"`
	Code, Name, Board, At, FlowAt, Signal, Detail string
	Price, Change, Amount, High, Low              float64
	Net                                           *float64
}
type PulseView struct {
	Bottoms, Spikes, Joint, KDReady, VolReady                                     int
	Matches                                                                       []Stock `json:",omitempty"`
	Date, FlowLast, FlowError                                                     string
	Busy                                                                          bool
	Rows                                                                          []PulseRow
	Total, Page, Rising, Falling, Flat, Inflow, Flows, Quotes, Divs, FlowReceived int
	Amount, Positive, MaxAbs                                                      float64
}

func flowStamp(f FlowQuote) string {
	if seconds(f.At) == 0 {
		return f.Date + " 盘后"
	}
	return stamp(f.At)
}
func (e *engine) pulseView(n time.Time, query url.Values, target string) PulseView {
	v := PulseView{FlowLast: stamp(e.flowLast), Busy: e.flowBusy, FlowError: e.flowError, FlowReceived: e.flowReceived}
	if !e.latest.IsZero() {
		v.Date = date(e.latest)
	}
	if session(n) > 0 {
		v.Date = date(n)
	}
	mode, word, scope := query.Get("hot"), strings.TrimSpace(strings.ToLower(query.Get("find"))), query.Get("scope")
	if mode == "" || v.Date == "" {
		return v
	}
	minNet, _ := strconv.ParseFloat(query.Get("minNet"), 64)
	var rows []PulseRow
	for _, code := range e.names {
		p := e.stocks[code]
		q := p.tick
		if q.Volume <= 0 || q.Prev <= 0 || q.Price <= 0 || date(q.At) != v.Date || session(n) > 0 && !validTick(q, n) {
			continue
		}
		r := PulseRow{Code: p.Code, Name: p.Name, Board: board(code), Price: q.Price, Change: 100 * (q.Price/q.Prev - 1), Amount: q.Amount, High: q.High, Low: q.Low, At: stamp(q.At)}
		if p.hasFlow(n) {
			net := p.flow.Net
			r.Net = &net
			r.FlowAt = flowStamp(p.flow)
		}
		if scope != "" && scope != "全部A股" && r.Board != scope {
			continue
		}
		v.Quotes++
		v.Amount += q.Amount
		if r.Change > 0 {
			v.Rising++
		} else if r.Change < 0 {
			v.Falling++
		} else {
			v.Flat++
		}
		if r.Net != nil {
			v.Flows++
			if *r.Net > 0 {
				v.Inflow++
				v.Positive += *r.Net
			}
		}
		if p.end() >= target && p.matched() {
			kd, spike, kr, vr := p.lowMatches(e.conf.Rules)
			r.KD, r.Spike = kd, spike
			if kr {
				v.KDReady++
			}
			if vr {
				v.VolReady++
			}
			if kd != nil {
				v.Bottoms++
			}
			if spike != nil {
				v.Spikes++
			}
			if kd != nil && spike != nil {
				v.Joint++
			}
		}
		for _, rule := range e.conf.Rules {
			if rule.Kind != "div" || !rule.accepts(p.Stock) || p.end() < target || !p.matched() {
				continue
			}
			d := p.divergence(rule.N)
			if matchesDiv(d, rule.Mode) {
				v.Divs++
				r.Signal = rule.label()
				r.Detail = divText(d)
				break
			}
		}
		if word != "" && !strings.Contains(strings.ToLower(code+r.Name), word) {
			continue
		}
		if minNet > 0 && (r.Net == nil || *r.Net < minNet*10000) {
			continue
		}
		switch mode {
		case "kd":
			if r.KD == nil {
				continue
			}
		case "vol":
			if r.Spike == nil {
				continue
			}
		case "kdvol":
			if r.KD == nil || r.Spike == nil {
				continue
			}
		case "flow":
			if r.Net == nil || *r.Net <= 0 {
				continue
			}
		case "div":
			if r.Signal == "" {
				continue
			}
		case "rise":
			if r.Change <= 0 {
				continue
			}
		default:
			if q.Amount <= 0 {
				continue
			}
		}
		rows = append(rows, r)
	}
	weight := func(row PulseRow) float64 {
		switch mode {
		case "vol", "kdvol":
			return row.Spike.Ratio
		case "flow":
			return *row.Net
		case "rise":
			return row.Change
		}
		return row.Amount
	}
	sort.SliceStable(rows, func(i, j int) bool { return weight(rows[i]) > weight(rows[j]) })
	v.Total = len(rows)
	if query.Get("watch") == "pulse" {
		v.Matches = make([]Stock, 0, len(rows))
		for _, r := range rows {
			v.Matches = append(v.Matches, Stock{Code: r.Code, Name: r.Name})
		}
	}
	page, _ := strconv.Atoi(query.Get("hp"))
	v.Page = max(1, min((v.Total+29)/30, page))
	i := (v.Page - 1) * 30
	v.Rows = append([]PulseRow{}, rows[i:min(i+30, v.Total)]...)
	for _, r := range v.Rows {
		if r.Net != nil {
			v.MaxAbs = max(v.MaxAbs, math.Abs(*r.Net))
		}
	}
	return v
}
