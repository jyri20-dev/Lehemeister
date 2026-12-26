@echo off
setlocal
rem TOO NAS (tool, 192.168.1.31): Lehemeistri NAS-i pakett. Ehitab Build-Nas.ps1. Tulemus: artifacts\PAIGALDA\TOO-NAS_Lehemeister-<versioon>.spk
rem Paigaldus: DSM, Paketikeskus, Kasitsi paigaldamine, vali .spk (paigalda peale, ara eemalda vana).
echo ============================================================
echo   TOO NAS-i pakett  -  paigalda TOOL olevasse NAS-i (192.168.1.31)
echo   Koduse NAS-i jaoks kaivita Build-KODU-NAS.cmd
echo ============================================================
echo.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-Nas.ps1" %*
set "buildExit=%ERRORLEVEL%"
if not "%buildExit%"=="0" (
  echo.
  echo Ehitus ebaonnestus. Loe teadet ulal.
  pause
  exit /b %buildExit%
)
rem Valmis pakett kopeeritakse selge nimega kausta artifacts\PAIGALDA, et oleks naha, kumba NAS-i see kaib.
set "LM_ROOT=%~dp0"
set "LM_LIKE=NAS-*"
set "LM_PREFIX=TOO-NAS_"
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "$a = Join-Path $env:LM_ROOT 'artifacts'; $f = Get-ChildItem -LiteralPath $a -Recurse -Filter '*.spk' | Where-Object { $_.Directory.Name -like $env:LM_LIKE } | Sort-Object LastWriteTime -Descending | Select-Object -First 1; if (-not $f) { exit 3 }; $d = Join-Path $a 'PAIGALDA'; $null = New-Item -ItemType Directory -Force -Path $d; $t = Join-Path $d ($env:LM_PREFIX + $f.Name); Copy-Item -LiteralPath $f.FullName -Destination $t -Force; Write-Host ''; Write-Host ('PAIGALDA: ' + $t) -ForegroundColor Green"
if errorlevel 1 (
  echo.
  echo Pakett on valmis, aga selge nimega koopiat ei tehtud. Paketi asukoht on real "SPK:" ulal.
)
echo.
echo   TOO NAS-i pakett  -  paigalda TOOL olevasse NAS-i (192.168.1.31)
pause
exit /b 0
