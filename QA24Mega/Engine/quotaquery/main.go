package main

import (
	"encoding/base64"
	"encoding/json"
	"errors"
	mega "github.com/t3rm1n4l/go-mega"
	"io"
	"net/http"
	"os"
	"time"
)

type auth struct{ SessionId, MasterKey string }

func main() {
	const size int64 = 4 << 30
	result := map[string]any{"checkedUtc": time.Now().UTC(), "requestedBytes": size, "preflightOnly": true, "payloadBytes": 0, "remoteWrites": 0, "query": "qbq", "allowed": false}
	defer func() { json.NewEncoder(os.Stdout).Encode(result) }()
	var a auth
	if json.NewDecoder(io.LimitReader(os.Stdin, 8192)).Decode(&a) != nil {
		result["status"] = "invalid session"
		return
	}
	key, e := base64.StdEncoding.DecodeString(a.MasterKey)
	if e != nil || len(key) != 16 {
		result["status"] = "invalid session"
		return
	}
	defer clear(key)
	m := mega.New().SetLogger(nil).SetDebugger(nil).SetClient(&http.Client{Timeout: 25 * time.Second})
	m.SetRetries(4)
	m.SetHTTPS(true)
	if e = m.LoginWithKeys(a.SessionId, key); e != nil {
		result["status"] = "session unavailable"
		result["http509"] = errors.Is(e, mega.ETRANSFERLIMIT)
		return
	}
	q, e := m.GetQuota()
	if e != nil || q.Mstrg < q.Cstrg {
		result["status"] = "storage quota unavailable"
		result["http509"] = errors.Is(e, mega.ETRANSFERLIMIT)
		return
	}
	result["storageFree"] = q.Mstrg - q.Cstrg
	result["storageTotal"] = q.Mstrg
	result["reserveMet"] = q.Mstrg-q.Cstrg >= uint64(3*size)
	if q.Mstrg-q.Cstrg < uint64(3*size) {
		result["status"] = "storage reserve insufficient"
		return
	}
	code, e := m.FraQAQueryTransferQuota(size)
	if e != nil {
		result["status"] = "transfer query unavailable"
		result["http509"] = errors.Is(e, mega.ETRANSFERLIMIT)
		return
	}
	result["providerCode"] = code
	result["http509"] = false
	if code == 0 {
		result["allowed"] = true
		result["status"] = "no quota warning at query time"
	} else {
		result["status"] = "provider quota warning or error"
	}
}
