@echo off
chcp 65001 >nul
setlocal
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "%~dp0build-release.ps1"
set "BUILD_RESULT=%ERRORLEVEL%"
if /I not "%~1"=="--no-pause" pause
exit /b %BUILD_RESULT%
