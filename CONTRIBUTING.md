# Contributing

Thanks for helping improve the connector. Ideas, bug reports and code are all welcome.

## Getting access

The repository is private. Send the maintainer your **GitHub username** to be invited, then accept the invitation from
the e-mail or from https://github.com/notifications. No GitHub account yet? Create one at github.com; a free account is
fine.

Only want to report a problem or suggest something? Open an
[issue](https://github.com/fpresta0607/insight-vision-suite-mcp/issues/new/choose). There are templates for bugs and
ideas.

## The workflow

1. Clone and build:

   ```powershell
   git clone https://github.com/fpresta0607/insight-vision-suite-mcp.git
   cd insight-vision-suite-mcp
   .\build.ps1
   ```

2. Make a branch per change, e.g. `git switch -c fix/emulator-l38` or `feature/ocr-template`.
3. Change, test (see below), commit, and push the branch.
4. Open a **pull request** to `main`, and fill in the template's checklist.
5. The automatic **build** check runs on every pull request:
   - it builds the program on a clean Windows machine
   - it checks the demo design against the layout template and the In-Sight rules
   - it renders the demo sheet
   - it packages the release files

   Download them from the run's *Artifacts* to try your change: the setup `.exe`, the `.zip`, and a picture of the
   sheet in `checks`.
6. The maintainer (see `.github/CODEOWNERS`) reviews and merges. Releases are made from `main` (see the bottom of this
   page).

Keep pull requests small and about one thing. Talk about bigger ideas in an issue first.

## Build

```powershell
.\build.ps1          # writes bin\isvs-mcp.exe (C# 5 / .NET Framework 4.8, compiler built into Windows)
```

No Visual Studio, SDK or package manager is needed. Keep it that way: no NuGet packages, and only APIs that ship with
.NET Framework 4.8. The compiler is C# 5, so there's no string interpolation (`$"..."`), `?.`, `nameof` or
expression-bodied members.

If the build says the exe is in use, Claude is running it: quit the Claude desktop app from the tray, or build
elsewhere with `.\build.ps1 -OutDir <folder>`.

## Try your change

1. **Self-tests**: `bin\isvs-mcp.exe --selftest` (format regression on your jobs), `--selftest knowledge` (reference
   cards, data, instructions length), `--selftest plans` (application graphs, router, plan replays, project memory,
   graph versions), `--selftest dashboard` (the side-pane page, its guards, Stop on stand-in tasks) and
   `--selftest waits` (long tasks and `wait_for_task` answer before the app gives up on a call) must each report
   `0 failed`. CI runs the last four. Each of them first checks the control states and the Edge AI training logic
   (class rows, the Collect Samples switch, classes from the labels, test log rows). A change to `docs/reference/graphs` needs a
   version bump and its new line in `tests/plans/graph-hashes.txt`.
2. **One tool**:

   ```powershell
   bin\isvs-mcp.exe --call <tool> '{"...": "..."}'
   bin\isvs-mcp.exe --call <tool> @args.json
   ```

   This runs a tool from the command line and waits for long work. Set `ISVS_MCP_SAVE_IMAGES=<folder>` to keep the
   images it returns.
3. **End to end**: build and run the demo (`examples/demo-ring-check`) and check the job report. Use a scratch project
   folder, never a customer's job.
4. **In the Claude desktop app's Code tab**:
   1. Run `install.cmd` from the source folder (it builds the program first), or `bin\isvs-mcp.exe --install` after
      `.\build.ps1`.
   2. Quit the Claude desktop app from the tray (right-click the Claude icon > Quit) and open it again.
   3. Open the **Code** tab, start a session in a scratch project folder and type *quick start*. `/mcp` shows whether
      the connector is connected.

   For quick UI iterations, open `ui/quick-start.html` in a browser; it shows sample data.

## Where things are

See [docs/architecture.md](docs/architecture.md). In short:

| Path | Contents |
|---|---|
| `src/McpServer.cs` | the MCP protocol (stdio, tools, resources, prompts, progress) |
| `src/Toolbox*.cs` | the tools |
| `src/Setup.cs` | quick start: checks, starting Vision Suite and the emulator |
| `src/JobLayout.cs` | the layout template |
| `src/VisionSuiteUi.cs`, `src/VisionSuiteImport.cs` | driving Vision Suite (UI Automation) |
| `src/Formula.cs` | In-Sight formula and naming rules (validation) |
| `src/JobDocument.cs`, `src/JobPackage.cs` | job report and package |
| `ui/*.html` | the in-chat panels (MCP Apps), embedded into the exe at build time |
| `docs/*.md` | guides; `spreadsheet-primer.md` and `design-files.md` are also served to Claude as resources |

## Ground rules

- **Never write, edit or sign `.jobx` files.** Only Vision Suite writes jobs. Don't add code that extracts keys or
  forges signatures.
- **Automate like a person.** Click the same buttons and menus. Back up before changing anything, and reset to a clean
  job on failure.
- **Keep UI Automation fast.** Never search the whole window with `TreeScope.Descendants`, because the cell grid has
  ~15,600 elements. Add a route to `VisionSuiteUi.Routes` instead.
- **Report speed.** Jobs built by the connector always name `Speed_TotalMs`, and tools that run jobs report it.
- **No customer data in the repository.** That means images, jobs, account names and screenshots of real parts. The
  demo uses synthetic images; regenerate them with `examples/demo-ring-check/make_images.py`.
- **Write for people.** Tool descriptions, messages and docs should be plain English that an application engineer can
  follow without reading code.

## Pull requests

- One topic per pull request. Describe what changed, why, and how you tested it, e.g. *selftest ok, demo built and
  run*.
- Update the docs and `CHANGELOG.md` when behaviour changes.
- Screenshots in `docs/images` come from the demo. Re-capture them with `scripts/capture-html.ps1` and
  `isvs-mcp.exe --vs capture`.

## Releases

1. Bump `ServerVersion` in `src/Toolbox.cs`.
2. Update `CHANGELOG.md`.
3. Run `scripts\package.ps1`. Add `-SignWith <thumbprint>` to sign the program with a code-signing certificate before
   it is packaged. It writes three files to `dist`:
   - `insight-vision-suite-setup.exe` (the program itself; double-clicked, it asks and then installs)
   - `insight-vision-suite-mcp-windows.zip` (the same program + `install.cmd` / `uninstall.cmd` and the docs, for PCs
     that block `.exe` downloads and for IT)
   - `SHA256SUMS.txt`

   The names never change: the README's install button links to
   `releases/latest/download/insight-vision-suite-setup.exe`. The Claude Desktop extension (`.mcpb`) is no longer built.
4. Create a GitHub release and attach the three files:

   ```
   gh release create v<version> dist\insight-vision-suite-setup.exe dist\insight-vision-suite-mcp-windows.zip dist\SHA256SUMS.txt --title "v<version>" --notes-file <notes>
   ```
