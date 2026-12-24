@echo off
rem Lehemeister - Windowsi programmi paigaldus ettevotte serverist (Lehemeistri veebist alla laaditud).
rem Veebileht asendab allpool $nas aadressi selle serveri omaga, kust fail alla laaditi (api.php installer).
rem Kopeerib uusima versiooni kausta C:\Lehemeister ja paneb toolauale ikooni. Edasi uuendab programm end ise samast serverist.
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -Command "& { $s = (Get-Content -LiteralPath '%~f0' -Raw -Encoding UTF8) -split '#POWERSHELL#'; Invoke-Expression $s[2] }"
echo.
pause
exit /b
#POWERSHELL#
$ErrorActionPreference = 'Stop'
# Vanem Windows ei paku https-i jaoks ise TLS 1.2 (varuserver).
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
# Kui serveri aadress on IP, ei vasta sertifikaat nimele: siis usaldatakse ainult selle serveri enda sertifikaati (SHA-256).
$cert = ''
if ($cert) {
    Add-Type -TypeDefinition 'public static class LehemeisterCert { public static string Pin; public static void Use(string pin) { Pin = pin; System.Net.ServicePointManager.ServerCertificateValidationCallback = Check; } static bool Check(object sender, System.Security.Cryptography.X509Certificates.X509Certificate certificate, System.Security.Cryptography.X509Certificates.X509Chain chain, System.Net.Security.SslPolicyErrors errors) { if (errors == System.Net.Security.SslPolicyErrors.None) return true; if (certificate == null) return false; using (var sha = System.Security.Cryptography.SHA256.Create()) return System.BitConverter.ToString(sha.ComputeHash(certificate.GetRawCertData())).Replace("-", "") == Pin; } }'
    [LehemeisterCert]::Use($cert)
}
$oldShare = '\\192.168.0.6\MONITOR Client Setup\Programmid\Lehemeister'
$nas = 'http://192.168.1.31/lehemeister/api.php'
Write-Host 'Lehemeister: paigaldus serverist' -ForegroundColor Cyan
# NAS-ist: sinna üles laaditud programm (Haldus -> Kasutajad -> Seaded -> Windowsi programm NAS-is, laaditakse HTTP-ga) ja uuenduste kaust.
$shares = @()
$nasVersion = ''
$nasSha = ''
try {
    $ping = Invoke-RestMethod -Uri ($nas + '?a=ping') -TimeoutSec 5
    if ($ping.update_folder) { $shares += [string]$ping.update_folder }
    if ($ping.release -and $ping.release.version) { $nasVersion = [string]$ping.release.version; $nasSha = [string]$ping.release.sha }
} catch { }
$shares += $oldShare
try {
    $running = Get-Process -Name 'Lehemeister' -ErrorAction SilentlyContinue
    if ($running) { throw 'Lehemeister on lahti. Sulge programm ja käivita paigaldus uuesti.' }

    $target = 'C:\Lehemeister'
    try { $null = [IO.Directory]::CreateDirectory($target); [IO.File]::WriteAllText((Join-Path $target '.kirjutus'), ''); Remove-Item -LiteralPath (Join-Path $target '.kirjutus') }
    catch { $target = Join-Path $env:LOCALAPPDATA 'Lehemeister'; $null = [IO.Directory]::CreateDirectory($target); Write-Host 'C:\ kausta ei saanud kirjutada, paigaldan kausta ' $target }
    $exe = Join-Path $target 'Lehemeister.exe'

    # 1) NAS-i üles laaditud Lehemeister.exe: võrgukausta ei ole vaja. Kui see ei õnnestu, proovitakse serverikaustu nagu enne.
    $installed = $false
    if ($nasVersion) {
        $temp = Join-Path $target 'Lehemeister.allalaadimine'
        try {
            Write-Host ('Server: NAS, versioon ' + $nasVersion)
            Write-Host "Laen programmi NAS-ist kausta $target (umbes 170 MB, oota) ..."
            $ProgressPreference = 'SilentlyContinue'
            Invoke-WebRequest -Uri ($nas + '?a=release_get') -OutFile $temp -UseBasicParsing
            $hash = (Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash
            if ($nasSha -and ($hash -ne $nasSha.ToUpperInvariant())) { throw 'Allalaaditud faili kontrollsumma ei klapi.' }
            Move-Item -LiteralPath $temp -Destination $exe -Force
            $installed = $true
        }
        catch {
            Write-Host ('NAS-ist laadimine ei õnnestunud (' + $_.Exception.Message + '), proovin serverikausta.') -ForegroundColor Yellow
            if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force -ErrorAction SilentlyContinue }
        }
    }

    # 2) Serverikaust: avaldusskripti uuendus.json + versioonid\X, muidu serverisse kopeeritud Lehemeister.exe (nagu programmi uuendus).
    if (-not $installed) {
        $share = $shares | Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
        if (-not $share) {
            if ($nasVersion) { throw 'Programmi ei saanud NAS-ist laadida ja serverikaust ei vasta. Ühenda arvuti ettevõtte võrku (või VPN) ja proovi uuesti.' }
            throw 'NAS-is ei ole programmi ja serverikaust ei vasta. Ühenda arvuti ettevõtte võrku (või VPN) ja proovi uuesti.'
        }
        Write-Host "Server: $share"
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
        Write-Host "Kopeerin kausta $target ..."
        Get-ChildItem -LiteralPath $source -Force | Where-Object {
            $_.Name -ne 'Logi' -and $_.Name -ne 'versioonid' -and $_.Name -ne 'uuendus.json' -and $_.Extension -ne '.pdb' -and -not $_.Name.StartsWith('.')
        } | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $target -Recurse -Force }
    }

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