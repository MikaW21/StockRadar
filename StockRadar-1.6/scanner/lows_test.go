package main

import (
	"math"
	"net/url"
	"os"
	"path/filepath"
	"testing"
	"time"
)

func lowSample() (*engine, *equity, result) {
	r := newLowRules()
	e, p := sigFixture(r[0])
	e.conf.Rules = r
	bars := sigBars(80)
	for i := range bars {
		v := 12.0
		if i >= 60 && i <= 72 {
			v = 12 - float64(i-60)*0.24
		}
		if i > 72 {
			v = 10
		}
		bars[i].High = v + 0.15
		bars[i].Low = v - 0.12
		bars[i].Close = v
		bars[i].Volume = 1000
	}
	bars[72].Low = 9
	p.setHistory(History{Code: p.Code, Via: "样本", Bars: bars})
	q := sigQuote(p.Code, sigTime(10, 0, 0), 9.05)
	q.t.High = 9.98
	q.t.Low = 8.95
	q.t.Volume = 1500
	return e, p, q
}
func TestKDAndVolumeSignals(t *testing.T) {
	e, p, q := lowSample()
	got := sigStep(e, q, q.t.At)
	if len(got) != 2 || got[0].Kind != "kd" || got[1].Kind != "vol" || got[0].Right != 9 || got[1].Right != 1000 || got[1].Diff != 50 {
		t.Fatal(got, p.lowReading(e.conf.Rules[0]))
	}
	if len(sigStep(e, q, q.t.At)) != 0 {
		t.Fatal("duplicate tick")
	}
	q.t.At = q.t.At.Add(time.Second)
	if len(sigStep(e, q, q.t.At)) != 0 {
		t.Fatal("duplicate level")
	}
	for _, mode := range []string{"kd", "vol", "kdvol"} {
		v := e.pulseView(q.t.At, url.Values{"hot": {mode}, "watch": {"pulse"}}, expected(q.t.At))
		if v.KDReady != 1 || v.VolReady != 1 || v.Bottoms != 1 || v.Spikes != 1 || v.Joint != 1 || v.Total != 1 || len(v.Matches) != 1 || v.Rows[0].Spike.Ratio != 1.5 || v.Rows[0].KD.K <= v.Rows[0].KD.PriorK {
			t.Fatal(mode, v)
		}
	}
	past := p.lowReading(e.conf.Rules[0])
	completed := p.hist
	completed.Bars = append(completed.Bars, Bar{Date: date(q.t.At), Close: 9.05, Low: 8.95, High: 9.98, Volume: 1500})
	p.setHistory(completed)
	if now := p.lowReading(e.conf.Rules[0]); past != now {
		t.Fatal("current daily bar double counted", past, now)
	}
	if d := p.lowReading(e.conf.Rules[1]); d.Average != 1000 || d.Ratio != 1.5 {
		t.Fatal(d)
	}
}
func TestKDNumericFormula(t *testing.T) {
	prev := kdPoint{50, 50}
	bars := make([]Bar, 8)
	for i := range bars {
		bars[i] = Bar{High: 12, Low: 8, Close: 10}
	}
	a := nextKD(prev, bars, 12, 8, 11)
	if math.Abs(a.K-175.0/3) > 1e-10 || math.Abs(a.D-475.0/9) > 1e-10 {
		t.Fatal(a)
	}
	for i := range bars {
		bars[i] = Bar{High: 10, Low: 10, Close: 10}
	}
	if b := nextKD(prev, bars, 10, 10, 10); b != prev {
		t.Fatal(b)
	}
}
func TestLowRuleBoundaries(t *testing.T) {
	e, p, q := lowSample()
	kd, vol := e.conf.Rules[0], e.conf.Rules[1]
	joint := vol
	joint.Kind = "kdvol"
	joint.Mode = "both"
	p.tick = q.t
	if !p.lowReading(joint).Hit {
		t.Fatal("joint signal expected")
	}
	p.tick.Low = 9
	if p.lowReading(kd).Hit || p.lowReading(joint).Hit || !p.lowReading(vol).Hit {
		t.Fatal("tied low is not a breakout")
	}
	p.tick = q.t
	p.tick.Volume = 1499
	if p.lowReading(vol).Hit || p.lowReading(joint).Hit || !p.lowReading(kd).Hit {
		t.Fatal("volume threshold")
	}
	p.tick = q.t
	p.tick.Price = p.tick.Low * 1.03
	if !p.lowReading(vol).Hit {
		t.Fatal("inclusive zone")
	}
	p.tick.Price += 0.01
	if p.lowReading(vol).Hit {
		t.Fatal("outside zone")
	}
	p.tick = q.t
	kd.Raise = 50
	if p.lowReading(kd).Hit {
		t.Fatal("indicator margin")
	}
	p.tick.High = 0
	if p.lowReading(kd).Ready || p.lowReading(vol).Ready {
		t.Fatal("missing live range")
	}
	p.tick = q.t
	h := p.hist
	h.Bars[len(h.Bars)-2].Low = 8.99
	p.setHistory(h)
	kd.Raise = 0
	if p.lowReading(kd).Hit {
		t.Fatal("trough too recent")
	}
	h.Bars[len(h.Bars)-1].Volume = 0
	p.setHistory(h)
	if p.lowReading(vol).Ready {
		t.Fatal("missing past volume")
	}
	p.setHistory(History{Bars: sigBars(100)})
	if p.lowReading(kd).Ready || p.lowReading(vol).Ready || !p.need(expected(q.t.At)) {
		t.Fatal("legacy closes do not establish lows")
	}
}
func TestAllowContinuousLows(t *testing.T) {
	e, p, q := lowSample()
	kd := e.conf.Rules[0]
	p.tick = q.t
	h := p.hist
	for i := len(h.Bars) - 8; i < len(h.Bars); i++ {
		h.Bars[i].High = 9.25
		h.Bars[i].Low = 9.0
		h.Bars[i].Close = 9.01
	}
	p.setHistory(h)
	p.tick.High = 10
	p.tick.Price = 9.96
	if d := p.lowReading(kd); !d.Ready || d.Ago != 1 || d.Hit {
		t.Fatal("default must separate troughs, preferring the latest tied low", d)
	}
	kd.AllowContinuousLows = true
	if d := p.lowReading(kd); !d.Hit || d.Current.K < d.Past.K || d.Current.D < d.Past.D {
		t.Fatal("optional consecutive low comparison", d)
	}
	p.tick.Low = 9
	if p.lowReading(kd).Hit {
		t.Fatal("the price must still make a new low")
	}
}
func TestLowCooldownAndValidation(t *testing.T) {
	e, p, q := lowSample()
	r := e.conf.Rules[1]
	r.Hold = 5
	e.conf.Rules = []Rule{r}
	for _, off := range []int{0, 4, 5, 7, 10, 16} {
		q.t.At = sigTime(10, 0, off)
		q.t.Price = 9.05
		if off == 7 {
			q.t.Price = 9.6
		}
		got := sigStep(e, q, q.t.At)
		if (len(got) == 1) != (off == 5) {
			t.Fatal(off, got, p.tick)
		}
	}
	for _, set := range []func(*Rule){
		func(x *Rule) { x.N = 1 }, func(x *Rule) { x.Band = 1 }, func(x *Rule) { x.Zone = -1 }, func(x *Rule) { x.M = 61 },
		func(x *Rule) { x.Kind = "kdvol"; x.Mode = "macd" }, func(x *Rule) { x.Kind = "kd"; x.Mode = "d"; x.Raise = 51 },
	} {
		s := defaults()
		bad := r
		set(&bad)
		s.Rules = []Rule{bad}
		if s.validate() == nil {
			t.Fatal("invalid low rule accepted", bad)
		}
	}
}
func TestScannerDoesNotMigrate(t *testing.T) {
	d := t.TempDir()
	old := defaults()
	old.Rules = old.Rules[:4]
	old.Period = 60
	old.Fast = false
	f := filepath.Join(d, "settings.json")
	if err := storeFile(f, old); err != nil {
		t.Fatal(err)
	}
	original, _ := os.ReadFile(f)
	e := createEngine(d)
	if len(e.conf.Rules) != len(defaults().Rules) || e.conf.Period != defaults().Period || e.conf.Fast != defaults().Fast {
		t.Fatal(e.conf)
	}
	if err := e.configure(old); err != nil {
		t.Fatal(err)
	}
	if restored := createEngine(d).conf; len(restored.Rules) != 4 || restored.Period != 60 {
		t.Fatal("removed rules came back")
	}
	if b, _ := os.ReadFile(f); string(b) != string(original) {
		t.Fatal("overwrote 2.1 preferences")
	}
}
func TestOHLCVRead(t *testing.T) {
	data := []byte("quotebridge_v6_line_hs_920001_01_all({\"name\":\"样本\",\"total\":\"1\",\"sortYear\":[[2025,1]],\"priceFactor\":100,\"dates\":\"0102\",\"price\":\"900,10,75,30\",\"volumn\":\"5200\"});")
	bars, err := parseTHSDay("bj920001", data)
	if err != nil || bars[0].Volume != 5200 || bars[0].Low != 9 || bars[0].High != 9.75 {
		t.Fatal(err, bars)
	}
	for _, code := range []string{"sh688981", "sh600000", "sz000001"} {
		data = []byte("{\"code\":0,\"data\":{\"" + code + "\":{\"day\":[[\"2025-01-03\",10,11,12,9,4321]]}}}")
		bars, err = parseTencentDay(code, data)
		want := 432100.0
		if code == "sh688981" {
			want = 4321
		}
		if err != nil || bars[0].Volume != want || bars[0].Low != 9 || bars[0].High != 12 {
			t.Fatal(code, err, bars)
		}
	}
}
