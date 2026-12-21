@echo off
setlocal
cd /d "%~dp0"
rem Kasutus:  Setup-Import.cmd                    impordimootor (PDF / pildi joonised)
rem           Setup-Import.cmd step               + STEP-tugi lehtdetailidele (OpenCascade: ~45 MB allalaadimist, ~170 MB kettale)
rem           Setup-Import.cmd step <ratastekaust>  sama ilma vorguta (pip --no-index --find-links); kui kaustas
rem                                               ImportTools\step\wheels on *.whl failid, kasutatakse neid automaatselt
set "WITH_STEP="
set "WHEELS="
if /i "%~1"=="step" set "WITH_STEP=1"
if not "%~1"=="" if not defined WITH_STEP goto usage
if defined WITH_STEP if not "%~2"=="" set "WHEELS=%~2"
if defined WITH_STEP if not defined WHEELS if exist "ImportTools\step\wheels\*.whl" set "WHEELS=%~dp0ImportTools\step\wheels"
if not exist "ImportTools\requirements.txt" (
  echo ImportTools\requirements.txt puudub. Kaivita paigaldus programmi kompileeritud kaustast.
  exit /b 1
)
if defined WITH_STEP if not exist "ImportTools\step\requirements.txt" (
  echo ImportTools\step\requirements.txt puudub. Kaivita paigaldus programmi kompileeritud kaustast.
  exit /b 1
)
if defined WHEELS if not exist "%WHEELS%\*.whl" (
  echo Ratastekaust "%WHEELS%" puudub voi selles ei ole *.whl faile.
  exit /b 1
)
set "PY_CMD="
where py >nul 2>nul
if not errorlevel 1 (
  for %%V in (3.13 3.12 3.11) do (
    py -%%V -c "import sys; sys.exit(0 if '.'.join(map(str,sys.version_info[:2])) == '%%V' else 1)" >nul 2>nul
    if not errorlevel 1 (
      set "PY_CMD=py -%%V"
      goto python_found
    )
  )
)
where python >nul 2>nul
if not errorlevel 1 (
  python -c "import sys; sys.exit(0 if (3,11) <= sys.version_info[:2] <= (3,13) else 1)" >nul 2>nul
  if not errorlevel 1 set "PY_CMD=python"
)
if not defined PY_CMD (
  echo Python 3.11, 3.12 voi 3.13 puudub. Paigalda toetatud Python ja kaivita uuesti.
  exit /b 1
)
:python_found
if not defined LOCALAPPDATA (
  echo LOCALAPPDATA kausta ei leitud.
  exit /b 1
)
set "RUNTIME=%LOCALAPPDATA%\Calculaator\import-runtime"
if not exist "%RUNTIME%\Scripts\python.exe" %PY_CMD% -m venv "%RUNTIME%"
if errorlevel 1 goto failed
set "PIP_OFFLINE="
if defined WHEELS set PIP_OFFLINE=--no-index --find-links "%WHEELS%"
"%RUNTIME%\Scripts\python.exe" -m pip install %PIP_OFFLINE% -r "ImportTools\requirements.txt"
if errorlevel 1 goto failed
"%RUNTIME%\Scripts\python.exe" -c "import ezdxf, pypdfium2, pdfminer, svgelements, matplotlib, PIL, numpy, scipy"
if errorlevel 1 goto failed
if defined WITH_STEP goto step
echo Impordimootor on valmis. Voib kohe puhastajat uuesti proovida.
exit /b 0

:step
echo STEP-tuge paigaldamine (OpenCascade)...
"%RUNTIME%\Scripts\python.exe" -m pip install %PIP_OFFLINE% -r "ImportTools\step\requirements.txt"
if errorlevel 1 goto failed_step
"%RUNTIME%\Scripts\python.exe" "ImportTools\step\worker.py" --check
if errorlevel 1 goto failed_step
echo Impordimootor ja STEP-tugi on valmis. Voib kohe STEP-faile importida.
exit /b 0

:usage
echo Kasutus: Setup-Import.cmd [step [ratastekaust]]
exit /b 2

:failed
echo Impordimootori paigaldamine ebaonnestus. Vaata ylal olevat veateadet.
exit /b 1

:failed_step
echo STEP-toe paigaldamine ebaonnestus. Vaata ylal olevat veateadet. Impordimootor ise on paigaldatud.
exit /b 1
