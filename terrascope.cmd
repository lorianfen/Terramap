@echo off
setlocal
if exist "%~dp0artifacts\gui\terrascope.exe" goto current
if exist "%~dp0artifacts\stage5\terrascope.exe" goto stage5
if exist "%~dp0artifacts\stage4\terrascope.exe" goto stage4
dotnet run --project "%~dp0src\Terramap.Cli\Terramap.Cli.csproj" -c Release --no-launch-profile -- %*
exit /b %ERRORLEVEL%

:current
"%~dp0artifacts\gui\terrascope.exe" %*
exit /b %ERRORLEVEL%

:stage5
"%~dp0artifacts\stage5\terrascope.exe" %*
exit /b %ERRORLEVEL%

:stage4
"%~dp0artifacts\stage4\terrascope.exe" %*
exit /b %ERRORLEVEL%
