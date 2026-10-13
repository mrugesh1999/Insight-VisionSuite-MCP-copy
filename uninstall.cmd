@echo off
rem Removes the In-Sight Vision Suite connector from the Claude desktop app (Code tab and chats) and from Claude Code
rem in a terminal, and deletes the installed program.
rem Your jobs, designs, reports and settings are not touched.
set "EXE=%LOCALAPPDATA%\Programs\insight-vision-suite-mcp\isvs-mcp.exe"
if exist "%EXE%" (
  "%EXE%" --uninstall
) else (
  echo The connector is not installed for this Windows user.
)
echo.
pause
