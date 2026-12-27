package main

import (
	"context"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

func TestAsyncCacheReuse(t *testing.T) {
	dir := t.TempDir()
	mkdir := func(name string) string {
		root := filepath.Join(dir, name)
		if err := os.MkdirAll(filepath.Join(root, "bars"), 0700); err != nil {
			t.Fatal(err)
		}
		return root
	}
	current, old, earlier := mkdir("Market14"), mkdir("Market13"), mkdir("Market12")
	e, p := sigFixture(sigRule("up"))
	e.dir = current
	h := p.hist
	p.setHistory(History{})
	file := func(root string) string { return filepath.Join(root, "bars", p.Code+".json") }
	save := func(root string, value History) {
		if err := storeFile(file(root), value); err != nil {
			t.Fatal(err)
		}
	}
	h.Via = "old"
	save(earlier, h)
	t.Setenv("STOCKRADAR_PRIOR_MARKETS", "")
	e.loadBars(context.Background())
	if p.end() != "" {
		t.Fatal("found legacy data without launcher's permission")
	}
	list := []string{"../Market13", "Market14", "Market20", "Market13", "Market12"}
	t.Setenv("STOCKRADAR_PRIOR_MARKETS", strings.Join(list, string(os.PathListSeparator)))
	if n := len(barFolders(current)); n != 3 {
		t.Fatalf("expected current plus two earlier directories, got %d", n)
	}
	if n := len(barFolders(mkdir("custom"))); n != 1 {
		t.Fatal("custom folder picked up legacy histories")
	}
	done := make(chan struct{})
	go func() {
		e.loadBars(context.Background())
		close(done)
	}()
	select {
	case <-done:
	case <-time.After(5 * time.Second):
		t.Fatal("background loading stalled")
	}
	if p.hist.Via != "old" || p.end() == "" {
		t.Fatal("missing read-through cache from skipped version")
	}
	if _, err := os.Stat(file(current)); !os.IsNotExist(err) {
		t.Fatal("legacy cache copied to current version")
	}
	load := func() string {
		p.setHistory(History{})
		e.loadBars(context.Background())
		return p.hist.Via
	}
	h.Via = "previous"
	save(old, h)
	if load() != "previous" {
		t.Fatal("preferred oldest cache")
	}
	h.Via = "new"
	e.persistBars(h)
	if load() != "new" {
		t.Fatal("overrode current cache")
	}
	var prior History
	if err := readFile(file(old), &prior); err != nil || prior.Via != "previous" {
		t.Fatal("updating bars changed an older cache")
	}
	h.Code = "sh600001"
	save(current, h)
	if load() != "" {
		t.Fatal("accepted mismatched code or hid corruption with older data")
	}
	if _, ok := cachedHistory(barFolders(current), "../Market13"); ok {
		t.Fatal("accepted invalid symbol")
	}
	if err := os.WriteFile(file(current), make([]byte, 128*1024+1), 0600); err != nil {
		t.Fatal(err)
	}
	if load() != "" {
		t.Fatal("oversized cache accepted")
	}
}

func TestCacheRejectsLinks(t *testing.T) {
	dir := t.TempDir()
	e, p := sigFixture(sigRule("up"))
	e.dir = filepath.Join(dir, "Market14")
	old := filepath.Join(dir, "Market13", "bars")
	for _, path := range []string{filepath.Join(e.dir, "bars"), old} {
		if err := os.MkdirAll(path, 0700); err != nil {
			t.Fatal(err)
		}
	}
	source := filepath.Join(dir, "alternate.json")
	if err := storeFile(source, p.hist); err != nil {
		t.Fatal(err)
	}
	if err := os.Symlink(source, filepath.Join(old, p.Code+".json")); err != nil {
		t.Skip("creating symlinks not supported on this machine")
	}
	t.Setenv("STOCKRADAR_PRIOR_MARKETS", "Market13")
	p.setHistory(History{})
	e.loadBars(context.Background())
	if p.end() != "" {
		t.Fatal("followed linked cached history")
	}
}
