param([Parameter(Mandatory)][string]$Stage,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
if(Test-Path $Destination){throw 'Use a new directory'}
$dir=(New-Item $Destination -ItemType Directory).FullName
foreach($name in 'FraDrive.exe','FraDrive.dll','FraDrive.Core.dll','FraDrive.ico','FraDrive.runtimeconfig.json','FraDrive.deps.json','GoogleLab.dll','GoogleLab.runtimeconfig.json','GoogleLab.deps.json','LICENSE-rclone.txt'){
    Copy-Item -LiteralPath (Join-Path $Stage $name) -Destination $dir
}
$hashes=@{
'rclone.exe'='A85E45EA173C71FBA29698C784A2AF6173A3BAAFC522E67B409C3DE6C4AD80C7'
'fdnames.exe'='093EBA7E76C7309332B1A7ADBB40D9A5569FADC59BB00F21ECFE606A6D394A40'
'tera.exe'='01595DD5F971772070D7D007F6A3B9D30EE66F9660ADCDECAC9F4FE1BC765E07'
'TeraMotor.exe'='34A669BE0853734EB6BE51B7C6E7D9741CAD3040261DF17F6F39B2ED4ED2FD80'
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