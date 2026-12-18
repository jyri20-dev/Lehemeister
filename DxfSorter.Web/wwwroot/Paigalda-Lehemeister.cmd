@echo off
rem Lehemeister - Windowsi programmi paigaldus ettevotte serverist (Lehemeistri veebist alla laaditud).
rem Kopeerib uusima versiooni kausta C:\Lehemeister ja paneb toolauale ikooni. Edasi uuendab programm end ise samast serverist.
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -Command "& { $s = (Get-Content -LiteralPath '%~f0' -Raw -Encoding UTF8) -split '#POWERSHELL#'; Invoke-Expression $s[2] }"
echo.
pause
exit /b
#POWERSHELL#
$ErrorActionPreference = 'Stop'
$oldShare = '\\192.168.0.6\MONITOR Client Setup\Programmid\Lehemeister'
Write-Host 'Lehemeister: paigaldus serverist' -ForegroundColor Cyan
# Uuenduste kaust NAS-ist (Haldus -> Seaded), muidu vana server.
$shares = @()
try { $ping = Invoke-RestMethod -Uri 'http://192.168.1.31/lehemeister/api.php?a=ping' -TimeoutSec 5; if ($ping.update_folder) { $shares += [string]$ping.update_folder } } catch { }
$shares += $oldShare
$share = $shares | Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
if (-not $share) { $share = $shares[0] }
Write-Host "Server: $share"
try {
    if (-not (Test-Path -LiteralPath $share -PathType Container)) {
        throw 'Serverikaust ei vasta. Ühenda arvuti ettevõtte võrku (või VPN) ja proovi uuesti.'
    }
    # Uusim versioon: avaldusskripti uuendus.json + versioonid\X, muidu serverisse kopeeritud Lehemeister.exe (nagu programmi uuendus).
    $source = $share
    $manifest = Join-Path $share 'uuendus.json'
    if (Test-Path -LiteralPath $manifest) {
        $version = (Get-Content -LiteralPath $manifest -Raw -Encoding UTF8 | ConvertFrom-Json).Version
        $candidate = Join-Path $share ('versioonid\' + $version)
        if (Test-Path -LiteralPath (Join-Path $candidate 'Lehemeister.exe')) { $source = $candidate }
    }
    if (-not (Test-Path -LiteralPath (Join-Path $source 'Lehemeister.exe'))) { throw 'Serverist ei leitud Lehemeister.exe-d.' }
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $source 'Lehemeister.exe'))
    Write-Host ('Versioon ' + $info.FileVersion)

    $running = Get-Process -Name 'Lehemeister' -ErrorAction SilentlyContinue
    if ($running) { throw 'Lehemeister on lahti. Sulge programm ja käivita paigaldus uuesti.' }

    $target = 'C:\Lehemeister'
    try { $null = [IO.Directory]::CreateDirectory($target); [IO.File]::WriteAllText((Join-Path $target '.kirjutus'), ''); Remove-Item -LiteralPath (Join-Path $target '.kirjutus') }
    catch { $target = Join-Path $env:LOCALAPPDATA 'Lehemeister'; $null = [IO.Directory]::CreateDirectory($target); Write-Host 'C:\ kausta ei saanud kirjutada, paigaldan kausta ' $target }
    Write-Host "Kopeerin kausta $target ..."
    Get-ChildItem -LiteralPath $source -Force | Where-Object {
        $_.Name -ne 'Logi' -and $_.Name -ne 'versioonid' -and $_.Name -ne 'uuendus.json' -and $_.Extension -ne '.pdb' -and -not $_.Name.StartsWith('.')
    } | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $target -Recurse -Force }

    $exe = Join-Path $target 'Lehemeister.exe'
    $desktop = [Environment]::GetFolderPath('Desktop')
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut((Join-Path $desktop 'Lehemeister.lnk'))
    $link.TargetPath = $exe
    $link.WorkingDirectory = $target
    $link.IconLocation = $exe + ',0'
    $link.Description = 'Lehemeister'
    $link.Save()
    Write-Host ''
    Write-Host 'Valmis: Lehemeister on paigaldatud ja ikoon on töölaual.' -ForegroundColor Green
    Write-Host 'Programm uuendab end edaspidi ise samast serverist.'
    Start-Process -FilePath $exe -WorkingDirectory $target
}
catch {
    Write-Host ''
    Write-Host ('Paigaldus ei õnnestunud: ' + $_.Exception.Message) -ForegroundColor Red
}