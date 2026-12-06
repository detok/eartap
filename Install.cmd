@echo off
setlocal
set "DEST=%LOCALAPPDATA%\EarTap"
call "%~dp0Build.cmd"
if errorlevel 1 (
  echo Build failed.
  pause
  exit /b 1
)
if not exist "%DEST%" mkdir "%DEST%"
copy /y "%~dp0dist\EarTap.exe" "%DEST%\EarTap.exe" >nul
if errorlevel 1 (
  echo Installation failed. Exit EarTap and retry.
  pause
  exit /b 1
)
copy /y "%~dp0LICENSE" "%DEST%\LICENSE" >nul
if errorlevel 1 (
  echo Could not copy the license.
  pause
  exit /b 1
)
powershell.exe -NoProfile -Command "$p=Join-Path ([Environment]::GetFolderPath('Programs')) 'EarTap.lnk'; $s=(New-Object -ComObject WScript.Shell).CreateShortcut($p); $s.TargetPath=Join-Path $env:LOCALAPPDATA 'EarTap\EarTap.exe'; $s.WorkingDirectory=Split-Path $s.TargetPath; $s.Save()"
if errorlevel 1 echo Start menu shortcut creation failed. You can still launch the executable in "%DEST%".
start "" "%DEST%\EarTap.exe"
