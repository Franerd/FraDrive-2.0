package main

import (
	"crypto/ed25519"
	"crypto/rand"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strconv"
	"sync/atomic"
	"testing"
)

// TestGate9AuthenticatedCandidate uses only a loopback TLS fixture with a key generated
// in memory for this run. The actual .23 archive and immutable .24 staged files are inputs.
// No production channel, signing material, profile, or release is accessed or modified.
func TestGate9AuthenticatedCandidate(t *testing.T) {
	old, stage := os.Getenv("FD_PREVIOUS_23"), os.Getenv("FD_TEST_PACKAGE")
	if old == "" && stage == "" {
		t.Skip("requires verified QA packages")
	}
	if old == "" || stage == "" {
		t.Fatal("set FD_PREVIOUS_23 and FD_TEST_PACKAGE to verified immutable packages")
	}
	previous, e := os.ReadFile(old)
	must(t, e)
	if fmt.Sprintf("%x", sha256.Sum256(previous)) != os.Getenv("FD_PREVIOUS_23_SHA") {
		t.Fatal("official previous archive SHA-256 mismatch")
	}
	files := map[string][]byte{}
	items, e := os.ReadDir(stage)
	must(t, e)
	for _, item := range items {
		if item.IsDir() {
			t.Fatal("unexpected candidate directory")
		}
		b, e := os.ReadFile(filepath.Join(stage, item.Name()))
		must(t, e)
		files[item.Name()] = b
	}
	if len(files) != 18 || len(files["fdprotected.exe.gz"]) == 0 {
		t.Fatal("unexpected candidate inventory")
	}
	payload := archive(t, files)
	hash := fmt.Sprintf("%x", sha256.Sum256(payload))
	pub, priv, e := ed25519.GenerateKey(rand.Reader)
	must(t, e)
	raw, e := json.Marshal(manifest{Version: "2.0.0.24", SHA256: hash})
	must(t, e)
	pilotRaw, e := json.Marshal(manifest{Version: "2.0.0.24", SHA256: hash, Channel: "pilot"})
	must(t, e)
	sig := ed25519.Sign(priv, raw)
	pilotSig := ed25519.Sign(priv, pilotRaw)
	badSig := append([]byte(nil), sig...)
	badSig[0] ^= 1
	t.Logf("QA key SHA-256=%x; payload bytes=%d SHA-256=%s; candidate files=%d", sha256.Sum256(pub), len(payload), hash, len(files))
	if d := os.Getenv("FD_GATE9_EVIDENCE"); d != "" {
		must(t, os.MkdirAll(d, 0700))
		must(t, os.WriteFile(filepath.Join(d, "qa-manifest.json"), raw, 0600))
		must(t, os.WriteFile(filepath.Join(d, "qa-manifest.json.sig"), sig, 0600))
		must(t, os.WriteFile(filepath.Join(d, "qa-public-key.hex"), []byte(hex.EncodeToString(pub)), 0600))
		must(t, os.WriteFile(filepath.Join(d, "qa-pilot-manifest.json"), pilotRaw, 0600))
		must(t, os.WriteFile(filepath.Join(d, "qa-pilot-manifest.json.sig"), pilotSig, 0600))
	}
	root := t.TempDir()
	home := t.TempDir()
	live := filepath.Join(root, "current")
	prev := filepath.Join(root, "previous")
	must(t, os.Mkdir(live, 0700))
	must(t, unpack(live, previous))
	put(t, filepath.Join(live, "version.txt"), "2.0.0.23")
	must(t, probe(live))
	oldExe, e := os.ReadFile(filepath.Join(live, "FraDrive.exe"))
	must(t, e)
	oldHash := sha256.Sum256(oldExe)
	cache := filepath.Join(home, "FraDrive2", "Cache")
	profile := filepath.Join(home, "FraDrive2", "units.bin")
	put(t, profile, "QA fixture; no real token")
	meta := filepath.Join(cache, "webdav", "qa", "vfsMeta", "volume", "sample.bin")
	data := filepath.Join(cache, "webdav", "qa", "vfs", "volume", "sample.bin")
	put(t, data, "QA sample")
	put(t, meta, "{\"Dirty\":false}")
	verifyOld := func(t *testing.T) {
		t.Helper()
		check(t, filepath.Join(live, "version.txt"), "2.0.0.23")
		b, e := os.ReadFile(filepath.Join(live, "FraDrive.exe"))
		must(t, e)
		if sha256.Sum256(b) != oldHash || exists(filepath.Join(live, ".trial")) {
			t.Fatal("old app changed or trial left")
		}
		check(t, profile, "QA fixture; no real token")
		check(t, data, "QA sample")
	}
	var mode atomic.Value
	mode.Store("normal")
	var requests atomic.Int64
	srv := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		k := mode.Load().(string)
		if k == "offline" {
			http.Error(w, "QA unavailable", 503)
			return
		}
		switch r.URL.Path {
		case "/latest/download/manifest.json":
			if k == "pilot-as-stable" {
				w.Write(pilotRaw)
			} else {
				w.Write(raw)
			}
		case "/latest/download/manifest.json.sig":
			switch k {
			case "bad-signature":
				w.Write(badSig)
			case "pilot-as-stable":
				w.Write(pilotSig)
			default:
				w.Write(sig)
			}
		case "/download/pilot-channel/manifest.json":
			w.Write(pilotRaw)
		case "/download/pilot-channel/manifest.json.sig":
			w.Write(pilotSig)
		case "/download/v2.0.0.24/FraDrive-win-x64.zip":
			requests.Add(1)
			if k == "truncated" {
				w.Header().Set("Content-Length", strconv.Itoa(len(payload)))
				w.Write(payload[:65536])
				return
			}
			w.Write(payload)
			if k == "tampered-payload" {
				w.Write([]byte{0})
			}
		default:
			t.Error("unexpected QA URL " + r.URL.Path)
			http.NotFound(w, r)
		}
	}))
	defer srv.Close()
	for _, name := range []string{"offline", "bad-signature", "pilot-as-stable", "truncated", "tampered-payload", "dirty-queue", "desktop-locked", "probe-failure"} {
		t.Run(name, func(t *testing.T) {
			mode.Store(name)
			if name == "dirty-queue" {
				put(t, meta, "{\"Dirty\":true}")
			}
			if name == "desktop-locked" {
				unlock, e := lock()
				must(t, e)
				defer unlock()
			}
			e := automatic(root, cache, srv.Client(), srv.URL+"/", pub, func(dir string) error {
				if name == "probe-failure" {
					must(t, probe(dir))
					return invalid
				}
				t.Fatal("unsafe update reached probe")
				return invalid
			})
			if e == nil {
				t.Fatal("unsafe update accepted")
			}
			verifyOld(t)
			if name == "dirty-queue" {
				check(t, meta, "{\"Dirty\":true}")
				put(t, meta, "{\"Dirty\":false}")
			}
			if name == "probe-failure" {
				check(t, filepath.Join(root, "failed", "version.txt"), "2.0.0.24")
			}
			t.Log("PASS: old current and queue/profile preserved")
		})
	}
	mode.Store("normal")
	t.Run("pilot-qa-channel", func(t *testing.T) {
		m, b, e := fetchTrack(srv.Client(), srv.URL+"/", pub, "2.0.0.23", true)
		must(t, e)
		if m.Channel != "pilot" || m.Version != "2.0.0.24" || sha256.Sum256(b) != sha256.Sum256(payload) {
			t.Fatal("pilot payload mismatch")
		}
	})
	t.Run("authenticated-update", func(t *testing.T) {
		must(t, automatic(root, cache, srv.Client(), srv.URL+"/", pub, probe))
		check(t, filepath.Join(live, "version.txt"), "2.0.0.24")
		check(t, filepath.Join(prev, "version.txt"), "2.0.0.23")
		if exists(filepath.Join(live, ".trial")) {
			t.Fatal("unconfirmed trial")
		}
		for n, b := range files {
			d, e := os.ReadFile(filepath.Join(live, n))
			must(t, e)
			if sha256.Sum256(d) != sha256.Sum256(b) {
				t.Fatal("installed candidate mismatch: " + n)
			}
		}
		check(t, profile, "QA fixture; no real token")
		check(t, data, "QA sample")
		check(t, meta, "{\"Dirty\":false}")
		old, e := os.ReadFile(filepath.Join(prev, "FraDrive.exe"))
		must(t, e)
		if sha256.Sum256(old) != oldHash {
			t.Fatal("previous app mismatch")
		}
		before := requests.Load()
		must(t, automatic(root, cache, srv.Client(), srv.URL+"/", pub, probe))
		if requests.Load() != before {
			t.Fatal("same version caused another payload download")
		}
	})
	t.Run("restore-trial", func(t *testing.T) {
		put(t, filepath.Join(live, ".trial"), "2.0.0.24")
		must(t, restore(root))
		verifyOld(t)
		must(t, probe(live))
		check(t, filepath.Join(root, "failed", "version.txt"), "2.0.0.24")
	})
}
