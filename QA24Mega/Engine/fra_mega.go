// FraDrive experimental MEGA queue protection. Only used with an isolated journal.
package mega

import (
	"context"
	"crypto/rand"
	"crypto/sha256"
	"encoding/base64"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"github.com/rclone/rclone/fs"
	"io"
	"os"
	"path"
	"path/filepath"
	"strings"
	"sync"
)

type fraMegaReceipt struct {
	Target, Temp, ParentID, ID, SHA, State string
	Size                                   int64
	TemporaryConfirmed, FinalConfirmed     bool
	SourceSHA                              string
	PreCommitSafe                          bool
	RestartCount                           int
	OldID, OldSHA, Backup                  string
	OldSize                                int64
	NewContentConfirmed, BackupReleased    bool
	RollbackCount                          int
}

var fraMegaLock sync.Mutex

func fraMegaSave(p string, j fraMegaReceipt) error {
	f, err := os.CreateTemp(filepath.Dir(p), ".receipt-")
	if err != nil {
		return err
	}
	defer os.Remove(f.Name())
	err = json.NewEncoder(f).Encode(j)
	if err == nil {
		err = f.Sync()
	}
	closeErr := f.Close()
	if err == nil {
		err = closeErr
	}
	if err != nil {
		return err
	}
	return os.Rename(f.Name(), p)
}

type fraMegaEntry struct {
	ID   string
	Size int64
	File bool
}

func fraMegaMatch(entries []fraMegaEntry, id string, size int64) bool {
	return len(entries) == 1 && entries[0].File && entries[0].ID == id && id != "" && entries[0].Size == size
}
func fraMegaEntries(ctx context.Context, f *Fs, dir, leaf string) ([]fraMegaEntry, error) {
	if d := directIntentFor(ctx); d != nil {
		if dir != d.Folder {
			return nil, errors.New("direct directory mismatch")
		}
		if _, e := f.directParent(d.Folder, d.ID); e != nil {
			return nil, e
		}
	}
	entries, err := f.List(ctx, dir)
	if err != nil {
		return nil, err
	}
	out := []fraMegaEntry{}
	for _, e := range entries {
		if path.Base(e.Remote()) != leaf {
			continue
		}
		if obj, ok := e.(*Object); ok {
			out = append(out, fraMegaEntry{obj.ID(), obj.Size(), true})
		} else {
			out = append(out, fraMegaEntry{})
		}
	}
	return out, nil
}

func fraMegaOriginalTarget(j fraMegaReceipt, finals []fraMegaEntry) bool {
	if j.OldID == "" {
		return len(finals) == 0
	}
	return fraMegaMatch(finals, j.OldID, j.OldSize)
}
func fraMegaBackupValid(j fraMegaReceipt, parent string) bool {
	if j.OldID == "" {
		return j.Backup == ""
	}
	return j.OldSize >= 0 && len(j.OldSHA) == 64 && strings.HasPrefix(path.Base(j.Backup), ".fradrive-backup-") && path.Join(parent, path.Base(j.Backup)) == j.Backup && j.Backup != j.Temp
}
func fraMegaCanRestart(j fraMegaReceipt, finals, temps []fraMegaEntry) bool {
	return j.State == "uploading" && j.PreCommitSafe && j.ID == "" && j.SHA == "" && len(j.SourceSHA) == 64 && !j.TemporaryConfirmed && !j.FinalConfirmed && fraMegaOriginalTarget(j, finals) && len(temps) == 0
}

// Only the protected reader supplies hooks. The durable finishing barrier
// precedes the SDK's first request capable of publishing the remote node.
type fraMegaUploadReader struct {
	*io.LimitedReader
	beforeFinish func() error
	afterChunk   func(int64) error
}

func fraMegaBeforeFinish(in io.Reader) error {
	if r, ok := in.(*fraMegaUploadReader); ok {
		return r.beforeFinish()
	}
	return nil
}
func fraMegaAfterChunk(in io.Reader, size int64) error {
	if r, ok := in.(*fraMegaUploadReader); ok {
		return r.afterChunk(size)
	}
	return nil
}

// Hash the independently reopened local cache/source before any upload.
// No second data file is created. Reject unknown/non-local streams in protected mode.
func fraMegaDigest(in io.Reader, size int64) (string, error) {
	h := sha256.New()
	n, e := io.Copy(h, in)
	if e != nil {
		return "", e
	}
	if n != size {
		return "", errors.New("protected mega source size changed")
	}
	return hex.EncodeToString(h.Sum(nil)), nil
}
func fraMegaSourceDigest(ctx context.Context, src fs.ObjectInfo) (string, error) {
	var obj fs.Object
	if wrapped, ok := src.(*fs.OverrideRemote); ok {
		obj = wrapped.UnWrap()
	} else {
		obj, _ = src.(fs.Object)
	}
	if obj == nil {
		return "", errors.New("protected mega requires reopenable local source")
	}
	obj = fs.UnWrapObject(obj)
	if !obj.Fs().Features().IsLocal {
		return "", errors.New("protected mega requires local source/cache")
	}
	r, e := obj.Open(ctx)
	if e != nil {
		return "", e
	}
	d, e := fraMegaDigest(r, src.Size())
	if closeErr := r.Close(); e == nil {
		e = closeErr
	}
	return d, e
}

func (o *Object) Update(ctx context.Context, in io.Reader, src fs.ObjectInfo, options ...fs.OpenOption) error {
	directory := os.Getenv("FRA_MEGA_PROTECTED_DIR")
	if directory == "" {
		return o.updateUnprotected(ctx, in, src, options...)
	}
	fraMegaLock.Lock()
	defer fraMegaLock.Unlock()
	if e := fraMegaTransportCheck(); e != nil {
		return e
	}
	if src.Size() < 0 || !filepath.IsAbs(directory) {
		return errors.New("protected mega requires known size and absolute journal")
	}
	if err := os.MkdirAll(directory, 0700); err != nil {
		return err
	}
	parent, leaf := path.Split(o.remote)
	parent = path.Clean(parent)
	if parent == "." {
		parent = ""
	}
	if leaf == "" {
		return errors.New("invalid target")
	}
	node, _, err := o.fs.mkdirParent(ctx, o.remote)
	if err != nil {
		return err
	}
	target := path.Join(o.fs.root, o.remote)
	key := sha256.Sum256([]byte(o.fs.opt.User + "\x00" + target))
	journal := filepath.Join(directory, hex.EncodeToString(key[:])+".json")
	var j fraMegaReceipt
	raw, err := os.ReadFile(journal)
	if err == nil {
		if len(raw) > 65536 || json.Unmarshal(raw, &j) != nil || j.Target != target || j.ParentID != node.GetHash() || !strings.HasPrefix(path.Base(j.Temp), ".fradrive-incomplete-") || path.Join(parent, path.Base(j.Temp)) != j.Temp || len(j.SourceSHA) != 64 || !fraMegaBackupValid(j, parent) {
			return errors.New("protected mega unresolved journal; preserve cache")
		}
		if directIntentFor(ctx) != nil && (j.OldID != "" || j.Backup != "") {
			return errors.New("direct replacement forbidden")
		}
		expected, e := fraMegaSourceDigest(ctx, src)
		if e == nil {
			e = fraMegaDirectDigest(ctx, expected, src.Size())
		}
		if e != nil {
			return e
		}
		finals, e := fraMegaEntries(ctx, o.fs, parent, leaf)
		if e != nil {
			return e
		}
		temps, e := fraMegaEntries(ctx, o.fs, parent, path.Base(j.Temp))
		if e != nil {
			return e
		}
		var backups []fraMegaEntry
		if j.OldID != "" {
			backups, e = fraMegaEntries(ctx, o.fs, parent, path.Base(j.Backup))
			if e != nil {
				return e
			}
		}
		// A confirmed receipt can start a genuinely new write, but only
		// over the exact previously confirmed final, never an unresolved job.
		if (j.Size != src.Size() || expected != j.SourceSHA) && j.State == "confirmed" && j.FinalConfirmed && fraMegaMatch(finals, j.ID, j.Size) && len(temps) == 0 && len(backups) == 0 && o.info != nil && o.ID() == j.ID {
			// Preserve the previous version as the old identity of a new job.
			return o.fraMegaStart(ctx, in, src, journal, target, node.GetHash(), parent, leaf, expected, finals, options...)
		}
		if j.Size != src.Size() || expected != j.SourceSHA {
			return errors.New("protected mega source changed")
		}
		if fraMegaCanRestart(j, finals, temps) && len(backups) == 0 {
			j.RestartCount++
			if e = fraMegaSave(journal, j); e != nil {
				return e
			}
			return o.fraMegaUpload(ctx, in, src, journal, parent, leaf, j, options...)
		}
		sha, e := fraMegaDigest(in, j.Size)
		if e != nil || sha != j.SourceSHA || j.SHA != j.SourceSHA {
			return errors.New("protected mega source changed or unconfirmed")
		}
		if j.State == "finishing" && j.ID == "" && !j.PreCommitSafe && !j.TemporaryConfirmed && fraMegaOriginalTarget(j, finals) && len(backups) == 0 && len(temps) == 1 && fraMegaMatch(temps, temps[0].ID, j.Size) {
			obj, e := o.fraMegaExact(ctx, j.Temp, temps[0].ID, j.Size)
			if e != nil {
				return e
			}
			if e = fraMegaHashObject(ctx, obj, j.Size, j.SourceSHA); e != nil {
				return e
			}
			temps, e = fraMegaEntries(ctx, o.fs, parent, path.Base(j.Temp))
			if e != nil || !fraMegaMatch(temps, obj.ID(), j.Size) {
				return errors.New("protected mega temporary identity changed")
			}
			j.ID = obj.ID()
			j.TemporaryConfirmed = true
			j.State = "verified"
			if e = fraMegaSave(journal, j); e != nil {
				return e
			}
		}
		if j.ID == "" || !j.TemporaryConfirmed || j.PreCommitSafe {
			return errors.New("protected mega unresolved finish; preserve cache")
		}
		if j.OldID != "" {
			return o.fraMegaReplace(ctx, journal, parent, leaf, j)
		}
		if j.State == "verified" || j.State == "promoting" || j.State == "confirmed" {
			return o.fraMegaPromote(ctx, journal, parent, leaf, j)
		}
		return errors.New("protected mega pending; no automatic repeat or overwrite")
	}
	if !os.IsNotExist(err) {
		return err
	}
	finals, err := fraMegaEntries(ctx, o.fs, parent, leaf)
	if err != nil {
		return err
	}
	expected, err := fraMegaSourceDigest(ctx, src)
	if err == nil {
		err = fraMegaDirectDigest(ctx, expected, src.Size())
	}
	if err != nil {
		return err
	}
	return o.fraMegaStart(ctx, in, src, journal, target, node.GetHash(), parent, leaf, expected, finals, options...)
}

func (o *Object) fraMegaStart(ctx context.Context, in io.Reader, src fs.ObjectInfo, journal, target, parentID, parent, leaf, expected string, finals []fraMegaEntry, options ...fs.OpenOption) error {
	// An update is permitted only when the object passed by the caller is
	// exactly the unique listed destination. A racing create must not overwrite.
	if directIntentFor(ctx) != nil && len(finals) != 0 {
		return errors.New("direct target exists")
	}
	if len(finals) > 1 || len(finals) == 1 && (!finals[0].File || o.info == nil || o.ID() != finals[0].ID) || len(finals) == 0 && o.info != nil {
		return errors.New("protected mega destination conflict or ambiguous identity")
	}
	id := make([]byte, 16)
	if _, e := rand.Read(id); e != nil {
		return e
	}
	token := hex.EncodeToString(id)
	temp := path.Join(parent, ".fradrive-incomplete-"+token)
	temps, e := fraMegaEntries(ctx, o.fs, parent, path.Base(temp))
	if e != nil || len(temps) != 0 {
		return errors.New("protected mega temporary conflict")
	}
	j := fraMegaReceipt{Target: target, Temp: temp, ParentID: parentID, State: "uploading", Size: src.Size(), SourceSHA: expected, PreCommitSafe: true}
	if len(finals) == 1 {
		if o.fs.opt.HardDelete {
			return errors.New("protected mega replacement requires nonpermanent backup release")
		}
		old, e := o.fraMegaExact(ctx, o.remote, finals[0].ID, finals[0].Size)
		if e != nil {
			return e
		}
		r, e := old.Open(ctx)
		if e != nil {
			return e
		}
		d, e := fraMegaDigest(r, old.Size())
		if ce := r.Close(); e == nil {
			e = ce
		}
		if e != nil {
			return e
		}
		j.OldID = old.ID()
		j.OldSize = old.Size()
		j.OldSHA = d
		j.Backup = path.Join(parent, ".fradrive-backup-"+token)
		backups, e := fraMegaEntries(ctx, o.fs, parent, path.Base(j.Backup))
		if e != nil || len(backups) != 0 {
			return errors.New("protected mega backup conflict")
		}
		again, e := fraMegaEntries(ctx, o.fs, parent, leaf)
		if e != nil || !fraMegaMatch(again, j.OldID, j.OldSize) {
			return errors.New("protected mega old identity changed")
		}
	}
	if e = fraMegaSave(journal, j); e != nil {
		return e
	}
	if e = fraMegaQABoundary(filepath.Dir(journal), "source-preflight", j.Size); e != nil {
		return e
	}
	return o.fraMegaUpload(ctx, in, src, journal, parent, leaf, j, options...)
}
func (o *Object) fraMegaExact(ctx context.Context, remote, id string, size int64) (*Object, error) {
	result, e := o.fs.NewObject(ctx, remote)
	if e != nil {
		return nil, e
	}
	obj, ok := result.(*Object)
	if !ok || obj.info == nil || obj.ID() != id || obj.Size() != size {
		return nil, errors.New("protected mega identity changed")
	}
	return obj, nil
}

func (o *Object) fraMegaUpload(ctx context.Context, in io.Reader, src fs.ObjectInfo, journal, parent, leaf string, j fraMegaReceipt, options ...fs.OpenOption) error {
	draft := &Object{fs: o.fs, remote: j.Temp}
	h := sha256.New()
	limited := &io.LimitedReader{R: io.TeeReader(in, h), N: j.Size}
	var sent int64
	reader := &fraMegaUploadReader{LimitedReader: limited}
	reader.afterChunk = func(n int64) error {
		sent += n
		return fraMegaQACut(filepath.Dir(journal), sent, j.Size)
	}
	reader.beforeFinish = func() error {
		if limited.N != 0 || sent != j.Size || hex.EncodeToString(h.Sum(nil)) != j.SourceSHA {
			return errors.New("protected mega source changed before finish")
		}
		if d := directIntentFor(ctx); d != nil {
			if _, e := o.fs.directParent(d.Folder, d.ID); e != nil {
				return e
			}
			finals, e := fraMegaEntries(ctx, o.fs, parent, leaf)
			if e != nil || len(finals) != 0 {
				return errors.New("direct target conflict before finish")
			}
		}
		j.State = "finishing"
		j.PreCommitSafe = false
		j.SHA = j.SourceSHA
		if e := fraMegaSave(journal, j); e != nil {
			return e
		}
		if e := fraMegaQABoundary(filepath.Dir(journal), "before-finish", j.Size); e != nil {
			return e
		}
		return fraMegaArm(filepath.Dir(journal), "finish", "p", j.Size)
	}
	e := draft.updateUnprotected(ctx, reader, src, options...)
	if u := fraMegaTransportCheck(); u != nil {
		return u
	}
	if e != nil {
		return e
	}
	if limited.N != 0 || draft.info == nil || draft.Size() != j.Size || draft.ID() == "" {
		return errors.New("protected mega temporary size/identity mismatch")
	}
	if e := fraMegaQABoundary(filepath.Dir(journal), "after-finish", j.Size); e != nil {
		return e
	}
	j.ID = draft.ID()
	j.State = "verified"
	temps, e := fraMegaEntries(ctx, o.fs, parent, path.Base(j.Temp))
	if e != nil || !fraMegaMatch(temps, j.ID, j.Size) {
		return errors.New("protected mega temporary not unique/confirmed")
	}
	j.TemporaryConfirmed = true
	if e = fraMegaSave(journal, j); e != nil {
		return e
	}
	if e = fraMegaQABoundary(filepath.Dir(journal), "verified", j.Size); e != nil {
		return e
	}
	if j.OldID != "" {
		return o.fraMegaReplace(ctx, journal, parent, leaf, j)
	}
	return o.fraMegaPromote(ctx, journal, parent, leaf, j)
}

func fraMegaHashObject(ctx context.Context, obj *Object, size int64, expected string) error {
	r, e := obj.Open(ctx)
	if e != nil {
		return e
	}
	d, e := fraMegaDigest(r, size)
	if ce := r.Close(); e == nil {
		e = ce
	}
	if e != nil {
		return e
	}
	if d != expected {
		return errors.New("protected mega remote SHA mismatch")
	}
	return nil
}

type fraMegaSwapView struct{ finals, temps, backups []fraMegaEntry }

func (o *Object) fraMegaSwapView(ctx context.Context, parent, leaf string, j fraMegaReceipt) (v fraMegaSwapView, e error) {
	v.finals, e = fraMegaEntries(ctx, o.fs, parent, leaf)
	if e != nil {
		return
	}
	v.temps, e = fraMegaEntries(ctx, o.fs, parent, path.Base(j.Temp))
	if e != nil {
		return
	}
	v.backups, e = fraMegaEntries(ctx, o.fs, parent, path.Base(j.Backup))
	return
}
func (v fraMegaSwapView) oldFinal(j fraMegaReceipt) bool {
	return fraMegaMatch(v.finals, j.OldID, j.OldSize) && len(v.backups) == 0
}
func (v fraMegaSwapView) oldBackup(j fraMegaReceipt) bool {
	return fraMegaMatch(v.backups, j.OldID, j.OldSize)
}
func (v fraMegaSwapView) newTemp(j fraMegaReceipt) bool { return fraMegaMatch(v.temps, j.ID, j.Size) }
func (v fraMegaSwapView) newFinal(j fraMegaReceipt) bool {
	return fraMegaMatch(v.finals, j.ID, j.Size) && len(v.temps) == 0
}
func (o *Object) fraMegaSwapHash(ctx context.Context, remote, id string, size int64, sha string) (*Object, error) {
	obj, e := o.fraMegaExact(ctx, remote, id, size)
	if e != nil {
		return nil, e
	}
	if e = fraMegaHashObject(ctx, obj, size, sha); e != nil {
		return nil, e
	}
	return obj, nil
}

// The old identity must never be removed before a durable verified commit.
// MEGA lacks atomic compare-and-swap of names: on any external conflict retain
// every involved node, including the backup. Replays never repeat Finish.
func (o *Object) fraMegaReplace(ctx context.Context, journal, parent, leaf string, j fraMegaReceipt) error {
	if o.fs.opt.HardDelete || !fraMegaBackupValid(j, parent) || j.OldID == j.ID || j.OldID == "" || !j.TemporaryConfirmed || j.SHA != j.SourceSHA {
		return errors.New("protected mega invalid replacement receipt")
	}
	read := func() (fraMegaSwapView, error) { return o.fraMegaSwapView(ctx, parent, leaf, j) }
	v, e := read()
	tempVerified, finalVerified := false, false
	if e != nil {
		return e
	}
	if j.State == "rolling-back" {
		return o.fraMegaRollback(ctx, journal, parent, leaf, j)
	}
	if j.State == "verified" || j.State == "rolled-back" {
		if !v.oldFinal(j) || !v.newTemp(j) {
			return errors.New("protected mega replacement conflict before backup")
		}
		if _, e = o.fraMegaSwapHash(ctx, j.Temp, j.ID, j.Size, j.SourceSHA); e != nil {
			return e
		}
		if _, e = o.fraMegaSwapHash(ctx, o.remote, j.OldID, j.OldSize, j.OldSHA); e != nil {
			return e
		}
		tempVerified = true
		j.NewContentConfirmed = true
		j.State = "backing-up"
		if e = fraMegaSave(journal, j); e != nil {
			return e
		}
	}
	if !j.NewContentConfirmed {
		return errors.New("protected mega replacement content unconfirmed")
	}
	if j.State == "backing-up" {
		v, e = read()
		if e != nil {
			return e
		}
		if v.oldFinal(j) && v.newTemp(j) {
			old, e := o.fraMegaExact(ctx, o.remote, j.OldID, j.OldSize)
			if e != nil {
				return e
			}
			if e = fraMegaQABoundary(filepath.Dir(journal), "replace-before-backup", j.Size); e != nil {
				return e
			}
			v, e = read()
			if e != nil || !v.oldFinal(j) || !v.newTemp(j) {
				return errors.New("protected mega replacement conflict before backup")
			}
			if e = fraMegaMutation(filepath.Dir(journal), "backup", "a", j.Size, func() error { return o.fs.move(ctx, j.Backup, o.fs, o.remote, old.info) }); e != nil {
				return e
			}
			if e = fraMegaQABoundary(filepath.Dir(journal), "replace-after-backup", j.Size); e != nil {
				return e
			}
		}
		v, e = read()
		if e != nil {
			return e
		}
		if len(v.finals) != 0 || !v.oldBackup(j) {
			return errors.New("protected mega replacement backup conflict or ambiguous identity")
		}
		j.State = "backup-ready"
		if e = fraMegaSave(journal, j); e != nil {
			return e
		}
	}
	if j.State == "backup-ready" {
		v, e = read()
		if e != nil {
			return e
		}
		if len(v.finals) != 0 || !v.oldBackup(j) {
			return errors.New("protected mega replacement destination conflict; backup preserved")
		}
		if e = fraMegaQABoundary(filepath.Dir(journal), "replace-backup-ready", j.Size); e != nil {
			return e
		}
		// No promotion request has been issued in this state. A missing or
		// changed new temporary can safely trigger restoration of the old name.
		forced, e := fraMegaQARequestRollback(filepath.Dir(journal), j.Size)
		if e != nil {
			return e
		}
		if forced || !v.newTemp(j) {
			j.State = "rolling-back"
			if e = fraMegaSave(journal, j); e != nil {
				return e
			}
			return o.fraMegaRollback(ctx, journal, parent, leaf, j)
		}
		if !tempVerified {
			_, e = o.fraMegaSwapHash(ctx, j.Temp, j.ID, j.Size, j.SourceSHA)
		}
		if e != nil {
			// If the inspection failed, no new rename is in flight. Restore old
			// only when the exact backup and empty final are still observable.
			j.State = "rolling-back"
			if e = fraMegaSave(journal, j); e != nil {
				return e
			}
			return o.fraMegaRollback(ctx, journal, parent, leaf, j)
		}
		j.State = "promoting"
		if e = fraMegaSave(journal, j); e != nil {
			return e
		}
	}
	if j.State == "promoting" {
		v, e = read()
		if e != nil {
			return e
		}
		if !v.oldBackup(j) {
			return errors.New("protected mega replacement backup absent")
		}
		if len(v.finals) == 0 && v.newTemp(j) {
			obj, e := o.fraMegaExact(ctx, j.Temp, j.ID, j.Size)
			if e != nil {
				return e
			}
			if e = fraMegaQABoundary(filepath.Dir(journal), "replace-before-promote", j.Size); e != nil {
				return e
			}
			v, e = read()
			if e != nil || len(v.finals) != 0 || !v.oldBackup(j) || !v.newTemp(j) {
				return errors.New("protected mega replacement promotion conflict; backup preserved")
			}
			if e = fraMegaMutation(filepath.Dir(journal), "promote", "a", j.Size, func() error { return o.fs.move(ctx, o.remote, o.fs, j.Temp, obj.info) }); e != nil {
				return e
			}
			if e = fraMegaQABoundary(filepath.Dir(journal), "replace-after-promote", j.Size); e != nil {
				return e
			}
		}
		v, e = read()
		if e != nil || !v.newFinal(j) || !v.oldBackup(j) {
			return errors.New("protected mega replacement promotion conflict; backup preserved")
		}
		if _, e = o.fraMegaSwapHash(ctx, o.remote, j.ID, j.Size, j.SourceSHA); e != nil {
			return e
		}
		v, e = read()
		if e != nil || !v.newFinal(j) || !v.oldBackup(j) {
			return errors.New("protected mega replacement confirmation conflict; backup preserved")
		}
		finalVerified = true
		j.State = "committed"
		j.FinalConfirmed = true
		if e = fraMegaSave(journal, j); e != nil {
			return e
		}
	}
	if j.State == "committed" {
		if !j.FinalConfirmed {
			return errors.New("protected mega replacement not committed")
		}
		v, e = read()
		if e != nil || !v.newFinal(j) || (len(v.backups) != 0 && !v.oldBackup(j)) {
			return errors.New("protected mega replacement release conflict")
		}
		if v.oldBackup(j) {
			// Independently re-verify final SHA before releasing the old backup,
			// including replay of an interrupted cleanup.
			if !finalVerified {
				_, e = o.fraMegaSwapHash(ctx, o.remote, j.ID, j.Size, j.SourceSHA)
			}
			if e != nil {
				return e
			}
			old, e := o.fraMegaExact(ctx, j.Backup, j.OldID, j.OldSize)
			if e != nil {
				return e
			}
			if e = fraMegaQABoundary(filepath.Dir(journal), "replace-before-release", j.Size); e != nil {
				return e
			}
			v, e = read()
			if e != nil || !v.newFinal(j) || !v.oldBackup(j) {
				return errors.New("protected mega replacement release conflict")
			}
			if e = fraMegaMutation(filepath.Dir(journal), "release", "m", j.Size, func() error { return old.Remove(ctx) }); e != nil {
				return e
			}
			if e = fraMegaQABoundary(filepath.Dir(journal), "replace-after-release", j.Size); e != nil {
				return e
			}
		}
		v, e = read()
		if e != nil || !v.newFinal(j) || len(v.backups) != 0 {
			return errors.New("protected mega replacement cleanup pending")
		}
		j.BackupReleased = true
		j.State = "confirmed"
		if e = fraMegaSave(journal, j); e != nil {
			return e
		}
	}
	if j.State == "confirmed" && j.FinalConfirmed && j.BackupReleased {
		v, e = read()
		if e != nil || !v.newFinal(j) || len(v.backups) != 0 {
			return errors.New("protected mega replacement confirmed identity changed")
		}
		obj, e := o.fraMegaExact(ctx, o.remote, j.ID, j.Size)
		if e != nil {
			return e
		}
		o.info = obj.info
		return nil
	}
	return errors.New("protected mega replacement pending; preserve cache and backup")
}

// Roll back only before a new rename request could be in flight. Never restore
// over a foreign final. A completed restore is journaled before reporting retry.
func (o *Object) fraMegaRollback(ctx context.Context, journal, parent, leaf string, j fraMegaReceipt) error {
	if j.State != "rolling-back" {
		return errors.New("protected mega unsafe rollback state")
	}
	v, e := o.fraMegaSwapView(ctx, parent, leaf, j)
	if e != nil {
		return e
	}
	if len(v.finals) == 0 && v.oldBackup(j) {
		old, e := o.fraMegaSwapHash(ctx, j.Backup, j.OldID, j.OldSize, j.OldSHA)
		if e != nil {
			return e
		}
		if e = fraMegaQABoundary(filepath.Dir(journal), "replace-before-rollback", j.Size); e != nil {
			return e
		}
		v, e = o.fraMegaSwapView(ctx, parent, leaf, j)
		if e != nil || len(v.finals) != 0 || !v.oldBackup(j) {
			return errors.New("protected mega rollback conflict; backup preserved")
		}
		if e = fraMegaMutation(filepath.Dir(journal), "rollback", "a", j.Size, func() error { return o.fs.move(ctx, o.remote, o.fs, j.Backup, old.info) }); e != nil {
			return e
		}
		if e = fraMegaQABoundary(filepath.Dir(journal), "replace-after-rollback", j.Size); e != nil {
			return e
		}
	}
	v, e = o.fraMegaSwapView(ctx, parent, leaf, j)
	if e != nil || !v.oldFinal(j) {
		return errors.New("protected mega rollback conflict; backup preserved")
	}
	if _, e = o.fraMegaSwapHash(ctx, o.remote, j.OldID, j.OldSize, j.OldSHA); e != nil {
		return e
	}
	j.RollbackCount++
	j.State = "rolled-back"
	if e = fraMegaSave(journal, j); e != nil {
		return e
	}
	return errors.New("protected mega previous version restored; retry pending")
}
func fraMegaQARequestRollback(dir string, size int64) (bool, error) {
	if !fraMegaQAEnabled || os.Getenv("FRA_MEGA_SESSION_EXPORT") != "1" || size != 1024*1024 {
		return false, nil
	}
	p := filepath.Join(dir, "qa-rollback.txt")
	b, e := os.ReadFile(p)
	if os.IsNotExist(e) {
		return false, nil
	}
	if e != nil {
		return false, e
	}
	if strings.TrimSpace(string(b)) != "1" {
		return false, errors.New("invalid QA rollback")
	}
	if e = os.Remove(p); e != nil {
		return false, e
	}
	return true, nil
}

// Rename by verified node identity only. In an ambiguous promoting state,
// a unique final with the same node ID is an acknowledgement, not a new upload.
// If the exact temporary remains and no final exists, repeating the same
// node rename converges. A conflicting/duplicate name must fail closed.
func (o *Object) fraMegaPromote(ctx context.Context, journal, parent, leaf string, j fraMegaReceipt) error {
	finals, e := fraMegaEntries(ctx, o.fs, parent, leaf)
	if e != nil {
		return e
	}
	temps, e := fraMegaEntries(ctx, o.fs, parent, path.Base(j.Temp))
	if e != nil {
		return e
	}
	if (j.State == "promoting" || j.State == "confirmed") && fraMegaMatch(finals, j.ID, j.Size) && len(temps) == 0 {
		obj, e := o.fraMegaExact(ctx, o.remote, j.ID, j.Size)
		if e != nil {
			return e
		}
		j.FinalConfirmed = true
		j.State = "confirmed"
		if e = fraMegaSave(journal, j); e != nil {
			return e
		}
		o.info = obj.info
		return nil
	}
	if j.State == "confirmed" || len(finals) != 0 || !fraMegaMatch(temps, j.ID, j.Size) {
		return errors.New("protected mega promotion conflict or ambiguous identity")
	}
	obj, e := o.fraMegaExact(ctx, j.Temp, j.ID, j.Size)
	if e != nil {
		return e
	}
	if e = ctx.Err(); e != nil {
		return e
	}
	j.State = "promoting"
	if e = fraMegaSave(journal, j); e != nil {
		return e
	}
	if e = fraMegaQABoundary(filepath.Dir(journal), "before-promote", j.Size); e != nil {
		return e
	}
	// Re-check target and temporary immediately before the rename.
	finals, e = fraMegaEntries(ctx, o.fs, parent, leaf)
	if e != nil || len(finals) != 0 {
		return errors.New("protected mega destination conflict")
	}
	temps, e = fraMegaEntries(ctx, o.fs, parent, path.Base(j.Temp))
	if e != nil || !fraMegaMatch(temps, j.ID, j.Size) {
		return errors.New("protected mega temporary conflict")
	}
	if e = fraMegaMutation(filepath.Dir(journal), "promote", "a", j.Size, func() error { return o.fs.move(ctx, o.remote, o.fs, j.Temp, obj.info) }); e != nil {
		return e
	}
	if e = fraMegaQABoundary(filepath.Dir(journal), "after-promote", j.Size); e != nil {
		return e
	}
	finals, e = fraMegaEntries(ctx, o.fs, parent, leaf)
	if e != nil || !fraMegaMatch(finals, j.ID, j.Size) {
		return errors.New("protected mega final not unique/confirmed")
	}
	temps, e = fraMegaEntries(ctx, o.fs, parent, path.Base(j.Temp))
	if e != nil || len(temps) != 0 {
		return errors.New("protected mega temporary still present")
	}
	j.FinalConfirmed = true
	j.State = "confirmed"
	if e = fraMegaSave(journal, j); e != nil {
		return e
	}
	o.info = obj.info
	return nil
}

// Only the dedicated QA motor with explicitly enabled, authenticated loopback RC
// exposes the session to the host app for DPAPI sealing. Never print the result.
func (f *Fs) Command(ctx context.Context, name string, args []string, opt map[string]string) (any, error) {
	if name == "fra-direct-mkdir" || name == "fra-direct-upload" {
		return f.directCommand(ctx, name, args, opt)
	}
	if name == "fra-recovery-status" && len(args) == 0 && len(opt) == 0 && os.Getenv("FRA_MEGA_PROTECTED_DIR") != "" {
		return map[string]bool{"uncertain": fraMegaUncertain.Load()}, nil
	}
	if name != "fra-session" || !fraMegaQAEnabled || os.Getenv("FRA_MEGA_SESSION_EXPORT") != "1" || len(args) != 0 || len(opt) != 0 {
		return nil, fmt.Errorf("unsupported MEGA backend command")
	}
	return map[string]string{"session_id": f.srv.GetSessionID(), "master_key": base64.StdEncoding.EncodeToString(f.srv.GetMasterKey())}, nil
}

// QA-only: crash immediately after a successfully acknowledged SDK data chunk.
// The explicit control file is in the isolated test journal and consumed once.
func fraMegaQACut(dir string, sent, size int64) error {
	if !fraMegaQAEnabled || os.Getenv("FRA_MEGA_SESSION_EXPORT") != "1" || size != 64*1024*1024 {
		return nil
	}
	control := filepath.Join(dir, "qa-cut.txt")
	b, err := os.ReadFile(control)
	if os.IsNotExist(err) {
		return nil
	}
	if err != nil {
		return err
	}
	var pct int64
	if _, err = fmt.Sscan(string(b), &pct); err != nil || (pct != 10 && pct != 50 && pct != 95) {
		return errors.New("invalid QA cut")
	}
	if sent*100 < size*pct || sent >= size {
		return nil
	}
	marker := filepath.Join(dir, "qa-cut-evidence")
	f, err := os.OpenFile(marker, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
	if err != nil {
		return err
	}
	err = json.NewEncoder(f).Encode(map[string]int64{"requestedPercent": pct, "acknowledgedBytes": sent, "size": size})
	if err == nil {
		err = f.Sync()
	}
	if e := f.Close(); err == nil {
		err = e
	}
	if err != nil {
		return err
	}
	if err = os.Remove(control); err != nil {
		return err
	}
	os.Exit(86)
	return nil
}

// QA-only boundary fault injection; exact 1 MiB test and explicit one-shot control.
func fraMegaQABoundary(dir, stage string, size int64) error {
	if !fraMegaQAEnabled || os.Getenv("FRA_MEGA_SESSION_EXPORT") != "1" || size != 1024*1024 {
		return nil
	}
	control := filepath.Join(dir, "qa-boundary.txt")
	b, e := os.ReadFile(control)
	if os.IsNotExist(e) {
		return nil
	}
	if e != nil {
		return e
	}
	target := strings.TrimSpace(string(b))
	switch target {
	case "source-preflight", "before-finish", "after-finish", "verified", "before-promote", "after-promote", "replace-before-backup", "replace-after-backup", "replace-backup-ready", "replace-before-promote", "replace-after-promote", "replace-before-release", "replace-after-release", "replace-before-rollback", "replace-after-rollback":
	default:
		return errors.New("invalid QA boundary")
	}
	if stage != target {
		return nil
	}
	f, e := os.OpenFile(filepath.Join(dir, "qa-boundary-evidence"), os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
	if e != nil {
		return e
	}
	e = json.NewEncoder(f).Encode(map[string]string{"stage": stage})
	if e == nil {
		e = f.Sync()
	}
	if ce := f.Close(); e == nil {
		e = ce
	}
	if e != nil {
		return e
	}
	if e = os.Remove(control); e != nil {
		return e
	}
	os.Exit(87)
	return nil
}
