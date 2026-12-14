package main

import (
	"crypto/ed25519"
	"crypto/sha256"
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"testing"
)

func TestAutomaticExit(t *testing.T) {
	for _, mode := range []string{"valid", "same", "older", "badSignature", "badZip", "reopened", "pending", "changed", "disabled", "offline", "broken"} {
		t.Run(mode, func(t *testing.T) {
			root := t.TempDir()
			cache := filepath.Join(t.TempDir(), "Cache")
			live := filepath.Join(root, "current", "version.txt")
			put(t, live, "2.0.0.2")
			pub, priv, e := ed25519.GenerateKey(nil)
			must(t, e)
			target := "2.0.0.3"
			if mode == "same" {
				target = "2.0.0.2"
			}
			if mode == "older" {
				target = "2.0.0.1"
			}
			b := archive(t, map[string][]byte{"FraDrive.exe": []byte("fixture")})
			raw, e := json.Marshal(manifest{Version: target, SHA256: fmt.Sprintf("%x", sha256.Sum256(b))})
			must(t, e)
			sig := ed25519.Sign(priv, raw)
			if mode == "badSignature" {
				sig[1] ^= 1
			}
			if mode == "badZip" {
				b[0] ^= 1
			}
			if mode == "disabled" {
				put(t, filepath.Join(filepath.Dir(cache), "updates.disabled"), "")
			}
			if mode == "pending" {
				put(t, filepath.Join(cache, "webdav", "qa", "vfsMeta", "drive", "file"), "{\"Dirty\":true}")
			}
			if mode == "reopened" {
				unlock, err := lock()
				must(t, err)
				defer unlock()
			}
			srv := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
				if mode == "disabled" {
					t.Error("network despite opt-out")
				}
				if mode == "offline" {
					http.Error(w, "offline", 503)
					return
				}
				switch r.URL.Path {
				case "/latest/download/manifest.json":
					w.Write(raw)
				case "/latest/download/manifest.json.sig":
					w.Write(sig)
				case "/download/v2.0.0.3/FraDrive-win-x64.zip":
					if mode == "changed" {
						if os.WriteFile(live, []byte("2.0.0.4"), 0600) != nil {
							t.Error("fixture")
						}
					}
					w.Write(b)
				default:
					t.Error("unexpected download")
					http.NotFound(w, r)
				}
			}))
			defer srv.Close()
			e = automatic(root, cache, srv.Client(), srv.URL+"/", pub, func(string) error {
				if mode == "broken" {
					return invalid
				}
				return nil
			})
			if (e == nil) != (mode == "valid" || mode == "same" || mode == "disabled") {
				t.Fatal(mode, e)
			}
			want := "2.0.0.2"
			if mode == "valid" {
				want = target
			}
			if mode == "changed" {
				want = "2.0.0.4"
			}
			check(t, live, want)
		})
	}
}
