@echo off
rem Double-click to install (or update) the In-Sight Vision Suite connector for Claude.
rem Installs for the current Windows user only: no administrator rights, nothing outside your user profile.
if exist "%~dp0isvs-mcp.exe" (
  rem release download: the program installs itself
  "%~dp0isvs-mcp.exe" --install %*
) else (
  rem source code: build the program with the compiler built into Windows, then install it
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\install.ps1" %*
)
echo.
pause
