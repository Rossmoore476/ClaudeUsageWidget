@echo off
setlocal
cd /d "%~dp0"
title Claude usage widget - install

where dotnet >nul 2>nul
if errorlevel 1 goto nosdk
dotnet --list-sdks | findstr /b "10. 11. 12." >nul
if errorlevel 1 goto nosdk

rem Close a running copy so its files can be replaced.
taskkill /im ClaudeUsageWidget.exe /f >nul 2>nul

set "TARGET=%LOCALAPPDATA%\Programs\ClaudeUsageWidget"
echo Building...
dotnet publish ClaudeUsageWidget.csproj -c Release --nologo -v minimal -o "%TARGET%"
if errorlevel 1 goto failed

echo.
echo Installed to %TARGET%
start "" "%TARGET%\ClaudeUsageWidget.exe" %*
echo The widget is starting. Look to the left of the system tray.
echo.
pause
exit /b 0

:nosdk
echo This needs the .NET 10 SDK, which isn't installed. To get it, run:
echo.
echo     winget install Microsoft.DotNet.SDK.10
echo.
echo Then open install.cmd again.
echo.
pause
exit /b 1

:failed
echo.
echo The build didn't finish. Copy the red lines above to Claude to get it fixed.
echo.
pause
exit /b 1
