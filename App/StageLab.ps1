param([Parameter(Mandatory=$true)][string]$Engine,
      [Parameter(Mandatory=$true)][string]$Destination,
      [string]$OfficialEngine,[string]$TeraEngine,[string]$TeraWriteEngine,[string]$ProtectedEngine,[string]$TeraDirectEngine,[string]$QueueEngine,[Parameter(Mandatory=$true)][string]$MegaEngine)
$ErrorActionPreference='Stop'
if((Get-FileHash -LiteralPath $Engine).Hash -ne '093EBA7E76C7309332B1A7ADBB40D9A5569FADC59BB00F21ECFE606A6D394A40'){
    throw 'Unexpected Google Drive engine'
}
if($TeraEngine){
    if(!$TeraWriteEngine){$TeraWriteEngine=Join-Path (Split-Path -Parent (Resolve-Path $TeraEngine).Path) 'teraqa.exe'}
    if((Get-FileHash -LiteralPath $TeraWriteEngine).Hash -ne 'A005BC466505AFE8B2E834F0148C9FD3A0901E92E5B6081A047BE02FA8A176CD'){throw 'Unexpected TeraBox write connector'}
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

if($ProtectedEngine){
    if((Get-FileHash -LiteralPath $ProtectedEngine).Hash -ne 'BFD8F3F44694858D95EE8574721479F38B7D5F69C174F7737A8E5EC6C0B4BE15'){
        throw 'Unexpected protected upload engine'
    }
    Copy-Item -LiteralPath $ProtectedEngine -Destination (Join-Path $dest.FullName 'fdprotected.exe')
}
if($TeraDirectEngine){
    if((Get-FileHash -LiteralPath $TeraDirectEngine).Hash -ne 'E82C96118BA9AFB9100E5363F2EE3B67270D0428BB55C0C8332D7A766D9A5D1C'){throw 'Unexpected direct TeraBox connector'}
    Copy-Item -LiteralPath $TeraDirectEngine -Destination (Join-Path $dest.FullName 'TeraDirect.exe')
}
if((Get-FileHash -LiteralPath $MegaEngine).Hash -ne '7DD6739A237D930C45455B3B419CD4921649B01BC3064DCA7C6D2918812511E8'){throw 'Unexpected protected MEGA engine'}
Copy-Item -LiteralPath $MegaEngine -Destination (Join-Path $dest.FullName 'MegaMotor.exe')

if($QueueEngine){if((Get-FileHash -LiteralPath $QueueEngine).Hash -ne 'FF0F3D2ADFE1614412333AA4A3D0ECE0224F12CBCD224DF28B26491091C198A5'){throw 'Unexpected S3 queue engine'};Copy-Item -LiteralPath $QueueEngine -Destination (Join-Path $dest.FullName 'fdqueue.exe')}
