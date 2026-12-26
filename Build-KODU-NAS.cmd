@echo off
setlocal
rem KODU NAS (kodune server, port 53492): Lehemeistri koduse serveri pakett. Ehitab Build-Varu.ps1. Tulemus: artifacts\PAIGALDA\KODU-NAS_Lehemeister-varuserver-<versioon>.spk
rem Teine port: Build-KODU-NAS.cmd -Port 50000. Paigaldus: DSM, Paketikeskus, Kasitsi paigaldamine (paigalda peale, ara eemalda vana).
echo ============================================================
echo   KODU NAS-i pakett  -  paigalda KODUSESSE NAS-i (port 53492)
echo   Too NAS-i jaoks kaivita Build-TOO-NAS.cmd
echo ============================================================
echo.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-Varu.ps1" %*
set "buildExit=%ERRORLEVEL%"
if not "%buildExit%"=="0" (
  echo.
  echo Ehitus ebaonnestus. Loe teadet ulal.
  pause
  exit /b %buildExit%
)
rem Valmis pakett kopeeritakse selge nimega kausta artifacts\PAIGALDA, et oleks naha, kumba NAS-i see kaib.
set "LM_ROOT=%~dp0"
set "LM_LIKE=Varu-*"
set "LM_PREFIX=KODU-NAS_"
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "$a = Join-Path $env:LM_ROOT 'artifacts'; $f = Get-ChildItem -LiteralPath $a -Recurse -Filter '*.spk' | Where-Object { $_.Directory.Name -like $env:LM_LIKE } | Sort-Object LastWriteTime -Descending | Select-Object -First 1; if (-not $f) { exit 3 }; $d = Join-Path $a 'PAIGALDA'; $null = New-Item -ItemType Directory -Force -Path $d; $t = Join-Path $d ($env:LM_PREFIX + $f.Name); Copy-Item -LiteralPath $f.FullName -Destination $t -Force; Write-Host ''; Write-Host ('PAIGALDA: ' + $t) -ForegroundColor Green"
if errorlevel 1 (
  echo.
  echo Pakett on valmis, aga selge nimega koopiat ei tehtud. Paketi asukoht on real "SPK:" ulal.
)
echo.
echo   KODU NAS-i pakett  -  paigalda KODUSESSE NAS-i (port 53492)
pause
exit /b 0
