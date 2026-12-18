package terabox

import (
    "context"
    "fmt"
    "os"
    "regexp"
    "strings"

    "github.com/rclone/rclone/backend/terabox/api"
    "github.com/rclone/rclone/fs"
)

// Experimental QA command restricted to an isolated randomly named directory.
// Do not use this as a general-purpose move command.
func (f *Fs) Command(ctx context.Context, name string, args []string, opt map[string]string) (any, error) {
    if len(opt) != 0 { return nil, fmt.Errorf("invalid laboratory options") }
    root := strings.Trim(f.root, "/")
    if !regexp.MustCompile("^FraDrive-QA24T-[0-9a-f]{32}$").MatchString(root) {
        return nil, fmt.Errorf("invalid laboratory root")
    }
    if name == "fra-stat" && len(args) == 1 && (args[0] == "sample.partial" || args[0] == "sample.bin") {
        o, err := f.NewObject(ctx, args[0])
        if err != nil { return nil, err }
        obj, ok := o.(*Object)
        if !ok || obj.hash == "" { return nil, fmt.Errorf("missing object checksum") }
        return map[string]any{"id":obj.ID(), "size":obj.Size(), "rawHash":obj.hash, "decodedHash":decodeMD5(obj.hash)}, nil
    }
    if name != "fra-promote" || len(args) != 2 { return nil, fmt.Errorf("invalid laboratory promotion") }
    mode := args[1]
    if mode != "normal" && mode != "before" && mode != "after" && mode != "probe-conflict" {
        return nil, fmt.Errorf("invalid laboratory mode")
    }
    src, err := f.NewObject(ctx, "sample.partial")
    if err != nil { return nil, err }
    if obj, ok := src.(*Object); !ok || obj.ID() != args[0] { return nil, fmt.Errorf("source identity") }
    if mode != "probe-conflict" {
        if _, err := f.NewObject(ctx, "sample.bin"); err == nil {
            return nil, fmt.Errorf("destination exists")
        } else if err != fs.ErrorObjectNotFound { return nil, err }
    }
    if mode == "before" { os.Exit(75) }
    err = f.apiOperation(ctx, "move", []api.OperationalItem{{
        Path: f.opt.Enc.FromStandardPath(root+"/sample.partial"),
        Destination: f.opt.Enc.FromStandardPath(root),
        NewName: f.opt.Enc.FromStandardName("sample.bin"),
        OnDuplicate: "fail",
    }})
    if err != nil { return nil, err }
    // Emulate process loss after provider completion, before delivering the outcome.
    if mode == "after" { os.Exit(76) }
    return map[string]bool{"done":true}, nil
}
