# In-Sight spreadsheet primer

What Claude (and you) need to know to build In-Sight spreadsheet jobs that Vision Suite accepts the first time.
Everything here was found by building real jobs on In-Sight 26.2 with Vision Suite 3.1.

## The sheet

- Cells run from **A0 to Z399** (26 columns, 400 rows). **A0 is `AcquireImage()`**, the image. It is never replaced.
- Formulas are written without `=`. Text cells are plain labels (the connector's `text` field).
- `$A$0` is an absolute reference and `B29:B208` is a range. `Choose(i, a, b, c)` counts from **0**.
- Operators that work: `+ - * /`, `< > <= >=`, `==`, `&&`, `||`.
- Vision tools return structures, for example a set of found patterns. Other functions read them:
  `GetNFound(D23)`, `GetX(D23, i)`, `GetY(D23, i)`, `GetTrained(D21)`.
- `ErrFree(x)` turns an error into 0 and `CountError(a, b)` counts the cells that hold an error. Use them so one missing
  part doesn't break a whole column.

## Cell names

Name every cell that matters, so a PLC, HMI or report can read it by name.

- Use only letters, digits and `_`. Don't start with a digit or use a dot (`Job.Pass` is rejected).
- Names are 1 to 127 characters and must not look like a cell address (`AB12`).
- Names must be unique on the sheet, ignoring upper and lower case.
- Conventions used by the connector:

| Prefix | Use |
|---|---|
| `Setting_*` | values the operator may change |
| `Result_*` | what the job reports (`Result_Pass` = 1 for PASS) |
| `Speed_*` | timing in ms, with `Speed_TotalMs` as the total inspection time |
| `Model_*` | trained-model flags |

## Rules Vision Suite enforces

Breaking one of these makes Vision Suite reject the paste with **`WebException: NotFound`**. That message means a cell
was rejected; it never means the paste was too big.

1. **Cell names** follow the rules above.
2. **`GetJobTimeOutElapsed` and `GetJobTimeOutRemaining`** must be the *entire* formula of their cell. No arithmetic
   around them, and only single cells or comma lists as arguments, no ranges. To time a block of rows, add a helper cell
   such as `Sum(ErrFree(O29:O208))` and pass that one cell.
3. **`CountError`** over a multi-column range of empty cells was rejected. List the cells instead.
4. **Text from `If` or `Choose`** must sit in its own cell before it is passed to a text argument, such as the text of
   `PlotString` or a `PlotCircle` label.
5. **No circular references.**

Two more things to know:

- **Timer cells read 0 while editing Offline.** They get their values when the job runs on an image (Open Image or a
  trigger).
- **Trained models cannot be copied.** Cells that hold trained data, such as `TrainPatMaxRedLine` after training, cannot
  be pasted from another job. Train inside the new job: a Train setting is 1 while building, then 0 (`after_build: 0`
  in the layout template).

## How pasting works

The connector puts the cells on the clipboard in Vision Suite's own format and clicks **Paste**. Vision Suite then
checks, applies and signs the job exactly as for a manual paste.

- **One paste is enough.** A whole job is fine in a single paste (6,000 cells / 900 KB has been tested).
- **The connector waits for Vision Suite.** Paste is disabled while Vision Suite is busy or no cell is selected.
- **A rejected paste can be half-applied.** The connector then resets Vision Suite to a clean job and saves nothing.
- **The open job is always backed up first**, to `Claude-Backups` next to the job.

## Regions, fixtures and patterns

- **Region.** A region is `X, Y, Width, Height` in image pixels. `GetX` is horizontal and `GetY` vertical.
- **Fixture.** A fixture moves a region onto a found part: `X, Y, Theta`. The demo uses `ExtractHistogram($A$0, X, Y,
  angle, 70, -30, 50, 60, 0, 0, 0, show)`: a 50 x 60 box 70 px out from the part centre, turned to `angle`.
- **Ring model.** `Annulus($A$0, 0, 0, 0, X, Y, inner, outer, 0)` is a ring-shaped region. Pass it as the external
  region of `TrainPatMaxRedLine` to train a ring-shaped model.
- **Training.** `TrainPatMaxRedLine(..., Train Event, ...)` trains whenever its Train Event cell is non-zero. The
  connector builds the job with the Train setting at 1, lets it train on the training image, then sets it to 0.
- **Copy the argument order.** For `FindPatMaxRedLine` and other long tools, copy the argument order from a working job
  (`search_jobs`) and confirm each argument with `lookup_function`.
- **Speed.** The pattern search dominates the inspection time, often 99% of it. Keep the search region tight and the
  number to find realistic.

## Graphics on the image

- `PlotString(Image, Text, X, Y, Color, FontSize, Font, Show)` draws text.
  - **Font sizes are screen points**, so text keeps its size when the image is zoomed out. Use **24** for PASS/FAIL and
    **12** for a details line.
  - Put result text **inside the image at the top-left**: X, Y = 40, 40. If the user's Vision Suite shows the image
    rotated 180°, the top-left of the screen is image point (width − 40, height − 40). The layout template handles this
    with the *Image shown rotated 180 deg* setting.
- `PlotCircle(Image, X, Y, Radius, Label, Color, Show)` and `PlotLine(Image, X1, Y1, X2, Y2, Label, Color, ...)` draw
  shapes.
- Colours:

| Colour | Value | Meaning |
|---|---|---|
| green | `0x32CD32` | PASS |
| red | `0xFF0000` | FAIL |
| orange | `0xFFA500` | warning |
| grey | `0x9A9A9A` | not judged |
| yellow | `0xFFCC00` | zones |

## Speed: always measure and report it

- `SetJobTimeOut($A$0, Setting_TimeLimitMs)` sets the time limit. `GetJobTimedOut($A$0)` is 1 if it was exceeded.
- `Speed_TotalMs = GetJobTimeOutElapsed(<every result cell>)` is the total inspection time.
- Per step, `GetJobTimeOutElapsed(<the step's last cell>)` gives a finish time. Subtract consecutive finish times to get
  each step's duration. The layout template builds all of this from `"timed": true`.
- `vision_suite_run_images` reports the total time per image, and the job report lists the slowest time, the average
  and where the time goes.

## Formatting

Cell styles are CSS:

```css
.cell {color:rgba(30,30,30,1.0); background-color:rgba(255,204,0,1.0); text-align: center; number-format: "0."; font: bold "Arial" 9pt ; }
```

- `number-format` is `"0."` for whole numbers, `"0.0"` or `"0.00"` for decimals.
- Text runs on into empty neighbours or style-only neighbours, the coloured "band" cells. Long labels are fine.
- The layout template applies the Cognex palette (charcoal, yellow, light grey) consistently. Prefer it over
  hand-styling.

## Signing

In-Sight verifies a signature inside every `.jobx`. Only Cognex software can sign, so **only Vision Suite writes job
files**: the connector pastes and Vision Suite saves. A `.jobx` changed by any other program fails to open
("Error opening job"). The connector never edits, forges or re-signs job files.
