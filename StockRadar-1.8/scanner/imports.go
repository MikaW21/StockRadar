package main

import (
	"fmt"
	"strings"
	"time"
)

// The desktop owns the list. The core receives one immutable copy per revision.
// A rule restricted to the list fails closed until the desktop has sent it.
type importPool struct {
	id      string
	members map[string]bool
}

func (e *engine) setImports(id, raw string) error {
	if id == "" || len(id) > 64 || len(raw) > 90000 {
		return fmt.Errorf("导入自选格式无效")
	}
	next := &importPool{id: id, members: map[string]bool{}}
	if raw != "" {
		for _, symbol := range strings.Split(raw, ",") {
			if !isMarketSymbol(symbol) {
				return fmt.Errorf("导入自选代码无效")
			}
			next.members[symbol] = true
		}
	}
	e.Lock()
	defer e.Unlock()
	if e.imports != nil && e.imports.id == id {
		return nil
	}
	previous := e.imports
	e.imports = next
	for i := range e.conf.Rules {
		r := &e.conf.Rules[i]
		if !r.ImportedOnly {
			continue
		}
		r.imports = next
		for code, p := range e.stocks {
			if next.members[code] != (previous != nil && previous.members[code]) {
				delete(p.marks, r.ID)
				delete(p.flowMarks, r.ID)
			}
		}
		for k, b := range e.popups {
			if k.id != r.ID {
				continue
			}
			kept := make([]Event, 0, len(b.Events))
			for _, v := range b.Events {
				if next.members[v.Code] {
					kept = append(kept, v)
				}
			}
			if len(kept) == 0 {
				delete(e.popups, k)
			} else if len(kept) != len(b.Events) {
				b.Events = kept
				b.PopupCount = len(kept)
			}
		}
	}
	return nil
}

func (e *engine) catalog() any {
	e.Lock()
	defer e.Unlock()
	list := make([]Stock, 0, len(e.names))
	for _, id := range e.names {
		list = append(list, e.stocks[id].Stock)
	}
	return struct{ Matches []Stock }{list}
}

// The floating window reads the existing snapshot, never creating a request per stock.
func (e *engine) inspect(code string) any {
	e.Lock()
	defer e.Unlock()
	p := e.stocks[code]
	if p == nil {
		return failure{"当前名单没有这只股票"}
	}
	n := now()
	if !e.paused {
		p.preferredUntil = n.Add(25 * time.Second)
	}
	q := p.tick
	row := inspection{Row: Row{Code: code, Name: p.Name, Board: board(code), At: stamp(q.At), Price: q.Price, Prev: q.Prev, Via: p.via},
		Amount: q.Amount, Open: q.Open, High: q.High, Low: q.Low}
	if q.Prev > 0 && q.Price > 0 {
		row.Change = (q.Price/q.Prev - 1) * 100
	}
	switch {
	case e.paused:
		row.Status = "监控已暂停"
	case q.Price <= 0:
		row.Status = "等待报价"
	case session(n) == 0:
		row.Status = "休市快照"
	case !validTick(q, n):
		row.Status = "报价暂不可用"
	default:
		row.Status = "监控中"
	}
	row.addIndicators(p, n, e.target(n), e.conf.FlowMode != "关闭")
	hits := []Event{}
	for _, v := range e.events {
		if v.Code == code {
			hits = append(hits, v)
			break
		}
	}
	return inspectionResult{[]inspection{row}, hits}
}
