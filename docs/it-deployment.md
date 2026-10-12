# IT guide: In-Sight Vision Suite connector for Claude

A one-page summary for IT and security teams. The connector lets application engineers use Claude (Claude Desktop or
Claude Code) to build, test and document Cognex In-Sight jobs in In-Sight Vision Suite on their own PC.

## What it is

- **One program**, `isvs-mcp.exe` (about 0.5 MB, .NET Framework 4.8, no other dependencies), plus `isvs-mcp.exe.config`.
- **Source code** is in this repository. `build.ps1` rebuilds the identical program with the C# compiler that ships
  with Windows, so you can review and build it yourself.
- **It runs only while Claude runs it.** Claude Desktop or Claude Code starts it as a child process and talks to it
  over stdin/stdout (Model Context Protocol). There is no service, no scheduled task, no autostart and no listening
  port.

## What it does and doesn't do

| | |
|---|---|
| **Network** | None. No internet access, no telemetry, no update checks. |
| **Rights** | Runs as the signed-in user. Never needs or asks for administrator rights. |
| **Reads** | The folders the user chooses (jobs, images), the installed Cognex In-Sight files (help, versions), Vision Suite's emulator settings. |
| **Writes** | Next to the user's jobs: `Claude-Docs`, `Claude-Designs`, `Claude-Runs`, `Claude-Backups`. Its settings: `%APPDATA%\ISVS-MCP\config.json`. When installed: `%LOCALAPPDATA%\Programs\insight-vision-suite-mcp\` and the Claude configuration. |
| **Starts** | In-Sight Vision Suite, when the user asks. Documents and images the user asks to open, with their default app; never programs or scripts. `cmd.exe`, only to run `claude mcp add` during install. |
| **Controls** | Vision Suite, through Windows UI Automation (the accessibility API): the same clicks a user makes. Uses the clipboard to paste cells in Vision Suite's own format. |
| **Never** | Registry changes, drivers, code injection, elevation, editing or signing Cognex job files. In-Sight jobs are only ever saved by Vision Suite. |

**Data and Claude.** The connector keeps everything on the PC. What Claude shows and reasons about (tool results such as
text, job contents and screenshots of images) is part of the user's Claude conversation, like anything else the user
shares with Claude. It is covered by your organisation's agreement with Anthropic.

## Install

| Option | How |
|---|---|
| **Per user, no admin (recommended)** | The user opens `insight-vision-suite.mcpb` (Claude Desktop extension), or runs `install.cmd` / `isvs-mcp.exe --install` from the zip. |
| **Many PCs** | In the user's context (logon script, Intune or SCCM user deployment), run `isvs-mcp.exe --install --no-check` from a share. Exit code 0 means installed. `--no-register` only copies the program. |
| **Uninstall** | `uninstall.cmd`, or `"%LOCALAPPDATA%\Programs\insight-vision-suite-mcp\isvs-mcp.exe" --uninstall`, or Claude Desktop > *Settings > Extensions*. |

`--install` does four things:

1. Copies the program to `%LOCALAPPDATA%\Programs\insight-vision-suite-mcp`.
2. Clears the "downloaded from the internet" mark on that copy (the file's *Unblock* checkbox). This does not get around
   AppLocker, WDAC or antivirus rules.
3. Adds the server to `claude_desktop_config.json` (a backup is kept) and to Claude Code (`claude mcp add --scope user`).
4. Runs the PC check.

**Requirements:**

- Windows 10/11, with .NET Framework 4.8 (part of Windows)
- In-Sight Vision Suite 3.1 or later with the In-Sight 26.2 spreadsheet editor and emulator
- Claude Desktop or Claude Code

## Allowing it (AppLocker, WDAC, antivirus)

Pick whichever fits your policy:

1. **Sign it with the company code-signing certificate**, then allow by publisher.
   `scripts\package.ps1 -SignWith <certificate thumbprint>` builds signed release files.
2. **Allow it by hash.** Every release includes `SHA256SUMS.txt` with the hash of `isvs-mcp.exe` and of both
   downloads. The hash changes with each version.
3. **Allow it by path**: `%LOCALAPPDATA%\Programs\insight-vision-suite-mcp\isvs-mcp.exe`. For the Claude Desktop
   extension, allow the program inside Claude's extensions folder.

Endpoint protection may notice that the program automates another application's window, uses the clipboard and starts
Vision Suite. All of this is user-level, initiated by the user, and visible on screen.

Vision Suite and Claude must run at the same privilege level. Windows blocks a normal program from automating one
started with "Run as administrator".

## Claude organisation settings

If your Claude organisation restricts **desktop extensions** or **local MCP servers**, an organisation admin needs to
allow *In-Sight Vision Suite* (`insight-vision-suite`). Without the extension, the zip's `install.cmd` registers the
same program as a local MCP server.

## Verifying a download

```powershell
Get-FileHash .\insight-vision-suite.mcpb -Algorithm SHA256
```

Compare the result with `SHA256SUMS.txt` from the same release. If GitHub is blocked, the files can be shared from an
internal location; check them the same way.
