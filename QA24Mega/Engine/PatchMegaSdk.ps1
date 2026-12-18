param([Parameter(Mandatory)][string]$Source)
$ErrorActionPreference='Stop'
$version='v0.0.0-20260717075258-c6acd6a5bd04'
$original=Join-Path (go env GOMODCACHE) "github.com\t3rm1n4l\go-mega@$version"
if((Get-FileHash "$original\mega.go").Hash -ne '40CB6F4B22C2DA48097CACAD337A970A85888F5465FC9BFF07AE8A6E63AA2814' -or (Get-FileHash "$original\errors.go").Hash -ne '7FB9D76E85145B8BEA510CFF6047500A9F1406CF64B6034E4C5581B0A317F8EA'){throw 'Unexpected go-mega upstream'}
$local=Join-Path $Source '_fra_mega_sdk'
if(Test-Path $local){throw 'SDK staging exists'}
New-Item -ItemType Directory $local | Out-Null
Get-ChildItem $original -File | Where-Object {$_.Extension -eq '.go' -or $_.Name -in 'go.mod','go.sum','LICENSE'} | ForEach-Object {Copy-Item $_.FullName $local; (Get-Item (Join-Path $local $_.Name)).IsReadOnly=$false}
$enc=[Text.UTF8Encoding]::new($false)
$path=Join-Path $local 'mega.go';$v=[IO.File]::ReadAllText($path).Replace([string][char]13,'')
function InsertAfter([string]$anchor,[string]$addition,[int]$count){
 if(([regex]::Matches($script:v,[regex]::Escape($anchor))).Count -ne $count){throw "SDK anchor mismatch: $anchor"}
 $script:v=$script:v.Replace($anchor,$anchor+[char]10+$addition)
}
InsertAfter 'resp, err = m.client.Do(req)' '        if fraIsTransferLimit(resp, err) { return nil, ETRANSFERLIMIT }' 2
InsertAfter 'resp, err = d.m.client.Get(chunk_url)' '        if fraIsTransferLimit(resp, err) { return nil, ETRANSFERLIMIT }' 1
InsertAfter 'rsp, err = u.m.client.Do(req)' '        if fraIsTransferLimit(rsp, err) { return ETRANSFERLIMIT }' 1
[IO.File]::WriteAllText($path,$v,$enc)
Copy-Item "$PSScriptRoot\fra_sdk_509.go" "$local\fra_sdk_509.go"
Copy-Item "$PSScriptRoot\fra_sdk_509_test.go" "$local\fra_sdk_509_test.go"
Push-Location $Source
try{
 go mod edit -replace "github.com/t3rm1n4l/go-mega=./_fra_mega_sdk"
 if($LASTEXITCODE){throw 'go mod edit'}
 gofmt -w "$local\mega.go" "$local\fra_sdk_509.go" "$local\fra_sdk_509_test.go"
 if($LASTEXITCODE){throw 'SDK formatting'}
}finally{Pop-Location}