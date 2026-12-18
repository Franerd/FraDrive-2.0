package vfscache

import (
	"context"
	"crypto/rand"
	"encoding/hex"
	"fmt"
	"path"

	"github.com/rclone/rclone/fs"
	"github.com/rclone/rclone/fs/hash"
	"github.com/rclone/rclone/fs/operations"
)

// Persist the random suffix before opening a personal OneDrive upload session.
// Never infer ownership of a temporary object from its extension.
func (item *Item) fraStage(size int64) (string, error) {
	f, ok := item.c.fremote.(interface{ FraPersonalMultipart(int64) bool })
	if !ok || !f.FraPersonalMultipart(size) {
		return "", nil
	}
	if item.info.FraPending == "" {
		if item.o != nil {
			return "", nil
		} // existing objects keep versioned updates
		var id [16]byte
		if _, err := rand.Read(id[:]); err != nil {
			return "", err
		}
		item.info.FraPending = hex.EncodeToString(id[:])
	}
	id := item.info.FraPending
	if b, err := hex.DecodeString(id); err != nil || len(b) != 16 {
		return "", fmt.Errorf("invalid pending upload")
	}
	if err := item._save(); err != nil {
		return "", err
	}
	return path.Join(path.Dir(item.name), "FraDrive-"+id+".partial"), nil
}

func fraPublish(ctx context.Context, f fs.Fs, src fs.Object, name, temp string) (fs.Object, error) {
	verify := func(obj fs.Object) (fs.Object, error) {
		if obj == nil || obj.Size() != src.Size() {
			return nil, fmt.Errorf("OneDrive size mismatch")
		}
		equal, ht, err := operations.CheckHashes(ctx, src, obj)
		if err != nil {
			return nil, err
		}
		if !equal || ht == hash.None {
			return nil, fmt.Errorf("OneDrive checksum mismatch or unavailable")
		}
		return obj, nil
	}
	move := f.Features().Move
	if move == nil || temp == name {
		return nil, fmt.Errorf("OneDrive promotion unavailable")
	}
	// A previous PATCH may have succeeded before the queue was marked clean.
	if final, err := f.NewObject(ctx, name); err == nil {
		if _, e := f.NewObject(ctx, temp); e != fs.ErrorObjectNotFound {
			return nil, fmt.Errorf("OneDrive name conflict")
		}
		return verify(final)
	} else if err != fs.ErrorObjectNotFound {
		return nil, err
	}
	prior, err := f.NewObject(ctx, temp)
	if err != nil && err != fs.ErrorObjectNotFound {
		return nil, err
	}
	if _, err = operations.Copy(ctx, f, prior, temp, src); err != nil {
		return nil, err
	}
	staged, err := f.NewObject(ctx, temp)
	if err != nil {
		return nil, err
	}
	if _, err = verify(staged); err != nil {
		return nil, err
	}
	if _, err = f.NewObject(ctx, name); err != fs.ErrorObjectNotFound {
		return nil, fmt.Errorf("OneDrive destination unavailable or occupied")
	}
	if _, err = move(ctx, staged, name); err != nil {
		return nil, err
	}
	final, err := f.NewObject(ctx, name)
	if err != nil {
		return nil, err
	}
	return verify(final)
}
