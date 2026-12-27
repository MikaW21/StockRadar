package main

import (
	"bufio"
	"encoding/json"
	"fmt"
	"io"
	"os"
	"strings"
	"testing"
	"time"
)

// Exercise the actual asynchronous alert channel independently of network timing.
// No quote requests are started. Only the test fixture can enqueue events here.
func TestAlertPipeRoundTrip(t *testing.T) {
	t.Setenv("STOCKRADAR_MARKET_OFFLINE", "1")
	t.Setenv("STOCKRADAR_PUSH", "1")
	e := createEngine(t.TempDir())
	e.conf.Rules[0].Popup = true
	notice, writeNotice, err := os.Pipe()
	if err != nil {
		t.Fatal(err)
	}
	previous := os.Stderr
	os.Stderr = writeNotice
	defer func() { os.Stderr = previous; writeNotice.Close(); notice.Close() }()
	in, send := io.Pipe()
	out, reply := io.Pipe()
	finished := make(chan struct{})
	go func() {
		defer close(finished)
		defer reply.Close()
		serve(e, nil, in, reply)
	}()
	defer func() {
		send.Close()
		out.Close()
		<-finished
	}()
	lines := bufio.NewReader(out)
	push := bufio.NewReader(notice)
	call := func(id int) popupBatch {
		t.Helper()
		if _, err := fmt.Fprintf(send, "{\"ID\":%d,\"Action\":\"popups\"}\n", id); err != nil {
			t.Fatal(err)
		}
		line, err := lines.ReadString('\n')
		prefix := fmt.Sprintf("%d\t", id)
		var batch popupBatch
		if err != nil || !strings.HasPrefix(line, prefix) || json.Unmarshal([]byte(line[len(prefix):]), &batch) != nil {
			t.Fatal("incorrect request ID or malformed response", err, line)
		}
		return batch
	}
	if call(1).PopupCount != 0 {
		t.Fatal("unexpected first alert")
	}
	e.Lock()
	e.paused = false
	id := e.conf.Rules[0].ID
	e.Unlock()
	var elapsed time.Duration
	const runs = 10
	for k := 0; k < runs; k++ {
		start := time.Now()
		e.Lock()
		e.keep([]Event{{Code: "sh600000", ID: id, Time: stamp(now())}, {Code: "sz000001", ID: id, Time: stamp(now())}})
		e.Unlock()
		ch := make(chan string, 1)
		go func() { line, _ := push.ReadString('\n'); ch <- strings.TrimSpace(line) }()
		select {
		case msg := <-ch:
			if msg != "ALERTS" {
				t.Fatal(msg)
			}
		case <-time.After(3 * time.Second):
			t.Fatal("missing wake-up on stderr")
		}
		batch := call(k + 2)
		elapsed += time.Since(start)
		if batch.PopupCount != 2 || len(batch.Events) != 2 {
			t.Fatal("burst count", batch)
		}
	}
	if call(runs+2).PopupCount != 0 {
		t.Fatal("batch delivered twice")
	}
	t.Logf("Mean time from enqueue to receipt of two synthetic events over %d batches: %v", runs, elapsed/runs)
}
