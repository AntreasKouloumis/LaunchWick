@echo off
title Build LaunchWick
cd /d "%~dp0"
rem "build.bat ci" only compiles: GitHub runs it that way to publish releases
set "CI_BUILD="
if /i "%~1"=="ci" set "CI_BUILD=1"
rem Builds LaunchWick.exe with the C# compiler that ships with Windows (.NET Framework 4.8),
rem then starts it, which installs or updates the app.
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo The C# compiler was not found. Turn on .NET Framework 4.8 in Windows Features.
  if defined CI_BUILD exit /b 1
  goto end
)
rem Close a running LaunchWick so the exe can be replaced
if not defined CI_BUILD (
  taskkill /im LaunchWick.exe >nul 2>&1
  timeout /t 2 /nobreak >nul
  taskkill /im LaunchWick.exe /f >nul 2>&1
)
rem The commit box uses WPF for its spell check; those assemblies live in the framework's WPF folder
for %%d in ("%CSC%") do set "NETDIR=%%~dpd"
"%CSC%" /nologo /target:winexe /optimize+ /win32icon:assets\LaunchWick.ico /resource:assets\icon.png,icon.png /out:LaunchWick.exe /lib:"%NETDIR%WPF" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:WindowsFormsIntegration.dll /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll src\LaunchWick.cs
if errorlevel 1 (
  echo.
  echo The build failed, see the messages above.
  if defined CI_BUILD exit /b 1
  goto end
)
if defined CI_BUILD exit /b 0
start "" "%~dp0LaunchWick.exe"
echo Built LaunchWick.exe and opened the installer.
timeout /t 2 /nobreak >nul
exit /b
:end
echo.
pause
