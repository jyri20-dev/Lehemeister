@echo off
rem Vana nimi. See on TOO NAS-i pakett: uus nimi on Build-TOO-NAS.cmd (kodune: Build-KODU-NAS.cmd).
echo Vana nimi. See on TOO NAS-i pakett: uus nimi on Build-TOO-NAS.cmd (kodune: Build-KODU-NAS.cmd).
call "%~dp0Build-TOO-NAS.cmd" %*
exit /b %ERRORLEVEL%
