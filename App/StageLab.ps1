param([Parameter(Mandatory=$true)][string]$Engine,
      [Parameter(Mandatory=$true)][string]$Destination,
      [string]$OfficialEngine,[string]$TeraEngine,[string]$TeraWriteEngine)
$ErrorActionPreference='Stop'
if((Get-FileHash -LiteralPath $Engine).Hash -ne 'AFEFCFB0490C773F6CEBA085A6D119DA392A4A48A33CFBE316D6530C526B76DF'){
    throw 'Unexpected Google Drive engine'
}
if($TeraEngine){
    if(!$TeraWriteEngine){$TeraWriteEngine=Join-Path (Split-Path -Parent (Resolve-Path $TeraEngine).Path) 'teraqa.exe'}
    if((Get-FileHash -LiteralPath $TeraWriteEngine).Hash -ne '1734FBD5B7E2B8FFCB3B74D04A192B8859981DB7DEF1044186E27FB6BFF15169'){throw 'Unexpected TeraBox write connector'}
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
    if((Get-FileHash -LiteralPath $TeraEngine).Hash -ne '8DC1CC2FFEFA66E9E15504784C9AEF91BC10A0C0438A513A821EA9C5C3D5BBDB'){
        throw 'Unexpected TeraBox connector'
    }
    Copy-Item -LiteralPath $TeraWriteEngine -Destination (Join-Path $dest.FullName 'TeraMotor.exe')
    Copy-Item -LiteralPath $TeraEngine -Destination (Join-Path $dest.FullName 'tera.exe')
}
