# Changelog

## Unreleased — presentation refresh

- Sentence-case interface copy, clean metadata lines and report rows without decorative punctuation.
- Industrial aperture product icon and official Cognex branding for the widgets and reports.
- One primary Quick Start action, concise copy, expandable job overrides and checks.
- Report summary metrics, responsive tables, technical disclosures and print styles; all visual assets embedded for offline use.
- Shared tokens, a complete `design.md`, refreshed README screenshots, and focused presentation CI.
- Imported spreadsheets, formulas, inspection execution and job signing are unchanged.

## 1.0.1 – 2026-10-12

- **Install buttons** in the README. They always download the newest release (`releases/latest/download/...`); the
  release files have fixed names.
- **The program installs itself** (`isvs-mcp.exe --install` / `--uninstall`, used by `install.cmd` / `uninstall.cmd`).
  It needs no administrator rights and no PowerShell, and it clears the "downloaded from the internet" mark on the
  installed copy.
- **For IT:**
  - `SHA256SUMS.txt` with every release
  - optional signing with a company code-signing certificate (`scripts\package.ps1 -SignWith <thumbprint>`)
  - silent per-user install
  - [IT guide](docs/it-deployment.md)
- Troubleshooting covers blocked programs, Vision Suite started as administrator, and GitHub blocked on the network.

## 1.0.0 – 2026-10-12

First release for the team.

### Setup
- **Quick start** checks the PC and, on request, gets everything ready in one step:
  1. Starts Vision Suite.
  2. Starts the In-Sight 26.2 emulator for the chosen camera model (3800, 3900, 6900 Controller, 8900, L38).
  3. Connects the spreadsheet editor.
  4. Opens the job and loads a test image.

  The answers are kept for next time.
- **One project folder**: the job(s) and test images are found inside it automatically. With no job yet, a new job is
  built from scratch.
- **In-chat panels** (Claude Desktop):
  - The Quick Start panel has a built-in folder browser.
  - The job report panel opens after every build, test run and report.
- **One-click install**: a Claude Desktop extension (`.mcpb`), or `install.cmd` for Claude Desktop and Claude Code.

### Building and testing jobs
- **Layout template**: Claude describes the job (settings, steps, results, per-part tables, `{Name}` references). The
  connector lays out every cell in one consistent Cognex-styled sheet, with:
  - a speed panel
  - PASS/FAIL drawn inside the image, top-left, with sizes that fit at any zoom
- `import_to_vision_suite` builds from a blank job in one call:
  1. backup
  2. Open Image
  3. paste
  4. train
  5. verify
  6. Save As (signed by Vision Suite)
- Builds check the job before saving: trained flag, #ERR cells, expected values, ring positions.
- `vision_suite_run_images` reports PASS/FAIL, named results and the total inspection time per image. Image runs are
  about twice as fast: no fixed waits, and minimised or overlay views are handled.
- **Long operations** run in the background with progress and task ids, so they don't hit Claude Desktop's one-minute
  limit.
- Validation follows the In-Sight rules that Vision Suite enforces when pasting: cell names, timer functions, text
  results, circular references.

### Job package
Every build and test run writes, next to the job:
- a job report (`.html`): overview, results and speed per image, where the time goes, step-by-step breakdown,
  settings, Cognex functions, screenshots, maintenance
- a picture of the sheet
- the reusable design file
- a `.zip` of everything, including the signed job

### Removed
- `create_job`. It wrote unsigned `.jobx` files that Vision Suite refuses to open. Use `import_to_vision_suite`.
- Developer-only commands.

