@echo off
rem Double-click to install (or update) the In-Sight Vision Suite connector for Claude.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\install.ps1" %*
echo.
pause
