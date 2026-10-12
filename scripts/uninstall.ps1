<#
.SYNOPSIS
  Removes the In-Sight Vision Suite connector from Claude Desktop and Claude Code and deletes the installed program.
  Your jobs, designs, reports and the settings file (%APPDATA%\ISVS-MCP\config.json) are left untouched.
#>
$ErrorActionPreference = 'Continue'
$target = Join-Path $env:LOCALAPPDATA 'Programs\insight-vision-suite-mcp'
$exe = Join-Path $target 'isvs-mcp.exe'
if (Test-Path $exe) { & $exe --unregister-claude-desktop }
$claude = Get-Command claude -ErrorAction SilentlyContinue
if ($claude) { $env:CLAUDECODE = $null; & claude mcp remove --scope user insight-vision-suite }
try { Remove-Item $target -Recurse -Force -ErrorAction Stop; Write-Host "Removed $target" }
catch { Write-Host "Could not delete $target (quit Claude Desktop first): $($_.Exception.Message)" }
Write-Host 'If you installed the Claude Desktop extension (.mcpb), remove it in Claude Desktop: Settings > Extensions.'
