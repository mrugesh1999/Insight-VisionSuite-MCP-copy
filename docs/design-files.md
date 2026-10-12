# Design files and the layout template

A **design** is everything needed to build a job: the layout of the sheet, the Cognex tools, the training image, the
checks and the report text. Claude writes it as JSON. `import_to_vision_suite` builds it in Vision Suite, and the
connector keeps a copy next to the job:

```
<project folder>/
  Claude-Designs/<Job>.design.json         the design (reuse it, change it, rebuild from it)
  Claude-Docs/<Job>/<Job>.html             the job report, refreshed after every build and test run
  Claude-Docs/<Job>/<Job>-package.zip      report + sheet picture + design + screenshots + the signed .jobx
  Claude-Runs/                             one saved copy per test image (where the results are read from)
  Claude-Backups/                          the job that was open in Vision Suite before each build
```

To rebuild a job, or start a new job from an old one, ask Claude, for example: *"Build
Claude-Designs/Cap-Check.design.json again with FAIL at 35 %."* Claude passes the file as `spec_file`; any field you
pass alongside it overrides the file.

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
STEP n+1 ... tables: one row per found part, column headers, zebra rows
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

`name`, `label`, `min`, `max`, `value`, `unit` (optional) and `decimals` (optional). Whole numbers become `EditInt`;
`decimals` or a non-whole value makes an `EditFloat`. Each setting is named `Setting_<name>`. With `after_build: 0`,
the setting is 1 while the job is built (e.g. train now) and set to 0 afterwards.

Two settings are added for you:

- **Time limit for the vision tools** (`Setting_TimeLimitMs`, unless `"speed": false`).
- **Image shown rotated 180 deg in Vision Suite?** (`Setting_DisplayRotated`, when `banner.rotated_setting` is true).
  It moves the result text so it stays at the top-left of the screen.

### Results

`name`, `label`, `formula`, `unit`, `decimals` and `big`. Each result is named `Result_<name>`.

- The result with **`"pass": true`** comes first. It also gets a PASS/FAIL text cell next to it, which colours the
  result text on the image.
- **TOTAL INSPECTION TIME** (`Speed_TotalMs`) is always added. It is the time from image to the last result.

### Steps

Each step has a `title` and `rows`. Each row has `label`, `formula` (or `formulas` for several cells side by side),
`name`, `note`, `enable` and `timed`. A row with **`"timed": true`** gets its own line in the SPEED panel
(`Speed_<label>Ms`), so you can see what costs time.

### Tables (one row per part)

| Field | Meaning |
|---|---|
| `name` | Table name, used in `{c:Table/Head}` references. |
| `title` | Section title. Tables are numbered steps unless `"step": false`, e.g. for a helper "engine room". |
| `rows` | Number of data rows. The sheet ends at row 399. |
| `columns` | Each column has `head`, `formula` or `text`, and optionally `enable`, `decimals` and `style`. |
| `timed` / `timed_column` | Adds a SPEED line for the table: the time until every row of `timed_column` is computed. |

### References in formulas

Write names in braces and the connector fills in the address:

| You write | Becomes | Where |
|---|---|---|
| `{FailBelowPct}` or `{Setting_FailBelowPct}` | `$I$5` | anywhere |
| `{PartsFound}` or `{Result_PartsFound}` | `$T$6` | anywhere |
| `{FindParts}` (a named step row) | `$D$21` | anywhere |
| `{Speed_TotalMs}` | `$T$5` | anywhere |
| `{i}` / `{n}` / `{r}` | row index from 0 / from 1 / sheet row number | tables |
| `{c:Head}` | this row's cell in column *Head*, e.g. `D29` | tables |
| `{c:Other/Head}` | the same row index in another table | tables |
| `{first:Head}` / `{last:Head}` | first / last cell of a column, e.g. `Sum({first:FAIL?}:{last:FAIL?})` | anywhere |

The same references work in hand-placed `cells`, `then` steps and `verify` (e.g. `"trained_cell": "{Model_Trained}"`).

### Styles

A row or column may name a style instead of raw CSS: `title`, `section`, `label`, `tool`, `note`, `unit`, `big`,
`machine` (small grey working cells), `value`, `edit`, `bold`, `grey`, `number`, `text`. Raw CSS starting with `.cell`
is used as is.

## Checks before saving (`verify`)

| Check | Meaning |
|---|---|
| `trained_cell` | Must be 1, i.e. the pattern trained. |
| `max_errors` | How many cells may show #ERR on the training image (usually 0). |
| `expect` | `{ "Result_PartsFound": [10, 12], "Model_Trained": 1 }`: named values (or addresses) and their allowed range. |
| ring parts | `x_cells`, `y_cells`, `ring_radius`, `region`, `band`, `max_offset`, `min_precision`, `min_recall`: compares the found positions with rings found independently in the same image. |

The check runs on a copy saved to `Claude-Runs/<Job>__check.jobx`. If it fails, Vision Suite is reset to a clean job
and nothing is saved.

## Small changes to an existing job

With `"start_from": "open"`, `"base_job": "<the job open in Vision Suite>"` and only the cells to change, the cells are
pasted one by one and the job is saved over itself (`overwrite: true`, after a backup). The change is merged into the
saved design, so the design always rebuilds the job as it is now.
