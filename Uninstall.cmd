@echo off
setlocal
echo Exit EarTap using its tray menu before continuing.
pause
if exist "%LOCALAPPDATA%\EarTap\EarTap.exe" (
  del "%LOCALAPPDATA%\EarTap\EarTap.exe"
  if errorlevel 1 (
    echo Could not remove EarTap. Exit it and try again.
    pause
    exit /b 1
  )
)
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v EarTap /f >nul 2>&1
reg delete "HKCU\Software\EarTap" /f >nul 2>&1
powershell.exe -NoProfile -Command "$p=Join-Path ([Environment]::GetFolderPath('Programs')) 'EarTap.lnk'; Remove-Item -LiteralPath $p -ErrorAction SilentlyContinue"
if exist "%LOCALAPPDATA%\EarTap\LICENSE" del "%LOCALAPPDATA%\EarTap\LICENSE"
if exist "%LOCALAPPDATA%\EarTap" rmdir "%LOCALAPPDATA%\EarTap"
echo Removed EarTap files and preferences if accessible. Windows monitoring is unchanged.
pause
