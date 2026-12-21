param([string]$InstallDir = 'C:\ProgramData\FinestSteelCalculator\Server')
$ErrorActionPreference = 'Stop'
$env:FS_SERVER_DATA = Join-Path $InstallDir 'Data'
$env:FS_SERVER_KEY = (Get-Content (Join-Path $InstallDir 'server.key') -Raw).Trim()
$env:FS_SERVER_ADMIN_KEY = (Get-Content (Join-Path $InstallDir 'server.admin.key') -Raw).Trim()
$tlsFile = Join-Path $InstallDir 'server.tls.json'
if (Test-Path $tlsFile) {
    $tls = Get-Content $tlsFile -Raw | ConvertFrom-Json
    Add-Type -AssemblyName System.Security
    $passwordBytes = [Security.Cryptography.ProtectedData]::Unprotect([Convert]::FromBase64String($tls.ProtectedPassword), $null, [Security.Cryptography.DataProtectionScope]::LocalMachine)
    $loopbackPort = if ($tls.Port -eq 5088) { 5087 } else { 5088 }
    $env:ASPNETCORE_URLS = "https://0.0.0.0:$($tls.Port);http://127.0.0.1:$loopbackPort"
    $env:Kestrel__Certificates__Default__Path = Join-Path $InstallDir 'server.pfx'
    $env:Kestrel__Certificates__Default__Password = [Text.Encoding]::UTF8.GetString($passwordBytes)
} else {
    # Keep an old, key-based installation working until upgraded from the app.
    $env:ASPNETCORE_URLS = 'http://127.0.0.1:5088'
}
Set-Location $InstallDir
& (Join-Path $InstallDir 'Calculaator.Server.exe')
exit $LASTEXITCODE
