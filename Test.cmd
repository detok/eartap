@echo off
setlocal
set "FX=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FX%\csc.exe" set "FX=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%FX%\csc.exe" exit /b 1
if not exist "%~dp0dist" mkdir "%~dp0dist"
"%FX%\csc.exe" /nologo /target:exe /main:EarTap.ProjectionTests /out:"%~dp0dist\ProjectionTests.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll "%~dp0src\Updater.cs" "%~dp0src\EarTap.cs" "%~dp0src\AirPlay.cs" "%~dp0tests\ProjectionTests.cs"
if errorlevel 1 exit /b 1
"%~dp0dist\ProjectionTests.exe"
exit /b %errorlevel%

