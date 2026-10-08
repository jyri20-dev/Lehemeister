@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-Exe.ps1" %*
set "buildExit=%ERRORLEVEL%"
if "%buildExit%"=="0" (
  echo.
  echo Windows package created successfully.
) else (
  echo.
  echo Build failed. Read the message above.
)
pause
exit /b %buildExit%
