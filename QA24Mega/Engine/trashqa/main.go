// Laboratory-only cleanup of exact performance/direct trial objects.
// Reads session data from stdin; never logs credentials or lists personal files.
package main

import (
	"encoding/base64"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"os"
	"regexp"

	mega "github.com/t3rm1n4l/go-mega"
)

type request struct {
	SessionID string
	MasterKey string
	FileID    string
	FileName  string
	Folder    string
	FolderID  string
	Size      int64
	EmptyOnly bool
}
type proof struct {
	FileID             string
	FolderID           string
	Folder             string
	Bytes              int64
	BeforeFree         uint64
	AfterFree          uint64
	DeletedFile        bool
	DeletedEmptyFolder bool
	VerifiedAbsent     bool
}

func login(q request, key []byte) (*mega.Mega, error) {
	m := mega.New().SetLogger(nil).SetDebugger(nil)
	if e := m.LoginWithKeys(q.SessionID, key); e != nil {
		return nil, errors.New("session unavailable")
	}
	return m, nil
}
func clean(q request) (proof, error) {
	var p proof
	id := regexp.MustCompile("^[A-Za-z0-9_-]{8}$")
	performance := regexp.MustCompile("^FraDrive-QA-MEGA-PERF-[0-9a-f]{32}$").MatchString(q.Folder) &&
		((q.Size == 1<<30 && q.FileName == "sample1024.bin") || (q.Size == 8<<20 && q.FileName == "sample8.bin"))
	direct := regexp.MustCompile("^FraDrive-Envio-MEGA-[0-9a-f]{32}$").MatchString(q.Folder) &&
		((q.Size == 8<<20 && q.FileName == "sample8.bin") || (q.Size == 256<<20 && q.FileName == "sample256.bin") || (q.Size == 1<<30 && q.FileName == "sample1024.bin") || (q.Size == 4<<30 && q.FileName == "sample4096.bin")) && id.MatchString(q.FolderID)
	empty := q.EmptyOnly && q.FileID == "" && q.Size == 0 && id.MatchString(q.FolderID) && (regexp.MustCompile("^FraDrive-Envio-MEGA-[0-9a-f]{32}$").MatchString(q.Folder) || q.Folder == "sample8.bin")
	if (!empty && ((!performance && !direct) || !id.MatchString(q.FileID))) ||
		len(q.SessionID) == 0 || len(q.SessionID) > 4096 {
		return p, errors.New("trial identity invalid")
	}
	key, e := base64.StdEncoding.DecodeString(q.MasterKey)
	if e != nil || len(key) != 16 {
		return p, errors.New("session invalid")
	}
	defer clear(key)
	m, e := login(q, key)
	if e != nil {
		return p, e
	}
	children, e := m.FS.GetChildren(m.FS.GetTrash())
	if e != nil {
		return p, errors.New("trash unavailable")
	}
	var file, folder *mega.Node
	for _, n := range children {
		if n.GetHash() == q.FileID {
			if file != nil || n.GetName() != q.FileName || n.GetType() != mega.FILE || n.GetSize() != q.Size {
				return p, errors.New("file identity mismatch")
			}
			file = n
		}
		if (empty && n.GetHash() == q.FolderID) || (!empty && n.GetName() == q.Folder) {
			if folder != nil || n.GetName() != q.Folder || n.GetType() != mega.FOLDER || (q.FolderID != "" && n.GetHash() != q.FolderID) {
				return p, errors.New("folder identity mismatch")
			}
			folder = n
		}
	}
	if (!empty && file == nil) || folder == nil {
		return p, errors.New("exact trash objects not found; no deletion")
	}
	if ch, e := m.FS.GetChildren(folder); e != nil || len(ch) != 0 {
		return p, errors.New("folder not empty; no deletion")
	}
	p = proof{FolderID: folder.GetHash(), Folder: q.Folder, Bytes: q.Size}
	if file != nil {
		p.FileID = file.GetHash()
	}
	before, e := m.GetQuota()
	if e != nil || before.Mstrg < before.Cstrg {
		return p, errors.New("quota unavailable; no deletion")
	}
	p.BeforeFree = before.Mstrg - before.Cstrg
	if !empty {
		if e = m.Delete(file, true); e != nil {
			return p, errors.New("file deletion not confirmed; stop")
		}
		p.DeletedFile = true
	}
	if ch, e := m.FS.GetChildren(folder); e != nil || len(ch) != 0 {
		return p, errors.New("folder changed; stop")
	}
	if e = m.Delete(folder, true); e != nil {
		return p, errors.New("folder deletion not confirmed; stop")
	}
	p.DeletedEmptyFolder = true
	fresh, e := login(q, key)
	if e != nil {
		return p, errors.New("independent verification unavailable")
	}
	if (!empty && fresh.FS.HashLookup(p.FileID) != nil) || fresh.FS.HashLookup(p.FolderID) != nil {
		return p, errors.New("objects still present")
	}
	p.VerifiedAbsent = true
	after, e := fresh.GetQuota()
	if e != nil || after.Mstrg < after.Cstrg {
		return p, errors.New("post-cleanup quota unavailable")
	}
	p.AfterFree = after.Mstrg - after.Cstrg
	return p, nil
}
func main() {
	var q request
	d := json.NewDecoder(io.LimitReader(os.Stdin, 16384))
	d.DisallowUnknownFields()
	if e := d.Decode(&q); e != nil {
		fmt.Fprintln(os.Stderr, "invalid request")
		os.Exit(1)
	}
	p, e := clean(q)
	_ = json.NewEncoder(os.Stdout).Encode(p)
	if e != nil {
		fmt.Fprintln(os.Stderr, e.Error())
		os.Exit(1)
	}
}
