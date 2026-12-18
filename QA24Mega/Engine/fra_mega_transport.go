package mega

import (
	"bytes"
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"sync/atomic"
 "time"
 sdk "github.com/t3rm1n4l/go-mega"
)

var fraMegaUncertain atomic.Bool
var fraMegaFault struct {
	sync.Mutex
	dir, stage, action string
}

func fraMegaTransportCheck() error {
	if fraMegaUncertain.Load() {
		return errors.New("protected mega transport uncertain; remount before recovery")
	}
	return nil
}

// The SDK retries API requests internally and keeps a local node tree. After
// an ambiguous mutation, refuse further mutations until a fresh process logs
// in and reconciles the persistent receipt with the server. Never log bodies,
// URLs (session IDs) or keys.
type fraMegaRoundTripper struct{ next http.RoundTripper; unprotected bool; transferGate fraMegaTransferGate }

func fraMegaClient(c *http.Client) *http.Client {

	next := c.Transport
	if next == nil {
		next = http.DefaultTransport
	}
	c.Transport = &fraMegaRoundTripper{next:next,unprotected:os.Getenv("FRA_MEGA_PROTECTED_DIR")==""}
	return c
}

func fraMegaAction(r *http.Request) string {
	if r.Method != "POST" || r.URL.Path != "/cs" || r.GetBody == nil {
		return ""
	}
	b, e := r.GetBody()
	if e != nil {
		return ""
	}
	defer b.Close()
	raw, e := io.ReadAll(io.LimitReader(b, 1<<20))
	if e != nil {
		return ""
	}
	var cmd []struct {
		A string `json:"a"`
	}
	if json.Unmarshal(raw, &cmd) != nil || len(cmd) != 1 {
		return ""
	}
	switch cmd[0].A {
	case "p", "a", "m", "d":
		return cmd[0].A
	}
	return ""
}

func (t *fraMegaRoundTripper) RoundTrip(r *http.Request) (*http.Response, error) {
	action := fraMegaAction(r)
	if t.unprotected {action=""}
	started:=time.Now()
	data:=fraMegaDataRequest(r)
	if data&&t.transferGate.denied(started){return nil,sdk.ETRANSFERLIMIT}
	if action!="" {
		if e := fraMegaTransportCheck(); e != nil {return nil,e}
	}
	resp, e := t.next.RoundTrip(r)
	if resp!=nil&&resp.StatusCode==509{
		t.transferGate.hit(time.Now(),resp.Header.Get("Retry-After"))
		if resp.Body!=nil{resp.Body.Close()}
		if action!=""{fraMegaUncertain.Store(true)}
		return nil,sdk.ETRANSFERLIMIT
	}
	if data&&e==nil&&resp!=nil&&resp.StatusCode==200{t.transferGate.success(started)}
	if action==""{return resp,e}
	if e != nil {
		if resp != nil && resp.Body != nil {
			resp.Body.Close()
		}
		fraMegaUncertain.Store(true)
		return nil, errors.New("protected mega mutation transport failure")
	}
	// A hashcash challenge is an explicit refusal to process the mutation.
	if resp.StatusCode == 402 {
		return resp, nil
	}
	b, e := io.ReadAll(io.LimitReader(resp.Body, (1<<20)+1))
	ce := resp.Body.Close()
	if e != nil || ce != nil || resp.StatusCode != 200 || len(b) > 1<<20 || !json.Valid(b) {
		fraMegaUncertain.Store(true)
		return nil, errors.New("protected mega mutation response uncertain")
	}
	if e = fraMegaFaultResponse(action, b); e != nil {
		fraMegaUncertain.Store(true)
		return nil, e
	}
	resp.Body = io.NopCloser(bytes.NewReader(b))
	return resp, nil
}

// Only the laboratory can arm a fault. The fault drops the verified service
// response before the SDK receives it, mimicking a lost acknowledgement.
func fraMegaArm(dir, stage, action string, size int64) error {
	fraMegaFault.Lock()
	defer fraMegaFault.Unlock()
	fraMegaFault.dir = ""
	fraMegaFault.stage = ""
	fraMegaFault.action = ""
	if !fraMegaQAEnabled || os.Getenv("FRA_MEGA_SESSION_EXPORT") != "1" || size != 1<<20 {
		return nil
	}
	b, e := os.ReadFile(filepath.Join(dir, "qa-transport.txt"))
	if os.IsNotExist(e) {
		return nil
	}
	if e != nil {
		return e
	}
	if strings.TrimSpace(string(b)) == stage {
		fraMegaFault.dir = dir
		fraMegaFault.stage = stage
		fraMegaFault.action = action
	}
	return nil
}

func fraMegaFaultResponse(action string, b []byte) error {
	fraMegaFault.Lock()
	defer fraMegaFault.Unlock()
	if fraMegaFault.action != action || fraMegaFault.dir == "" {
		return nil
	}
	// Require a successful response, not an API error. Finish returns an object;
	// rename and move return zero. Never persist response content.
	var vals []json.RawMessage
	if json.Unmarshal(b, &vals) != nil || len(vals) != 1 {
		return nil
	}
	success := bytes.Equal(bytes.TrimSpace(vals[0]), []byte("0")) || (action == "p" && bytes.HasPrefix(bytes.TrimSpace(vals[0]), []byte("{")))
	if !success {
		return nil
	}
	marker := filepath.Join(fraMegaFault.dir, "qa-transport-evidence")
	f, e := os.OpenFile(marker, os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0600)
	if e == nil {
		e = json.NewEncoder(f).Encode(map[string]any{"stage": fraMegaFault.stage, "action": action, "httpStatus": 200, "responseReceived": true, "responseDropped": true})
		if e == nil {
			e = f.Sync()
		}
		if ce := f.Close(); e == nil {
			e = ce
		}
	}
	if e == nil {
		e = os.Remove(filepath.Join(fraMegaFault.dir, "qa-transport.txt"))
	}
	fraMegaFault.dir = ""
	fraMegaFault.stage = ""
	fraMegaFault.action = ""
	if e != nil {
		return errors.New("protected mega QA evidence failure")
	}
	return io.ErrUnexpectedEOF
}

func fraMegaMutation(dir, stage, action string, size int64, fn func() error) error {
	if e := fraMegaTransportCheck(); e != nil {
		return e
	}
	if e := fraMegaArm(dir, stage, action, size); e != nil {
		return e
	}
	e := fn()
	if u := fraMegaTransportCheck(); u != nil {
		return u
	}
	return e
}
