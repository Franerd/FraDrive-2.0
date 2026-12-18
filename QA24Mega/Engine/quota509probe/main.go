package main

import (
	"crypto/rand"
	"crypto/sha256"
	"encoding/base64"
	"encoding/hex"
	"encoding/json"
	"errors"
	mega "github.com/t3rm1n4l/go-mega"
	"io"
	"net/http"
	"os"
	"strconv"
	"sync"
	"time"
)

type auth struct{ SessionId, MasterKey string }
type observer struct {
	mu         sync.Mutex
	Status     []int
	RetryAfter string
	TimeLeft   string
	Quota509   bool
}

func (t *observer) RoundTrip(r *http.Request) (*http.Response, error) {
	resp, e := http.DefaultTransport.RoundTrip(r)
	if resp != nil {
		t.mu.Lock()
		t.Status = append(t.Status, resp.StatusCode)
		if resp.StatusCode == 509 {
			t.Quota509 = true
			if h := resp.Header.Get("Retry-After"); h != "" {
				if _, x := strconv.ParseInt(h, 10, 64); x == nil {
					t.RetryAfter = h
				} else if _, x = http.ParseTime(h); x == nil {
					t.RetryAfter = h
				}
			}
			if h := resp.Header.Get("X-Mega-Time-Left"); h != "" {
				if _, x := strconv.ParseInt(h, 10, 64); x == nil {
					t.TimeLeft = h
				}
			}
		}
		t.mu.Unlock()
	}
	return resp, e
}
func main() {
	const n = 131072
	o := &observer{}
	out := map[string]any{"preflightOnly": true, "bytes": n, "checkedUtc": time.Now().UTC(), "remoteClean": false, "sha256Verified": false}
	defer func() {
		o.mu.Lock()
		out["httpStatus"] = o.Status
		out["retryAfter"] = o.RetryAfter
		out["providerTimeLeftHeader"] = o.TimeLeft
		out["http509Observed"] = o.Quota509
		o.mu.Unlock()
		json.NewEncoder(os.Stdout).Encode(out)
	}()
	var a auth
	if json.NewDecoder(io.LimitReader(os.Stdin, 8192)).Decode(&a) != nil {
		out["result"] = "invalid session"
		return
	}
	key, e := base64.StdEncoding.DecodeString(a.MasterKey)
	if e != nil || len(key) != 16 {
		out["result"] = "invalid session"
		return
	}
	defer clear(key)
	login := func() (*mega.Mega, error) {
		m := mega.New().SetLogger(nil).SetDebugger(nil).SetClient(&http.Client{Transport: o, Timeout: 25 * time.Second})
		m.SetRetries(4)
		m.SetHTTPS(true)
		return m, m.LoginWithKeys(a.SessionId, key)
	}
	m, e := login()
	if e != nil {
		out["result"] = "session unavailable"
		return
	}
	q, e := m.GetQuota()
	if e != nil || q.Mstrg < q.Cstrg {
		out["result"] = "quota unavailable"
		return
	}
	out["storageFreeBefore"] = q.Mstrg - q.Cstrg
	rnd := make([]byte, 16)
	if _, e = rand.Read(rnd); e != nil {
		out["result"] = "random unavailable"
		return
	}
	name := "FraDrive-QA-MEGA-509-" + hex.EncodeToString(rnd)
	out["folder"] = name
	rootChildren, e := m.FS.GetChildren(m.FS.GetRoot())
	if e != nil {
		out["result"] = "root listing unavailable"
		return
	}
	for _, x := range rootChildren {
		if x.GetName() == name {
			out["result"] = "test folder collision"
			return
		}
	}
	folder, e := m.CreateDir(name, m.FS.GetRoot())
	if e != nil || folder == nil {
		out["result"] = "folder creation uncertain"
		return
	}
	folderID := folder.GetHash()
	out["folderId"] = folderID
	var fileID string
	defer func() {
		fresh, e := login()
		if e != nil {
			out["cleanupError"] = "fresh session unavailable"
			return
		}
		f := fresh.FS.HashLookup(folderID)
		if f == nil || f.GetName() != name || f.GetType() != mega.FOLDER {
			out["cleanupError"] = "folder identity missing"
			return
		}
		children, e := fresh.FS.GetChildren(f)
		if e != nil {
			out["cleanupError"] = "folder list unavailable"
			return
		}
		if len(children) > 1 {
			out["cleanupError"] = "folder not exclusive"
			return
		}
		if len(children) == 1 {
			x := children[0]
			if fileID == "" || x.GetHash() != fileID || x.GetType() != mega.FILE || x.GetName() != "probe.bin" || x.GetSize() != n {
				out["cleanupError"] = "file identity not confirmed"
				return
			}
			if e = fresh.Delete(x, true); e != nil {
				out["cleanupError"] = "file deletion not confirmed"
				return
			}
		}
		children, e = fresh.FS.GetChildren(f)
		if e != nil || len(children) != 0 {
			out["cleanupError"] = "folder not empty"
			return
		}
		if e = fresh.Delete(f, true); e != nil {
			out["cleanupError"] = "folder deletion not confirmed"
			return
		}
		check, e := login()
		if e != nil || check.FS.HashLookup(folderID) != nil || (fileID != "" && check.FS.HashLookup(fileID) != nil) {
			out["cleanupError"] = "verification failed"
			return
		}
		after, e := check.GetQuota()
		if e == nil && after.Mstrg >= after.Cstrg {
			out["storageFreeAfter"] = after.Mstrg - after.Cstrg
		}
		out["remoteClean"] = true
	}()
	content := make([]byte, n)
	if _, e = rand.Read(content); e != nil {
		out["result"] = "random unavailable"
		return
	}
	hash := sha256.Sum256(content)
	u, e := m.NewUpload(folder, "probe.bin", n)
	if e != nil {
		out["result"] = "upload session failed"
		out["transferLimited"] = errors.Is(e, mega.ETRANSFERLIMIT)
		return
	}
	if u.Chunks() != 1 {
		out["result"] = "unexpected chunk count"
		return
	}
	if e = u.UploadChunk(0, append([]byte(nil), content...)); e != nil {
		out["result"] = "upload block failed"
		out["transferLimited"] = errors.Is(e, mega.ETRANSFERLIMIT)
		return
	}
	f, e := u.Finish()
	if e != nil || f == nil {
		out["result"] = "upload confirmation uncertain"
		return
	}
	fileID = f.GetHash()
	out["fileId"] = fileID
	reader, e := login()
	for attempt := 1; e != nil && attempt <= 2 && !errors.Is(e, mega.ETRANSFERLIMIT) && !errors.Is(e, mega.ESID); attempt++ {
		time.Sleep(2 * time.Second)
		reader, e = login()
	}
	if e != nil {
		out["result"] = "independent session unavailable"
		out["transferLimited"] = errors.Is(e, mega.ETRANSFERLIMIT)
		switch {
		case errors.Is(e, mega.ESID):
			out["loginCategory"] = "expired session"
		case errors.Is(e, mega.EAGAIN) || errors.Is(e, mega.ERATELIMIT):
			out["loginCategory"] = "provider throttled"
		default:
			out["loginCategory"] = "other transient or rejected"
		}
		return
	}
	found := reader.FS.HashLookup(fileID)
	if found == nil || found.GetSize() != n || found.GetName() != "probe.bin" {
		out["result"] = "independent identity failed"
		return
	}
	start := time.Now()
	d, e := reader.NewDownload(found)
	if e != nil {
		out["result"] = "download session failed"
		out["transferLimited"] = errors.Is(e, mega.ETRANSFERLIMIT)
		return
	}
	b, e := d.DownloadChunk(0)
	out["readSeconds"] = time.Since(start).Seconds()
	if e != nil {
		out["result"] = "download block failed"
		out["transferLimited"] = errors.Is(e, mega.ETRANSFERLIMIT)
		return
	}
	if e = d.Finish(); e != nil || len(b) != n || sha256.Sum256(b) != hash {
		out["result"] = "integrity mismatch"
		return
	}
	out["sha256Verified"] = true
	out["result"] = "download preflight passed"
}
func mustChildren(m *mega.Mega, n *mega.Node) []*mega.Node { v, _ := m.FS.GetChildren(n); return v }
