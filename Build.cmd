@echo off
setlocal
set "FX=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FX%\csc.exe" set "FX=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%FX%\csc.exe" (
  echo Windows .NET Framework C# compiler not found.
  exit /b 1
)
if not exist "%~dp0dist" mkdir "%~dp0dist"
"%FX%\csc.exe" /nologo /target:winexe /optimize+ /platform:anycpu /out:"%~dp0dist\EarTap.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "%~dp0src\EarTap.cs"
if errorlevel 1 exit /b 1
echo Built "%~dp0dist\EarTap.exe"
