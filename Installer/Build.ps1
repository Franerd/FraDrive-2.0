param(
 [Parameter(Mandatory)][string]$Stage,
 [Parameter(Mandatory)][string]$Compiler,
 [Parameter(Mandatory)][string]$Destination,
 [ValidatePattern('^2\.0\.0\.[1-9][0-9]{0,4}$')][string]$Version='2.0.0.25',
 [string]$PilotPublicKey='',
 [string]$SignerThumbprint='',
 [string]$SignTool='',
 [string]$TimestampUrl=''
)
$ErrorActionPreference='Stop'
if ([int]$Version.Split('.')[-1] -gt 65535) {throw 'Invalid build'}
$pilot=$PilotPublicKey -or $SignerThumbprint -or $SignTool -or $TimestampUrl
if($pilot -and !($PilotPublicKey -and $SignerThumbprint -and $SignTool -and $TimestampUrl)){throw 'Pilot requires all signing parameters'}
if(Test-Path $Destination){throw 'Use an empty new destination'}
$dir=(New-Item $Destination -ItemType Directory).FullName
$stageDir=Join-Path $dir 'App10b'
& "$PSScriptRoot\Pack.ps1" -Stage $Stage -Destination $stageDir
Copy-Item "$PSScriptRoot\Setup.iss" $dir
& "$PSScriptRoot\BuildUpdater.ps1" -Output "$dir\FraDriveUpdate.exe" -PilotPublicKey $PilotPublicKey
if($pilot){
 $sign=@{Thumbprint=$SignerThumbprint;SignTool=$SignTool;TimestampUrl=$TimestampUrl}
 & "$PSScriptRoot\SignPilot.ps1" -Path "$dir\FraDriveUpdate.exe" @sign
}
Set-Content "$dir\version.txt" $Version -Encoding ASCII
& $Compiler "/DVersion=$Version" "$dir\Setup.iss"
if($LASTEXITCODE){throw 'ISCC failed'}
if($pilot){
 & "$PSScriptRoot\SignPilot.ps1" -Path "$dir\Output\FraDrive-$Version-Windows-x64.exe" @sign
}
Get-ChildItem "$stageDir\*","$dir\FraDriveUpdate.exe","$dir\Output\*.exe" -File |
 Select-Object Name,Length,@{Name='SHA256';Expression={(Get-FileHash $_.FullName).Hash}} |
 Export-Csv "$dir\inventory.csv" -NoTypeInformation -Encoding UTF8
