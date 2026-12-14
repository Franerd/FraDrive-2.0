package main

import (
	"crypto/ed25519"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"strconv"
	"strings"
	"time"
)

const channel = "https://github.com/Franerd/FraDrive-2.0/releases/"
const limit = 512 << 20

var errCurrent = errors.New("versão atual")
var invalid = errors.New("atualização recusada")

const pilotPrefix = "fradrive-pilot-v1:"

var publicKey string // injected at build time, never read from the download
type manifest struct {
	Version, SHA256 string
	Channel         string `json:",omitempty"`
}

func number(s string) (uint64, error) {
	parts := strings.Split(s, ".")
	if len(parts) != 4 {
		return 0, invalid
	}
	var n uint64
	for _, p := range parts {
		v, e := strconv.ParseUint(p, 10, 16)
		if e != nil || strconv.FormatUint(v, 10) != p {
			return 0, invalid
		}
		n = n<<16 | v
	}
	return n, nil
}
func trusted(u *url.URL) bool {
	if u.Scheme != "https" || u.User != nil {
		return false
	}
	switch u.Host {
	case "github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com":
		return true
	}
	return false
}
func download(c *http.Client, addr string, max int64) ([]byte, error) {
	if !strings.HasPrefix(addr, "https://") {
		return nil, invalid
	}
	r, e := c.Get(addr)
	if e != nil {
		return nil, invalid
	}
	defer r.Body.Close()
	if r.StatusCode == 404 {
		return nil, errors.New("recurso ausente no canal de releases")
	}
	if r.StatusCode != 200 || r.ContentLength > max {
		return nil, invalid
	}
	b, e := io.ReadAll(io.LimitReader(r.Body, max+1))
	if e != nil || int64(len(b)) > max {
		return nil, invalid
	}
	return b, nil
}
func client() *http.Client {
	return &http.Client{Timeout: 5 * time.Minute, CheckRedirect: func(req *http.Request, via []*http.Request) error {
		if len(via) > 5 || !trusted(req.URL) {
			return invalid
		}
		return nil
	}}
}
func fetch(c *http.Client, base string, key []byte, current string) (manifest, []byte, error) {
	return fetchTrack(c, base, key, current, false)
}
func fetchTrack(c *http.Client, base string, key []byte, current string, pilot bool) (manifest, []byte, error) {
	var m manifest
	if len(key) != ed25519.PublicKeySize {
		return m, nil, invalid
	}
	path := base + "latest/download/manifest.json"
	if pilot {
		path = base + "download/pilot-channel/manifest.json"
	}
	raw, e := download(c, path, 4096)
	if e != nil {
		return m, nil, e
	}
	sig, e := download(c, path+".sig", 64)
	if e != nil || !ed25519.Verify(key, raw, sig) || json.Unmarshal(raw, &m) != nil {
		return m, nil, invalid
	}
	if (pilot && m.Channel != "pilot") || (!pilot && m.Channel != "") {
		return m, nil, invalid
	}
	old, e := number(current)
	next, err := number(m.Version)
	if e == nil && err == nil && next == old {
		return m, nil, errCurrent
	}
	if e != nil || err != nil || next < old || len(m.SHA256) != 64 {
		return m, nil, invalid
	}
	pkg, e := download(c, base+"download/v"+m.Version+"/FraDrive-win-x64.zip", limit)
	if e != nil || !strings.EqualFold(fmt.Sprintf("%x", sha256.Sum256(pkg)), m.SHA256) {
		return m, nil, invalid
	}
	return m, pkg, nil
}
func productionKey() ([]byte, error) {
	k, e := hex.DecodeString(strings.TrimPrefix(publicKey, pilotPrefix))
	if e != nil || len(k) != 32 || strings.Trim(string(k), "\x00") == "" {
		return nil, errors.New("canal sem chave pública de produção")
	}
	return k, nil
}
