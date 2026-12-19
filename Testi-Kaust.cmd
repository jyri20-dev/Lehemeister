@echo off
rem Lehemeister: testirezhiim ilma aknata (1.13.30). Lohista kaust selle faili peale.
rem Iga PDF, DXF ja DWG laheb labi Painutuse ja Jooniste puhastaja sammude; sisendkausta ei muudeta.
setlocal
cd /d "%~dp0"
if "%~1"=="" (
  echo Lohista kaust selle faili peale.
  pause
  exit /b 1
)
for /f %%i in ('powershell -NoProfile -Command "Get-Date -Format yyyyMMdd-HHmmss"') do set STAMP=%%i
if not exist Logi mkdir Logi
dotnet run --project DxfSorter.Checks -c Release -- --batch "%~1" "Logi\batch-%STAMP%.jsonl"
echo.
echo Raport: Logi\batch-%STAMP%.jsonl
pause
