<#
.SYNOPSIS
  Installs the connector from the source code: builds isvs-mcp.exe with the C# compiler that ships with Windows, then
  runs "isvs-mcp.exe --install" (per-user install, adds it to the Claude desktop app, whose Code tab loads it, and
  checks the PC). Claude Code in a terminal is added only when the desktop app is not installed, or with
  -ClaudeCodeCli. The release files do not need this script: the setup file and the zip's install.cmd run the program
  directly.

.PARAMETER NoRegister
  Install and check, but do not change the Claude desktop app / Claude Code configuration.

.PARAMETER ClaudeCodeCli
  Also add it to Claude Code in a terminal (claude mcp add --scope user).

.PARAMETER Rest
  Any other installer option (--no-register, --no-check, --claude-code-cli), passed on as written - so
  install.cmd --claude-code-cli works from a source checkout too.
#>
[CmdletBinding()]
param([switch]$NoRegister, [switch]$ClaudeCodeCli, [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$repo = Split-Path -Parent $here
$staging = Join-Path $env:TEMP ('isvs-mcp-build-' + [Guid]::NewGuid().ToString('N'))

Write-Host 'Building the connector from source...' -ForegroundColor Yellow
& (Join-Path $repo 'build.ps1') -OutDir $staging
$installArgs = @('--install')
if ($NoRegister) { $installArgs += '--no-register' }
if ($ClaudeCodeCli) { $installArgs += '--claude-code-cli' }
if ($Rest) { $installArgs += $Rest }
& (Join-Path $staging 'isvs-mcp.exe') @installArgs
$code = $LASTEXITCODE
Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
exit $code
