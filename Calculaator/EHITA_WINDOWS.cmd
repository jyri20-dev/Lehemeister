@echo off
setlocal
cd /d "%~dp0"
echo TESTVERSIOON: litsentsikontroll on valja lulitatud (ainult enda katsetamiseks).
echo Teistele jagamiseks ehita EHITA_LITSENTSIGA_WINDOWS.cmd abil.
where dotnet >nul 2>nul
if errorlevel 1 (
  echo Vajalik on Microsoft .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0
  pause
  exit /b 1
)
dotnet publish "src\Calculaator.App\Calculaator.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o "valmis\Calculaator"
if errorlevel 1 (
  echo Ehitamine ebaonnestus. Vaata veateadet eespool.
  pause
  exit /b 1
)
dotnet publish "src\Calculaator.Server\Calculaator.Server.csproj" -c Release -r win-x64 --self-contained true -o "valmis\Calculaator\ServerTools\App"
if errorlevel 1 (
  echo Serveri ehitamine ebaonnestus. Vaata veateadet eespool.
  pause
  exit /b 1
)
echo Valmis testversioon (ilma litsentsikontrollita): %~dp0valmis\Calculaator\Calculaator.exe
echo Olemasoleva programmi andmeid ega konfiguratsiooni see skript ei kirjuta ule.
pause
