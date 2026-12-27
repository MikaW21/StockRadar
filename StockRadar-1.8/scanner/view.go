package main

import (
	"math"
	"net/url"
	"sort"
	"strconv"
	"strings"
	"time"
)

type Row struct {
	Code, Name, Board, At, Via, Status, Hist string
	Price, Prev, MA, Change, Gap             float64
	Values                                   []float64
}
type overview struct {
	BookID                                                                                                            string
	FlowReady                                                                                                         int
	FullBars                                                                                                          int
	EventRevision                                                                                                     uint64
	Matches                                                                                                           []Stock `json:",omitempty"`
	Focus                                                                                                             FocusState
	Pulse                                                                                                             PulseView
	Now, Session, Last, Latest, Source, History, Target, StockDate, StockSource                                       string
	Total, Received, Fresh, Cached, Ready, Active, DayEvents, Failures, Done, Elapsed, Missing, Problems, Page, Count int
	Scanning, Updating, Paused, Tray, Live                                                                            bool
	Config                                                                                                            Settings
	Covered                                                                                                           []int
	Rows                                                                                                              []Row
	Events                                                                                                            []Event
	Logs                                                                                                              []notice
	ByBoard                                                                                                           map[string]int
}

func stamp(t time.Time) string {
	if t.IsZero() {
		return ""
	}
	return t.In(cst).Format("2006-01-02 15:04:05")
}
func daySession(t time.Time) string {
	if !weekday(t) {
		return "周末休市"
	}
	if session(t) > 0 {
		return "盘中时段"
	}
	if seconds(t) < 34200 {
		return "开盘前"
	}
	if seconds(t) < 46800 {
		return "午间休市"
	}
	return "收盘后"
}
func (e *engine) view(query url.Values) overview {
	n := now()
	e.Lock()
	defer e.Unlock()
	target := e.target(n)
	live := session(n) != 0
	state := overview{Now: stamp(n), Session: daySession(n), Last: stamp(e.finished), Latest: stamp(e.latest), Source: e.source, History: e.historyStatus, Target: target, StockDate: e.rosterDate, StockSource: e.rosterSource, Total: len(e.names), Received: e.received, Failures: e.errors, Done: e.progress, Elapsed: e.delay, Missing: e.failed, Problems: e.attempts, Scanning: e.scanning, Updating: e.updating, Paused: e.paused, Tray: e.tray, Live: live, Config: e.conf, Logs: e.log, ByBoard: map[string]int{}, Covered: make([]int, len(e.conf.Rules))}
	for _, ev := range e.events {
		if strings.HasPrefix(ev.Time, date(n)) {
			state.DayEvents++
		}
	}
	state.Events = e.events[:min(12, len(e.events))]
	state.EventRevision = e.eventRevision
	state.Pulse = e.pulseView(n, query, target)
	state.Focus = e.focus
	if e.imports != nil {
		state.BookID = e.imports.id
	}
	ma, _ := strconv.Atoi(query.Get("ma"))
	if ma < 2 || ma > 250 {
		ma = 20
	}
	scope, filter, word := query.Get("board"), query.Get("filter"), strings.ToLower(strings.TrimSpace(query.Get("q")))
	items := make([]Row, 0, len(e.names))
	for _, id := range e.names {
		p := e.stocks[id]
		q := p.tick
		sector := board(id)
		state.ByBoard[sector]++
		fresh := validTick(q, n)
		if fresh {
			state.Fresh++
		}
		flowReady := e.conf.FlowMode != "关闭" && p.hasFlow(n) && date(q.At) == state.Pulse.Date
		if flowReady {
			state.FlowReady++
		}
		updated := p.end() >= target
		if updated {
			state.Cached++
			if p.fullBars {
				state.FullBars++
			}
		}
		a := p.calc()
		match := updated && p.matched()
		ready := false
		for i, r := range e.conf.Rules {
			ok := match && len(a.Sum) >= r.longest()
			if r.lowRule() {
				ok = match && p.lowReady(r, p.completed())
			}
			if r.Kind == "flow" {
				ok = flowReady
			}
			if r.Kind == "div" {
				ok = match && len(a.Sum) >= r.N+26
			}
			if r.Kind == "combo" {
				ok = p.comboReady(r, e.conf, n, match)
			}
			if ok && r.accepts(p.Stock) {
				state.Covered[i]++
				ready = true
			}
		}
		if ready {
			state.Ready++
			if fresh && !e.paused {
				state.Active++
			}
		}
		if scope != "" && scope != "全部A股" && sector != scope || word != "" && !strings.Contains(strings.ToLower(id+p.Name), word) {
			continue
		}
		if filter == "imported" && (e.imports == nil || !e.imports.members[id]) {
			continue
		}
		if filter == "ready" && !ready || filter == "missing" && ready || filter == "live" && !fresh {
			continue
		}
		row := Row{Code: id, Name: p.Name, Board: sector, At: stamp(q.At), Price: q.Price, Prev: q.Prev, Via: p.via, Hist: p.hist.Via}
		if q.Prev > 0 {
			row.Change = (q.Price/q.Prev - 1) * 100
		}
		if match {
			row.MA = a.ma(q.Price, ma)
		}
		if row.MA > 0 {
			row.Gap = (q.Price/row.MA - 1) * 100
		}
		switch {
		case q.Price <= 0:
			row.Status = "暂无报价"
		case q.Volume <= 0:
			row.Status = "无成交"
		case live && !fresh:
			row.Status = "行情过期"
		case ready && e.paused:
			row.Status = "暂停中"
		case ready && live:
			row.Status = "监测中"
		case ready:
			row.Status = "已就绪"
		case !updated && p.carry:
			row.Status = "拉取日线"
		case !updated && !p.retry.IsZero():
			row.Status = "等待复核"
		case !updated:
			row.Status = "待补日线"
		case len(a.Sum) == 0:
			row.Status = "缺少历史"
		case !match:
			row.Status = "昨收不符"
		default:
			row.Status = "规则外"
			for _, r := range e.conf.Rules {
				if r.accepts(p.Stock) {
					row.Status = "样本不足"
					break
				}
			}
		}
		items = append(items, row)
	}
	val := func(v Row) float64 {
		switch query.Get("sort") {
		case "price":
			return v.Price
		case "change":
			return v.Change
		case "ma":
			return v.MA
		case "gap":
			return v.Gap
		case "distance":
			return math.Abs(v.Gap)
		}
		return 0
	}
	quality := func(v Row) int {
		if v.Price == 0 {
			return 3
		}
		if query.Get("sort") == "ma" || query.Get("sort") == "gap" || query.Get("sort") == "distance" {
			if v.MA <= 0 {
				return 2
			}
		}
		if query.Get("sort") == "" && v.MA == 0 {
			return 1
		}
		return 0
	}
	down := query.Get("order") != "asc"
	sort.SliceStable(items, func(i, j int) bool {
		a, b := items[i], items[j]
		if quality(a) != quality(b) {
			return quality(a) < quality(b)
		}
		if query.Get("sort") == "code" {
			if down {
				return a.Code > b.Code
			}
			return a.Code < b.Code
		}
		x, y := val(a), val(b)
		if down {
			return x > y
		}
		return x < y
	})
	state.Count = len(items)
	// Keep the export in precisely the same order as the list, before the
	// 30-row page is taken. Only include codes and names on explicit request.
	if query.Get("watch") == "market" {
		state.Matches = make([]Stock, 0, len(items))
		for _, r := range items {
			state.Matches = append(state.Matches, Stock{Code: r.Code, Name: r.Name})
		}
	}
	page, _ := strconv.Atoi(query.Get("page"))
	page = max(1, min((len(items)+29)/30, page))
	state.Page = page
	start := (page - 1) * 30
	state.Rows = append([]Row{}, items[start:min(len(items), start+30)]...)
	for i, r := range state.Rows {
		p := e.stocks[r.Code]
		bars := p.hist.Bars
		if len(bars) == 0 || p.tick.Price == 0 || !p.matched() {
			continue
		}
		for _, b := range bars[max(0, len(bars)-20):] {
			if b.Date < r.At[:10] {
				state.Rows[i].Values = append(state.Rows[i].Values, b.Close)
			}
		}
		state.Rows[i].Values = append(state.Rows[i].Values, r.Price)
	}
	return state
}
