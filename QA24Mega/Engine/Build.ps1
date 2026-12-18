param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Destination,[string]$ExpectedHash,[switch]$Candidate,[switch]$MeasureQA,[switch]$Direct8QA)
$ErrorActionPreference='Stop'
if(($MeasureQA -or $Direct8QA) -and $Candidate){throw "Measurement is QA-only"}
if(!$MeasureQA -and !$ExpectedHash){if($Direct8QA){$ExpectedHash="9C9338C76B808C2750BAC0F68BB04A8D7C718FB99AA80685B20199CBC21B0004"}elseif($Candidate){$ExpectedHash="7DD6739A237D930C45455B3B419CD4921649B01BC3064DCA7C6D2918812511E8"}else{$ExpectedHash="02D2B66EF629D29762C11EEAA5551E35A5FFB437D511FAF7CFA8B660E90D120D"}}
Push-Location $Source
try{
 if((git rev-parse HEAD) -ne '90b51bb9bccc1df9ab0edb9524b30345315ab00b' -or (git status --porcelain)){throw 'Expected clean rclone checkout'}
 if((go version) -ne 'go version go1.26.0 windows/amd64'){throw 'Expected pinned Go'}
 $enc=[Text.UTF8Encoding]::new($false)
 & "$PSScriptRoot\PatchMegaSdk.ps1" -Source $Source
 $p=(Resolve-Path backend\mega\mega.go).Path
 $v=[IO.File]::ReadAllText($p).Replace([string][char]13,'')
 $old='func (o *Object) Update(ctx context.Context, in io.Reader, src fs.ObjectInfo, options ...fs.OpenOption) (err error) {'
 if(!$v.Contains($old)){throw 'Update hook missing'}
 if(!$v.Contains('mega.New().SetClient(fshttp.NewClient(ctx))')){throw 'client hook missing'}; $v=$v.Replace('mega.New().SetClient(fshttp.NewClient(ctx))','mega.New().SetClient(fraMegaClient(fshttp.NewClient(ctx)))'); $v=$v.Replace($old,$old.Replace(' Update(',' updateUnprotected('))
 $sessionAnchor='f.srv = srv'
 if(!$v.Contains($sessionAnchor)){throw 'MEGA session hook missing'}
 $v=$v.Replace($sessionAnchor,$sessionAnchor+"`n"+' if err := fraMegaSendSession(srv.GetSessionID(), srv.GetMasterKey()); err != nil { return nil, err }')
 $anchor='return fmt.Errorf("upload file failed to upload chunk: %w", err)'
 if(!$v.Contains($anchor)){throw 'chunk hook missing'}
 $v=$v.Replace($anchor+"`n`t`t}",$anchor+"`n`t`t}`n`t`tif err = fraMegaAfterChunk(in, int64(chunkSize)); err != nil { return err }")
 $anchor="// Finish the upload"
 if(!$v.Contains($anchor)){throw 'finish hook missing'}
 $v=$v.Replace($anchor,"if err = fraMegaBeforeFinish(in); err != nil { return err }`n`t"+$anchor)
 if(!$v.Contains('fraMegaAfterChunk(in, int64(chunkSize))')){throw 'chunk hook insertion failed'}
 $directAnchor='func (f *Fs) mkdirParent(ctx context.Context, remote string) (dirNode *mega.Node, leaf string, err error) {'; if(!$v.Contains($directAnchor)){throw 'direct parent hook missing'}; $v=$v.Replace($directAnchor,$directAnchor+"`n"+" if n,l,ok,e := fraMegaDirectParent(ctx,f,remote); ok {return n,l,e}")
 [IO.File]::WriteAllText($p,$v,$enc)
 # Recovery must wait for actual open writers/cache handles, not dirty queued files.
 $vfs=(Resolve-Path vfs\vfs.go).Path
 $vv=[IO.File]::ReadAllText($vfs).Replace([string][char]13,'')
 $anchor='out["inUse"] = vfs.inUse.Load()'
 if(!$vv.Contains($anchor)){throw 'VFS handle hook missing'}
 $vv=$vv.Replace($anchor,$anchor+"`n"+' out["fraOpenWriters"] = vfs.root.countActiveWriters(); out["fraOpenCache"] = 0; if vfs.cache != nil {out["fraOpenCache"] = vfs.cache.FraOpenCount()}')
 [IO.File]::WriteAllText($vfs,$vv,$enc)
 $cache=(Resolve-Path vfs\vfscache\cache.go).Path
 $cv=[IO.File]::ReadAllText($cache).Replace([string][char]13,'')
 if(!$cv.Contains('func (c *Cache) TotalInUse()')){throw 'cache handle hook missing'}
 $cv += "`n"+'func (c *Cache) FraOpenCount() (n int) {c.mu.Lock(); defer c.mu.Unlock(); for _, item := range c.item { item.mu.Lock(); n += item.opens; item.mu.Unlock() }; return n }'+"`n"
 [IO.File]::WriteAllText($cache,$cv,$enc)
 foreach($file in 'fra_mega.go','fra_mega_direct.go','fra_mega_direct_test.go','fra_mega_test.go','fra_mega_transport.go','fra_mega_qa_on.go','fra_mega_qa_off.go','fra_mega_transport_test.go','fra_mega_limit.go','fra_mega_limit_test.go','fra_mega_session.go'){[IO.File]::WriteAllText((Join-Path $Source "backend\mega\$file"),([IO.File]::ReadAllText("$PSScriptRoot\$file").Replace([string][char]13,'')),$enc)}
 [IO.File]::WriteAllText((Join-Path $Source 'fra_mega_main.go'),([IO.File]::ReadAllText("$PSScriptRoot\fra_mega_main.go").Replace([string][char]13,'')),$enc)
  if($Direct8QA){
  $q=(Resolve-Path backend/mega/fra_mega.go).Path
  $v=[IO.File]::ReadAllText($q).Replace('size != 64*1024*1024 {','(size != 64*1024*1024 && size != 8*1024*1024) {').Replace('size != 1024*1024 {','(size != 1024*1024 && size != 8*1024*1024) {')
  [IO.File]::WriteAllText($q,$v,$enc)
  $q=(Resolve-Path backend/mega/fra_mega_transport.go).Path
  $v=[IO.File]::ReadAllText($q).Replace('size != 1<<20 {','(size != 1<<20 && size != 8<<20) {')
  [IO.File]::WriteAllText($q,$v,$enc)
 }
 gofmt -w backend/mega/fra_mega_direct_test.go backend/mega/fra_mega_direct.go backend/mega/fra_mega.go backend/mega/fra_mega_test.go backend/mega/fra_mega_transport.go backend/mega/fra_mega_transport_test.go backend/mega/fra_mega_qa_on.go backend/mega/fra_mega_qa_off.go backend/mega/fra_mega_session.go fra_mega_main.go
 if($LASTEXITCODE){throw 'gofmt'}
 $env:CGO_ENABLED='0'
 $env:GOMAXPROCS='4'
 $env:GOTOOLCHAIN='local'
 $env:GOFLAGS='-mod=readonly'
 # Use the existing verified module cache only; a missing module must fail.
 $env:GOPROXY='off'
 $env:GOSUMDB='off'
 $ErrorActionPreference='Continue'
 go test -p 2 -buildvcs=false -vet=off github.com/t3rm1n4l/go-mega -run '^TestFraMega509SDK$' -count=1 -v
 if($LASTEXITCODE){throw 'SDK 509 tests failed'}
 go test -p 2 -buildvcs=false -vet=off ./backend/mega -run '^TestFraMega' -count=1 -v
 if($LASTEXITCODE){throw 'Go tests failed'}
 if($Candidate){$tags="cmount"}else{$tags="cmount framegaqa"}; go build -p 2 -trimpath -buildvcs=false -tags $tags -o $Destination fra_mega_main.go
 if($LASTEXITCODE){throw 'Go build failed'}
 $ErrorActionPreference='Stop'
 $hash=(Get-FileHash -LiteralPath $Destination).Hash
 if($ExpectedHash -and $hash -ne $ExpectedHash){throw "Unexpected MEGA motor hash"}
 Get-FileHash -LiteralPath $Destination
}finally{Pop-Location}
