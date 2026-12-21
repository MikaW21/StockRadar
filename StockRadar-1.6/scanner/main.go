// StockRadar owns all presentation. The scanner has no listening socket,
// shell access or desktop UI. The parent owns its lifetime via stdin.
package main

import (
	"bufio"
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"net/url"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"time"
	"unicode/utf8"
)

type command struct {
	ID     int
	Action string
	Query  string
	Config *Settings
}

type failure struct{ Error string }

func marketDir() (string, error) {
	dir := os.Getenv("STOCKRADAR_MARKET_DIR")
	if dir == "" {
		home := os.Getenv("LOCALAPPDATA")
		if home == "" {
			return "", fmt.Errorf("缺少本机应用数据目录")
		}
		dir = filepath.Join(home, "StockRadar", "Market16")
	}
	if !filepath.IsAbs(dir) || os.MkdirAll(filepath.Join(dir, "bars"), 0700) != nil {
		return "", fmt.Errorf("无法访问 StockRadar 市场数据目录")
	}
	return dir, nil
}

// Bound memory while draining an invalid line so the next request is intact.
func readCommand(r *bufio.Reader) (command, error) {
	const maxLine = 256 << 10
	var line []byte
	var c command
	oversized := false
	for {
		piece, more, err := r.ReadLine()
		if err != nil {
			return c, err
		}
		oversized = oversized || len(line)+len(piece) > maxLine
		if !oversized {
			line = append(line, piece...)
		}
		if !more {
			break
		}
	}
	line = bytes.TrimPrefix(line, []byte{0xef, 0xbb, 0xbf})
	if oversized || !utf8.Valid(line) || json.Unmarshal(line, &c) != nil {
		return command{}, nil
	}
	return c, nil
}

func (e *engine) candles(ctx context.Context, q url.Values) any {
	code := strings.ToLower(strings.TrimSpace(q.Get("code")))
	period := q.Get("period")
	if !isMarketSymbol(code) || !validCandlePeriod(period) {
		return failure{"股票代码或 K 线周期无效"}
	}
	e.Lock()
	p, paused := e.stocks[code], e.paused
	choice := e.conf.DailySource
	if period != "day" {
		choice = e.conf.MinuteSource
	}
	if p != nil && !paused {
		p.preferredUntil = now().Add(5 * time.Minute)
	}
	e.Unlock()
	if p == nil {
		return failure{"市场名单中没有这只股票"}
	}
	if paused {
		return failure{"扫描已暂停，恢复扫描后可获取 K 线"}
	}
	req, cancel := context.WithTimeout(ctx, 9*time.Second)
	defer cancel()
	bars, source, err := fetchChosenCandles(req, code, period, choice)
	if err != nil {
		return failure{"K 线获取失败。" + shortErr(err)}
	}
	return struct {
		Bars   []Candle
		Source string
	}{bars, source}
}

func (e *engine) handle(ctx context.Context, c command) any {
	q, err := url.ParseQuery(c.Query)
	if err != nil {
		return failure{"筛选条件编码有误"}
	}
	switch c.Action {
	case "catalog":
		return e.catalog()
	case "inspect":
		return e.inspect(q.Get("code"))
	case "state":
		if q.Has("book") {
			if err := e.setImports(q.Get("bookId"), q.Get("book")); err != nil {
				return failure{err.Error()}
			}
		}
		if q.Has("watched") {
			e.setWatched(q.Get("watched"))
		}
	case "probe":
		return e.probe(ctx, true)
	case "configure":
		if c.Config == nil {
			return failure{"缺少规则设置"}
		}
		if err := e.configure(*c.Config); err != nil {
			return failure{err.Error()}
		}
	case "events":
		e.Lock()
		events := append([]Event{}, e.events[:min(500, len(e.events))]...)
		e.Unlock()
		return struct{ Events []Event }{events}
	case "popups":
		return e.takePopups()
	case "candles":
		return e.candles(ctx, q)
	case "refresh":
		e.Lock()
		if !e.paused {
			if !e.scanning {
				signal(e.refresh)
			}
			if !e.flowBusy && time.Since(e.flowLast) >= 15*time.Second {
				signal(e.flowRefresh)
			}
		}
		e.Unlock()
	case "list":
		signal(e.refreshList)
	case "pause", "resume":
		if c.Action == "resume" && os.Getenv("STOCKRADAR_MARKET_OFFLINE") == "1" {
			return failure{"离线调试模式禁止联网"}
		}
		e.Lock()
		if paused := c.Action == "pause"; e.paused != paused {
			e.paused = paused
			for _, p := range e.stocks {
				p.suspend(e.conf.Rules)
			}
			if paused {
				e.popups = nil
				e.note("已暂停扫描和预警，已发出的请求可能继续完成。")
			} else {
				e.note("已恢复扫描，等待新报价建立基准。")
				signal(e.refresh)
				signal(e.flowRefresh)
			}
		}
		e.Unlock()
	default:
		return failure{"扫描指令或格式无效"}
	}
	return e.view(q)
}

// Read ahead so a quit/EOF cancels a pending candlestick request immediately.
// Commands with an ID support asynchronous chart and source probes.
func serve(e *engine, initErr error, input io.Reader, output io.Writer) {
	ctx, cancel := context.WithCancel(context.Background())
	var jobs sync.WaitGroup
	if e != nil {
		tasks := []func(context.Context){e.announce, e.runScans, e.rosterLoop, e.historyLoop, e.runFlows, e.runFocus}
		if os.Getenv("STOCKRADAR_MARKET_OFFLINE") == "1" {
			e.paused = true
			e.historyStatus = "离线调试"
			tasks = []func(context.Context){e.loadBars}
		}
		for _, task := range tasks {
			jobs.Add(1)
			go func() { defer jobs.Done(); task(ctx) }()
		}
	}
	defer func() {
		cancel()
		jobs.Wait()
		httpc.CloseIdleConnections()
		if e != nil && e.eventRevision > 0 {
			e.saveEvents()
		}
	}()
	commands := make(chan command, 1)
	go func() {
		defer close(commands)
		defer cancel()
		r := bufio.NewReader(input)
		for {
			c, err := readCommand(r)
			if err != nil || c.Action == "quit" {
				return
			}
			select {
			case commands <- c:
			case <-ctx.Done():
				return
			}
		}
	}()
	var outputMu sync.Mutex
	send := func(id int, v any) {
		b, err := json.Marshal(v)
		if err != nil {
			b, _ = json.Marshal(failure{"扫描数据暂时无法编码"})
		}
		if id > 0 {
			b = append([]byte(fmt.Sprintf("%d\t", id)), b...)
		}
		outputMu.Lock()
		defer outputMu.Unlock()
		if _, err := output.Write(append(b, '\n')); err != nil {
			cancel()
		}
	}
	if e != nil && e.popupReady != nil && os.Getenv("STOCKRADAR_PUSH") == "1" {
		jobs.Add(1)
		go func() {
			defer jobs.Done()
			for {
				select {
				case <-ctx.Done():
					return
				case <-e.popupReady:
					// Group simultaneous hits without waiting for the desktop poll.
					if !sleep(ctx, 60*time.Millisecond) {
						return
					}
					fmt.Fprintln(os.Stderr, "ALERTS")
				}
			}
		}()
	}
	slow := make(chan struct{}, 3)
	for c := range commands {
		if initErr == nil && c.ID > 0 && (c.Action == "candles" || c.Action == "probe") {
			select {
			case slow <- struct{}{}:
				jobs.Add(1)
				go func(req command) {
					defer jobs.Done()
					defer func() { <-slow }()
					send(req.ID, e.handle(ctx, req))
				}(c)
			default:
				send(c.ID, failure{"查询任务较多，请稍后重试"})
			}
			continue
		}
		var v any
		if initErr != nil {
			v = failure{initErr.Error()}
		} else {
			v = e.handle(ctx, c)
		}
		send(c.ID, v)
	}
}

func main() {
	dir, err := marketDir()
	var e *engine
	if err == nil {
		e = createEngine(dir)
	}
	serve(e, err, os.Stdin, os.Stdout)
}
