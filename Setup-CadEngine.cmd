@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Setup-CadEngine.ps1"
set "setupExit=%ERRORLEVEL%"
echo.
pause
exit /b %setupExit%
