param([Parameter(Mandatory=$true)][string]$Engine,
      [Parameter(Mandatory=$true)][string]$Destination,
      [string]$OfficialEngine,[string]$TeraEngine,[string]$TeraWriteEngine)
$ErrorActionPreference='Stop'
if((Get-FileHash -LiteralPath $Engine).Hash -ne '093EBA7E76C7309332B1A7ADBB40D9A5569FADC59BB00F21ECFE606A6D394A40'){
    throw 'Unexpected Google Drive engine'
}
if($TeraEngine){
    if(!$TeraWriteEngine){$TeraWriteEngine=Join-Path (Split-Path -Parent (Resolve-Path $TeraEngine).Path) 'teraqa.exe'}
    if((Get-FileHash -LiteralPath $TeraWriteEngine).Hash -ne '34A669BE0853734EB6BE51B7C6E7D9741CAD3040261DF17F6F39B2ED4ED2FD80'){throw 'Unexpected TeraBox write connector'}
}
if(Test-Path -LiteralPath $Destination){throw 'Use a new directory'}
$official = if($OfficialEngine){$OfficialEngine}else{Join-Path (Split-Path -Parent $Engine) 'engine04\rclone.exe'}
if ((Get-FileHash -LiteralPath $official).Hash -ne 'A85E45EA173C71FBA29698C784A2AF6173A3BAAFC522E67B409C3DE6C4AD80C7') {
    throw 'Unexpected MEGA engine'
}
$app=Join-Path $PSScriptRoot 'bin\Release\net10.0-windows'
$lab=Join-Path $PSScriptRoot '..\GoogleLab\bin\Release\net10.0-windows'
$dest=New-Item -Path $Destination -ItemType Directory
foreach($file in 'FraDrive.exe','FraDrive.dll','FraDrive.Core.dll','FraDrive.ico','FraDrive.runtimeconfig.json','FraDrive.deps.json'){
    Copy-Item -LiteralPath (Join-Path $app $file) -Destination $dest.FullName
}
foreach($file in 'GoogleLab.dll','GoogleLab.runtimeconfig.json','GoogleLab.deps.json'){
    Copy-Item -LiteralPath (Join-Path $lab $file) -Destination $dest.FullName
}
Copy-Item -LiteralPath $Engine -Destination (Join-Path $dest.FullName 'fdnames.exe')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\GoogleLab\Engine\LICENSE-rclone.txt') -Destination $dest.FullName

Copy-Item -LiteralPath $official -Destination (Join-Path $dest.FullName 'rclone.exe')

if($TeraEngine){
    if((Get-FileHash -LiteralPath $TeraEngine).Hash -ne '01595DD5F971772070D7D007F6A3B9D30EE66F9660ADCDECAC9F4FE1BC765E07'){
        throw 'Unexpected TeraBox connector'
    }
    Copy-Item -LiteralPath $TeraWriteEngine -Destination (Join-Path $dest.FullName 'TeraMotor.exe')
    Copy-Item -LiteralPath $TeraEngine -Destination (Join-Path $dest.FullName 'tera.exe')
}
