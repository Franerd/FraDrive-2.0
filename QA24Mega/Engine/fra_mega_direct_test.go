package mega

import (
	"context"
	"strings"
	"testing"
)

func TestFraMegaDirectIntent(t *testing.T) {
	if fraMegaDirectSize(0) || !fraMegaDirectSize(1) || !fraMegaDirectSize(256<<20) || !fraMegaDirectSize(1<<30) || !fraMegaDirectSize(2<<30) || !fraMegaDirectSize(4<<30) || fraMegaDirectSize((4<<30)+1) || fraMegaDirectSize(5<<30) {
		t.Fatal("direct size gate")
	}
	f := &Fs{}
	const folder = "FraDrive-Envio-MEGA-0123456789abcdef0123456789abcdef"
	sha := strings.Repeat("a", 64)
	if !directFolder.MatchString(folder) || directFolder.MatchString(folder+"/other") || directFolder.MatchString("personal") || !directID.MatchString("aB01-_xy") || directID.MatchString("bad/id00") {
		t.Fatal("direct identity gate")
	}
	ctx := context.WithValue(context.Background(), directContextKey{}, &directIntent{Folder: folder, ID: "aB01-_xy", Leaf: "sample8.bin", SHA: sha, Size: 8 << 20})
	if e := fraMegaDirectDigest(ctx, sha, 8<<20); e != nil {
		t.Fatal(e)
	}
	if fraMegaDirectDigest(ctx, strings.Repeat("b", 64), 8<<20) == nil || fraMegaDirectDigest(ctx, sha, 8<<20-1) == nil {
		t.Fatal("wrong source accepted")
	}
	for _, remote := range []string{"outside/sample8.bin", folder + "/other.bin", folder + "/sub/sample8.bin"} {
		if _, _, handled, e := fraMegaDirectParent(ctx, f, remote); !handled || e == nil {
			t.Fatal("target escape", remote)
		}
	}
	if _, _, handled, e := fraMegaDirectParent(context.Background(), f, "normal"); handled || e != nil {
		t.Fatal("queue path changed")
	}
}
