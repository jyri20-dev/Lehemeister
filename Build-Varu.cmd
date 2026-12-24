@echo off
setlocal
rem Lehemeistri varuserver kodu Synology NAS-i jaoks (.spk). Tulemus: artifacts\Varu-<versioon>\Lehemeister-varuserver-<versioon>.spk
rem Port on 53492. Teine port: Build-Varu.cmd -Port 50000. Paigaldamisel kleebi voti (too NAS: Haldus, Seaded, Varu-NAS, Loo voti).
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-Varu.ps1" %*
set "buildExit=%ERRORLEVEL%"
if "%buildExit%"=="0" (
  echo.
  echo Backup server package created successfully.
) else (
  echo.
  echo Build failed. Read the message above.
)
pause
exit /b %buildExit%
