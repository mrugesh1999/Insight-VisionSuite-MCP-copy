# Changelog

## 1.4.0 – 2026-11-19

- **Operator view on the HMI (`custom_view`).** A layout block builds the "limits table" the user's jobs show on the
  HMI: a title, then per measurement its live value, its Lowest and Highest good values and an OK / OUT light, and a
  GOOD / NOT GOOD row. The settings a row names become the view's own boxes (they leave STEP 1), so the operator sets
  the ranges on the HMI and the job uses them. The build sets Sensor > Custom View Settings before its one save, as an
  engineer does it: Add Custom View, a drag over the block with the formula bar's green check, Size To Contents, Show
  Image and Show Graphics, the default box ("Displays the custom view on login"), the name, OK; then it reads the view
  back from the saved job. Measured on 26.2: the cell pick ends at the grid line nearest the pointer (a drag to the
  middle of J9 picked B4:I8), so the drag ends at the last cell's corner, and a wrong block is picked again (a drag
  straight after Job Status Settings once picked B11:M599). A top-level `custom_view: {range, name, ...}` sets a view on
  any block, also on the open job with a save only. Built and checked on a customer gauging job (four measurements,
  saved view `B11:I17`, shown by default).
- **A delivered job can keep its test log switched off.** `outputs.data.log: false` builds the **Log a line** box
  unticked. A run of a job whose log is switched off (saved unticked) reads the result cells from the grid instead of
  waiting 20 s for a CSV line that never comes, and `read: "grid"` given by name now always reads the grid.
- Diagnostics (read-only unless noted): `--vs dragcells A B [--picking]` (drags over a block, changes the selection),
  `--vs mainpress <id>`, `--vs dlgbutton <caption>`, `--vs togglestates`, `--vs customview <range> <name>` (sets a view
  on the open job, nothing saved).

- **The edge tools' scan direction, measured (issue #39).** In Vision Suite on the 26.2 emulator, one test image with
  bright bars across X and Y, each tool's region laid both ways (function-notes card): FindMultiLine, FindSegment and
  Caliper look along the region's X axis like FindLine, their edges running along Y; FindCurve and InspectEdge look
  along Y, their edges (and FindCurve's arcs) running along X. FindSegment's help has Width and Height the wrong way
  round. A pasted Caliper finds single edges only with scoring methods in its state (its property sheet); edge pairs it
  finds without.
- **TCP packet types, measured.** Online against a listener on the PC, Packet 0 sent the text and CR LF, Packet 5 the
  text and its terminator. With Packet 4 or 6 the TCPClient gives a Device and no #ERR, but never connects and sends
  nothing; a FormatOutputBuffer buffer written with WriteDevice goes out as the terminator alone. The bench reports both.
- **EditPoint's saved position is read exactly.** Its state (Y and X relative to the fixture, the same in image
  coordinates, then the name) was checked against the GetX and GetY cells beside two EditPoint controls in the user's
  jobs. The bench no longer marks it approximate, and takes a name given by another cell, as most field jobs have it.
- None of the 113 composite regions in the user's jobs holds a Polygon subregion, so the bench keeps naming one as
  needing Vision Suite.
- `--cellstate <job> <cell>` prints a cell's saved state as numbers (read-only), to work out a control's layout.

## 1.3.0 – 2026-11-11

- **The bench is checked against Vision Suite, value by value (issue #39).** Two check jobs on the 26.2 emulator
  (synthetic images, 67 Filter cells, every SortBlobs code, registers triggered five times), the bench run on the same
  designs: 1,355 values compared, and after the fixes below all agree except the order of blobs of equal width or
  height and 2 pixels in 8,824 on a ring-shaped region. What Vision Suite does differently from what the bench (and in
  places the help) said:
  - **Refused forms are errors in the dry run.** `GetPixelValue` takes six arguments (Image, Fixture X, Y, Theta, Point
    X, Y), not the help's three; `SortBlobs` its fixture as three numbers; `DetectBlobs` and `ExtractHistogram` need
    their External Region argument (the 19- and 11-argument forms of older jobs are refused); `Minimum`, `Maximum`,
    `ClockedMin`, `ClockedMax` and `ClockedSum` need their Preset; `StoreData` takes four arguments. These were
    warnings or passed unseen, and the paste then failed with "WebException: NotFound".
  - **Registers:** `Maximum` and `Minimum` include this image's value; `ClockedMax`, `ClockedMin` and `ClockedSum` read
    the value from before the trigger (one image behind). The bench had the two pairs the other way round, as the help
    words them.
  - **Filter:** gradients are the difference of the two neighbours (11 on horizontal edges, 12 on vertical ones, 10 the
    larger; they were Sobel sums with 11 and 12 swapped); High Pass is (pixel - local mean) shifted right by one plus
    128; Sharpen's smoothing reaches Smoothness pixels (1-6-1, 1-4-6-4-1, ...) and its Threshold does nothing;
    Threshold Range turns the rest white, the band black with Auto Threshold, swapped when Min is above Max; Stretch
    rounds down; Greyscale Distance's automatic level is the automatic Binarize threshold, not the mean; an even
    kernel is #ERR for every type; `GetThresh` reads only a Binarize filter's Threshold parameter.
  - **SortBlobs:** every Sort By (0 Y, 1 X, 2 Angle, 3 Angular Distance from the Y axis, 4 Distance, 5 Grid Y, 6 Grid
    X with rows and columns grouped as Vision Suite groups them, 7 Width, 8 Height), a turned fixture, Number to Sort 0
    giving one blob.
  - From the installed help (`lookup_function`): `WriteDiscrete` returns #ERR for a value wider than its bits,
    `ReadLatchedUserDataBuffer` checks its Protocol and Byte/Word Order, Edge Magnitude is a dilation minus an erosion,
    Optical Density is 100 log(255) - 100 log(pixel).
  - **`record=true` run live for the first time:** the demo on its ten images, then benched against the recording. The
    decision layer gave 2,627 of 2,627 values identical, the bench's PatMax found the same rings within 0.2 px, and its
    ring-slice histograms were within 1 grey level. "Check against the recording" now lists the differences per
    function and compares what a locator found as a set (in found order it read as hundreds of pixels, the two
    finders listing the same rings in a different order).
  - `bench_design show=` always lists the cells asked for (results used to push them off the line), and `--vs
    openimage` loads an image file. The function-notes card holds the measurements.
  Still open in #39: the edge tools' scan direction and bench versions of Caliper and InspectEdge, the EditPoint and
  composite Polygon state layouts, what TCP Packet 4 sends, and the two rows that need a camera.
- **Builds set the Job Pass/Fail cell.** It is a job setting no paste carries, so every build from a blank job left
  Sensor > Job Status Settings > Watch Cell empty and the result named a step for the user. Now the build sets it before
  its one save, in about 3 s with no mouse or keys: the pass result, failing on #ERR, < 0 and = 0, or what the new design
  field `job_status` says (`{cell, fail_on}`; `{leave: true}` leaves it). A job that has a cell keeps it, so an edit never
  moves the user's choice. The Watch Cell box takes no typing: Select Cell closes the window, a click sent as a window
  message puts the pick on the cell, and the formula bar's green check brings the window back with it; the window has to
  show that cell or everything is cancelled and the result names the step by hand. An edit with `save_as`, no cells and
  `job_status` sets it on the open job.
- **The Home page in front no longer reads as "the spreadsheet editor is not open".** The editor's controls are only in
  UI Automation's tree while its tab is in front, so a job tab behind the Home page looked closed: a connect left it so
  once, and runs stopped on it part way. Whatever is about to use the editor now brings the job tab forward (before each
  image of a run too); a status read leaves the user's view alone and says *the Home page is in front of the job tab*.
  A job tab that really closes in a run is reported with what is open, that the images run are kept and how to go on.
- **Grid runs change no view per image.** The grid is hidden once for the whole run, and the results are read from it
  hidden: its cells keep their values and a cell out of view behaves as with the grid shown. This removes the last Show
  Grid toggles per image, the likely load behind an editor closing in a long run on a 1752-cell job.
- **A leftover folder dialog no longer stops every build.** Windows nobody can see (hidden, or outside every screen) no
  longer count as "a dialog is open", and a Windows dialog left that way is cancelled before a build or Edge AI training,
  as is a 'Select Record/Playback Folder' picker wherever it is.
- **Switching to the emulator from a camera.** `switch_emulator` stopped on the camera's own Save Job window, which it
  left open. A job on a camera is not backed up through Save Job As any more (it stays on the camera), its tab is closed
  for the switch, and a question about saving it stays the user's. `open_job` on a camera stops with what to do. A build
  with `on_camera` still stops at that window, now with the window cancelled and nothing changed.
- `then.press` retraining a PatMax pattern in an open edit is checked live: the pattern trained, the job saved with
  `GetTrained` = 1 and every ring found.
- The check for a job newer than the camera names the Firmware Update steps. `--vs selectcell`, `--vs pastecell` and
  `--vs jobstatus` diagnostics.


- **The bench: tune a design on this PC, go to Vision Suite to build and verify.** Every round of tuning used to be a
  paste into Vision Suite and a filmstrip run (3-15 s per image, up to five rounds), so most of a session was spent
  waiting on Vision Suite. The new `bench_design` works a design's sheet out on the training images on this PC, in a
  second or two per image, and reports per image what the job would decide against the labels. `settings=` tries a
  value without changing the design; `sweep=` tries every combination of up to three settings (60 runs) and names the
  values that decide every labelled image as labelled.
- **Not an In-Sight clone.** The decision layer (math, logic, lookup, text, statistics, trigonometry, controls and their
  saved values, Region/Annulus/Circle/Point/Line/Fixture, geometry from numbers and their getters, about 145 functions)
  is worked out exactly. Cognex's tools are replayed from Vision Suite: `vision_suite_run_images record=true` (or
  `read='copy'`) now keeps every cell's value of every image's saved copy in `Claude-Docs/<Job>/bench-recorded.json`,
  matched by content (the formula and everything it reads), so a moved row still matches and a changed tool, region or
  setting is worked out again. A trained Edge AI classifier's classes and scores replay the same way. Without a
  recording, the bench runs its own approximate versions of the Cognex tools the user's jobs use most, with their
  In-Sight arguments: TrainPatMaxRedLine/FindPatMaxRedLine (a normalised-correlation template match on an image pyramid,
  trained on the design's training image, over the angle range), DetectBlobs and BoundingRectangle, FindLine and
  FindCircle, Filter (every documented type), ExtractHistogram and the Hist* getters, LineFromNPoints, CircleFromNPoints,
  LineToLine, LineToCircle, MidLineToMidLine and SegmentFromLines; the result names every tool it ran itself. A locator
  can also be stood in for by the ring finder, the blob finder or positions measured with `analyze_image`
  (`stand_ins`). Edge AI, ID and OCR readers, InspectEdge, Caliper, bead and colour tools are listed as needing Vision
  Suite; timing and other training are never run on the bench. The demo benches with no stand-in at all: the
  bench's PatMax finds the 24 rings (23 where one is missing) and every image decides as the README says.
- **Values kept between images on the bench.** Count, CountPassFail, Accumulate, ShiftRegister (GetValue and its
  statistics), ComputeStats, OneShot, Latch and LatchString run image after image in the order of the run, each sweep
  combination with its own history, so a previous-against-current check, a counter or a rolling limit is benched too.
  Also Fixtures, SortBlobs (Sort By 4), GetPixelValue, and colour: colour images keep their R, G, B planes and
  ExtractColorHistogram gives the R, G, B, H, S, I channels to the Hist* getters.
- **What is benched is what gets pasted.** The bench builds a design exactly as `import_to_vision_suite` does (layout,
  button presses, blank or base job, then steps) and runs the dry run's validation on it: argument counts against the
  documented signatures, communication codes and names, with the same design hash. `preview_sheet` reports the same
  validation. Only In-Sight's operators are accepted (`+ - * /`, `= == <> != > < >= <=`, `! && ||`): the build's
  validation now makes `%`, `^`, `&`, `|`, `<<`, `>>` and `~` in a written cell an error that names the function to use
  (Mod, Power, BitAnd, BitOr, Concatenate).
- **Events and communications on the bench, as on a camera that is Online.** `$A$0` and Event(1) fire on every image,
  Event(35) before the first; discrete inputs, external events and buttons fire where `inputs=` says. The output cells
  are worked out to what the camera would send, per image, and nothing is sent: WriteDiscrete's lines,
  FormatOutputBuffer and CombineOutputBuffers fields packed by their types (a fraction dropped by `d`, a text cut by
  `sN`, out-of-range values named), WriteResultsBuffer's protocol and byte order, WriteImage and WriteData file names
  and folders in both argument forms, WriteDevice (TCPClient, TCPServer) and WriteSerial strings with their terminator,
  and the events SetEvent queues. FormatOutputBuffer's WithErr and WriteDiscrete's value follow the help (WithErr 0
  still sends the buffer when a value is #ERR; WriteDiscrete holds the value it wrote). ReadDiscrete, ReadUserDataBuffer (in its FormatInputBuffer's types, read with
  GetBufferData), ReadDevice and ReadSerial take `inputs=`.
- **Loops and the clocked registers.** Repeat and RepeatUntil run their cells pass by pass (Iterations + 1 passes,
  GetLoopCount from 0, GetLoopReset in the first pass), StoreData keeps each pass, newest first, ClockedSum,
  Maximum and Minimum show the value before this image's, and ClockedMax and ClockedMin the value after it, as the
  Vision Suite help describes them.
- **Filters and regions one to one.** The five Filter types the bench lacked (8 Fill Dark Holes, 9 Fill Light Holes,
  13 Greyscale Distance, 18 Local Median Normalization, 22 Optical Density) run on it as the Filter help describes them,
  Sharpen takes Gain and Smoothness (a Gaussian) as the help says, and type 16 is refused as In-Sight has none. A Curve bends a region: its centre line, Width long, becomes an arc of Curve degrees with Height across it,
  and +/-360 closes it into a ring; the user's own ring cells come out centred on their fixtures this way. EditPoint is
  read from its saved state where that matches EditRegion's layout (marked approximate), and a Polygon subregion of a
  composite is named instead of misread. `settings=` takes a region `{x, y, w, h, angle, curve}` for an EditRegion and a
  point `{x, y}` for an EditPoint.
- **A camera as the verification target.** `workspace_setup action='connect' device=<name or IP>` connects the
  spreadsheet editor to a camera from Vision Suite's device list (an unknown or ambiguous name is refused with the
  devices listed). Runs there read the grid, say the times are the camera's (the plan holds them to the budget) and
  refuse `record` (record on the emulator). `import_to_vision_suite` builds on a camera only with `on_camera=true`, so
  the job a line runs is never replaced by accident; Edge AI training and delivery stay on the emulator. The setup
  checklist says verification runs work on a camera.
- **Predicted against verified.** The bench never runs the held-back test images, and the plan records its runs but
  counts none: Vision Suite decides. A Vision Suite run of a design the bench predicted ends with *Bench check: Vision
  Suite decided N of M image(s) the way the bench predicted*, naming the ones that differ. On recorded images the bench
  also says how its own versions compare with Cognex's numbers ("Check against the recording").
- **The workflow puts the bench between the dry run and the build** (server instructions, read_guide 'workflow', the
  plan's Next lines for design and refine). The package `.zip` leaves out the bench's working files.
- `import_to_vision_suite`, `preview_sheet` and `bench_design` compile a design in one place
  (`JobLayout.ExpandDesign`).
- `--selftest bench` (CI): the formula engine and its error rules, local histograms, content hashes against a
  reformatted and moved copy of a job, recordings, overrides, stand-ins and predictions, each local Cognex tool on
  synthetic images with known answers (a mark found shifted and turned 20 degrees, blobs with a hole and at the border,
  a slanted edge, a disc, filters feeding a histogram, the fits), and the demo design benched on its ten images with the
  bench's PatMax and with the ring stand-in (the README's verdicts both ways) and replayed from a simulated recording at
  two thresholds. CI also calls `bench_design` on the demo with a sweep.

## 1.2.10 – 2026-10-30

- **Runs load the images' own folder into the filmstrip.** `vision_suite_run_images` loaded a copy of the images
  (hard links in `%LOCALAPPDATA%\ISVS-MCP\playback`) and failed five times on 2026-10-22 and 2026-10-29 with "The
  Record/Playback folder dialog did not take ..." or Vision Suite's "Path does not exist". The cause: with the Microsoft
  Store build of Claude the connector runs in the app's container, and Windows keeps what it writes under
  `%LOCALAPPDATA%` in the app's own copy (`Packages\Claude_...\LocalCache`), which a Vision Suite started from the Start
  menu never sees (one the connector started could, which is why it worked some days). Now a run loads the folder the
  images lie in, as the user does with the filmstrip's Select directory button, and steps First/Next through the frames
  of the images it runs (the training set of a project folder: its frames are matched to all of the folder's files, so
  two files numbered 0008 are still told apart). A filmstrip that already holds that folder is used as it is. Only images
  from several folders, or more than Vision Suite takes into the filmstrip, get a folder of their own, now in
  `%TEMP%\ISVS-MCP\playback`, which Vision Suite sees either way (so do `edge_ai_train`'s class folders);
  `image_sets action='filmstrip'` loads the real folder for 'all' or a whole folder. The old folders are removed when
  the connector starts.
- **A message from the folder dialog is answered, not left open.** Windows shows "Path does not exist" as a window
  under the folder dialog, where the connector never looked: the user had to press OK. The run now reads it, answers
  it, cancels the dialog and says what it said.
- **Edits paste blocks, not cell by cell.** `start_from='open'` without `range` pasted every listed cell on its own
  (about 3 s each; a 466-cell retune took some 25 minutes and the user stopped it). The listed cells are now grouped:
  cells up to three columns and two rows apart share a rectangle, the job's own cells between them are pasted as they
  are, and each rectangle is one paste (in row bands when large). Cells holding trained data, controls the user sets
  (a threshold, a ticked box, a dragged region: the open job may hold a newer value than the file), A0 and cells only a
  `then` step sets are never inside a rectangle unless listed. The dry run lists the blocks.
- **`then.press` works in an edit.** In a design without a layout the press was dropped without a word ("press Train
  part ... (0 cell(s))"): the image was shown with the build switch at 0 and a retrained PatMax pattern stayed untrained
  (#ERR, the trained cell 0). The button's switch (`Setting_<Name>OnBuild`) is now found by name in `base_job` and
  pressed as in a layout build; a job without one is refused with what to do (press the button in Vision Suite, then
  save the open job).
- **Runs that read the grid keep one view.** A run without the job's CSV log hides the grid for each screenshot; from the
  side-by-side view that also cost three Change Split presses per image. The grid now goes over the image once for the
  whole run, each screenshot only turns Show Grid off and on, and the user's split comes back once at the end. A job
  that logs its results (layout `outputs.data`, storage 'local') still runs with no view change at all.

## 1.2.9 – 2026-10-29

- **Every report page fills its page.** The report's page script now lays out each printed page instead of only
  shrinking what overflows. Cards (the reading of the results, a statistics card per image set, where the time goes)
  are packed into the columns that hold the most, at 85 % size or larger, and the last few get fewer, wider columns; a
  results page with nothing else to show takes its first card at down to 70 %. Pictures get the arrangement that shows
  them largest, from their aspect ratio: three figures side by side on one page (pages of at most three, spread evenly),
  and a lone test image with its caption beside it instead of half a page empty. Text in columns (the requirements,
  the steps, maintenance and next steps) uses the fewest columns that keep it at full size, and each text page's
  content grows up to 1.25 to fill the page or shrinks to fit (a search for the largest size that stays clear of the
  footer, so a shrunk page no longer leaves a band empty). On a UV-glue job's report this took 19 pages to 15: no more
  pages with one figure, one image or one card.
- **No more "(continued)" titles.** A page that runs on is titled by what it holds: *Test images #3–#4* (its OK/NG on
  the right), *How the job measures: thin glue failure and no glue*, *Image set statistics · Inspection time* (or *Test
  set statistics* for one card), *How the job works: steps 10–12*, *Appendix: settings 14–26 of 30*.
- **How the job works is the steps in plain English.** One numbered list, a yellow number each, instead of a card per
  sheet section with its tool rows, training regions and the working tables. The steps come from the new
  `application.how_it_works` (`["PatMax finds every part.", {"title": "NO GLUE", "text": "Under 8 % glue in the
  band."}]`), else the sheet's own *How it works:* note one sentence a step (a `NO GLUE = under 8 % ...` rule shows its
  name in bold), else the numbered STEP sections with what each does. Working tables and helper ("engine room")
  sections are no longer shown; the line above the steps names the Cognex tools.
- **Maintenance and next steps flows down two or three columns** instead of two fixed halves (one short, one long, the
  page shrunk to 67 %); the project's camera checks and open questions are groups of their own, without the
  "Camera check:" prefix on every line.
- **Result labels and statistics read properly.** One label over several results in a row (*Glue % / emptiest slice % /
  gap run* left of three cells) gives each result its own part, so a picture's line reads "Glue % 17, Emptiest slice %
  8, Gap run 1" instead of the whole label three times. Result_Pass (the OK/NG chips show it) and Speed_ cells are no
  longer statistics rows or description parts, statistics tables wrap at words, and the timing card is left out when
  the job has no per-step times (the metrics strip carries the time and the limit).
- **Project notes can hold a whole camera check.** `job_memory remember` refused a camera check with its frames and
  readings ("text is longer than 240 characters: say it shorter"), and the dashboard showed the error under
  *Remembering for this project*. A note's `text`, `why` and `user_words` now take up to 500 characters; the digest
  Claude reads still shows each note in one short line.

## 1.2.8 – 2026-10-21

- **Closing Vision Suite is the user's stop.** A user who closes Vision Suite while the connector drives it (to end a
  long Edge AI training, say) got the task's next error instead ("The Vision Suite spreadsheet editor is not open"), and
  Claude took it for a failure to work around. No tool closes Vision Suite itself, so while a Vision Suite task runs the
  connector now looks every second; once it has seen Vision Suite open, Vision Suite gone ends the task the way the
  dashboard's Stop does: Claude's call returns `STOPPED: Vision Suite was closed at <time> while '<task>' was running
  (<step>)`, saying that what Vision Suite had not saved is lost and when the job file was last saved, Claude's next call
  is refused once, the task's row says "Vision Suite was closed at <time>" and the dashboard banner "Vision Suite was
  closed". When the work's own Vision Suite call fails first, that error becomes the same stop (an error with Vision
  Suite's window still open is reported as it is, with no wait). `--selftest dashboard` covers both, with a stand-in
  Vision Suite; the dashboard page previews it with `#closed`.
- **A long build no longer makes the Code tab restart the connector.** Claude's desktop app gives up on a tool call
  60 s after sending it and then restarts the connector, which lost the running build (`Unknown task_id`) and left
  Vision Suite mid-build. Claude sent two `wait_for_task` calls together; the connector answered calls one at a time,
  so the second waited 40 s behind the first and then timed out (three times in a row). Now each `wait_for_task` is
  answered on a thread of its own, and a second wait for the same task answers with its progress at once. Every call
  answers within 40 s of its arrival, time queued and the tool's own work included (before, a build answered after
  45 s of waiting, ~48 s in all). The Code tab (`local-agent-mode-…`) is explicitly one of the 60 s clients;
  `wait_seconds` above what is left of the 40 s is capped. A call still queued after 45 s answers "Not started" instead
  of running past the app's limit, and a queued call the app cancelled is not run.
- `--selftest waits` (also in CI) replays the timeouts with stand-in tasks through the real request loop, without
  Vision Suite: two waits sent together, a wait behind a slow call, a call queued too long, cancellations, the task's
  result at the end, and the dashboard's Stop and a closed Vision Suite (a stand-in) reaching Claude through a wait on
  its own thread, once: the call after it runs.
- **Edge AI tools are pasted on their own, after the rest.** A blank build of a 4,949-cell design with five
  EdgeAIClassify cells in rows 341-345 lost its last table row (B372:O372) while Vision Suite was still creating the Edge
  AI tools, and with the Edge AI table moved up it lost rows 344-345 and about 56 later cells; the same design with the
  five cells pasted one by one after the rest, 4 s apart, landed 4,949 of 4,949. Builds now leave Edge AI tool cells
  (EdgeAIClassify, EdgeAISegment, EdgeAIAnomalyDetect, EdgeAIRead, the ViDiEL* names, OneVision) out of the row bands
  and paste each on its own after the block, with a 4 s wait, before the 'then' steps. The dry run lists them.
- **A saved job that lacks cells of the design is put right, or the build fails.** The check of the saved file found
  the missing row but only reported it, while verify said passed. The build now looks for design cells the saved file
  lacks right after its save, pastes them again into the open job (each run of neighbours in a row as one paste of
  exactly those cells, Edge AI tools on their own) and saves once more. Still missing after that, the build fails like a
  failed check: the job file is put back and the build kept as the check copy.
- **Large designs are pasted in row bands, and a slow paste is called slow.** A 2,407-cell, 404 KB block pasted whole
  did not show in the sheet within the 15 s the connector waited; the refused-cell search then found that both halves
  paste fine and blamed "cells together (for example a name used twice)". Every block over 150 KB is now pasted in row
  bands of 50 KB (Edge AI designs keep 15 KB bands), the wait for a paste to show grows with its size (10 s more per
  100 KB, at most 3 minutes), and when Vision Suite named no cell and each part pastes on its own, the build says it
  was timing, not a cell or a name used twice. A real "WebException: NotFound" is still searched as before.
- **A paste that does not show is pasted once more first.** Right after New Job replaced an open job, a small paste
  did not show twice in a row and pasted fine on the next call; the search then cost 30-60 s and gave a misleading
  reason. A paste that does not show and draws no message from Vision Suite is now pasted again on the same job, with
  the cell looked up afresh, and only a second miss starts the refused-cell search.
- **The landed check reads a cell that shows something.** With a Filter in B2 the build looked at B2, whose image shows
  nothing that tells it from an empty cell, and reported a successful paste as refused, twice. The paste is now seen to
  land by the first text cell of the block (then a number, then a formula that reads no image), and a cell that shows
  "Image" in the grid counts as filled; the refused-cell search judges its parts the same way.
- **An edit without save_as saves over base_job.** `start_from='open'` with base_job and no save_as saved the job as
  ".jobx" (no name) and its design as ".design.json". save_as now defaults to base_job's own file (with overwrite=true),
  and a name with no file name in it is refused for every build, in the dry run too.
- **Saving waits as long as Vision Suite is saving, and a save-only call needs no base_job.** A heavy build (two Filter
  images, 34 PatMax and 32 blob tools) stopped with "Timed out waiting for Vision Suite to save" after a fixed 90 s,
  although the job was fine and a save by hand took 13.5 s. The wait is now 90 s plus 30 times the job's last run time
  (at most 5 minutes) and goes on while Vision Suite shows its Saving Job window or the file still grows (at most 10
  minutes); a Save As dialog left open is closed. On a time-out the build stays open in Vision Suite, unsaved and not
  reset, and the message says how to save it: `start_from='open'` with save_as and no cells now saves the open job
  without a base_job (a bare name goes into the job folder; `dry_run` only says where).
- **Frames on a blank job.** A build with `frame=` stopped with "the job did not finish on the new frame in time": with
  only A0 the run takes 0.2 ms before and after, so the status bar's time does not change, and a frame of the same
  name (one file loaded twice) shows the same picture. While the build's job is still blank, a Record/Playback press
  with nothing to see now counts as done, and a move between two frames of the same name counts in every run.
- **"Licenses not found" is named as the cause.** When the emulator lost its tool licence, builds failed with unrelated
  reasons ("Error.", "the pattern did not train", input argument errors). Verify now checks first for cells showing
  "Licenses not found" and says plainly that the emulator lost its licence: restart it (workspace_setup
  switch_emulator) and check the CodeMeter key. The build report names those cells too.
- **Big designs hand back their task id in time.** Checking a design before the build started took about a minute for
  4,900 cells (each cell looked through the sheet and sorted it again), longer than Claude Desktop waits for a call, so
  the connector was restarted before it could hand back the task id. It now takes about a second; the build also no
  longer reads Vision Suite before its task starts, and the check of the saved file compares cells by address.
- **File dialogs find their Open button by its id.** On some PCs Windows' Open dialog shows its Open button to UI
  Automation as a Pane named after the "Files of type:" label beside it, so Open Image (also a build's `image=`) and
  Open Job (`workspace_setup` ready) stopped at "Open button not found" and left the dialog on screen. The Open (Select
  Folder) button is now found among the dialog's own controls by its caption or else as the dialog's OK button (control
  id 1), whatever it is called; when neither comes within 15 s of the File name box, Enter in the File name box confirms
  the dialog. A dialog is never left open when a step stops: it is cancelled (Cancel by caption or id 2, else the
  window's close) and the message says so, also when it does not take the file in time.
- **File dialogs in OneDrive folders are waited for.** Opened in a OneDrive folder, the Open dialog shows a progress
  bar while the folder loads and builds its lower part (File name box, Open, Cancel) only after that. Open Job, Open
  Image and the Record/Playback folder dialog now wait up to a minute for the File name box, looking at the dialog's own
  controls (its whole tree once, after 10 s: that walk crawls in a OneDrive folder), then for its Open button. The
  connector takes the new Windows file dialog (#32770) rather than whatever window UI Automation lists first (once
  something without a window handle was taken for the Open Image dialog, "File name box not found" followed and the
  real dialog stayed open), and a file dialog is told from a message by its own controls, never by a walk of its tree.
  The folder dialog's path box is no longer looked for by walking the whole dialog.
- **A filmstrip load is checked by name.** `image_sets action='filmstrip'` said "Loaded 6 image(s)" when the folder
  dialog had not taken the folder and the filmstrip still held 4 frames of another project: it counted frames. A load
  now succeeds only when the filmstrip's frames are the folder's images by name (a frame shows its file's name, or the
  counter of a file named the way Vision Suite records, Image_0008_... = "0008"); one that still shows other frames
  stops with "Vision Suite did not load ...", and a folder dialog that is still open is cancelled. When Vision Suite
  takes only some of the images, the result says how many of how many. `edge_ai_train` can no longer collect a class
  from the frames of the class before it.
- **A filmstrip that holds the set is used as it is.** `vision_suite_run_images images='train'` reopened the folder
  dialog although the filmstrip held the 17 training images, because two files numbered 0008 both show "0008" (and two
  show "0010"): the match by label gave up. Frames are now matched to files by name and position: files that share a label
  take the frames with that label in name order (the order Vision Suite loads a folder in), only when there are as many
  such frames as such files, and the run steps through them by position (#7), so both 0008 images run. The same match
  places the images after a load (it knew file names only, so a set of Image_NNNN files was opened one by one
  instead), and `image_sets action='filmstrip'` leaves a filmstrip that already holds exactly the images as it is.
- **Text results with commas no longer shift a run's results.** A job's CSV log line printed text results as they
  are, and the run split the line at every comma: a diagnostic text such as `412.5,388.0 s0.91 | ...` moved every column
  after it, so a PASS read as 0, results took their neighbours' values, extra `Column22` fields appeared and the plan
  scored a run that mostly passed as 1 of 17. The layout's log line now writes text results in double quotes
  (each text value as `Concatenate(Stringf("%c",34),<text>,Stringf("%c",34))`: `Stringf` has no escape for a quote, and `%c` of 34 is the documented way to print one), and the run reads the line as
  CSV with quotes, naming the columns by the job's own `Stringf` (or by a header line the log starts with). A job built
  before keeps its unquoted log: the commas of its one text result are put back into that text (the columns before it
  are read from the start of the line, the ones after it from the end); with commas in two text results the columns
  between them are left out and the run says so, never shifted.
- **A run on an emulator that has lost its tool licence stops and records nothing.** After an hour or a few builds the
  emulator can drop the licence of its vision tools: a Filter or PatMax RedLine cell shows `Licenses not found.`, every
  tool after it `Error in input arguments`, and every image fails in about 2 ms. Runs took that for real FAILs, and one
  was recorded as the held-back test set's re-run (0 of 4). `vision_suite_run_images` now stops with "The emulator has
  lost its tool licence" when a result, a logged value or a saved copy's cell shows the message, or when an image
  without a PASS ran in under 3 ms and every image tool cell (the tools that read `A0` itself) shows #ERR in the grid.
  Such a run records nothing for the report (each image keeps its earlier results) and gives the plan no evidence, so
  it never counts as a run, least of all as the test set's one run. `workspace_setup action='switch_emulator'` now
  restarts an emulator of the same model too (it only ever stopped another model), which brings the licence back.
- **Filmstrip frames that are the training set count as the training run.** A run by `frames` (`#1` .. `#17`) gave the
  plan no set, so the training step kept waiting for `images='train'`. Frames are now matched to the job's image sets:
  a frame loaded from a folder by its file name, a recorded frame by the number in one file name; two images that share
  a number (two recordings) are covered by two such frames when both are in one set with one label, without guessing
  which frame is which. A run that holds every training image and nothing else counts as the training run, whether it
  ran frames, a folder or the files one by one (by file name); 11 of 12 do not. Replay `runs.jsonl` covers this and the
  licence stop.
- **A job chosen in another project keeps its job folder.** `workspace_setup action='choose'` with a new
  `project_folder` and a `job_file` inside one of that project's `<Name>-Claude-<MMdd-HHmm>` folders cleared the job
  folder and never set it again, so `image_sets` answered "No image sets yet" and `job_plan` found no plan although
  images.json and plan.json were right there. The job's own job folder now comes with it when the job lies in one of
  the new project's job folders; any other job starts without one, as before.
- **Image sets leave out images that are not from the camera.** `image_sets create` took every image in the folder:
  two phone photos (another size, colour) landed in the test set and held the plan back. It now reads each image's
  header and leaves out the images that are not like the camera images (another size or colour than most of them, or a
  file that is no image), naming each with why (and the phone model when the photo says); `include=[...]` keeps one.
  `exclude=[...]`, on create or move, leaves out any others, and the size kept in images.json is the camera images', never
  an odd first file's. images.json lists what was left out (`excluded`), so images added to the folder later, for
  example recorded on the real camera, are the only ones `image_sets show` and `workspace_setup` name as new (and
  images of the sets that are gone); `move train=[...]` / `test=[...]` adds new images by file name.
- **A contact sheet of 'all' before there are sets** shows the project's images, numbered as `image_sets create`
  takes them, instead of stopping at "No image sets yet".
- **Designs drafted in Claude's scratchpad are read where they are.** A `spec_file` in `%TEMP%\claude` was refused as
  outside the workspace folders, so designs had to be copied into the project first. A `.json` design there is now
  read (preview, dry run and build); the connector only reads it, and everything it writes stays inside the workspace
  folders.
- **A camera instead of the emulator, and a job newer than the device.** `workspace_setup` warns when Vision Suite is
  connected to a camera rather than the emulator on this PC (builds, test runs and Edge AI training need the emulator),
  and when the chosen job was saved by a newer In-Sight than the connected device runs (a 26.2 job may not load on 26.1
  firmware). The job's version is read from its Job.json alone, not the whole job. Both are warnings: they do not hold
  the setup back.
- **Large classes are collected in filmstrip batches.** The Record/Playback filmstrip holds only so many frames (62 of
  a class of 112 images of 5 MP), and `edge_ai_train` collected only what it held. After loading a class it now reads
  which images the filmstrip took and collects the rest in further batches of that size, each loaded once the one
  before is collected, then labels them all; the result gives collected against asked per class and the number of
  batches.
- **A trained classifier is copied, not trained again.** `edge_ai_train copy_to=['J342', 'J343:J345']` copies the
  trained EdgeAIClassify cell with Vision Suite's own Copy and Paste: the formula bar's address box selects it, the
  toolbar's Copy takes it with its samples, labels and model (data files inside the job, which a JSON paste cannot
  carry), and each target is selected and pasted, waiting until Vision Suite has made the classifier. Relative
  references move with the paste, as a per-row classifier wants. Targets must be empty or hold a classifier and are
  checked before anything is touched; the job is saved once and each copy is compared with the source in the saved
  file (samples, labels per class, formula). `copy_to` alone copies a classifier that already holds labelled samples,
  without training. A job with five identical classifiers took five trainings of about 14 minutes each. Written from
  the steps the user took by hand; not yet run live.
- **Fits through any number of points pass validation.** A dry run refused `LineFromNPoints($A$0, 8 point pairs, 1)`
  (18 arguments) because the help's syntax line, which writes its ellipsis as one character ("…"), was read as a
  maximum of 12 arguments. A syntax line with "…" or "..." now takes any number of arguments, like the help's other
  variadic functions (Sum, Choose, Switch, FormatString ...), and LineFromNPoints (Image, two or more X, Y pairs, Show)
  and CircleFromNPoints (three or more pairs) have their own counts: their syntax line lists three points with "Point
  X 1" twice.
- **Long formulas are caught before the paste.** Vision Suite refused a 1,683-character table formula on its own
  ('WebException: NotFound') while shorter forms of it pasted, and the dry run had found nothing; the refused-cell
  search then took 72 s to name it. The validator now warns about a formula over 1,000 characters and stops at 1,683
  (the shortest length known to fail; the help gives no limit), and when the search names one long cell it gives its
  length as the likely cause and shows the formula cut short. The paste rules in the spreadsheet primer list it.
- **Layout: an 'enable' can be an expression.** In-Sight enables a cell from one other cell, so
  `"enable": "{c:LeftPlane/Found?}&&{c:RightPlane/Found?}"` was refused and designs needed hand-made helper columns.
  The layout now adds the helper itself: a small grey cell right after a step row's formulas (the note moves one column
  right), or a column right of a table with one cell per row, headed `Enable <column>`; the enable points at it. A
  table's `"enable": true` stays true instead of becoming the text "true". A hand-placed cell on such a helper is
  refused, and a hand-placed cell's expression enable is refused with what to do instead.
- **Layout: `{cell:Table/Head/N}` for a fixed row of a table.** Formulas that read fixed rows of a table (a fit through
  rows 0-7, a duplicate check against every row) had to hard-code addresses such as `$H$161`, which moved whenever
  settings, results, steps or the SPEED panel grew: marking two tables `timed` moved every table down 5 rows and gave 96
  circular references. `{cell:Bottom/Fit X/3}` is the absolute address of row 3 of that column, worked out when the
  layout is placed, anywhere in the design (`{cell:Fit X/3}` when one table has the column). The design-files guide
  says how.
- **lookup_function shows what testing found where the help is unclear.** A new reference card, function-notes, holds
  notes measured in Vision Suite, and `lookup_function` shows the ones that name the function under its help page:
  FindLine searches along the region's X axis (its arrow), with polarity and Find By "first" along the arrow, and
  returns a line along region Y spanning the region's height (a 120 x 6 region found a vertical edge, a 6 x 120 one
  nothing), angles positive clockwise on screen; what of that applies to FindMultiLine, FindSegment, FindCurve, Caliper
  and InspectEdge (not measured, so check the arrow); one #ERR point makes a whole LineFromNPoints fit #ERR, contrary to
  how the help reads; and EdgeAIClassify's result table is ranked (`GetClassLabel(cell,0)` and `GetScore(cell,0)` are
  the predicted class and its score), one classifier cell per region, and a trained classifier copied in Vision Suite
  keeps its samples. The function catalog, the Edge AI card and the design-files guide point to them.
- **Results as large pictures, then one overall results page.** The report's Results pages were mostly a table of every
  image's result cells (pick X, Y, angle, height, time), with the pictures small or on later pages. Now the results are
  pictures: the figures (`application.figures`, the job's own measured marks drawn on full-resolution test images,
  `section: "Test results"`, a caption each), then every held-back test image as Vision Suite showed it, large, two per
  page (four for more than 30; `application.images_per_page` sets 1, 2 or 4): its number, OK/NG, file name, label, time
  and a line on what the job found. That line is the description given with `document_job
  descriptions={'Image_0016': 'PICK UP, left plane, 5 on the top layer'}`, else the job's own details line when it is a
  recorded `Result_*Details` cell, else its key results with labels and units ("Rings found 24, Gaps 0"). The training
  images follow only when they are worth a look (a result changed on review, an OK or NG against the image's label, NG
  where no label says what to expect, #ERR in a result, no OK/NG, over the job's time limit); without a test set every
  image is shown. Then ONE Overall test results page: a tile per image set (OK of total after review, NG, not reported)
  and the average and slowest time, then the cards - up to three from `application.results` (`[{eyebrow, title, text}]`,
  Claude's reading of the results: what the test set was, how the job did against the labels, re-runs and limits), a
  statistics card per set (OK and NG, reviewed verdicts, min / mean / max of the key results - a text result such as
  UP/DOWN as how often each came; `application.key_results` picks them - inspection time min / avg / max, and the
  flagged images) and where the time goes; cards that do not fit flow onto "Overall test results (continued)". The
  per-image table, the "All test images" thumbnails and the dark "Inspection evidence" pages are gone. On a printed
  page the pictures take the height the title and captions leave, and the captions of a row line up.
- **A reviewed verdict counts.** A robot pick job returned a part on every test image, so the report said "21 OK / 0 NG"
  although one pick was the wrong part, and there was no way to record that. `document_job reviewed={'Image_0016': 'NG:
  wrong pick - the taller part was not found'}` records a person's verdict after looking at the result (OK or NG first,
  as the job's own OK/NG means it, then why; '' removes one). It is kept with the run in `runs.json` while the image runs
  on the same design, replaces the job's Result_Pass in every count of the report and shows the job's own result beside
  it: the cover reads "Result after review 20 OK / 1 NG" next to "The job's own result 21 OK / 0 NG", the image's page
  has a Reviewed chip and the reason, and the set's statistics card lists it. The application plan counts a held-back
  test image whose verdict differs from the job's result as decided wrong in the latest test run (test after review
  20/21), and a rate under the accept rate goes to the user as any test result does. An image with no recorded run, or a
  verdict that starts with neither OK nor NG, is refused before anything is written.
- **"How the job works" is one card per step, and nothing runs under the footer.** A job with 12 steps and 10 tables
  listed more sections than fit on the page, and the text ran on under the yellow footer band; a 20-section robot pick
  job put 22 entries on one page. Each step is now a card: STEP number, its name in sentence case, the Cognex tool on a
  black chip, and two or three lines (the tool rows that do the work first, a long note cut at a clause), six to a
  page; the working tables follow as small cards, twelve to a page, as "How the job works (continued)". The page script
  still measures every printed page and moves the last cards (or statistics cards) onto a "(continued)" page until the
  footer covers nothing. Then maintenance and next steps, and the appendix (the settings) always last. The spreadsheet
  picture and the named-outputs and functions appendix pages are left out: the `.jobx` is the sheet. The presentation
  checks render a synthetic job with 12 steps, 10 tables and 44 images and fail when anything on a printed page reaches
  the footer.
- **Claude researches the approach, and you agree it before the build.** Claude kept reaching for PatMax and a
  histogram probe for every sub-problem, where edge tools and calipers, blobs, an image filter or geometry fitted
  better, and the plan went from the measurements straight to a layout. The plan's strategy step is now *Research and
  agree the approach* (spine graph 1.1.0): per sub-problem Claude compares 2 or more tools from 2 or more families of
  the function catalog (edge, blob, filter, geometry, PatMax, histogram, Edge AI), measured on the images, and records
  it with `job_plan complete approach=[{problem, candidates: [{tool, evidence}], choice, why}]`. The starter design's
  way is shown as one candidate to compare. A new `approach` check names what a thin approach lacks: a tool that is not
  in the catalog, candidates from one family, no evidence, no numbers for the choice.
- **Agree, Tweak or Comment in the dashboard.** While the plan waits for it, the live dashboard (side pane and chat
  panel) shows the approach above the pictures: the recommended tool per sub-problem with its numbers and the other
  candidates underneath. Agree records the approval in the plan ("Agreed in the dashboard") and moves it on to the
  design; Tweak and Comment record the user's words and the plan stays. Claude's next tool call carries the answer once
  (a `DASHBOARD -` line), the chat panel also says it in the chat, and the page names the revision it shows, so an
  approach Claude changed meanwhile is never agreed unseen. The buttons call the new panel tool `approach_feedback`,
  answered beside Claude's call like Stop.
- **No build before the approach is agreed.** `import_to_vision_suite` refuses a build of the plan's job (a dry run
  and an unsaved edit go ahead) until the user agreed the approach or it was skipped on their word, and says what to
  do. An approval in the chat needs a complete approach, and one given before the approach was recorded is set aside.
  The agreed tools then decide the design check: the starter's tools of families the approach does not use give way.
- Plans made before keep working: a plan frozen with spine 1.0.0 has no approach check, no card and no build hold;
  `job_plan start upgrade=true` adopts the step, and a restart keeps the recorded approach for the user to agree again.
  The plan replays gained `approach.jsonl` (thin and complete approaches, the build hold, the three answers, the design
  check, a plan made before); `--selftest dashboard` checks the page's answer call.

## 1.2.7 – 2026-10-16

- **Run screenshots show the whole image.** The report's run pictures showed the spreadsheet: runs that read the
  results from the grid cut the image pane out of the side-by-side view, which gave a small picture with a strip of the
  sheet, or a sliver of row numbers when the pane was found at the wrong place. Each run screenshot is now taken with
  the grid hidden and Zoom to Fit, so the picture is the full image with the job's graphics and the PASS/FAIL text, and
  the grid comes back for the next image's results. Show Grid works only with the grid over the image, so from side by
  side or one above the other Change Split moves on to that view for the shot and back to the user's view afterwards.
  With the grid hidden the picture is no longer cut to the blue image frame: a region drawn in the same Cognex blue
  (the default region colour) was taken for that frame and the picture was cut down to the region. Live on a
  4096 x 3000 whole-tray job: 4 of 4 screenshots full image (675 x 462 at the PC's display size), the view back to
  side by side after the run. `--vs split [n]` shows the view and presses Change Split.
- **Edge AI classifiers train in one call.** `edge_ai_train` trains the EdgeAIClassify cell of the job open on the
  emulator from the job's labelled training images, the way an engineer does it by hand, one class at a time: the
  class's images go into the Record/Playback filmstrip, Collect samples is ticked on frame 1 (an unsaved edit, whose run
  collects frame 1) and Next collects the other frames, the box is unticked, and the classifier's property sheet labels
  the new images on its Images tab: one image selected, Ctrl+A (sent only once the keyboard focus is checked to be inside
  the property sheet), the class picked, Apply Label, and OK keeps them. Missing classes are added first (Add Class), a
  class that already has its images is skipped, and the job is saved once at the end; the result gives the counts per
  class read back from the saved job and Model Health. `classes={label: class name}` maps image-set labels to the
  classifier's names (`{"good": "FORWARD"}`), `only=[...]` trains some classes, and `collect=false` labels images that
  were collected before a stop or a crash. It stops, changing nothing, when the classifier already holds unlabelled
  images (they would get the wrong class) or when a label has no class of its name. The image grid is read once per
  round and only once Vision Suite is idle: walking it again and again while the classifier retrained crashed the
  spreadsheet editor. No more scratch scripts.
- **Ready for delivery.** `prepare_delivery` clears a finished job's emulator-only TEST LOG rows (the Output_Test*
  cells that log a line per image for Claude's test runs, with their heading; B50:E52 in the cap orientation job) in the
  job open in Vision Suite, saves it over its file and checks the saved file. It refuses when other cells read those
  rows. The design keeps the rows and the application plan stays where it is.
- The orientation graph's Edge AI variant (1.0.2) names `edge_ai_train` as the step after the build, and the Edge AI
  reference card describes the training; the layout's Collect Samples check box is now known to work.
- **Edge AI designs paste in row bands.** A blank build of the Edge AI cap layout (293 cells, 41 KB in one paste) did
  not show in the sheet within the 45 s the connector waits, three times in a row, and the refused-cell search then
  found that each half pastes fine ("the refusal comes from cells together"). Vision Suite creates the Edge AI tool
  while it pastes; in row bands of 15 KB of cells, each pasted once Vision Suite is idle again, the same build landed
  in 6 s and verified 293 of 293 cells. A block holding an Edge AI, ViDi EL or OneVision tool is now pasted in such
  bands by default (`ISVS_MCP_PASTE_BYTES` still decides when set), and when such a paste only did not show in time,
  Vision Suite named no cell: the build says it was slow and does not start the refused-cell search.
- **Save Job As in OneDrive folders.** When the Save As dialog opened in a OneDrive folder (an items view with a cloud
  Status column), every look through the whole dialog crawled, so its File name box was "not found within 60 s" and
  builds and backups stopped, sometimes leaving the dialog open. The box is now reached through the dialog's own
  children (FileNameControlHost > Edit 1001; the Open dialog's 1148), its Save, Open and Cancel buttons are looked for
  among its own controls first, and the replace question inside it without walking the items view. Save Job As also
  takes the new "Save" file dialog, not whatever window appears first. Live: the backup's Save As took 2.4 s instead of
  failing after 60 s. `--vs dlgpress` presses only buttons: in a file dialog id "1" can be a folder of the items view.

## 1.2.6 – 2026-10-15

- **The picture first, Claude's work underneath.** The dashboard shows the picture of the selected step (the newest
  while Claude works) front and centre across the full width, edge to edge at its own proportions with no letterbox, and
  Claude's note under it. Claude's work runs full width below it as one feed of the whole session, newest on top: a
  new row comes in at the top and the older ones move down. The box scrolls back through every row (the connector keeps
  400 instead of 60); the newest-four fold and its "show all" line are gone, and a thin scroll bar shows while the
  pointer is over the feed.
- **Rows that follow the application.** Every row names the job and what it does for it ("Building Cap-EdgeAI in Vision
  Suite", "Running Cap-EdgeAI on the 18 training images", "Running Cap-EdgeAI once on the 36 held-back test images",
  "Checking the Cap-EdgeAI design (dry run)"), and a quiet heading over each group says which step of the application
  plan the rows belong to, by name ("Build with verify"). When the plan moves on, the step that comes next is a row of
  its own on top, under its heading ("Next: Run the training images", "Build with verify: checks passed"), instead of
  "Plan: build checks passed → train run". The live line and the Stop banner use the same words.
- **The corner of the product bar.** On the dashboard it holds Stop (while Claude works), one button that opens the
  finished report (the deliverables card is gone) and the setup chip naming the camera. The Stopped badge is gone: the
  heading and the stopped row say it. In the side pane the bar stays in view while the page scrolls.
- **Cleaner status squares.** Done is a solid green square with a white check, failed a solid red square with a white
  cross, stopped a red outline with a stop square. A failed row no longer also drew the stop square inside its box.
- **Full screenshots, focused on the step.** With display scaling (125 % on this PC) Vision Suite paints at 96 DPI into
  the top-left of a capture, so window and display screenshots were about 80 % picture and the rest black. Every capture
  is now cut to what Vision Suite painted, and the image and sheet parts are found in those pixels. A build's picture
  is the spreadsheet it wrote; runs and image steps show the picture.
- **Plain words in the feed.** A switched setting reads "Collect samples switched on (not saved)" instead of
  "Changing ... Setting_CollectSamples"; a list of images reads "6 images" instead of the raw list; a program error reads
  "The connector could not do this (...)". The plan line names the plan only ("Plan · Edge AI classification"), the
  feed has no title, a plan step back reads "Going back to: ..." with why, and only rows that can be clicked (a step
  with a picture) react to the pointer.
- **Unsaved edits never move the plan.** Switching Collect samples on and off while collecting training images was
  recorded as a build of a new design and sent the plan back to the design step. An unsaved edit and a save of the open
  job without pasting are now recorded as such and leave the plan where it is.
- **The filmstrip takes a list of images** (for example one class of the training set) as a real list, and every list
  gets a playback folder of its own: refilling one shared folder left Vision Suite playing files that were gone
  ("Unable to send image: Parameter is not valid").
- **Emulator times never make or break a job.** The PC emulator's inspection times say nothing about the camera's (a
  trained Edge AI classifier took 9 ms on most images and up to 1 s on a few), so the plan's speed check only reports
  them on the emulator ("for information only; time it on the camera"); the budget (the user's, or one from the line
  rate) is enforced on runs on a camera. Every run now records whether it ran on the emulator.
- **Runs read from the job's CSV log are judged.** A job that logs a line per image (the default layout) ran its images
  from the log, but the run gave the application plan no per-image results ("0 train image(s)"), so the evaluate step
  never judged it against the labels. It now gets the same results as a run read from the grid.
- **The filmstrip is not loaded again for nothing.** `vision_suite_run_images` uses a Record/Playback filmstrip that
  already holds the images, as its description said (it only did with `playback=false`). The folder dialog gets 60 s
  (it opens in the last folder loaded, and drawing "Large icons" thumbnails of 5 MB images kept it busy for 20 s and more), and a dialog that does not close is
  reported as still open instead of "closed again".
- **No more looping search for a refused cell.** When Vision Suite refused a build's paste, the connector looked for the
  cell by pasting halves into blank jobs and judged each half by its first cell; a formatted empty cell (a speed panel
  band such as N12) never shows anything, so it was blamed every time after minutes of new blank jobs. A half is now
  judged by a cell that shows something, and a single text cell is pasted first: if Vision Suite refuses even that, it
  takes no pastes at all and the build stops at once with that reason. A design with an Edge AI tool also gets 45 s
  (instead of 15 s) for its paste to show, since Vision Suite creates the tool's model while it pastes.
- **Switch emulator stops the emulator.** `workspace_setup action='switch_emulator'` always failed with "The emulator
  Stop button is not available": it pressed `StartStop_Button`, which in Vision Suite's Emulator window is the Start
  button of the configuration group, greyed out while any emulator runs. The running emulator's Stop is the button
  beside "Currently Running Emulator" (Vision Suite enables it whenever an emulator runs, whatever is connected to it);
  the switch now presses that one and waits up to 10 s for it, and for Start, to be enabled. If Stop cannot be pressed
  it says what to do (Stop in Vision Suite, or close Vision Suite and run `ready`); a greyed-out Start quotes Vision
  Suite's own tooltip.
- **The job tab is closed before the switch.** After the backup the job tab on the emulator is closed (a question
  about saving it is answered No: its work is in its file or the backup), so the spreadsheet connects to the new
  emulator instead of a tab of the stopped one passing for connected. Another job tab on the emulator, or any other
  question, stops the switch with what to do.
- **Backups go to the open job's own project.** The job open in Vision Suite was backed up into the Claude-Backups of
  the job Claude was working on, even when it belonged to another project. It now goes to Claude-Backups next to its
  own file, and to the chosen job's folder only when it was never saved to a file. Builds back up the open job the
  same way.
- **The tab keeps its name.** The backup check saved the open job as `<name>_check_<time>.jobx`, and like any Save As
  Vision Suite renamed the tab after it; a second try then did not find the job's file ("never saved to a file") and
  backed it up again under the check copy's name. The check copy now has the tab's own name (in a folder of its own),
  names left by older versions are read without their `_check_` parts, and work already in the newest backup is not
  backed up twice.
- `--selftest knowledge` checks the backup folder choice and the job names read from tabs.


## 1.2.5 – 2026-10-15

- **One dashboard instead of a panel per step.** `view_image`, `contact_sheet`, `vision_suite_snapshot`,
  `import_to_vision_suite`, `vision_suite_run_images` and `document_job` no longer open a panel of their own: the host
  gave every such call a new panel, so a build tried three times left three job-report panels in the chat, and a build
  that had no report yet showed its raw tool text (the instructions meant for Claude). The image walkthrough and job
  report panels are removed; everything streams into the one dashboard.
- **The dashboard opens in the browser pane.** The connector serves the dashboard as a page on this PC
  (`http://127.0.0.1:47800/`, the next free port up to 47819 for another connector process), and `quick_start` and
  `workspace_setup` tell Claude to open it in the Code tab's browser pane once per session. It is the same page as the
  in-chat panel, without the setup steps, and reconnects by itself when the Claude app restarts the connector. The
  listener is loopback only, refuses other host names, needs the dashboard's own header and answers only the panel's
  calls (session state, step pictures, opening a deliverable, Stop).
- **Stop.** A Stop button beside the running step ends the Vision Suite operation at once: its row turns into
  *Stopped by you at <time>*, the badge reads Stopped, and Claude's waiting call returns STOPPED right away. The work
  ends at its next step, or is aborted after 1.5 s if it is inside a long Vision Suite wait; no new Vision Suite task
  starts until it has let go, and the dashboard says when Vision Suite is free. Pressed between steps, Stop makes
  Claude's next call stop instead (once). Stopping Claude's turn in the chat never ended a running operation; this does.
- **The picture pane.** The right of the dashboard shows the picture of the newest step that returned one, large, with
  Claude's title and note under it; clicking an earlier step shows its picture until **Latest**. The setup (camera,
  project, job, images) is a chip in the top corner with the details on hover or tap.
- **Notes in plain words.** A failed step's note is its reason without the sentences meant for Claude ("Call
  wait_for_task ...") or the Plan line; plan and memory steps have names ("Plan step approved", "Remembering for this
  project").
- A selected step row no longer breaks its layout (a folder-picker style leaked into it).
- `--selftest dashboard` (also in CI) checks the page, its guards and Stop on stand-in tasks, without Vision Suite.

## 1.2.4 – 2026-10-15

- **The Quick Start dashboard stays live while Claude works.** The connector answered every request in order on one
  thread, so while a tool call waited for Vision Suite (up to 45 s) the panel's status polls queued behind it, timed out
  after 20 s and the dashboard never moved; a panel that opened during such a wait could not even load. The panels'
  own small calls (status, step pictures, browsing folders, opening a file, loading a panel) now have a thread of their
  own and are answered at once. The panels also collect a long step in 10 s waits instead of 40 s, so they no longer
  hold up Claude's next call.
- **The dashboard is Claude's work.** The setup chips (camera, In-Sight version, connection, Edge AI key) and the
  "Latest run" card are gone. A step that looked at a picture (an image, a contact sheet, a Vision Suite screenshot) can
  be clicked to show that picture again below the stream, with previous/next and close (Escape). The connector keeps
  the pictures of the newest 12 such steps in memory only; nothing is written to disk.
- **Deliverables.** Once `document_job` has written the report and package, the dashboard lists them: open the report
  PDF, show the package .zip or the job .jobx in File Explorer (to copy or e-mail it), or open the package folder.
- **All the project's images are used, 80 % training / 20 % test by default.** The image set is every image in the
  project folder and its sub-folders (the connector's own `Claude-*` folders left out) instead of one chosen image
  folder; the panel shows "All N images" instead of an image-folder list. The default split is now 80/20 (was 20 %
  training, 5 to 15 images). Claude may choose another split when the application needs it: Edge AI tools train on many
  labelled images of every class, rules-based tools need a few representative ones; the test set is still run once, at
  the end.
- **The image walkthrough header is right from the start and stays right.** It names the tool's kind (image, contact
  sheet or Vision Suite) before the result is in, and a streaming update that arrives late can no longer replace the
  finished title with a half-written one or restart the typing cursor.

## 1.2.3 – 2026-10-15

- **Quick Start: choosing a project folder no longer fails and falls back to the last project.** Choosing a folder whose
  jobs all sit in Claude job folders (for example `Automatic Feeder\Cap-Orientation-Claude-1013-1544`) threw "Illegal
  characters in path" (a `"?"` placeholder was checked as a path); the panel showed "workspace_setup failed", kept the
  old choices and its folder browser jumped back to the last project. `Setup.IsInside` now never throws, and a choice
  that cannot be used still answers with the setup as it stands, so the panel stays in step.
- **Any folder can be the project folder**, also one without images or a job: Claude builds a new job there and asks in
  the chat where the images are. A Claude job folder (`<Name>-Claude-<MMdd-HHmm>`) or one of the connector's own
  `Claude-*` folders picked as the project resolves to the customer folder around it, with that job folder's job.
- **The project folder step is clearer and idempotent.** The page says what the project folder is (the customer's
  images and job; empty is fine). The folder browser stays where the user is instead of jumping to the parent, the
  chosen project is marked "selected" and its button reads "Selected"; choosing the same folder again changes nothing.
  A project, job or image folder chosen in the chat now shows in the panel too (it followed only project and camera).
- **Project folder first.** Step 2 starts with the project folder (left) and the camera, job and test images follow from it
  (right): the camera list puts the models whose sensor matches the project's images on top (the others stay below, as
  images can come from a cropped area; nothing is picked for the user), and the jobs and image folders are the project's.

## 1.2.2 – 2026-10-15

- **A run that starts on the image already shown no longer times out.** After a build on the first training image,
  `vision_suite_run_images` pressed First and waited 15 s for the display to change, which it never did. A press now
  also counts as done when the status bar's total time changes, or when First/Last reached its end of the filmstrip and
  the buttons are enabled again; if that is not seen either, the filmstrip moves off the frame and back.
- **Stray keys in Vision Suite no longer break a build.** Keys typed while Vision Suite has the focus start an edit in
  a cell (seen: "mssin" in P8), which disables the edit toolbar, so pastes failed and the refused-cell search blamed
  that cell (100 s). Before every paste and every refused-cell search the connector now presses the formula bar's red X
  (Cancel Changes) when it is enabled, and the build log says so. A refused paste explained by such an edit says
  "build again" instead of searching. Escape is still the fallback.
- **An edit whose first cell is below row 40 no longer stops after its paste** (regression in 1.2.1). The check that
  the paste landed selected that cell again through the address box; typing the address of the cell already selected
  moves nothing, so it gave up with "Could not move to cell B92 ... Nothing was pasted" although the paste was in, and
  the edit was not saved. The cell just pasted at stays selected and is not selected again, the address box takes a cell
  that is already selected as reached, and the message says what was pasted.
- **Validation: EdgeAISegment regions are at most 2448 x 2448 px.** Vision Suite refuses a larger one ("The ROI Width
  cannot exceed 2448. The ROI Height cannot exceed 2448."); EdgeAIClassify took 4096 x 3000. A written-out region over
  that size is now a validation error, and the `edge-ai` card says so.
- **The connector keeps its disk use small on any PC**, cheaply and in the background when it starts:
  - program copies an update left (`isvs-mcp.exe.old-*`) are deleted once nothing runs them, at start as well as at
    the next install;
  - self-tests and plan replays always remove their `%TEMP%\isvs-plan-*` folders (also when a check fails, or with
    `--plan-replay`), and folders older than a day that a stopped run left go at the next start or test
    (`ISVS_MCP_KEEP_TEMP=1` keeps them for a look);
  - playback folders (`%LOCALAPPDATA%\ISVS-MCP\playback`, hard links: the images stay) not used for 14 days go. Logs
    are still kept 14 days.

## 1.2.1 – 2026-10-14

- **A build saves the job once.** The checks (`verify`) now run on the job as Vision Suite saved it, instead of on a
  check copy saved first: one Save As per build, so the job runs and the filmstrip goes back to its first frame once.
  If a check fails, the job file is put back exactly as it was (or not created), the failed build is kept as
  `Claude-Runs/<Job>__check.jobx`, and Vision Suite is reset to a clean job as before.
- **No backup check for an edit of the open job** (`start_from: "open"`): it replaces nothing, so the extra Save As
  that compared the open job with its file is gone. Builds that replace the open job (blank or `base_job`) still keep
  a backup when it holds unsaved work.
- **Saving over the open job's own file is one save on the emulator**: the toolbar's Save Job rewrites the file in
  place (Vision Suite ignores a Save As onto the open file), used only when the connector opened or saved the open job
  from that very file. Otherwise, and on a real camera, it still goes through the check copy (two Save As). For a
  series of edits use `save: false` and save once at the end.
- **Runs save nothing.** Without a CSV log, `vision_suite_run_images` reads each image's named result cells from the
  spreadsheet as the job runs (`read: "grid"`, the default): no copy per image, no dialog, no focus needed, the job
  stays open as it is. `read: "copy"` keeps the old way.
- **Runs on an image folder show the right image**: frames loaded from a folder have no counter, so every image ran on
  frame 1 under its own name. Frames are now matched to the files by name; the Record/Playback buttons are waited for
  while the job still runs.
- **Cleaner screenshots**: Zoom to Fit before a run, a blank cell selected, and a result cell out of view brought into
  view by selecting the empty cell next to it (a selected plot cell drew its hidden graphic). The image is cut out at
  the right place with display scaling (Vision Suite paints at 96 DPI; a strip of the grid used to show), and a hidden
  scroll bar no longer cuts its bottom. Text result cells read from the grid keep their text.
- Cells near the top are selected without the focus or keys; cells further down go through the address box again
  (looking them up in the grid took seconds), and a paste far down is confirmed with one lookup. Paste shows a hidden
  grid first.
- **Report**: larger images (8 per "All test images" page, evidence two per page) and figures grouped by section.

## 1.2.0 – 2026-10-14

### Fixes and improvements since 1.1.1
- **The report is written once**, by `document_job`, when the job is final: builds and runs only record results and one
  screenshot per image. `document_job clean_up=true` then moves what the work left (run and check copies, backups,
  screenshots no run refers to, designs of jobs that are gone, a duplicate spec file, the playback folders) to the
  Recycle Bin and lists it.
- **Runs use the Record/Playback filmstrip by default**, and frames can be given by position (`'#12'`) as well as by
  label, so two recordings that share a frame number both run (#7).
- **A file dialog the connector cannot use is closed again** (Cancel, Close, then WM_CLOSE) instead of being left open in
  Vision Suite, and its File name box is looked for over a few seconds while the dialog builds (#8).
- **Vision Suite states that used to stop a build:** a tooltip (the mouse resting on a tab) is no longer taken for an
  open dialog; a formula left in the middle of an edit in the formula bar is cancelled (as the red X does) when it keeps
  Paste disabled; a run mode that cannot be read is read again, and "could not read" is no longer reported as "Online".
- **Saving over the open job's own file** settles between its two saves, retries once, and answers Windows' "already
  exists, replace?" wherever it shows.
- **Region colour formulas (#5)**: `PlotRegion(..., If({Result_Pass},0x32CD32,0xFF0000), ...)` pastes, saves and
  verifies, alone and in a 1,280-cell job; the refusal in the report came from a Vision Suite in a stuck state. A real
  refusal is now traced to its cell by the refused-cell search.
- **Reference cards**: the Cognex Outputs block sums its 16 rows and writes 7 bits; one "select the Job Pass/Fail cell"
  note in the playbook.
- Diagnostics: `--vs menuitem`, `--vs panel`, `--vs acq` (read and set exposure and gain), `--vs dump --rich`.
### Application plans
- **A plan per job (`job_plan`).** After studying and labelling the images, Claude starts a plan with your words (the
  goal, the PASS/FAIL rule, the line rate). The connector routes the request to one of 14 application types
  (orientation, presence, counting, gauging, surface defects, Edge AI, colour, ID, OCR, LED, label, assembly, robot
  pick, 3D) by keywords, image labels, the camera and project memory, the same way on every PC. When the type is
  unclear it asks one question instead of guessing, and each answer names the type it leads to. The plan keeps your
  goal and shows it in every brief.
- **Eleven steps, one bounded loop**: study, measure and label, agree the strategy, design (dry run and preview),
  build with verify, run the training images, evaluate against the labels, refine (at most 5 times, then Claude stops
  and asks you), run the test images once, your acceptance, the report. A failed test comes back to you; it never
  goes into tuning.
- **Checked from real results.** Once a plan exists, every dry run, build, preview, image run and report ends with one
  `Plan:` line (so does any result that moves the plan): the step, what passed or failed and what comes next. The
  checks read only what the connector's own tools recorded (dry runs, builds, image runs with the labels), never
  Claude's words. In 1.2 they advise; nothing is refused.
- **The test set stays honest.** Every run that shows held-back test images counts, whatever it is called (`all`,
  a mix, files named one by one, runs before the plan or before a restart): the test run after one is a flagged
  re-run. Moving failing test images into the training set starts a new baseline instead.
- **One job per plan.** A dry run of another station's design is recorded but never moves the plan, and a design that
  comes back to the one already built does not need a new build. A second job in the same project gets its own job
  folder, plan and decisions.
- **Starter designs** for orientation (two PatMax RedLine models with a margin) and presence (one station, per region,
  or many parts in a tray with the expected count), sized to your images, plus a **calibration build** for threshold
  types: the first training run proposes the thresholds from the score gap between good and bad images. A missing
  part no longer stops the training run: only #ERR in a result counts, and the starters read scores and grey levels
  through `ErrFree` on a cell (Vision Suite refuses `ErrFree` of a formula).
- **Add-on blocks** for counters with a reset, and recipes for 14 more event patterns (image sequences, previous
  against current result, PLC commands, reject tracking, logging, timers) in the new **events and registers** card
  (`camera_reference topic='events-registers'`). They are suggested when your words match, never added silently.
- **Rules-based first.** The graphs follow the Cognex way: locate with PatMax, measure with edge and defect tools,
  decide with a margin. Edge AI comes in as a hybrid where the variation is too high, and its time is measured.

### Project memory
- **`job_memory`** keeps your requirements and preferences in your own words, Claude's decisions with the setting and
  why, open questions and camera checks in `Claude-Memory.json` in the project folder. Plain JSON: read, edit or
  delete it. It never leaves the folder.
- The connector adds what it measured by itself: refine attempts, the thresholds that passed, test outcomes and
  camera checks for functions that behave differently Offline and in the emulator (Timer, Trigger, WriteDiscrete,
  SetEvent, GetOnline). The file prunes itself and stays small. A project you have not picked in this session (a fresh
  Quick Start only suggests last time's) gets nothing.
- The report pre-fills your stated requirements and lists open questions and camera checks under next steps.

### Labels and the dashboard
- **`image_sets` labels** every image (forward / backward / none, good / bad, or Edge AI class names), on create, on
  move or with the new `label` action, with numbers and ranges from the contact sheet. Labels are proposed from file
  and folder names for you to confirm. One table of words serves the labels, the router and the checks (present counts
  as good, flipped as backward); a class the checks do not know counts as FAIL and is named, never skipped.
- The Quick Start dashboard shows the plan in one line ("Plan · Orientation · 8/11 · evaluate failed · refine 1/5")
  and every step change as a row; `quick_start` and `workspace_setup` show the plan and the project memory (also for
  last time's project before you pick it), and the panel's hand-off tells Claude where the plan stands.
- Every dry run, build and preview prints the **design hash** with what the design contains, so a run is always
  tied to the design it ran.

### For contributors
- `docs/reference/graphs` (embedded) and `read_guide application-graphs`: the graph schema and how to add a type or a
  block. The server instructions, the workflow guide and the `design_inspection_job` prompt follow the plan.
- The demo ring check has ten images, enough for a training set and a held-back test set.
- `isvs-mcp.exe --selftest plans` (also in CI): graph schema and references, functions against the catalogue, every
  starter fragment compiled at two image sizes, 33 router golden cases, plan replays of the nine key scenarios,
  project memory cases, a privacy scan of the embedded content and graph version discipline
  (`tests/plans/graph-hashes.txt`). `--plan-replay` runs one replay script.

## 1.1.1 – 2026-10-13

Found while building a real cap orientation job (rules-based and Edge AI) with 1.1.0:

- **The "rejected cell" behind `WebException: NotFound` identified:** `ErrFree` takes a cell or range only, and Vision
  Suite refuses `ErrFree(GetScore(...))` at paste time. The validator now flags any `ErrFree` whose argument is not a
  cell, range or cell name (no false alarm on the 1,776 calls in the user's exported jobs); the primer lists the rule.
- **Saving over an existing file** (a rebuild with `overwrite`, or the run copy `<job>__run.jobx`) no longer times out:
  Windows asks "already exists. Do you want to replace it?" inside the still-open Save As dialog, and the save now
  answers it.
- **A name used twice in a layout** (for example a setting and a result both called `Confidence`) is refused with a
  clear message instead of a misleading circular reference.
- Confirmed live in Vision Suite 26.2: the list, region, button and checkbox controls paste and save byte for byte.
- **A paste never deletes trained or labelled data.** The guard only saw a pattern file at the top of a cell's state,
  so an Edge AI cell (its samples, labels and model are nested in the state) could be pasted over and lose its
  dataset. Now any cell holding such data (files anywhere in its state, Edge AI dataset keys, or an Edge AI, ViDi EL
  or OneVision tool with a state) is protected on the job a design is pasted onto (`start_from: "open"` or
  `base_job`): changing, clearing or re-pasting it is refused before Vision Suite is touched, also in a dry run, with
  what it holds (for example "an Edge AI classifier with 46 samples (36 labelled: NG 20, OK 16; 10 unlabelled) and its
  trained model") and where to change it instead (Vision Suite's property sheet). A PatMax pattern can still be
  retrained by putting its `Train...` function back; an Edge AI cell cannot be re-pasted. Builds from a blank job are
  not affected.
- **A test run keeps unsaved work.** `vision_suite_run_images` re-opens the job file at the end, which used to drop
  anything not saved, such as Edge AI samples labelled since the last save. It now saves the open job to a check copy
  first and compares it with the job file (formulas, names, control values and training data; not the text, counts or
  time some functions keep from the last image). If they differ and the job is the project's own, the old file goes to
  `Claude-Backups` and the open job is saved over it, and the result says so; for any other job, or a job file only
  found by its name, the run stops and asks you to save in Vision Suite first (a copy is kept in `Claude-Backups`).
- **`read_job` shows an Edge AI tool's training data in one line**, for example "Edge AI state: 46 samples (36
  labelled: NG 20, OK 16; 10 unlabelled), 282x211 px each, model data, fails on NG", instead of hundreds of raw keys.

Found while testing that job on the Record/Playback filmstrip:

- **Filmstrip frames really run the job now.** Selecting a thumbnail through UI Automation only highlights it: the job
  never ran on the frame, so "train on frame 0041" trained on the image that happened to be shown, and frame runs waited
  20 s for a change that never came. The connector now presses Record/Playback's First, Previous, Next and Last buttons,
  as a person does, and counts the frames (the highlight does not follow the buttons).
- **Each pattern trains on its own image in one build.** A `then` step can `press` a Train button (`build_trigger`)
  with a `frame` or `image` shown, for example `{"press": "TrainHinge", "frame": "0041"}`: the build goes to the frame
  next to it, sets the switch, shows the frame (the pattern trains), and sets the switch back. One build, one save.
- **Test runs read the job's own log.** A job with a CSV log on the camera's storage (`outputs.data` with
  `"storage": "local"`) is run on the emulator by stepping through the filmstrip and reading one log line per image:
  no job copy saved per image (about 13 s each), no re-open, nothing saved. A filmstrip the user already loaded is used
  when its frames match the set's images (frame "0096" = `Image_0096_...bmp`).
- **No more grid toggling while waiting.** Checking whether the image changed used to hide and show the spreadsheet
  grid twice per look in the overlay view. A look is now one capture of the display (about 50 ms), no click.
- **`GetClock(Now($A$0),...)` is refused at paste time.** The validator now flags any `Get...()` function whose first
  argument is a nested call (none of the user's 11,350 Get calls does that), and the layout's time stamp is `Now($A$0)`
  in one cell with `GetClock(<that cell>, format)` beside it.
- **Simpler outputs.** The "Send the outputs" switch is added only when the design asks for it (`"enabled"`), a log or
  image folder on the camera's own storage is fixed in the job instead of a text box, and the design guide says to pick
  the output by the wiring: the I/O cable is `discrete` (`WriteDiscrete`), a PLC over Ethernet is `plc`
  (`FormatOutputBuffer`), and a blow-off line that stops for good parts wants a PASS line.
- **The CSV log has line breaks.** WriteData appends the text exactly as given (also Offline), so the log line is now a
  `Stringf` ending in `\r\n`; text results such as the class name are written as text, and step rows keep their
  decimals.
- **A locked PC no longer breaks a build half way.** While Windows is locked no program can use the clipboard, so a
  build now checks the clipboard before it changes anything and says so; clipboard writes also retry when another
  program holds the clipboard for a moment.
- **The report PDF is written every time.** The browser that prints it can hand the work to a child process and exit
  first, so the PDF was sometimes missing (or left as `.pdf.tmp`) and the package quietly listed none. The connector now
  waits for the file, prints with a profile of its own each time, and when the old PDF is open in a viewer it saves the
  new one beside it (`<job> (HH.mm).pdf`) and says so.
- **A refused paste names its cell.** "WebException: NotFound" says only that some cell was refused; finding the
  ErrFree one took nine manual builds. A blank build now finds it by itself: it pastes half of the cells into a new
  blank job, then half of the refused half, down to one cell (about nine tries for a 400-cell job), and the error says
  which cell and formula to change. Nothing is saved meanwhile.
- `isvs-mcp --selftest rules` checks these rules without Vision Suite; `isvs-mcp --vs filmstrip Next Next` presses the
  Record/Playback buttons and times each frame.
- **A paste that never lands counts as refused.** After Vision Suite had been idle overnight a refused paste showed no
  message at all; the refused-cell search took that silence for success and blamed the wrong cell. Each test paste is
  now checked for landing in the grid.
- **Edits without a save.** `start_from: "open"` with `save: false` changes the open job and leaves it unsaved (a
  Collect Samples switch, a threshold), and an edit with `save_as` and no cells only saves: one save at the end of the
  work instead of one per change (every save runs the job again and moves the filmstrip to its first frame).
- **Property sheets without the mouse.** A cell's property sheet opens with window messages sent to the grid (the
  pointer never moves); `--vs sheet`, `--vs sheetpress`, `--vs dlgset` and `--vs dlgpress` read and drive a sheet's
  controls (General, Train and Images tabs of EdgeAIClassify). `vision_suite_filmstrip` takes a list of image files,
  for example one class of a labelled set.

Found while moving a ring-inspection job to a closer working distance (8 in):

- **Runs on more than one image no longer time out on the second** (#6). After a run copy is saved, the open job *is*
  that copy, and Vision Suite never rewrites the open job's own file on a second Save As (no dialog, the date never
  changes), so image 2 always waited 90 s and failed. Run copies now alternate between `<job>__run` and
  `<job>__run2`; 22 images ran in one call in 141 s. Any Save As onto the open job's own file (a save at the end of
  unsaved edits) now goes through a copy in `Claude-Runs` first.
- **A long wait no longer restarts the connector.** Requests were handled one at a time on the input loop, so while a
  `wait_for_task` waited 40 s the host's `ping` went unanswered and after about a minute the host restarted the
  connector, losing the running task ("Unknown task_id"). Pings are now answered at once while a tool call runs, and a
  call the client cancels stops waiting (the task keeps running).
- **The report PDF fits its pages.** Every printed page is exactly one 16:9 page: the results, settings, outputs and
  functions tables continue on "(continued)" pages with their headings, the spreadsheet picture has a page of its own,
  evidence images are sized for two rows of three, and a page whose content is still too tall is shrunk to fit
  (measured when the report loads) instead of spilling onto a mostly empty next page (17 pages, five of them
  leftovers, became 15 full ones).
- **The report shows the images.** Every image has one number (#n) on every page. The results table shows each image
  next to its number and file name (a name like `Frame_0016_20261014171520` says nothing about the image), new
  "All test images" pages show every image the job ran on as a numbered thumbnail with its OK/NG chip (the variation
  in the set at a glance), and the large evidence pages pick up to 8 failures and a spread of passes (12 at most).
- **"How the job measures" pages** (`application.figures`): an image with the job's regions drawn on it, as
  `view_image` draws them (cropped, with labels), one figure per part type or variation, two per page; for example
  the glue ring, its 24 slices and the flange reference on a gray, a bare, a black and a gapped part.
- **Report appendix:** a build switch (`...OnBuild`) is no longer listed as an operator setting, a region's Show box
  says what it shows, the regions an operator drags are listed, and a unit is only the short text right of a setting
  (a build switch showed the result panel's label as its unit).
- **Result text out of the way.** `banner.at` and `banner.details_at` place the PASS/FAIL text and the details line
  (image pixels), for parts that fill the image at a closer working distance.

## 1.1.0 – 2026-10-13

### Install
- **One button: Install for Claude Code.** It downloads `insight-vision-suite-setup.exe`, the program itself.
  Double-click it and press Enter: it installs for your Windows user and adds itself to the Claude desktop app, which
  loads it into Code-tab sessions and chats. The zip with `install.cmd` stays for PCs that block `.exe` downloads.
- **The Claude Desktop extension (`.mcpb`) is no longer published.** Extensions are not documented to load in the
  desktop app's Code tab, and a second copy would run the connector twice. The setup warns when the old extension is
  still installed.
- **Claude Code in a terminal** (`claude mcp add --scope user`) is added only with `--claude-code-cli`, or when the
  Claude desktop app is not installed.
- The setup writes `isvs-mcp.exe.config` itself when it was downloaded on its own, prints a short PC checklist and ends
  with the next steps (quit the app from the tray, open the Code tab, type *quick start*).

### Quick Start, in step with the chat
- **Three-step panel** in the Cognex design system: Check PC, Choose, Prepare. It always starts at step 1 and never
  preselects last time's project or camera (they are one-click suggestions). Folders are picked inside the panel.
- **Then a live dashboard instead of a wizard**: every tool call Claude makes streams in as a row (label, what it is
  about, time); a long Vision Suite operation stays live with its current step and a running clock, and its result
  ("Built ... (412 cells)", "11 PASS, 1 FAIL") lands on its row. Counts come from the rows, finished rows step back, the
  check draws itself, and when Claude is idle the stream folds to the newest four rows. Beside it: the latest run's
  OK/NG counts and times, and the setup. Plain HTML/CSS, no framework; it polls a tiny local call, fast only while
  something runs. The panel switches to the dashboard by itself when Claude starts building, and an older panel
  shrinks to one line.
- **Quick Start is for a fresh session or a new project.** Within a project Claude changes the camera, job or images
  from the chat (`workspace_setup`) and never reopens the panel; for a new project it recommends Quick Start.
- **Claude no longer asks in the chat** what the panel asks (`quick_start` opens the panel once; `workspace_setup` does
  the steps without a panel). The panel also tells Claude its state (`ui/update-model-context`).
- **No wasted space**: every panel reports its exact content height. The Details log is gone.
- **IS2802** added to the spreadsheet cameras; the panel suggests camera models whose sensor matches the image size;
  **switch emulator** keeps a backup of the open job if needed, stops the running emulator and starts the chosen model.
- The Edge AI **USB licence key** (CodeMeter) is detected and shown.

### Jobs, images and backups
- **A folder per new job**: `<project>\<Name>-Claude-<MMdd-HHmm>`, created on the first build; nothing mixes with the
  customer's files.
- **Training and test sets** (`image_sets`): images.json lists which originals Claude develops on and which are held
  back to measure the job. Nothing is copied. Runs accept `images='train'` / `'test'` and report per set.
- **Record/Playback filmstrip**: `vision_suite_filmstrip` and `vision_suite_run_images playback=true` load a set with
  Vision Suite's open-folder button (a folder of hard links outside OneDrive, no extra disk space).
- **Backups only when needed**: the open job is compared cell by cell with its own file; identical, blank and the
  connector's own copies are no longer backed up (newest 5 kept). Per-image run copies are deleted after reading.
- Fixes: the design is saved before a build starts and a one-cell patch merges into the job's design instead of
  replacing it; retraining a trained cell is allowed when the design puts the training function back; menus retry when
  Vision Suite builds them slowly; diagnostic copies in Claude-Runs get no report package.

### Expert knowledge
- **Reference library** (`camera_reference`, `search_reference`, `read_reference`): curated cards for the IS2800,
  IS3800 (incl. line scan), IS3900, IS6900, IS8900 and L38, lighting, lenses and optics, accessories, communications and
  PLC integration, validation, Vision Suite tools, the product guide, Edge AI, a spreadsheet playbook and a catalogue
  of every In-Sight 26.2 function; structured camera, lens, light and FOV-table data. The user's own manuals (default:
  *Helpful Resources*) are indexed with the Windows PDF filter, cached, newest version first.
- **Optics calculator**: lens, working distance, field of view, mm per pixel and pixels per feature, using Cognex FOV
  tables where the manuals give them.
- **Controls in the layout template**: interactive regions (EditRegion / EditCompositeRegion with add and subtract
  shapes, optionally following a fixture) with a Show checkbox each, Train buttons with a build trigger, checkboxes,
  lists, text and float settings. Control states are written byte for byte as Vision Suite saves them (self-test).

### Checked against real jobs
An audit of the connector's knowledge, and a read-only scan of 101 In-Sight Vision Suite spreadsheet jobs an
application engineer built (weighted to the 43 largest; only anonymised patterns and counts went into the cards):
- **Rules reach Claude in the Code tab**: Claude Code cuts server instructions at about 2,000 characters, so they are
  now 1,884 (safety and In-Sight rules first); the full method moved into the tool descriptions and `read_guide`.
- **Restart warning**: when a chat runs an older connector than the one installed, `quick_start`, `get_environment`
  and a yellow banner on the panel say to quit and reopen the Claude desktop app.
- **Help lookup**: the In-Sight help's Global_Topics pages (ReadFile, arrays, Map ...) and the whole 3D help are
  indexed; `Sum`, `Max`, `Map` and others no longer return another function's page; every topic links to
  docs.cognex.com for the installed version.
- **Corrected signatures** from the stored forms in real jobs: `WriteImage` (12 arguments), `WriteData` (10),
  `WriteDiscrete` (4-6, with per-model bit limits), `ReadDiscrete`, `TransFixtureToPixel` (7), `Button`, `GetClock`,
  `HistMean`, `TrainMatchColor`/`TrainExtractColor`, `GetAnomalyScore`, the `EdgeAIClassify` order and result reading.
  The validator uses these counts on every PC, so correct real-job forms are no longer flagged.
- **Communications**: new card sections for discrete I/O (packed output word, polarity, limits), the Industrial
  Ethernet block, event-driven sequences, images/data/TCP/serial and the job settings outputs depend on; PLC buffer
  sizes, protocol and byte-order values and discrete bit ranges are checked. Communication cells that cannot work on
  the PC (no PLC, FTP or TCP partner, Offline) are listed as expected instead of failing a build; local file writes
  still count.
- **Outputs block in the layout template**: discrete lines packed into one `WriteDiscrete` word (fail-high by
  default), a PLC packet (`FormatOutputBuffer` + `WriteResultsBuffer` with a byte map), images on fail or all
  (`WriteImage`, timestamped names, server and user in settings), a CSV log - all behind an Outputs enabled setting.
  Regions can be drawn on a filtered image and coloured by a formula.
- **Job Pass/Fail cell**: `validate_job` warns when it is missing or points at an empty or text cell (common after rows
  are inserted), and a build ends with where to set it.
- **Honest usage counts**: the connector's own generated jobs no longer count as "proven use"; inflated counts in the
  cards were removed.
- **Rules first**: the playbook and the Edge AI card now say PatMax location, edge and defect tools and measurement
  first; Edge AI in a hybrid only when variability, anomalies or scratches need it, with its time measured. New jobs
  target firmware 26.2+.
- **Same on every PC**: the installed In-Sight version's own manuals are always in the reference library, and
  `--selftest knowledge` (cards, data, resources, instruction length, optics) runs in CI.

### See it, report it
- **Image walkthrough panel**: `view_image`, `contact_sheet` and `vision_suite_snapshot` show images large in the chat
  with Claude's note; contact-sheet thumbnails open full size. Images are analysed locally, never uploaded.
- **Job and application report** in the Cognex feasibility-deck style, as HTML and **PDF** (Microsoft Edge prints it):
  cover, assessment and findings, requirements and proposed system, camera / optics / lighting, results per set,
  evidence, how it works, appendix, maintenance. `document_job application={...}` fills the application pages.
- `report_issue` and a daily log in `%LOCALAPPDATA%\ISVS-MCP\logs` replace guesswork when a tool misbehaves.

## Earlier — presentation refresh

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

