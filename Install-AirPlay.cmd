@echo off
setlocal
cd /d "%~dp0"
echo EarTap AirPlay preview - exit the existing EarTap tray app first.
echo This builds a separate copy in dist and downloads Python dependencies from PyPI.
call "%~dp0Build.cmd"
if errorlevel 1 goto failed
set "AP=%~dp0dist\airplay"
if not exist "%AP%" mkdir "%AP%"
if exist "%AP%\env\Scripts\python.exe" goto packages
py -3.12 -c "import sys; assert sys.maxsize > 2**32" 2>nul
if not errorlevel 1 (
  py -3.12 -m venv "%AP%\env"
  if errorlevel 1 goto failed
  goto packages
)
set "PY=%LOCALAPPDATA%\Programs\Python\Python312\python.exe"
if not exist "%PY%" (
  echo This preview needs 64-bit Python 3.12. Install with the command below, then rerun this file.
  echo winget install -e --id Python.Python.3.12 --scope user
  goto failed
)
"%PY%" -m venv "%AP%\env"
if errorlevel 1 goto failed
:packages
set "PY=%AP%\env\Scripts\python.exe"
"%PY%" -m pip install --only-binary=:all: pyatv==0.18.0 PyAudioWPatch==0.2.12.9
if errorlevel 1 goto failed
"%PY%" -c "import pyaudiowpatch"
if errorlevel 1 goto failed
"%PY%" tests\test_airplay.py
if errorlevel 1 goto failed
copy /y "airplay\*.py" "%AP%\" >nul
if errorlevel 1 goto failed
echo Left-click EarTap and select Settings to choose your receiver.
start "" "%~dp0dist\EarTap.exe"
exit /b 0
:failed
echo Preview setup did not complete. See the error above.
pause
exit /b 1
