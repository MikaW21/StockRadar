package main

import (
	"context"
	"net/url"
	"strings"
	"testing"
)

func TestLargeLibrary(t *testing.T) {
	e := createEngine(t.TempDir())
	codes := e.names[:4000]
	rule := &e.conf.Rules[0]
	rule.ImportedOnly = true
	if rule.accepts(e.stocks[codes[0]].Stock) {
		t.Fatal("uninitialized rule should fail closed")
	}
	raw := strings.Join(codes, ",")
	state := e.handle(context.Background(), command{Action: "state", Query: "filter=imported&page=134&bookId=a&book=" + raw}).(overview)
	if state.Count != 4000 || len(state.Rows) != 10 || state.BookID != "a" {
		t.Fatalf("bad page %d/%d", state.Count, len(state.Rows))
	}
	if !rule.accepts(e.stocks[codes[0]].Stock) || rule.accepts(e.stocks[e.names[4000]].Stock) {
		t.Fatal("wrong rule coverage")
	}
	if err := e.configure(e.conf); err != nil {
		t.Fatal(err)
	}
	if !e.conf.Rules[0].accepts(e.stocks[codes[20]].Stock) {
		t.Fatal("configuration lost imports")
	}
	if err := e.setImports("b", "bad"); err == nil || e.imports.id != "a" {
		t.Fatal("accepted invalid code")
	}
	if err := e.setImports("b", ""); err != nil {
		t.Fatal(err)
	}
	if e.view(url.Values{"filter": {"imported"}}).Count != 0 || e.conf.Rules[0].accepts(e.stocks[codes[0]].Stock) {
		t.Fatal("empty list leaked")
	}
	if !e.conf.Rules[2].accepts(e.stocks[codes[0]].Stock) {
		t.Fatal("unrestricted rule affected")
	}
	if _, bad := e.inspect(codes[0]).(failure); bad {
		t.Fatal("missing symbol")
	}
	if _, bad := e.inspect("sh000001").(failure); !bad {
		t.Fatal("bad lookup")
	}
}
