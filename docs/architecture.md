# How it works (for contributors)

The connector is one Windows program, `isvs-mcp.exe`, written in C# 5 for .NET Framework 4.8 and compiled with the
`csc.exe` that ships with Windows (`build.ps1`). There are no NuGet packages, no installer framework and no internet
access (the one listener is the live dashboard page on `127.0.0.1`, see below). The Claude desktop app (its Code tab and chats) or Claude Code in a terminal starts it and talks to it over
stdin/stdout using the [Model Context Protocol](https://modelcontextprotocol.io).

```
 Claude desktop app (Code tab, chats) / Claude Code in a terminal
      |  MCP over stdio (JSON-RPC)             in-chat panel (MCP Apps): ui/quick-start.html, also served as the
      |                                        side-pane dashboard on http://127.0.0.1:47800/ (Dashboard.cs)
      v
 McpServer.cs  ----------------------------  tools/list, tools/call, resources (guides + panels), prompts, progress
      |
 Toolbox*.cs   tools: quick_start, import_to_vision_suite, vision_suite_run_images, document_job, analyze_image, ...
      |
      +-- Setup.cs              checks the PC; starts Vision Suite, the emulator (via its Emulator window), connects
      +-- JobLayout.cs          layout template -> styled cells ({Name} references, tables, speed panel, result text)
      +-- JobBuilder.cs         applies cells to a blank or existing sheet; Formula.cs validates (In-Sight rules)
      +-- VisionSuiteImport.cs  backup (if replaced) -> new/open job -> Open Image -> paste -> then-steps -> Save Job As (once) -> verify
      +-- VisionSuiteBridge.cs  puts cells on the clipboard in Vision Suite's own copy/paste format
      +-- VisionSuiteUi.cs      Windows UI Automation of Vision Suite (fast routes, screenshots)
      +-- Jobx.cs, Sheet.cs     reads .jobx archives (tar + JSON) - read only, never written
      +-- JobPackage.cs, JobDocument.cs   job report (HTML), sheet picture, design copy, .zip
      +-- ImageTools.cs         local image measurements used to choose regions and thresholds
      +-- Bench*.cs             bench_design: a design's sheet worked out on this PC (formula engine, local histograms,
      |                         stand-ins, recordings of Vision Suite runs by content hash); ToolboxBench.cs is the tool
      +-- HelpIndex.cs          the installed In-Sight help (function syntax, summaries)
      +-- Tasks.cs              long Vision Suite work in the background (task ids, progress)
      +-- Session.cs            what happened this session (events, current task) for the Quick Start panel's live view
      +-- ControlStates.cs      saved state of CheckBox, Button, ListBox, EditRegion, EditCompositeRegion (byte layout)
      +-- EdgeAiTraining.cs     edge_ai_train: Collect Samples switch, the classifier's property sheet (classes, Ctrl+A labels, OK)
      +-- JobFolders.cs         <Name>-Claude-<MMdd-HHmm> job folders, images.json train/test sets and labels, playback folders
      +-- Reference.cs          reference cards + camera/lens/light data (docs/reference) and the user's indexed manuals
      +-- PdfText.cs            PDF text via the Windows PDF filter (no PDF library)
      +-- Plans*.cs             application graphs (docs/reference/graphs), router, plan.json, gates, the Plan: line
      +-- Memory.cs             project memory (Claude-Memory.json in the project folder)
      +-- ToolboxPlan.cs        job_plan and job_memory
```

## The bench (local evaluation)

Vision Suite is slow to iterate in: a paste, a filmstrip run and a screenshot per image take seconds each. The bench
(`bench_design`) works a design's sheet out on this PC instead, so Claude tunes on it and goes to Vision Suite to build,
train and verify. It is deliberately not an In-Sight clone:

```
design --JobLayout.ExpandDesign + PressByName + JobBuilder (+ the dry run's validation)--> Sheet (the cells a build pastes) --> BenchSheet
   per image:  cell value = stand-in (approximate)            if the cell is a stood-in locator
                          | recorded value (exact)            if a Vision Suite run recorded this content hash
                          | input (exact, given)              inputs=: a read, an Event or a Button cell
                          | local function (exact)            decision layer: Bench.ExactFns; events and outputs:
                          |                                   Bench.CommsFns (BenchComms.cs)
                          | local tool (approximate)          Bench.ApproxFns (BenchTools.cs): PatMax train/find,
                          |                                   DetectBlobs, BoundingRectangle, FindLine, FindCircle,
                          |                                   Filter, ExtractHistogram, the fits and measures
                          | "needs Vision Suite"              any other image tool (Edge AI, ID, OCR, InspectEdge ...)
```

- **Paste fidelity** (`Toolbox.DesignSheet`): the bench builds the design as `import_to_vision_suite` does and runs the
  same validation (`JobBuilder.BuildBlank` / `Build` with the known functions, observed arities, documented signatures
  and the camera model), so the report carries the dry run's errors, warnings and design hash. The bench's parser
  takes only In-Sight's operators (`Formula.Operators`); `Formula.OperatorIssues` makes any other operator in a cell a
  build writes an error, with the function to use.
- **Content hashes** (`BenchSheet.Hashes`): a cell's canonical formula (function names lower case, numbers in one form,
  every operator bracketed) with each reference replaced by the hash of the cell it reads, plus its enable and a
  control's value; an output cell adds `|online` (the emulator's #ERR is never its value) and an input its given
  values. Whitespace, redundant brackets, `0xFF0000` against `16711680` and moved rows do not change it; a
  changed tool argument, region or setting changes it and everything downstream.
- **Recordings** (`BenchRecordings`): `vision_suite_run_images record=true` (or `read='copy'`) saves a copy per image
  and keeps every scalar cell value of it in `Claude-Docs/<Job>/bench-recorded.json`, by hash, merged over runs (up to
  30,000 values per image). Structures are not kept; the getters that read them are. A cell whose inputs include a
  Cognex tool takes the recorded value when its hash matches; the local version, where there is one, is still worked
  out to say how close the bench comes ("Check against the recording").
- **Only what the job needs**: a run starts from the `Result_*` cells and the cells nothing reads (graphics last), so a
  tool whose readers are all recorded is never needed itself. Loops run first (`BenchSheet.TopLoops`), so the cells they
  repeat hold their last pass. Timing, other training and image latches are never run
  (`Bench.SkipReason`); a read without an input is listed as one.
- **Semantics**: errors spread to every dependent cell (also through `If`), except `ErrFree` and `CountError`; a
  disabled cell is an error on the bench (on the camera it keeps its last value); angles are clockwise on screen.
- **Local tools** (`BenchTools.cs`) take the In-Sight 26.2 arguments (function-catalog card) and the measured
  conventions (function-notes card). PatMax: the training region's grey levels on the design's training image, found by
  masked normalised correlation coarse to fine on a box-filtered pyramid (about 16 px of template at the coarsest
  level), over the angle range, sub-pixel by parabola, overlapping matches merged by XY Overlap; score = correlation x
  100; scale is not searched. DetectBlobs: the region sampled on its own grid, 8-connected blobs, holes and boundary
  blobs, largest first. FindLine: edges along the region's X axis in bands across its height, a line fitted through them
  (Angle Range limits its tilt). FindCircle: edges on rays from the inner to the outer radius, a circle fitted through
  them. Filter: a copy of the image with the region filtered (kernel rows = height), every documented type (0-15, 17-26).
- **Regions**: a fixture moves and turns a shape (`Place`); a Curve bends a region (`IsCurved`, `CurvedFrame`): its
  centre line, Width long, is an arc of Curve degrees, Height across it, the arc's centre on the +Y side for a
  positive Curve; +/-360 closes it into a ring. Curved regions and composites are sampled as the pixels of their
  bounding box inside the shape (`GridOf`, `Inside`); FindLine in a bent region needs Vision Suite. EditRegion and
  EditCompositeRegion read the relative set of their saved state (Y before X) and place it by their fixture arguments;
  EditPoint is read only when its state has the same layout (approximate); a Polygon subregion is not decoded.
- **Values kept between images** (`BenchState.cs`): Count, CountPassFail, Accumulate, ShiftRegister, ComputeStats,
  OneShot, Latch, ClockedSum, ClockedMax, ClockedMin, Maximum, Minimum and StoreData hold their state per run sequence (`BenchSheet.Run(..., sequence)`; bench_design gives each sweep
  combination its own) and update once per image, in the order of the run. A cell that depends on them
  (`DependsOnState`) is never replayed from a recording, cached or compared. `Repeat` / `RepeatUntil` (`Bench.Loop`)
  forget and work out their range again per pass, with the pass's index and reset in `BenchEval.ActiveLoops`.
- **Events and communications** (`BenchComms.cs`): `Event(code)` is a structure that fires on this image (1 always,
  35 on the first image of a run sequence, the rest only from `inputs=`); `Fires` reads it. Output functions fire on
  their event and record what they would send in `BenchResult.Outputs` (nothing is sent): WriteDiscrete's lines,
  FormatOutputBuffer fields packed by type (`BenchField`), CombineOutputBuffers (128 elements, 4,000 bytes),
  WriteResultsBuffer, WriteImage/WriteData in both argument forms, TCPClient/TCPServer and WriteDevice, WriteSerial,
  SetEvent. Reads take `BenchSheet.Input` values, ReadUserDataBuffer in its FormatInputBuffer's types.
- **Colour**: `ImageTools.LoadGray(path, keepColor: true)` keeps a colour image's R, G and B planes (the other tools load
  grey only); ExtractColorHistogram builds R, G, B, H, S and I histograms (HSI on 0-255) read by the Hist* getters'
  channel argument.
- **Cache**: stand-ins, local tools and image pyramids are kept per image and content hash for the call (trained patterns
  once per call), so a sweep of a threshold costs one evaluation of the sheet per value.
- **Predictions** (`bench-predicted.json`, and in memory for the session): the per-image `Result_*` values of a design
  as written; the next Vision Suite run of the same design hash appends "Bench check: ... decided N of M images the way
  the bench predicted". The plan records `bench_design` in its ledger but no gate counts it.

## A camera as the verification target

Builds, recordings and Edge AI training run on the emulator; a camera verifies. `workspace_setup action='connect'
device=...` picks the camera from Vision Suite's Home page list (`Setup.PickDevice`: name or IP address, letters and
digits only; an ambiguous or unknown name is refused with what is listed) and connects the spreadsheet editor, the same
way as for the emulator. On a camera, `vision_suite_run_images` reads the grid (the CSV log stays on the camera), refuses
`record` and `read='copy'`, and adds the device to its evidence; the plan's speed check then holds the times to the
budget. `import_to_vision_suite` refuses to build on a camera without `on_camera=true`; `edge_ai_train` and
`prepare_delivery` stay on the emulator (`OpenEmulatorJob`).

## Application plans and project memory

The working method is data, not prose: `docs/reference/graphs` holds the spine (11 steps with one bounded loop),
a type overlay per application type with its starter fragments, the route index for all 14 types and the event blocks,
and add-on blocks (schema: [application-graphs.md](application-graphs.md)). They are embedded in the exe and parsed
once.

```
Claude --job_plan / job_memory--> ToolboxPlan.cs --> Plans.cs (router, plan.json), Memory.cs (Claude-Memory.json)
   |
   +-- any other tool --> handler --> ToolResult (+ Evidence, never sent to the client)
                             |
          McpServer.CallTool, or the long task's thread before Done.Set()
                             |
                             v
                    Plans.AfterTool(tool, args, result)
                      ledger entry -> gates of the current step -> move on while they pass
                      -> one "Plan:" line appended to the result -> Session.Note for the dashboard
```

- **Routing** is deterministic: keywords (capped), image labels, signals (a number with a unit, a tolerance, an L38,
  many blobs) and project memory score each type. Confident, composite (two types that combine) or ambiguous, which
  writes nothing and returns the types' questions. Event blocks are only suggested.
- **plan.json** in the job folder holds the resolved graph (spine + overlay + variant + blocks + approvals, frozen
  with versions and a hash), the step, the loop count and a ledger of evidence. Evidence recorded before a plan
  exists waits in a buffer per project (200 entries) and is adopted at `job_plan start`. Writes are atomic
  (`MoveFileEx`); a writer that is behind merges the other chat's ledger entries.
- **Evidence** comes only from the connector's own code paths: the dry run's and build's design hash, job name and
  facts, the verify result, per-image `Result_*` and `Speed_*` values of a run with each image's label and set, the
  preview's hash, the report's application block. Gates read nothing else. Long tasks are observed once, in the task
  thread, for the job folder they started on; the "still working" reply and `wait_for_task` set `PlanObserved`, so
  nothing is counted twice. A project the user has not chosen in this session (a fresh Quick Start only suggests last
  time's) gets no evidence at all, and a plan.json another program holds for a moment is left as it is.
- **Gates** (14 kinds, `Plans.GateKinds`) are advisory in 1.2: a failed gate is reported in the `Plan:` line,
  nothing is refused. The calibration run of a threshold type is reported but not counted; the loop cap and a
  failed test go to the user.
- **Project memory** is plain JSON the user owns. Claude writes requirements and preferences only with the user's
  words; the connector adds attempts, thresholds that passed, test outcomes and camera checks. Pruning is
  deterministic on every write (caps per kind, 300 entries, 64 KB); a file that does not parse is renamed `.bad`.
- **Speed**: an update reads and writes a few KB, evaluates a handful of gates and starts no threads (median about
  4 ms). The connector keeps the text of its own writes, so it never reads them back through the virus scanner.
- `session_status` carries `plan` and `memory` for the Quick Start dashboard, rebuilt only when their files change.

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

Claude Desktop (its chats, `claude-ai`, and its Code tab, `local-agent-mode-<connector>`) gives up on a tool call 60 s
after sending it and then restarts the connector, which loses the running task. `Tasks.Run` starts the work on a
background thread and answers within 40 s of the call's arrival, time queued and the tool's own work before the wait
included (9 minutes for Claude Code in a terminal). If the work is still running it returns a task id, and the model or
a panel calls `wait_for_task`, which waits at most what is left of those 40 s. `notifications/progress` is sent while
waiting. Only one Vision Suite operation runs at a time.

`McpServer.Run` handles requests in order on one worker thread, except: a ping is answered by the reader at once, the
panels' small calls have a thread of their own, and each `wait_for_task` gets a new thread (it only waits on the task's
signal), so a wait never queues behind another call. One call waits for a task at a time: a second wait for it answers
with the progress at once (a task the user stopped gives every wait its STOPPED). A queued call that has waited more
than 45 s is answered "Not started" instead of being run, and a `notifications/cancelled` ends the wait it names or
keeps a queued call from starting. `--selftest waits` replays these cases through the real request loop with the times
scaled down (3 s for 40 s, 4.5 s for 60 s), and checks that the dashboard's Stop and a closed Vision Suite reach Claude
through a wait on its own thread, once (the wait takes the STOPPED notice, so Claude's next call runs).

## The in-chat panel and the side-pane dashboard

Only `quick_start` has `_meta.ui.resourceUri`: it shows the Quick Start panel in hosts that support MCP Apps, such as
Claude Desktop. Every other step streams into that one panel's dashboard instead of opening a panel of its own (the
host gives each tool call with a panel its own copy, so per-step panels would pile up in the chat). The panel:

- is plain HTML and JavaScript embedded in the exe, with no external scripts
- talks to the host with JSON-RPC over `postMessage`: `ui/initialize`, `tools/call`, `ui/message`,
  `ui/request-display-mode`
- receives the tool result as `ui/notifications/tool-result`; the tools return `structuredContent` for it
- falls back to the plain-text result in hosts without panels
- polls `session_status` for the stream of steps (`Session.cs`): every tool call is a row, a long Vision Suite task
  keeps its row running until its background task ends, and a step that returned a picture keeps it (newest 12) for
  `image_preview`. A picture step carries Claude's `title` and `note`.

`Dashboard.cs` serves the same page at `http://127.0.0.1:47800/` (the next free port up to 47819 when another connector
process holds it) with `<meta name="isvs-pane">`: the page then shows only the dashboard and sends its calls as
`POST /call` instead of `postMessage`. Claude opens it in the Code tab's browser pane (the `LIVE DASHBOARD` line of
`quick_start` and `workspace_setup`). The listener is loopback only, refuses other `Host` names, needs the
`X-Isvs-Dashboard` header (which another site's page cannot send without a preflight) and answers only the panel tools:
`session_status`, `image_preview`, `open_path`, `stop_task`.

**Stop** (`stop_task`, `Tasks.StopFromUser`): the running Vision Suite task's result becomes STOPPED and its `Done`
is set, so a waiting call returns at once and its row says *stopped*. The work throws at its next step report; after a
1.5 s grace the thread is aborted (a long Vision Suite wait reports no steps). No new task starts until it has let go.
Claude's next call is refused with STOPPED once (kept three minutes), unless a wait already handed Claude the stop.
`--selftest dashboard` checks all of this on stand-in tasks.

`browse_folders` lets the Quick Start panel choose the project folder without leaving the chat.

## Testing

| Command | What it does |
|---|---|
| `isvs-mcp.exe --selftest` | Decodes and re-encodes every job in the workspace; the bytes must round-trip exactly. |
| `isvs-mcp.exe --selftest knowledge` | The knowledge built into the exe: reference cards, data, resources, instructions length, optics (CI). |
| `isvs-mcp.exe --selftest bench [demo folder]` | The bench (CI): formulas and their error rules, local histograms on synthetic images, content hashes against a reformatted and moved copy, recordings, overrides, stand-ins, predictions, each local Cognex tool on synthetic images with known answers, and the demo design benched on its ten images with the bench's own PatMax and with the ring stand-in (the README's verdicts both ways), then replayed from a simulated recording at two thresholds. |
| `isvs-mcp.exe --selftest plans [folder]` | The application plans (CI): graph schema and references, functions against the catalogue, every starter fragment compiled at 2448x2048 and 1920x1200, the router's golden cases (`tests/plans/routing.json`, 95 % and every ambiguous case flagged), the plan replays (`tests/plans/replay`, each design scenario tagged `case`), project memory cases (`tests/plans/memory.json`), a privacy scan of the embedded content (`ISVS_MCP_PRIVACY_TERMS` may name a local list of names to keep out) and graph version discipline (`tests/plans/graph-hashes.txt`: change a graph only with a version bump). It never uses the user's config or job library. Outside the repo it uses the copy of the test data built into the exe. |
| `isvs-mcp.exe --plan-replay <file.jsonl>` | One replay script with its full output (see `tests/plans/replay/README.md`). |
| `isvs-mcp.exe --doctor` | The quick-start checklist. |
| `isvs-mcp.exe --install [--no-register] [--no-check] [--claude-code-cli]` / `--uninstall` | Per-user install / removal (what `install.cmd` and `uninstall.cmd` run). Adds it to the Claude desktop app; `--claude-code-cli` also to Claude Code in a terminal. |
| `isvs-mcp.exe --setup` | Asks, then installs. A double-click on `insight-vision-suite-setup.exe` (no arguments, a console window instead of Claude's pipes) does the same. |
| `isvs-mcp.exe --call <tool> <json or @file>` | Runs one tool from the command line and waits for long work. `ISVS_MCP_SAVE_IMAGES=<dir>` saves returned images. |
| `isvs-mcp.exe --vs status / capture / menu / title / open / newjob / saveas / dialog / profile` | UI Automation diagnostics. |
| `examples/demo-ring-check` | An end-to-end test: build it from scratch, run its four images, check the report. See its README. |
| `scripts/capture-html.ps1` | Renders a report or panel to PNG with Edge (used for `docs/images`). |

Test against a scratch job (File > New Job) or the demo, never a customer's job.

## Backlog from the user's jobs (not implemented)

These come from the verified review of the user's 85 exported jobs with cells (anonymised; counts only). Keep them out
of the embedded guides (design-files, spreadsheet-primer) until the code exists, and check the code first: some items
may have landed since this list was written. The reference cards already document the facts behind them.

### validate_job (src/Formula.cs ValidateSheet)

| Check | Hits in the corpus |
|---|---|
| `passFailCell` empty while a `Result_Pass` / `Job.Pass` cell exists, or pointing at an empty or text cell | 21 of 85 jobs (19 at an empty S17 with Job.Pass at S23; 2 at a header), plus both connector-built jobs |
| `passFailCell` differs from the cell named `Job.Pass` / `Result_Pass` (info only; may be deliberate) | 1 further job |
| `If(cond,k,k)` with the same constant in both branches | 2 jobs, no false positives |
| Identical `Status`/`MultiStatus` formula with an absolute reference in 3+ consecutive rows of one column | 1 job (the limits-table defect). Do not use the looser rule "3+ rows share an absolute reference": it fires in 33 of 59 jobs because per-part tables repeat `GetX($A$9,B9)` |
| EdgeAIClassify / ViDiELClassify 10th argument not a cell holding `CheckBox(...)`, or that box ticked (1) in a saved job | 0 of 46 calls (all compliant) |
| SetJobTimeOut family or EdgeAI* names used while the camera firmware is below 26.1.0 | only the 2 connector-built jobs use the timers; they target 26.2 |

### Layout template (src/JobLayout.cs)

| Field | Builds | Seen in the user's jobs |
|---|---|---|
| Job Pass/Fail cell (`job_status`, set by the build) | `passFailCell` = Result_Pass, condition 11 (Sensor > Job Status Settings, through UI Automation) | 17 of 59 jobs set it |
| `speed.mode: "gettime"` (only for legacy firmware below 26.1.0) | `GetTime(cell)` per timed row; total = `GetAllTime(A0)` alone in its cell | 39 of 59 jobs on 24.4-25.3 |
| `banner.border: true` | `$A$0`, GetX/GetY/GetWidth-1/GetHeight-1 helpers and four `PlotLine(img,...,"",If({Pass},0x32CD32,0xFF0000),1,0,0)` | 32 of 85 jobs |
| `results[].min` / `results[].max` | limit columns, row result `InRange(value,min,max)`, a `Status(row,"OK","NG","",0x00FF00,0xFF0000,0xFFFF00)` LED; Result_Pass = And of the row results unless a pass formula is given | limits tables in 2 jobs |
| `status_led: true` | `Status({Pass},"PASS","FAIL","",0x00FF00,0xFF0000,0xFFFF00)` next to Result_Pass | Status in 20 of 59 jobs |
| `counters: true` | `CountPassFail($A$0,{Pass},{Reset})`, Result_PassCount / FailCount / ErrorCount / TotalCount and a `Button("Reset")` setting | framework jobs (30 of 85) |
| `navigation: true` | one `Jump("STEP n  title",$B$row)` per step beside the STEP 1 title; `Jump("Top",$A$0)` on every step title | 2 jobs |
| step `switch: true` | `ListBox("Off","On")` + `CheckBox("Include in PASS")` in the step title row; rows get `[enabled-if]`; the step counts as `If(on&&include,stepPass,1)` | 20 snippet blocks in 5 jobs |
| step row `results: ["X","Y","Angle","Score"]` | header text above and getters to the right of the tool cell, like Vision Suite's inserted result table | 205 of 217 column-A tool cells |
| framework guard | detect `Job.Pass` / `'End` in column Z and keep panels out of S..Z, or refuse | 30 of 85 jobs |
