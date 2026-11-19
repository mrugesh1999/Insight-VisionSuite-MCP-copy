# Design files and the layout template

A **design** is everything needed to build a job: the layout of the sheet, the Cognex tools, the training image, the
checks and the report text. Claude writes it as JSON. `import_to_vision_suite` builds it in Vision Suite, and the
connector keeps a copy next to the job:

```
<project folder>/
  Claude-Designs/<Job>.design.json         the design (reuse it, change it, rebuild from it)
  Claude-Docs/<Job>/<Job>.html             the job report, written once by document_job when the job is final
  Claude-Docs/<Job>/<Job>-package.zip      report + sheet picture + design + screenshots + the signed .jobx
  Claude-Runs/                             working copies (a failed build's __check copy; run copies only with read: "copy")
  Claude-Backups/                          the job that was open in Vision Suite when a build replaced it with unsaved
                                           work in it, and the job file before a read: "copy" run saved changes over it
```

One job file is run in place: test runs step the Record/Playback filmstrip with its First/Next buttons and read the
job's own CSV log (`outputs.data` with `storage: "local"`) or, without one, its named result cells in the spreadsheet,
so nothing is saved per image. A build saves once. Builds and runs only record
results (`runs.json`, one screenshot per image). The report is written **once**, by `document_job`, when the job is
final, and `document_job clean_up=true` then moves what the work left (Claude-Runs, Claude-Backups, screenshots no run
refers to, designs of jobs that are gone, the playback folders) to the Recycle Bin.

To rebuild a job, or start a new job from an old one, ask Claude, for example: *"Build
Claude-Designs/Cap-Check.design.json again with FAIL at 35 %."* Claude passes the file as `spec_file`; any field you
pass alongside it overrides the file. A `spec_file` is read from the workspace folders or, for a `.json` design Claude
drafted there, from Claude's own scratchpad (`%TEMP%\claude`); the connector only reads it, and everything it writes
stays inside the workspace folders.

## A design, top to bottom

```json
{
  "start_from": "blank",
  "image": "images/good_01.png",
  "save_as": "Cap-Check.jobx",
  "about": "What the job does, in plain English (job report).",
  "maintenance": "- How to adjust it (job report; '- ' lines become bullets)",
  "legend": "Green = PASS, red = FAIL",
  "layout": { "...": "the sheet, see below" },
  "cells": [ { "cell": "B95", "formula": "..." } ],
  "then":  [ { "note": "...", "cells": [ ... ] } ],
  "verify": { "trained_cell": "{Model_Trained}", "max_errors": 0, "expect": { "Result_PartsFound": [10, 12] } }
}
```

| Field | Meaning |
|---|---|
| `start_from` | `blank` (recommended: a new job with only A0), `open` (change only the listed cells of the job open in Vision Suite; `base_job` = its file), or leave it out to start from `base_job`. |
| `image` | The training image, loaded with Vision Suite's Open Image before the cells are pasted. Relative paths are looked up in the project folder. |
| `save_as` | The new job. A bare name goes into the project folder. `overwrite: true` replaces an existing file; it is backed up first. |
| `layout` | The sheet in the standard layout (next section). |
| `cells` | Hand-placed cells, for anything the layout doesn't cover. They win over layout cells at the same address. |
| `then` | Steps after the paste, e.g. a setting changed back. The layout adds the `after_build` steps itself. |
| `verify` | Checks on the training image before anything is saved. Nothing is saved if one fails. |
| `job_status` | The job's Pass/Fail cell, set before the save: `{"cell": "T4", "fail_on": ["err", "lt0", "eq0"]}` (an address, a cell's name, or `{Pass}`). Left out, a build sets the job's pass result when the job has no cell yet; `{"leave": true}` leaves it. |
| `about`, `maintenance`, `legend`, `title` | Text for the job report. |

## The layout template

The layout places every cell in one consistent, easy-to-read Cognex-styled sheet:

```
row 0        title bar (yellow on charcoal); A0 stays the image
rows 1-3     how-it-works notes (grey italic)
STEP 1       settings: label | yellow EditInt/EditFloat box (column I) | unit      RESULT FOR THIS IMAGE (column T)
                                                                                SPEED (ms after the image is taken)
STEP 2 ...   the tools: one labelled row each, formula in column D, note to its right
STEP n       SHOW THE RESULT ON THE IMAGE: PASS/FAIL and a details line inside the image, top-left
STEP n+1     SEND THE RESULT (optional outputs block): discrete lines, PLC packet, images, CSV log; columns B-R
STEP n+2 ... tables: one row per found part, column headers, zebra rows
```

```json
"layout": {
  "title": "CAP CHECK  |  every cap in the tray  |  built by Claude with standard Cognex In-Sight tools",
  "notes": ["How it works: ...", "Change only the yellow boxes."],
  "settings": [
    { "name": "FailBelowPct", "label": "FAIL if the dimmest slice < this % of the brightest", "min": 5, "max": 95, "value": 40, "unit": "%" },
    { "name": "TrainModel", "label": "Train the model now?  (1 = yes)", "min": 0, "max": 1, "value": 1, "after_build": 0 }
  ],
  "speed": { "time_limit_ms": 10000 },
  "results": [
    { "name": "Pass", "pass": true, "label": "INSPECTION RESULT  (1 = PASS)", "formula": "({PartsFound}>0)&&({PartsFail}<1)" },
    { "name": "PartsFound", "label": "Parts found", "formula": "GetNFound({FindParts})" },
    { "name": "PartsFail", "label": "Parts failed", "formula": "Sum({first:Parts/FAIL?}:{last:Parts/FAIL?})" }
  ],
  "steps": [
    { "title": "FIND THE PARTS  (Cognex PatMax RedLine)", "rows": [
      { "name": "TrainRegion", "label": "Training region (1 good part)", "formula": "Annulus($A$0,0,0,0,560,780,62,132,0)", "note": "Where the model is taught." },
      { "name": "Model", "label": "Part model (PatMax)", "formula": "TrainPatMaxRedLine($A$0,0,0,0,0,0,440,320,0,0,{TrainRegion},0,0,1,1,4,1,20,{TrainModel},0,0,0)" },
      { "name": "Model_Trained", "label": "Model trained?  (1 = yes)", "formula": "GetTrained({Model})" },
      { "name": "FindParts", "label": "Find all parts", "timed": true, "formula": "FindPatMaxRedLine(...{Model}...)" }
    ]}
  ],
  "banner": { "details": "FormatString(\"%.0f parts  |  %.0f FAIL  |  %.0f ms\",{PartsFound},{PartsFail},{Speed_TotalMs})", "rotated_setting": true },
  "tables": [
    { "name": "Parts", "title": "CHECK EACH PART  (one row per part)", "rows": 30, "timed": true, "timed_column": "Dim %",
      "columns": [
        { "head": "Part #", "formula": "{i}" },
        { "head": "Found?", "formula": "{c:Part #}<{PartsFound}" },
        { "head": "X", "formula": "GetX({FindParts},{c:Part #})", "enable": "{c:Found?}", "decimals": 1 },
        { "head": "Result", "formula": "Choose({c:Code},\"PASS\",\"FAIL\",\"-\")", "style": "bold" }
      ]}
  ]
}
```

The complete working example is [`examples/demo-ring-check/demo-ring-check.design.json`](../examples/demo-ring-check/demo-ring-check.design.json),
which has 1,239 cells and is built and verified in about 20 seconds.

### Settings

Every setting has a `name` and a `label`, and a `type` that picks the control an engineer would expect. Pick the
control for the job a person does with it, never "type 1 for yes":

| `type` | Control | Extra fields | Use it for |
|---|---|---|---|
| `number` (default) | `EditInt` / `EditFloat` | `min`, `max`, `value`, `unit`, `decimals` | counts, thresholds, limits |
| `float` | `EditFloat` | as above | scores, tolerances, gains |
| `checkbox` | `CheckBox` | `checked` | on/off: show graphics, use an option |
| `button` | `Button` | `caption`, `build_trigger` | one-shot actions: train a pattern, reset counters |
| `list` | `ListBox` | `options` (names), `value` (index) | a named choice: which side counts as forward |
| `text` | `EditString` | `value`, `max_length` | a part name, a code to compare |
| `region` | `EditRegion` | `x`, `y`, `w`, `h`, `angle` (image pixels), `curve` (degrees; +/-360 closes the rectangle into a ring, as in the user's jobs; verify in Vision Suite), `bend` (let the operator change the curvature; off by default), `image`, `fixture`, `fixture_at`, `show`, `color` | a search or inspection area |
| `composite_region` | `EditCompositeRegion` | `shapes`: `{shape: rect / circle / annulus, add: false to subtract, x, y, w, h, angle, curve, r, inner, outer}`, and `image`, `fixture`, `fixture_at`, `show`, `color` | areas with holes, rings, combined areas |

Numbers are named `Setting_<name>`; whole numbers become `EditInt`, `decimals` or a non-whole value an `EditFloat`.
With `after_build: 0` a number is 1 while the job is built and 0 afterwards.

**Regions** are the way to place every search and inspection area. The engineer double-clicks the cell and drags the
region on the image instead of editing X and Y numbers. The starting shape is stored in the cell, so it appears where
the part is on the training image. Each region gets a **Show** checkbox next to it and is drawn in the last step while
the box is ticked. In formulas `{SearchRegion}` is the region cell.

Tools with an external-region argument take it after placeholder region numbers, as their **11th** argument:
`ExtractHistogram`, `DetectBlobs`, `FindPatMaxRedLine`, `TrainPatMaxRedLine`, `MatchColor`, `ExtractColor`, and
`InspectEdge` for a `region` only (not a `composite_region`). Example:
`FindPatMaxRedLine($A$0,0,0,0,0,0,100,100,0,0,{SearchRegion},{Model},...)`. The colour **training** functions have no
fixture or region numbers: `TrainMatchColor(Image, TrainEvent, {Region}, ColorName, Darker, Lighter)` takes the region
as argument 3. The help puts it 2nd in `TrainExtractColor(Image, {Region}, Event, ...)`, but the one real call has more
arguments than the help lists, so copy a working formula for that one. Other tools take the region's values:
`GetX({R}),GetY({R}),GetWidth({R}),GetHeight({R}),GetAngle({R})` (and `GetCurve({R})`), with fixture 0,0,0.

- **`color`** is a literal (`0x00AEEF`, the default) or a formula. `"color": "If({Result_Pass},0x32CD32,0xFF0000)"`
  draws the outline green on PASS and red on FAIL, as the region plots in the user's jobs do.
- **`image`** names the image the control and its plot are drawn on: `$A$0` (the default) or a step row such as
  `"{Smoothed}"` (a Filter output). Filter outputs and Edge AI masks share the pixel grid of A0; images in other
  coordinates (CalibrateImage, TransformImage, ScaleImage) do not (inferred).
- **`curve`** bends a rectangle by that many degrees; `360` or `-360` closes it into a full ring, which 46 cells in
  the user's jobs use instead of an annulus (PatMax models, calipers all around a part, grey level in a ring). Verify
  the stored shape in Vision Suite. **`bend: true`** lets the operator change the curvature; keep it off when the tool
  has no curve.
- **Edge regions point along their X axis.** FindLine searches for the edge along the region's X axis (its arrow) and
  returns a line along its Y axis (measured in Vision Suite): `w` is how far to search across the edge, `h` how much of
  the edge to fit, and an edge running at angle *a* needs `angle` *a* + 90. Angles are positive clockwise on screen.
  `lookup_function FindLine` has the details and what applies to the other edge tools.

A region that must follow the part goes in a **step row** right after its locator, with `fixture` and `fixture_at`:

```json
{"name": "TabWindow", "label": "Tab window (follows the cap)",
 "region": {"x": 1300, "y": 900, "w": 200, "h": 120,
            "fixture": ["GetX({FindCap},0)", "GetY({FindCap},0)", "GetAngle({FindCap},0)"],
            "fixture_at": [1250, 780, 0]}}
```

`fixture_at` is where the locator found the part on the training image; the shape is given in image pixels on that
image.

**Training** a pattern: a `button` setting (`"caption": "Train hinge", "build_trigger": true}`) and the training
function's Train argument `{TrainHinge}`. The engineer presses the button to retrain on the current image; the build
presses it once for you (a small switch next to the button is set to 1 while pasting and back to 0 afterwards). A `then`
step with `"press": "TrainHinge"` and a `frame` or `image` presses it with that image shown; it also works in a later
edit of the job (`start_from: "open"` or `base_job`, no layout), where the switch `Setting_TrainHingeOnBuild` is found
by name in the job, e.g. to retrain the pattern after the cell was changed. A job without that switch is refused with
what to do (press the button in Vision Suite, then save the open job).

Settings added for you:

- **Time limit for the vision tools** (`Setting_TimeLimitMs`, unless `"speed": false`).
- **Image shown rotated 180 deg in Vision Suite?** (`Setting_DisplayRotated`, when `banner.rotated_setting` is true).
  It moves the result text so it stays at the top-left of the screen.
- **Send the outputs** and the file server boxes, when the layout has an `outputs` block (see Outputs below).

The PASS/FAIL text (24 pt) and the `details` line (12 pt) start at image pixels (40, 40) and (40, 270). When the parts
fill the image (a closer working distance, a larger part), put them where no part is with **`banner.at`** and
**`banner.details_at`**, e.g. `"at": [20, 0], "details_at": [260, 25]` for a free band along the top edge. Check the
spot on every test image: text over a part hides what the operator needs to see.

### Results

`name`, `label`, `formula`, `unit`, `decimals` and `big`. Each result is named `Result_<name>`.

- The result with **`"pass": true`** comes first. It also gets a PASS/FAIL text cell next to it, which colours the
  result text on the image.
- **TOTAL INSPECTION TIME** (`Speed_TotalMs`) is always added. It is the time from image to the last result.

### Steps

Each step has a `title` and `rows`. Each row has `label`, `formula` (or `formulas` for several cells side by side),
`name`, `note`, `enable` and `timed`. A row with **`"timed": true`** gets its own line in the SPEED panel
(`Speed_<label>Ms`), so you can see what costs time. A row with **`region`** instead of a formula places an interactive
region there (see Regions above), usually right after the locator it follows.

**`enable`** runs the row's (first) cell only while another cell is not 0: `true`, `false`, one name such as
`"{Found}"`, or an expression such as `"{LeftFound}&&{RightFound}"`. In-Sight enables a cell from one other cell, so
for an expression the layout adds a small grey helper cell right after the row's formulas (the note moves one column to
the right) and points the enable at it. A disabled cell keeps its last value: guard what reads it with the same
condition.

**A filter step feeding later tools.** Any step row can hold an image function, and later rows take its name as their
Image. Filter has no External Region slot (19 arguments) and no Curve, so unpack a region row into it (Bend is off by
default) and keep the reading tool's region inside the filtered area. Example (illustrative values):

```json
{"name": "FindPart", "label": "Find the part (largest blob)",
 "formula": "DetectBlobs($A$0,0,0,0,0,700,2448,670,0,0,0,1,50,0,1,1,0,100,100000000,0)"},
{"name": "Band", "label": "Edge band (follows the part up and down)",
 "region": {"x": 0, "y": 720, "w": 2448, "h": 80, "fixture": ["0", "GetY({FindPart},0)", "0"], "fixture_at": [0, 1014, 0]}},
{"name": "Smoothed", "label": "Denoise along the edge (Local Median 15 x 1)",
 "formula": "Filter($A$0,0,0,0,GetX({Band}),GetY({Band}),GetWidth({Band}),GetHeight({Band}),GetAngle({Band}),17,15,1,1,128,128,128,1,1,0)"},
{"name": "Binary", "label": "Binarize at 70",
 "formula": "Filter({Smoothed},0,0,0,GetX({Band}),GetY({Band}),GetWidth({Band}),GetHeight({Band}),GetAngle({Band}),0,3,3,0,70,128,128,1,1,0)"},
{"name": "EdgeScan", "label": "Calipers on the filtered band", "timed": true,
 "formula": "InspectEdge({Binary},0,0,0,GetX({Band}),GetY({Band}),GetWidth({Band}),GetHeight({Band}),GetAngle({Band}),0,0,5,5,0,50,3,0,0,20,0)"}
```

The region control is drawn on `$A$0` unless it names its `image` (see Regions above). A fixture with one formula left
at "0" follows the part in one direction only, as the user's jobs do for bands that span the image.

Simple first: a PatMax locator, edge and defect tools and a measurement make the most robust jobs. Edge AI tools
(classify, segment, anomaly) add processing time that depends on the camera; use them in a hybrid where a pattern
match cannot cope with the variation, for anomalies, or to segment scratches, when they make the job simpler.

### Outputs (send the result)

Real jobs wire the result to the line: 35 of the user's 101 jobs write discrete outputs and 4 send a PLC result
packet. The optional `outputs` block adds the step **SEND THE RESULT** after the result on the image. Its cells are
named `Output_*` and use columns B to R only, so a Cognex snippet framework in columns S to Z stays free.

**Pick the output by how the camera is wired, and only that one** (ask the user when it is not known):

- **Discrete I/O cable** (the camera's power and I/O cable to a reject valve, a blower or a PLC input card): `discrete`,
  written with `WriteDiscrete`.
- **PLC over Ethernet** (EtherNet/IP, PROFINET, SLMP, Modbus TCP): `plc`, a result packet with `FormatOutputBuffer` and
  `WriteResultsBuffer`. Not `WriteDiscrete`.
- A line that blows every part off until the camera says "good" wants a PASS line: `{"line": 0, "value": "pass"}`. It is
  1 only for a good part, so an error, a NO DECISION or a camera that is off keeps blowing (fail-safe).

Keep the operator's controls few: the block adds a switch or a box only where the operator needs one.

```json
"outputs": {
  "discrete": [
    { "line": 0, "value": "fail" },
    { "line": 1, "value": "pass" }
  ],
  "plc": { "protocol": 1, "byte_order": 100,
    "fields": [ { "value": "{Result_Pass}", "type": "b" },
                { "value": "{Result_PartsFound}", "type": "d" },
                { "value": "{Result_WidthMm}", "type": "f" } ] },
  "images": { "storage": "ftp", "when": "fail", "path": "fail-images", "name": "caps", "format": "png" },
  "data": { "storage": "ftp", "file": "cap-log", "values": ["{Result_Pass}", "{Result_PartsFound}", "{Result_WidthMm}"] }
}
```

[`examples/demo-ring-check/demo-ring-outputs.design.json`](../examples/demo-ring-check/demo-ring-outputs.design.json)
is a small working example: OUT0 rejects, OUT1 passes, and FAIL images go to an FTP server.

| Part | Settings added to STEP 1 | Cells in SEND THE RESULT |
|---|---|---|
| `enabled` (only when given) | **Send the outputs** (`Setting_OutputsEnabled`, ticked with `true`, unticked with `false`) | every write cell is enabled by it; without `enabled` the writes always run (going Offline stops the job) |
| `discrete` | | `Output_Line<n>` (0 or 1) and its weight `value*2^line` per line, `Output_DiscreteWord` = their `Sum`, and one `Output_WriteDiscrete` = `WriteDiscrete($A$0,0,<lines>,word)` |
| `plc` | | `Output_PlcBuffer` = `FormatOutputBuffer(0,"b:d:f",...)`, `Output_PlcWrite` = `WriteResultsBuffer($A$0,$A$0,buffer,result code,protocol,byte order)`, and one row per field with its byte offset |
| `images` | **Save the FAIL images** (`Setting_SaveImages`); for FTP/SFTP the file server, user and password boxes and the image folder | `Output_Now`, `Output_Time`, `Output_ImageName`, `Output_SaveImageNow` and `Output_WriteImage` |
| `data` | **Log a line** (`Setting_LogData`); for FTP/SFTP the same file server boxes and the log folder | `Output_Now`, `Output_Time`, `Output_LogLine` (one CSV line), `Output_LogNow` and `Output_WriteData` |

**Discrete lines** (`discrete`, a list):

| Field | Meaning |
|---|---|
| `line` | 0-15 (default: the position in the list). One word is written from line 0 to the highest line; lines not listed are written 0. Cameras allow 7 lines on the 2800 (4 outputs and 3 LEDs), 6 on the 3800/3900, 4 on the 8900/L38 and 16 on the 6900. |
| `value` | `fail` (the default: 1 when the part fails, and when the pass result is #ERR), `pass`, one `{Name}` (1 when it is not 0), or `0` / `1` |
| `polarity` | `high` (default) or `low` (inverted) |
| `label` | the row label; default e.g. `OUT0  REJECT  (1 = FAIL)` |

A "reject output" is line 0 = `fail`, the convention in 21 of the user's jobs. Agree the polarity with the PLC
programmer: a PASS line (1 = PASS) drops to 0 when the camera is off or changing jobs, which reads as reject. On the
camera, set Discrete I/O Settings > Signal Type = Programmed for every line the job writes.

**PLC packet** (`plc`):

| Field | Meaning |
|---|---|
| `protocol` | 1 EtherNet/IP (default), 2 PROFINET, 3 SLMP, 4 Modbus TCP, 100 the enabled protocol |
| `byte_order` | 100 the protocol default (default), 0 big endian, 1 little endian, 2 or 3 with 16-bit word swapping |
| `fields` | in order: `value` (`{Name}` or a formula), `type` and an optional `name`. Types: `b` bit (1 byte), `i`/`u` 8-bit, `il`/`ul` 16-bit, `d` 32-bit integer, `f` 32-bit float, `uq` 64-bit, `sN` text of N bytes. Without a type the pass result is `b` and every other value `f`. |
| `result_code` | the Result Code (default `If(ErrFree({Result_Pass}),1,0)`: 1 PASS, 0 FAIL or #ERR, so an error still sends a result; 0 without a pass result) |

The build summary gives the byte map for the PLC programmer, for example
`byte 0 Pass b, byte 1 PartsFound d, byte 5 WidthMm f; 9 bytes in all` (fields packed in order). It warns when a value
with decimals is packed as `d` (the fraction is lost, as in two of the user's jobs: send it as `f`, or
`Round({Result_WidthMm}*1000,0)` as `d`), when the packet is over the 484 bytes of EtherNet/IP Inspection Results, and
when 16- or 32-bit fields are not aligned (put the 4-byte fields first).

**Images** (`images`):

| Field | Meaning |
|---|---|
| `storage` | `ftp` (default), `sftp` or `local` (the camera; the emulator saves on this PC). Saving every image on the camera can fill its storage. |
| `when` | `fail` (default) or `all` |
| `server`, `user` | starting values of the STEP 1 boxes `Setting_OutputServer` (host or IP, `:port` if needed) and `Setting_OutputUser`; leave them out of shared designs |
| `password_setting` | an empty `text` setting of the design that holds the password. Without it the build adds an empty **File server password** box. A `password` field is refused: never put a password in a design. |
| `path` | the folder: on FTP/SFTP the starting value of `Setting_ImageFolder` (empty = the default folder); on the camera (`local`) it is fixed in the job, no box |
| `name` | `timestamp` (default) or a short prefix. The file name is `<prefix>_<yyyymmdd_hhmmss_mmm>_<PASS or FAIL>` (FAIL also when the result is #ERR), built with `Now($A$0)` in one cell, `GetClock(<that cell>,"%Y%m%d_%H%M%S_%3N")` in the next (a nested `GetClock(Now(...))` is refused at paste) and `Concatenate` |
| `format` | `png` (default: lossless, so saved images can re-test the job), `jpeg` (smaller, as most of the user's jobs) or `bmp` |
| `max_append` | -1 (default: no counter, the time stamp keeps names unique) or the counter's limit |
| `graphics` | 0 (default) the image only, 1 also an SVG file with the graphics, 2 the graphics drawn into the image |

`Output_WriteImage` uses the 12-argument form that all 30 WriteImage cells in the user's jobs store:
`WriteImage(Image, Event, Storage, Server, User, Password, File Path, File Name, Format, Max Append, Reset, Overlay Graphics)`.
The 26.2 help's syntax line lists 18 arguments in another order, so validation may warn about the count: keep the
12-argument form and never mix the two orders. The cell runs only while `Output_SaveImageNow` is 1 (Send the outputs,
Save the FAIL images and, for `fail`, a failed or #ERR result).

**CSV log** (`data`): `storage`, `server`, `user` and `password_setting` as for images (one file server for both),
`path` (the folder, as for images), `file` (default `inspection-log`; WriteData adds `.csv`), `when` (`all`, the
default, or `fail`), `values` (default: every result and `Speed_TotalMs`; step rows such as `{Code}` can be listed
too) and `log` (default `true`; `false` builds the **Log a line** box unticked, as a delivered job has it). Each line starts with the time stamp; numbers keep the decimals of their result or step row, text results are
written in double quotes (`Concatenate(Stringf("%c",34),<text>,Stringf("%c",34))`: Stringf has no escape for a quote), so a comma inside one stays in its column. The line is a
`Stringf` ending in `\r\n`: WriteData appends the text exactly as given, with no line break of its own. `Output_WriteData` uses the 10-argument form the user's jobs store:
`WriteData(Data, Event, Storage, Server, User, Password, File Path, File Name, 3, 1)` (Format 3 = CSV before Append 1).
WriteData writes Offline too.

**Test runs read the log.** With `"storage": "local"` the emulator writes the log on this PC
(`%LOCALAPPDATA%\Cognex\In-Sight Emulator\<path>\<file>.csv`), and `vision_suite_run_images` reads one line per image
as it steps through the Record/Playback filmstrip: no job copy per image, nothing saved, the job stays open as it is.
The columns are named by the job's own `Stringf` (or by a header line the log starts with). For a job built before
text results were quoted, the commas of its one text result are put back into that text.
A job whose **Log a line** box is unticked (saved so) writes no line: its runs read the result cells from the grid, as
does `read: "grid"` given by name. A log for testing can stay in the delivered job with `"log": false`.

- On the PC there are no output lines, PLC or file partner, so these cells can show #ERR; `verify.max_errors` does
  not count communications cells or the cells that only depend on them. Test the outputs on the camera.
- The build selects `Result_Pass` as the Job Pass/Fail cell (see below), so the protocol Job Pass bit, the result
  queue and the HMI follow the result.
- Other keys in `outputs` are refused. Not in the block yet, so add them as hand-placed `cells` (recipes in the
  `communications` card): TCP or serial strings, PLC inputs (`ReadUserDataBuffer`), image sequences triggered by a
  discrete input with `Event` (for example a different focus per image), and `ShiftRegister` to compare the previous
  result with the current one. The camera keeps no run-time history: what must be kept goes by FTP or SFTP to the
  customer's own server (images, a log).

### Operator view on the HMI (`custom_view`)

An In-Sight **Custom View** is a block of cells the HMI shows over (or instead of) the image; the controls in it work
there, so the operator changes values without the spreadsheet (10 of the user's jobs have one, the "limits table":
name, actual, limit 1, limit 2, result light). The layout's `custom_view` block builds that table under STEP 1
(columns B to I) and the build sets Sensor > Custom View Settings to it:

```json
"custom_view": {
  "name": "Panel Gauge", "title": "PANEL GAUGE", "result_label": "PANEL",
  "rows": [
    { "label": "Width", "value": "{Width}", "min": "WidthMin", "max": "WidthMax", "unit": "mm" },
    { "label": "Height", "value": "{Height}", "min": "HeightMin", "max": "HeightMax", "unit": "mm" }
  ]
}
```

| Field | Meaning |
|---|---|
| `rows` | one per measurement: `label`, `value` (a result or step row, `{Width}` or `Width`), `min` / `max` (the names of number settings of the layout), `unit`, `decimals` |
| `name` | the view's name in Vision Suite (default `Operator view`) |
| `title` | the view's title bar (default: the layout title up to its first vertical bar) |
| `result`, `result_label`, `pass_text`, `fail_text` | the last row: the pass result (default the layout's `"pass": true` result) as `GOOD` / `NOT GOOD` with a light; `"result_row": false` leaves it out |
| `show_image`, `show_graphics`, `show_by_default` | the view's Display Elements and whether the HMI opens on it (all default `true`) |

- The settings a row names are **the view's Lowest and Highest boxes**: they move out of STEP 1 into the view (same
  `Setting_*` names), so there is one control per limit and the HMI changes the one the job uses. Each row gets an
  OK / OUT light, `Status(InRange(value, lowest, highest), "OK", "OUT", ...)`.
- The build sets the view after the paste and the Job Pass/Fail cell, before its one save, as an engineer does: Sensor
  > Custom View Settings > Add Custom View (or the view of that name), a drag over the block with the formula bar's
  green check, **Size To Contents**, Show Image / Show Graphics, the default box, the name, OK. The pick ends the block
  at the grid line nearest the pointer, so the drag ends at the last cell's bottom-right corner; a wrong block is picked
  again (up to three times). The build reads the view back from the saved job and says so.
- A top-level `custom_view: {range: "B20:I27", name, show_image, show_graphics, show_by_default}` sets a view on any
  block (a hand-made table, a job built before), also with `start_from: "open"`, `save_as` and no cells (a save only).
  The block must be on the screen of the sheet.

### The application (for the report)

`application` describes the customer's application for the job and application report (PDF): `title`, `subtitle`,
`prepared_for`, `prepared_by`, `goal`, `summary`, `assessment` (`feasible`, `feasible_with_conditions`,
`not_feasible`, `in_progress`), `findings` (`[{title, text}]`, three is ideal), `requirements`
(`{"Product and part": [["Part", "PP caps"], ...], "Operation and integration": [["Line speed", "600 ppm"], ...]}`),
`proposed_system` (`camera`, `lens`, `light`, `filter`, `working_distance_mm`, `fov_mm`, `mounting`, `io`,
`communication`), `lighting_notes`, `mounting_notes`, `limits` and `next_steps`. Give it to `import_to_vision_suite`
or later to `document_job`. Use `optics_calculator` and `camera_reference` for the proposed system and ask the user
for customer facts instead of guessing them. `key_results` (`["Result_PickZ", "Result_Angle"]`) names the results the
statistics card summarises (default: the job's `Result_*` cells in sheet order, six at most) and `images_per_page`
(1, 2 or 4) sets how many pictures a results page shows (default 2; 4 for a set of more than 30 images).

The report reads like a deck: the figures (`[{image, title, caption, section, crop, overlays}]`: the job's own measured
marks drawn on full-resolution test images, `section: "Test results"`, a caption saying what the job found and picked),
the held-back test images as Vision Suite showed them (then the training images worth a look: changed on review,
against their label, #ERR, over the time limit; every image when there is no test set), then ONE *Overall test results*
page: a tile per image set, the time, and the cards - up to three `results` cards (`[{eyebrow, title, text}]`: what the
test set was, how the job did against the labels, re-runs and limits), a statistics card per set and where the time
goes. After the results: *How the job works*, the job's steps in plain English (`how_it_works`: `["PatMax finds every
part.", {"title": "NO GLUE", "text": "Under 8 % glue in the band."}]`, short, in the order the job runs them; default:
the sheet's `How it works:` note, one sentence a step, else the numbered STEP sections), maintenance and next steps, and
the appendix (the settings) always last. Working tables and helper ("engine room") sections stay out. The report has
no spreadsheet pictures, named-output or function lists: the `.jobx` is the sheet. Every page is laid out to fill it
(cards packed into columns, pictures as large as the page allows, text sized to the space), and a page that runs on is
titled by what it holds, never "(continued)".

The picture pages show each image with a line on what the job found: the job's own details line when it is a
recorded `Result_*Details` (or `...Text`, `...Message`) cell, else its key results with their labels and units.
`document_job descriptions={"Image_0016": "PICK UP, left plane, 5 on the top layer"}` words it per image instead.
`document_job reviewed={"Image_0016": "NG: wrong pick - the taller part was not found"}` records a person's verdict after
looking at the result (OK or NG first, as the job's own OK/NG means it): the report counts it instead of the job's
Result_Pass (cover, the image's page, statistics) and shows the job's own result beside it, and the application plan
counts a held-back test image whose verdict differs from the job's as decided wrong. Both are kept in `runs.json`
while the image runs on the same design.

### Tables (one row per part)

| Field | Meaning |
|---|---|
| `name` | Table name, used in `{c:Table/Head}` references. |
| `title` | Section title. Tables are numbered steps unless `"step": false`, e.g. for a helper "engine room". |
| `rows` | Number of data rows. The sheet ends at row 399. |
| `columns` | Each column has `head`, `formula` or `text`, and optionally `enable`, `decimals` and `style`. |
| `timed` / `timed_column` | Adds a SPEED line for the table: the time until every row of `timed_column` is computed. |

A column's **`enable`** is `true`, `false`, one reference such as `"{c:Found?}"`, or an expression such as
`"{c:LeftPlane/Found?}&&{c:RightPlane/Found?}"`. For an expression the layout adds a helper column right of the table
(heading `Enable <column>`, small grey cells, one per row) and enables each row from its own helper cell, so the table
needs one free column to its right (the sheet ends at column Z).

### References in formulas

Write names in braces and the connector fills in the address:

| You write | Becomes | Where |
|---|---|---|
| `{FailBelowPct}` or `{Setting_FailBelowPct}` | `$I$5` | anywhere |
| `{PartsFound}` or `{Result_PartsFound}` | `$T$6` | anywhere |
| `{FindParts}` (a named step row) | `$D$21` | anywhere |
| `{Speed_TotalMs}` | `$T$5` | anywhere |
| `{Output_DiscreteWord}` (any `Output_*` cell) | `$D$27` | anywhere |
| `{i}` / `{n}` / `{r}` | row index from 0 / from 1 / sheet row number | tables |
| `{c:Head}` | this row's cell in column *Head*, e.g. `D29` | tables |
| `{c:Other/Head}` | the same row index in another table | tables |
| `{first:Head}` / `{last:Head}` | first / last cell of a column, e.g. `Sum({first:FAIL?}:{last:FAIL?})` | anywhere |
| `{cell:Table/Head/N}` | row *N* (from 0) of a table column, e.g. `{cell:Bottom/Fit X/3}` becomes `$H$161` | anywhere |

The same references work in hand-placed `cells`, `then` steps and `verify` (e.g. `"trained_cell": "{Model_Trained}"`).

**Never write a table's sheet address by hand.** Settings, results, steps, the SPEED panel (every `"timed": true` adds
a line) and the outputs all push the tables down, so a `$H$161` in a formula points at the wrong row after the next
change. `{cell:Table/Head/N}` is worked out when the layout is placed: use it for formulas that read fixed rows of a
table, such as a fit through rows 0-7 (`LineFromNPoints($A$0,{cell:Fits/Fit X/0},{cell:Fits/Fit Y/0},...,1)`) or a
check of every row against row 3. The table name can be left out when only one table has the column
(`{cell:Fit X/0}`). Inside a table, `{c:Other/Head}` reads the same row of another table and `{cell:Other/Head/{i}}`
is the same cell as an absolute address.

### Styles

A row or column may name a style instead of raw CSS: `title`, `section`, `label`, `tool`, `note`, `unit`, `big`,
`machine` (small grey working cells), `value`, `edit`, `bold`, `grey`, `number`, `text`. Raw CSS starting with `.cell`
is used as is.

## In an application plan

With an application plan (`job_plan`; how the graphs work: `read_guide application-graphs`), the plan writes a
starter design to `Claude-Designs/<Job>.design.json` and checks every run against the image labels. Designs in a plan
follow these conventions.

**Labels.** Every image in `images.json` has a class, set with `image_sets` (`labels` on create or move, or the action
`label`; numbers and ranges from the contact sheet work, e.g. `{"forward": ["1-12"], "none": ["13"]}`):

| Application | Classes |
|---|---|
| Orientation | `forward`, `backward`, `none` (no part, or a part the job must not decide) |
| Presence and most rule-based checks | `good`, `bad`, and `none` for an empty station |
| Edge AI | the tool's class names |

`ok`, `ng`, `fwd`, `bwd` and `empty` are stored as `good`, `bad`, `forward`, `backward` and `none`. The connector
proposes labels from file and folder names; they count once the user has confirmed them and Claude has passed them.

**Images left out.** `image_sets create` leaves out images that are not like the camera images (another size or colour
than most of them, such as phone photos, or a file that is no image) and names them; `include=[...]` keeps one,
`exclude=[...]` (on create or move) leaves out others. `images.json` lists them under `excluded`, so images added to
the folder later (recorded on the camera) are the only ones named as new, by `image_sets show` and `workspace_setup`,
until `move train=[...]` / `test=[...]` adds them by file name.

**Results the plan reads.** The checks read only `Result_*` and `Speed_*` cells:

| Result | Meaning |
|---|---|
| `Result_Pass` | The job's decision (`"pass": true`): 1 PASS, 0 FAIL. Without a `map`, a run is checked as good = 1, bad = 0. |
| `Result_Code` | The class the job decided, when there is one, e.g. 0 no decision, 1 forward, 2 backward. The type's `labels_match` check maps each label to its code. |
| `Result_Margin` (or `Result_Margin_<check>`) | The signed distance from the decision line, in the check's own units: positive = clearly decided, negative = undecided. The check multiplies it by the sign of the image's label (orientation: forward and backward +1, none -1), so a clear NO DECISION on an image labelled `none` counts as robust. Where several conditions must all hold, the margin is the lowest of them, and only its sign compares across units. |
| other `Result_*` | Measured values for the calibration run, e.g. `Result_FwdScore` or `Result_LowestDimPct`: it proposes thresholds from the gap between the classes. |
| `Speed_TotalMs` | Checked against the time budget: project memory `processing_budget_ms`, else the type's default (emulator time). |

The orientation margin, for example, is
`Max({FwdRaw}-Max({MinScore},{BackRaw}+{WinBy}),{BackRaw}-Max({MinScore},{FwdRaw}+{WinBy}))`: how far the winner is
past both its minimum score and the other score plus the required lead.

**Region sizes as fractions of the image.** In a graph's fragment a region's `x`, `y`, `w` and `h` may be
`{"img": "w", "f": 0.30}` (30 % of the image width; `"h"` for the height). The plan turns them into pixels from the
image size in `images.json` (or the camera's sensor) when it writes the starter design, so a design file always holds
pixels: the layout template itself takes numbers only. Move the regions to the measured positions before the dry run.

## Checks before saving (`verify`)

| Check | Meaning |
|---|---|
| `trained_cell` | Must be 1, i.e. the pattern trained. |
| `max_errors` | How many cells may show #ERR on the training image (usually 0). Communications cells (discrete lines, PLC, FTP, TCP, serial) and the cells that only depend on them are not counted: they have no partner on the PC. |
| `expect` | `{ "Result_PartsFound": [10, 12], "Model_Trained": 1 }`: named values (or addresses) and their allowed range. |
| ring parts | `x_cells`, `y_cells`, `ring_radius`, `region`, `band`, `max_offset`, `min_precision`, `min_recall`: compares the found positions with rings found independently in the same image. |

The check runs on the job as Vision Suite saved it: the build's one save, so the job runs and the filmstrip goes back
to its first frame only once. If a check fails, the job file is put back exactly as it was (or not created), the failed
build is kept as `Claude-Runs/<Job>__check.jobx` to look at, and Vision Suite is reset to a clean job. With
`save: false` the job is saved only as that check copy.

### Firmware, the Job Pass/Fail cell and framework jobs

- **Firmware: target 26.2 or newer.** The SPEED panel uses the job timer (`SetJobTimeOut`, `GetJobTimeOutElapsed`,
  `GetJobTimedOut`, added in 26.1.0), and the Edge AI tools are `EdgeAIClassify`, `EdgeAISegment`,
  `EdgeAIAnomalyDetect` and `EdgeAIRead`. Older firmware is not a target. 62 of the user's 85 jobs run 24.4-25.3, so
  reading them you meet the pre-26.1 legacy: `ViDiELClassify` / `ViDiELSegment` / `ViDiELRead` (same arguments) and
  timing with `GetTime(<tool cell>)` and `GetAllTime(A0)`. New designs use the 26.2 names.
- **Job Pass/Fail cell.** The build sets it in Sensor > Job Status Settings before its one save: the pass result
  (`Result_Pass`), failing on #ERR, < 0 and = 0 (condition 11, as in the user's jobs), or what `job_status` says. A job
  that has one keeps it, so an edit never moves the user's choice. It takes about 3 s, needs no mouse or keys, and if
  Vision Suite does not take it the build goes on and the result names the step by hand. To set it on an open job
  without a build: `start_from: "open"`, `save_as`, no cells, `job_status: {"cell": "T4"}`. Without it, the Job Pass
  bit, the result queue and the HMI pass/fail do not follow the result. Set it again after inserting rows above it: in
  19 of the user's jobs it watches an empty cell after the pass cell moved down.
- **Jobs with the Cognex framework in columns S..Z.** These jobs have cells named `Job.Pass` / `Inputs.Line1` and
  `'End` markers in column Z (30 of the user's 85 jobs). The RESULT and SPEED panels use columns L..X and the title
  bands run to X, so a layout built on such a job as `base_job` would overwrite the framework. Use
  `"start_from": "open"` with hand-placed `cells` outside S..Z, or build from blank. The outputs step keeps to
  columns B..R.

## Small changes to an existing job

With `"start_from": "open"`, `"base_job": "<the job open in Vision Suite>"` and only the cells to change, the cells are
pasted in blocks and the job is saved over itself (`overwrite: true`). Listed cells up to three columns and two rows
apart share one rectangle, and the job's own cells between them go into the paste as they are, so each rectangle is one
paste (about 3 s) instead of one paste per cell. A cell holding trained data, a control the user sets (a box, a list,
a region: its value in the open job may be newer than in the file), A0 or a cell only a `then` step sets is never
inside a rectangle unless it is listed (the rectangle is cut around it). With `range`, that block is pasted as given: listed cells
written, the rest of it cleared. Nothing is replaced, so no backup is needed:
unsaved work in the open job is saved with the change. Vision Suite ignores a Save As onto the open job's own file, so
on the emulator the toolbar's Save Job rewrites it in place (one save) when the connector opened or saved the open job
from that file; otherwise the save goes through `Claude-Runs/<Job>__check.jobx` (two Save As). For a series of edits
pass `save: false` and save once at the end. The change is merged into the saved design, so the design always rebuilds the job as it is now.

**Cells that hold trained or labelled data are never pasted over.** A PatMax pattern, a latched image and an Edge AI
tool's samples, labels and model live in the cell's state, which a paste cannot carry. A design that changes, clears
(inside `range`) or re-pastes such a cell of the job it is pasted onto (`start_from: "open"` or `base_job`) is refused
before Vision Suite is touched, also in a dry run, with what the cell holds, for example *"A10 holds an Edge AI
classifier with 46 samples (36 labelled: NG 20, OK 16; 10 unlabelled) and its trained model"*. The one exception is a
training cell the design puts back (`Train...` or `LatchImage`): it retrains, which replaces its old pattern. Edge AI,
ViDi EL and OneVision cells have no such exception: change them in Vision Suite's property sheet (the region on the
General tab, samples and labels on the Train tab), or put a new tool in an empty cell. Settings around them, such as
the Collect Samples checkbox, can still be patched. A build from a blank job has no such data and is not affected.

**Test runs keep unsaved work.** A run (`vision_suite_run_images`) leaves the open job as it is: it reads the job's CSV
log or its result cells and saves nothing. Only `read: "copy"` saves a copy per image and re-opens the job file at the end. Before the first
image it saves the open job to `Claude-Runs/<Job>__check.jobx` and compares it with the job file: formulas, names and
the state that is work (control values, regions, tool settings, trained patterns, Edge AI samples and labels), not the
last output some functions keep in their state (FormatString text, counters, statistics, the time). If they differ and
the open job is that file, inside the job folder or the project folder, the job file is copied to `Claude-Backups` and
the open job is saved over it first; the result says so. For a job elsewhere, another job open, or a job file the run
only found by its name (no `job_file`), the open job's copy goes to `Claude-Backups` and the run stops until the job is
saved in Vision Suite.
