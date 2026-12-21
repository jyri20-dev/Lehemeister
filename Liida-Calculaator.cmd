@echo off
setlocal
rem 1.13.37 (kasutaja 21.12.2026): kalkulaator (Calculaator) Lehemeistri osaks, et eraldi repot ei oleks vaja.
rem Kopeerib lahtekoodi kaustast ..\Calculaator kausta Calculaator. Allikat ei muudeta, sihtkaustas midagi ei kustutata.
rem Valja jaavad: .git, valmis, valmis-litsentsiga, release, bin, obj, .vs, import-runtime, artifacts.
rem Kalkulaatori oma .gitignore tuleb kaasa: proprietaarsed ConfigData tabelid ei lahe Lehemeistri gitti.
set "SRC=%~dp0..\Calculaator"
set "DST=%~dp0Calculaator"
if not exist "%SRC%\Calculaator.sln" (
  echo Kalkulaatori kausta ei leitud: %SRC%
  pause
  exit /b 1
)
robocopy "%SRC%" "%DST%" /E /COPY:DAT /R:1 /W:1 /NP /XD .git valmis valmis-litsentsiga release bin obj .vs import-runtime artifacts
if errorlevel 8 (
  echo Kopeerimine ebaonnestus. Vaata teateid eespool.
  pause
  exit /b 1
)
echo.
echo Valmis: %DST%
echo Edasi: Build-Exe.cmd ehitab Lehemeistri ja kalkulaatori koos.
pause
exit /b 0
