package main

import (
	"os"
	"path/filepath"
	"strings"
	"testing"
)

// TestUpgrade24 exercises the actual previous payload and staged candidate in a disposable home.
func TestUpgrade24(t *testing.T) {
	old, stage := os.Getenv("FD_PREVIOUS_23"), os.Getenv("FD_TEST_PACKAGE")
	if old == "" || stage == "" {
		t.Skip("requires .23 archive and .24 package")
	}
	previous, err := os.ReadFile(old)
	must(t, err)
	files := map[string][]byte{}
	items, err := os.ReadDir(stage)
	must(t, err)
	for _, item := range items {
		data, err := os.ReadFile(filepath.Join(stage, item.Name()))
		must(t, err)
		files[item.Name()] = data
	}
	if len(files["fdprotected.exe.gz"]) == 0 {
		t.Fatal("missing protected motor")
	}
	root, home := t.TempDir(), t.TempDir()
	live := filepath.Join(root, "current")
	must(t, os.Mkdir(live, 0700))
	must(t, unpack(live, previous))
	put(t, filepath.Join(live, "version.txt"), "2.0.0.23")
	must(t, probe(live))
	cache := filepath.Join(home, "FraDrive2", "Cache")
	journal := filepath.Join(cache, "drive", strings.Repeat("a", 64), "protected-v1", strings.Repeat("b", 32)+".json")
	profile := filepath.Join(home, "FraDrive2", "units.bin")
	put(t, journal, "{\"state\":\"writing\",\"accepted\":524288}")
	put(t, profile, "fixture")
	payload := archive(t, files)
	if apply(root, cache, "2.0.0.24", payload, func(string) error { return invalid }) == nil {
		t.Fatal("failed probe ignored")
	}
	check(t, filepath.Join(live, "version.txt"), "2.0.0.23")
	must(t, probe(live))
	check(t, journal, "{\"state\":\"writing\",\"accepted\":524288}")
	must(t, apply(root, cache, "2.0.0.24", payload, probe))
	check(t, filepath.Join(live, "version.txt"), "2.0.0.24")
	check(t, filepath.Join(root, "previous", "version.txt"), "2.0.0.23")
	check(t, profile, "fixture")
	check(t, journal, "{\"state\":\"writing\",\"accepted\":524288}")
}
