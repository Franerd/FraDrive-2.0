param(
 [Parameter(Mandatory)][string]$Stage,
 [Parameter(Mandatory)][string]$Compiler,
 [Parameter(Mandatory)][string]$Destination,
 [ValidatePattern('^2\.0\.0\.[1-9][0-9]{0,4}$')][string]$Version='2.0.0.21'
)
$ErrorActionPreference='Stop'
if ([int]$Version.Split('.')[-1] -gt 65535) {throw 'Invalid build'}
if(Test-Path $Destination){throw 'Use an empty new destination'}
$dir=(New-Item $Destination -ItemType Directory).FullName
$stageDir=Join-Path $dir 'App10b'
& "$PSScriptRoot\Pack.ps1" -Stage $Stage -Destination $stageDir
Copy-Item "$PSScriptRoot\Setup.iss" $dir
Push-Location "$PSScriptRoot\..\Updater"
try {
 go build -ldflags '-s -w' -o "$dir\FraDriveUpdate.exe" .
 if($LASTEXITCODE){throw 'Updater failed'}
} finally {Pop-Location}
Set-Content "$dir\version.txt" $Version -Encoding ASCII
& $Compiler "/DVersion=$Version" "$dir\Setup.iss"
if($LASTEXITCODE){throw 'ISCC failed'}
Get-ChildItem "$stageDir\*","$dir\FraDriveUpdate.exe","$dir\Output\*.exe" -File |
 Select-Object Name,Length,@{Name='SHA256';Expression={(Get-FileHash $_.FullName).Hash}} |
 Export-Csv "$dir\inventory.csv" -NoTypeInformation -Encoding UTF8
