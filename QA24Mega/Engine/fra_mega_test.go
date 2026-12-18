package mega

import (
	"encoding/json"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

func TestFraMegaMatch(t *testing.T) {
	good := fraMegaEntry{"id", 64, true}
	for _, tc := range []struct {
		label string
		rows  []fraMegaEntry
		id    string
		size  int64
		want  bool
	}{
		{"unique", []fraMegaEntry{good}, "id", 64, true},
		{"missing", nil, "id", 64, false},
		{"duplicate", []fraMegaEntry{good, good}, "id", 64, false},
		{"other-ID", []fraMegaEntry{good}, "other", 64, false},
		{"wrong-size", []fraMegaEntry{good}, "id", 63, false},
		{"directory", []fraMegaEntry{{"id", 64, false}}, "id", 64, false},
		{"empty-ID", []fraMegaEntry{{"", 64, true}}, "", 64, false},
	} {
		t.Run(tc.label, func(t *testing.T) {
			if fraMegaMatch(tc.rows, tc.id, tc.size) != tc.want {
				t.Fatal("unexpected identity result")
			}
		})
	}
}
func TestFraMegaJournal(t *testing.T) {
	p := filepath.Join(t.TempDir(), "job.json")
	j := fraMegaReceipt{Target: "test/sample", Temp: "test/.fradrive-incomplete-example", State: "uploading", Size: 8}
	if err := fraMegaSave(p, j); err != nil {
		t.Fatal(err)
	}
	j.ID = "object"
	j.State = "verified"
	j.TemporaryConfirmed = true
	if err := fraMegaSave(p, j); err != nil {
		t.Fatal(err)
	}
	j.State = "confirmed"
	j.FinalConfirmed = true
	if err := fraMegaSave(p, j); err != nil {
		t.Fatal(err)
	}
	b, err := os.ReadFile(p)
	if err != nil {
		t.Fatal(err)
	}
	var got fraMegaReceipt
	if err = json.Unmarshal(b, &got); err != nil {
		t.Fatal(err)
	}
	if got != j {
		t.Fatal("receipt not preserved")
	}
	rows, err := os.ReadDir(filepath.Dir(p))
	if err != nil || len(rows) != 1 {
		t.Fatal("journal residue")
	}
}

func TestFraMegaRestart(t *testing.T) {
	good := fraMegaReceipt{State: "uploading", PreCommitSafe: true, SourceSHA: strings.Repeat("a", 64)}
	if !fraMegaCanRestart(good, nil, nil) {
		t.Fatal("precommit resume")
	}
	for _, state := range []string{"finishing", "verified", "promoting", "confirmed"} {
		bad := good
		bad.State = state
		if fraMegaCanRestart(bad, nil, nil) {
			t.Fatal("unsafe " + state)
		}
	}
	old := good
	old.PreCommitSafe = false
	if fraMegaCanRestart(old, nil, nil) {
		t.Fatal("legacy receipt")
	}
	row := []fraMegaEntry{{"foreign", 64, true}}
	if fraMegaCanRestart(good, row, nil) || fraMegaCanRestart(good, nil, row) {
		t.Fatal("conflict")
	}
	bad := good
	bad.ID = "known"
	if fraMegaCanRestart(bad, nil, nil) {
		t.Fatal("known node")
	}
}

func TestFraMegaDigest(t *testing.T) {
	good, e := fraMegaDigest(strings.NewReader("abcd"), 4)
	if e != nil || len(good) != 64 {
		t.Fatal("digest")
	}
	changed, e := fraMegaDigest(strings.NewReader("abce"), 4)
	if e != nil || changed == good {
		t.Fatal("same-size change")
	}
	if _, e = fraMegaDigest(strings.NewReader("abc"), 4); e == nil {
		t.Fatal("short")
	}
	if _, e = fraMegaDigest(strings.NewReader("abcde"), 4); e == nil {
		t.Fatal("long")
	}
	legacy := fraMegaReceipt{State: "uploading", PreCommitSafe: true}
	if fraMegaCanRestart(legacy, nil, nil) {
		t.Fatal("legacy no hash")
	}
}

func TestFraMegaSwapView(t *testing.T) {
	j := fraMegaReceipt{OldID: "old", OldSize: 64, OldSHA: strings.Repeat("a", 64), Backup: "p/.fradrive-backup-id", Temp: "p/.fradrive-incomplete-id", ID: "new", Size: 64}
	old := fraMegaEntry{"old", 64, true}
	newer := fraMegaEntry{"new", 64, true}
	foreign := fraMegaEntry{"foreign", 64, true}
	if !fraMegaBackupValid(j, "p") {
		t.Fatal("valid backup")
	}
	bad := j
	bad.Backup = "other/.fradrive-backup-id"
	if fraMegaBackupValid(bad, "p") {
		t.Fatal("wrong parent")
	}
	v := fraMegaSwapView{finals: []fraMegaEntry{old}, temps: []fraMegaEntry{newer}}
	if !v.oldFinal(j) || !v.newTemp(j) || v.newFinal(j) || v.oldBackup(j) {
		t.Fatal("pre-backup")
	}
	v = fraMegaSwapView{temps: []fraMegaEntry{newer}, backups: []fraMegaEntry{old}}
	if !v.oldBackup(j) || !v.newTemp(j) || v.oldFinal(j) || v.newFinal(j) {
		t.Fatal("backup")
	}
	v = fraMegaSwapView{finals: []fraMegaEntry{newer}, backups: []fraMegaEntry{old}}
	if !v.newFinal(j) || !v.oldBackup(j) {
		t.Fatal("new final")
	}
	v.finals = append(v.finals, foreign)
	if v.newFinal(j) {
		t.Fatal("duplicate")
	}
	v.finals = []fraMegaEntry{foreign}
	if v.newFinal(j) || v.oldFinal(j) {
		t.Fatal("foreign")
	}
	j.ID = ""
	j.State = "uploading"
	j.PreCommitSafe = true
	j.SourceSHA = strings.Repeat("b", 64)
	if !fraMegaCanRestart(j, []fraMegaEntry{old}, nil) || fraMegaCanRestart(j, []fraMegaEntry{foreign}, nil) || fraMegaCanRestart(j, nil, nil) {
		t.Fatal("replacement restart")
	}
}
