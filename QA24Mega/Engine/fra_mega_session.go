package mega

import (
	"encoding/base64"
	"encoding/hex"
	"encoding/json"
	"errors"
	"os"
	"strings"
	"sync"
)

// Only an explicit, random, user-restricted Windows named pipe created by
// the host may receive a session. No login password, OTP, path or key is logged.
var fraMegaSessionOnce sync.Once
var fraMegaSessionError error

func fraMegaSendSession(sid string, key []byte) error {
	if os.Getenv("FRA_MEGA_SESSION_PIPE") == "" {
		return nil
	}
	fraMegaSessionOnce.Do(func() { fraMegaSessionError = fraMegaWriteSession(sid, key) })
	return fraMegaSessionError
}
func fraMegaWriteSession(sid string, key []byte) error {
	p := os.Getenv("FRA_MEGA_SESSION_PIPE")
	if p == "" {
		return nil
	}
	const prefix = `\\.\pipe\FraDrive-MEGA-`
	suffix := strings.TrimPrefix(p, prefix)
	if suffix == p || len(suffix) != 32 || len(sid) == 0 || len(sid) > 4096 || len(key) != 16 {
		return errors.New("MEGA session channel invalid")
	}
	if _, e := hex.DecodeString(suffix); e != nil {
		return errors.New("MEGA session channel invalid")
	}
	f, e := os.OpenFile(p, os.O_WRONLY, 0)
	if e != nil {
		return errors.New("MEGA session channel unavailable")
	}
	e = json.NewEncoder(f).Encode(map[string]string{"SessionId": sid, "MasterKey": base64.StdEncoding.EncodeToString(key)})
	ce := f.Close()
	if e != nil || ce != nil {
		return errors.New("MEGA session channel failed")
	}
	return nil
}
