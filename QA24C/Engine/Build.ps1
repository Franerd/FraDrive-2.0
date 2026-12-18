param(
 [Parameter(Mandatory=$true)][string]$Source,
 [Parameter(Mandatory=$true)][string]$Destination, [switch]$Legacy
)
$ErrorActionPreference='Stop'
$expected='90b51bb9bccc1df9ab0edb9524b30345315ab00b'
$binary='BFD8F3F44694858D95EE8574721479F38B7D5F69C174F7737A8E5EC6C0B4BE15'
if($Legacy){$binary='D0B2051782B24B978A36A04AA029A3DE2EEC69B5AE353BEA10BF9D766C1F236D'}
$previousCgo=$env:CGO_ENABLED
Push-Location $Source
try {
 if((git rev-parse HEAD) -ne $expected -or (git status --porcelain)){throw 'Use a clean rclone v1.76.1 checkout'}
 if((go version) -ne 'go version go1.26.0 windows/amd64'){throw 'Expected Go 1.26.0 windows/amd64'}
 git apply --check "$PSScriptRoot\protected.patch"
 if($LASTEXITCODE){throw 'Patch check'}
 git apply "$PSScriptRoot\protected.patch"
 if($LASTEXITCODE){throw 'Patch application'}
 git apply "$PSScriptRoot\personal.patch"
 if($LASTEXITCODE){throw "Personal patch application"}
 Copy-Item "$PSScriptRoot\fra_stage.go" vfs\vfscache\fra_stage.go
 Copy-Item "$PSScriptRoot\fra_protected.go" vfs\fra_protected.go
 Copy-Item "$PSScriptRoot\fra_protected_test.go" vfs\fra_protected_test.go
 Copy-Item "$PSScriptRoot\fra_protected_main.go" fra_protected_main.go
 $env:CGO_ENABLED='0'
 # Match the LF inputs used for the qualified build regardless of Git checkout settings.
 foreach($file in 'vfs\vfscache\fra_stage.go','vfs\vfscache\item.go','backend\onedrive\onedrive.go','vfs\dir.go','vfs\file.go','vfs\write.go','vfs\vfscommon\options.go','vfs\fra_protected.go','vfs\fra_protected_test.go','fra_protected_main.go'){
  $path=Resolve-Path $file
  [IO.File]::WriteAllText($path,([IO.File]::ReadAllText($path) -replace '\r\n',"`n"))
 }
 if(!$Legacy){
  git -c core.autocrlf=false apply --check "$PSScriptRoot\..\..\QA24Gate7\Engine\recovered-object.patch"
  if($LASTEXITCODE){throw 'Recovery patch check'}
  git -c core.autocrlf=false apply "$PSScriptRoot\..\..\QA24Gate7\Engine\recovered-object.patch"
  if($LASTEXITCODE){throw 'Recovery patch'}
  Copy-Item "$PSScriptRoot\..\..\QA24Gate7\Engine\fra_recovery_test.go" vfs\fra_recovery_test.go
  Copy-Item "$PSScriptRoot\..\..\QA24Gate8\fra_replacement_test.go" vfs\fra_replacement_test.go
  gofmt -w vfs/vfs.go vfs/vfscache/cache.go vfs/vfscache/item.go vfs/fra_recovery_test.go vfs/fra_replacement_test.go
  if($LASTEXITCODE){throw 'Recovery gofmt'}
 }
 # External functional suite imports every backend. The focused suite registers local explicitly.
 Move-Item vfs\vfstest_test.go vfs\vfstest_test.go.disabled
 try {
  $ErrorActionPreference='Continue'
  go test ./vfs -run '^(TestFraRecovered|TestFraProtected|TestWriteFileHandle|TestVFSAddVirtual)' -count=1
  if($LASTEXITCODE){throw 'Focused Go tests failed'}
 } finally {
  Move-Item vfs\vfstest_test.go.disabled vfs\vfstest_test.go
  $ErrorActionPreference='Stop'
 }
 $ErrorActionPreference='Continue'
 go build -trimpath -buildvcs=false -tags cmount -o $Destination fra_protected_main.go
 if($LASTEXITCODE){throw 'Protected motor build failed'}
 $ErrorActionPreference='Stop'
 if((Get-FileHash -LiteralPath $Destination).Hash -ne $binary){throw 'Unexpected protected motor hash'}
 Write-Output 'Protected motor verified'
} finally {
 $env:CGO_ENABLED=$previousCgo
 Pop-Location
}
