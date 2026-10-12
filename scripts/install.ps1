<#
.SYNOPSIS
  Installs the connector from the source code: builds isvs-mcp.exe with the C# compiler that ships with Windows, then
  runs "isvs-mcp.exe --install" (per-user install, adds it to Claude Desktop and Claude Code, checks the PC).
  The release download does not need this script: its install.cmd runs the program directly.

.PARAMETER NoRegister
  Install and check, but do not change the Claude Desktop / Claude Code configuration.
#>
[CmdletBinding()]
param([switch]$NoRegister)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$repo = Split-Path -Parent $here
$staging = Join-Path $env:TEMP ('isvs-mcp-build-' + [Guid]::NewGuid().ToString('N'))

Write-Host 'Building the connector from source...' -ForegroundColor Yellow
& (Join-Path $repo 'build.ps1') -OutDir $staging
$installArgs = @('--install')
if ($NoRegister) { $installArgs += '--no-register' }
& (Join-Path $staging 'isvs-mcp.exe') @installArgs
$code = $LASTEXITCODE
Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
exit $code
