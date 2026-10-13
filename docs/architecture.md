# How it works (for contributors)

The connector is one Windows program, `isvs-mcp.exe`, written in C# 5 for .NET Framework 4.8 and compiled with the
`csc.exe` that ships with Windows (`build.ps1`). There are no NuGet packages, no installer framework and no network
access. The Claude desktop app (its Code tab and chats) or Claude Code in a terminal starts it and talks to it over
stdin/stdout using the [Model Context Protocol](https://modelcontextprotocol.io).

```
 Claude desktop app (Code tab, chats) / Claude Code in a terminal
      |  MCP over stdio (JSON-RPC)             in-chat panels (MCP Apps): ui/quick-start.html, ui/job-report.html
      v
 McpServer.cs  ----------------------------  tools/list, tools/call, resources (guides + panels), prompts, progress
      |
 Toolbox*.cs   tools: quick_start, import_to_vision_suite, vision_suite_run_images, document_job, analyze_image, ...
      |
      +-- Setup.cs              checks the PC; starts Vision Suite, the emulator (via its Emulator window), connects
      +-- JobLayout.cs          layout template -> styled cells ({Name} references, tables, speed panel, result text)
      +-- JobBuilder.cs         applies cells to a blank or existing sheet; Formula.cs validates (In-Sight rules)
      +-- VisionSuiteImport.cs  backup -> new/open job -> Open Image -> paste -> then-steps -> verify -> Save Job As
      +-- VisionSuiteBridge.cs  puts cells on the clipboard in Vision Suite's own copy/paste format
      +-- VisionSuiteUi.cs      Windows UI Automation of Vision Suite (fast routes, screenshots)
      +-- Jobx.cs, Sheet.cs     reads .jobx archives (tar + JSON) - read only, never written
      +-- JobPackage.cs, JobDocument.cs   job report (HTML), sheet picture, design copy, .zip
      +-- ImageTools.cs         local image measurements used to choose regions and thresholds
      +-- HelpIndex.cs          the installed In-Sight help (function syntax, summaries)
      +-- Tasks.cs              long Vision Suite work in the background (task ids, progress)
      +-- Session.cs            what happened this session (events, current task) for the Quick Start panel's live view
      +-- ControlStates.cs      saved state of CheckBox, Button, ListBox, EditRegion, EditCompositeRegion (byte layout)
      +-- JobFolders.cs         <Name>-Claude-<MMdd-HHmm> job folders, images.json train/test sets, playback folders
      +-- Reference.cs          reference cards + camera/lens/light data (docs/reference) and the user's indexed manuals
      +-- PdfText.cs            PDF text via the Windows PDF filter (no PDF library)
```

## The rules it lives by

- **Vision Suite writes every job.** In-Sight signs `.jobx` files. The connector never writes, edits or signs one. It
  pastes cells into Vision Suite, which validates, applies, saves and signs them, exactly as a person doing copy/paste.
- **Same clicks as a person.** UI Automation presses the same buttons and menu items a user would. Nothing is
  injected into Vision Suite.
- **Back up first, reset on failure.** The job open in Vision Suite is saved to `Claude-Backups` before any change. A
  rejected paste or a failed check resets Vision Suite to a clean job, and nothing is saved.
- **Only the user's folders.** Reads and writes are limited to the workspace folders. Folders the user picks become
  workspace folders.

## Driving Vision Suite fast

The In-Sight display exposes about 15,600 UI Automation elements, one per cell. Any `FindAll(Descendants)` over the
window walks them all, which takes tens of seconds and stalls Vision Suite. So `VisionSuiteUi`:

- follows **known parent-to-child routes** (`Routes`) to the controls it needs, and only falls back to a pruned
  breadth-first search that never enters the grid, function tree, snippet tree or filmstrip
- caches what it found per window
- selects far-away cells through the formula bar's address box instead of the grid
- **waits for Vision Suite** to be idle (the Paste button is enabled) instead of sleeping or sending keys a busy
  window drops

Screenshots use `PrintWindow`. The image pane is found from the split view, from the column-header strip, or by
hiding the grid for a moment in the overlay view.

## Long operations

Claude Desktop gives up on a tool call after about a minute. `Tasks.Run` starts the work on a background thread and
waits up to 45 s (9 minutes for Claude Code). If the work is still running it returns a task id, and the model or a
panel calls `wait_for_task`. `notifications/progress` is sent while waiting. Only one Vision Suite operation runs at a
time.

## In-chat panels (MCP Apps)

Tools with `_meta.ui.resourceUri` show an HTML panel in hosts that support MCP Apps, such as Claude Desktop. The
panels:

- are plain HTML and JavaScript embedded in the exe, with no external scripts
- talk to the host with JSON-RPC over `postMessage`: `ui/initialize`, `tools/call`, `ui/message`,
  `ui/request-display-mode`
- receive tool results as `ui/notifications/tool-result`; the tools return `structuredContent` for them
- fall back to the plain-text result in hosts without panels

`browse_folders` lets the Quick Start panel choose the project folder without leaving the chat.

## Testing

| Command | What it does |
|---|---|
| `isvs-mcp.exe --selftest` | Decodes and re-encodes every job in the workspace; the bytes must round-trip exactly. |
| `isvs-mcp.exe --doctor` | The quick-start checklist. |
| `isvs-mcp.exe --install [--no-register] [--no-check] [--claude-code-cli]` / `--uninstall` | Per-user install / removal (what `install.cmd` and `uninstall.cmd` run). Adds it to the Claude desktop app; `--claude-code-cli` also to Claude Code in a terminal. |
| `isvs-mcp.exe --setup` | Asks, then installs. A double-click on `insight-vision-suite-setup.exe` (no arguments, a console window instead of Claude's pipes) does the same. |
| `isvs-mcp.exe --call <tool> <json or @file>` | Runs one tool from the command line and waits for long work. `ISVS_MCP_SAVE_IMAGES=<dir>` saves returned images. |
| `isvs-mcp.exe --vs status / capture / menu / title / open / newjob / saveas / dialog / profile` | UI Automation diagnostics. |
| `examples/demo-ring-check` | An end-to-end test: build it from scratch, run its four images, check the report. See its README. |
| `scripts/capture-html.ps1` | Renders a report or panel to PNG with Edge (used for `docs/images`). |

Test against a scratch job (File > New Job) or the demo, never a customer's job.
