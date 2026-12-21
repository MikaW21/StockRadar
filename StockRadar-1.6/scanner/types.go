package main

import (
	"context"
	_ "embed"
	"fmt"
	"io"
	"net/http"
	"strings"
	"time"
)

type Stock struct{ Code, Name string }
type Tick struct {
	Code, Name              string
	Price, Prev             float64
	At                      time.Time
	Volume                  float64
	Amount, Open, High, Low float64
}

var cst = time.FixedZone("CST", 8*3600)
var httpc = &http.Client{Timeout: 12 * time.Second, Transport: &http.Transport{Proxy: http.ProxyFromEnvironment, MaxIdleConnsPerHost: 8, IdleConnTimeout: 60 * time.Second, TLSHandshakeTimeout: 6 * time.Second, ResponseHeaderTimeout: 9 * time.Second, ForceAttemptHTTP2: true}, CheckRedirect: func(req *http.Request, via []*http.Request) error {
	if len(via) > 3 || req.URL.Scheme != "https" {
		return fmt.Errorf("拒绝重定向")
	}
	return nil
}}

func fetch(ctx context.Context, url, referer string) ([]byte, error) {
	r, e := http.NewRequestWithContext(ctx, "GET", url, nil)
	if e != nil {
		return nil, e
	}
	if r.URL.Scheme != "https" {
		return nil, fmt.Errorf("需要 HTTPS")
	}
	r.Header.Set("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/132.0.0.0 Safari/537.36")
	if referer != "" {
		r.Header.Set("Referer", referer)
	}
	resp, e := httpc.Do(r)
	if e != nil {
		return nil, e
	}
	defer resp.Body.Close()
	if resp.StatusCode != 200 {
		return nil, fmt.Errorf("HTTP %d", resp.StatusCode)
	}
	b, e := io.ReadAll(io.LimitReader(resp.Body, 16<<20+1))
	if len(b) > 16<<20 {
		return nil, fmt.Errorf("返回超长")
	}
	return b, e
}

//go:embed cp936.bin
var gbk []byte

func decodeGBK(b []byte) string {
	var w strings.Builder
	for i := 0; i < len(b); i++ {
		c := b[i]
		if c < 128 {
			w.WriteByte(c)
			continue
		}
		if c == 128 {
			w.WriteRune('€')
			continue
		}
		if i+1 == len(b) {
			w.WriteRune('�')
			break
		}
		i++
		off := 2 * ((int(c)-129)*256 + int(b[i]))
		w.WriteRune(rune(gbk[off]) | rune(gbk[off+1])<<8)
	}
	return w.String()
}
