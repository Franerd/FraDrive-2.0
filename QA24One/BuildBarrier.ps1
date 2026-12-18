param([string]$Work,[string]$Output)
$ErrorActionPreference='Stop'
Push-Location $Work
try {
$path=Join-Path $Work 'backend\onedrive\onedrive.go'
$orig=[IO.File]::ReadAllText($path)
$pos=$orig.IndexOf('func (f *Fs) Move(')
if($pos -lt 0){throw 'Move'}
$a=$orig.Substring(0,$pos)
$c=$orig.Substring($pos)
$needle='resp, err = f.srv.CallJSON(ctx, &opts, &move, &info)'
if(!$c.Contains($needle)){throw 'PATCH'}
$c=$c.Replace($needle,'fraBarrier("before")
        resp, err = f.srv.CallJSON(ctx, &opts, &move, &info)
        if err==nil { fraBarrier("after") }')
$hook=Join-Path $Work 'backend\onedrive\fra_barrier.go'
if(Test-Path $hook){throw 'Hook already present'}
try{
[IO.File]::WriteAllText($path,$a+$c)
[IO.File]::WriteAllText($hook, 'package onedrive
import ("os"; "time")
func fraBarrier(phase string) {
 if os.Getenv("FRA_QA_PHASE")!=phase { return }
 marker:=os.Getenv("FRA_QA_MARKER")
 if marker=="" { return }
 if err:=os.WriteFile(marker,[]byte(phase),0600);err!=nil{panic(err)}
 for i:=0;i<1200;i++ {
    if _,err:=os.Stat(marker+".release");err==nil{return}
    time.Sleep(100*time.Millisecond)
 }
 panic("QA deadline")
}
')
$env:CGO_ENABLED='0'
go build -trimpath -buildvcs=false -tags cmount -o $Output fra_protected_main.go
if($LASTEXITCODE){throw 'build'}
(Get-FileHash $Output).Hash
}finally{[IO.File]::WriteAllText($path,$orig);Remove-Item $hook}
}finally{Pop-Location}
