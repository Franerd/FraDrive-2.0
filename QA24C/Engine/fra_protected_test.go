package vfs

import (
	"context"
	"encoding/json"
	"errors"
	"os"
	"path/filepath"
	"testing"
	"time"

	_ "github.com/rclone/rclone/backend/local"
	"github.com/rclone/rclone/fs"
	"github.com/rclone/rclone/fs/hash"
	"github.com/rclone/rclone/fstest"
	"github.com/rclone/rclone/vfs/vfscommon"
	"github.com/stretchr/testify/require"
)

func protectedHandle(t *testing.T) (*fstest.Run, *VFS, *WriteFileHandle) {
	t.Helper()
	if *fstest.RemoteName != "" {
		t.Skip("local protected-write tests")
	}
	opt := vfscommon.Opt
	opt.CacheMode = vfscommon.CacheModeOff
	opt.WriteWait = fs.Duration(time.Millisecond)
	opt.FraProtect = true
	opt.FraJournalDir = t.TempDir()
	r, v := newTestVFSOpt(t, &opt)
	h, err := v.OpenFile("target.bin", os.O_WRONLY|os.O_CREATE, 0600)
	require.NoError(t, err)
	return r, v, h.(*WriteFileHandle)
}

// TestFraProtectedLifecycle checks publication and failure isolation.
func TestFraProtectedLifecycle(t *testing.T) {
	for _, mode := range []string{"success", "unknown", "short", "seek", "overflow", "resize", "empty", "collision", "unlink", "abort"} {
		t.Run(mode, func(t *testing.T) {
			r, v, h := protectedHandle(t)
			defer h.CloseWithError(errors.New("test cleanup"))
			if mode != "unknown" {
				expected := int64(5)
				if mode == "empty" {
					expected = 0
				}
				require.NoError(t, h.Truncate(expected))
			}
			if mode != "empty" {
				input := []byte("hello")
				if mode == "short" || mode == "seek" {
					input = []byte("he")
				}
				if mode == "overflow" {
					_, err := h.Write([]byte("toolong"))
					require.Error(t, err)
				} else {
					n, err := h.Write(input)
					require.NoError(t, err)
					require.Equal(t, len(input), n)
				}
			}
			switch mode {
			case "seek":
				_, err := h.WriteAt([]byte("x"), 1)
				require.Error(t, err)
			case "resize":
				require.Error(t, h.Truncate(3))
			case "collision":
				require.NoError(t, os.WriteFile(filepath.Join(r.Fremote.Root(), "target.bin"), []byte("occupied"), 0600))
			case "unlink":
				require.NoError(t, v.Remove("target.bin"))
			case "abort":
				require.Error(t, h.CloseWithError(errors.New("interrupted")))
			}
			err := h.Close()
			object, probe := r.Fremote.NewObject(context.Background(), "target.bin")
			if mode == "success" {
				require.NoError(t, err)
				require.NoError(t, probe)
				require.Equal(t, h.guard.record.Expected, object.Size())
				sum, err := object.Hash(context.Background(), hash.MD5)
				require.NoError(t, err)
				require.Equal(t, h.guard.record.MD5, sum)
				require.Equal(t, "confirmed", h.guard.record.State)
				_, err = r.Fremote.NewObject(context.Background(), h.guard.record.Temporary)
				require.ErrorIs(t, err, fs.ErrorObjectNotFound)
			} else {
				require.Error(t, err)
				if mode == "collision" {
					require.NoError(t, probe)
					bytes, err := os.ReadFile(filepath.Join(r.Fremote.Root(), "target.bin"))
					require.NoError(t, err)
					require.Equal(t, "occupied", string(bytes))
				} else {
					require.ErrorIs(t, probe, fs.ErrorObjectNotFound)
				}
				require.NotEqual(t, "confirmed", h.guard.record.State)
			}
			bytes, err := os.ReadFile(h.guard.journal)
			require.NoError(t, err)
			var saved protectedRecord
			require.NoError(t, json.Unmarshal(bytes, &saved))
			require.Equal(t, h.guard.record.State, saved.State)
			require.Contains(t, saved.Temporary, ".fradrive-incomplete-")
		})
	}
}

// TestFraProtectedRejectsBadRemoteHash prevents promotion of corrupt content.
func TestFraProtectedRejectsBadRemoteHash(t *testing.T) {
	r, _, h := protectedHandle(t)
	defer h.CloseWithError(errors.New("test cleanup"))
	require.NoError(t, h.guard.truncate(5, 0))
	require.NoError(t, h.guard.accepted([]byte("hello"), 5))
	require.NoError(t, os.WriteFile(filepath.Join(r.Fremote.Root(), h.guard.record.Temporary), []byte("bad!!"), 0600))
	_, err := h.guard.promote(context.Background(), r.Fremote)
	require.ErrorContains(t, err, "MD5")
	_, err = r.Fremote.NewObject(context.Background(), "target.bin")
	require.ErrorIs(t, err, fs.ErrorObjectNotFound)
}

// TestFraProtectedRenameRejected prevents path changes in protected copy mode.
func TestFraProtectedRenameRejected(t *testing.T) {
	_, _, h := protectedHandle(t)
	defer h.CloseWithError(errors.New("test cleanup"))
	root := h.file.Dir()
	_, err := root.Mkdir("folder")
	require.NoError(t, err)
	require.ErrorIs(t, root.Rename("folder", "changed", root), EPERM)
	require.ErrorIs(t, root.Rename("target.bin", "changed.bin", root), EPERM)
}

// TestFraProtectedReorder checks copied buffers, holes, overlap and the memory cap.
func TestFraProtectedReorder(t *testing.T) {
	for _, mode := range []string{"ordered", "hole", "overlap", "limit"} {
		t.Run(mode, func(t *testing.T) {
			r, _, h := protectedHandle(t)
			defer h.CloseWithError(errors.New("cleanup"))
			size := int64(5)
			if mode == "limit" {
				size = 32 << 20
			}
			require.NoError(t, h.Truncate(size))
			if mode == "limit" {
				_, err := h.WriteAt([]byte("a"), 17<<20)
				require.Error(t, err)
			} else {
				data := []byte("lo")
				_, err := h.WriteAt(data, 3)
				require.NoError(t, err)
				data[0] = 'x'
				if mode == "overlap" {
					_, err = h.WriteAt([]byte("ab"), 2)
					require.Error(t, err)
				}
				if mode == "ordered" {
					_, err = h.WriteAt([]byte("hel"), 0)
					require.NoError(t, err)
				}
			}
			err := h.Close()
			data, probe := os.ReadFile(filepath.Join(r.Fremote.Root(), "target.bin"))
			if mode == "ordered" {
				require.NoError(t, err)
				require.NoError(t, probe)
				require.Equal(t, "hello", string(data))
			} else {
				require.Error(t, err)
				require.ErrorIs(t, probe, os.ErrNotExist)
			}
		})
	}
}

// TestFraProtectedProgress checks that failure flushes even a coalesced prefix.
func TestFraProtectedProgress(t *testing.T) {
	_, _, h := protectedHandle(t)
	defer h.CloseWithError(errors.New("cleanup"))
	require.NoError(t, h.Truncate(1<<30))
	_, err := h.Write([]byte("ab"))
	require.NoError(t, err)
	_, err = h.Write([]byte("cd"))
	require.NoError(t, err)
	require.Error(t, h.Close())
	raw, err := os.ReadFile(h.guard.journal)
	require.NoError(t, err)
	var record protectedRecord
	require.NoError(t, json.Unmarshal(raw, &record))
	require.Equal(t, int64(4), record.Accepted)
	require.Equal(t, "failed", record.State)
}
