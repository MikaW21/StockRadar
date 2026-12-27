package main

import (
	"context"
	"fmt"
	"os"
	"sort"
	"strings"
	"time"
)

// Zero values preserve the 1.3 behaviour of explicitly selected quote services.
type SourceOptions struct {
	Backup, DailySource, MinuteSource, FlowMode string
	FastSeconds                                 int
}

func (s *SourceOptions) validate() error {
	if !contains([]string{"", "腾讯", "新浪"}, s.Backup) ||
		!contains([]string{"", "腾讯", "同花顺"}, s.DailySource) ||
		!contains([]string{"", "腾讯", "新浪"}, s.MinuteSource) ||
		!contains([]string{"", "自动", "分批优先", "关闭"}, s.FlowMode) {
		return fmt.Errorf("不支持的行情来源，请重新选择")
	}
	if s.FastSeconds != 0 && s.FastSeconds != 3 && s.FastSeconds != 5 {
		return fmt.Errorf("重点加速间隔应为 3 或 5 秒")
	}
	return nil
}

func (s Settings) fastPeriod() time.Duration {
	if s.FastSeconds == 3 {
		return 3 * time.Second
	}
	return 5 * time.Second
}

// Called with the engine lock after a successful configuration write.
func (e *engine) changeSources(s Settings) {
	if e.conf.Source != s.Source || e.conf.Backup != s.Backup {
		e.tested = time.Time{}
	}
	if e.conf.FlowMode != s.FlowMode {
		if s.FlowMode == "关闭" {
			for _, p := range e.stocks {
				p.flow = FlowQuote{}
				p.flowMarks = nil
			}
			e.flowReceived = 0
			e.flowError = "资金源已关闭"
		} else {
			e.flowError = ""
			signal(e.flowRefresh)
		}
	}
}

type sourceState struct {
	watched    []string
	probeReady chan struct{}
	tested     time.Time
	lastProbe  probeReport
}

func (e *engine) setWatched(raw string) {
	e.Lock()
	defer e.Unlock()
	e.watched = nil
	seen := map[string]bool{}
	for _, code := range strings.Split(raw, ",") {
		if !seen[code] && isMarketSymbol(code) && e.stocks[code] != nil {
			seen[code] = true
			e.watched = append(e.watched, code)
			if len(e.watched) == 100 {
				break
			}
		}
	}
}

type feedProbe struct {
	Source, Latest, Problem       string
	Count, Fresh, Samples, Millis int
	Age                           int
}

type probeReport struct {
	Probes                      []feedProbe
	Preferred, Session, ProbeAt string
	Live, ProbeCached           bool
}

var probeCodes = []string{"sh600000", "sz000001", "sh688981", "sz300750", "sh600519", "bj920001"}

func measureQuotes(ctx context.Context, source string) feedProbe {
	start := time.Now()
	rows, err := quotes(ctx, probeCodes, source)
	finished := now()
	out := feedProbe{Source: source, Samples: len(probeCodes), Millis: max(1, int(time.Since(start).Milliseconds()))}
	if err != nil {
		out.Problem = shortErr(err)
		return out
	}
	var ages []int
	var latest time.Time
	for _, q := range rows {
		if q.Price <= 0 || q.Prev <= 0 || q.Price > 1e6 || q.Prev > 1e6 || q.At.After(finished.Add(5*time.Second)) {
			continue
		}
		out.Count++
		if q.At.After(latest) {
			latest = q.At
		}
		if validTick(q, finished) {
			out.Fresh++
			ages = append(ages, max(0, int(finished.Sub(q.At).Seconds())))
		}
	}
	out.Latest = stamp(latest)
	if len(ages) > 0 {
		sort.Ints(ages)
		out.Age = ages[len(ages)/2]
	}
	if out.Count == 0 {
		out.Problem = "未取得有效报价"
	}
	return out
}

// A fast response with stale quotes is not a fast feed. Off-hours comparisons
// deliberately ignore price time within the same close date, and do not affect
// the following morning's preference.
func preferredQuote(a, b feedProbe, live bool) string {
	if a.Count == 0 && b.Count == 0 || live && a.Fresh == 0 && b.Fresh == 0 {
		return ""
	}
	if live {
		if a.Fresh != b.Fresh {
			if b.Fresh > a.Fresh {
				return b.Source
			}
			return a.Source
		}
		if a.Age > b.Age+1 {
			return b.Source
		}
		if b.Age > a.Age+1 {
			return a.Source
		}
	} else {
		dayA, dayB := strings.Split(a.Latest, " ")[0], strings.Split(b.Latest, " ")[0]
		if dayA < dayB {
			return b.Source
		}
		if dayB < dayA {
			return a.Source
		}
	}
	if a.Count != b.Count {
		if b.Count > a.Count {
			return b.Source
		}
		return a.Source
	}
	// Small fluctuations in RTT should not cause gratuitous switching.
	if b.Millis+40 < a.Millis {
		return b.Source
	}
	return a.Source
}

func (e *engine) probe(ctx context.Context, manual bool) any {
	n := now()
	e.Lock()
	if e.paused || os.Getenv("STOCKRADAR_MARKET_OFFLINE") == "1" {
		e.Unlock()
		return failure{"监控已暂停或处于离线测试，无法测速"}
	}
	if e.probeReady != nil {
		// A user opening the dialog during the automatic startup probe shares
		// that request instead of waiting for a new one or seeing a spurious error.
		ready := e.probeReady
		e.Unlock()
		select {
		case <-ctx.Done():
			return failure{"本轮检测已取消"}
		case <-ready:
			e.Lock()
			defer e.Unlock()
			if e.paused || e.tested.IsZero() || time.Since(e.tested) > 10*time.Second {
				return failure{"本轮检测已取消"}
			}
			return e.lastProbe
		}
	}
	if !e.tested.IsZero() && n.Sub(e.tested) < 10*time.Second && e.lastProbe.Session == daySession(n) {
		cached := e.lastProbe
		e.Unlock()
		cached.ProbeCached = true
		return cached
	}
	e.probeReady = make(chan struct{})
	e.Unlock()
	sample, cancel := context.WithTimeout(ctx, 3*time.Second)
	defer cancel()
	replies := make(chan feedProbe, 2)
	for _, src := range []string{"腾讯", "新浪"} {
		go func(s string) { replies <- measureQuotes(sample, s) }(src)
	}
	a, b := <-replies, <-replies
	if a.Source != "腾讯" {
		a, b = b, a
	}
	n = now()
	report := probeReport{Probes: []feedProbe{a, b}, Session: daySession(n), Live: session(n) > 0, ProbeAt: stamp(n)}
	report.Preferred = preferredQuote(a, b, report.Live)
	e.Lock()
	defer e.Unlock()
	close(e.probeReady)
	e.probeReady = nil
	if ctx.Err() != nil || e.paused {
		return failure{"本轮检测已取消"}
	}
	e.tested = n
	e.lastProbe = report
	if e.conf.Source == "自动" && report.Preferred != "" {
		// Reprobe in five minutes. During normal traffic the existing in-batch
		// fallback can overturn a probe immediately if broad coverage degrades.
		if report.Preferred == "新浪" {
			e.sinaUntil = n.Add(5 * time.Minute)
		} else {
			e.sinaUntil = time.Time{}
		}
		if manual {
			e.note("测速完成，自动报价优先使用%s。", report.Preferred)
		}
	}
	return report
}
