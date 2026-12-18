package vfs

import (
	"context"
	"crypto/md5"
	"crypto/rand"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	stdhash "hash"
	"os"
	"path/filepath"
	"sync"
	"time"

	"github.com/rclone/rclone/fs"
	"github.com/rclone/rclone/fs/hash"
)

// Protected uploads never write the final remote name before size and hash confirmation.
type protectedRecord struct {
	JournalNs     int64 // JournalNs measures completed journal updates before this snapshot.
	JournalWrites int64 // JournalWrites counts preceding journal saves.
	PipeNs        int64 // PipeNs measures synchronous waits for the upload reader.
	Writes        int64 // Writes counts sequential calls to the upload pipe.

	PID       int       // PID identifies the process that owns this write.
	Version   int       `json:"version"`         // Version identifies the journal format.
	ID        string    `json:"id"`              // ID uniquely identifies the write.
	Final     string    `json:"final"`           // Final is the requested remote path.
	Temporary string    `json:"temporary"`       // Temporary is the provisional remote path.
	Expected  int64     `json:"expected"`        // Expected is the size declared before content is written.
	Accepted  int64     `json:"accepted"`        // Accepted counts locally received bytes, not remote persistence.
	MD5       string    `json:"md5"`             // MD5 hashes the locally accepted bytes.
	State     string    `json:"state"`           // State records confirmation progress.
	Error     string    `json:"error,omitempty"` // Error explains a failed or uncertain result.
	Updated   time.Time `json:"updated"`         // Updated is the UTC checkpoint time.
}
type protectedWrite struct {
	lastProgress int64

	record  protectedRecord
	journal string
	digest  stdhash.Hash
	failure error
}

var protectedTargets sync.Map

func protectedNew(f *File, remote string, flags int) (*protectedWrite, error) {
	if f.exists() || f.activeWriters() != 0 || flags&os.O_APPEND != 0 {
		return nil, EEXIST
	}
	backend := f.Fs()
	if backend.Features().Move == nil || !backend.Hashes().Contains(hash.MD5) {
		return nil, fmt.Errorf("protected streaming requires server-side Move and MD5")
	}
	if _, err := backend.NewObject(f.ctx, remote); !errors.Is(err, fs.ErrorObjectNotFound) {
		if err == nil {
			return nil, EEXIST
		}
		return nil, err
	}
	directory := f.VFS().Opt.FraJournalDir
	if !filepath.IsAbs(directory) {
		return nil, fmt.Errorf("protected journal must be an absolute path")
	}
	if err := os.MkdirAll(directory, 0700); err != nil {
		return nil, err
	}
	id := make([]byte, 16)
	if _, err := rand.Read(id); err != nil {
		return nil, err
	}
	token := hex.EncodeToString(id)
	p := &protectedWrite{record: protectedRecord{Version: 1, PID: os.Getpid(), ID: token, Final: remote,
		Temporary: remote + ".fradrive-incomplete-" + token, Expected: -1, State: "writing"},
		journal: filepath.Join(directory, token+".json"), digest: md5.New()}
	return p, p.save()
}
func (p *protectedWrite) save() error {
	started := time.Now()
	defer func() { p.record.JournalNs += time.Since(started).Nanoseconds(); p.record.JournalWrites++ }()
	p.record.MD5 = hex.EncodeToString(p.digest.Sum(nil))
	p.record.Updated = time.Now().UTC()
	data, err := json.Marshal(p.record)
	if err != nil {
		return err
	}
	stage := p.journal + ".new"
	file, err := os.OpenFile(stage, os.O_CREATE|os.O_TRUNC|os.O_WRONLY, 0600)
	if err != nil {
		return err
	}
	_, err = file.Write(data)
	if err == nil {
		err = file.Sync()
	}
	closed := file.Close()
	if err == nil {
		err = closed
	}
	if err != nil {
		return err
	}
	// Windows can briefly deny replacement while another handle is closing.
	for attempt := 0; ; attempt++ {
		err = os.Rename(stage, p.journal)
		if err == nil || attempt >= 7 {
			return err
		}
		time.Sleep(time.Millisecond << attempt)
	}
}
func (p *protectedWrite) fail(err error) error {
	if p.failure == nil {
		p.failure = err
	}
	p.record.State = "failed"
	p.record.Error = p.failure.Error()
	_ = p.save()
	return p.failure
}
func (p *protectedWrite) truncate(size, offset int64) error {
	if p.failure != nil {
		return p.failure
	}
	if size < 0 || (offset > 0 && size != p.record.Expected) ||
		(offset == 0 && p.record.Expected > 0 && size != p.record.Expected) {
		return p.fail(fmt.Errorf("protected size changed during transfer"))
	}
	p.record.Expected = size
	if err := p.save(); err != nil {
		return p.fail(err)
	}
	return nil
}
func (p *protectedWrite) accepted(data []byte, offset int64) error {
	_, _ = p.digest.Write(data)
	p.record.Accepted = offset
	// Only coalesce progress snapshots. Every transition still persists synchronously.
	if p.record.Expected >= 1<<30 && p.lastProgress > 0 && offset < p.record.Expected && offset-p.lastProgress < 8<<20 && time.Since(p.record.Updated) < time.Second {
		return nil
	}
	p.lastProgress = offset
	if err := p.save(); err != nil {
		return p.fail(err)
	}
	return nil
}
func (p *protectedWrite) closeReason(offset int64) error {
	if p.failure != nil {
		return p.failure
	}
	// EOF=0 can be a creation placeholder rather than a source-size contract.
	if p.record.Expected <= 0 || offset != p.record.Expected {
		return p.fail(fmt.Errorf("protected upload incomplete: expected=%d accepted=%d", p.record.Expected, offset))
	}
	p.record.State = "confirming"
	if err := p.save(); err != nil {
		return p.fail(err)
	}
	return nil
}
func (p *protectedWrite) verify(ctx context.Context, backend fs.Fs, remote string) (fs.Object, error) {
	object, err := backend.NewObject(ctx, remote)
	if err != nil {
		return nil, err
	}
	if object.Size() != p.record.Expected {
		return nil, fmt.Errorf("protected remote size mismatch")
	}
	sum, err := object.Hash(ctx, hash.MD5)
	if err != nil {
		return nil, err
	}
	if sum == "" || sum != p.record.MD5 {
		return nil, fmt.Errorf("protected remote MD5 mismatch")
	}
	return object, nil
}
func (p *protectedWrite) promote(ctx context.Context, backend fs.Fs) (fs.Object, error) {
	key := fs.ConfigString(backend) + "\x00" + p.record.Final
	value, _ := protectedTargets.LoadOrStore(key, &sync.Mutex{})
	lock := value.(*sync.Mutex)
	lock.Lock()
	defer lock.Unlock()
	provisional, err := p.verify(ctx, backend, p.record.Temporary)
	if err != nil {
		return nil, p.fail(err)
	}
	if _, err = backend.NewObject(ctx, p.record.Final); !errors.Is(err, fs.ErrorObjectNotFound) {
		if err == nil {
			err = EEXIST
		}
		return nil, p.fail(err)
	}
	p.record.State = "promoting"
	if err = p.save(); err != nil {
		return nil, p.fail(err)
	}
	// Do not use operations.Move: its copy fallback could expose a partial final object.
	_, err = backend.Features().Move(ctx, provisional, p.record.Final)
	if err != nil {
		p.record.State = "uncertain"
		p.record.Error = "rename result requires reconciliation"
		_ = p.save()
		return nil, err
	}
	final, err := p.verify(ctx, backend, p.record.Final)
	if err != nil {
		p.record.State = "uncertain"
		p.record.Error = "final verification requires reconciliation"
		_ = p.save()
		return nil, err
	}
	p.record.State = "confirmed"
	p.record.Error = ""
	if err = p.save(); err != nil {
		return nil, err
	}
	fs.Infof(p.record.Final, "FraDrive protected file confirmed: size=%d md5=%s", p.record.Expected, p.record.MD5)
	return final, nil
}
