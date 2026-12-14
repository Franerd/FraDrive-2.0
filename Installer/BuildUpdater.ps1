param([Parameter(Mandatory)][string]$Output,[string]$PilotPublicKey='')
$ErrorActionPreference='Stop'
$path=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if(Test-Path -LiteralPath $path){throw 'Use a new output path'}
$flags='-s -w'
if(!$PilotPublicKey){
 $stable=(Get-Content -LiteralPath "$PSScriptRoot\stable.pub" -Raw).Trim()
 if($stable -notmatch '\A[a-f0-9]{64}\z' -or $stable -match '^0+$'){throw 'Invalid stable key'}
 $flags+=" -X main.publicKey=$stable"
}
if($PilotPublicKey){
 if($PilotPublicKey -notmatch '\A[0-9a-fA-F]{64}\z' -or $PilotPublicKey -match '^0+$'){throw 'Invalid pilot public key'}
 $identity='fradrive-pilot-v1:'+$PilotPublicKey.ToLowerInvariant()
 $flags+=" -X main.publicKey=$identity"
}
Push-Location "$PSScriptRoot\..\Updater"
try{
 go build -trimpath -buildvcs=false -ldflags $flags -o $path .
 if($LASTEXITCODE){throw 'Updater build failed'}
 if(!$PilotPublicKey){
  $actual=& $path --stable-identity
  if($LASTEXITCODE -or $actual -cne $stable){throw 'Embedded stable key mismatch'}
 }
 if($PilotPublicKey){
  $actual=& $path --pilot-identity
  if($LASTEXITCODE -or $actual -cne $identity){throw 'Embedded key mismatch'}
 }
}finally{Pop-Location}
