package mega

import (
	"context"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"github.com/rclone/rclone/fs"
	mega "github.com/t3rm1n4l/go-mega"
	"os"
	"path"
	"path/filepath"
	"regexp"
	"strconv"
	"strings"
)

var directFolder = regexp.MustCompile("^FraDrive-Envio-MEGA-[0-9a-f]{32}$")
var directID = regexp.MustCompile("^[A-Za-z0-9_-]{8}$")
var directSHA = regexp.MustCompile("^[0-9a-f]{64}$")

const fraMegaDirectLimit int64 = 4 << 30

func fraMegaDirectSize(size int64) bool { return size >= 1 && size <= fraMegaDirectLimit }

type directContextKey struct{}
type directIntent struct {
	Folder, ID, Leaf, SHA string
	Size                  int64
}
type directCreation struct{ Folder, State, ID string }

func directIntentFor(ctx context.Context) *directIntent {
	v, _ := ctx.Value(directContextKey{}).(*directIntent)
	return v
}
func (f *Fs) directFolderNodes(folder string) ([]*mega.Node, error) {
	nodes, e := f.srv.FS.GetChildren(f.srv.FS.GetRoot())
	if e != nil {
		return nil, e
	}
	out := []*mega.Node{}
	for _, n := range nodes {
		if f.opt.Enc.ToStandardName(n.GetName()) == folder {
			out = append(out, n)
		}
	}
	return out, nil
}
func (f *Fs) directParent(folder, id string) (*mega.Node, error) {
	rows, e := f.directFolderNodes(folder)
	if e != nil || len(rows) != 1 || rows[0].GetType() != mega.FOLDER || rows[0].GetHash() != id {
		return nil, errors.New("direct directory identity conflict")
	}
	return rows[0], nil
}
func fraMegaDirectParent(ctx context.Context, f *Fs, remote string) (*mega.Node, string, bool, error) {
	d := directIntentFor(ctx)
	if d == nil {
		return nil, "", false, nil
	}
	parent, leaf := path.Split(remote)
	if f.root != "" || strings.TrimSuffix(parent, "/") != d.Folder || (leaf != d.Leaf && !strings.HasPrefix(leaf, ".fradrive-incomplete-")) {
		return nil, "", true, errors.New("direct target outside intent")
	}
	n, e := f.directParent(d.Folder, d.ID)
	return n, leaf, true, e
}
func (f *Fs) directCreate(ctx context.Context, folder, dir string) (any, error) {
	fraMegaLock.Lock()
	defer fraMegaLock.Unlock()
	if e := fraMegaTransportCheck(); e != nil {
		return nil, e
	}
	if e := os.MkdirAll(dir, 0700); e != nil {
		return nil, e
	}
	key := sha256.Sum256([]byte(f.opt.User + "\x00" + folder))
	p := filepath.Join(dir, hex.EncodeToString(key[:])+".mkdir")
	result := func(j directCreation) (any, error) {
		n, e := f.directParent(folder, j.ID)
		if e != nil {
			return nil, e
		}
		rows, e := f.srv.FS.GetChildren(n)
		if e != nil || len(rows) != 0 {
			return nil, errors.New("direct directory not empty")
		}
		return map[string]string{"id": j.ID}, nil
	}
	b, e := os.ReadFile(p)
	if e == nil {
		var j directCreation
		if len(b) > 65536 || json.Unmarshal(b, &j) != nil || j.Folder != folder || j.State != "confirmed" || !directID.MatchString(j.ID) {
			return nil, errors.New("direct creation uncertain; preserve intent")
		}
		return result(j)
	}
	if !os.IsNotExist(e) {
		return nil, e
	}
	rows, e := f.directFolderNodes(folder)
	if e != nil || len(rows) != 0 {
		return nil, errors.New("direct directory name conflict")
	}
	// The durable pre-mutation intent is never retried after an unknown ACK.
	save := func(j directCreation) error {
		tmp, e := os.CreateTemp(dir, ".mkdir-")
		if e != nil {
			return e
		}
		defer os.Remove(tmp.Name())
		e = json.NewEncoder(tmp).Encode(j)
		if e == nil {
			e = tmp.Sync()
		}
		ce := tmp.Close()
		if e == nil {
			e = ce
		}
		if e != nil {
			return e
		}
		return os.Rename(tmp.Name(), p)
	}
	if e = save(directCreation{Folder: folder, State: "creating"}); e != nil {
		return nil, e
	}
	if e = fraMegaArm(dir, "mkdir", "p", 8<<20); e != nil {
		return nil, e
	}
	n, e := f.srv.CreateDir(f.opt.Enc.FromStandardName(folder), f.srv.FS.GetRoot())
	if u := fraMegaTransportCheck(); u != nil {
		return nil, u
	}
	if e != nil {
		return nil, e
	}
	if n == nil || !directID.MatchString(n.GetHash()) {
		return nil, errors.New("direct directory acknowledgement invalid")
	}
	j := directCreation{Folder: folder, State: "confirmed", ID: n.GetHash()}
	r, e := result(j)
	if e != nil {
		return nil, e
	}
	if e = save(j); e != nil {
		return nil, e
	}
	return r, nil
}
func (f *Fs) directCommand(ctx context.Context, name string, args []string, opt map[string]string) (any, error) {
	dir := os.Getenv("FRA_MEGA_PROTECTED_DIR")
	if f.root != "" || !filepath.IsAbs(dir) || len(opt) != 0 || len(args) < 1 || !directFolder.MatchString(args[0]) {
		return nil, errors.New("invalid direct intent")
	}
	if name == "fra-direct-mkdir" && len(args) == 1 {
		return f.directCreate(ctx, args[0], dir)
	}
	if name != "fra-direct-upload" || len(args) != 6 {
		return nil, errors.New("invalid direct command")
	}
	folder, id, local, leaf, sha := args[0], args[1], args[2], args[3], strings.ToLower(args[4])
	size, e := strconv.ParseInt(args[5], 10, 64)
	if e != nil || !fraMegaDirectSize(size) || !directID.MatchString(id) || !directSHA.MatchString(sha) || !filepath.IsAbs(local) || leaf != path.Base(leaf) || leaf == "." || leaf == ".." || leaf == "" || strings.ContainsAny(leaf, "\\:") || strings.HasPrefix(strings.ToLower(leaf), ".fradrive-") {
		return nil, errors.New("invalid direct upload intent")
	}
	d := &directIntent{folder, id, leaf, sha, size}
	ctx = context.WithValue(ctx, directContextKey{}, d)
	if _, e = f.directParent(folder, id); e != nil {
		return nil, e
	}
	srcFs, e := fs.NewFs(ctx, local)
	if e != nil {
		return nil, e
	}
	if !srcFs.Features().IsLocal {
		return nil, errors.New("direct source must be local")
	}
	src, e := srcFs.NewObject(ctx, leaf)
	if e != nil {
		return nil, e
	}
	if src.Size() != size {
		return nil, errors.New("direct source size changed")
	}
	in, e := src.Open(ctx)
	if e != nil {
		return nil, e
	}
	defer in.Close()
	// Never populate o.info from a name lookup: direct mode is create-only.
	o := &Object{fs: f, remote: folder + "/" + leaf}
	if e = o.Update(ctx, in, src); e != nil {
		return nil, e
	}
	return map[string]string{"id": o.ID()}, nil
}
func fraMegaDirectDigest(ctx context.Context, sha string, size int64) error {
	if d := directIntentFor(ctx); d != nil && (d.SHA != sha || d.Size != size) {
		return errors.New("direct source SHA or size changed")
	}
	return nil
}
