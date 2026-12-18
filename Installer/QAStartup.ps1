param([Parameter(Mandatory)][string]$Installer)
# Disposable QA VM only; never run with real profiles or mounts.
$ErrorActionPreference = 'Stop'
if ($env:COMPUTERNAME -ne 'FRA-TestLab' -or $env:USERNAME -ne 'fraqa') { throw 'Disposable QA VM only' }
$installer = (Resolve-Path -LiteralPath $Installer).Path
$homeDir = Join-Path $env:LOCALAPPDATA 'FraDrive2'
$app = Join-Path $env:LOCALAPPDATA 'Programs\FraDrive2'
$exe = Join-Path $app 'current\FraDrive.exe'
$link = Join-Path ([Environment]::GetFolderPath('Startup')) 'FraDrive 2.0.lnk'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if ((Test-Path $homeDir) -or (Test-Path $app) -or (Test-Path $link) -or (Get-Process FraDrive -ErrorAction SilentlyContinue)) { throw 'Clean snapshot required' }
function Assert([bool]$Condition,[string]$Label) { if(!$Condition){throw $Label}; Write-Output "PASS $Label" }
function Install {
    $p = Start-Process -FilePath $installer -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
    Assert ($p.ExitCode -eq 0) 'Installer completed'
}
function CheckShortcut {
    Assert (Test-Path -LiteralPath $link) 'Startup shortcut exists'
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
    Assert ($shortcut.TargetPath -eq $exe -and $shortcut.Arguments -eq '--startup' -and $shortcut.WorkingDirectory -eq (Split-Path $exe)) 'Startup shortcut targets current app with startup argument'
    Assert (!(Get-ItemProperty -LiteralPath $run -Name FraDrive2 -ErrorAction SilentlyContinue)) 'Legacy Run value absent'
}
# Simulate the matching old WebDAV/S3 Run registration; the installer must migrate it.
if(Get-ItemProperty -LiteralPath $run -Name FraDrive2 -ErrorAction SilentlyContinue){throw 'Unexpected existing Run entry'}
if (!(Test-Path -LiteralPath $run)) { New-Item -Path $run | Out-Null }
New-ItemProperty -LiteralPath $run -Name FraDrive2 -Value ('"' + $exe + '" --startup') -PropertyType String | Out-Null
Install
CheckShortcut
$before = @(Get-PSDrive -PSProvider FileSystem | Select-Object -ExpandProperty Name)
$first = Start-Process -FilePath $exe -ArgumentList '--startup' -PassThru
try {
    Start-Sleep -Seconds 10
    $first.Refresh()
    Assert (!$first.HasExited) 'Startup stays running without legacy reconnect credentials'
    $second = Start-Process -FilePath $exe -ArgumentList '--startup' -PassThru
    if (!$second.WaitForExit(10000)) { Stop-Process -Id $second.Id; throw 'Duplicate startup did not exit' }
    Assert ($second.ExitCode -eq 0) 'Duplicate startup exits quietly'
    Assert (@(Get-Process FraDrive).Count -eq 1) 'Single FraDrive instance'
    Assert (!(Test-Path (Join-Path $homeDir 'units.bin'))) 'No real profile created'
    Assert (@(Get-PSDrive -PSProvider FileSystem | Where-Object Name -NotIn $before).Count -eq 0) 'No unexpected mounts'
} finally {
    # Only terminate the exact test process in this empty disposable VM.
    if (!$first.HasExited -and !(Test-Path (Join-Path $homeDir 'units.bin'))) { Stop-Process -Id $first.Id; $first.WaitForExit() }
}
Install
CheckShortcut
$uninstaller = @(Get-ChildItem $app -Filter 'unins*.exe' -File)
Assert ($uninstaller.Count -eq 1) 'One uninstaller'
$p = Start-Process -FilePath $uninstaller[0].FullName -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
Assert ($p.ExitCode -eq 0) 'Uninstaller completed'
Assert (!(Test-Path -LiteralPath $link)) 'Uninstaller removed startup shortcut'
Assert (!(Get-ItemProperty -LiteralPath $run -Name FraDrive2 -ErrorAction SilentlyContinue)) 'No legacy Run value after uninstall'
Write-Output 'STARTUP INSTALLER REGRESSION PASS'
