@echo off
rem Vana nimi. See on KODU NAS-i pakett: uus nimi on Build-KODU-NAS.cmd (too: Build-TOO-NAS.cmd).
echo Vana nimi. See on KODU NAS-i pakett: uus nimi on Build-KODU-NAS.cmd (too: Build-TOO-NAS.cmd).
call "%~dp0Build-KODU-NAS.cmd" %*
exit /b %ERRORLEVEL%
