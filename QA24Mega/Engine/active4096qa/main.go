package main

import (
	"encoding/base64"
	"encoding/json"
	"errors"
	mega "github.com/t3rm1n4l/go-mega"
	"io"
	"net/http"
	"os"
	"regexp"
	"time"
)

type request struct {
	SessionID, MasterKey, Folder, FolderID, FileID, FileName string
	Size                                                     int64
	EmptyOnly                                                bool
}
type proof struct {
	Folder, FolderID, FileID                        string
	Bytes                                           int64
	BeforeFree, AfterFree                           uint64
	DeletedFile, DeletedEmptyFolder, VerifiedAbsent bool
	Error                                           string
}

func clean(q request, p *proof) error {
	id := regexp.MustCompile("^[A-Za-z0-9_-]{8}$")
	if !regexp.MustCompile("^FraDrive-Envio-MEGA-[0-9a-f]{32}$").MatchString(q.Folder) || !id.MatchString(q.FolderID) || q.EmptyOnly && (q.FileID != "" || q.Size != 0) || !q.EmptyOnly && (!id.MatchString(q.FileID) || q.Size != 4<<30 || q.FileName != "sample4096.bin") {
		return errors.New("invalid exact trial identity")
	}
	k, e := base64.StdEncoding.DecodeString(q.MasterKey)
	if e != nil || len(k) != 16 || q.SessionID == "" {
		return errors.New("invalid session")
	}
	defer clear(k)
	login := func() (*mega.Mega, error) {
		m := mega.New().SetLogger(nil).SetDebugger(nil).SetClient(&http.Client{Timeout: 25 * time.Second})
		m.SetHTTPS(true)
		m.SetRetries(4)
		return m, m.LoginWithKeys(q.SessionID, k)
	}
	m, e := login()
	if e != nil {
		return errors.New("session unavailable")
	}
	rows, e := m.FS.GetChildren(m.FS.GetRoot())
	if e != nil {
		return errors.New("root unavailable")
	}
	var folder *mega.Node
	for _, n := range rows {
		if n.GetName() == q.Folder {
			if folder != nil || n.GetHash() != q.FolderID || n.GetType() != mega.FOLDER {
				return errors.New("folder identity conflict")
			}
			folder = n
		}
	}
	if folder == nil {
		return errors.New("exact active folder missing")
	}
	ch, e := m.FS.GetChildren(folder)
	if e != nil {
		return errors.New("folder unavailable")
	}
	if q.EmptyOnly && len(ch) != 0 || !q.EmptyOnly && (len(ch) != 1 || ch[0].GetHash() != q.FileID || ch[0].GetName() != q.FileName || ch[0].GetType() != mega.FILE || ch[0].GetSize() != q.Size) {
		return errors.New("folder contents not exact; no deletion")
	}
	before, e := m.GetQuota()
	if e != nil || before.Mstrg < before.Cstrg {
		return errors.New("quota unavailable")
	}
	p.Folder = q.Folder
	p.FolderID = q.FolderID
	p.FileID = q.FileID
	p.Bytes = q.Size
	p.BeforeFree = before.Mstrg - before.Cstrg
	if !q.EmptyOnly {
		if e = m.Delete(ch[0], true); e != nil {
			return errors.New("exact file deletion not confirmed")
		}
		p.DeletedFile = true
	}
	ch, e = m.FS.GetChildren(folder)
	if e != nil || len(ch) != 0 {
		return errors.New("folder not empty after check")
	}
	if e = m.Delete(folder, true); e != nil {
		return errors.New("exact empty folder deletion not confirmed")
	}
	p.DeletedEmptyFolder = true
	fresh, e := login()
	if e != nil {
		return errors.New("independent verification unavailable")
	}
	if fresh.FS.HashLookup(q.FolderID) != nil || !q.EmptyOnly && fresh.FS.HashLookup(q.FileID) != nil {
		return errors.New("objects remain")
	}
	p.VerifiedAbsent = true
	after, e := fresh.GetQuota()
	if e != nil || after.Mstrg < after.Cstrg {
		return errors.New("post-delete quota unavailable")
	}
	p.AfterFree = after.Mstrg - after.Cstrg
	return nil
}
func main() {
	var q request
	var p proof
	d := json.NewDecoder(io.LimitReader(os.Stdin, 16384))
	d.DisallowUnknownFields()
	e := d.Decode(&q)
	if e != nil {
		p.Error = "invalid request"
	} else if e = clean(q, &p); e != nil {
		p.Error = e.Error()
	}
	json.NewEncoder(os.Stdout).Encode(p)
	if p.Error != "" {
		os.Exit(1)
	}
}
