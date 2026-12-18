package mega

import (
    "errors"
    "net/http"
)

// Terminal failure for a provider transfer restriction. Unlike transient
// network errors, retrying inside the SDK must not consume the caller's time.
var ETRANSFERLIMIT = errors.New("MEGA HTTP 509 transfer limit")

func fraIsTransferLimit(resp *http.Response, err error) bool {
    if resp != nil && resp.StatusCode == 509 {
        if resp.Body != nil { _ = resp.Body.Close() }
        return true
    }
    return errors.Is(err, ETRANSFERLIMIT)
}