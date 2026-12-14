package main

import (
	"archive/zip"
	"bytes"
	"crypto/ed25519"
	"crypto/sha256"
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"net/url"
	"os"
	"path/filepath"
	"testing"
)

func must(t *testing.T, e error) {
	t.Helper()
	if e != nil {
		t.Fatal(e)
	}
}
func put(t *testing.T, p, s string) {
	must(t, os.MkdirAll(filepath.Dir(p), 0700))
	must(t, os.WriteFile(p, []byte(s), 0600))
}
func check(t *testing.T, p, s string) {
	b, e := os.ReadFile(p)
	must(t, e)
	if string(b) != s {
		t.Fatal(p)
	}
}
func archive(t *testing.T, files map[string][]byte) []byte {
	var buf bytes.Buffer
	z := zip.NewWriter(&buf)
	for n, b := range files {
		w, e := z.Create(n)
		must(t, e)
		_, e = w.Write(b)
		must(t, e)
	}
	must(t, z.Close())
	return buf.Bytes()
}
func signed(t *testing.T, b []byte, mode string) (manifest, []byte, error) {
	pub, priv, e := ed25519.GenerateKey(nil)
	must(t, e)
	raw, e := json.Marshal(manifest{Version: "2.0.0.2", SHA256: fmt.Sprintf("%x", sha256.Sum256(b))})
	must(t, e)
	sig := ed25519.Sign(priv, raw)
	old := "2.0.0.1"
	switch mode {
	case "manifest":
		raw[1] ^= 1
	case "signature":
		sig[0] ^= 1
	case "package":
		b = append(b, 0)
	case "replay":
		old = "2.0.0.2"
	case "downgrade":
		old = "2.0.0.3"
	case "badVersion":
		old = "01.2.0.0"
	case "foreign":
		pub, _, _ = ed25519.GenerateKey(nil)
	}
	s := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		switch r.URL.Path {
		case "/latest/download/manifest.json":
			w.Write(raw)
		case "/latest/download/manifest.json.sig":
			w.Write(sig)
		case "/download/v2.0.0.2/FraDrive-win-x64.zip":
			w.Write(b)
		default:
			http.NotFound(w, r)
		}
	}))
	defer s.Close()
	return fetch(s.Client(), s.URL+"/", pub, old)
}
func TestValidation(t *testing.T) {
	for _, mode := range []string{"manifest", "signature", "package", "replay", "downgrade", "badVersion", "foreign"} {
		t.Run(mode, func(t *testing.T) {
			if _, _, e := signed(t, []byte("pkg"), mode); e == nil {
				t.Fatal(mode)
			}
		})
	}
	for _, a := range []string{"http://github.com", "https://github.com.example.com", "https://user@github.com"} {
		u, _ := url.Parse(a)
		if trusted(u) {
			t.Fatal(a)
		}
	}
	if _, e := download(client(), "http://github.com", 10); e == nil {
		t.Fatal("http")
	}
}
func TestLock(t *testing.T) {
	done, e := lock()
	must(t, e)
	defer done()
	if done2, e := lock(); e == nil {
		done2()
		t.Fatal("duplicate")
	}
}
func TestRecovery(t *testing.T) {
	for _, name := range []string{"current/.trial", "missing"} {
		root := t.TempDir()
		if name != "missing" {
			put(t, filepath.Join(root, name), "trial")
		}
		put(t, filepath.Join(root, "previous", "version.txt"), "2.0.0.1")
		must(t, restore(root))
		check(t, filepath.Join(root, "current", "version.txt"), "2.0.0.1")
	}
}
