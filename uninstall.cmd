@echo off
setlocal
title Claude usage widget - uninstall
taskkill /im ClaudeUsageWidget.exe /f >nul 2>nul
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v ClaudeUsageWidget /f >nul 2>nul
rem Give Windows a moment to let go of the files.
ping -n 3 127.0.0.1 >nul
rmdir /s /q "%LOCALAPPDATA%\Programs\ClaudeUsageWidget" 2>nul
rmdir /s /q "%LOCALAPPDATA%\ClaudeUsageWidget" 2>nul
echo The widget, its settings and its log are removed.
pause
