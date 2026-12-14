param([Parameter(Mandatory=$true)][string]$Source)
$ErrorActionPreference='Stop'
$expected='90b51bb9bccc1df9ab0edb9524b30345315ab00b'
$hash='093EBA7E76C7309332B1A7ADBB40D9A5569FADC59BB00F21ECFE606A6D394A40'
$prev=$env:CGO_ENABLED
Push-Location $Source
try {
    if ((git rev-parse HEAD) -ne $expected -or (git status --porcelain)) { throw 'Expected a clean rclone v1.76.1 checkout' }
    $env:CGO_ENABLED='0'
    if ((go version) -ne 'go version go1.26.0 windows/amd64') { throw 'Go 1.26.0 windows/amd64 required for this hash' }
    git apply --check "$PSScriptRoot\names.patch"
    if ($LASTEXITCODE) { throw 'Patch check failed' }
    git apply "$PSScriptRoot\names.patch"
    if ($LASTEXITCODE) { throw 'Patch failed' }
    gofmt -w vfs/dir.go fra.go vfs/fra_names.go vfs/fra_names_test.go
    if ($LASTEXITCODE) { throw 'Normalization failed' }
    go test -trimpath -tags cmount vfs/fra_names.go vfs/fra_names_test.go -count=1
    if ($LASTEXITCODE) { throw 'Name tests failed' }
    go build -trimpath -buildvcs=false -tags cmount -o fdnames.exe fra.go
    if ($LASTEXITCODE -or (Get-FileHash fdnames.exe).Hash -ne $hash) { throw 'Unexpected build' }
    Write-Output 'fdnames.exe verified'
} finally {
    $env:CGO_ENABLED=$prev
    Pop-Location
}
