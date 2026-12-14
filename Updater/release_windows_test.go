package main

import (
	"encoding/hex"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestReleaseAssets(t *testing.T) {
	d := os.Getenv("FD_SIGNED_RELEASE")
	if d == "" {
		t.Skip("set FD_SIGNED_RELEASE to the stable assets directory")
	}
	read := func(p string) []byte { b, e := os.ReadFile(p); must(t, e); return b }
	key, e := hex.DecodeString(strings.TrimSpace(string(read("../Installer/stable.pub"))))
	must(t, e)
	ver := os.Getenv("FD_VERSION")
	v, e := number(ver)
	if e != nil || v == 0 {
		t.Fatal("invalid FD_VERSION")
	}
	root := t.TempDir()
	cache := t.TempDir()
	live := filepath.Join(root, "current", "version.txt")
	put(t, live, "2.0.0.1")
	mux := http.NewServeMux()
	for _, file := range []string{"manifest.json", "manifest.json.sig", "FraDrive-win-x64.zip"} {
		addr := "/latest/download/" + file
		if strings.HasSuffix(file, ".zip") {
			addr = "/download/v" + ver + "/" + file
		}
		mux.HandleFunc(addr, func(w http.ResponseWriter, r *http.Request) { http.ServeFile(w, r, filepath.Join(d, file)) })
	}
	srv := httptest.NewTLSServer(mux)
	defer srv.Close()
	must(t, automatic(root, cache, srv.Client(), srv.URL+"/", key, probe))
	check(t, live, ver)
	must(t, automatic(root, cache, srv.Client(), srv.URL+"/", key, probe))
	check(t, filepath.Join(root, "previous", "version.txt"), "2.0.0.1")
}
