package main

import (
	"context"
	"fmt"
	"math"
	"sort"
	"strings"
	"sync"
	"time"
)

func expected(t time.Time) string {
	if weekday(t) && seconds(t) >= 15*3600+600 {
		return date(t)
	}
	return prevDay(t)
}

// Confirm a holiday gap using at least two liquid symbols. In a network
// outage retain the conservative weekday boundary instead of guessing.
func (e *engine) target(t time.Time) string {
	k := expected(t)
	if d := e.targets[k]; d != "" {
		return d
	}
	return k
}

var anchors = []string{"sh600000", "sz000001", "sh600519"}

func (e *engine) calendar(ctx context.Context, n time.Time) {
	wanted := expected(n)
	found := map[string]int{}
	for _, id := range anchors {
		if ctx.Err() != nil {
			return
		}
		e.Lock()
		p := e.stocks[id]
		paused := e.paused
		cur := ""
		if p != nil {
			cur = p.end()
		}
		e.Unlock()
		if paused {
			return
		}
		if cur == wanted {
			found[wanted]++
			continue
		}
		bars, err := getHistory(ctx, id, false)
		if err != nil {
			continue
		}
		for i := len(bars) - 1; i >= 0; i-- {
			if bars[i].Date <= wanted {
				d := bars[i].Date
				if d == wanted || d >= date(n.AddDate(0, 0, -20)) {
					found[d]++
				}
				break
			}
		}
	}
	e.Lock()
	defer e.Unlock()
	for d, c := range found {
		if c >= 2 && (d == wanted || e.latest.IsZero() || date(e.latest) <= d || date(e.latest) > wanted) {
			e.targets[wanted] = d
			if d != wanted {
				e.note("日线基准经多只样本核对，最近交易日为 %s。", d)
			}
			return
		}
	}
}
func (p *equity) need(target string) bool {
	if p.end() < target || !p.fullBars {
		return true
	}
	if p.tick.Price > 0 && date(p.tick.At) > target && !p.matched() {
		return true
	}
	return false
}
func (p *equity) pickable(t time.Time, target string) bool {
	return p.need(target) && !p.carry && !t.Before(p.retry)
}
func (e *engine) priority(code string) int {
	if contains(e.watched, code) {
		return 0
	}
	if p := e.stocks[code]; p != nil && !p.preferredUntil.IsZero() && p.preferredUntil.After(now()) {
		return 0
	}
	if contains(anchors, code) || code == "sz300750" || code == "sh688981" || code == "bj920211" {
		return 0
	}
	for _, r := range e.conf.Rules {
		if r.Enabled && r.Codes != "" && strings.Contains(r.Codes, code[2:]) {
			return 1
		}
	}
	if p := e.stocks[code]; p.tick.Amount >= 1e9 || p.flow.Net >= 1e8 {
		return 1
	}
	if e.stocks[code].end() != "" {
		return 2
	}
	return 3
}
func (e *engine) fillOne(ctx context.Context, id, target string, backupFirst bool) bool {
	bj := strings.HasPrefix(id, "bj")
	backup := backupFirst && !bj
	bars, err := getHistory(ctx, id, backup)
	if err != nil && !bj && ctx.Err() == nil {
		backup = !backup
		bars, err = getHistory(ctx, id, backup)
	}
	if ctx.Err() != nil {
		return false
	}
	// Never persist the unfinished daily candle. Reconstruct it from the current tick.
	i := sort.Search(len(bars), func(i int) bool { return bars[i].Date > target })
	b := bars[max(0, i-255):i]
	e.Lock()
	p := e.stocks[id]
	if p == nil {
		e.Unlock()
		return false
	}
	p.carry = false
	if err != nil || len(b) == 0 || b[len(b)-1].Date < target {
		p.fails++
		p.retry = now().Add(time.Minute * time.Duration(1<<min(5, p.fails)))
		if err == nil {
			p.retry = now().Add(25 * time.Minute)
			e.Unlock()
			return true
		}
		e.attempts++
		if e.attempts <= 3 || e.attempts%100 == 0 {
			e.note("%s 日线读取失败，稍后重试。%s", p.Name, shortErr(err))
		}
		e.Unlock()
		return false
	}
	h := History{Code: id, Checked: target, Via: historySource(id, backup), Bars: b}
	if p.end() <= target {
		p.setHistory(h)
		if p.tick.Price > 0 && date(p.tick.At) > target && !p.matched() {
			p.retry = now().Add(15 * time.Minute)
		}
		e.daysDone++
		e.Unlock()
		e.persistBars(h)
		return true
	}
	e.Unlock()
	return true
}
func (e *engine) persistBars(h History) {
	if err := storeFile(e.path(h.Code), h); err != nil {
		e.Lock()
		if len(e.log) == 0 || !strings.HasPrefix(e.log[0].Text, "日线缓存") {
			e.note("日线缓存写入失败，请检查磁盘空间。%s", shortErr(err))
		}
		e.Unlock()
	}
}
func (e *engine) historyLoop(ctx context.Context) {
	var pending sync.WaitGroup
	defer pending.Wait()
	e.loadBars(ctx)
	var last string
	var check time.Time
	var lastPrior time.Time
	failures := 0
	backoff := 0
	for ctx.Err() == nil {
		t := now()
		e.Lock()
		if e.paused {
			e.historyStatus = "后台已暂停"
			e.Unlock()
			if !sleep(ctx, time.Second) {
				return
			}
			continue
		}
		if weekday(t) && seconds(t) >= 54600 && seconds(t) < 54690 && (e.finished.IsZero() || date(e.finished) != date(t) || seconds(e.finished) < 54600 || e.scanning) {
			e.historyStatus = "等待收盘快照"
			e.Unlock()
			if !sleep(ctx, 2*time.Second) {
				return
			}
			continue
		}
		if last != expected(t) || t.After(check) {
			last = expected(t)
			check = t.Add(time.Hour)
			e.historyStatus = "核对交易日"
			e.Unlock()
			e.calendar(ctx, t)
			continue
		}
		target := e.target(t)
		var queue [4][]string
		for _, code := range e.names {
			p := e.stocks[code]
			if p.pickable(t, target) {
				j := e.priority(code)
				queue[j] = append(queue[j], code)
			}
		}
		var ids []string
		for _, q := range queue {
			// Interleave markets, so an outage at the Beijing daily source
			// cannot hold up the entire Shanghai/Shenzhen queue.
			sort.SliceStable(q, func(i, j int) bool { return q[i][6:] < q[j][6:] })
			ids = append(ids, q...)
		}
		if len(ids) == 0 {
			e.historyStatus = "已完成本轮检查"
			e.Unlock()
			if !sleep(ctx, 5*time.Second) {
				return
			}
			continue
		}
		e.historyStatus = "后台补齐日线"
		e.Unlock()
		// Bounded jobs; results are checkpointed individually. Rebuild the
		// queue every 30 s so newly selected symbols get priority.
		lastPrior = now()
		const maxConcurrent = 3
		results := make(chan bool, maxConcurrent)
		active := 0
		process := func(ok bool) {
			if ok {
				failures = 0
				backoff = 0
			} else {
				failures++
			}
		}
		interval := 650 * time.Millisecond
		if session(t) != 0 {
			interval = 1200 * time.Millisecond
		}
		tick := time.NewTicker(interval)
		for _, id := range ids {
			if ctx.Err() != nil || time.Since(lastPrior) > 30*time.Second || failures >= 10 {
				break
			}
		spin:
			for {
				select {
				case ok := <-results:
					active--
					process(ok)
				case <-ctx.Done():
					tick.Stop()
					return
				case <-tick.C:
					if active < maxConcurrent {
						break spin
					}
				}
			}
			if failures >= 10 {
				break
			}
			e.Lock()
			if e.paused || target != e.target(now()) {
				e.Unlock()
				break
			}
			p := e.stocks[id]
			if p == nil || !p.pickable(now(), target) {
				e.Unlock()
				continue
			}
			p.carry = true
			backup := p.fails%2 == 1
			if e.conf.DailySource == "同花顺" {
				backup = !backup
			}
			if e.conf.DailySource == "腾讯" {
				backup = false
			}
			active++
			e.Unlock()
			pending.Add(1)
			go func(code string, b bool) {
				defer pending.Done()
				results <- e.fillOne(ctx, code, target, b)
			}(id, backup)
		}
		tick.Stop()
		for active > 0 {
			select {
			case ok := <-results:
				process(ok)
				active--
			case <-ctx.Done():
				return
			}
		}
		if failures >= 10 {
			backoff = min(5, backoff+1)
			failures = 0
			wait := time.Duration(15<<backoff) * time.Second
			e.Lock()
			e.historyStatus = fmt.Sprintf("日线异常，%s 重试", clock(now().Add(wait)))
			e.note("连续多次未能加载日线，降低请求频率，%s 后重试。", wait)
			e.Unlock()
			if !sleep(ctx, wait) {
				return
			}
		}
	}
}

// After a full trading day append the verified closing snapshot, avoiding
// a complete history download the next morning. Do not bridge missing days.
func (p *equity) roll(n time.Time, prior string) (History, bool) {
	t := p.tick
	end := p.end()
	if t.Price <= 0 || t.Volume <= 0 || date(t.At) != date(n) || seconds(t.At) < 54000 || seconds(n) < 54600 || end != prior || end >= date(n) || !p.matched() || math.Abs(t.Price/t.Prev-1) > 0.8 {
		return History{}, false
	}
	h := p.hist
	row := Bar{Date: date(n), Close: t.Price}
	if t.High >= t.Price && t.High <= 1e7 && t.Low > 0 && t.Low <= t.Price && t.Volume <= 1e13 {
		row.High, row.Low, row.Volume = t.High, t.Low, t.Volume
	}
	h.Bars = append(append([]Bar(nil), h.Bars...), row)
	h.Bars = h.Bars[max(0, len(h.Bars)-255):]
	h.Checked = date(n)
	p.setHistory(h)
	return h, true
}
