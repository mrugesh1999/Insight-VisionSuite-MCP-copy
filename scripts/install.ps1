<#
.SYNOPSIS
  One-step install of the In-Sight Vision Suite connector for Claude (Claude Desktop and Claude Code).

.DESCRIPTION
  1. Uses the prebuilt isvs-mcp.exe next to this script (release download) or builds it from source (repo clone).
  2. Copies it to %LOCALAPPDATA%\Programs\insight-vision-suite-mcp.
  3. Adds it to Claude Desktop (claude_desktop_config.json, a backup is kept) and, if the claude CLI is installed, to Claude Code.
  4. Checks this PC: Vision Suite, In-Sight 26.2 editor and emulator, workspace folders.
  Run it again any time to update. Nothing is sent anywhere; everything stays on this PC.

.PARAMETER NoRegister
  Install and check, but do not change the Claude Desktop / Claude Code configuration.
#>
[CmdletBinding()]
param([switch]$NoRegister)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$repo = Split-Path -Parent $here
$target = Join-Path $env:LOCALAPPDATA 'Programs\insight-vision-suite-mcp'
$exe = Join-Path $target 'isvs-mcp.exe'

function Step($text) { Write-Host ''; Write-Host "== $text" -ForegroundColor Yellow }

Write-Host 'In-Sight Vision Suite connector for Claude - installer' -ForegroundColor Yellow

# 1. the program: prebuilt (release zip) or built from source (repo)
Step 'Getting the program'
$prebuilt = @((Join-Path $repo 'isvs-mcp.exe'), (Join-Path $here 'isvs-mcp.exe')) | Where-Object { Test-Path $_ } | Select-Object -First 1
$staging = Join-Path $env:TEMP ('isvs-mcp-build-' + [Guid]::NewGuid().ToString('N'))
if ($prebuilt) {
    New-Item -ItemType Directory -Force $staging | Out-Null
    Copy-Item $prebuilt $staging
    if (Test-Path "$prebuilt.config") { Copy-Item "$prebuilt.config" $staging }
    Write-Host "Using the prebuilt $prebuilt"
} elseif (Test-Path (Join-Path $repo 'build.ps1')) {
    & (Join-Path $repo 'build.ps1') -OutDir $staging
} else {
    throw 'Neither isvs-mcp.exe nor build.ps1 was found next to this installer.'
}

# 2. install
Step "Installing to $target"
New-Item -ItemType Directory -Force $target | Out-Null
if (Test-Path $exe) {
    try { [IO.File]::Open($exe, 'Open', 'ReadWrite', 'None').Close() }
    catch { throw 'The connector is running (Claude has it open). Quit Claude Desktop from the system tray (right-click the Claude icon > Quit) and close Claude Code, then run the installer again.' }
}
Copy-Item (Join-Path $staging 'isvs-mcp.exe*') $target -Force
Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "Installed $exe (version $(& $exe --version))"

# 3. register with the Claude apps
if ($NoRegister) {
    Step 'Skipping Claude registration (-NoRegister)'
} else {
    Step 'Adding it to Claude Desktop'
    & $exe --register-claude-desktop

    Step 'Adding it to Claude Code'
    $claude = Get-Command claude -ErrorAction SilentlyContinue
    if ($claude) {
        $env:CLAUDECODE = $null
        & claude mcp remove --scope user insight-vision-suite 2>$null | Out-Null
        & claude mcp add --scope user insight-vision-suite -- $exe
        if ($LASTEXITCODE -eq 0) { Write-Host 'Added to Claude Code (all projects).' } else { Write-Host 'Could not add it to Claude Code automatically; run: claude mcp add --scope user insight-vision-suite -- "' + $exe + '"' }
    } else {
        Write-Host 'Claude Code (the claude command) is not installed - skipped. Claude Desktop is enough.'
    }
}

# 4. check this PC
Step 'Checking this PC'
& $exe --doctor

Write-Host ''
Write-Host 'Done.' -ForegroundColor Green
Write-Host 'Next: quit Claude Desktop from the system tray and open it again, start a new chat and type:  quick start'
