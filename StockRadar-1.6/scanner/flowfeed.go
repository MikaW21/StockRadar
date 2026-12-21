package main

import (
	"context"
	"encoding/json"
	"fmt"
	"math"
	"net/url"
	"strconv"
	"strings"
	"time"
)

// Eastmoney's f62 is its estimate of cumulative main-fund net inflow in
// yuan. f124 timestamps the quote, not each trade or the underlying model.
// Never infer flow from turnover or substitute the local retrieval time.
type FlowQuote struct {
	Code, Date string
	Net        float64
	At         time.Time
}

const flowBatchSize = 200

func fetchFlows(ctx context.Context, codes []string) ([]FlowQuote, error) {
	if len(codes) == 0 || len(codes) > flowBatchSize {
		return nil, fmt.Errorf("资金数据每批应为 1 至 %d 只", flowBatchSize)
	}
	ids := make([]string, len(codes))
	for i, code := range codes {
		if !isMarketSymbol(code) {
			return nil, fmt.Errorf("资金数据股票代码无效")
		}
		market := "0." // Shenzhen and Beijing
		if code[:2] == "sh" {
			market = "1."
		}
		ids[i] = market + code[2:]
	}
	const base = "https://push2.eastmoney.com/api/qt/ulist.np/get?fltt=2&invt=2&fields=f12,f13,f62,f124&secids="
	b, err := fetch(ctx, base+strings.Join(ids, ","), "https://data.eastmoney.com/")
	if err != nil {
		// Avoid logging the full request URL and its 200 symbols.
		if u, ok := err.(*url.Error); ok {
			err = u.Err
		}
		return nil, err
	}
	return parseFlows(b, codes, time.Now().In(cst))
}

func parseFlows(b []byte, codes []string, now time.Time) ([]FlowQuote, error) {
	var reply struct {
		RC   *int
		Data struct {
			Diff []struct {
				Number string          `json:"f12"`
				Market *int            `json:"f13"`
				Net    json.RawMessage `json:"f62"`
				At     json.RawMessage `json:"f124"`
			}
		}
	}
	if json.Unmarshal(b, &reply) != nil || reply.RC == nil || *reply.RC != 0 {
		return nil, fmt.Errorf("东方财富资金数据响应异常")
	}
	want := make(map[string]bool, len(codes))
	for _, code := range codes {
		want[code] = true
	}
	result := make([]FlowQuote, 0, len(codes))
	for _, row := range reply.Data.Diff {
		if row.Market == nil || (*row.Market != 0 && *row.Market != 1) {
			continue
		}
		prefix := "sz"
		if *row.Market == 1 {
			prefix = "sh"
		} else if strings.HasPrefix(row.Number, "920") {
			prefix = "bj"
		}
		code := prefix + row.Number
		if !want[code] {
			continue
		}
		if quote, ok := timedFlow(code, row.Net, row.At, now); ok {
			result = append(result, quote)
			delete(want, code)
		}
	}
	if len(result) == 0 {
		return nil, fmt.Errorf("东方财富未返回有效的带日期资金数据")
	}
	return result, nil
}

func timedFlow(code string, rawNet, rawAt json.RawMessage, now time.Time) (FlowQuote, bool) {
	// A missing field, null or "-" is unavailable, not a zero balance.
	var net *float64
	var stamp int64
	if json.Unmarshal(rawNet, &net) != nil || net == nil || math.Abs(*net) > 1e13 ||
		json.Unmarshal(rawAt, &stamp) != nil || stamp <= 0 || stamp > now.Unix()+5 {
		return FlowQuote{}, false
	}
	at := time.Unix(stamp, 0).In(cst)
	if at.Year() < 1990 || at.Weekday() == time.Saturday || at.Weekday() == time.Sunday {
		return FlowQuote{}, false
	}
	return FlowQuote{Code: code, Date: at.Format("2006-01-02"), Net: *net, At: at}, true
}

// The holder report supplies only the list of securities. Both values
// are quote columns and use the same f62/f124 pair as the batch feed.
// Stable security-code ordering avoids skips as amounts change in trading.
func walkReportFlows(ctx context.Context, onPage func([]FlowQuote)) error {
	return walkFlowPages(ctx, false, onPage)
}

func fetchReportFlows(ctx context.Context) ([]FlowQuote, error) {
	var rows []FlowQuote
	if err := walkReportFlows(ctx, func(page []FlowQuote) { rows = append(rows, page...) }); err != nil {
		return nil, err
	}
	return rows, nil
}

// The data center's daily report is a separate end-of-day snapshot, with
// narrower coverage. At = midnight CST marks date-only data. It must never
// trigger a live alert or replace a newer intraday quote for the same day.
func fetchClosingFlows(ctx context.Context) ([]FlowQuote, error) {
	var rows []FlowQuote
	if err := walkFlowPages(ctx, true, func(page []FlowQuote) { rows = append(rows, page...) }); err != nil {
		return nil, err
	}
	return rows, nil
}

func walkFlowPages(ctx context.Context, closing bool, onPage func([]FlowQuote)) error {
	const base = "https://datacenter-web.eastmoney.com/api/data/v1/get?pageSize=500&reportName="
	query, ref := "RPT_HOLDERNUMLATEST&columns=SECURITY_CODE,SECUCODE&quoteColumns=f62~01~SECURITY_CODE~NET_FLOW,f124~01~SECURITY_CODE~QUOTE_TIME&sortColumns=SECUCODE&sortTypes=1", "https://data.eastmoney.com/gdhs/"
	if closing {
		query, ref = "RPT_DMSK_TS_STOCKNEW&columns=SECUCODE,TRADE_DATE,PRIME_INFLOW&sortColumns=PRIME_INFLOW,SECUCODE&sortTypes=-1,1", "https://data.eastmoney.com/stockcomment/"
	}
	seen := make(map[string]bool)
	total := 0
	var day string
	for page := 1; ; page++ {
		if page > 1 {
			select {
			case <-ctx.Done():
				return ctx.Err()
			case <-time.After(300 * time.Millisecond):
			}
		}
		b, err := fetch(ctx, base+query+"&pageNumber="+strconv.Itoa(page), ref)
		if err != nil {
			return err
		}
		part, count, err := parseFlowPage(b, page, time.Now().In(cst), closing)
		if err != nil {
			return err
		}
		if page == 1 {
			total = count
			day = part[0].Date
		}
		for _, q := range part {
			if total != count || seen[q.Code] || closing && day != q.Date {
				return fmt.Errorf("东方财富资金分页不一致")
			}
			seen[q.Code] = true
		}
		onPage(part)
		if page*500 >= total {
			return nil
		}
	}
}

func parseFlowPage(b []byte, page int, now time.Time, closing bool) ([]FlowQuote, int, error) {
	var reply struct {
		Success bool
		Result  struct {
			Pages, Count int
			Data         []struct {
				SecuCode string
				Number   string          `json:"SECURITY_CODE"`
				QuoteNet json.RawMessage `json:"NET_FLOW"`
				QuoteAt  json.RawMessage `json:"QUOTE_TIME"`
				Date     string          `json:"TRADE_DATE"`
				Net      *float64        `json:"PRIME_INFLOW"`
			}
		}
	}
	if err := json.Unmarshal(b, &reply); err != nil || !reply.Success {
		return nil, 0, fmt.Errorf("东方财富资金响应异常")
	}
	r := reply.Result
	if r.Count < 1 || r.Count > 15000 || r.Pages != (r.Count+499)/500 ||
		page < 1 || page > r.Pages || len(r.Data) != min(500, r.Count-500*(page-1)) {
		return nil, 0, fmt.Errorf("东方财富资金第 %d 页不完整", page)
	}
	rows := make([]FlowQuote, 0, len(r.Data))
	for _, d := range r.Data {
		num, market, ok := strings.Cut(d.SecuCode, ".")
		code := strings.ToLower(market) + num
		if !ok || len(market) != 2 || !isMarketSymbol(code) {
			continue
		}
		if !closing {
			if q, ok := timedFlow(code, d.QuoteNet, d.QuoteAt, now); ok && d.Number == num {
				rows = append(rows, q)
			}
			continue
		}
		if d.Net == nil || math.Abs(*d.Net) > 1e13 {
			continue
		}
		at, err := time.ParseInLocation("2006-01-02 00:00:00", d.Date, cst)
		if err != nil || at.Year() < 1990 || at.After(now) || at.Weekday() == time.Saturday || at.Weekday() == time.Sunday {
			return nil, 0, fmt.Errorf("东方财富盘后资金交易日异常")
		}
		rows = append(rows, FlowQuote{Code: code, Date: at.Format("2006-01-02"), Net: *d.Net, At: at})
	}
	if len(rows) == 0 {
		return nil, 0, fmt.Errorf("东方财富未返回有效的资金数据")
	}
	return rows, r.Count, nil
}
