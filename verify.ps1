$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet restore FraDrive.slnx --locked-mode
    if ($LASTEXITCODE) { throw 'Restore failed' }
    dotnet build FraDrive.slnx -c Release --no-restore -warnaserror
    if ($LASTEXITCODE) { throw 'Build failed' }
    dotnet test Tests/FraDrive.Tests.csproj -c Release --no-build --logger 'console;verbosity=normal'
    if ($LASTEXITCODE) { throw 'Tests failed' }
} finally {
    Pop-Location
}
