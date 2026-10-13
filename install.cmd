@echo off
rem Double-click to install (or update) the In-Sight Vision Suite connector for the Claude desktop app (Code tab).
rem Installs for the current Windows user only: no administrator rights, nothing outside your user profile.
rem Claude Code in a terminal is added only when the desktop app is not installed, or with --claude-code-cli
rem (release zip: run "install.cmd --claude-code-cli" in a command prompt).
if exist "%~dp0isvs-mcp.exe" (
  rem release download: the program installs itself
  "%~dp0isvs-mcp.exe" --install %*
) else (
  rem source code: build the program with the compiler built into Windows, then install it
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\install.ps1" %*
)
echo.
pause
