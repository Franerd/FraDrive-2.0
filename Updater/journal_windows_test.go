package main

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestJournalPurge(t *testing.T) {
	home := t.TempDir()
	profile := filepath.Join(home, "FraDrive2", "units.bin")
	cache := filepath.Join(home, "FraDrive2", "Cache")
	id := strings.Repeat("a", 32)
	journal := filepath.Join(cache, "drive", strings.Repeat("b", 64), "protected-v1", id+".json")
	put(t, profile, "saved")
	good := "{\"id\":\"" + id + "\",\"version\":1,\"final\":\"a\",\"temporary\":\"a.fradrive-incomplete-" + id + "\",\"md5\":\"" + id + "\",\"expected\":12,\"accepted\":12,\"state\":\"confirmed\"}"
	for _, state := range []string{"writing", "confirming", "promoting", "uncertain", "failed", "foreign"} {
		raw := strings.Replace(good, "confirmed", state, 1)
		put(t, journal, raw)
		if purgeProfile(home) == nil {
			t.Fatal(state)
		}
		check(t, profile, "saved")
		check(t, journal, raw)
	}
	for _, raw := range []string{"?", strings.Replace(good, "12", "13", 1)} {
		put(t, journal, raw)
		if purgeProfile(home) == nil {
			t.Fatal("invalid journal")
		}
		check(t, profile, "saved")
	}
	put(t, journal, good)
	if err := purgeProfile(home); err != nil {
		t.Fatal(err)
	}
	if _, err := os.Stat(journal); !os.IsNotExist(err) {
		t.Fatal("confirmed journal retained")
	}
}
