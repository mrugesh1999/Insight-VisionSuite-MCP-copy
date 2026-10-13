<#
.SYNOPSIS
  Builds the release files into .\dist. The names never change (the version is in the release tag), so the README's
  install button - releases/latest/download/insight-vision-suite-setup.exe - always gets the newest:
    insight-vision-suite-setup.exe        the program itself: double-click installs it for Claude Code in the Claude
                                          desktop app (same as isvs-mcp.exe --setup)
    insight-vision-suite-mcp-windows.zip  the same program + install.cmd / uninstall.cmd and the docs, for PCs that
                                          block .exe downloads and for IT
    SHA256SUMS.txt                        checksums, for IT to verify the downloads

.PARAMETER SignWith
  Thumbprint of a code-signing certificate in your certificate store (e.g. the company's). isvs-mcp.exe is signed
  with it before packaging, so company policies that trust that publisher allow it.

.EXAMPLE
  .\scripts\package.ps1
  .\scripts\package.ps1 -SignWith 0123456789ABCDEF0123456789ABCDEF01234567
#>
[CmdletBinding()]
param([string]$SignWith)
$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$repo = Split-Path -Parent $here
$dist = Join-Path $repo 'dist'
$bin = Join-Path $repo 'bin'

& (Join-Path $repo 'build.ps1') -OutDir $bin
$exe = Join-Path $bin 'isvs-mcp.exe'
$version = (& $exe --version).Trim()

if ($SignWith) {
    $cert = Get-ChildItem Cert:\CurrentUser\My, Cert:\LocalMachine\My -CodeSigningCert | Where-Object { $_.Thumbprint -eq $SignWith } | Select-Object -First 1
    if (-not $cert) { throw "No code-signing certificate with thumbprint $SignWith in CurrentUser\My or LocalMachine\My." }
    $sig = Set-AuthenticodeSignature -FilePath $exe -Certificate $cert -TimestampServer 'http://timestamp.digicert.com' -HashAlgorithm SHA256
    if ($sig.Status -ne 'Valid') { throw "Signing failed: $($sig.StatusMessage)" }
    Write-Host "Signed isvs-mcp.exe ($($cert.Subject))"
}

foreach ($old in 'insight-vision-suite-setup.exe', 'insight-vision-suite.mcpb', 'insight-vision-suite-mcp-windows.zip', 'SHA256SUMS.txt') { Remove-Item (Join-Path $dist $old) -Force -ErrorAction SilentlyContinue }
New-Item -ItemType Directory -Force $dist | Out-Null
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

function New-Zip($path, $entries) {
    $zip = [IO.Compression.ZipFile]::Open($path, 'Create')
    try {
        foreach ($e in $entries.GetEnumerator()) {
            # entry names use forward slashes, as zip readers expect
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $e.Value, $e.Key.Replace('\', '/'), 'Optimal') | Out-Null
        }
    } finally { $zip.Dispose() }
    Write-Host "Wrote $path ($([math]::Round((Get-Item $path).Length / 1KB)) KB)"
}

# the install button's download: the program alone. Double-clicked it asks, installs itself (writing its .config) and
# adds itself to the Claude desktop app, whose Code tab loads it. (The Claude Desktop extension, .mcpb, is no longer
# built: extensions do not load in the Code tab, and a second copy would run the connector twice in chats.)
Copy-Item $exe (Join-Path $dist 'insight-vision-suite-setup.exe')
Write-Host "Wrote $(Join-Path $dist 'insight-vision-suite-setup.exe') ($([math]::Round((Get-Item $exe).Length / 1KB)) KB)"

# the same program + install.cmd / uninstall.cmd and the docs, for PCs that block .exe downloads and for IT
$files = [ordered]@{
    'isvs-mcp.exe'        = $exe
    'isvs-mcp.exe.config' = "$exe.config"
    'install.cmd'         = (Join-Path $repo 'install.cmd')
    'uninstall.cmd'       = (Join-Path $repo 'uninstall.cmd')
    'README.md'           = (Join-Path $repo 'README.md')
}
Get-ChildItem (Join-Path $repo 'docs') -Filter *.md | ForEach-Object { $files["docs/$($_.Name)"] = $_.FullName }
New-Zip (Join-Path $dist 'insight-vision-suite-mcp-windows.zip') $files

# checksums for IT (the setup file is the program itself; isvs-mcp.exe is the copy inside the zip)
$lines = @()
foreach ($f in @((Join-Path $dist 'insight-vision-suite-setup.exe'), (Join-Path $dist 'insight-vision-suite-mcp-windows.zip'), $exe)) {
    $lines += ((Get-FileHash $f -Algorithm SHA256).Hash.ToLower() + '  ' + (Split-Path $f -Leaf))
}
[IO.File]::WriteAllText((Join-Path $dist 'SHA256SUMS.txt'), ($lines -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))
Write-Host "Wrote $(Join-Path $dist 'SHA256SUMS.txt')"
Write-Host "Version $version - attach the three files in dist to the GitHub release v$version."
