@echo off
setlocal
rem Lehemeister veebiversioon Synology NAS-i paketiks (.spk). Tulemus: artifacts\NAS-<versioon>\Lehemeister-<versioon>.spk
rem Paigaldus: DSM > Paketikeskus > Kasitsi paigaldamine > vali .spk. Seejarel ava http://<NAS>/lehemeister/
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-Nas.ps1" %*
set "buildExit=%ERRORLEVEL%"
if "%buildExit%"=="0" (
  echo.
  echo NAS package created successfully.
) else (
  echo.
  echo Build failed. Read the message above.
)
pause
exit /b %buildExit%
