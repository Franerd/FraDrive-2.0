package vfs
import (
 "context"
 "io"
 "os"
 "testing"
 _ "github.com/rclone/rclone/backend/local"
 "github.com/stretchr/testify/require"
)
func TestFraRecoveredReplacement(t *testing.T) {
 r,v:=newTestVFS(t)
 ctx:=context.Background()
 const name="replacement.bin"
 const old="old"
 const payload="replacement must be readable immediately after writeback"
 r.WriteObject(ctx,name,old,t1)
 node,err:=v.Stat(name)
 require.NoError(t,err)
 f:=node.(*File)
 require.NotNil(t,f.getObject())
 require.Equal(t,int64(len(old)),f.Size())
 publish,err:=v.prepareRecovered(name,int64(len(payload)))
 require.NoError(t,err)
 r.WriteObject(ctx,name,payload,t2)
 confirmed,err:=r.Fremote.NewObject(ctx,name)
 require.NoError(t,err)
 publish(confirmed)
 require.Equal(t,confirmed,f.getObject())
 require.Equal(t,int64(len(payload)),f.Size())
 h,err:=f.Open(os.O_RDONLY)
 require.NoError(t,err)
 data,err:=io.ReadAll(h)
 require.NoError(t,err)
 require.NoError(t,h.Close())
 require.Equal(t,payload,string(data))
}
