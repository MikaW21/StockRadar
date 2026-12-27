package main

import (
	"crypto/rand"
	"encoding/hex"
	"fmt"
	"math"
	"regexp"
	"slices"
	"sort"
	"strconv"
	"strings"
	"time"
)

const dayFmt = "2006-01-02"

func now() time.Time          { return time.Now().In(cst) }
func date(t time.Time) string { return t.In(cst).Format(dayFmt) }
func clock(t time.Time) string {
	if t.IsZero() {
		return ""
	}
	return t.In(cst).Format("15:04:05")
}
func token() string {
	var b [16]byte
	if _, err := rand.Read(b[:]); err != nil {
		panic(err)
	}
	return hex.EncodeToString(b[:])
}
func weekday(t time.Time) bool {
	w := t.In(cst).Weekday()
	return w != time.Saturday && w != time.Sunday
}
func seconds(t time.Time) int { t = t.In(cst); return t.Hour()*3600 + t.Minute()*60 + t.Second() }
func session(t time.Time) int {
	if !weekday(t) {
		return 0
	}
	x := seconds(t)
	switch {
	case x >= 34200 && x < 41460:
		return 1
	case x >= 46800 && x < 54060:
		return 2
	}
	return 0
}
func prevDay(t time.Time) string {
	for {
		t = t.AddDate(0, 0, -1)
		if weekday(t) {
			return date(t)
		}
	}
}
func board(code string) string {
	switch {
	case strings.HasPrefix(code, "bj"):
		return "北交所"
	case strings.HasPrefix(code, "sh68"):
		return "科创板"
	case strings.HasPrefix(code, "sz30"):
		return "创业板"
	case strings.HasPrefix(code, "sh"):
		return "沪市主板"
	}
	return "深市主板"
}

var boardList = []string{"全部A股", "沪市主板", "深市主板", "创业板", "科创板", "北交所"}

type Rule struct {
	ImportedOnly                     bool
	imports                          *importPool
	ID, Kind, Scope, Codes, Mode     string
	Title, Combo, Begin, End, Notice string
	SkipBJ                           bool
	N, M, Hold, Cool                 int
	Band                             float64
	Zone, Raise                      float64
	Enabled, SkipST, Popup           bool
	AllowContinuousLows              bool
}
type Settings struct {
	SourceOptions
	combinations  map[string][]comboCondition
	Fast          bool
	Rules         []Rule
	Period        int
	Sound, Notify bool
	Source        string
}

func extraRules() []Rule {
	return []Rule{
		{ID: token(), Kind: "flow", Scope: "全部A股", Enabled: true, Band: 30000, Cool: 30},
		{ID: token(), Kind: "div", Scope: "全部A股", Enabled: true, N: 20, Mode: "both", Cool: 30},
	}
}
func defaults() Settings {
	s := Settings{Rules: append([]Rule{
		{ID: token(), Kind: "up", N: 20, M: 20, Scope: "全部A股", Enabled: true, Band: 0, Hold: 15, Cool: 30},
		{ID: token(), Kind: "gold", N: 5, M: 20, Scope: "全部A股", Enabled: false, Hold: 15, Cool: 30},
	}, extraRules()...), Period: 15, Fast: true, Source: "自动"}
	addLowRules(&s)
	return s
}

var codesPattern = regexp.MustCompile("^[0-9]{6}$")
var stockPattern = regexp.MustCompile("^(sh|sz|bj)[0-9]{6}$")

func contains(list []string, v string) bool {
	for _, s := range list {
		if s == v {
			return true
		}
	}
	return false
}
func (s *Settings) validate() error {
	if err := s.SourceOptions.validate(); err != nil {
		return err
	}
	s.combinations = nil
	if s.Period != 15 && s.Period != 30 && s.Period != 60 {
		return fmt.Errorf("刷新周期无效")
	}
	if !contains([]string{"自动", "腾讯", "新浪"}, s.Source) || len(s.Rules) > 24 {
		return fmt.Errorf("数据源无效或规则超过24条")
	}
	if s.Rules == nil {
		s.Rules = []Rule{}
	}
	seen := map[string]bool{}
	for i := range s.Rules {
		r := &s.Rules[i]
		if r.ID == "" {
			r.ID = token()
		}
		if len(r.ID) > 64 || seen[r.ID] {
			return fmt.Errorf("规则编号重复")
		}
		seen[r.ID] = true
		if !contains([]string{"up", "down", "near", "gold", "dead", "flow", "div", "kd", "vol", "kdvol", "combo"}, r.Kind) || !contains(boardList, r.Scope) {
			return fmt.Errorf("请选择预警类型和范围")
		}
		r.Title = strings.TrimSpace(r.Title)
		if len([]rune(r.Title)) > 24 || strings.ContainsAny(r.Title, "\n\r\t") {
			return fmt.Errorf("策略名称不能换行或超过 24 字")
		}
		if r.SkipBJ && r.Scope == "北交所" {
			return fmt.Errorf("已选北交所，不能同时排除北交所")
		}
		if r.Begin != "" || r.End != "" {
			if !comboTime.MatchString(r.Begin) || !comboTime.MatchString(r.End) || r.Begin > r.End ||
				r.Begin < "09:30" || r.End > "15:00" || (r.Begin > "11:30" && r.End < "13:00") {
				return fmt.Errorf("监控时段应在 09:30 至 15:00 内，需覆盖交易时段")
			}
		}
		switch r.Kind {
		case "combo":
			conditions, err := r.parseCombo()
			if err != nil {
				return err
			}
			if s.combinations == nil {
				s.combinations = make(map[string][]comboCondition)
			}
			s.combinations[r.ID] = conditions
		case "kd", "vol", "kdvol":
			if r.N < 5 || r.N > 120 {
				return fmt.Errorf("低点回看窗口为 5 至 120 个交易日")
			}
			if r.useKD() && (!contains([]string{"k", "d", "both", "either"}, r.Mode) || !(r.Raise >= 0 && r.Raise <= 50)) {
				return fmt.Errorf("请选择 KD 比较项，抬高幅度为 0 至 50 点")
			}
			if r.useVolume() && (r.M < 2 || r.M > 60 || !(r.Band > 1 && r.Band <= 100 && r.Zone >= 0 && r.Zone <= 30)) {
				return fmt.Errorf("均量周期为 2 至 60 日，放量倍数须大于 1 且不超过 100，低位范围为 0 至 30%%")
			}
		case "flow":
			if !(r.Band >= 1 && r.Band <= 10000000) {
				return fmt.Errorf("净流入门槛应为 1 至 10,000,000 万元")
			}
		case "div":
			if r.N < 5 || r.N > 120 || !contains([]string{"macd", "rsi", "either", "both"}, r.Mode) {
				return fmt.Errorf("请选择背离指标，回看窗口为 5 至 120 个交易日")
			}
		default:
			if r.N < 2 || r.N > 250 || r.pair() && (r.M <= r.N || r.M > 250) {
				return fmt.Errorf("均线周期须为2至250天，慢线周期须大于快线")
			}
			if r.Band < 0 || r.Band > 20 || r.Kind == "near" && r.Band == 0 {
				return fmt.Errorf("请检查均线偏离幅度")
			}
		}
		if r.Hold < 0 || r.Hold > 600 || r.Cool < 0 || r.Cool > 1440 {
			return fmt.Errorf("幅度、确认时间或冷却时间超出范围")
		}
		list := strings.FieldsFunc(r.Codes, func(c rune) bool { return strings.ContainsRune("，,、;； \t\n\r", c) })
		if len(list) == 0 && strings.TrimSpace(r.Codes) != "" {
			return fmt.Errorf("请填写股票代码，或清空输入框以扫描整个范围")
		}
		if len(list) > 300 {
			return fmt.Errorf("单条指定代码最多300只，留空则扫描所选范围")
		}
		for _, id := range list {
			if !codesPattern.MatchString(id) {
				return fmt.Errorf("指定股票请用6位数字代码，用逗号分隔")
			}
		}
		sort.Strings(list)
		r.Codes = strings.Join(slices.Compact(list), ",")
	}
	return nil
}
func (r Rule) pair() bool { return r.Kind == "gold" || r.Kind == "dead" }
func (r Rule) longest() int {
	if r.pair() {
		return r.M
	}
	return r.N
}
func (r Rule) accepts(s Stock) bool {
	if r.ImportedOnly && (r.imports == nil || !r.imports.members[s.Code]) {
		return false
	}
	if r.SkipBJ && strings.HasPrefix(s.Code, "bj") {
		return false
	}
	return r.Enabled && (r.Scope == "全部A股" || r.Scope == board(s.Code)) && (!r.SkipST || !strings.Contains(strings.ToUpper(s.Name), "ST")) && (r.Codes == "" || strings.Contains(r.Codes, s.Code[2:]))
}
func (r Rule) label() string {
	if r.Title != "" {
		return r.Title
	}
	if r.lowRule() {
		return r.lowLabel()
	}
	if r.Kind == "flow" {
		if r.Band >= 10000 {
			return fmt.Sprintf("主力净流入 ≥ %s 亿元", strconv.FormatFloat(r.Band/10000, 'f', -1, 64))
		}
		return fmt.Sprintf("主力净流入 ≥ %g 万元", r.Band)
	}
	if r.Kind == "div" {
		return fmt.Sprintf("%d 日新高 · %s 顶背离", r.N, map[string]string{"macd": "DIF", "rsi": "RSI", "both": "DIF 与 RSI", "either": "DIF 或 RSI"}[r.Mode])
	}
	if r.Kind == "near" {
		return fmt.Sprintf("靠近 MA%d · ±%g%%", r.N, r.Band)
	}
	p := "股价"
	q := r.N
	if r.pair() {
		p = fmt.Sprintf("MA%d", r.N)
		q = r.M
	}
	d := "上穿"
	if r.Kind == "down" || r.Kind == "dead" {
		d = "下穿"
	}
	l := fmt.Sprintf("%s%s MA%d", p, d, q)
	if r.Band > 0 {
		l += fmt.Sprintf(" · %g%%", r.Band)
	}
	return l
}

type Indicator struct {
	Close float64
	Sum   []float64
	End   string
}

func indicator(b []Bar, d string) Indicator {
	i := sort.Search(len(b), func(i int) bool { return b[i].Date >= d })
	if i == 0 {
		return Indicator{}
	}
	a := Indicator{Close: b[i-1].Close, Sum: make([]float64, min(i, 250)+1), End: b[i-1].Date}
	for j := 1; j < len(a.Sum); j++ {
		a.Sum[j] = a.Sum[j-1] + b[i-j].Close
	}
	return a
}
func (a Indicator) ma(price float64, n int) float64 {
	if n < 2 || n > len(a.Sum) {
		return 0
	}
	return (price + a.Sum[n-1]) / float64(n)
}
func (a Indicator) diff(price float64, r Rule) (float64, float64, float64) {
	l := price
	v := a.ma(price, r.N)
	if r.pair() {
		l = v
		v = a.ma(price, r.M)
	}
	if v <= 0 || l <= 0 {
		return 0, 0, 0
	}
	return (l/v - 1) * 100, l, v
}
func (r Rule) met(diff float64) bool {
	switch r.Kind {
	case "near":
		return math.Abs(diff) <= r.Band+1e-9
	case "up", "gold":
		return diff > r.Band+1e-9
	default:
		return diff < -r.Band-1e-9
	}
}

type Watch struct {
	Last, Since, Fired int64
	Hit                bool
	Part               int
}

// Confirmation uses independent market timestamps, never timer polls of a frozen quote.
func (w *Watch) step(r Rule, at time.Time, hit bool, period int) bool {
	if !r.monitors(at) {
		w.Part = 0
		w.Since = 0
		return false
	}
	ts := at.Unix()
	if ts <= w.Last {
		return false
	}
	part := session(at)
	reset := w.Last == 0 || part != w.Part || ts-w.Last > int64(max(90, period*2+10))
	if reset && hit && (r.level() || r.Kind == "combo") && (w.Last == 0 || !w.Hit || w.Since != 0 || date(time.Unix(w.Last, 0)) != date(at)) {
		// Level rules may already be true when a feed arrives for the first time.
		w.Since = ts
	} else if reset || !hit {
		w.Since = 0
	} else if !w.Hit {
		w.Since = ts
	}
	w.Part = part
	w.Last = ts
	w.Hit = hit
	if w.Since == 0 || ts-w.Since < int64(r.Hold) {
		return false
	}
	w.Since = 0
	if ts-w.Fired < int64(60*r.Cool) {
		return false
	}
	w.Fired = ts
	return true
}

type Event struct {
	Time, Code, Name, Rule, Source, ID string
	Kind, Detail                       string
	Price, Left, Right, Diff           float64
}

func validTick(t Tick, n time.Time) bool {
	return t.Price > 0 && t.Prev > 0 && t.Volume > 0 && session(n) > 0 && session(n) == session(t.At) && date(t.At) == date(n) && n.Sub(t.At) <= 90*time.Second && n.Sub(t.At) >= -5*time.Second
}
