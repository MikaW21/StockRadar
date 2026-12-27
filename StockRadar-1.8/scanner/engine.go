package main

import (
	"context"
	"encoding/json"
	"fmt"
	"math"
	"os"
	"path/filepath"
	"sort"
	"strings"
	"sync"
	"time"
)

type History struct {
	Code, Checked, Via string
	Bars               []Bar
}
type equity struct {
	Stock
	tick           Tick
	via            string
	hist           History
	fullBars       bool
	kd             []kdPoint
	ind            Indicator
	indDay         string
	marks          map[string]*Watch
	flowMarks      map[string]*Watch
	retry          time.Time
	fails          int
	carry          bool
	flow           FlowQuote
	divisions      map[int]Divergence
	preferredUntil time.Time
}

func (p *equity) reset() { p.marks = nil; p.flowMarks = nil }

// Discard partial confirmations on pause, preserving the previous level
// and cooldown. Resuming must not replay a signal that was already shown.
func (p *equity) suspend(rules []Rule) {
	for _, r := range rules {
		var w *Watch
		switch r.Kind {
		case "flow":
			w = p.flowMarks[r.ID]
		case "div", "kd", "vol", "kdvol", "combo":
			w = p.marks[r.ID]
		default:
			delete(p.marks, r.ID)
		}
		if w != nil {
			w.Part = 0
		}
	}
}
func (p *equity) end() string {
	if len(p.hist.Bars) == 0 {
		return ""
	}
	return p.hist.Bars[len(p.hist.Bars)-1].Date
}
func (p *equity) calc() Indicator {
	if p.tick.Price <= 0 {
		return Indicator{}
	}
	dt := date(p.tick.At)
	if dt != p.indDay {
		p.ind = indicator(p.hist.Bars, dt)
		p.indDay = dt
	}
	return p.ind
}
func (p *equity) matched() bool {
	return p.tick.Prev > 0 && p.calc().Close > 0 && math.Abs(p.calc().Close-p.tick.Prev) < 0.01001
}
func (p *equity) setHistory(h History) {
	p.hist = h
	p.kd = nil
	p.fullBars = len(h.Bars) > 0
	for _, b := range h.Bars {
		if b.High <= 0 || b.Low <= 0 {
			p.fullBars = false
			break
		}
	}
	p.divisions = nil
	p.indDay = ""
	p.ind = Indicator{}
	p.retry = time.Time{}
	p.fails = 0
	p.marks = nil
}
func (p *equity) tryRule(r Rule, s Settings) *Event {
	if r.lowRule() {
		return p.tryLow(r, s)
	}
	if r.Kind == "div" {
		return p.tryDivergence(r, s)
	}
	if r.Kind == "flow" || r.Kind == "combo" {
		return nil
	}
	a := p.calc()
	if len(a.Sum) < r.longest() || !r.accepts(p.Stock) {
		return nil
	}
	diff, l, v := a.diff(p.tick.Price, r)
	if v <= 0 {
		return nil
	}
	w := p.watch(r.ID)
	if !w.step(r, p.tick.At, r.met(diff), s.Period) {
		return nil
	}
	return &Event{Time: p.tick.At.Format("2006-01-02 15:04:05"), Code: p.Code, Name: p.Name, Kind: r.Kind, Rule: r.label(), Source: p.via, ID: r.ID, Price: p.tick.Price, Left: l, Right: v, Diff: diff}
}
func (p *equity) watch(id string) *Watch {
	if p.marks == nil {
		p.marks = make(map[string]*Watch)
	}
	w := p.marks[id]
	if w == nil {
		w = &Watch{}
		p.marks[id] = w
	}
	return w
}

type roster struct {
	Stocks  []Stock
	Updated string
}
type notice struct{ When, Text string }
type engine struct {
	imports *importPool
	sync.Mutex
	sourceState
	popupReady                                                              chan bool
	focus                                                                   FocusState
	dir                                                                     string
	conf                                                                    Settings
	names                                                                   []string
	stocks                                                                  map[string]*equity
	events                                                                  []Event
	popups                                                                  map[popupKey]*popupBatch
	eventRevision                                                           uint64
	log                                                                     []notice
	paused, scanning, loading, updating, tray                               bool
	source, rosterDate, rosterSource                                        string
	lastScan, latest, finished, timeRoster, begin                           time.Time
	reqCount, received, progress, failed, errors, delay, attempts, daysDone int
	historyStatus                                                           string
	refresh                                                                 chan bool
	refreshList                                                             chan bool
	flowRefresh                                                             chan bool
	flowBusy                                                                bool
	flowLast                                                                time.Time
	flowError                                                               string
	flowReceived                                                            int
	flush                                                                   chan bool
	targets                                                                 map[string]string
	sinaUntil                                                               time.Time
	writing                                                                 sync.Mutex
}

func readFile(path string, v any) error {
	b, err := os.ReadFile(path)
	if err != nil {
		return err
	}
	return json.Unmarshal(b, v)
}
func storeFile(path string, v any) error {
	b, err := json.Marshal(v)
	if err != nil {
		return err
	}
	tmp, e := os.CreateTemp(filepath.Dir(path), ".tmp-")
	if e != nil {
		return e
	}
	defer os.Remove(tmp.Name())
	_, err = tmp.Write(b)
	er := tmp.Close()
	if err != nil {
		return err
	}
	if er != nil {
		return er
	}
	return os.Rename(tmp.Name(), path)
}
func (e *engine) note(f string, a ...any) {
	n := notice{now().Format("01-02 15:04:05"), fmt.Sprintf(f, a...)}
	e.log = append([]notice{n}, e.log...)
	if len(e.log) > 60 {
		e.log = e.log[:60]
	}
}
func signal(ch chan bool) {
	select {
	case ch <- true:
	default:
	}
}
func (e *engine) applyRoster(list []Stock) {
	stocks := make(map[string]*equity, len(list))
	e.names = nil
	for _, s := range list {
		p := e.stocks[s.Code]
		if p == nil {
			p = &equity{}
		}
		p.Stock = s
		stocks[s.Code] = p
		e.names = append(e.names, s.Code)
	}
	sort.Strings(e.names)
	e.stocks = stocks
}
func createEngine(dir string) *engine {
	e := &engine{dir: dir, conf: defaults(), refresh: make(chan bool, 1), refreshList: make(chan bool, 1), flush: make(chan bool, 1), rosterSource: "内置名单", rosterDate: "2026-12-18", targets: map[string]string{}, loading: true}
	e.flowRefresh = make(chan bool, 1)
	e.popupReady = make(chan bool, 1)
	os.MkdirAll(filepath.Join(dir, "bars"), 0700)
	var s Settings
	err := readFile(filepath.Join(dir, "scanner-settings.json"), &s)
	if err == nil && s.validate() == nil {
		s.Notify, s.Sound = false, false
		e.conf = s
	} else if !os.IsNotExist(err) {
		e.paused = true
		e.note("设置损坏，已暂停。检查规则后手动恢复。")
	}
	if err := readFile(filepath.Join(dir, "events.json"), &e.events); err != nil && !os.IsNotExist(err) {
		e.note("未能读取本地预警记录")
	}
	var l roster
	if readFile(filepath.Join(dir, "roster.json"), &l) == nil && marketCheckRoster(l.Stocks, len(l.Stocks)) == nil && l.Updated >= e.rosterDate {
		e.applyRoster(l.Stocks)
		e.rosterDate = l.Updated
		e.rosterSource = "本地缓存"
		if l.Updated == date(now()) {
			e.timeRoster = now()
		}
	} else {
		e.applyRoster(seedStocks())
	}
	e.note("已加载%s %d 只。正在核对本地日线。", e.rosterSource, len(e.names))
	return e
}
func (e *engine) path(code string) string { return filepath.Join(e.dir, "bars", code+".json") }
func (e *engine) loadBars(ctx context.Context) {
	e.Lock()
	ids := append([]string(nil), e.names...)
	e.Unlock()
	folders := barFolders(e.dir)
	count := 0
	for _, id := range ids {
		if ctx.Err() != nil {
			return
		}
		h, ok := cachedHistory(folders, id)
		if !ok {
			continue
		}
		e.Lock()
		if p := e.stocks[id]; p != nil && len(p.hist.Bars) == 0 {
			p.setHistory(h)
			count++
		}
		e.Unlock()
	}
	e.Lock()
	e.loading = false
	e.note("已恢复 %d 只本地日线，缺失部分将在后台补齐。", count)
	e.Unlock()
}
func (e *engine) configure(s Settings) error {
	s.Notify, s.Sound = false, false
	if err := s.validate(); err != nil {
		return err
	}
	e.Lock()
	defer e.Unlock()
	for i := range s.Rules {
		s.Rules[i].imports = nil
		if s.Rules[i].ImportedOnly {
			s.Rules[i].imports = e.imports
		}
		r := s.Rules[i]
		if !r.Enabled || r.Codes == "" {
			continue
		}
		unchanged := false
		for _, old := range e.conf.Rules {
			if old.Enabled && old.ID == r.ID && old.Scope == r.Scope && old.Codes == r.Codes {
				unchanged = true
				break
			}
		}
		if unchanged {
			continue
		}
		for _, id := range strings.Split(r.Codes, ",") {
			found := ""
			for _, prefix := range []string{"sh", "sz", "bj"} {
				if e.stocks[prefix+id] != nil {
					found = prefix + id
					break
				}
			}
			if found == "" {
				return fmt.Errorf("当前名单中没有 %s，请核对代码或更新名单", id)
			}
			if r.Scope != "全部A股" && r.Scope != board(found) {
				return fmt.Errorf("%s 不在所选板块内，请调整监控范围", id)
			}
		}
	}
	if err := storeFile(filepath.Join(e.dir, "scanner-settings.json"), s); err != nil {
		return fmt.Errorf("无法保存设置，请检查磁盘空间和目录权限")
	}
	old := e.conf
	if s.Source != old.Source || s.Backup != old.Backup {
		e.popups = nil
	}
	// Popup delivery does not change the signal itself. Retain confirmation
	// progress and cooldowns if only that switch changed.
	var resetIDs []string
	for _, r := range old.Rules {
		unchanged := false
		for _, next := range s.Rules {
			next.Popup = r.Popup
			next.Notice, next.Title = r.Notice, r.Title
			if next == r {
				unchanged = true
				break
			}
		}
		if !unchanged {
			resetIDs = append(resetIDs, r.ID)
		}
	}
	for key := range e.popups {
		if !s.allowsPopup(key.id) || contains(resetIDs, key.id) {
			delete(e.popups, key)
		}
	}
	for _, p := range e.stocks {
		if s.Source != old.Source || s.Backup != old.Backup {
			p.reset()
			continue
		}
		for _, id := range resetIDs {
			delete(p.marks, id)
			delete(p.flowMarks, id)
		}
	}
	e.changeSources(s)
	e.conf = s
	e.note("配置已保存。新增或修改的规则从下一次有效报价开始建立基准。")
	if old.Source != s.Source || s.Backup != old.Backup {
		e.sinaUntil = time.Time{}
		signal(e.refresh)
	}
	return nil
}
func (e *engine) saveEvents() {
	e.writing.Lock()
	defer e.writing.Unlock()
	e.Lock()
	items := append([]Event(nil), e.events...)
	e.Unlock()
	if err := storeFile(filepath.Join(e.dir, "events.json"), items); err != nil {
		e.Lock()
		e.note("未能写入预警记录，请检查磁盘空间")
		e.Unlock()
	}
}
func (e *engine) announce(ctx context.Context) {
	for {
		select {
		case <-ctx.Done():
			return
		case <-e.flush:
			if !sleep(ctx, 750*time.Millisecond) {
				return
			}
			e.saveEvents()
		}
	}
}
func (e *engine) keep(events []Event) {
	if len(events) == 0 {
		return
	}
	sort.SliceStable(events, func(i, j int) bool { return events[i].Time > events[j].Time })
	e.queuePopups(events, time.Now().Unix())
	combined := make([]Event, 0, len(events)+len(e.events))
	e.events = append(append(combined, events...), e.events...)
	sort.SliceStable(e.events, func(i, j int) bool { return e.events[i].Time > e.events[j].Time })
	if len(e.events) > 5000 {
		e.events = e.events[:5000]
	}
	// A late quote can insert an alert below the first row, even at the 5,000-row limit.
	e.eventRevision++
	signal(e.flush)
}
func sleep(ctx context.Context, d time.Duration) bool {
	select {
	case <-ctx.Done():
		return false
	case <-time.After(d):
		return true
	}
}
func (e *engine) rosterLoop(ctx context.Context) {
	e.Lock()
	last := e.timeRoster
	e.Unlock()
	var retry time.Time
	for ctx.Err() == nil {
		t := now()
		e.Lock()
		should := !e.paused && (last.IsZero() || date(last) != date(t) || (seconds(last) < 33300 && seconds(t) >= 33300 && weekday(t)) || (!retry.IsZero() && t.After(retry)))
		if should {
			e.updating = true
		}
		e.Unlock()
		if should {
			task, cancel := context.WithTimeout(ctx, 120*time.Second)
			l, src, err := universe(task)
			cancel()
			last = t
			retry = time.Time{}
			e.Lock()
			e.updating = false
			if err != nil || len(l) < len(e.names)*98/100 {
				e.note("名单更新失败，沿用%s %s 共 %d 只。%s", e.rosterDate, e.rosterSource, len(e.names), shortErr(err))
				retry = t.Add(15 * time.Minute)
			} else {
				old := len(e.names)
				e.rosterDate = date(t)
				e.rosterSource = src
				e.applyRoster(l)
				e.timeRoster = now()
				e.note("%s名单已核对，共 %d 只。", src, len(l))
				if storeFile(filepath.Join(e.dir, "roster.json"), roster{l, date(t)}) != nil {
					e.note("本地名单保存失败")
				}
				if old != len(l) {
					signal(e.refresh)
				}
			}
			e.Unlock()
		}
		select {
		case <-ctx.Done():
			return
		case <-time.After(10 * time.Second):
		case <-e.refreshList:
			if time.Since(last) > time.Minute {
				last = time.Time{}
			}
		}
	}
}
func shortErr(err error) string {
	if err == nil {
		return ""
	}
	x := err.Error()
	if strings.Contains(x, "https://") {
		if i := strings.LastIndex(x, "\": "); i >= 0 {
			x = x[i+3:]
		} else {
			return "网络请求失败"
		}
	}
	r := []rune(x)
	return string(r[:min(len(r), 95)])
}
