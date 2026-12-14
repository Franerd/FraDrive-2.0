package main

import (
	"archive/zip"
	"bytes"
	"encoding/json"
	"errors"
	"io"
	"io/fs"
	"os"
	"path/filepath"
	"strings"
)

func clean(cache string) error {
	if _, e := os.Lstat(cache); os.IsNotExist(e) {
		return nil
	}
	return filepath.WalkDir(cache, func(p string, d fs.DirEntry, e error) error {
		if e != nil || d.Type()&os.ModeSymlink != 0 {
			return invalid
		}
		if d.IsDir() {
			return nil
		}
		rel, err := filepath.Rel(cache, p)
		if err != nil {
			return err
		}
		parts := strings.Split(rel, string(filepath.Separator))
		if len(parts) < 3 {
			return invalid
		}
		index := 2
		if strings.EqualFold(parts[0], "terabox") && strings.EqualFold(parts[2], "root-v1") {
			index = 3
			if len(parts) <= index {
				return invalid
			}
		}
		if strings.EqualFold(parts[index], "vfs") {
			parts[index] = "vfsMeta"
			meta, err := os.Lstat(filepath.Join(cache, filepath.Join(parts...)))
			if err != nil || !meta.Mode().IsRegular() {
				return invalid
			}
			return nil
		}
		if len(parts) == index+1 && strings.EqualFold(d.Name(), "session.lock") {
			f, e := os.OpenFile(p, os.O_RDWR, 0)
			if e != nil {
				return invalid
			}
			f.Close()
		}

		if strings.EqualFold(parts[index], "vfsMeta") {
			info, err := d.Info()
			if err != nil || info.Size() > 4<<20 {
				return invalid
			}
			var m struct{ Dirty *bool }
			b, e := os.ReadFile(p)
			if e != nil || json.Unmarshal(b, &m) != nil || m.Dirty == nil || *m.Dirty {
				return invalid
			}
		}
		return nil
	})
}
func unpack(dir string, b []byte) error {
	z, e := zip.NewReader(bytes.NewReader(b), int64(len(b)))
	if e != nil || len(z.File) > 128 {
		return invalid
	}
	left := int64(1 << 30)
	for _, x := range z.File {
		name := x.Name
		if !filepath.IsLocal(name) || strings.ContainsAny(name, "/\\:") || strings.TrimRight(name, ". ") != name || !x.Mode().IsRegular() || x.UncompressedSize64 > uint64(left) {
			return invalid
		}
		r, e := x.Open()
		if e != nil {
			return e
		}
		f, e := os.OpenFile(filepath.Join(dir, name), os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
		if e != nil {
			r.Close()
			return e
		}
		n, e := io.Copy(f, io.LimitReader(r, left+1))
		r.Close()
		closeErr := f.Close()
		left -= n
		if e != nil || closeErr != nil || left < 0 || uint64(n) != x.UncompressedSize64 {
			return invalid
		}
	}
	return nil
}
func exists(p string) bool { _, e := os.Lstat(p); return !os.IsNotExist(e) }
func restore(root string) error {
	live := filepath.Join(root, "current")
	prev := filepath.Join(root, "previous")
	if exists(live) && !exists(filepath.Join(live, ".trial")) {
		return nil
	}
	if !exists(prev) {
		return invalid
	}
	if exists(live) {
		if e := os.Rename(live, filepath.Join(root, "failed")); e != nil {
			return e
		}
	}
	return os.Rename(prev, live)
}
func apply(root, cache, version string, b []byte, probe func(string) error) error {
	live := filepath.Join(root, "current")
	prev := filepath.Join(root, "previous")
	stage, e := os.MkdirTemp(root, "stage-")
	if e != nil {
		return e
	}
	defer os.RemoveAll(stage)
	for _, name := range []string{".trial", "version.txt"} {
		f, e := os.OpenFile(filepath.Join(stage, name), os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0600)
		if e != nil {
			return e
		}
		_, e = f.WriteString(version)
		if ce := f.Close(); e != nil || ce != nil {
			return invalid
		}
	}
	if e = unpack(stage, b); e != nil {
		return e
	}
	if e = clean(cache); e != nil {
		return e
	}
	for _, old := range []string{prev, filepath.Join(root, "failed")} {
		if !exists(old) {
			continue
		}
		v, err := os.ReadFile(filepath.Join(old, "version.txt"))
		if err != nil {
			return invalid
		}
		if _, err = number(strings.TrimSpace(string(v))); err != nil {
			return invalid
		}
	}
	if e = os.RemoveAll(prev); e != nil {
		return e
	}
	if e = os.RemoveAll(filepath.Join(root, "failed")); e != nil {
		return e
	}
	if e = os.Rename(live, prev); e != nil {
		return e
	}
	if e = os.Rename(stage, live); e == nil {
		e = probe(live)
		if e == nil {
			e = os.Remove(filepath.Join(live, ".trial"))
		}
	}
	if e != nil {
		return errors.Join(e, restore(root))
	}
	return nil
}
