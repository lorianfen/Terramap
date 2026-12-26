@echo off
chcp 65001 >nul
setlocal EnableExtensions
cd /d "%~dp0"
set "APP=%~dp0Terramap.Gui.exe"
if not exist "%APP%" (
  echo [错误] 找不到 Terramap.Gui.exe，请保持绿色版文件夹完整。
  pause
  exit /b 1
)

rem 只为界面寻找 .NET 8 Windows Desktop Runtime；找到后把 DOTNET_ROOT 指向它。
set "DOTNET_CANDIDATE="
if defined DOTNET_ROOT call :TryRoot "%DOTNET_ROOT%"
if not defined DOTNET_CANDIDATE if defined DOTNET_ROOT_X64 call :TryRoot "%DOTNET_ROOT_X64%"
if not defined DOTNET_CANDIDATE if defined ProgramW6432 call :TryRoot "%ProgramW6432%\dotnet"
if not defined DOTNET_CANDIDATE call :TryRoot "%ProgramFiles%\dotnet"
if not defined DOTNET_CANDIDATE if defined LOCALAPPDATA call :TryRoot "%LOCALAPPDATA%\Microsoft\dotnet"
if not defined DOTNET_CANDIDATE if defined USERPROFILE call :TryRoot "%USERPROFILE%\.dotnet"
if not defined DOTNET_CANDIDATE for /f "delims=" %%I in ('where dotnet.exe 2^>nul') do if not defined DOTNET_CANDIDATE call :TryRoot "%%~dpI"
if not defined DOTNET_CANDIDATE goto :missing_runtime

set "DOTNET_ROOT=%DOTNET_CANDIDATE%"
if defined TERRAMAP_FOREGROUND goto foreground
start "" "%APP%" %*
exit /b 0

:foreground
"%APP%" %*
exit /b %ERRORLEVEL%

:TryRoot
if defined DOTNET_CANDIDATE exit /b 0
if exist "%~1\shared\Microsoft.WindowsDesktop.App\8.*" if exist "%~1\shared\Microsoft.NETCore.App\8.*" set "DOTNET_CANDIDATE=%~1"
exit /b 0

:missing_runtime
if defined TERRAMAP_TEST_NO_DIALOG (
  echo [TEST] Microsoft .NET 8 Desktop Runtime x64 was not detected.
  exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0runtime-check.ps1"
exit /b 1
