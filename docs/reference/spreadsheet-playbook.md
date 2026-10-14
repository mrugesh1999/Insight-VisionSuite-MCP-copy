---
id: spreadsheet-playbook
title: In-Sight spreadsheet application playbook
covers: how an expert solves In-Sight spreadsheet applications - approach, recipes per application type, interactive and composite regions (EditRegion, EditCompositeRegion), External Region, image filters, fixturing, speed, PASS/FAIL logic and PLC outputs, Edge AI versus rule-based tools (rules first, hybrid Edge AI), the user's house style and the Cognex S..Z framework, Job Pass/Fail cell, rings with Curve 360, ShiftRegister, events, firmware 26.2 target
sources: installed In-Sight 26.2 help (Help_InSight revision 26.2.0.88; Help_InSight3D); Cognex sample jobs in C:\ProgramData\Cognex\In-Sight\In-Sight\26.2.0\SampleJobs; Cognex predefined snippets and other formulas found in the user's job library (search_jobs); cell states decoded from the user's .jobx files; review of 101 of the user's own Vision Suite jobs (anonymised, counts only)
---
# In-Sight spreadsheet application playbook

How an experienced Cognex application engineer builds an In-Sight 26.2 spreadsheet job: what to do first, which tools
fit each application, how to give a human draggable regions instead of hard-coded numbers, and how to keep the job fast.
Statements come from the 26.2 help or from real jobs. Anything marked "(inferred)" is expert practice or a conclusion
from job data that the help does not state; verify it on the target camera. Exact parameter lists:
`lookup_function`; argument order the user really uses: `search_jobs`; every function by category: the
`function-catalog` card. New jobs target firmware 26.2 or newer. Jobs saved on older firmware (ViDiEL* tool names,
timing with `GetTime` / `GetAllTime`) are legacy: read them, do not target them. Counts marked "the user's jobs" come
from a review of 101 of the user's own Vision Suite jobs (85 with cells), excluding jobs this connector built.

## Approach

1. **Study the images first.** Look at good parts, every defect type and the worst-case good part. Measure sizes,
   positions and grey levels (or colours) of what must be found and of what must be ignored. Note part-position
   variation (shift, rotation, scale) and lighting variation.
2. **Fix contrast with lighting and optics before software.** A feature that is not clearly visible in the raw image
   cannot be inspected reliably. Choose light type and angle for the feature (back light for silhouettes and gauging,
   low-angle or dark-field for scratches and embossing, diffuse or dome for shiny curved parts, colour or filters to
   separate colours). See the `lighting` and `lenses-optics` cards. Use the minimum resolution that resolves the
   smallest feature with 3-5 pixels across it (inferred rule of thumb).
3. **Locate the part.** One robust locator (PatMax RedLine, edges or a blob) gives X, Y and angle. Check that it is
   found on every image, including bad parts, and that its score has margin.
4. **Fixture everything else to it.** Every inspection region is defined relative to the locator result, so it moves
   and rotates with the part. Regions stay small and tight.
5. **Inspect inside fixtured regions** with the simplest tool that separates good from bad: histogram before blob,
   blob before pattern, rule-based before Edge AI. **Rules first:** the most practical, bulletproof deployments are
   PatMax RedLine to locate, then edge and defect tools, then measurement. Add Edge AI (classify, segment, anomaly) as a
   hybrid only when it makes the job simpler: part variability too high for a pattern match, anomalies with no fixed
   form, or segmenting scratches. Edge AI adds processing time that depends on the camera hardware, so measure what it
   adds before choosing it. Simplicity over complexity, if it does the job.
6. **Decide** in plain logic cells: each check produces 1 (pass) or 0 (fail), errors are turned into fail on purpose
   (`ErrFree`, `CountError`), and one job pass cell combines them.
7. **Display** a clear PASS/FAIL and the reason on the image, region outlines in pass or fail colour.
8. **Output** the decision and key values to the PLC (`WriteResultsBuffer`, discrete outputs, named cells or OPC UA).
9. **Measure time** on every test image (`SetJobTimeOut`, `GetJobTimeOutElapsed`, Profile Job) and tune the slow
   tools; report what each Edge AI tool adds. Run all test images, including the hardest good part and the subtlest
   defect, and keep margins on every threshold.
10. **Make it editable.** Put every threshold in a named edit control (`EditInt`, `EditFloat`), every region in a
    draggable region control (`EditRegion`, `EditCompositeRegion`), and label the sheet so a technician can adjust it.

## The block pattern Cognex uses (predefined snippets)

The predefined snippets in Vision Suite build every tool as the same block. This layout is in the user's library many
times and is a good model:

```text
A3  $A$0                                                    input image (alias, so the block can take a filtered image)
B3  Fixture($A$3,0,0,0,0)                                   input fixture (0,0,0 = image coordinates)
C3  EditCompositeRegion($A$3,0,0,0,1,1,1,1,1,"Model",0)     training region, draggable
D3  EditCompositeRegion($A$3,GetX($B$3),GetY($B$3),GetAngle($B$3),1,1,1,1,1,"Search",0)   search region, follows B3
D4  $D$3                                                    region passed to the tool
G4  TrainPatMaxRedLine($A$3,0,0,0,1076,812,440,320,0,0,$C$3,0,0,$A$12,$A$12,$B$12,$C$12,20,$F$4||$D$12,$D$12,0,0)
A6  EditInt(1,1024)   B6 EditInt(0,100)   ...               settings as edit controls
A7  FindPatMaxRedLine($A$3,0,0,0,1076,812,440,320,0,0,$D$4,$G$4,$A$6,$B$6,$E$4,1,0,$C$6,$D$6,$E$6,100-$F$6,100+$F$6,70,0,60,$G$6,IF($B$9&&$H$9,3,IF($B$9&&$H$10,2,0)))
B7  PlotCompositeRegion($A$3,$D$3,"",if($E$9,0x32CD32,0x00FF0000),$B$9&&$H$10)
C8  TransPatternsToFixture(0,0,0,$A$7,$H$8)                 found parts as a Fixtures list for the next blocks
H8  getnfound($A$7)
E9  getnfound($A$7)&&(counterror($A$7)==0)                  tool pass
G9  if($B$9&&$C$9,$E$9,1)                                   counts for the job only when enabled and included
A11 CountPassFail($A$0,$E$9,F11)                            pass, fail, error counters
G12 gettime(A3:H11,A12:F12)                                 execution time of the block
```

The next block takes its fixture from the previous one: `B15 Fixture($A$3,GetX($C$8,0),GetY($C$8,0),GetAngle($C$8,0),0)`.
The snippets name cells with dots (`Pattern_1.Pass`); the connector's paste rejects dots, so use `Result_*` style names
instead (see the `spreadsheet-primer` doc).

## The user's house style

Counts come from 85 of the user's exported jobs with cells: 59 distinct jobs built by the user after merging
near-duplicates and leaving out 2 connector-built jobs. Match this style when building or editing the user's jobs.

**Tool column and result table.** The main tools (PatMax RedLine, Edge AI, FindLine, FindCircle) sit in column A. The
getters Vision Suite inserts with them sit in the same row, under a row of text headers:
- PatMax: `'Index 'X 'Y 'Angle 'Scale 'Score`
- histograms: `'Thresh 'Contrast 'DarkCount 'BrightCount 'Average`
- classifiers: `'Health 'Num Classes 'Index 'Label 'Num Images 'Score`

217 tool cells sit in column A in 54 jobs. 205 of them have their getters in the same row, and 149 have a header row
directly above. 47 jobs stack two or more tools down column A. Per-row tools of a table (ExtractHistogram, DetectBlobs,
InspectEdge, beads) sit to the right, in the table's rows. Section titles are plain text (`'LOCATE PART`).

**Cognex framework in columns S..Z** (30 of 85 jobs, 11 distinct). Each block has a title, a version number and `'End`
in column Z. Addresses are examples; copies place the blocks a few rows higher or lower (a 19-job family has Job.Pass at
S23).

```text
Job pass/fail     S15 'Job Pass/Fail
                  S16 Job.ToolsPass = $G$9&&$G$20&&...      one "counts for the job" cell per tool
                  S17 Job.Pass = ErrFree($S$16)             T17 Job.Fail = !$S$17
Counters          S19 CountPassFail($A$0,$S$17,X19)  X19 Button("Reset")  GetPassCount / GetFailCount / GetErrorCount / GetTotalCount
Border            U16 $A$0, V16 GetX($U$16), W16 GetY($U$16), X16 GetWidth($U$16)-1, Y16 GetHeight($U$16)-1,
                  Z16..Z19 4 x PlotLine($U$16,x0,y0,x1,y1,"",If($S$17,0x32CD32,0x00FF0000),1,0,0)
Discrete inputs   Y56 ReadDiscrete($A$0,1,3)
                  T57 If(BitAnd(ErrFree($Y$56),Power(2,$S57-1)),1,0)      S57 = line number
                  U57 ListBox("None","On","Off")                          force
                  V57 Status(Switch($U57,0,0,$T57,1,1,0,0),"","","",0x00FF00,0x808080,0xFF0000)
Discrete outputs  W68 $V68*Power(2,$S68) per line;  W67 sum($W$68:$W$83);  Y67 WriteDiscrete($A$0,0,7,$W$67)
Write image       WriteImage(img,$A$0,StorageListBox,Server,User,Password,Path,Concatenate(Name,if(TS,GetClock(NowCell,Choose(i,"%m%d%y",...)),"")),FileTypeListBox,if(Append,MaxAppend,-1),ResetButton,GraphicsCheckBox)
                  NowCell = Now($A$0) in its own cell (GetClock(Now(...)) is refused at paste)
Write data        WriteData(Stringf("...\r\n",...),$A$0,Storage,Server,User,Password,Path,Name,3,1)   (proven on the emulator: writes Offline; the text needs its own \r\n)
TCP/IP            TCPClient(Host,Port,If(Type==4,5,Type),TimeoutMs,Terminator,MaxSize) or TCPServer(Port,If(Type==4,5,Type),Terminator,MaxSize); WriteDevice($A$0,DeviceCell,Text)
Serial            Event(36);  ReadSerial(EventCell);  Stringf(ReadSerialCell);  WriteSerial($A$0,Text,RawBytesCheckBox)
Timing            GetTime(A0) acquisition, GetTime(ToolCell), GetTime(A3:H11,A12:F12) per block, GetAllTime(A0) total
```

- Each block switches off with an Enabled CheckBox or ListBox and `[enabled-if]`, and reports communication errors with
  `CountError(...)`, `GetErrorCode` and `GetErrorString`.
- Outputs: line 0 is left at 0 in 6 of 10 jobs. Where it is wired, it is Job.Fail or a tool result, never Job.Pass. The
  block writes 7 bits, one more than the 3800/3900 allow (see the `communications` card).
- **Job Pass/Fail cell:** S17, condition 11. In the 19-job family the setting still says S17, an empty cell. After moving
  the block, check the setting.

**Decisions.**
- Thresholds are literals inside formulas (`if(G15>67,1,0)`, `IF($F$32<45,1,0)`), combined with `And(...)` or `&&` and
  guarded with `ErrFree`. That is 144 comparisons against a literal other than 0/1 in 16 jobs, against 86 comparisons with
  EditInt/EditFloat cells in 4 jobs. When reading a user's job, list the literal thresholds as hidden settings.
- Edge AI decides with `Exact(label,"OK")` (see the `edge-ai` card).
- **Limits table** (one job): `'Name | 'Actual | 'Limit 1 | 'Limit 2 | 'Result`, with `Result = and(V3>=W3,V3<=X3)` and a
  `MultiStatus(<result>,0,1,0,16711680,65280)` LED per row, shown on the HMI as a Custom View. Build the job pass from the
  Result cells, and point each LED at its own row.
- About half of the distinct jobs (26-28 of 59) are feasibility sheets with no single overall decision.

**Operator view.**
- **Status LEDs:** `Status(value,"PASS","FAIL","",65280,16711680,16776960)`. Colours are positive green, zero red,
  negative yellow. Status is used in 20 of 59 jobs.
- **PASS/FAIL text** as two gated cells, at (200,300) or (200,400) in 32-36 pt:
  `[enabled-if pass] PlotString($A$0,"PASS",200,300,3329330,36,0,1)` and
  `[enabled-if fail] PlotString($A$0,"FAIL",200,300,0xFF0000,36,0,1)`. Seen in 5 distinct jobs and one 19-job family.
- **Pass/fail border** on the image edges in 32 of 85 jobs.
- **HMI:** a Custom View (a cell range drawn over the image) in 10 jobs, and EasyView items (tool Pass, distances, class,
  Train/Cancel buttons, regions, enables) in 8. No job uses Dialog or Wizard.

**Navigation** (two jobs). A home menu lists each inspection with an enabled value,
`Status(enabled,"Enabled","Disabled","",65280,16711680,16776960)`, an `EditString(255)` name and
`Jump(<name cell>,$A$40)`. Every section starts with `Jump("Home",$A$0)`. Help syntax: `Jump(Label, Jump Location)`.

**Timing in legacy jobs.** No job the user built uses the SetJobTimeOut family, which needs firmware 26.1.0 or later;
62 of the 85 jobs run 24.4-25.3. New jobs target 26.2, where the connector's Speed_* cells use that family. The
legacy jobs use:
- `GetTime(<tool cell>)` per tool: 68 calls in 24 jobs
- `GetAllTime(A0)` alone in its cell for the total: 21 jobs
- the snippets' block time `GetTime(A3:H11,A12:F12)`

The FindPatMaxRedLine Timeout argument is their only time limit: 5000 ms in most calls, 17 ms in one family.

**Defects found in the user's jobs (check for these when reviewing a job).**
- The Job Pass/Fail cell points at an empty or text cell (21 of 85 jobs). In 19 jobs it is S17, left behind after the
  block moved to S23; in 2 it is a column header.
- A constant decision: `If(Or(...),1,1)` fed a discrete pass output.
- A copied absolute reference: every row of a limits table read `MultiStatus($Y$2,...)`, so `And(T2:T5)` and Job.Pass
  were 1 while row 5 failed.
- Stale branch results: disabled cells keep their last value, so results from a branch that did not run this image are
  stale unless they are ANDed with the branch's selection bit.
- Inspections at fixed image coordinates after a PatMax locator (see Fixturing).

## Recipes by application

### Presence / absence

- **Best first tool:** `ExtractHistogram` in a small fixtured region with the result table Vision Suite inserts with it:
  `HistThresh(H,0,255)`, `HistContrast(H,0,255)`, `HistCount(H,0,Thresh-1)` (dark pixels), `HistCount(H,Thresh,255)`
  (bright pixels), `HistMean(H,0,255)`. Fast and tolerant. The user's own jobs decide on these values, most often
  `HistCount` against a threshold (in about 7 independent applications). `HistTailPercentage` / `HistHeadPercentage`
  are valid but unused in the user's own jobs.
- Typical: `ExtractHistogram($A$0, FixX, FixY, FixAngle, dx, dy, w, h, 0, 0, 0, 0)` then
  `HistCount(Hist, 0, Thresh-1)` for dark pixels. `HistTailPercentage(Hist, 1)` gives the grey level of the brightest
  1 % (inferred use of the percentage; it ignores a few hot pixels).
- Shape-defined features (a clip, a screw head) or parts that vary in brightness: `FindPatMaxRedLine` with Number to
  Find 1 and the score as the measure, or `DetectBlobs` with area limits.
- Pitfalls: set thresholds between the worst good and the best bad value, not at the average; fixture the region or
  part shift will look like absence; keep background out of the region (use an `EditCompositeRegion` subtract shape).

### Orientation and polarity (for example a cap facing forward or backward, any colour)

- Use a feature that differs between the two orientations and does not depend on colour: geometry (a lug, a notch,
  a thread start, text position), not grey level.
- **Two-model approach (inferred, common practice):** train one `TrainPatMaxRedLine` on the forward view and one on the
  backward view, run both `FindPatMaxRedLine` with `Ignore Polarity = 1` (so a dark cap and a light cap both match the
  edges) and decide by the higher score: `If(GetScore(Fwd,0) > GetScore(Back,0), 1, 0)`. Give both a realistic angle
  range and score margin.
- **Asymmetry with edges:** after fixturing on the part outline, measure where the asymmetric feature is with
  `FindLine` / `Caliper` (Polarity 2 = either) or count edge pixels in two side regions (`Filter` type 10 Gradient Full,
  then `ExtractHistogram` + `HistCount` above a level in each region); the side with the feature has more edge pixels.
  Gradient images are colour and brightness independent enough for this (inferred).
- **Colour cameras:** convert with `ColorToGreyscaleFilter` (intensity) or `GreyscaleDistance` only if colour helps;
  otherwise work on intensity so colour changes do not matter.
- **Edge AI, as a hybrid:** only when two PatMax models cannot tell the orientations apart (a deformable or textured
  part, many colour variants): PatMax RedLine locates the part, then `EdgeAIClassify` with classes Forward and Backward
  runs in a small region fixtured to it, trained with every colour present. Measure the time it adds.

### Counting

- Separated objects on contrasting background: `DetectBlobs` (Number to Sort 0 = all, Threshold -1 auto or a fixed
  value, area limits to drop noise and clusters) and `GetNFound`.
- Touching or textured objects with a defined shape: `FindPatMaxRedLine` with Number to Find above the maximum count
  and XY Overlap set for how close they sit; count with `GetNFound`.
- Items on a line (teeth, pins): `Caliper` edge pairs or `FindMultiLine`; count edges with `GetNFound`.
- Inspect each counted item in **one table row per item** (layout `tables`, rows up to the largest count), each row
  enabled on its `{c:Found?}` column (`{c:Item #}<{Count}`): X and Y from the finder (`GetX(Find,{c:Item #})`), the
  item's own tool and its PASS/FAIL, as the presence `many_parts` starter does. Never a `Repeat` loop: it is used in 0 of
  85 field jobs, costs time per item, and cells referencing a looped cell can run too early (known issue).
- Compare the count with the expected number (`Setting_Expected`): PASS only when it is exactly that.
- Pitfall: blobs touching the region border are counted unless Boundary Blobs = 0.

### Gauging and measurement

- **Edges, not blobs, for precision.** `Caliper` (single edge or edge pair, width), `FindLine` (line edge),
  `FindCircle` (centre and radius in an annulus), `FindSegment`, `FindCurve`, then the geometry functions
  `PointToLine`, `LineToLine`, `PointToPoint`, `CircleToCircle`, `MidLineToMidLine`.
- Edge settings: Polarity 0 black-to-white, 1 white-to-black, 2 either; Find By 0 best, 1 first, 2 last; Accept Thresh
  default 25; Edge Width close to the real edge width in pixels (read it in the Charts panel).
- Many-point measurements along an edge (straightness, width along a part, burrs): `InspectEdge` +
  `InspectEdgeWidth` / `InspectEdgePosition` / `InspectEdgeForDefect`.
- **Calibration to mm:** `CalibrateGrid` (checkerboard or dot grid; handles lens and perspective distortion) or
  `Calibrate` (point pairs) produce a Calib. Then `TransPixelToWorld` / `TransEdgesToWorld` / `TransPatternsToWorld`
  for results, or `CalibrateImage(Image, Calib)` so tools report world units, or `TransformImage` to make an
  undistorted, world-scaled image. Check `GetMeanError` / `GetMaxError`. World-unit results cannot feed a fixture or
  region input: fixture in pixels, convert only the reported values.
- A simple scale factor (mm per pixel from a known width) is acceptable only when the part plane is fixed, the lens has
  low distortion and the camera is square to the part (inferred).
- Measure repeatability (`ComputeStats` with `GetSDev`, `GetRange`) on the same part over many triggers before quoting
  tolerances; aim for measurement spread well below a tenth of the tolerance (inferred GR&R practice).

### Surface and cosmetic defects

- **Uniform surfaces:** `ExtractHistogram` in a masked region (`EditCompositeRegion` subtracting holes, text and edges),
  then `HistSDev`, `HistCount` below or above a level, `HistHeadPercentage` / `HistTailPercentage`.
- **Small spots and scratches on uneven brightness:** `Filter` type 26 Top Hat (bright defects) or 1 Bottom Hat (dark
  defects) or 18 Local Median Normalization (background removal), with a kernel larger than the defect, then
  `DetectBlobs` on the filtered image with area limits; or Binarize (`Filter` type 0) first.
- **Edge defects (chips, nicks, burrs):** `InspectEdge` + `InspectEdgeForDefect` (defects and gaps against a fitted
  line or circle). Real chain from the library: `A69 DetectBlobs(...)` locates the part,
  `A75 Filter($A$0,0,$D$69,0,0,-295.338,2448,80.251,0,17,15,1,1,128,128,128,1,1,0)` (Local Median 15 x 1),
  `A76 Filter($A$75,0,$D$69,0,0,-295.338,2448,80.251,0,0,3,3,0,70,128,128,1,1,0)` (Binarize at 70),
  `C76 InspectEdge($A$76,$C$69,$D$69,0,-1031.126,-289.744,2028.686,63.186,0,0,0,5,5,0,50,3,0,0,20,0)`,
  `A79 InspectEdgeForDefect($C$76,3,0,0,1,1,10,1,255,5,...)`, `D82 GetDefectGapCount($A$79,B82,0)`.
- **Round parts (rims, seals, O-rings):** `FindCircleDefects` on an annulus, or an `EditCompositeRegion` ring (outer
  circle Add, inner circle Subtract) with a histogram or blob tool.
- **Golden template:** `CompareImage` (white where the region differs from the trained template) after fixturing; good
  for print and assembly with little natural variation.
- **Variable or textured surfaces, natural products, cosmetic grading** (when the rules above need constant tuning):
  a hybrid, with the part located by PatMax RedLine and the Edge AI tool in a small fixtured region:
  `EdgeAIAnomalyDetect` (train on good and a few bad) or `EdgeAISegment` (paint the scratches, then blob and
  measurement tools size them). Measure the time it adds.

### Alignment and position (guidance, pick and place)

- `TrainPatMaxRedLine` / `FindPatMaxRedLine` for X, Y, angle (and scale if needed); add `Ignore Polarity` if contrast
  can invert. Use Accuracy Mode 1 (high) when the position itself is the output.
- Convert to robot or world coordinates with a calibration (`TransPatternsToWorld`, `TransPixelToWorld`) or use the
  VGR functions (`VGRProcessCommand`, `VGRDefinePart`, `VGRHandEyeCalibration`) for robot hand-eye workflows.
- Edge-based alignment for a precise edge or corner: two `FindLine` results, `LineToLine` for the corner and angle.

### OCR and OCV

- `EdgeAIRead` (Pre-Trained v2 Standard by default; no font training) for most printed or marked text, including
  difficult backgrounds; licence needed. Fix the region with at least half a character height above and below and one
  character width at each side; use fielding so `GetPassed` is the read check. Do not change region or character size
  at run time (slow).
- `OCRMax` with a trained font for fixed, consistent fonts or when no Edge AI licence; keep its region off the image
  border (known crash). `VerifyString` or `Exact` compares with the expected text.
- Always fixture the text region to a locator; text that moves out of the region fails.

### Code reading and grading

- `ReadIDMax` reads 1D and 2D codes together; read text with `GetString`, success with `GetNumResults` or
  `GetDecoded`; `GetErrorString` for diagnostics.
- Data content checks: `ValidateIDData` (GS1, MIL-STD-130 UID).
- Print quality grading: `ReadIDMax` with TruCheck (SBG) verification, `TruCheckSettings`, `TruCheckCalibration`,
  `TruCheckResults`, `TruCheckReport`; needs calibration with a reference for reflectance-based grades.
- Keep the search region close to the code; large regions cost time (inferred).

### Colour checks

- Which colour is it: `TrainMatchColor` + `MatchColor` (scores, distances, `GetConfidenceScore`, rank functions).
- How much of a colour: `TrainExtractColor` + `ExtractColor` (pixel count; turn Count Pixels off if not needed and set
  the output image to none for speed).
- Feed colour into greyscale tools: `ColorToGreyscaleFilter` (one channel such as hue or saturation) or
  `GreyscaleDistance` (distance to a chosen colour, white = match).
- Stabilise first: `WhiteBalance` on colour IS3800 / IS8900, constant lighting, no ambient light.

### Assembly verification

- One locator and fixture for the assembly, then one small fixtured region per component, each with the cheapest tool
  that works (histogram for present / absent, pattern for right part or orientation, caliper for position or height).
- Lay out one row per component with the same columns (region, tool, value, limits, pass) so a technician can follow it;
  combine with `And(...)` into the job pass.
- Mixed or highly variable components: `EdgeAIClassify` per region, fixtured.

### Label inspection

- Presence and position: locate the part (edges or pattern) and the label (pattern or edges), then distances with
  `PointToLine` / `LineToLine` for offset and skew.
- Content: `ReadIDMax` for codes, `EdgeAIRead` or `OCRMax` for text, `VerifyString` for format.
- Print defects: `CompareImage` against a golden label (fixtured), or `EdgeAIAnomalyDetect` when print varies.
- Wrinkles and bubbles: low-angle light and a histogram or `EdgeAIAnomalyDetect` (inferred).

### LED and indicator state

- One small region per indicator, fixtured to a PatMax locator of the housing (or one `EditRegion` per LED on a fixed
  nest).
- Lit or not: `ExtractHistogram` and `HistCount(H,100,255)` as a percentage of the region, against a fixed level. Not
  `HistThresh`, which means nothing on a dark region. Which colour a lit LED shows: `MatchColor` on a colour camera.
- A pattern or sequence: combine the states into one number, `Sum(state_k*2^k)`, and compare it with the expected
  step. A change of state and its time: `events-registers` P04 and P05; a flicker that must not flip the result: P15.
- Pitfall: a short exposure on PWM-driven LEDs can catch the off phase (inferred). Check several triggers per state.

### 3D (L38)

- L38 jobs start from the point cloud in A0. Locate with `TrainPatMax3D` / `FindPatMax3D`, or fit a reference plane
  with `ExtractPlane3D`, then measure relative to it so tilt and stand-off cancel (inferred).
- Heights and profiles: cross sections and `ProfileExtractPoint3D`. Volume, area and height per region with
  `ExtractBlob3D` above or below the reference plane (`GetVolume`, `GetHeight`, `GetBoundingBox`), rule-based.
  `EdgeAISegment3D` and `EdgeAIClassify3D` (licence) only in a hybrid where the variation is too high for rules, with
  the time they add measured.
- The field 3D jobs are proofs of concept without a decision: add a `Result_Pass` and limits as for any job. Timing,
  scan length and motion settings are in the `l38` card.

## Regions: draggable controls instead of hard-coded numbers

### Two ways to give a tool its region

1. **Numbers in the tool.** Every region-based tool has `Fixture X, Fixture Y, Fixture Theta, Region X, Y, Width,
   Height, Angle[, Curve]` parameters. The human can only change them in the property sheet.
2. **A region cell.** A separate cell holds a region control (`EditRegion`, `EditCompositeRegion`, `EditAnnulus`,
   `EditCircle`, `EditPolygon`, `EditMaskedRegion`, `EditPolylinePath`) or a region structure (`Region`, `Annulus`,
   `Circle`). Clicking an `Edit*` control switches the image to Interactive Graphics Mode, where the human drags,
   resizes, rotates or bends the shape. The tool reads the region from that cell. This is the editable way and the
   one to use in generated jobs.

### Region control syntax (26.2 help)

```text
EditRegion(Image, X, Y, Theta, Move, Size, Rotate, Bend, Name, Show)
EditCompositeRegion(Image, X, Y, Theta, AddSubregions, RemoveSubregions, EditSubregions, MoveEntireComposite, Rotate, Name, Show)
EditAnnulus(Image, X, Y, Theta, Move, Size, Name, Show)
EditCircle(Image, X, Y, Theta, Move, Size, Name, Show)
EditPolygon(Image, X, Y, Theta, AddPoints, RemovePoints, MovePoints, MoveEntirePolygon, Scale, Rotate, Name, Show)
EditMaskedRegion(Image, X, Y, AddMasks, RemoveMasks, EditMasks, Move, Size, Rotate, Bend, Name, Show)
EditPolylinePath(Image, X, Y, Theta, AddPoints, RemovePoints, MovePoints, MoveEntirePolyline, Scale, Rotate, Name, Show)
Region(Image, FixX, FixY, FixTheta, X, Y, Width, Height, Angle, Curve, Show)
Annulus(Image, FixX, FixY, FixTheta, X, Y, InnerRadius, OuterRadius, Show)
Circle(Image, FixX, FixY, FixTheta, X, Y, Radius, Show)
```

- `Image` must share the pixel grid of the tool's image: `$A$0`, an alias of it, a Filter output or an Edge AI mask, not
  a CalibrateImage, TransformImage or ScaleImage output (inferred). In the user's jobs 104 of 105 region controls sit on
  `$A$0` or an alias of it; one sits on a Filter output.
- `X, Y, Theta` of an `Edit*` control are its **fixture**: the coordinate system the shape is drawn in. 0,0,0 means
  image coordinates; `GetX(loc), GetY(loc), GetAngle(loc)` of a locator makes the shape follow the part.
- The 0/1 flags allow (1, default) or lock (0) moving, sizing, rotating, bending, or adding and removing subregions or
  points. Lock what the operator must not change, for example `Size = 0` for a gauge window of fixed size. A flag can
  be a cell reference: the snippets use `EditRegion(..., 1, $D$15, 1, 0, "Region", 0)` with a check box in D15 to
  allow resizing.
- `Name` is the label of the control button in the cell. `Show`: 0 = only while the cell is selected, 2 = always.
- The shape itself is **not** in the formula. Vision Suite stores it as the cell's editor state (see "How region
  controls store their shapes" below). Copying the cell copies the shape.
- `EditRegion` adds a results table to its right: `GetX`, `GetY`, `GetWidth`, `GetHeight`, `GetAngle`, `GetCurve`.

### Composite regions: add and subtract shapes

- `EditCompositeRegion` holds up to 32 subregions. Each is a Region (rectangle with angle and curve), Circle, Annulus or
  Polygon, and each is **Add** (inspected) or **Subtract** (masked out).
- The composite is built in list order. "Region Add, Circle Add, Polygon Subtract" masks the polygon out of both;
  "Region Add, Polygon Subtract, Circle Add" puts the circle back on top of the hole. Order matters.
- In Interactive Graphics Mode, right-click the shape to add or remove subregions or change Add / Subtract; on polygons,
  click the edge to add points and Shift+Alt+click to remove one.
- Typical shapes: a **ring** = Circle (outer radius) Add then Circle (inner radius) Subtract, or one Annulus Add; a
  **rectangle with holes** = Region Add then Circles Subtract; **two separate windows** = two Regions Add.
- Pitfall seen in a real job: a "rim only" region made of two **Add** circles is a full disc, not a ring. The inner
  shape must be Subtract.
- Read it back with `GetNSubregions(Comp)`, `GetOperation(Comp, i)`, `GetSubregionType(Comp, i)`; draw it with
  `PlotCompositeRegion(Image, Comp, Name, Color, Show)`.
- 3D: `CompRegion3DFromCompRegion2D` and `Region3DFromRegion2D` turn the same 2D controls into 3D regions on an L38.

### Which tools take a region cell: the External Region parameter

These tools have an **External Region** argument, placed right after the region numbers. When it references a region
cell, "the function ignores the Region and Fixture settings and inspects the image area specified by the referenced
region"; an EditCompositeRegion gives a mix of added and subtracted shapes. Set it back to 0 to use the internal region.

| Tool | Argument position of External Region | Accepts |
|---|---|---|
| ExtractHistogram | 11th (after Region X, Y, W, H, Angle, Curve) | Annulus, Circle, Region, EditAnnulus, EditCircle, EditCompositeRegion, EditPolygon, EditMaskedRegion, EditRegion |
| DetectBlobs | 11th | same as ExtractHistogram |
| FindPatMaxRedLine | 11th | same plus Polygon (for example `GetPolygon` of a blob) |
| TrainPatMaxRedLine | 11th | same plus Polygon |
| MatchColor, TrainMatchColor | 11th in MatchColor (after the region); 3rd in TrainMatchColor, which has no fixture or region numbers | Annulus, Circle, Region, EditAnnulus, EditCircle, EditCompositeRegion, EditPolygon, EditRegion |
| ExtractColor, TrainExtractColor | 11th in ExtractColor; 2nd in TrainExtractColor per the help (copy a working formula) | as ExtractHistogram |
| InspectEdge, InspectEdgeTrainBeadPath | 11th, "External Region or Path" | Annulus, Region, EditAnnulus, EditMaskedRegion, EditPolylinePath, EditRegion (no composite) |

`Filter` lists an External Region in its help, but every Filter formula in the user's library has 19 arguments with no
External Region slot (`Image, Fix(3), Region X, Y, W, H, Angle, Type, KernelRows, KernelCols, AutoThresh, Thresh, Min,
Max, Gain, Smoothness, Show`). Treat Filter as rectangle-only and confirm with `lookup_function` (inferred).

`GetPolygon(Blobs, Index)` and `GetRegion(Image)` also return structures that can be used as an External Region. If
an External Region references an `EditAnnulus` whose inner radius is 0, the tool may return #ERR; use `EditCircle`
(help note).

### How a tool cell references a region cell (real formulas)

When the External Region is used, the tool's own fixture and region numbers stay at any valid placeholder values
(the snippets leave `0,0,0` and a default box such as `1076,812,440,320,0,0`); they are ignored.

1. **Composite search and model regions for a pattern** (Cognex snippet, from the user's library):

   ```text
   B3  Fixture($A$3,0,0,0,0)
   C3  EditCompositeRegion($A$3,0,0,0,1,1,1,1,1,"Model",0)
   D3  EditCompositeRegion($A$3,GetX($B$3),GetY($B$3),GetAngle($B$3),1,1,1,1,1,"Search",0)
   D4  $D$3
   G4  TrainPatMaxRedLine($A$3,0,0,0,1076,812,440,320,0,0,$C$3,0,0,$A$12,$A$12,$B$12,$C$12,20,$F$4||$D$12,$D$12,0,0)
   A7  FindPatMaxRedLine($A$3,0,0,0,1076,812,440,320,0,0,$D$4,$G$4,$A$6,$B$6,$E$4,1,0,$C$6,$D$6,$E$6,100-$F$6,100+$F$6,70,0,60,$G$6,...)
   B7  PlotCompositeRegion($A$3,$D$3,"",if($E$9,0x32CD32,0x00FF0000),$B$9&&$H$10)
   ```

   The model region C3 is the 11th argument of the train tool; the search region (through the plain reference D4) is
   the 11th argument of the find tool. A cell that only says `$D$3` passes the region on unchanged.

2. **A composite region that follows every found part** (user's job, one row per found part):

   ```text
   A9  FindPatMaxRedLine($A$0,0,0,0,1.333,710,3866.667,666.667,0,0,0,$A$2,40,55,0,1,0,0,-180,180,100,100,25,0,60,5000,2)
   C9  GetX($A$9,B9)            D9  GetY($A$9,B9)            (B9 = row index 0, 1, 2 ...)
   H9  EditCompositeRegion($A$0,C9,D9,0,1,1,1,1,1,"Rim-Only",2)
   J9  ExtractHistogram($A$0,0,0,0,1828,1340,440,320,0,0,H9,0)
   K9  HistThresh(J9,0,255)     L9  HistContrast(J9,0,255)    O9  HistMean(J9,0,255)
   ```

   The composite's fixture is the found centre, so its circles (stored relative to that centre) sit on each part.
   In that job both circles are Add, so the region is a full disc despite its name; for a ring set the inner circle
   to Subtract.

3. **A plain EditRegion as External Region:**

   ```text
   B7  EditRegion($A$0,0,0,0,1,1,1,1,"ROI",0)
   A14 ExtractHistogram($A$0,0,0,0,740,380,440,320,0,0,B7,$J$14)

   B21 EditRegion($A$0,GetX($B$14,0),GetY($B$14,0),GetAngle($B$14,0),1,1,1,1,"Search Region",0)
   C23 FindPatMaxRedLine($A$0,0,0,0,996,860,440,320,0,0,B21,$D$20,185,70,0,1,0,0,-180,180,100,100,10,0,60,5000,0)
   ```

4. **A region structure as External Region** (fixed ring to train a round model):

   ```text
   A2  Annulus($A$0,0,0,0,2698.4,832.0,70,106,0)
   A3  TrainPatMaxRedLine($A$0,0,0,0,0,0,440,320,0,0,$A$2,0,0,1,1,4,1,20,$I$14,0,0,0)
   ```

### Tools without External Region: unpack the region into the tool

Edge tools (`Caliper`, `FindLine`, `FindSegment`, `FindCurve`, `FindMultiLine`), Edge AI tools, `ReadIDMax`, `OCRMax`,
`Filter`, `LatchImage` and others have no External Region. Feed them the control's values with fixture 0,0,0. This is
what the Cognex snippets do:

```text
B15 Fixture($A$3,GetX($C$8,0),GetY($C$8,0),GetAngle($C$8,0),0)
C15 EditRegion($A$15,GetX($B$15),GetY($B$15),GetAngle($B$15),1,$D$15,1,0,"Region",0)
A18 ViDiELClassify($A$15,0,0,0,GetX($C$15),GetY($C$15),GetWidth($C$15),GetHeight($C$15),GetAngle($C$15),$G$18,$G$17,$H$20,0)

C3  EditRegion($A$3,GetX($B$3),GetY($B$3),GetAngle($B$3),1,1,1,0,"Region",0)
A4  ReadIDMax($A$3,0,0,0,GetX($C$3),GetY($C$3),GetWidth($C$3),GetHeight($C$3),GetAngle($C$3),...)

A16 $A$8                                       input image = a Filter output in A8
B16 Fixture($A$16,0,0,0,0)
C16 EditRegion($A$16,GetX($B$16),GetY($B$16),GetAngle($B$16),1,1,1,0,"Region",0)
D16 $C$16
A18 ListBox("black-to-white","white-to-black","either")      polarity setting (index 0, 1, 2)
A19 FindLine($A$16,0,0,0,GetX($D$16),GetY($D$16),GetWidth($D$16),GetHeight($D$16),GetAngle($D$16),GetCurve($D$16),$A$18,$B$18,$C$18,$D$18,$E$18,$F$18,0)
```

`GetX`, `GetY` and `GetAngle` of an `EditRegion` return **image coordinates with the fixture already applied** (the
cached cell value of a fixtured EditRegion holds x, y, w, h, angle in image pixels, and the angle includes the fixture
angle), so the tool's fixture must be 0,0,0. Use `Bend = 0` on controls whose tool has no curve argument. For a
`FindCircle` annulus, unpack an `EditAnnulus` with `GetX`, `GetY` and `GetRadius` (inferred; check which index returns
the inner and outer radius).

### How regions follow a fixture

- The fixture of a region control or tool is `X, Y, Theta`. Use a `Fixture` cell or the locator's
  `GetX(loc, i), GetY(loc, i), GetAngle(loc, i)` directly. The shape is stored relative to that fixture, so when the
  part moves the shape moves and rotates with it.
- Draw the shape on a **training image** with the locator found, so the stored relative offsets are correct.
- For several parts: one row per part with index `i` (example 2 above), or `TransPatternsToFixture(0,0,0,Patterns,N)`
  into a Fixtures list and `GetX(Fixtures, i)`.
- `EditCompositeRegion` takes Theta; to make the shape rotate with the part pass the locator angle (example 2 passes 0,
  so its circles only translate, which is fine for circles).
- A region in world units (after `Trans*ToWorld`) cannot be a fixture or region input; fixture in pixels.
- Regions must stay inside the image; most tools return #ERR otherwise (the fixture origin may be outside). Leave margin
  for the largest expected part shift.

### Showing regions to the operator

- `Show = 2` on the control draws it always; `PlotCompositeRegion` / `PlotRegion` draw it in a chosen colour, for
  example green when the check passes and red when it fails:
  `PlotRegion($A$3,GetX($D$4),GetY($D$4),GetWidth($D$4),GetHeight($D$4),GetAngle($D$4),GetCurve($D$4),"",If($E$9,0x32CD32,0x00FF0000),...)`.
- `EditMultiGraphics(Image, Name, ShowLabels, Control0, ...)` edits several region controls at once.
- Publish region controls to EasyView or a WebHMI Dialog so the operator can adjust them on the line.

### Full rings with Curve +/-360

A rectangle region with Curve 360 or -360 closes into a ring. Width runs around the ring and Height is the ring width
(inferred from the shapes; the help defines Curve as the angular deviation between the X axis and the opposite
boundary). 46 cells in 7 of the user's jobs (two applications) use this instead of an annulus:

- Ring PatMax model: `TrainPatMaxRedLine($A$0,0,0,0,3255.261,1121.016,531.101,34.098,78.283,-360,0,0,-85,1,1,4,1,20,0,0,0,0)` (5 jobs of one application).
- Calipers all around each found part: `InspectEdge($A$0,$C9,$D9,$E9,-66.43,39.603,546.675,19.222,57.97,-360,0,5,5,0,35,3,0,0,20,0)`, then `InspectEdgeForDefect` (25 rows in one job).
- Grey level in a small ring around each found hole: `ExtractHistogram($A$0,$B$8,$C$8,0,-5.334,-10.385,48,10,338.296,360,0,0)` (16 cells in two jobs).

### Region controls in the user's jobs

- 17 of 99 hand-written jobs have region controls: `EditRegion` 34 cells, `EditCompositeRegion` 71 (62 of them
  per-part two-circle masks, one per table row, in two copies of one job), `EditPoint` 6. None uses `EditAnnulus`,
  `EditCircle`, `EditPolygon`, `EditMaskedRegion`, `EditPolylinePath` or the `Region` / `Annulus` / `Circle`
  structures.
- Most tools still get typed-in region numbers: `ExtractHistogram` 357 vs 67 with an External Region,
  `FindPatMaxRedLine` 48 vs 3, `TrainPatMaxRedLine` 44 vs 7, `DetectBlobs` 35 vs 0, `InspectEdge` 36 typed and 5 from
  `EditRegion` result cells.
- 142 of the 158 cells that reference an `EditRegion` read it with `GetX`, `GetY`, `GetWidth`, `GetHeight`,
  `GetAngle` or `GetCurve`. 132 of them are the result table Vision Suite inserts next to the control. Tools and
  `PlotRegion` take those cells with fixture 0,0,0. In one job, a control fixtured at (2153, 868, 41.5 deg) reads back
  an angle of 311.4 deg.
- Composite PatMax model regions seen: one rectangle, one circle, one annulus, two rectangles.
- `EditRegion` Show is 0 in 31 of 34. The per-part composites use Show 2.
- Region outlines show the result. 11 snippet plots use `if($E$9,0x32CD32,0x00FF0000)` on the check's pass cell (a
  twelfth reads an unrelated edit box, so it is always green). One job draws each of 6 regions twice with literal
  colours (`3329330` = `0x32CD32`, `0xFF4500`), switched by `[enabled-if pass]` and `[enabled-if fail]`. 30 jobs also
  frame the image with four `PlotLine` cells in the job-pass colour (19 of them copies of one template).
- One OCR region has Bend 1 although its reader has no curve argument, so an operator could bend it with no effect.
  Keep Bend 0 when the tool has no curve.

### How region controls store their shapes (for tools that write cells)

Decoded from the user's .jobx files and checked against the cached results; not documented by Cognex. The editor
state is cell field 5, `{"$type":"Byte[]","sz":<bytes>,"base64":"..."}`, and travels with a copy-paste buffer. All
numbers are little-endian float32; coordinates are stored **Y before X** (row, column) and height before width.

- **EditRegion** (64 + name length bytes): 7 floats relative to the fixture `Y, X, Height, Width, Angle, Curve, 0`;
  7 floats of the same region in image coordinates; int32 name length; name bytes (no terminator); int32 0.
  Example "ROI" (67 bytes): Y 304.7, X 531.7, H 242.2, W 204.1, angle 0, curve 0, 0, the same 7 again, 3, "ROI", 0.
- **EditCompositeRegion**: a subregion set relative to the fixture, the same set in image coordinates, int32 name
  length, name bytes, one 0 byte. A set is: uint8 count; then per subregion uint8 operation (1 Add, 0 Subtract),
  uint8 type, and floats: type 1 Region `Y, X, Height, Width, Angle, Curve`; type 3 Circle `Y, X, Radius`; type 4
  Annulus `Y, X, InnerRadius, OuterRadius`. Polygon is probably type 2 with a point list (not seen; unverified).
  Example: one Region Add `(326, 271, 614.09, 1133.59, 0, 0)` named "Search" = 65 bytes; a ring = Circle Add r 248 and
  Annulus Subtract 100-146.
- When the fixture is 0,0,0 both sets are identical. With a fixture (fx, fy, theta) the second set is the first moved
  by the fixture: `x = fx + X cos(theta) - Y sin(theta)`, `y = fy + X sin(theta) + Y cos(theta)`, angle = Angle +
  theta (checked against cached values: fixture 847.8, 784.4, -3.09 deg and relative X 164.3, Y -218.2, angle 176.4
  give image 1000.1, 557.6, 173.3). The firmware recomputes it when the cell runs (inferred), so writing the relative
  set twice is acceptable for a new cell, and computing it is better. Verify any generated state by opening the
  control in Vision Suite before relying on it.

## Image filters

`Filter` returns a new image; following tools take the Filter cell as their Image. Only the Filter region is processed
("encompassing areas that do not require enhancement will affect ... the execution time"), and the processed region is
not saved with the job. Fixture the Filter region when the part moves.

| Type | Use it for |
|---|---|
| 0 Binarize (auto or fixed threshold) | clean black and white image for blob or edge tools |
| 25 Threshold Range | keep a grey band (one material or colour level) |
| 2 Clip, 24 Stretch, 6 Equalize | normalise contrast; Equalize copes with small lighting changes |
| 15 Invert, 22 Optical Density | polarity change; density of back-lit materials |
| 7 Erode, 4 Dilate | remove light or dark specks, grow or shrink features |
| 21 Open, 3 Close | remove small bright (Open) or dark (Close) features smaller than the kernel, keep the rest |
| 26 Top Hat, 1 Bottom Hat, 20 Max of both | keep only small bright or dark defects on a varying background |
| 17 Local Median, 19 Low Pass | denoise (median keeps edges better) |
| 18 Local Median Normalization | subtract the local background (uneven lighting, texture) |
| 14 High Pass, 23 Sharpen | accentuate fine features and edges |
| 10 Gradient Full, 11 Horizontal, 12 Vertical | edge images; 10 is faster than 5 |
| 5 Edge Magnitude | edges in all directions including diagonal (slower) |
| 8 Fill Dark Holes, 9 Fill Light Holes | fill holes inside objects |
| 13 Greyscale Distance | distance from a grey level |

Kernels are 1-25 rows and columns, odd, unweighted; a non-square kernel (for example 15 x 1) filters along one
direction only. Other image functions:

- `ColorToGreyscaleFilter` and `GreyscaleDistance` - colour to grey (colour systems).
- `ImageMath` - difference, subtract, add, max, min, average of two images (for example against a reference image).
- `CompareImage` - golden template difference image.
- `ScaleImage` / `ScaleColorImage` - resample a region: reduce resolution for speed, unrotate, or unbend a curved region
  into a straight strip.
- `TransformImage` - remove lens and perspective distortion with a calibration.
- `FindCircleDefects` - binarised annulus that shows non-circular features.
- `Stitch` - combine regions of several acquisitions; `GetImage` - one image of a multi-image acquisition (SurfaceFX,
  glare removal, sequences).
- An Edge AI mask (`GetOutputMask`) or score map is also an image that blob and histogram tools can read.

Speed rules: filter only the region you inspect, keep kernels as small as the defect allows, chain filters only when
each one is needed, and remember every filter cell runs on every trigger (inferred).

### Filters and masks in the user's Vision Suite jobs

In 99 hand-written Vision Suite spreadsheet jobs, image preprocessing is rare. `Filter` appears in 3 jobs (6 cells, all
in the 19-argument form above), `ImageMath` and `CalibrateImage` in one job each, and `TransformImage`, `ScaleImage`,
`ColorToGreyscaleFilter`, `GreyscaleDistance`, `CompareImage`, `GetImage` and `Stitch` in none. The most common "filter"
is an Edge AI mask read by a blob tool (36 `GetOutputMask` cells in 11 jobs, 32 of them feeding `DetectBlobs`). HDR+
(`hdrMode` 1) is on in 19 of 101 jobs and HDR (2) in 3 more.

**Filter chains** (the edge-defect chain under "Surface and cosmetic defects" is one of them):

- Chains seen: Local Median 15 x 1, then Binarize at 70; and Binarize at 110, then Close 3 x 3. Each Filter reads the
  previous Filter cell. Every Binarize has Auto Threshold off (thresholds 40, 70 and 110).
- **One-axis fixture for a full-width band:** `Filter($A$0,0,$D$69,0,0,-295.338,2448,80.251,0,17,15,1,1,128,128,128,1,1,0)`
  follows the part (`D69` = Y of the largest blob) up and down only. The band spans the image width, so it cannot
  leave the image sideways. The `InspectEdge` that reads it is fixtured to the blob X and Y, and its region lies inside
  the band.
- **Pitfall from the same job:** the second band (Binarize 110, then Close) stays at image coordinates while its
  `InspectEdge` follows the part. Only about 47 px separate the top of the calipers from the top of the filtered strip,
  so a larger upward shift puts the calipers on unfiltered pixels. Fixture the Filter region and the tool that reads it
  the same way.
- Filter only what a tool reads. One job binarises a 5,320 x 3,032 region and feeds it to an `ImageMath` difference
  (operation 0) that no cell uses.

**Filter type from a list** (Vision Suite "Filter an Image" snippet, one job). The list has 26 names, but there is no
type 16, so the snippet maps the list index to the type code with `Switch`:

```text
E26 ListBox("Binarize","Bottom Hat","Clip",...,"Top Hat")      index 0-25
F25 Switch(E26,0,0,0,1,1,...,15,15,16,17,17,18,...,25,26)      index 16 -> type 17, ..., index 25 -> type 26
A30 Filter($A$25,0,0,0,GetX($D$25),GetY($D$25),GetWidth($D$25),GetHeight($D$25),GetAngle($D$25),$F$25,$A$28,$B$28,$C$28,$D$28,$E$28,$F$28,$G$28,$H$28,$B$32&&($H$30||$H$31||$H$32))
A3  $A$30                                                       the next block's InputImage is the filtered image
```

- Show 1 draws the processed image over the display at all times. The snippet turns it on only while the block is on
  and one of its check boxes (ShowOutputImage, ShowImage, Focus) is ticked.
- `A29 Choose($F$25,0,1,0,1,1,1,0,1,...)` enables the kernel boxes only for types that use a kernel. Similar cells
  enable Threshold, Min/Max and Gain/Smoothness.

**Edge AI mask as the preprocessing step** (10 jobs):

```text
B22 EdgeAISegment($A$0,0,0,0,0,0,1920,1200,0,64,50,0)
C22 GetClassLabel(B22,0)            class name by index 0, 1, 2 ...; #ERR past the last class
D22 GetOutputMask(B22,C22)          mask image of that class
E22 DetectBlobs(D22,0,0,0,0,0,1920,1200,0,0,0,0,10,0,0,1,0,10000,2000000,0)
B28 SortBlobs(E22,2,4,0,0,0,0)      2 blobs, sorted by distance from the fixture origin (Sort By 4)
```

- The usual blob settings on a mask (28 of 32 cells) end in `0,0,10,0,1,1,0,50,2000000,Show`: External Region 0,
  all blobs, threshold 10, Fill Holes off, boundary blobs kept, white blobs on a black background, area 50 to
  2,000,000. The example above drops boundary blobs and raises the minimum area to 10,000.
- Segmenter feature sizes in the jobs: 16, 32, 64 and 128.
- A fixtured segmenter and its blob tool share the fixture and nearly the same region:
  `ViDiELSegment($A$0,C9,D9,E9,-362.069,275.918,473.965,145.004,318.988,16,50,2)` (legacy name; `EdgeAISegment` on
  26.2), then `DetectBlobs(C13,C9,D9,E9,-362.069,275.918,474,146,318.988,0,0,0,10,0,1,1,0,50,2000000,1)`. After copying
  such rows, check the fixture references. In one job the copied rows point at empty cells (validate_job warns
  "References empty cell").
- Sorted blob positions then fixture edge tools: `InspectEdge($A$0,D29,E29,F29,...)` (blob angle) or
  `InspectEdge($A$0,D29,E29,90,...)` (blob centre at a fixed 90 deg).
- `GetOutputMask(AnomalyCell)` with one argument returns the anomaly mask image. In two large jobs it is the tool's
  output cell and nothing reads it. The EdgeAIAnomalyDetect help lists an Output Mask output but gives no syntax.
- Radial inspection: 26.2 has no dedicated polar-unwrap function. The `ScaleImage` help says it can unbend a curved
  region, but no job uses it. The jobs bend the tool regions themselves with Curve +/-360 (see Regions).

## Fixturing

- **Pattern fixture:** `TrainPatMaxRedLine` + `FindPatMaxRedLine`, then `Fixture($A$0, GetX(P,0), GetY(P,0),
  GetAngle(P,0), 0)` or the getters directly in each tool's fixture arguments. Train on a distinctive, rigid feature;
  set the pattern origin to a meaningful point (Origin Offset X, Y).
- **Several parts:** `TransPatternsToFixture(0,0,0,Patterns,N)` makes a Fixtures list; `Fixtures(Cell0, Cell1, ...)`
  combines results; `GetX(Fixtures, i)`.
- **Edge fixture (precise, fast):** `FindLine` on two edges, `LineToLine` for the corner point and angle, then
  `Fixture`. A single horizontal or vertical line only corrects movement in one direction (help note).
- **Blob or circle fixture:** `DetectBlobs` centre (`GetX`, `GetY`, `GetAngle`) or `FindCircle` centre for round parts.
- **Express results in part coordinates:** `TransEdgesToFixture`, `TransBlobsToFixture`, `TransPatternsToFixture`,
  `TransPixelToFixture`; back to the image with `TransFixtureToPixel`.
- Chain fixtures (locate the part, then a sub-feature relative to it, then inspect relative to the sub-feature) when a
  small feature varies inside a large part.
- Edge AI tools (Anomaly Detect especially) expect fixtured input so every sample is seen from the same position.
- Check the fixture first in the pass logic: if the locator fails, report "not located", not a defect.

### Fixture patterns in the user's Vision Suite jobs

32 of 99 hand-written jobs fixture at least one 2D tool or region control (12 of the 41 jobs with 300 or more
cells). Two more fixture only 3D tools. Every PatMax locator runs in image coordinates: all 51 `TrainPatMaxRedLine`
and 51 `FindPatMaxRedLine` calls use fixture 0,0,0. `Fixture()` and `TransPatternsToFixture` appear only in the Vision
Suite snippet blocks. Everywhere else the locator result reaches the tools through helper cells (550 calls in 29
jobs: 479 vision-tool calls and 71 region-control calls).

| Fixture source | Jobs | How the fixture reaches the tool |
|---|---|---|
| FindPatMaxRedLine, result rows | 16 | `B9` index, `C9 GetX($A$9,B9)`, `D9 GetY($A$9,B9)`, `E9 GetAngle($A$9,B9)`; each tool in the row takes `$C9,$D9,$E9`. Some jobs add `C9 B9<GetNFound(...)` and `[enabled-if C9]` on the row |
| FindPatMaxRedLine, snippet blocks | 3 | `C8 TransPatternsToFixture(0,0,0,$A$7,$H$8)`; `B15 Fixture($A$3,GetX($C$8,0),GetY($C$8,0),GetAngle($C$8,0),0)` (index 1 follows the second part); `C15 EditRegion($A$15,GetX($B$15),GetY($B$15),GetAngle($B$15),1,1,1,0,"Region",0)`; the tool unpacks C15 with fixture 0,0,0. Blocks without a locator keep `Fixture($A$3,0,0,0,0)` |
| Blobs (`DetectBlobs`, or `SortBlobs` of an Edge AI mask) | 5 | `GetX/GetY(blobs,i)`; theta 0, a constant, or the blob angle |
| FindCircle, two levels | 2 | master `FindCircle($A$0,0,0,0,...)`; seven `FindCircle($A$0,$B$6,$C$6,0,...)` fixtured to it; each `ExtractHistogram` fixtured to its own hole. If the master fails, every child is #ERR |
| Edge-fit point | 2 | `GetFitEdgePosX/Y(InspectEdgePosition,0)` or `(...,1)` as fixture X (and Y) of `FindLine` or `ViDiELClassify` |
| EditPoint | 2 | `EditPoint($A$0,0,0,0,1,"Point",2)`; the region controls (one in one job, two in the other) take `GetX`/`GetY` of the point as fixture, so one drag moves them |
| FindLine | 1 | `ExtractColorHistogram($A$0,$C$6,0,0,...)`, `C6` = X of the line |
| Blob bounding-rectangle corner | 1 | see below |

- **Theta:** 0 (translation only) in 147 calls / 13 jobs; a locator angle in 128 calls / 19 jobs; a constant angle in
  284 calls / 2 jobs.
- **Single-axis fixtures** when the part moves only one way: `Filter($A$0,0,$D$69,0,...)` (Y only),
  `ViDiELClassify($A$0,$C$9,0,0,...)` (X of a sorted blob), `ViDiELClassify($A$0,B11,0,0,...)` (X of an edge-fit
  point), `ExtractColorHistogram($A$0,$C$6,0,0,...)` (X of a FindLine edge). On 26.2 write `EdgeAIClassify`.
- **Corner of a blob:** `A11 BoundingRectangle($A$4,0,0,0,0,0,0)`. `G11 if(F11<90,F11,F11-180)` turns blob angles of
  90 deg and more back by 180 deg. The corners are `TransFixtureToPixel($A$0,$B$11,$C$11,$F$11,0,0,0)`, `(...,$D$11,0,0)`,
  `(...,$D$11,$E$11,0)` and `(...,0,$E$11,0)`, and `A13 if(F11>90,I11,K11)` picks one. Then
  `E13 EditRegion($A$0,$B$13,$C$13,$G$11,1,1,1,1,"EditRegion",0)` and
  `InspectEdge($A$0,0,0,0,F13,G13,H13,I13,J13,K13,...)` read its result row (5 times in one job).
- **Calibrated image for the locator only:** `C4 Calibrate(D4:K4)` (two pixel/world point pairs in 8 cells),
  `A5 CalibrateImage($A$0,$C$4)`, then PatMax trained and run on A5 (results in world units). The edge tools stay on
  `$A$0` in pixels, and a fixed mm-per-pixel cell converts their widths. World-unit results are not used as fixtures.
- **Sectors around a found centre** (one large job; the connector's `demo-ring-check` example uses the same
  technique): the same relative box at a fixed theta per sector, `ExtractHistogram($A$0,D9,E9,0,72,-30,30,60,0,0,0,0)`
  to `ExtractHistogram($A$0,D9,E9,315,72,-30,30,60,0,0,0,0)` (8 slices 45 deg apart), then `HistCount` per slice and
  `Min` across them.
- **Pitfall:** 21 of the 40 hand-written jobs with a PatMax locator and inspection tools never fixture the
  inspections. 19 are copies of one template that searches -35 to 35 deg and then reads a histogram at fixed image
  coordinates. Another runs Edge AI over the whole image, where no fixture is needed. Fixture every inspection region
  to the locator unless the part is mechanically fixed, and check the locator first in the pass logic.
- Edge AI tools take fixture arguments in 6 of 67 calls. 3 more follow the part through a fixtured `EditRegion` that
  the tool unpacks with fixture 0,0,0 (snippet blocks). Both work.

## Speed

What costs time, roughly in order (inferred from the help and Profile Job experience):

1. **Pattern search.** Search region area, angle range (default plus or minus 15; 360 degrees is far slower), scale
   range (default 100 to 100), Number to Find, Accuracy Mode (0 = low, faster), Coarse Granularity (larger = faster,
   1-30, default 4), XY Overlap. Keep the search region tight (External Region of a small `EditRegion` around the
   expected position), limit angles to the real range, and use Accuracy Mode 0 when only presence or a coarse position
   is needed. Set the tool Timeout (0-30000 ms, default 5000) so a bad image cannot stall the job. A trained pattern uses
   about 1 MB. In 26.2 the pattern tools are PatMax RedLine only (`TrainPatMaxRedLine` / `FindPatMaxRedLine`); older
   In-Sight Explorer names such as FindPatterns and FindPatMaxPatterns are not 26.2 spreadsheet functions.
2. **Edge AI tools.** Larger feature size and smaller regions are faster; changing EdgeAIRead region or character size
   at run time is slow; the first run after a restart is slower. EdgeAISegment runs on the GPU of an In-Sight 6900 only
   when trained there.
3. **Image filters and large-area tools** (Filter, CompareImage, blobs over the full image). Restrict regions; downscale
   with `ScaleImage` when full resolution is not needed.
4. **Code and text reading** over large regions.
5. **Loops** (`Repeat`, `RepeatUntil`) multiply their cells' cost.
6. **Graphics.** Profile Job shows Graphics Time separately; keep `Show = 0` on tools whose graphics nobody needs and
   draw one summary instead.
7. **Output.** `WriteImage` and `WriteData` with blocking execution wait for the transfer; send images only when needed.

How to measure and limit:

- `SetJobTimeOut($A$0, ms)` once per job; vision tools stop with a timeout error when it runs out (Edge AI tools do
  not; see the next section). `GetJobTimedOut($A$0)` = 1 if it happened.
- `GetJobTimeOutElapsed(cells)` after a step gives its finish time; it must be the whole formula of its cell (connector
  rule). `GetJobTimeOutRemaining(cells)` gives the time left. `GetTime(range)` gives a block's execution time,
  `GetAllTime(A0)` (alone in its cell) the acquisition-to-end time. The SetJobTimeOut family needs firmware 26.1.0 or
  newer, which the 26.2 target has; legacy jobs time with `GetTime` and `GetAllTime(A0)` only.
- Edge AI time depends on the camera hardware: time each Edge AI tool on the target and keep the rule-based version
  when it meets the cycle time and the accuracy.
- Profile Job panel (View > Profile Job): per-cell time, tool time and graphics time, execution order and dependencies.
  Times differ between the emulator and each camera model; measure on the target.
- Disable work that is not needed: a cell's enable condition (`[enabled-if C18]`) skips the cell; the snippets disable
  a whole block with a ListBox On/Off cell. Skip inspection rows when the locator found nothing.
- Keep the trigger interval at least 1.5 times the job time (23.1.1 release note) and check
  `GetImageOverrunBufferCount` for lost acquisitions.

## Time, registers and events

- **Previous versus current result:** `ShiftRegister(Event, Value, Steps, Reset)` keeps the last values of a cell
  inside the running job (read them with `GetValue`, or `GetMean` / `GetSDev` / `GetMin` / `GetMax` for drift over the
  last N parts). Compare the previous result with the current one there. Run-time history is never kept on the camera:
  it leaves only by FTP or SFTP to the user's own server (`WriteImage` / `WriteData`, see the `communications` card).
- **Events:** `Event(...)` cells sequence work that one trigger cannot do: several images with a different focus or
  exposure each, started from a discrete input (`Event(101)` = IN1 rising edge), or a cell state toggled by a button or
  a PLC External Event (`Event(200)`-`Event(207)`). The inspection itself stays on `$A$0`. The robot recipe (input edge,
  exposure, AutoFocus, `Event(3)`, `Trigger`, `Event(1)`, output) is in the `communications` card.
- **Patterns with exact cells** (event codes, counters, statistics, timers, reject tracking, retakes, routing): the
  `events-registers` card, sections P01-P15.

## Decisions and outputs

- **Per check:** a 1/0 cell, for example `InRange(Value, Min, Max)`, `Value < Setting_Max`, or
  `getnfound($A$7)&&(counterror($A$7)==0)`. `InTolerance(Actual, Expected, Tol%, Margin)` for relative limits.
- **Errors are failures on purpose:** a tool that cannot run returns #ERR, and #ERR spreads to every dependent cell.
  Use `ErrFree(cell)` to turn it into empty (0) at the decision, and `CountError(cell)` to report that the tool
  failed. Example: `If(CountError($A$8)>0,0,1)`.
- **Choosing text and codes:** `If(c, a, b)`, `Choose(i, "PASS", "FAIL", "NOT FOUND", ...)` (index from 0),
  `Switch(case, default, c0, v0, ...)`, `MinI` / `MaxI` for the worst region. Put text produced by If or Choose in its
  own cell before using it in PlotString (connector rule).
- **Job pass:** one cell combining all checks, as in the snippets: `S16 $G$9&&$G$24`, `S17 ErrFree($S$16)`. Select it
  as the Job Pass/Fail watch cell (Sensor menu > Job Status Settings: fail on #ERR, value < 0, = 0 and/or > 0); the
  result goes into the Job Pass bit of EtherNet/IP, PROFINET, SLMP and Modbus, the result queue and the HMI. In the
  sheet JSON this is `passFailCell` with `passFailCondition` 11 in the user's jobs, which matches fail on #ERR, < 0 and
  = 0 (inferred bit mapping). The connector's build does not set it, so tell the user to select the `Result_Pass` cell.
  It does not follow inserted rows, so re-select it after inserting rows above it: 21 of the user's jobs watch an empty
  or text cell after the block moved.
- **Display:** `Status(cell,"PASS","FAIL","",65280,16711680,16776960)` (for a 0/1 cell the negative label never shows),
  `ColorLabel`, `PlotString` with PASS / FAIL in green `0x32CD32` or red `0xFF0000`, region outlines in the same colours.
- **Counters:** `CountPassFail($A$0, PassCell, Reset)` with `GetPassCount`, `GetFailCount`, `GetErrorCount`,
  `GetTotalCount`.
- **To a PLC / the line** (what the user's jobs do; recipes in the `communications` card):
  - Discrete: pack lines into one word (`Sum` of `value*Power(2,line)`) and write it once per image with
    `WriteDiscrete($A$0,0,<lines>,word)` (Online only; each line needs Signal Type = Programmed). Respect the model limits:
    7 bits on 2800, 6 on 3800/3900, 4 on 8900/L38, 16 on 6900. Agree on polarity; most of the user's jobs put FAIL on OUT0.
    Inputs with `ReadDiscrete`.
  - Factory protocol: `FormatOutputBuffer` (b bit, i int8, u uint8, il int16, ul uint16, d int32, f float32, uq uint64,
    sN string; floats as `f`) -> optional `CombineOutputBuffers` -> `WriteResultsBuffer($A$0,$A$0,buf,{Result_Pass},100,100)`
    (protocol 1 EtherNet/IP, 2 PROFINET, 3 SLMP, 4 Modbus TCP, 100 the enabled one). Read PLC data with
    `ReadUserDataBuffer($A$0,...)` and one `GetBufferData` per field into named settings (none of the user's jobs does
    this yet).
  - Images and logs: WriteImage (12 arguments as stored) gated to FAIL images; WriteData CSV (10 arguments, Format before
    Append); credentials in EditString/EditPassword cells; history goes to the user's own (S)FTP server, never kept on
    the camera.
  - TCP or serial strings: `FormatString` -> `WriteDevice` on a `TCPClient`/`TCPServer` cell, or `WriteSerial`.
  - Named cells for OPC UA tags, HMI and reports. See the `communications` card for protocol set-up.

## Edge AI versus rule-based tools

**Rules first.** The most practical, bulletproof deployments are rules-based: PatMax RedLine to locate, edge and defect
tools to inspect, then smart measurement. Edge AI (classify, segment, anomaly) is powerful but adds processing time
that depends on the camera hardware. Use it in a hybrid when it makes the job simpler, not by default, and measure the
time it adds on the target. Simplicity over complexity, if it does the job.

### When Edge AI is the better choice

- Part variability too high for a pattern match, or high natural variation of good parts (natural products, textured
  or cast surfaces, printed backgrounds) where rules would need constant tuning.
- Anomalies: defects with no known form, size or contrast (`EdgeAIAnomalyDetect`).
- Segmenting scratches and similar cosmetic defects so blob and measurement tools can size them (`EdgeAISegment`).
- Cosmetic or texture defects with no fixed size, shape or contrast (scratches on brushed metal, stains, wrinkles).
- Deformable or variably shaped parts (cables, seals, bags, food).
- Classification by appearance (right component or variant, orientation with subtle cues, many colour variants).
- Text on difficult backgrounds or in varying fonts (EdgeAIRead pre-trained models need no font training).
- Long rule-tuning time that still leaves escapes or false rejects.

Prefer rule-based tools for **measurement and gauging**, precise **position**, **counting** of clean objects, code
reading, and anything that must report numbers with traceable limits; they are faster, deterministic and need no
licence. The hybrid: locate and fixture with PatMax RedLine, then run Edge AI only on the small fixtured region, and
feed a segment mask back into rule-based tools for the limits. Decision patterns and result blocks from the user's
jobs are in the `edge-ai` card.

### The Edge AI tools

| Tool | Does | Training (26.2 help) | Main outputs |
|---|---|---|---|
| EdgeAIClassify | assigns the region to one of your classes; optional unclassified (outlier) detection | define classes, collect samples, label until Model Health is high; confidence threshold default 70 | GetClassLabel, GetScore, GetPassed, GetModelHealth, GetIsUnclassified |
| EdgeAISegment | finds and outlines the pixels of each painted class (defects or features) | paint with pen or polygon, at least 5 images per class; feature size 16, 32, 64 (default) or 128 | GetOutputMask (image for blob tools), GetScoreMap, GetClassLabel |
| EdgeAIAnomalyDetect | flags anything that differs from good parts | label at least 2 OK and 1 NG images; feature size and auto threshold (Prioritize OK, Balanced, Prioritize NG) | label, GetAnomalyScore, GetAnomalyThreshold, score map, GetOutputMask(tool) (one argument: the anomaly mask image) |
| EdgeAIRead | reads characters | Pre-Trained v2 Standard (default), v2 Complete, v1 Standard, or User-Trained by labelling | String, GetPassed (fielding), per-character score |
| EdgeAIClassify3D, EdgeAISegment3D | the same on L38 height data | as above | as above |

New jobs target firmware 26.2 or newer and use these EdgeAI* names. The same tools were called ViDiELClassify,
ViDiELSegment, ViDiELAnomalyDetect and ViDiELRead before 26.1.0 (legacy jobs only). Training is interactive in the
property sheet; trained models cannot be pasted from another job (connector rule), so a generated job leaves a
training step for the human.

### Licensing

- The camera needs the Edge AI tool licence (in the product ID, for example -SA for all tools; see the
  `product-guide` and `vision-suite-tools` cards). Upgrades use the License Configuration utility.
- The **PC emulator** needs a CodeMeter licence for Edge AI: the USB licence dongle, or a Cloud Credential File
  imported into CodeMeter Control Center (the PC must stay online; a network drop can disturb the emulator during Edge
  AI work).

### Timing expectations

- Edge AI tools are usually the slowest cells in a job; time them on the target camera, not the emulator (inferred).
- Feature size trades speed for detail (Segment: the image is downscaled by feature size / 8 per axis; larger is
  faster). Smaller regions are faster.
- `SetJobTimeOut` does not stop an Edge AI tool mid-run. Cognex's sample job TimeoutForELTool checks the remaining time
  first and skips the tool:

  ```text
  B1  SetJobTimeOut(A0,30)
  A18 GetJobTimeoutRemaining(A15)
  B18 EditInt(0,255)                 expected Edge AI run time in ms
  C18 if(A18> B18, 1, 0)
  A21 [enabled when $C$18] EdgeAIRead($A$0,$C$15,$D$15,$E$15,43.502,-23.226,177.552,42.557,356.599,2,50,0,0,0,"",0)
  ```

  The sample (saved by firmware 26.1) passes 16 arguments to EdgeAIRead; the 26.2 help table lists 13 and the legacy
  ViDiELRead jobs use 13 (`...,2,50,"",0`). Copy the formula from a job saved by the target firmware or insert the tool
  in Vision Suite.

- The first inspection after a restart, and after a run-time change of region or character size, is slower.
- On the In-Sight 6900, EdgeAISegment uses the GPU only if trained (or retrained) on the controller.
