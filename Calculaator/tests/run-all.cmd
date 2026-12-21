@echo off
rem Builds the solution and runs every test suite. Exit code 0 only when the build and all suites pass.
rem Usage: tests\run-all.cmd [Release or Debug]   (default Release)
rem Nesting.Quality (about 2 min) and Nesting.Responsiveness are timing-sensitive and run last; on a loaded machine
rem their time limits can be missed.
rem Licensing, Runtime.Policy, LicenseServer, Update2718 and Update2719 are headless and safe: temporary folders only (Licensing: DPAPI machine scope in a
rem temporary folder, and it proves the user's registry key HKCU\Software\Calculaator\Trial is not touched; Runtime.Policy: a child process in a 1 GB job).
rem Nesting.Benchmark is a measurement, not a test: dotnet run -c Release --project tests\Nesting.Benchmark -- 240
setlocal EnableDelayedExpansion
set "CONFIG=%~1"
if "%CONFIG%"=="" set "CONFIG=Release"
set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
cd /d "%~dp0.."

"%DOTNET%" build Calculaator.sln -c %CONFIG% -nologo -v q -m:1 -p:UseSharedCompilation=false
if !errorlevel! neq 0 (
  echo.
  echo BUILD FAILED
  exit /b 1
)

set "FAILED="
for %%T in (Nesting.Regression Input.Regression DrawingPrep.Regression CutTime.Calibration Monitor.Export Monitor.Api CuttingParameters Machines.Config Web.TwinLine HumanFactor FinalCheck Batches Workspace Settings.Package Config.Upgrade Quote.History Shared.Projects Licensing Runtime.Policy Theme.Contrast LicenseServer Update2718 Update2719 Step.Import Ui.Smoke Nesting.Quality Nesting.Responsiveness) do (
  echo.
  echo ===== %%T =====
  "%DOTNET%" run --no-build -c %CONFIG% --project tests\%%T
  rem An unhandled exception gives a negative exit code, which "if errorlevel 1" would miss.
  if !errorlevel! neq 0 (
    echo FAILED: %%T, exit code !errorlevel!
    set "FAILED=!FAILED! %%T"
  )
)

rem 2.7.30 (E4): joonisepuhastaja teegi teenustaseme kontrollid (ilma WPF-ita; sama komplekt jookseb ka korrastaja repos)
echo.
echo ===== DrawingPrep.Regression: cleaner-checks =====
"%DOTNET%" run --no-build -c %CONFIG% --project tests\DrawingPrep.Regression -- --cleaner-checks
if !errorlevel! neq 0 (
  echo FAILED: DrawingPrep.Regression cleaner-checks, exit code !errorlevel!
  set "FAILED=!FAILED! DrawingPrep.Regression-cleaner-checks"
)

rem Juri 03.11: teema valvur (vaated ja kood: kovakodeeritud teksti/tausta varvid, Brushes.Black/White, puuduvad teema votmed).
rem Ei ole lahenduses (Calculaator.sln), seega ehitab ise; loeb ainult lahtekoodi.
echo.
echo ===== Theme.Guard =====
"%DOTNET%" run -c %CONFIG% --project tests\Theme.Guard
if !errorlevel! neq 0 (
  echo FAILED: Theme.Guard, exit code !errorlevel!
  set "FAILED=!FAILED! Theme.Guard"
)

rem Document geometry/scale/metadata/export checks; Ui.Smoke above includes its document sections once.
echo.
echo ===== DrawingPrep.Regression: document-checks =====
"%DOTNET%" run --no-build -c %CONFIG% --project tests\DrawingPrep.Regression -- --document-checks
if !errorlevel! neq 0 (
  echo FAILED: DrawingPrep.Regression document-checks, exit code !errorlevel!
  set "FAILED=!FAILED! DrawingPrep.Regression-document-checks"
)

echo.
if defined FAILED (
  echo FAILED SUITES:!FAILED!
  exit /b 1
)
rem Source-role fidelity and selected-data loss regressions are part of the full suite.
echo.
echo ===== DrawingPrep.Regression: role-checks =====
"%DOTNET%" run --no-build -c %CONFIG% --project tests\DrawingPrep.Regression -- --role-checks
if !errorlevel! neq 0 (
  echo FAILED: DrawingPrep.Regression role-checks, exit code !errorlevel!
  exit /b 1
)
echo ALL SUITES PASSED
exit /b 0
