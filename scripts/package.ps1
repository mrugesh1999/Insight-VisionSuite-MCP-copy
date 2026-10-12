<#
.SYNOPSIS
  Builds the release files into .\dist:
    insight-vision-suite-<version>.mcpb             Claude Desktop extension - double-click to install
    insight-vision-suite-mcp-<version>-windows.zip  program + install.cmd (Claude Desktop and Claude Code), docs
#>
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$repo = Split-Path -Parent $here
$dist = Join-Path $repo 'dist'
$bin = Join-Path $repo 'bin'

& (Join-Path $repo 'build.ps1') -OutDir $bin
$exe = Join-Path $bin 'isvs-mcp.exe'
$version = (& $exe --version).Trim()
New-Item -ItemType Directory -Force $dist | Out-Null
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

function New-Zip($path, $entries) {
    if (Test-Path $path) { Remove-Item $path -Force }
    $zip = [IO.Compression.ZipFile]::Open($path, 'Create')
    try {
        foreach ($e in $entries.GetEnumerator()) {
            # entry names use forward slashes, as zip readers expect
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $e.Value, $e.Key.Replace('\', '/'), 'Optimal') | Out-Null
        }
    } finally { $zip.Dispose() }
    Write-Host "Wrote $path ($([math]::Round((Get-Item $path).Length / 1KB)) KB)"
}

# Claude Desktop extension (.mcpb = zip with manifest.json at the root)
$manifest = Get-Content (Join-Path $repo 'packaging\manifest.json') -Raw | ConvertFrom-Json
$manifest.version = $version
$manifestFile = Join-Path $env:TEMP 'isvs-mcp-manifest.json'
# UTF-8 without a byte-order mark: Claude Desktop reads the manifest as plain JSON
[IO.File]::WriteAllText($manifestFile, ($manifest | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding $false))
$mcpb = [ordered]@{
    'manifest.json'               = $manifestFile
    'icon.png'                    = (Join-Path $repo 'packaging\icon.png')
    'server/isvs-mcp.exe'         = $exe
    'server/isvs-mcp.exe.config'  = "$exe.config"
}
New-Zip (Join-Path $dist "insight-vision-suite-$version.mcpb") $mcpb

# program + installer for Claude Desktop and Claude Code
$files = [ordered]@{
    'isvs-mcp.exe'          = $exe
    'isvs-mcp.exe.config'   = "$exe.config"
    'install.cmd'           = (Join-Path $repo 'install.cmd')
    'scripts/install.ps1'   = (Join-Path $repo 'scripts\install.ps1')
    'scripts/uninstall.ps1' = (Join-Path $repo 'scripts\uninstall.ps1')
    'README.md'             = (Join-Path $repo 'README.md')
}
Get-ChildItem (Join-Path $repo 'docs') -Filter *.md | ForEach-Object { $files["docs/$($_.Name)"] = $_.FullName }
New-Zip (Join-Path $dist "insight-vision-suite-mcp-$version-windows.zip") $files
