package main

import (
	"encoding/json"
	"os"
	"path/filepath"
	"strings"
)

// Only a confirmed, internally consistent journal is eligible for explicit profile cleanup.
// Ordinary updates preserve journals, including failed transfers, across versions.
func confirmedJournal(path string) bool {
	info, err := os.Lstat(path)
	if err != nil || !info.Mode().IsRegular() || info.Size() > 65536 {
		return false
	}
	raw, err := os.ReadFile(path)
	var j struct {
		Version                          int
		ID, Final, Temporary, State, MD5 string
		Expected, Accepted               int64
	}
	if err != nil || json.Unmarshal(raw, &j) != nil {
		return false
	}
	return j.Version == 1 && j.State == "confirmed" && j.Expected > 0 && j.Expected == j.Accepted &&
		hexName(j.MD5, 32) && hexName(j.ID, 32) && strings.EqualFold(filepath.Base(path), j.ID+".json") &&
		j.Final != "" && j.Temporary == j.Final+".fradrive-incomplete-"+j.ID
}
