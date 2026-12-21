package main

import (
	"context"
	"fmt"
	"strings"
	"sync"
	"time"
)

type result struct {
	t   Tick
	src string
}

func batch(ctx context.Context, ids []string, source string, t time.Time, sinaFirst bool, backup string) ([]result, error) {
	srcs := []string{source}
	if source == "自动" {
		srcs = []string{"腾讯", "新浪"}
		if sinaFirst {
			srcs[0], srcs[1] = srcs[1], srcs[0]
		}
	} else if backup != "" && backup != source {
		srcs = append(srcs, backup)
	}
	byID := map[string]result{}
	list := ids
	var err error
	for _, src := range srcs {
		if len(list) == 0 || ctx.Err() != nil {
			break
		}
		// Leave part of a short focus deadline available for the backup feed.
		limit := 5 * time.Second
		if len(srcs) > 1 && src == srcs[0] {
			limit = 3 * time.Second
			if until, ok := ctx.Deadline(); ok {
				limit = min(limit, time.Until(until)/2)
			}
		}
		req, cancel := context.WithTimeout(ctx, limit)
		got, x := quotes(req, list, src)
		cancel()
		if x != nil {
			err = x
			continue
		}
		received := now()
		for _, q := range got {
			if q.At.After(received.Add(5*time.Second)) || q.Price > 1000000 || q.Prev > 1000000 {
				continue
			}
			old, ok := byID[q.Code]
			if !ok || q.At.After(old.t.At) || validTick(q, received) && !validTick(old.t, received) {
				byID[q.Code] = result{q, src}
			}
		}
		if len(srcs) > 1 && src == srcs[0] {
			day, live := expected(t), session(t) != 0
			list = nil
			for _, code := range ids {
				item, ok := byID[code]
				if !ok || live && !validTick(item.t, received) || date(item.t.At) < day {
					list = append(list, code)
				}
			}
		}
	}
	out := make([]result, 0, len(byID))
	for _, v := range byID {
		out = append(out, v)
	}
	return out, err
}
func (e *engine) ingest(items []result, t time.Time) (int, []History, []Event) {
	// lock held by caller; only quotes with increasing time can change a rule.
	fresh := 0
	var saves []History
	var evs []Event
	target := e.target(t)
	prior := e.targets[prevDay(t)]
	if prior == "" {
		prior = prevDay(t)
	}
	for _, item := range items {
		q := item.t
		p := e.stocks[q.Code]
		if p == nil || q.At.Before(p.tick.At) {
			continue
		}
		if validTick(q, t) {
			fresh++
		}
		if q.At.After(e.latest) {
			e.latest = q.At
		}
		duplicate := q.At.Equal(p.tick.At) && p.tick.Price != 0
		if !duplicate {
			p.tick = q
			p.via = item.src
			p.divisions = nil
		}
		if e.paused {
			continue
		}
		if h, ok := p.roll(t, prior); ok {
			saves = append(saves, h)
		}
		if duplicate || !validTick(q, t) {
			continue
		}
		evs = append(evs, p.flowEvents(e.conf, t)...)
		if len(e.conf.combinations) > 0 {
			evs = append(evs, e.comboEvents(p, t, target, false)...)
		}
		if p.end() != target || !p.matched() {
			continue
		}
		for _, r := range e.conf.Rules {
			if event := p.tryRule(r, e.conf); event != nil {
				evs = append(evs, *event)
			}
		}
	}
	return fresh, saves, evs
}
func (e *engine) scan(ctx context.Context) {
	t := now()
	e.Lock()
	if e.scanning || e.paused {
		e.Unlock()
		return
	}
	e.scanning = true
	e.begin = t
	e.progress = 0
	e.reqCount = len(e.names)
	ids := e.orderedIDs(t)
	source, backup := e.conf.Source, e.conf.Backup
	// Pack larger rosters more efficiently without increasing request rate.
	// If the preceding round failed, fall back to short (200-symbol) URLs.
	chunk := scanChunk(len(ids), e.errors)
	e.Unlock()
	overall, cancel := context.WithTimeout(ctx, 60*time.Second)
	defer cancel()
	next := make(chan []string)
	var wg sync.WaitGroup
	count, fresh, done, errs := 0, 0, 0, 0
	perSource := map[string]int{}
	var lastErr error
	var saves []History
	for worker := 0; worker < 2; worker++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			for part := range next {
				e.Lock()
				alt := now().Before(e.sinaUntil)
				e.Unlock()
				items, err := batch(overall, part, source, t, alt, backup)
				cur := now()
				e.Lock()
				if e.paused || e.conf.Source != source || e.conf.Backup != backup {
					cancel()
					e.Unlock()
					return
				}
				if err != nil {
					lastErr = err
				}
				if len(items) == 0 {
					errs++
					if errs >= 6 && count == 0 {
						cancel()
					}
				}
				sina := 0
				for _, x := range items {
					perSource[x.src]++
					if x.src == "新浪" {
						sina++
					}
				}
				if source == "自动" && len(items)*10 >= len(part)*7 && alt == cur.Before(e.sinaUntil) {
					if !alt && sina*10 >= len(part)*7 {
						e.sinaUntil = cur.Add(5 * time.Minute)
						e.note("腾讯行情缺失或过期，暂时改为优先使用新浪，5 分钟后复查。")
					} else if alt && (len(items)-sina)*10 >= len(part)*7 {
						e.sinaUntil = time.Time{}
						e.note("新浪行情覆盖不足，已恢复优先使用腾讯。")
					}
				}
				a, b, c := e.ingest(items, cur)
				fresh += a
				saves = append(saves, b...)
				e.keep(c)
				count += len(items)
				done += len(part)
				e.progress = done
				e.Unlock()
			}
		}()
	}
	func() {
		defer close(next)
		for i := 0; i < len(ids); i += chunk {
			if i > 0 && !sleep(overall, 450*time.Millisecond) {
				return
			}
			select {
			case next <- ids[i:min(i+chunk, len(ids))]:
			case <-overall.Done():
				return
			}
		}
	}()
	wg.Wait()
	finish := now()
	e.Lock()
	e.progress = done
	e.scanning = false
	e.finished = finish
	e.lastScan = t
	e.delay = int(finish.Sub(t).Milliseconds())
	e.received = count
	e.failed = len(ids) - count
	var src []string
	for _, v := range []string{"腾讯", "新浪"} {
		if perSource[v] > 0 {
			src = append(src, fmt.Sprintf("%s %d", v, perSource[v]))
		}
	}
	e.source = strings.Join(src, " / ")
	if !e.paused {
		if count == 0 || session(finish) > 0 && session(t) > 0 && fresh < len(ids)*8/10 {
			e.errors++
			if e.errors <= 2 || e.errors%10 == 0 {
				e.note("行情覆盖异常，返回 %d/%d，时效合格 %d。%s", count, len(ids), fresh, shortErr(lastErr))
			}
		} else {
			if e.errors > 0 {
				e.note("行情恢复，本轮获取 %d 只。", count)
			} else if e.daysDone == 0 || !weekday(t) || session(t) == 0 {
				e.note("已获取 %d/%d 只行情，用时 %.1f 秒。", count, len(ids), float64(e.delay)/1000)
			}
			e.errors = 0
		}

	}
	e.Unlock()
	for _, h := range saves {
		if ctx.Err() != nil {
			break
		}
		e.persistBars(h)
	}
}
func (e *engine) runScans(ctx context.Context) {
	var probes sync.WaitGroup
	defer probes.Wait()
	force := true
	for ctx.Err() == nil {
		n := now()
		e.Lock()
		t := e.lastScan
		live := session(n) > 0
		secondsAfter := n.Sub(t).Seconds()
		needed := force || t.IsZero() || date(n) != date(t) || live && (session(t) != session(n) || secondsAfter >= float64(e.conf.Period)) || weekday(n) && ((seconds(n) >= 54600 && seconds(t) < 54600) || (seconds(n) >= 33300 && seconds(t) < 33300) || (seconds(n) >= 41460 && seconds(t) < 41460))
		if e.errors > 0 && !live && e.errors < 5 && secondsAfter >= float64(60*e.errors) {
			needed = true
		}
		if e.errors >= 2 && live && !force && secondsAfter < float64(min(120, 15<<min(3, e.errors-2))) {
			needed = false
		}
		recovery := 2 * time.Second
		if e.errors > 0 || force {
			recovery = 5 * time.Second
		}
		if !t.IsZero() && n.Sub(e.finished) < recovery && session(n) == session(t) {
			needed = false
		}
		do := !e.paused && needed
		test := do && e.conf.Source == "自动" && e.probeReady == nil && (n.Sub(e.tested) > 5*time.Minute || daySession(n) != e.lastProbe.Session)
		e.Unlock()
		if test {
			probes.Add(1)
			go func() { defer probes.Done(); e.probe(ctx, false) }()
		}
		if do {
			e.scan(ctx)
			force = false
		}
		select {
		case <-ctx.Done():
			return
		case <-e.refresh:
			force = true
		case <-time.After(time.Second):
		}
	}
}

func scanChunk(n, failures int) int {
	if failures > 0 {
		return 200
	}
	return min(300, max(200, (n+19)/20))
}
