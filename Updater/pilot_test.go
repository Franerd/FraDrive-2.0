package main

import (
	"crypto/ed25519"
	"encoding/hex"
	"os"
	"strings"
	"testing"
)

// Opt-in. Uses the production downloader but never installs the result.
func TestPilotChannel(t *testing.T) {
	if os.Getenv("FD_PILOT_CHECK") != "1" {
		t.Skip("requires a signed pilot")
	}
	key, err := hex.DecodeString(os.Getenv("FD_PILOT_KEY"))
	if err != nil || len(key) != ed25519.PublicKeySize {
		t.Fatal("invalid public key")
	}
	m, _, err := fetchTrack(client(), channel, key, os.Getenv("FD_PREVIOUS_VERSION"), true)
	if err != nil {
		t.Fatal(err)
	}
	if m.Version != os.Getenv("FD_PILOT_VERSION") || !strings.EqualFold(m.SHA256, os.Getenv("FD_PILOT_SHA256")) {
		t.Fatal("unexpected release")
	}
}

func TestMissingProductionKey(t *testing.T) {
	saved := publicKey
	defer func() { publicKey = saved }()
	for _, v := range []string{"", "invalid", strings.Repeat("00", 32), pilotPrefix, strings.Repeat("aa", 31), strings.Repeat("aa", 33)} {
		publicKey = v
		if _, err := productionKey(); err == nil {
			t.Fatal("accepted invalid production key")
		}
	}
}
