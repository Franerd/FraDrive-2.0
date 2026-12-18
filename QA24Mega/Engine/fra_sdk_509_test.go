package mega

import (
    "crypto/aes"
    "errors"
    "io"
    "net/http"
    "strings"
    "testing"
)

type fra509RT func(*http.Request) (*http.Response,error)
func (f fra509RT) RoundTrip(r *http.Request)(*http.Response,error){return f(r)}

func TestFraMega509SDK(t *testing.T){
    for _, mode:=range []string{"http","error"}{
        t.Run(mode,func(t *testing.T){
            calls:=0
            m:=New().SetClient(&http.Client{Transport:fra509RT(func(r *http.Request)(*http.Response,error){
                calls++
                if mode=="error" {return nil,ETRANSFERLIMIT}
                return &http.Response{StatusCode:509,Body:io.NopCloser(strings.NewReader("")),Header:make(http.Header)},nil
            })})
            m.SetRetries(10)
            if _,e:=m.api_request([]byte("[{}]"));!errors.Is(e,ETRANSFERLIMIT)||calls!=1{t.Fatalf("API calls=%d err=%v",calls,e)}
            calls=0
            d:=&Download{m:m,src:&Node{},resourceUrl:"https://example.invalid/data",chunks:getChunkSizes(16)}
            if _,e:=d.DownloadChunk(0);!errors.Is(e,ETRANSFERLIMIT)||calls!=1{t.Fatalf("download calls=%d err=%v",calls,e)}
            calls=0
            block,_:=aes.NewCipher(make([]byte,16))
            u:=&Upload{m:m,uploadUrl:"https://example.invalid/data",chunks:getChunkSizes(16),aes_block:block,kiv:make([]byte,16),iv:make([]byte,16)}
            if e:=u.UploadChunk(0,make([]byte,16));!errors.Is(e,ETRANSFERLIMIT)||calls!=1{t.Fatalf("upload calls=%d err=%v",calls,e)}
        })
    }
}