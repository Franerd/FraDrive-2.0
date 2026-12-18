param([Parameter(Mandatory)][string]$Stage,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
if(Test-Path $Destination){throw 'Use a new directory'}
$dir=(New-Item $Destination -ItemType Directory).FullName
foreach($name in 'FraDrive.exe','FraDrive.dll','FraDrive.Core.dll','FraDrive.ico','FraDrive.runtimeconfig.json','FraDrive.deps.json','GoogleLab.dll','GoogleLab.runtimeconfig.json','GoogleLab.deps.json','LICENSE-rclone.txt'){
    Copy-Item -LiteralPath (Join-Path $Stage $name) -Destination $dir
}
$hashes=@{
'MegaMotor.exe'='7DD6739A237D930C45455B3B419CD4921649B01BC3064DCA7C6D2918812511E8'
'fdprotected.exe'='BFD8F3F44694858D95EE8574721479F38B7D5F69C174F7737A8E5EC6C0B4BE15'
'rclone.exe'='A85E45EA173C71FBA29698C784A2AF6173A3BAAFC522E67B409C3DE6C4AD80C7'
'fdnames.exe'='093EBA7E76C7309332B1A7ADBB40D9A5569FADC59BB00F21ECFE606A6D394A40'
'tera.exe'='01595DD5F971772070D7D007F6A3B9D30EE66F9660ADCDECAC9F4FE1BC765E07'
'TeraMotor.exe'='A005BC466505AFE8B2E834F0148C9FD3A0901E92E5B6081A047BE02FA8A176CD'
}
if(Test-Path -LiteralPath (Join-Path $Stage "TeraDirect.exe")){$hashes["TeraDirect.exe"]="E82C96118BA9AFB9100E5363F2EE3B67270D0428BB55C0C8332D7A766D9A5D1C"}
if(Test-Path -LiteralPath (Join-Path $Stage "fdqueue.exe")){$hashes["fdqueue.exe"]="FF0F3D2ADFE1614412333AA4A3D0ECE0224F12CBCD224DF28B26491091C198A5"}
foreach($name in $hashes.Keys){
    $path=(Resolve-Path (Join-Path $Stage $name)).Path
    if((Get-FileHash $path).Hash -ne $hashes[$name]){throw "Unexpected $name"}
    $src=[IO.File]::OpenRead($path)
    try{
        $out=[IO.File]::Create("$dir\$name.gz")
        try{
            $zip=[IO.Compression.GZipStream]::new($out,[IO.Compression.CompressionLevel]::Optimal)
            try{$src.CopyTo($zip)}finally{$zip.Dispose()}
        }finally{$out.Dispose()}
    }finally{$src.Dispose()}
}