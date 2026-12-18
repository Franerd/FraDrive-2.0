param(
 [Parameter(Mandatory)][string]$PreviousPacked,
 [Parameter(Mandatory)][string]$MegaEngine,
 [Parameter(Mandatory)][string]$QueueEngine,
 [Parameter(Mandatory)][string]$ProtectedEngine,
 [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot
$PreviousPacked=(Resolve-Path -LiteralPath $PreviousPacked).Path
$MegaEngine=(Resolve-Path -LiteralPath $MegaEngine).Path
$dest=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $dest){throw 'Use a new directory'}
$parent=Split-Path $dest
if(!(Test-Path -LiteralPath $parent)){throw 'Destination parent required'}
$temp=Join-Path $parent ('fd24-stage-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp|Out-Null
try{
 $raw=Join-Path $temp 'raw';$null=New-Item -ItemType Directory $raw
 foreach($n in 'fdnames.exe','rclone.exe','tera.exe','TeraMotor.exe','TeraDirect.exe'){
  $sourceStream=[IO.File]::OpenRead((Join-Path $PreviousPacked ($n+'.gz')))
  try{$zip=[IO.Compression.GZipStream]::new($sourceStream,[IO.Compression.CompressionMode]::Decompress)
   try{$out=[IO.File]::Create((Join-Path $raw $n));try{$zip.CopyTo($out)}finally{$out.Dispose()}}finally{$zip.Dispose()}
  }finally{$sourceStream.Dispose()}
 }
 $stage=Join-Path $temp 'stage'
 & "$repo\App\StageLab.ps1" -Engine "$raw\fdnames.exe" -OfficialEngine "$raw\rclone.exe" -TeraEngine "$raw\tera.exe" -TeraWriteEngine "$raw\TeraMotor.exe" -ProtectedEngine $ProtectedEngine -TeraDirectEngine "$raw\TeraDirect.exe" -MegaEngine $MegaEngine -QueueEngine $QueueEngine -Destination $stage
 & "$PSScriptRoot\Pack.ps1" -Stage $stage -Destination $dest
}finally{Remove-Item -LiteralPath $temp -Recurse -Force}
