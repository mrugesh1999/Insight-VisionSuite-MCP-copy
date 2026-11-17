# In-Sight Vision Suite MCP

<p><img src="packaging/icon.png" width="80" alt="In-Sight Vision Suite MCP industrial aperture logo"></p>

Build, test and document **Cognex In-Sight spreadsheet jobs** by talking to Claude.

You show Claude the customer's images and say what must pass or fail. Claude then:

1. Studies the images on your PC and walks you through what it sees, image by image, in one live dashboard.
2. Designs the inspection with standard Cognex In-Sight functions, using the Cognex reference library for the
   camera, lens, lighting and wiring (plus your own manuals).
3. Tunes it on the **bench**, on your PC: the design is worked out on the training images in seconds, thresholds are
   swept, and Vision Suite is not touched until the design is finished.
4. Builds the job inside **In-Sight Vision Suite**, which saves and signs it, in its own job folder, and trains an
   Edge AI classifier in it from your labelled images when the job uses one.
5. Runs it in Vision Suite on the training images to verify what the bench predicted, then once on held-back test
   images.
6. Hands you a Cognex-style job and application report (PDF): assessment, proposed system, every test image with the
   job's own graphics and what it found, a statistics card per image set and inspection times.

The connector runs on your Windows PC, and only Vision Suite writes and signs the job files. The connector has no internet service or telemetry: its only listener is the live dashboard page on `127.0.0.1`, which only this PC can open. Your AI host (the Claude desktop app) controls what conversation and tool content is sent to its model provider.

<p align="center"><a href="https://github.com/fpresta0607/insight-vision-suite-mcp/releases/latest/download/insight-vision-suite-setup.exe"><img src="docs/images/button-install-claude-code.svg" height="56" alt="Install for Claude Code in the Claude desktop app"></a></p>

<p align="center"><img src="docs/images/quick-start-panel.png" width="560" alt="Quick start panel in the Claude chat"></p>

---

## What you need

- A **Windows 10 or 11** PC with **In-Sight Vision Suite 3.1+** and the **In-Sight 26.2** package: spreadsheet editor
  and emulator.
- The **Claude desktop app** for Windows. The connector works best in its **Code** tab: the Quick Start panel appears
  in the conversation, and Claude opens the live dashboard in the browser pane beside it.
- Nothing else. The program needs .NET Framework 4.8, which is part of Windows.

## Install

1. Click **Install for Claude Code** at the top of this page (or
   [download the setup file](https://github.com/fpresta0607/insight-vision-suite-mcp/releases/latest/download/insight-vision-suite-setup.exe)).
2. Open `insight-vision-suite-setup.exe` and press Enter. It installs the connector for your Windows user, adds it to
   the Claude desktop app and checks your PC. If the browser or Windows warns about the file, choose **Keep**, then
   **More info > Run anyway** (IT can sign and allow it for everyone, see below).
3. Quit the Claude desktop app from the system tray (right-click the Claude icon > **Quit**) and open it again.

No administrator rights are needed. The button always downloads the newest version, so updating is the same click. To
remove it, run `"%LOCALAPPDATA%\Programs\insight-vision-suite-mcp\isvs-mcp.exe" --uninstall`. The download needs you
signed in to GitHub with access to this repository; every version is under
[Releases](https://github.com/fpresta0607/insight-vision-suite-mcp/releases).

**On a company-managed PC?** Install works without administrator rights. If the `.exe` download is blocked, use the
[Windows zip](https://github.com/fpresta0607/insight-vision-suite-mcp/releases/latest/download/insight-vision-suite-mcp-windows.zip)
instead (the same program: unzip, double-click `install.cmd`). If Windows or IT blocks the program, send IT the
one-page [IT guide](docs/it-deployment.md). It covers what the program does and doesn't do, checksums, signing with
the company certificate, silent install for many PCs, and the Claude organisation settings.

## First use: type "quick start"

In the Claude desktop app, open the **Code** tab and start a session in your projects folder (for example
`Documents\Accounts`). Type **quick start** (or just describe the job you want). The Quick Start panel appears in the
conversation and takes you through three steps, one button each:

1. **Check PC**: In-Sight Vision Suite, the In-Sight 26.2 spreadsheet editor and emulator, what is running, and the
   Edge AI USB licence key.
2. **Choose**: the project folder first (browse right in the panel; recent projects are one click), then the camera
   model (models whose sensor matches the project's images are on top; the IS2802 is included) and a new or existing
   job. Every image in the project folder and its sub-folders is used: Claude splits them 80 % training, 20 % test by
   default. Nothing from last time is picked for you.
3. **Prepare**: one click opens Vision Suite, starts (or switches) the emulator, connects the editor and loads an
   image. Leave Vision Suite untouched while it works.

Then the panel turns into a **live dashboard** for the rest of the session, and in the Code tab Claude also opens it in
the **browser pane** beside the chat (it is a page the connector serves on this PC, `http://127.0.0.1:47800/`). It is
the one place for the session's work; no other panel opens per step:

- **The picture** of the newest step that returned one (an image, a contact sheet, a Vision Suite screenshot) runs
  front and centre across the full width, with what Claude wrote about it. Click an earlier step to see its picture;
  **Latest** follows Claude again.
- **Claude's work** streams in underneath, newest on top, each row in the job's terms (*Building Cap-EdgeAI in Vision
  Suite*, *Running Cap-EdgeAI on the 18 training images*) under a heading for its step of the application plan
  (*Build with verify*), with the plan's next step on top (*Next: Run the training images*). It is one feed of the
  whole session: scroll the box back through every step (a thin bar shows while the pointer is over it). A check draws
  itself when a step finishes; the running step shows what it is doing and for how long.
- **Stop** sits in the top corner while Claude works. It ends the Vision Suite step at once (the row says *Stopped*
  straight away), and Claude's next step is refused, so Claude stops and reports instead of going on. Closing Vision
  Suite while Claude drives it counts as a stop too: the row says *Vision Suite was closed*, and Claude reports what was
  saved instead of trying again.
- **The setup** (camera, project, job, images) is a chip in the top corner: hover or tap it for the details. Once
  Claude has written the report, a button beside it opens the report PDF.

**Start in chat** hands over.

<p align="center"><img src="docs/images/dashboard-pane.png" width="720" alt="Live dashboard in the browser pane: Claude's steps, the picture of the selected step with Claude's note, and the Stop button"></p>

Claude waits for the panel instead of asking the same questions in the chat. **Use Quick Start for a fresh session or
a new project only.** Within a project you don't go back through it: tell Claude what to change (*"switch to the
IS3805"*, *"use the other image folder"*, *"load image 12"*) and it does it from the chat. When you move on to another
customer or project, Claude suggests Quick Start (or a fresh session) so the PC and the new project are set up cleanly.

## Building a job, step by step

This walkthrough uses the included demo (synthetic images of 24 rings, so it can be shared). You'd type something like:

> *Project folder Accounts/Demo-Ring-Check. Build a job that finds every ring and fails the tray if any ring has a gap.*

**1. Claude studies the images, locally.** A contact sheet shows all of them at once; single images show large in
the dashboard's picture pane with Claude's notes, so you can follow its reasoning. It measures the parts (positions, sizes, brightness,
lighting fall-off) so every region and threshold has a reason, splits the images into a **training set** and a
held-back **test set**, labels each image with you, and explains the plan in plain language first. Nothing is
uploaded.

**2. Claude designs the sheet and shows you a preview** before anything touches Vision Suite. Every job uses the same
easy-to-read layout:

- the settings you may change, as the control that fits: regions you drag on the image (each with a **Show**
  checkbox), a **Train** button per pattern, checkboxes, lists and number boxes
- the result and the **total inspection time** at the top right
- each Cognex tool on its own labelled row
- one row per part

![Sheet layout preview](docs/images/sheet-layout.png)

**3. Claude tunes it on the bench, on your PC.** Every paste into Vision Suite and every filmstrip run takes seconds to
minutes, so Vision Suite is for building, training and verifying, not for trying things. `bench_design` works the design
out on the training images on this PC instead, in a second or two per image, and says per image what the job would
decide against your labels. Thresholds are swept (*"try FailBelowPct from 30 to 50"*): the bench names the values that
decide every labelled image as labelled, and Claude picks one with margin.

What the bench works out is what gets pasted: it builds the design exactly as the import does and runs the dry run's
validation on it (argument counts against the documented signatures, communication codes, names), with the same
design hash. Only In-Sight's operators are accepted (`+ - * /`, `= == <> != > < >= <=`, `! && ||`); a `%` or a `^` is
an error that names the function to use instead (`Mod`, `Power`).

It does not try to be an In-Sight clone. A job has three layers: Cognex's tools turn pixels into numbers, getters read
those numbers, and the decision layer (thresholds, `InRange`, `If`, counts, the pass cell) turns them into PASS/FAIL.

- **The decision layer is worked out exactly**: math, logic, text, statistics, controls and their values, regions and
  geometry (about 145 functions, getters and graphics included).
- **Cognex's tools come from Vision Suite**: one run of the built job with `record=true` keeps every cell's value on
  every image, matched by content, not address. From then on the bench replays Cognex's own PatMax, Edge AI, blob or
  edge results for every unchanged cell and works out only what changed. A trained classifier's classes and scores are
  replayed too, so the rules around it are tuned without Vision Suite.
- **Before anything is recorded**, the bench runs its own versions of the Cognex tools your jobs use most, with the same
  arguments: PatMax RedLine (a template match trained on the design's training image, as the build trains it),
  DetectBlobs, FindLine, FindCircle, Filter (every documented type), ExtractHistogram and the Hist* getters, and the point,
  line and circle fits and measures. They are approximate (Cognex's algorithms are its own), so the result names
  every tool it ran itself, and a recording replaces them. Edge AI, ID and OCR readers, InspectEdge, Caliper and the
  colour tools are named as needing Vision Suite.

Counters, shift registers and running statistics (Count, CountPassFail, ShiftRegister, ComputeStats, OneShot, Latch,
ClockedSum, ClockedMax, ClockedMin, Maximum, Minimum) run image after image in the order of the run, as the filmstrip plays them. Repeat and
RepeatUntil loops run their cells pass by pass, with GetLoopCount, GetLoopReset and StoreData. Regions are placed as
In-Sight places them: through their fixture, bent by their Curve (360 closes a rectangle into a ring), and
EditRegion, EditCompositeRegion (Add and Subtract in order) and EditPoint from their saved state. Colour images keep
their colour for ExtractColorHistogram.

**Events and communications** run as on a camera that is Online. `$A$0` and Event(1) fire on every image and Event(35)
before the first; inputs, external events and buttons fire where `inputs=` says. The bench sends nothing. For every
image it shows what the camera would send: the discrete output lines, the PLC result buffer field by field (a fraction
dropped by a `d`, a text cut by an `s8`), the file names of WriteImage and WriteData, and the TCP and serial strings.
Reads of PLC data, input bits and TCP or serial text take their values from `inputs=`.

Timing and training are never run on the bench, it never runs the held-back test images, and its results never
count as a run in the plan: they are predictions. The next Vision Suite run of the same design says how many images
decided as the bench predicted.

**4. Claude builds it in Vision Suite**, starting from a blank job, in a new folder of its own inside the project
(`<Name>-Claude-<MMdd-HHmm>`). It keeps a backup of the open job only if it has unsaved changes, pastes the design,
trains the pattern on a training image, saves it once and checks the saved job. Vision Suite signs the job. The demo (1,239 cells) takes
about 20 seconds. Large designs are pasted in row bands, Edge AI tools one by one after the rest (Vision Suite needs a
moment to create each), and any cell missing from the saved job is pasted again before the build counts as done. A
later change to the open job is pasted in blocks too: the changed cells close together go in one paste, with the job's
own cells between them as they are, never cell by cell.

![The demo job in Vision Suite](docs/images/vision-suite-demo.png)

**With an Edge AI classifier in the job**, Claude trains it in one step from the labelled training images, one class
at a time, the way you would by hand: the class's images go into the Record/Playback filmstrip, *Collect samples* is
ticked on the first frame and *Next* collects the rest, then the classifier's *Images* tab labels the new images (one
image selected, Ctrl+A, the class, *Apply Label*, OK). Missing classes are added first. The job is saved once at the
end, and Claude reports the images per class, read back from the saved job, and the Model Health. A class larger than
the filmstrip holds is collected in batches. When the job needs the same classifier in several cells (one per part or
slot), Claude trains one and copies it to the others with Vision Suite's own Copy and Paste: the samples, labels and
model go along, so nothing is labelled twice. Leave the PC alone while it runs: Ctrl+A only goes to the classifier's
window, and nothing is typed when another window has the focus.

**5. Claude runs it** on the training images to verify the bench's prediction, then once on the held-back test images, and reports
PASS/FAIL per set and the total inspection time. As you would, it loads the images' own folder into Vision Suite's
Record/Playback filmstrip (Select directory) and steps through the set's frames with First/Next. The
result is drawn inside the image at the top-left: PASS/FAIL, the counts and the time.

<p align="center"><img src="docs/images/result-on-image.png" width="640" alt="Result drawn on the image"></p>

**Verifying on the camera.** Jobs are built, recorded and trained on the emulator; a camera verifies them with its
own acquisition and timing. Ask *"verify it on the IS3805 at 192.168.0.20"*: Claude connects the spreadsheet editor to
that camera (`workspace_setup action='connect' device=...`) and runs the images there; the result says the times are the
camera's, and the plan holds them to your time budget. A build never replaces the job a camera runs unless you ask
Claude to load the job onto that camera.

**6. You get the job and application report**, in the Cognex feasibility-deck style, as a PDF and a web page next
to the job, listed in the dashboard. Before it, Claude clears the rows that only logged its own test runs on the
emulator (a *TEST LOG* block) and saves the job, so the delivered job holds only what runs on the camera. It contains:

- a cover and the assessment with three findings
- the system overview and customer requirements, and the proposed system
- camera, lens, working distance, field of view and resolution (from the Cognex reference data)
- every test image (and the training images worth a look), large, with the job's own graphics, OK/NG and a line on
  what the job found
- one statistics card per image set: OK/NG (with any result you reviewed by hand), min / mean / max of the key
  results, inspection time and the images to look at, and where the time goes
- how the job works as a few steps in plain English, maintenance and next steps, and the settings

Every page is laid out to fill it: cards are packed into columns, pictures are as large as the page allows (a lone
picture gets its caption beside it), and the text is sized to the space. A page that runs on is titled by what is on
it, such as *Test images #3–#4* or *Image set statistics · Inspection time*.

![Branded job report with image results and inspection times](docs/images/job-report.png)

*Presentation preview using synthetic demo data and illustrative timings, not a new measured inspection run.*

Reports use the Cognex wordmark and design system (Arial Black titles, yellow rules, OK/NG chips) and work offline.
The report button in the dashboard's top corner opens the PDF.

<details>
<summary>Quick Start on a narrow screen</summary>
<p><img src="docs/images/quick-start-mobile.png" width="320" alt="Quick Start stacked for a narrow chat panel"></p>
</details>

Then iterate: *"make it stricter"*, *"why did image 3 fail?"*, *"speed it up"*. Each change is rebuilt and re-tested
the same way.

## Application plans and project memory

**A plan keeps Claude on the proven path.** Once the images are labelled (good / bad, forward / backward, or your
Edge AI classes; Claude proposes labels from the file names and you confirm them), Claude starts a plan with what you
asked for. The connector picks the kind of application (orientation, presence, counting, gauging and 10 more) and
the Cognex way to solve it: locate with PatMax, measure with edge and defect tools, decide with a margin. Edge AI
only comes in where the parts vary too much, and its time is measured. When it can't tell which kind you mean, Claude
asks you one question.

The plan has eleven steps, from studying the images to the report. The connector checks each one from real results,
not from what Claude says: the dry run, the build, and the training images decided as you labelled them, in time.
Every result ends with a short **Plan:** line, so you always see where the job stands and what comes next. If the
training images still fail after 5 rounds of changes, Claude stops and asks you. The test images run once at the end;
if they fail, Claude brings it to you rather than tuning on them. Claude checks with you on the approach and the
final test result.

**You agree the approach before anything is built.** For each part of the job (find the part, decide, measure) Claude
compares the Cognex tool families on your images (edge tools and calipers, blobs, image filters, geometry, PatMax,
histograms, Edge AI) and recommends one with its numbers. The dashboard shows it above the pictures with **Agree**,
**Tweak** and **Comment**; your answer goes straight to Claude, and nothing is built until you agree.

**Project memory** keeps what you said, in your own words: the line rate, the time budget, which checks need your
approval. It also keeps the values Claude chose and why, the thresholds that passed, open questions and things to
check on the real camera. It lives in **`Claude-Memory.json` in your project folder**, so a new chat on the same
project picks up where you left off. It's plain text: open it, change it or delete it. It never leaves the folder.
Say *"remember that the PLC needs the result within 80 ms"* and it is kept.

## What gets saved next to the job

```
<project folder>/
  (the customer's own files, untouched)
  Claude-Memory.json                      project memory: your requirements, Claude's decisions, open questions
  Cap-Check-Claude-1013-1031/            one folder per new job
    Cap-Check.jobx                        the job, saved and signed by Vision Suite
    images.json                           the training and test sets and the image labels (no copies)
    plan.json                             the job's plan: the step it is on and what the connector checked
    Claude-Docs/Cap-Check/                report (.pdf and .html), sheet picture, screenshots, Cap-Check-package.zip,
                                          and the bench's working files (bench-recorded.json: every cell of the
                                          recorded images; bench-predicted.json), which the package leaves out
    Claude-Designs/Cap-Check.design.json  the design: reuse it for the next job, or rebuild this one from it
    Claude-Backups/                       the open job, only when it had unsaved changes (newest 5 kept)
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
- *Which lens and working distance for a 70 mm field of view on the IS3905M?*
- *What is the pinout of the 3900 breakout cable?* / *How do I set up EtherNet/IP with a ControlLogix?*
- *These scratches vary a lot. Would Edge AI be better here?*
- *Compare the tools for each part of this job before you build anything.*
- *Try FailBelowPct from 30 to 50 on the bench.* / *Would a 60 px slice still catch the gaps? Check it on the bench first.*
- *Train the classifier from the labelled training images.* / *Get the job ready for delivery.*
- *Image 16 picked the wrong part: mark it NG in the report.*
- *Where are we in the plan?* / *Remember that we run 600 parts a minute.*

## The tools (for reference)

| Tool | What it does |
|---|---|
| `quick_start` | The Quick Start panel: check the PC, choose camera and project, prepare Vision Suite, then the live dashboard (also in the browser pane) with Stop. |
| `workspace_setup` | The same steps without the panel (status, choose, ready, switch emulator); `connect` with `device` connects to a camera for verification runs. |
| `browse_folders`, `choose_path` | Pick a project folder in the chat, or with the Windows picker. |
| `image_sets`, `contact_sheet`, `vision_suite_filmstrip` | Training and test sets with a label per image (no copies; images not like the camera's, such as phone photos, are left out and named, `exclude` leaves out others, images added later are flagged), many images at once, loading the Record/Playback filmstrip. |
| `job_plan`, `job_memory` | The job's application plan (steps checked from real results) and the project memory in the project folder. |
| `camera_reference`, `search_reference`, `read_reference` | Cognex cameras, lenses, lighting, wiring, protocols, validation, the spreadsheet playbook, every In-Sight function, and your own manuals. |
| `optics_calculator` | Lens, working distance, field of view, mm per pixel and pixels per feature for a camera. |
| `report_issue` | Logs a connector problem for the developers instead of guessing. |
| `import_to_vision_suite` | Builds a design in Vision Suite: backup, blank job, image, paste, train, Job Pass/Fail cell, verify, save (signed), job package. On a camera only with `on_camera=true`. |
| `preview_sheet` | Picture of a design's sheet before it is built. |
| `bench_design` | Works a design out on the training images on this PC, without Vision Suite: results per image against the labels, settings tried and swept, Cognex's recorded tool results replayed, and its own versions of PatMax, blobs, edges, filters, histograms, fits, counters and registers where nothing is recorded. |
| `vision_suite_run_images` | Runs the job on every test image: PASS/FAIL, named results, total inspection time, screenshots; `record=true` keeps every cell for the bench, and a run of a design the bench predicted says how many images decided as predicted. |
| `edge_ai_train` | Trains an Edge AI classifier from the labelled training images, one class at a time as you would (filmstrip, in batches for a large class, Collect samples, Ctrl+A, Apply Label, OK), saves and reports the counts and Model Health; `copy_to` copies a trained classifier to other cells with Vision Suite's Copy and Paste instead of training each. |
| `prepare_delivery` | Clears the emulator-only test log rows of a finished job and saves it, before the report. |
| `vision_suite_snapshot` | Shows what Vision Suite shows (optionally on a given image), big, in the dashboard. |
| `document_job`, `open_path` | Job and application report (PDF and HTML) and package; opens files and folders on your PC. |
| `view_image`, `analyze_image` | Look at and measure the customer's images: blobs, bands, rings, sectors, ring inspection. |
| `read_job`, `compare_jobs`, `validate_job`, `get_cells`, `search_jobs` | Read, diff and check any existing job, and find how a function was used before. |
| `lookup_function`, `search_help`, `read_help`, `list_functions` | The In-Sight help installed on your PC. |
| `wait_for_task`, `vision_suite_status`, `get_environment`, `list_accounts`, `list_files` | Helpers. |

## Safety

- **Only Vision Suite writes job files.** In-Sight signs every `.jobx`. The connector never edits or signs one; it
  pastes cells into Vision Suite like a person would.
- **Nothing is lost.**
  - Before the open job is replaced, it is backed up if it has changes that are not saved anywhere else.
  - If Vision Suite rejects something or a check fails, it is reset to a clean job and the job file stays as it was.
  - Existing files are never overwritten without a backup.
- **Only your folders.** The connector reads and writes only inside the folders you choose.
- **Local connector.** Vision Suite control, file access and report generation run on your PC. Your chosen AI host has its own model hosting and data-handling policy.

## Design and presentation

- [Design system](design.md): the Cognex design system as used by the panels and the report.
- [Presentation checks](tests/presentation/README.md): reproduce report fixtures, UI checks and screenshots.

## Reference library and Edge AI

The connector ships curated Cognex reference cards (`docs/reference`): every spreadsheet camera family (IS2800,
IS3800 incl. line scan, IS3900, IS6900, IS8900, L38) with models, sensors, lens and field-of-view tables, lights, I/O
wiring and accessories; lighting, lenses and optics, communications and PLC integration, validation, Vision Suite
tools, the product guide, an expert **spreadsheet playbook** and a catalogue of every In-Sight 26.2 function. It also
indexes your own manuals and datasheets (by default the *Helpful Resources* folder in Documents/OneDrive; newest
version first, cached on the PC). For anything that may have changed, Claude cross-checks cognex.com.

Edge AI (EdgeAIClassify, EdgeAISegment, EdgeAIAnomalyDetect, EdgeAIRead) is used where it beats rule-based tools: high
part variation, cosmetic defects, long tuning. In the PC emulator these tools need the USB licence key; Quick Start
shows whether it is plugged in. Claude trains Edge AI classifiers itself from the labelled training images
(`edge_ai_train`); segmenters and anomaly detectors you train in Vision Suite's property sheet, with Claude's
step-by-step help.

## More

- [docs/design-files.md](docs/design-files.md): the layout template and design files (settings and their controls,
  regions, steps, results, tables, `{Name}` references, the application block, checks).
- [docs/spreadsheet-primer.md](docs/spreadsheet-primer.md): the In-Sight rules the connector follows (names, timers,
  pasting, graphics, speed).
- [docs/troubleshooting.md](docs/troubleshooting.md): common problems and fixes.
- [docs/it-deployment.md](docs/it-deployment.md): for IT, covering what it does, security, checksums, signing and silent install.
- [docs/architecture.md](docs/architecture.md): how it works inside, for contributors.
- [examples/demo-ring-check](examples/demo-ring-check): the demo used above. Try it to see the whole flow in 5 minutes.
- [examples/demo-bracket-measure](examples/demo-bracket-measure): 12 backlit BMP images of a machined bracket with known dimensions, a calibration grid and ground truth, for building and testing a measurement job.
- [CONTRIBUTING.md](CONTRIBUTING.md): building from source, testing and pull requests.

This is a private, internal repository. Ask the repository owner for access, and keep customer images and jobs out of
it.

