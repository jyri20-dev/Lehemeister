@echo off
setlocal
cd /d "%~dp0"
findstr /C:"BEGIN PUBLIC KEY" "src\Calculaator.Infrastructure\Licensing\issuer-public-key.pem" >nul
if errorlevel 1 (
 echo Lisa generaatorist eksporditud avalik voti faili src\Calculaator.Infrastructure\Licensing\issuer-public-key.pem.
 echo Privaatvotit ei tohi programmi lisada. Prooviversiooni ehitamiseks kasuta EHITA_WINDOWS.cmd.
 pause
 exit /b 1
)
dotnet publish "src\Calculaator.App\Calculaator.csproj" -c Release -r win-x64 --self-contained true -p:RequireLicense=true -o "valmis-litsentsiga\Calculaator"
if errorlevel 1 goto failed
dotnet publish "src\Calculaator.Server\Calculaator.Server.csproj" -c Release -r win-x64 --self-contained true -p:RequireLicense=true -o "valmis-litsentsiga\Calculaator\ServerTools\App"
if errorlevel 1 goto failed
echo Valmis litsentsinoudega pakett: valmis-litsentsiga\Calculaator
pause
exit /b 0
:failed
echo Litsentsiga ehitus ebaonnestus.
pause
exit /b 1
