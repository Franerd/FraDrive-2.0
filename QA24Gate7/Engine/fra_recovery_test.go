package vfs

import (
	"context"
	_ "github.com/rclone/rclone/backend/local"
	"github.com/stretchr/testify/require"
	"io"
	"os"
	"testing"
)

func TestFraRecoveredObject(t *testing.T) {
	r, v := newTestVFS(t)
	const name = "recovered.bin"
	const payload = "recovered file must be readable on first open"
	publish, err := v.prepareRecovered(name, int64(len(payload)))
	require.NoError(t, err)
	node, err := v.Stat(name)
	require.NoError(t, err)
	f := node.(*File)
	require.Nil(t, f.getObject())
	r.WriteObject(context.Background(), name, payload, t1)
	object, err := r.Fremote.NewObject(context.Background(), name)
	require.NoError(t, err)
	publish(object)
	require.Equal(t, object, f.getObject())
	require.Equal(t, int64(len(payload)), f.Size())
	h, err := f.Open(os.O_RDONLY)
	require.NoError(t, err)
	data, err := io.ReadAll(h)
	require.NoError(t, err)
	require.NoError(t, h.Close())
	require.Equal(t, payload, string(data))
}
