# Presentation verification

These checks concern only Claude widgets and generated report presentation. They do not automate Vision Suite, connect to cameras, create job files or modify spreadsheets.

## Report renderer

With .NET 8 SDK installed for development:

```sh
dotnet run --project tests/presentation/ReportHarness.csproj -- artifacts/presentation
```

The harness compiles the actual production `JobDocument`, `Presentation`, `Sheet`, `Formula` and `Json` code in C# 5 mode. A test-only archive reader supplies synthetic data in memory. It checks asset embedding, report structure, displayed timing metrics, absent results, zero-run reports and HTML escaping. `demo-report.html` is labelled synthetic and is suitable for UI screenshots, not a claim of real camera performance.

## Browser interactions and screenshots

```sh
python3 scripts/sync-ui-assets.py --check
npm install --prefix tests/presentation --no-save --no-package-lock playwright@1.56.1
./tests/presentation/node_modules/.bin/playwright install chromium
node tests/presentation/widgets.cjs
```

On Windows you can skip the browser download and use the installed Microsoft Edge:
`PLAYWRIGHT_SKIP_BROWSER_DOWNLOAD=1 npm install ...` and then `PW_CHANNEL=msedge node tests/presentation/widgets.cjs`.

A local mock MCP host drives the actual panel. Checks cover the four-step Quick Start (nothing preselected, in-panel folders, prepare, hand-off to the chat), the dashboard (streaming steps, the picture pane following the newest picture and holding a picked one, the setup popover, Stop, deliverables, plan headline), errors, a superseded panel, the side-pane dashboard over HTTP (`/pane` and a mock `POST /call`), no external requests, four widths, dark theme and the 16:9 print. Captures update the README screenshots under `docs/images` (Quick Start, mobile, dashboard in the browser pane, report); additional output stays ignored under `artifacts/presentation`. The connector's own side of the dashboard (its page, guards and Stop on stand-in tasks) is `isvs-mcp.exe --selftest dashboard`.

GitHub Actions also compiles the full Windows executable with the existing .NET Framework compiler and checks `--help`. Actual Vision Suite/Claude Desktop integration remains a Windows manual check as described in `CONTRIBUTING.md`; browser mocks do not replace it.
