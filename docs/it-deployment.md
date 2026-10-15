# IT guide: In-Sight Vision Suite connector for Claude

A one-page summary for IT and security teams. The connector lets application engineers use Claude (Claude Code in the
Claude desktop app) to build, test and document Cognex In-Sight jobs in In-Sight Vision Suite on their own PC.

## What it is

- **One program**, `isvs-mcp.exe` (about 0.5 MB, .NET Framework 4.8, no other dependencies), plus `isvs-mcp.exe.config`.
  The download `insight-vision-suite-setup.exe` is the same program under another name.
- **Source code** is in this repository. `build.ps1` rebuilds the identical program with the C# compiler that ships
  with Windows, so you can review and build it yourself.
- **It runs only while Claude runs it.** The Claude desktop app (its Code tab and chats), or Claude Code in a terminal,
  starts it as a child process and talks to it over stdin/stdout (Model Context Protocol). There is no service, no
  scheduled task, no autostart and no listening port.

## What it does and doesn't do

| | |
|---|---|
| **Network** | No internet access, no telemetry, no update checks. The only listener is the live dashboard page on the loopback address (`http://127.0.0.1:47800/`, or the next free port up to 47819): other PCs cannot reach it, it refuses other host names, and it only answers the dashboard's own calls (session state, step pictures, opening a deliverable, Stop). |
| **Rights** | Runs as the signed-in user. Never needs or asks for administrator rights. |
| **Reads** | The folders the user chooses (jobs, images), the installed Cognex In-Sight files (help, versions), Vision Suite's emulator settings. |
| **Writes** | Next to the user's jobs: `Claude-Docs`, `Claude-Designs`, `Claude-Runs`, `Claude-Backups`. Its settings: `%APPDATA%\ISVS-MCP\config.json`. Its own log and caches: `%LOCALAPPDATA%\ISVS-MCP\` (`logs\` kept 14 days, `issues.md` from the report_issue tool, the reference-index cache, playback hard links). When installed: `%LOCALAPPDATA%\Programs\insight-vision-suite-mcp\` and the Claude configuration. |
| **Starts** | In-Sight Vision Suite, when the user asks. Documents and images the user asks to open, with their default app; never programs or scripts. `cmd.exe`, only during install and uninstall: to run `claude mcp add` / `remove` (Claude Code in a terminal) and to remove its own folder. |
| **Controls** | Vision Suite, through Windows UI Automation (the accessibility API): the same clicks a user makes. Uses the clipboard to paste cells in Vision Suite's own format. |
| **Never** | Registry changes, drivers, code injection, elevation, editing or signing Cognex job files. In-Sight jobs are only ever saved by Vision Suite. |

**Data and Claude.** The connector keeps everything on the PC. What Claude shows and reasons about (tool results such as
text, job contents and screenshots of images) is part of the user's Claude conversation, like anything else the user
shares with Claude. It is covered by your organisation's agreement with Anthropic.

## Install

| Option | How |
|---|---|
| **Per user, no admin (recommended)** | The user opens `insight-vision-suite-setup.exe` (the README's *Install for Claude Code* button) and presses Enter. This is the same as `isvs-mcp.exe --setup`. |
| **`.exe` downloads blocked** | `insight-vision-suite-mcp-windows.zip`: the same program plus `install.cmd` / `uninstall.cmd` and the docs. The user unzips it and runs `install.cmd`. |
| **Many PCs** | In the user's context (logon script, Intune or SCCM user deployment), run `insight-vision-suite-setup.exe --install --no-check` from a share. Exit code 0 means installed. Add `--claude-code-cli` to also add it to Claude Code in a terminal. `--no-register` only copies the program. |
| **Uninstall** | `"%LOCALAPPDATA%\Programs\insight-vision-suite-mcp\isvs-mcp.exe" --uninstall`, or `uninstall.cmd` from the zip. It removes both Claude registrations and the program; the user's files and settings stay. |

`--install` does four things:

1. Copies the program to `%LOCALAPPDATA%\Programs\insight-vision-suite-mcp`, with `isvs-mcp.exe.config` (written by the
   program when the setup file was downloaded on its own).
2. Clears the "downloaded from the internet" mark on that copy (the file's *Unblock* checkbox). This does not get around
   AppLocker, WDAC or antivirus rules.
3. Adds the server to the Claude desktop app's `claude_desktop_config.json` (standard and Microsoft Store installs; a
   backup is kept). The desktop app loads it into Code-tab sessions and chats. Claude Code in a terminal
   (`claude mcp add --scope user`) is added only with `--claude-code-cli`, or when the desktop app is not installed. It
   warns if the older Claude Desktop extension (`.mcpb`, versions 1.0.x) is still installed: remove that so the
   connector does not run twice.
4. Runs the PC check (skip it with `--no-check`) and prints the next steps.

The Claude desktop app creates its settings folder the first time it runs. If it has never been opened for the user,
step 3 skips it: open the app once, then run the install again.

**Requirements:**

- Windows 10/11, with .NET Framework 4.8 (part of Windows)
- In-Sight Vision Suite 3.1 or later with the In-Sight 26.2 spreadsheet editor and emulator
- The Claude desktop app for Windows (Claude Code in a terminal also works)

## Allowing it (AppLocker, WDAC, antivirus)

Pick whichever fits your policy:

1. **Sign it with the company code-signing certificate**, then allow by publisher.
   `scripts\package.ps1 -SignWith <certificate thumbprint>` signs `isvs-mcp.exe` before packaging. The setup file is
   that signed program, and the zip holds the same signed copy.
2. **Allow it by hash.** Every release includes `SHA256SUMS.txt` with the hash of `isvs-mcp.exe` and of both
   downloads. The setup file and the installed `isvs-mcp.exe` are the same file, so they have the same hash. The hash
   changes with each version.
3. **Allow it by path**: `%LOCALAPPDATA%\Programs\insight-vision-suite-mcp\isvs-mcp.exe`. This covers the installed
   copy only; the setup file first runs from where it was downloaded (or from a share), so allow that by publisher or
   hash.

Endpoint protection may notice that the program automates another application's window, uses the clipboard and starts
Vision Suite. All of this is user-level, initiated by the user, and visible on screen.

Vision Suite and Claude must run at the same privilege level. Windows blocks a normal program from automating one
started with "Run as administrator".

## Claude organisation settings

The connector is a local MCP server named `insight-vision-suite`, added to the Claude desktop app's configuration file.
It is not a desktop extension, so there is nothing to add to an extension allowlist. If your organisation restricts
local MCP servers in the Claude desktop app, allow `insight-vision-suite`.

## Verifying a download

```powershell
Get-FileHash .\insight-vision-suite-setup.exe -Algorithm SHA256
```

Compare the result with `SHA256SUMS.txt` from the same release. If GitHub is blocked, the files can be shared from an
internal location; check them the same way.
