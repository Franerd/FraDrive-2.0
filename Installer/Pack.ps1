param([Parameter(Mandatory)][string]$Stage,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
if(Test-Path $Destination){throw 'Use a new directory'}
$dir=(New-Item $Destination -ItemType Directory).FullName
foreach($name in 'FraDrive.exe','FraDrive.dll','FraDrive.Core.dll','FraDrive.ico','FraDrive.runtimeconfig.json','FraDrive.deps.json','GoogleLab.dll','GoogleLab.runtimeconfig.json','GoogleLab.deps.json','LICENSE-rclone.txt'){
    Copy-Item -LiteralPath (Join-Path $Stage $name) -Destination $dir
}
$hashes=@{
'rclone.exe'='A85E45EA173C71FBA29698C784A2AF6173A3BAAFC522E67B409C3DE6C4AD80C7'
'fdnames.exe'='AFEFCFB0490C773F6CEBA085A6D119DA392A4A48A33CFBE316D6530C526B76DF'
'tera.exe'='8DC1CC2FFEFA66E9E15504784C9AEF91BC10A0C0438A513A821EA9C5C3D5BBDB'
'TeraMotor.exe'='1734FBD5B7E2B8FFCB3B74D04A192B8859981DB7DEF1044186E27FB6BFF15169'
}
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