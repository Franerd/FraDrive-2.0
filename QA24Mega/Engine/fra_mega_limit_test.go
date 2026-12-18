package mega

import(
    "errors"
    "io"
    "net/http"
    "strings"
    "testing"
    "time"
    sdk "github.com/t3rm1n4l/go-mega"
)

func TestFraMega509Transport(t *testing.T){
    for _,unprotected:=range []bool{false,true}{
        fraMegaUncertain.Store(false)
        calls:=0
        rt:=&fraMegaRoundTripper{unprotected:unprotected,next:fraMegaTestRT(func(r *http.Request)(*http.Response,error){
            calls++
            if fraMegaDataRequest(r){return &http.Response{StatusCode:509,Header:http.Header{"Retry-After":[]string{"60"}},Body:io.NopCloser(strings.NewReader(""))},nil}
            return &http.Response{StatusCode:200,Body:io.NopCloser(strings.NewReader("[0]"))},nil
        })}
        req,_:=http.NewRequest("GET","https://example.invalid/chunk/0-127",nil)
        if _,e:=rt.RoundTrip(req);!errors.Is(e,sdk.ETRANSFERLIMIT)||calls!=1{t.Fatalf("first limit calls=%d err=%v",calls,e)}
        if _,e:=rt.RoundTrip(req);!errors.Is(e,sdk.ETRANSFERLIMIT)||calls!=1{t.Fatalf("cooldown network call: %d",calls)}
        up,_:=http.NewRequest("POST","https://example.invalid/chunk/0",strings.NewReader("fake"))
        if _,e:=rt.RoundTrip(up);!errors.Is(e,sdk.ETRANSFERLIMIT)||calls!=1{t.Fatal("upload not gated")}
        meta,_:=http.NewRequest("POST","https://example.invalid/cs",strings.NewReader("[{\"a\":\"g\"}]"))
        if resp,e:=rt.RoundTrip(meta);e!=nil||resp.StatusCode!=200||calls!=2||fraMegaUncertain.Load(){t.Fatal("metadata blocked or mutation falsely uncertain")}else{resp.Body.Close()}
    }
}
func TestFraMega509Deadline(t *testing.T){
    now:=time.Unix(1000,0)
    var g fraMegaTransferGate
    g.hit(now,"60")
    if !g.denied(now.Add(59*time.Second))||g.denied(now.Add(60*time.Second)){t.Fatal("deadline")}
    g.success(now.Add(time.Second))
    if !g.denied(now.Add(5*time.Second)){t.Fatal("in-flight success cleared quota")}
    g.success(now.Add(61*time.Second))
    if g.denied(now.Add(62*time.Second))||g.blocked{t.Fatal("successful retry did not clear")}
    g.hit(now,"");before:=g.until;g.hit(now.Add(time.Second),"")
    if !before.Equal(g.until)||!before.Equal(now.Add(fraMegaDefaultPause)){t.Fatal("fallback shifted")}
}
func TestFraMega509Mutation(t *testing.T){
    fraMegaUncertain.Store(false);defer fraMegaUncertain.Store(false)
    rt:=&fraMegaRoundTripper{next:fraMegaTestRT(func(r *http.Request)(*http.Response,error){return &http.Response{StatusCode:509,Body:io.NopCloser(strings.NewReader(""))},nil})}
    req,_:=http.NewRequest("POST","https://example.invalid/cs",strings.NewReader("[{\"a\":\"p\"}]"))
    if _,e:=rt.RoundTrip(req);!errors.Is(e,sdk.ETRANSFERLIMIT)||!fraMegaUncertain.Load(){t.Fatal("mutation not marked uncertain")}
}