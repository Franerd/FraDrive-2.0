package mega

import (
    "fmt"
    "net/http"
    "os"
    "path"
    "strconv"
    "strings"
    "sync"
    "time"
)

// A restriction is per mounted MEGA client (one account/process). Metadata
// remains accessible. Only data requests are suppressed during the cooldown.
type fraMegaTransferGate struct{
    mu sync.Mutex
    until time.Time
    blocked bool
}

const fraMegaDefaultPause = 15*time.Minute

func fraMegaDataRequest(r *http.Request) bool {
    if r.Method != http.MethodGet && r.Method != http.MethodPost {return false}
    tail:=path.Base(r.URL.Path)
    // SDK download URLs end in start-end; upload URLs end in start.
    parts:=strings.Split(tail,"-")
    if len(parts)>2 || (r.Method==http.MethodGet && len(parts)!=2) || (r.Method==http.MethodPost && len(parts)!=1){return false}
    for _,p:=range parts{
        if p=="" {return false}
        for _,c:=range p{if c<'0'||c>'9'{return false}}
    }
    return true
}

func fraMegaRetryDeadline(now time.Time,h string) time.Time{
    fallback:=now.Add(fraMegaDefaultPause)
    if n,e:=strconv.ParseInt(strings.TrimSpace(h),10,64);e==nil&&n>0&&n<=31536000{return now.Add(time.Duration(n)*time.Second)}
    if t,e:=http.ParseTime(h);e==nil&&t.After(now)&&t.Before(now.Add(365*24*time.Hour)){return t}
    return fallback
}

func(g *fraMegaTransferGate) denied(now time.Time)bool{
    g.mu.Lock();defer g.mu.Unlock()
    return g.blocked&&now.Before(g.until)
}
func(g *fraMegaTransferGate) hit(now time.Time,header string){
    g.mu.Lock();defer g.mu.Unlock()
    next:=fraMegaRetryDeadline(now,header)
    // A burst of already-in-flight 509s without Retry-After must not keep
    // pushing the fallback deadline forward. Explicit longer deadlines do.
    if g.blocked&&now.Before(g.until){
        if strings.TrimSpace(header)==""||!next.After(g.until){return}
    }
    g.blocked=true;g.until=next
    // Dedicated fixed-format signal, no file names, URLs, account or tokens.
    fmt.Fprintf(os.Stderr,"FRA_MEGA_TRANSFER_LIMIT %d\n",g.until.Unix())
}
func(g *fraMegaTransferGate) success(started time.Time){
    g.mu.Lock();defer g.mu.Unlock()
    // A successful request already in flight before the restriction cannot
    // clear it; only a later successful data request after the cooldown can.
    if g.blocked&&!started.Before(g.until){
        g.blocked=false;g.until=time.Time{}
        fmt.Fprintln(os.Stderr,"FRA_MEGA_TRANSFER_CLEAR")
    }
}