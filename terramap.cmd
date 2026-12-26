@echo off
setlocal
set "APP=%~dp0artifacts\gui\Terramap.Gui.exe"
if not exist "%APP%" (
  echo Terramap.Gui.exe was not found at "%APP%".
  echo Build src\Terramap.Gui and publish it to artifacts\gui first.
  exit /b 1
)

rem Windows 10 ships with the .NET Framework, but this WPF app needs the
rem Microsoft.WindowsDesktop.App 8 runtime. Prefer an already configured SDK /
rem runtime root, then the usual Program Files location, then the workspace's
rem developer runtime. The user does not need to put dotnet.exe on PATH.
set "DOTNET_CANDIDATE="
if defined DOTNET_ROOT if exist "%DOTNET_ROOT%\shared\Microsoft.WindowsDesktop.App\8.*" set "DOTNET_CANDIDATE=%DOTNET_ROOT%"
if not defined DOTNET_CANDIDATE if exist "%ProgramW6432%\dotnet\shared\Microsoft.WindowsDesktop.App\8.*" set "DOTNET_CANDIDATE=%ProgramW6432%\dotnet"
if not defined DOTNET_CANDIDATE if exist "%~dp0artifacts\gui\runtime\shared\Microsoft.WindowsDesktop.App\8.*" set "DOTNET_CANDIDATE=%~dp0artifacts\gui\runtime"
if not defined DOTNET_CANDIDATE if exist "%TEMP%\terramap-research\dotnet-sdk\shared\Microsoft.WindowsDesktop.App\8.*" set "DOTNET_CANDIDATE=%TEMP%\terramap-research\dotnet-sdk"
if not defined DOTNET_CANDIDATE for /d %%D in ("%TEMP%\*\terramap-research\dotnet-sdk") do if exist "%%D\shared\Microsoft.WindowsDesktop.App\8.*" set "DOTNET_CANDIDATE=%%D"

if not defined DOTNET_CANDIDATE (
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\portable\runtime-check.ps1"
  exit /b 1
)

set "DOTNET_ROOT=%DOTNET_CANDIDATE%"
if defined TERRAMAP_FOREGROUND goto foreground
start "" "%APP%" %*
exit /b 0

:foreground
"%APP%" %*
exit /b %ERRORLEVEL%
