package main

import (
	"os"
	"path/filepath"
	"testing"
)

func TestTransaction(t *testing.T) {
	root := t.TempDir()
	data := t.TempDir()
	cache := filepath.Join(data, "Cache")
	meta := filepath.Join(cache, "webdav", "id", "vfsMeta", "volume", "a")
	profile := filepath.Join(data, "Startup", "webdav.bin")
	old := filepath.Join(root, "current", "version.txt")
	put(t, profile, "private")
	payload := filepath.Join(cache, "webdav", "id", "vfs", "volume", "a")
	put(t, payload, "file")
	if clean(cache) == nil {
		t.Fatal("missing metadata")
	}
	put(t, old, "2.0.0.1")
	b := archive(t, map[string][]byte{"FraDrive.exe": []byte("fake")})
	for _, s := range []string{`{"Dirty":true}`, "{}", "?"} {
		put(t, meta, s)
		if apply(root, cache, "2.0.0.2", b, func(string) error { return nil }) == nil {
			t.Fatal("unsafe")
		}
		check(t, old, "2.0.0.1")
		check(t, meta, s)
	}
	put(t, meta, `{"Dirty":false}`)
	for _, name := range []string{"../bad", "C:/bad", "dir/file", "version.txt"} {
		if apply(root, cache, "2.0.0.2", archive(t, map[string][]byte{name: {1}}), func(string) error { return nil }) == nil {
			t.Fatal(name)
		}
	}
	if apply(root, cache, "2.0.0.2", b, func(string) error { return invalid }) == nil {
		t.Fatal("probe")
	}
	check(t, old, "2.0.0.1")
	check(t, profile, "private")
	check(t, payload, "file")
	check(t, meta, `{"Dirty":false}`)
}
func TestWindowsPackage(t *testing.T) {
	src := os.Getenv("FD_TEST_PACKAGE")
	if src == "" {
		t.Skip("set FD_TEST_PACKAGE to StageLab output")
	}
	files := map[string][]byte{}
	items, e := os.ReadDir(src)
	must(t, e)
	for _, i := range items {
		b, e := os.ReadFile(filepath.Join(src, i.Name()))
		must(t, e)
		files[i.Name()] = b
	}
	root := t.TempDir()
	cache := t.TempDir()
	put(t, filepath.Join(root, "current", "version.txt"), "2.0.0.1")
	m, b, e := signed(t, archive(t, files), "ok")
	must(t, e)
	must(t, apply(root, cache, m.Version, b, probe))
	live := filepath.Join(root, "current")
	check(t, filepath.Join(live, "version.txt"), "2.0.0.2")
	check(t, filepath.Join(root, "previous", "version.txt"), "2.0.0.1")
	delete(files, "FraDrive.ico")
	if apply(root, cache, "2.0.0.3", archive(t, files), probe) == nil {
		t.Fatal("damaged app accepted")
	}
	check(t, filepath.Join(live, "version.txt"), "2.0.0.2")
	must(t, probe(live))
}
