<#
.SYNOPSIS
  Compiles the In-Sight Vision Suite connector for Claude (isvs-mcp.exe) with the C# compiler that ships with
  Windows (.NET Framework 4.x). No Visual Studio, SDK, Python or Node install is needed.

.EXAMPLE
  .\build.ps1                 # builds .\bin\isvs-mcp.exe
  .\build.ps1 -OutDir C:\x    # builds somewhere else
#>
[CmdletBinding()]
param(
    [string]$OutDir
)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
if (-not $OutDir) { $OutDir = Join-Path $here 'bin' }

$csc = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) { throw 'The .NET Framework 4.x C# compiler (csc.exe) was not found. Enable .NET Framework 4.8 in Windows Features.' }

$wpf = Join-Path (Split-Path $csc) 'WPF'
$uia = @('UIAutomationClient.dll', 'UIAutomationTypes.dll', 'WindowsBase.dll') | ForEach-Object {
    $p = Join-Path $wpf $_
    if (-not (Test-Path $p)) { throw "Missing $p (.NET Framework WPF assemblies are required for Vision Suite automation)." }
    "/reference:$p"
}

New-Item -ItemType Directory -Force $OutDir | Out-Null
$exe = Join-Path $OutDir 'isvs-mcp.exe'
if (Test-Path $exe) {
    try { [IO.File]::Open($exe, 'Open', 'ReadWrite', 'None').Close() }
    catch { throw "$exe is in use - Claude is probably running it. Quit Claude Desktop (system tray > Quit) or close Claude Code, then build again." }
}

$src = Get-ChildItem (Join-Path $here 'src') -Filter *.cs | ForEach-Object { $_.FullName }
# Guides (docs\*.md) and the in-chat Quick Start panel (ui\*.html) are embedded, so the exe is self-contained.
$resources = @()
$resources += Get-ChildItem (Join-Path $here 'docs') -Filter *.md | ForEach-Object { "/resource:$($_.FullName),IsvsMcp.docs.$($_.Name)" }
$resources += Get-ChildItem (Join-Path $here 'ui') -Filter *.html | ForEach-Object { "/resource:$($_.FullName),IsvsMcp.ui.$($_.Name)" }
$resources += Get-ChildItem (Join-Path $here 'ui/assets') -File | Where-Object { $_.Extension -in '.css', '.png', '.svg' } | ForEach-Object { "/resource:$($_.FullName),IsvsMcp.assets.$($_.Name)" }
# The reference library: curated cards and camera / lens / light data.
$resources += Get-ChildItem (Join-Path $here 'docs/reference') -Filter *.md -ErrorAction SilentlyContinue | ForEach-Object { "/resource:$($_.FullName),IsvsMcp.reference.$($_.Name)" }
$resources += Get-ChildItem (Join-Path $here 'docs/reference/data') -Filter *.json -ErrorAction SilentlyContinue | ForEach-Object { "/resource:$($_.FullName),IsvsMcp.refdata.$($_.Name)" }
# Application graphs: the spine, type overlays, the route index and add-on blocks (flat folder, unique names).
$resources += Get-ChildItem (Join-Path $here 'docs/reference/graphs') -Filter *.json -ErrorAction SilentlyContinue | ForEach-Object { "/resource:$($_.FullName),IsvsMcp.graphs.$($_.Name)" }
# The plan self-test data (--selftest plans), so the exe can check itself outside the repo too.
$resources += Get-ChildItem (Join-Path $here 'tests/plans') -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -in '.json', '.txt' } | ForEach-Object { "/resource:$($_.FullName),IsvsMcp.plantests.$($_.Name)" }
$resources += Get-ChildItem (Join-Path $here 'tests/plans/replay') -Filter *.jsonl -ErrorAction SilentlyContinue | ForEach-Object { "/resource:$($_.FullName),IsvsMcp.plantests.replay.$($_.Name)" }

$cscArgs = @(
    '/nologo', '/target:exe', '/platform:anycpu', '/optimize+', '/codepage:65001', '/utf8output',
    "/out:$exe",
    '/reference:System.dll', '/reference:System.Core.dll', '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll',
    '/reference:System.Management.dll', '/reference:Microsoft.VisualBasic.dll', '/reference:System.IO.Compression.dll', '/reference:System.IO.Compression.FileSystem.dll'
) + $resources + $uia + $src

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "Build failed (csc exit code $LASTEXITCODE)." }

# Opt in to long path support (OneDrive project folders can get deep).
@'
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <startup>
    <supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.6.2" />
  </startup>
  <runtime>
    <AppContextSwitchOverrides value="Switch.System.IO.UseLegacyPathHandling=false;Switch.System.IO.BlockLongPaths=false" />
  </runtime>
</configuration>
'@ | Set-Content -Path "$exe.config" -Encoding UTF8

Write-Host "Built $exe"

