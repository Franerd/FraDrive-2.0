package main

import (
	"crypto/ed25519"
	"crypto/sha256"
	"encoding/json"
	"fmt"
	"net/http"
	"net/http/httptest"
	"testing"
)

func TestPilotIsolation(t *testing.T) {
	pub, priv, err := ed25519.GenerateKey(nil)
	must(t, err)
	body := []byte("fixture")
	for _, tc := range []struct {
		name  string
		pilot bool
		scope string
		ok    bool
	}{
		{"pilot", true, "pilot", true}, {"stable", false, "", true},
		{"stableAsPilot", true, "", false}, {"pilotAsStable", false, "pilot", false},
		{"unknown", true, "other", false}, {"missingPilot", true, "pilot", false},
	} {
		t.Run(tc.name, func(t *testing.T) {
			path := "/latest/download/manifest.json"
			if tc.pilot {
				path = "/download/pilot-channel/manifest.json"
			}
			raw, err := json.Marshal(struct{ Version, SHA256, Channel string }{"2.0.0.2", fmt.Sprintf("%x", sha256.Sum256(body)), tc.scope})
			must(t, err)
			sig := ed25519.Sign(priv, raw)
			srv := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
				switch r.URL.Path {
				case path:
					if tc.name == "missingPilot" {
						http.NotFound(w, r)
						return
					}
					w.Write(raw)
				case path + ".sig":
					w.Write(sig)
				case "/download/v2.0.0.2/FraDrive-win-x64.zip":
					if !tc.ok {
						t.Error("unexpected download")
					}
					w.Write(body)
				default:
					t.Error("unexpected path")
					http.NotFound(w, r)
				}
			}))
			defer srv.Close()
			_, b, e := fetchTrack(srv.Client(), srv.URL+"/", pub, "2.0.0.1", tc.pilot)
			if (e == nil) != tc.ok || tc.ok && string(b) != string(body) {
				t.Fatal("channel result", e)
			}
		})
	}
}
