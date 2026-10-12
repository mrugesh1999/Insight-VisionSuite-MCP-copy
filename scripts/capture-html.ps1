<#
.SYNOPSIS
  Renders an HTML page (job report, Quick Start panel preview) to a PNG with Microsoft Edge in headless mode.
  Used to make the screenshots in docs/images; handy for checking a job report's layout.

.EXAMPLE
  .\scripts\capture-html.ps1 -Html .\ui\quick-start.html -Out .\docs\images\quick-start.png -Width 760 -Height 1000 -Hash screenshot
#>
param(
    [Parameter(Mandatory = $true)][string]$Html,
    [Parameter(Mandatory = $true)][string]$Out,
    [int]$Width = 1100,
    [int]$Height = 1400,
    [string]$Hash = ''
)
$ErrorActionPreference = 'Stop'
$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { throw 'Microsoft Edge was not found.' }
$url = ([Uri](Resolve-Path $Html).Path).AbsoluteUri
if ($Hash) { $url += '#' + $Hash }
$outFull = [IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force (Split-Path $outFull) | Out-Null
$profile = Join-Path $env:TEMP 'isvs-mcp-edge-capture'
# Windows PowerShell does not quote Start-Process arguments, so paths with spaces are quoted here
$argLine = "--headless=new --disable-gpu --hide-scrollbars --no-first-run `"--user-data-dir=$profile`" " +
           "--window-size=$Width,$Height `"--screenshot=$outFull`" `"$url`""
Start-Process -FilePath $edge -ArgumentList $argLine -Wait -NoNewWindow
if (-not (Test-Path $outFull)) { throw "Edge did not write $outFull" }
Write-Host "Wrote $outFull"
