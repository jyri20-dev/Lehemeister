@echo off
setlocal
cd /d "%~dp0"
rem Juri 03.11: teema valvur - uued kovakodeeritud teksti/tausta varvid ja Brushes.Black/White kasutajaliideses (erandid tests\Theme.Guard\allowlist.txt)
dotnet run -c Release --project "tests\Theme.Guard\Theme.Guard.csproj"
if errorlevel 1 goto failed
dotnet run -c Release --project "tests\Update2719\Update2719.csproj"
if errorlevel 1 goto failed
dotnet run -c Release --project "tests\FinalCheck\FinalCheck.csproj"
if errorlevel 1 goto failed
dotnet run -c Release --project "tests\Update2718\Update2718.csproj"
if errorlevel 1 goto failed
dotnet run -c Release --project "tests\Machines.Config\Machines.Config.csproj"
if errorlevel 1 goto failed
dotnet run -c Release --project "tests\Licensing\Licensing.csproj"
if errorlevel 1 goto failed
dotnet run -c Release --project "tests\Runtime.Policy\Runtime.Policy.csproj"
if errorlevel 1 goto failed
rem Tume ja hele teema: teksti ja tausta kontrast (WCAG AA), DynamicResource, standardjuhtelementide stiilid (Juri 03.11)
dotnet run -c Release --project "tests\Theme.Contrast\Theme.Contrast.csproj"
if errorlevel 1 goto failed
dotnet build "src\Calculaator.Server\Calculaator.Server.csproj" -c Release
if errorlevel 1 goto failed
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "tests\Server-Integration.ps1"
if errorlevel 1 goto failed
rem Uhised tood, pakkumised, kasutusandmed, ettepanekud, jaagiladu ja nende veebivaated (vajab Node.js-i; puudumisel jaetakse vahele)
where node >nul 2>nul
if not errorlevel 1 (
  node "tests\server-projects.test.cjs"
  if errorlevel 1 goto failed
  node "tests\web-shared-views.test.cjs"
  if errorlevel 1 goto failed
  node "tests\server-feedback.test.cjs"
  if errorlevel 1 goto failed
  node "tests\web-feedback-views.test.cjs"
  if errorlevel 1 goto failed
  rem Juri 10.11: jaagiladu (server ja veebivaade)
  node "tests\server-remnants.test.cjs"
  if errorlevel 1 goto failed
  node "tests\web-remnant-views.test.cjs"
  if errorlevel 1 goto failed
)
echo Valitud koodi kontrollid labitud. Kasutajaliides tuleb kontrollida LOE_MIND_MUUDATUSED.md juhise jargi.
pause
exit /b 0
:failed
echo Kontroll ebaonnestus. Vaata veateadet eespool.
pause
exit /b 1
