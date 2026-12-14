package main

import (
	"errors"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"time"
)

func automatic(root, cache string, c *http.Client, base string, key []byte, check func(string) error) error {
	disabled := filepath.Join(filepath.Dir(cache), "updates.disabled")
	version := filepath.Join(root, "current", "version.txt")
	if exists(disabled) {
		return nil
	}
	before, e := os.ReadFile(version)
	if e != nil {
		return e
	}
	current := strings.TrimSpace(string(before))
	if _, e = number(current); e != nil {
		return e
	}
	// Network I/O must not hold the desktop lock.
	m, b, e := fetchTrack(c, base, key, current, false)
	if errors.Is(e, errCurrent) {
		return nil
	}
	if e != nil {
		return e
	}
	release, e := lock()
	if e != nil {
		return e
	}
	defer release()
	after, e := os.ReadFile(version)
	if e != nil || strings.TrimSpace(string(after)) != current || exists(disabled) ||
		exists(filepath.Join(root, "current", ".trial")) || clean(cache) != nil {
		return invalid
	}
	return apply(root, cache, m.Version, b, check)
}

func autoExit(root, cache string) error {
	k, e := productionKey()
	if e != nil || strings.HasPrefix(publicKey, pilotPrefix) {
		return invalid
	}
	time.Sleep(2 * time.Second)
	return automatic(root, cache, client(), channel, k, probe)
}
