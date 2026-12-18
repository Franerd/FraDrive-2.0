param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$expected='90b51bb9bccc1df9ab0edb9524b30345315ab00b'
$binary='FF0F3D2ADFE1614412333AA4A3D0ECE0224F12CBCD224DF28B26491091C198A5'
Push-Location $Source
try {
 if((git rev-parse HEAD) -ne $expected -or (git status --porcelain)){throw 'Use clean rclone v1.76.1 checkout'}
 if((go version) -ne 'go version go1.26.0 windows/amd64'){throw 'Expected Go 1.26.0 windows/amd64'}
 git -c core.autocrlf=false apply --check "$PSScriptRoot\recovered-object.patch"
 if($LASTEXITCODE){throw 'Patch check'}
 git -c core.autocrlf=false apply "$PSScriptRoot\recovered-object.patch"
 if($LASTEXITCODE){throw 'Patch application'}
 Copy-Item "$PSScriptRoot\fra_queue_main.go" fra_queue_main.go
 Copy-Item "$PSScriptRoot\fra_recovery_test.go" vfs\fra_recovery_test.go
 gofmt -w vfs/vfs.go vfs/vfscache/cache.go vfs/vfscache/item.go fra_queue_main.go vfs/fra_recovery_test.go
 if($LASTEXITCODE){throw 'gofmt'}
 Move-Item vfs/vfstest_test.go vfs/vfstest_test.go.disabled
 try {
   go test ./vfs -run '^(TestFraRecoveredObject|TestVFSAddVirtual)$' -count=1
   if($LASTEXITCODE){throw 'Focused VFS tests failed'}
 }finally{Move-Item vfs/vfstest_test.go.disabled vfs/vfstest_test.go}
 $env:CGO_ENABLED='0'
 go build -trimpath -buildvcs=false -tags cmount -o $Destination fra_queue_main.go
 if($LASTEXITCODE){throw 'Queue motor build failed'}
 if((Get-FileHash -LiteralPath $Destination).Hash -ne $binary){throw 'Unexpected S3 motor hash'}
 'S3 queue motor verified'
}finally{Pop-Location}