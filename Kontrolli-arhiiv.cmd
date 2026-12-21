@echo off
rem Lehemeister: arhiivi partiikontroll (1.13.46). Loeb kausta joonised (PDF, DXF, DWG, IGES) ainult lugemiseks ja kirjutab aruande.
rem Kasutus: Kontrolli-arhiiv.cmd [kaust]   (vaikimisi Z:\). Aruanne: Toolaud\lehemeister-arhiiv.jsonl
setlocal
set "KAUST=%~1"
if "%KAUST%"=="" set "KAUST=Z:\"
rem Lopus olev \ enne jutumarki rikub argumendi: lisa punkt.
if "%KAUST:~-1%"=="\" set "KAUST=%KAUST%."
set "ARUANNE=%USERPROFILE%\Desktop\lehemeister-arhiiv.jsonl"
cd /d "%~dp0"
dotnet run --project DxfSorter.Checks -c Release -- --batch "%KAUST%" "%ARUANNE%"
echo.
echo Aruanne: %ARUANNE%
pause
