@echo off
chcp 65001 >nul
call "%~dp0build-release.bat" --no-pause
if errorlevel 1 (pause & exit /b 1)
start "" "%~dp0YoutubePIPv3.exe"
