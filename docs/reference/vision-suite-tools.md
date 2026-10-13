---
id: vision-suite-tools
title: In-Sight Vision Suite add-on tools and what changed by version
covers: TrainBead, InspectBead, InspectEdgeTrainBeadPath, Charts panel, ExtractHistogram, ExtractColorHistogram, FindLine, Caliper, EdgeAIRead, ViDiELRead, EdgeAIClassify, EdgeAISegment, EdgeAIAnomalyDetect, Profile Job, Timer, CalibrateGrid dot grid, DetectBlobs full ROI, SetJobTimeOut, MQTT, In-Sight 22.1.0 to 26.2.0 release history, In-Sight SDK 6.x
sources: In-SightVisionSuite_BeadInspect_v1.0.pdf (v1.0, 2025-04-16); In-SightVisionSuite_Charts_v1.0.pdf (v1.0, 2025-04-22); In-Sight_ELRead_Spreadsheet_v1.0.pdf (v1.0, 2025-06-26); In-Sight Software Bulletin - RELEASE - In-Sight 25.3.0.pdf (IS11032025, 2025-11-03); RelNotes_ISDK_EN.pdf (In-Sight SDK 6.1.1, revision 6.3.2.8, 2023-05-23); In-Sight Spreadsheet 26.2.0 help installed with Vision Suite (revision 26.2.0.88, 2026-08-08)
---
# In-Sight Vision Suite add-on tools and what changed by version

Newer spreadsheet tools that are not in older In-Sight Explorer habits: bead inspection (TrainBead / InspectBead), the
Charts panel for tuning edge and histogram tools, and the AI text reader EdgeAIRead (called ViDiELRead before 26.1.0),
plus the release-by-release list of what each In-Sight version added. Use it to pick the right tool for a spreadsheet
job, to know which firmware a feature needs, and to avoid known limits.

## Version timeline (what a job needs, by release)

From the 26.2.0 help release history and "About this release", plus the 25.3.0 bulletin. A feature listed here is not
available on firmware older than the release that added it.

| Release | Spreadsheet tools and behaviour that matter for job design | Platform and other |
|---|---|---|
| 22.1.0 to 22.3.0 | First Spreadsheet release (22.1.0); snippet backward compatibility and manual pattern granularity (22.2.0); EL Read tool, mono HDR, CalibrateGrid print utility (22.3.0) | TCP server mode (22.3.0) |
| 23.1.0 | Spreadsheet editor on cameras licensed for spreadsheet; job pass/fail over industrial Ethernet and HMI; Custom View | In-Sight 3800 support; In-Sight Emulator; Backup/Restore |
| 23.1.1 | Notes: EL Read memory grows if the ROI is much larger than the characters, and every training sample retrains all samples (many samples can crash firmware or push training past 20-30 s); trigger interval must be at least 1.5x the job execution time (EasyBuilder note) | |
| 23.2.0 | ReadIDMax reads 1D and 2D codes at once; serial read/write functions | Modbus TCP server; Time Settings (NTP) |
| 23.3.0 | ViDi EL Segment tool | IS3808, IS3812, IS3816 models; Native Mode over serial; multiple custom views |
| 24.1.0 | 2D and 3D ViDi EL tools on L38; Height Map Filter; EL Segment version 2; GetTemperature; Pharmacode in ReadIDMax | In-Sight L38 support |
| 24.2.0 | File retention in WriteImage/WriteData; GetExposureTimestamp; GetElapsedTime; predefined snippets | Windows 11 supported |
| 24.3.0 | Repeat / RepeatUntil loops with StoreData / PlotData; EditMultiGraphics; Jump | Audit logging; virtual COM port; faster edge learning on IS3800 |
| 24.4.0 / 24.4.1 | ViDiELRead flexible fielding and character threshold, improved Pre-Trained v2; EL Segment "Very Small" feature size; L38 X super resolution. A job re-saved on 24.4.0 no longer loads on earlier firmware | In-Sight 8900 and In-Sight 3800 Line Scan support; Single Sign-On; CIP Sync |
| 25.1.0 | **TrainBead / InspectBead**; ViDiELAnomalyDetect; **Job Validation panel**; Autofocus function; **Charts panel** for edge and histogram tools; postal codes in ReadIDMax; PatMaxRedLine max patterns 1000 to 2000 | System Validation utility; HTTPS for WebHMI; Elevated access level |
| 25.1.1 | Encoder delay in ApplyAcquisitionSettings; faster PTP functions | Audit logging no longer invalidates System Validation at every shutdown |
| 25.2.0 | ViDiELRead: Optimize Character Size, manual character size, region defined outside the tool; WriteDiscrete delay override; CalibrateImage back to pixels; Find and Replace; Compare Jobs | EasyBuilder Job Validation step; save jobs and backups while online |
| 25.3.0 (launched 2025-10-31) | **Profile Job** panel; ViDiELRead single character training; **dot grid** and axis options in CalibrateGrid; **Timer** function; blob functions use the full ROI; X/Y ROI values above 9999; WriteResultsBuffer chunking; drag-and-drop job loading; WriteDiscrete delay counted from the trigger on L38 and line scan | MQTT (Enterprise Connectivity utility, MQTT 3.1.1 and 5.0, TLS/mTLS, QoS 0-2); SFTP/FTP server inside Vision Suite; Services & Ports utility; finer gain steps on IS2800; 5 WebHMI connections on ISL38. Bulletin scope: IS2800, IS3800, IS8900, ISL38 |
| 26.1.0 | **ViDi EL tools renamed Edge AI** (EdgeAIRead, EdgeAIClassify, EdgeAISegment, EdgeAIAnomalyDetect); **SetJobTimeOut, GetJobTimedOut, GetJobTimeOutRemaining, GetJobTimeOutElapsed**; Dialog and Wizard functions for the WebHMI; Vision-Guided Robotics; TruCheck grading functions; Glare Removal and SurfaceFX acquisition modes; overlapping software triggers; WriteImage/WriteData accept numeric trigger cells | Native Mode job validation commands; EtherCAT; up to 5 OPC UA clients; System Health panel; MQTT image offload; Ecosystem lights on IS3800 |
| 26.2.0 | GPU acceleration of EdgeAISegment on In-Sight 6900; multi-image frames in the Filmstrip when light sequencing is used; WriteImage can burn overlay graphics into PNG; GS1 Digital Link validation; 3D: PatMax3D auto feature size, new Rectangle3D functions | Multi-Light Hub (up to 4 Ecosystem Lights); lighting sequence (several images, one trigger); password strength rule; OPC UA authentication settings; emulator warns when the Edge AI licence dongle disconnects during training |

## Bead inspection: TrainBead and InspectBead (25.1.0 and later)

**What it does.** TrainBead finds a long, smooth, track-like feature (glue, sealant, thermal paste, gasket, adhesive
strip, open or closed loop) and stores its path, width and edge positions. InspectBead compares each new image with that
trained bead and reports width, coverage, position, step and missing-edge defects. Both are greyscale only (a colour
image is converted automatically).

**When to use it.** Dispensed-bead and gasket checks where the path is fixed relative to the part. For a bead whose path
moves from part to part, the older chain still exists: InspectEdgeTrainBeadPath (help page titled
InspectEdgeInspectBeadPath) feeding InspectEdge and InspectEdgeWidth. The In-Sight L38 has a separate 3D BeadInspect
tool for width and height.

**Workflow (BeadInspect guide v1.0 and help).**
1. Fixture first: the TrainBead Fixture should come from a PatMax tool so the path follows the part.
2. Drop TrainBead, double-click Bead Sample Location and size the circle so both bead edges are inside; Cognex recommends
   a radius about 3x the thickest bead width (radius also sets the search caliper width; a bead wider than the calipers
   fails).
3. Find Bead Paths: proposes up to Max Bead Paths to Find candidates; choose with Selected Bead Path (click out of the
   field to refresh). Edit Found Bead Path to drag nodes, add or remove nodes (right-click) and widen sub-regions.
4. Train Bead Path, then OK. Training is interactive in the property sheet.
5. Drop InspectBead, point its TrainBead parameter at the trained cell, set Defect Limits, then use Edit Fill and Mask
   Areas for masks (ignored sections) and fill edges (allow one missing edge).

**TrainBead inputs (26.2 help, range; default).**

| Parameter | Meaning |
|---|---|
| Fixture | Row, Column, Theta of the bead coordinate system; default 0,0,0 |
| Background Image | Optional image with no bead; the tool subtracts it to raise contrast (subtracted image is not saved with the job) |
| Bead Sample Location | Circle X, Y, Radius (radius default 30) where the search starts |
| Max Width Deviation (%) | 1-100; 50. Search stops where width changes more than this |
| Bead Finding Tolerance | 0-10; 3. Higher = more aggressive in ambiguous areas |
| Bead Find Optimizations | Auto, or manual Bead Color (Light on Dark default / Dark on Light), Bead Width px (10), Min Contrast 1-255 (10). The average width in the sample circle must fall inside Bead Width +/- Max Width Deviation |
| Max Bead Paths to Find | 1-5; 5 |
| Selected Bead Path | 0-4; 0 |
| Caliper Spacing | 1-10; 3. Sets caliper density and therefore the shortest detectable defect |
| Smoothing Factor | 1-10; 3. Higher ignores spiky edges when fitting the path |

Find Bead Paths clears all earlier paths, edits and training. Retraining TrainBead resets every linked InspectBead
(masks, fill edges and defect limits).

**InspectBead inputs.** Bead Edge Position Tolerance 1-1000 % of local bead width (50); Contrast Threshold 1-255 (10,
weaker edges become missing-edge defects); Bead Width Min 1-99 % (50) / Max 101-999 % (150); Bead Coverage Min 1-99 %
(50) / Max 101-999 % (150); Bead Edge Step Max 1-100 % (30); Defect Length Min 1-10 adjacent calipers (3). Each limit can
be switched on or off. The Defects tab shows statistics (defect count, caliper count, contrast, width, coverage, position
shift, step per edge) and a defect table with a Fix button that updates the limit, adds a fill edge or masks the area.

**Outputs.** Both return a Bead data structure (#ERR for invalid inputs) and insert a results table. By default the
results list shows the first 10 defects. Defect types and their GetBeadDefectCount(BeadInspect, Type) codes: 0 all,
1 underfill (coverage min), 2 overfill, 3 too narrow, 4 too wide, 5 step change, 6 missing both edges, 7 missing first
edge, 8 missing second edge, 9 no bead found, -1 defects with several types. GetBeadDefectType returns a bit field in the
same order (no bead found = 256). Per-defect getters (GetBeadDefectLength, Area, Width, Coverage, EdgeOffset, Bound*)
return #ERR when there is no defect. Path getters on TrainBead: GetBeadCount, GetBeadWidth, GetBeadEnclosed,
GetNumCalipers, GetBeadTrained.

## Charts panel (25.1.0 and later)

Charts plot the data behind edge and histogram tools so thresholds can be set from evidence. Supported functions:
Caliper, FindCircle, FindCurve, FindLine, FindMultiLine, FindSegment, InspectEdge, InspectEdgeTrainBeadPath (edge tools)
and ExtractHistogram, ExtractColorHistogram, ExtractHistogram3D (histogram tools).

- Open with View > Charts; a chart appears when the function's Show parameter includes the chart (for edge tools "Show
  All: Input, Result, and Chart"). Unlike In-Sight Explorer, charts are a docked panel, not an image overlay.
- One tab per charting function; the tab shows the cell location, not the symbolic tag. Selecting the cell selects the
  tab and the reverse. Zoom, pan, reset axes, click-and-hold for values.
- In the property sheet a change is plotted only after leaving the edited parameter.
- **Histogram chart:** 256 bins for 8-bit images, bin count on Y; the vertical line is the mean intensity of the ROI.
  The bins add up to the ROI area.
- **Edge response chart (FindLine and others):** first derivative of the greyscale profile; X = offset in pixels from
  the start of the region, Y = score from -100 to 100 (positive dark-to-light, negative light-to-dark, 0 no edge).
  Horizontal bars are the Accept Threshold / Minimum Contrast. Set that threshold below the real edge peaks and above
  noise peaks. Set Edge Width close to the real edge width in pixels: too small or too large gives low, broad peaks.

## EdgeAIRead (ViDiELRead before 26.1.0)

AI text reader for letters, digits and symbols on difficult backgrounds (texture, reflections, mixed colours, curved or
embossed text). It is an Edge AI tool: the camera needs the Edge AI licence (see below). Execution time rises with
reading difficulty and with character-size variation.

| Training mode | Characters | Character box | Size tolerance |
|---|---|---|---|
| User-Trained | whatever you label; at least 3 images, label every expected character | tight around a character | not stated |
| Pre-Trained v1 Standard | A-Z, 0-9, `: / - + &` | tight; best for monospace fonts | -10 % to +5 % |
| Pre-Trained v2 Standard (default) | as v1 | loose, around an average character; variable-width fonts | -15 % to +30 % |
| Pre-Trained v2 Complete | upper and lower case, digits, all printable ASCII, euro sign | between upper- and lower-case height | -15 % to +30 % |

- **Formula:** the 26.2 help table lists 13 arguments, the legacy ViDiELRead calls in the user's jobs use 13, and Cognex's
  26.1-era sample job TimeoutForELTool passes 16. Insert the tool in Vision Suite or copy the formula from a job saved by
  the target firmware (search_jobs) rather than writing it from the table.
- **Region:** must stay inside the image (else #ERR). Leave at least 0.5 character height above and below and at least
  one character width at each side. The ELRead guide recommends one line of text and one font per ROI for size
  optimisation.
- **Character size:** set with the interactive box, External Character Size (two cells, width and height in pixels; both
  must be defined or the tool returns #ERR) or Optimize Character Size (v2 models, estimates from the ROI and rewrites
  width and height).
- **Character Find Threshold:** 0-100, default 50, v2 models only; raise it to drop false characters.
- **Fielding:** Variable (any / numeric / alphabetic / alphanumeric, optional number of lines); Fixed patterns with `\d`
  digit, `\l` letter, `\w` alphanumeric, `\.` any (several patterns allowed, the matching pattern name is returned);
  Flexible fielding with regex-like anchors and capture groups (`.` `\d` `\l` lower `\u` upper `\w` `[...]` `* + ?`
  `{n,m}` `( )`), for example `.*LOT:(\w+).*EXP:(\d{2}-\d{4})`. Only captured text is returned; GetFlexibleFieldingScore
  gives 0-100. Fielding settings are shared across training modes.
- **Single character training (25.3.0):** correct a misread character on a v2 model without retraining; each trained
  character can add 5-10 % run time, so for many corrections switch to User-Trained. After it, External Character Size and
  Optimize Character Size are locked until the samples are removed.
- **Outputs:** String (all characters), Passed (1 / 0 against fielding), per character Index, Char, Score, 2nd Char,
  2nd Score. Getters: GetScore, GetX, GetY, GetWidth, GetHeight, GetAngle, GetCharacterWidth, GetCharacterHeight,
  GetFieldingPattern, GetFlexibleFieldingScore.
- **Run-time changes cost time:** changing the region size or character size at run time can take long enough to miss
  triggers or time out; the first inspection after a change is slower, later ones return to normal. Change them offline.
- **Operator HMI pattern (ELRead guide):** drag the Region setting onto a free cell to create an EditRegion control
  (needs two free rows); link Character Width and Height to an EditRegion with Bend unchecked; drop Optimize Character
  Size onto a cell; right-click each control > Publish to Easy View, rename captions, save, then use Open HMI > EasyView.

## Other recent spreadsheet tools

- **Profile Job (25.3.0, View > Profile Job):** per-cell execution order, Time (ms) including graphics, Tool Time,
  Graphics Time, dependencies, multi-select total. Times differ between camera models and the emulator, and include graphics
  (the status bar and GetAllTime do not).
- **Timer (25.3.0):** `Timer(Time-String, Trigger)` raises an event every interval (`"00:01:00"`) or at daily times
  (`"@8:30, 20:00"`; in a referenced cell prefix with an apostrophe). Trigger codes: -1 none, 32 manual acquire (trigger type
  Single), 200-207 External 0-7. Runs only Online; avoid it where timing within tens of milliseconds matters.
- **CalibrateGrid (25.3.0):** dot targets with or without fiducials besides checkerboards, selectable axes; the grid print
  utility also runs on the emulator.
- **DetectBlobs (25.3.0):** blob functions can use the full image ROI.
- **SetJobTimeOut family (26.1.0):** job time limit and elapsed / remaining / timed-out getters (basis of the connector's
  Speed_* cells).

## Edge AI licensing and platform notes

- Edge AI tools need a licence on the camera. Datasheets show it in the product ID: -SA = all tools, -SR = rule-based only
  (IS3800 Line Scan, IS8900, ISL38); IS2802 -SA = all ViDi EL tools, -SC = EL Classify only. Licence upgrades use the
  License Configuration utility (request file to Cognex Support, .WibuCmRaU update back).
- **Emulator:** Edge AI tools need a CodeMeter licence: a USB dongle, or a Cloud Credential File imported into CodeMeter
  (needs internet; a network drop can crash the emulator during Edge AI work).
- Known issues (26.2 help): Edge AI tools are slower on the first run after a restart; EL Segment trained on the emulator
  gives different results on a camera and vice versa; a job with many edge learning tools can fail to load (UI timeout);
  EdgeAIClassify can fail if ROI width or height is a non-integer multiple of 0.5.
- In-Sight 6900: EdgeAISegment uses the GPU only if trained or retrained on the controller (a model trained on the 6900
  emulator runs on CPU).

## In-Sight SDK 6.x (legacy In-Sight Explorer cameras)

The SDK release notes (titled 6.1.1, revision 6.3.2.8, May 2023) cover the .NET SDK for In-Sight Explorer firmware
6.3.2 (7000 Gen2, 8000, 9000, Advantage Engine), 5.9.2 (5705/5705C) and 4.10.5 PR1 (Micro 1000, 5000, 7000 Gen1); not
supported: Micro 1020, 2000 series, 7020, 7010, 7230, 7430, 7432. Windows 10 Pro 64-bit or Server 2016, .NET 4.5.2,
Visual Studio 2013/2015. Known issues: use SendFileToInSight then LoadJobFile (LoadJobFileLocally fails); call
AcceptUpdate when no visible display control fetches results; go offline before SetExpression. Vision Suite cameras are
not covered; the 25.3.0 bulletin points to WebSDK documentation and an updated In-Sight Explorer job converter.

## Job design notes

- **Check firmware first.** New jobs target firmware 26.2 or newer, which has everything below; older firmware is not
  a target. TrainBead/InspectBead, Charts and Job Validation need 25.1.0+; Profile Job, Timer, dot calibration
  25.3.0+; SetJobTimeOut and the EdgeAI* names 26.1.0+. Jobs re-saved on 24.4.0+ do not load on older firmware. When
  reading a legacy job (24.x-25.x), expect ViDiEL* names and timing with `GetTime` / `GetAllTime(A0)` instead of the
  SetJobTimeOut family.
- **Bead jobs:** fixture to PatMax, radius about 3x bead width, Caliper Spacing as the minimum defect length, Defect Length
  Min to suppress one-caliper noise. Pass logic from GetBeadDefectCount(cell, 0) == 0, wrapping per-defect getters in
  ErrFree. Training is interactive (Find Bead Paths, Train Bead Path), so plan a manual step; the connector cannot paste
  trained data.
- **Edge tools:** read the edge response chart on the worst good image and the best bad image before fixing Minimum
  Contrast and Edge Width; record the chosen values as Setting_* cells.
- **EdgeAIRead:** fix the ROI and character size at design time, use fielding (Passed output) as the read check, and time
  the hardest image; text with large size variation runs slower.
- **Timing:** use Profile Job to find the slow cells; measure on the target camera (emulator timing differs); keep the
  trigger interval at least 1.5x the job time (23.1.1 note); ignore the first Edge AI run after a restart.
- **Licensing:** a feasibility that uses Edge AI must quote a camera with the AI toolset (-SA) and needs the dongle or cloud
  licence on the PC to test in the emulator.

## Sources

- ISVS Tools/In-SightVisionSuite_BeadInspect_v1.0.pdf - In-Sight Vision Suite Bead Inspection, v1.0, 2025-04-16 - TrainBead/InspectBead workflow, masks, fill edges, 10-defect default list.
- ISVS Tools/In-SightVisionSuite_Charts_v1.0.pdf - In-Sight Vision Suite Charts, v1.0, 2025-04-22 - charting functions, panel behaviour, histogram and edge response interpretation, edge width.
- ISVS Tools/In-Sight_ELRead_Spreadsheet_v1.0.pdf - ELRead Auto Character Size, Spreadsheet, v1.0, 2025-06-26 - modes, tolerances, threshold, fielding, Optimize Character Size, HMI controls.
- General/In-Sight Software Bulletin - RELEASE - In-Sight 25.3.0.pdf - bulletin IS11032025, distributed 2025-11-03 (launch 2025-10-31) - 25.3.0 features, single character training run-time cost, MQTT, Timer, Profile Job, product scope.
- IS2800/RelNotes_ISDK_EN.pdf - In-Sight SDK 6.1.1 Release Notes, revision 6.3.2.8, 2023-05-23 - SDK scope, firmware, unsupported models, known issues.
- In-Sight Spreadsheet 26.2.0 help (installed with Vision Suite, revision 26.2.0.88, 2026-08-08): TrainBead, InspectBead, VDA-Bead, InspectEdgeTrainBeadPath, spreadsheet-charts, EdgeAIRead and its VDA page, EdgeAIClassify, EdgeAISegment, EdgeAIAnomalyDetect, EdgeAI-6900-GPU-acc, Timer, profile-job-panel, release-history, about-isez (26.2.0), knownissues, cloud_dongle_license, license-configuration - parameter ranges and defaults, outputs, version history, known issues, licensing.
- Product IDs and toolset suffixes: In-Sight 2800 datasheet (IS2800DS-09-2023), In-Sight 3800 Line Scan datasheet (IS3800LSDS-EN-02-2025), In-Sight 8900 datasheet (IS8900DS-EN-02-2025), In-Sight L38 datasheet (L38DS-02-2025).
- Conflict noted: the help page file InspectEdgeTrainBeadPath.htm is headed "InspectEdgeInspectBeadPath"; the Charts guide, chart help and the 26.2 editor binaries use InspectEdgeTrainBeadPath.
