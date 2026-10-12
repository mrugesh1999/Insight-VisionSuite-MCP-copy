# In-Sight Vision Suite connector for Claude

Build, test and document **Cognex In-Sight spreadsheet jobs** by talking to Claude.

You show Claude the customer's images and say what must pass or fail. Claude then:

1. Studies the images.
2. Designs the inspection with standard Cognex In-Sight functions.
3. Builds the job inside **In-Sight Vision Suite**, which saves and signs it.
4. Runs it on every test image.
5. Hands you a job report with results, inspection times and screenshots.

Everything runs on your PC. Nothing is uploaded, and your job files are only ever written by Vision Suite.

<p align="center"><a href="https://github.com/fpresta0607/insight-vision-suite-mcp/releases/latest/download/insight-vision-suite.mcpb"><img src="docs/images/button-install-desktop.svg" height="48" alt="Install for Claude Desktop"></a></p>

<p align="center"><img src="docs/images/quick-start-panel.png" width="560" alt="Quick start panel in the Claude chat"></p>

---

## What you need

- A **Windows 10 or 11** PC with **In-Sight Vision Suite 3.1+** and the **In-Sight 26.2** package: spreadsheet editor
  and emulator.
- **Claude Desktop** (recommended: the panels appear inside the chat) or **Claude Code**.
- Nothing else. The program needs .NET Framework 4.8, which is part of Windows.

## Install (one click)

<p align="center">
  <a href="https://github.com/fpresta0607/insight-vision-suite-mcp/releases/latest/download/insight-vision-suite.mcpb"><img src="docs/images/button-install-desktop.svg" height="48" alt="Install for Claude Desktop"></a>
  &nbsp;
  <a href="https://github.com/fpresta0607/insight-vision-suite-mcp/releases/latest/download/insight-vision-suite-mcp-windows.zip"><img src="docs/images/button-install-zip.svg" height="48" alt="Installer for Claude Desktop + Claude Code (.zip)"></a>
</p>

- **Claude Desktop:** click **Install for Claude Desktop**, then open the downloaded file. Claude Desktop shows the
  extension; click **Install**. Done.
- **Claude Code too:** click the second button, unzip, and double-click **`install.cmd`**. It installs the program
  for your Windows user, adds it to Claude Desktop and Claude Code, and checks your PC. Then quit Claude Desktop from
  the system tray (right-click the Claude icon > Quit) and open it again.

No administrator rights are needed. The buttons always download the newest version, so updating is the same click. To
remove it, use Claude Desktop's *Settings > Extensions*, or double-click `uninstall.cmd` from the zip. The buttons need
you signed in to GitHub with access to this repository; every version is under
[Releases](https://github.com/fpresta0607/insight-vision-suite-mcp/releases).

**On a company-managed PC?** Install works without administrator rights. If Windows or IT blocks it, send IT the
one-page [IT guide](docs/it-deployment.md). It covers what the program does and doesn't do, checksums, signing with
the company certificate, silent install for many PCs, and the Claude organisation settings.

## First use: type "quick start"

Open a new chat and type **quick start**. The Quick Start panel (top of this page) appears in the chat and checks
everything:

- Vision Suite installed and running
- the In-Sight 26.2 editor and emulator
- an emulator for your camera model, connected and Offline
- your project folder, its job and test images

Then:

1. **Camera model**: choose the customer's camera. Spreadsheet jobs need a 3800, 3900, 6900 Controller, 8900 or L38;
   the 2800 and Advantage are EasyBuilder-only.
2. **Project folder**: click **Browse…** and pick the one folder holding the customer's job(s) and images. The newest
   job and the image folder are found automatically. If there is no job yet, Claude builds a **new job from scratch**.
3. Click **Get everything ready**. The connector starts Vision Suite, starts the 26.2 emulator for that camera,
   connects the spreadsheet editor, opens the job and loads a test image. Don't touch Vision Suite while it works.
4. Click **Start working →** and tell Claude what you need.

Your choices are remembered for next time. In Claude Code the same checklist appears as text; ask Claude to "get
everything ready".

## Building a job, step by step

This walkthrough uses the included demo (synthetic images of 24 rings, so it can be shared). You'd type something like:

> *Project folder Accounts/Demo-Ring-Check. Build a job that finds every ring and fails the tray if any ring has a gap.*

**1. Claude studies the images.** It looks at good and bad images and measures the parts (positions, sizes,
brightness, lighting fall-off), so every region and threshold has a reason. It explains the plan in plain language
first.

**2. Claude designs the sheet and shows you a preview** before anything touches Vision Suite. Every job uses the same
easy-to-read layout:

- the settings you may change in yellow boxes
- the result and the **total inspection time** at the top right
- each Cognex tool on its own labelled row
- one row per part

![Sheet layout preview](docs/images/sheet-layout.png)

**3. Claude builds it in Vision Suite**, starting from a blank job. It backs up the job that was open, pastes the
design, trains the pattern on the training image, checks it, and saves. Vision Suite signs the job. The demo
(1,239 cells) takes about 20 seconds.

![The demo job in Vision Suite](docs/images/vision-suite-demo.png)

**4. Claude runs it on every test image** and reports PASS/FAIL and the total inspection time per image. The result is
drawn inside the image at the top-left: PASS/FAIL, the counts and the time.

<p align="center"><img src="docs/images/result-on-image.png" width="640" alt="Result drawn on the image"></p>

**5. You get the job report.** It appears in the chat, and a copy sits next to the job as a web page and a `.zip`. It
contains:

- an overview and results per image
- the slowest and average time, and where the time goes
- a step-by-step breakdown of the sheet
- the settings and the Cognex functions used
- screenshots and maintenance notes

![Job report](docs/images/job-report.png)

Then iterate: *"make it stricter"*, *"why did image 3 fail?"*, *"speed it up"*. Each change is rebuilt and re-tested
the same way.

## What gets saved next to the job

```
<project folder>/
  Cap-Check.jobx                        the job, saved and signed by Vision Suite
  Claude-Docs/Cap-Check/                job report (.html), sheet picture, screenshots, Cap-Check-package.zip
  Claude-Designs/Cap-Check.design.json  the design: reuse it for the next job, or rebuild this one from it
  Claude-Runs/                          a saved copy per test image (where the results come from)
  Claude-Backups/                       the job that was open in Vision Suite before each change
```

Ask *"open the job report"* or *"show me the package"* and Claude opens it on your PC. The `.zip` holds everything,
including the signed job, so it's easy to e-mail.

## Things to ask Claude

- *Quick start.* / *Get everything ready for the IS3805M.*
- *Look at the images in my project folder. What would you inspect, and how?*
- *Build a new job that counts the caps and fails if one is missing.*
- *Run the job on all test images and tell me the inspection time per image.*
- *Why does image 0017 fail? Show it to me big.*
- *Explain this existing job cell by cell and point out problems.* (works on any `.jobx`)
- *Make the job faster without changing the results.*
- *Write the job report with a maintenance section for the customer's technicians.*

## The tools (for reference)

| Tool | What it does |
|---|---|
| `quick_start` | Checks the PC and gets Vision Suite, the 26.2 emulator, the project folder and job ready (panel in the chat). |
| `browse_folders`, `choose_path` | Pick a project folder in the chat, or with the Windows picker. |
| `import_to_vision_suite` | Builds a design in Vision Suite: backup, blank job, image, paste, train, verify, save (signed), job package. |
| `preview_sheet` | Picture of a design's sheet before it is built. |
| `vision_suite_run_images` | Runs the job on every test image: PASS/FAIL, named results, total inspection time, screenshots. |
| `vision_suite_snapshot` | Shows what Vision Suite shows (optionally on a given image), big, in the chat. |
| `document_job`, `open_path` | Job report and package; opens files and folders on your PC. |
| `view_image`, `analyze_image` | Look at and measure the customer's images: blobs, bands, rings, sectors, ring inspection. |
| `read_job`, `compare_jobs`, `validate_job`, `get_cells`, `search_jobs` | Read, diff and check any existing job, and find how a function was used before. |
| `lookup_function`, `search_help`, `read_help`, `list_functions` | The In-Sight help installed on your PC. |
| `wait_for_task`, `vision_suite_status`, `get_environment`, `list_accounts`, `list_files` | Helpers. |

## Safety

- **Only Vision Suite writes job files.** In-Sight signs every `.jobx`. The connector never edits or signs one; it
  pastes cells into Vision Suite like a person would.
- **Nothing is lost.**
  - The job open in Vision Suite is backed up before every change.
  - If Vision Suite rejects something or a check fails, it is reset to a clean job and nothing is saved.
  - Existing files are never overwritten without a backup.
- **Only your folders.** The connector reads and writes only inside the folders you choose.
- **Offline only.** It works on your PC with Vision Suite and the emulator (or a camera), and sends nothing anywhere.

## More

- [docs/design-files.md](docs/design-files.md): the layout template and design files (settings, steps, results,
  tables, `{Name}` references, checks).
- [docs/spreadsheet-primer.md](docs/spreadsheet-primer.md): the In-Sight rules the connector follows (names, timers,
  pasting, graphics, speed).
- [docs/troubleshooting.md](docs/troubleshooting.md): common problems and fixes.
- [docs/it-deployment.md](docs/it-deployment.md): for IT, covering what it does, security, checksums, signing and silent install.
- [docs/architecture.md](docs/architecture.md): how it works inside, for contributors.
- [examples/demo-ring-check](examples/demo-ring-check): the demo used above. Try it to see the whole flow in 5 minutes.
- [CONTRIBUTING.md](CONTRIBUTING.md): building from source, testing and pull requests.

This is a private, internal repository. Ask the repository owner for access, and keep customer images and jobs out of
it.
