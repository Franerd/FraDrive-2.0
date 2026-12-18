package main

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestPurgeProfile(t *testing.T) {
	home := t.TempDir()
	profile := filepath.Join(home, "FraDrive2", "units.bin")
	queue := filepath.Join(home, "FraDrive2", "queue-v1.json")
	other := filepath.Join(home, "FraDrive2Dev", "src", "keep.txt")
	client := filepath.Join(home, "FraDrive2Dev", "google.oauth.json")
	session := filepath.Join(home, "FraDrive2Dev", "Sessions", strings.Repeat("a", 64)+".dpapi")
	engine := filepath.Join(home, "FraDrive2", "Engines", strings.Repeat("a", 32)+"-fdqueue.exe")
	keepEngine := filepath.Join(home, "FraDrive2", "Engines", strings.Repeat("b", 32)+"-unrelated.exe")
	cache := filepath.Join(home, "FraDrive2", "Cache", "terabox", strings.Repeat("B", 64), "root-v1")
	meta := filepath.Join(cache, "vfsMeta", "remote", "one")
	data := filepath.Join(cache, "vfs", "remote", "one")
	for _, s := range []string{profile, queue, client, other, session, data, engine, keepEngine} {
		put(t, s, "saved")
	}
	if purgeProfile(home) == nil {
		t.Fatal("missing metadata")
	}
	put(t, meta, `{"Dirty":true}`)
	if purgeProfile(home) == nil {
		t.Fatal("dirty")
	}
	for _, s := range []string{profile, queue, client, other, session, data, engine, keepEngine} {
		check(t, s, "saved")
	}
	put(t, meta, `{"Dirty":false}`)
	must(t, purgeProfile(home))
	check(t, other, "saved")
	check(t, keepEngine, "saved")
	for _, s := range []string{profile, queue, client, session, data, meta, engine} {
		if _, err := os.Stat(s); !os.IsNotExist(err) {
			t.Fatal(s)
		}
	}
	must(t, purgeProfile(home))
}
