package main

import (
	"encoding/hex"
	"io/fs"
	"os"
	"path/filepath"
	"strings"
	"syscall"
)

func hexName(s string, length int) bool {
	_, err := hex.DecodeString(s)
	return len(s) == length && err == nil
}

// Never recurse through the development tree. Only the legacy account files belong to the app.
func ownedFile(rel string) bool {
	p := strings.Split(strings.ToLower(filepath.ToSlash(rel)), "/")
	switch len(p) {
	case 2:
		if p[0] == "fradrive2dev" {
			return p[1] == "google.oauth.json" || p[1] == "google-1.dpapi" || p[1] == "google-2.dpapi"
		}
		return p[0] == "fradrive2" && (p[1] == "units.bin" || p[1] == "updates.disabled" || p[1] == "queue-v1.json")
	case 3:
		if p[0] == "fradrive2dev" {
			return p[1] == "sessions" && strings.HasSuffix(p[2], ".dpapi") && hexName(strings.TrimSuffix(p[2], ".dpapi"), 64)
		}
		if p[0] != "fradrive2" {
			return false
		}
		switch p[1] {
		case "google":
			return strings.HasSuffix(p[2], ".dpapi") && hexName(strings.TrimSuffix(p[2], ".dpapi"), 32)
		case "startup":
			return p[2] == "webdav.bin" || p[2] == "s3.bin" || strings.HasSuffix(p[2], ".bin") && hexName(strings.TrimSuffix(p[2], ".bin"), 32)
		case "engines":
			id, name, _ := strings.Cut(p[2], "-")
			return hexName(id, 32) && (name == "rclone.exe" || name == "fdnames.exe" || name == "tera.exe" || name == "teramotor.exe" || name == "fdprotected.exe" || name == "fdqueue.exe" || name == "megamotor.exe" || name == "teradirect.exe")
		}
	}
	if len(p) < 5 || p[0] != "fradrive2" || p[1] != "cache" || !hexName(p[3], 64) {
		return false
	}
	switch p[2] {
	case "drive", "mega", "onedrive", "s3", "webdav", "terabox":
	default:
		return false
	}
	tail := p[4:]
	if p[2] == "terabox" && tail[0] == "root-v1" {
		tail = tail[1:]
	}
	if len(tail) == 1 {
		return tail[0] == "session.lock" || tail[0] == "created.here"
	}
	return len(tail) > 1 && (tail[0] == "vfs" || tail[0] == "vfsmeta")
}

func plain(path string) error {
	a, err := syscall.UTF16PtrFromString(path)
	if err != nil {
		return err
	}
	flags, err := syscall.GetFileAttributes(a)
	if err != nil {
		return err
	}
	if flags&syscall.FILE_ATTRIBUTE_REPARSE_POINT != 0 {
		return invalid
	}
	return nil
}

func purgeProfile(home string) error {
	root, err := os.OpenRoot(home)
	if err != nil {
		return err
	}
	defer root.Close()
	var files, dirs []string
	for _, base := range []string{"FraDrive2", "FraDrive2Dev"} {
		path := filepath.Join(home, base)
		if _, e := os.Lstat(path); os.IsNotExist(e) {
			continue
		}
		if err := plain(path); err != nil {
			return err
		}
		err := filepath.WalkDir(path, func(full string, d fs.DirEntry, e error) error {
			if e != nil {
				return e
			}
			rel, err := filepath.Rel(home, full)
			if err != nil || !filepath.IsLocal(rel) {
				return invalid
			}
			if base == "FraDrive2Dev" && d.IsDir() && full != path && !strings.EqualFold(rel, filepath.Join(base, "Sessions")) {
				return filepath.SkipDir
			}
			if err := plain(full); err != nil {
				return err
			}
			if d.IsDir() {
				dirs = append(dirs, rel)
			} else if parts := strings.Split(strings.ToLower(filepath.ToSlash(rel)), "/"); len(parts) >= 5 && parts[0] == "fradrive2" && parts[1] == "cache" && parts[2] == "drive" && parts[4] == "protected-v1" {
				if len(parts) != 6 || !hexName(parts[3], 64) || !confirmedJournal(full) {
					return invalid
				}
				files = append(files, rel)
			} else if ownedFile(rel) {
				files = append(files, rel)
			}
			return nil
		})
		if err != nil {
			return err
		}
	}
	if err := clean(filepath.Join(home, "FraDrive2", "Cache")); err != nil {
		return err
	}
	for _, rel := range files {
		if err := root.Remove(rel); err != nil {
			return err
		}
	}
	// Only remove empty directories. Preserve unrelated files and developer projects.
	for i := len(dirs) - 1; i >= 0; i-- {
		_ = root.Remove(dirs[i])
	}
	return nil
}
