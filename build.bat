@echo off
title Build LaunchWick
cd /d "%~dp0"
rem Builds LaunchWick.exe with the C# compiler that ships with Windows (.NET Framework 4.8),
rem then starts it, which installs or updates the app.
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo The C# compiler was not found. Turn on .NET Framework 4.8 in Windows Features.
  goto end
)
rem Close a running LaunchWick so the exe can be replaced
taskkill /im LaunchWick.exe >nul 2>&1
timeout /t 2 /nobreak >nul
taskkill /im LaunchWick.exe /f >nul 2>&1
rem The commit box uses WPF for its spell check; those assemblies live in the framework's WPF folder
for %%d in ("%CSC%") do set "NETDIR=%%~dpd"
"%CSC%" /nologo /target:winexe /optimize+ /win32icon:assets\LaunchWick.ico /out:LaunchWick.exe /lib:"%NETDIR%WPF" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:WindowsFormsIntegration.dll /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll src\LaunchWick.cs
if errorlevel 1 (
  echo.
  echo The build failed, see the messages above.
  goto end
)
start "" "%~dp0LaunchWick.exe"
echo Built LaunchWick.exe and opened the installer.
timeout /t 2 /nobreak >nul
exit /b
:end
echo.
pause
