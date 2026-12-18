package mega

import (
	"errors"
	"io"
	"net/http"
	"strings"
	"testing"
)

type fraMegaTestRT func(*http.Request) (*http.Response, error)

func (f fraMegaTestRT) RoundTrip(r *http.Request) (*http.Response, error) { return f(r) }
func TestFraMegaTransportLatch(t *testing.T) {
	fraMegaUncertain.Store(false)
	defer fraMegaUncertain.Store(false)
	calls := 0
	rt := &fraMegaRoundTripper{next: fraMegaTestRT(func(r *http.Request) (*http.Response, error) {
		calls++
		return nil, io.ErrUnexpectedEOF
	})}
	req, _ := http.NewRequest("POST", "https://example.invalid/cs", strings.NewReader("[{\"a\":\"p\"}]"))
	if fraMegaAction(req) != "p" {
		t.Fatal("publication not classified")
	}
	if _, e := rt.RoundTrip(req); e == nil {
		t.Fatal("first failure")
	}
	if _, e := rt.RoundTrip(req); e == nil || calls != 1 {
		t.Fatal("mutation repeated")
	}
	if fraMegaTransportCheck() == nil {
		t.Fatal("uncertainty not retained")
	}
	req, _ = http.NewRequest("POST", "https://example.invalid/cs", strings.NewReader("[{\"a\":\"a\"}]"))
	if _, e := rt.RoundTrip(req); e == nil || calls != 1 {
		t.Fatal("rename allowed after ambiguity")
	}
	if e := fraMegaMutation("", "", "", 0, func() error { t.Fatal("mutation ran"); return errors.New("") }); e == nil {
		t.Fatal("mutation guard")
	}
}
func TestFraMegaTransportResponse(t *testing.T) {
	fraMegaUncertain.Store(false)
	defer fraMegaUncertain.Store(false)
	calls := 0
	rt := &fraMegaRoundTripper{next: fraMegaTestRT(func(r *http.Request) (*http.Response, error) {
		calls++
		return &http.Response{StatusCode: 200, Body: io.NopCloser(strings.NewReader("[0]"))}, nil
	})}
	req, _ := http.NewRequest("POST", "https://example.invalid/cs", strings.NewReader("[{\"a\":\"m\"}]"))
	res, e := rt.RoundTrip(req)
	if e != nil {
		t.Fatal(e)
	}
	b, e := io.ReadAll(res.Body)
	if e != nil || string(b) != "[0]" || calls != 1 || fraMegaTransportCheck() != nil {
		t.Fatal("response altered")
	}
	res.Body.Close()
}
