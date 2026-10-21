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
- `ErrFree(cell)` turns an error in that cell or range into an empty value (0 in arithmetic) and `CountError(a, b)`
  counts the cells that hold an error. Use them so one missing part doesn't break a whole column. `ErrFree` takes a
  cell, never a formula: put `GetScore(D23,0)` in its own cell and use `ErrFree(<that cell>)`.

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
was rejected; it never means the paste was too big. A blank build then finds the cell by pasting halves of the block
into a blank job and names it in the error.

1. **Cell names** follow the rules above.
2. **`GetJobTimeOutElapsed` and `GetJobTimeOutRemaining`** must be the *entire* formula of their cell. No arithmetic
   around them, and only single cells or comma lists as arguments, no ranges. To time a block of rows, add a helper cell
   such as `Sum(ErrFree(O29:O208))` and pass that one cell.
3. **`CountError`** over a multi-column range of **empty** cells was rejected by the paste. Ranges over filled cells
   work in saved jobs: the Vision Suite Distance tool block uses `counterror($B$42:$D$42)==0` over its filled min, value
   and max cells. If the range may still be empty when pasted, list the cells instead.
4. **Text from `If` or `Choose`** must sit in its own cell before it is passed to a text argument, such as the text of
   `PlotString` or a `PlotCircle` label.
5. **No circular references.**
6. **`ErrFree` takes one cell or cell range** (help: `ErrFree(Cell or Cell Range)`). `ErrFree(GetScore(D24,0))` is
   rejected by the paste (found while building a cap orientation job, 2026-10-13); every one of the 20,000+ calls in the
   user's jobs passes a cell, a range or a cell name. The validator flags it before pasting.
7. **A `Get...()` function reads its first argument from a cell.** `GetClock(Now($A$0),"%Y%m%d")` is rejected by the
   paste (2026-10-13): put `Now($A$0)` in its own cell and use `GetClock(<that cell>,"%Y%m%d")`, as all 123 GetClock
   calls in the user's jobs do. None of their 11,350 `Get...` calls nests a function there. The validator flags it.
8. **Keep each formula under 1,000 characters.** A 1,683-character formula (ten `Abs`/`ErrFree` terms in one table
   cell) was rejected by the paste on its own, while shorter forms of the same check pasted (2026-10-20); the help
   gives no limit. Compute parts in helper cells (one column per term) and combine those. The validator warns above
   1,000 characters and stops at 1,683, and a refused long cell is named with its length.

Two more things to know:

- **Timer cells read 0 while editing Offline.** They get their values when the job runs on an image (Open Image or a
  trigger).
- **A filmstrip frame runs the job only through the Record/Playback buttons** (First, Previous, Next, Last, Play), as a
  person uses them. Selecting a thumbnail through UI Automation only highlights it, and the highlight does not follow
  the buttons. The connector presses the buttons and counts the frames.
- **WriteData writes Offline too, and appends the text exactly as given**: end the line with `\r\n` in a `Stringf`
  (FormatString is not documented to turn `\r\n` into a line break). On the emulator the camera's storage is a
  folder on the PC (`%LOCALAPPDATA%\Cognex\In-Sight Emulator`).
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
- Colours. Jobs write them as hex or decimal; both mean the same colour:

| Colour | Hex | Decimal | Where it is used |
|---|---|---|---|
| green | `0x32CD32` | `3329330` | PASS text, pass outlines, pass border (the user's jobs write it as 3329330 in 54 of 124 plot calls) |
| lime | `0x00FF00` | `65280` | Status / MultiStatus positive LED, framework input LEDs |
| red | `0xFF0000` (also `0x00FF0000`) | `16711680` | FAIL text, fail outlines, framework border, Status zero LED |
| yellow | `0xFFFF00` | `16776960` | Status negative LED, warnings, one job's fail border |
| grey | `0x808080` | `8421504` | framework I/O LED, line off |
| orange red | `0xFF4500` | `16729344` | fail border and regions (one job) |
| lawn green | `0x7CFC00` | `8190976` | "training in progress" message (one job) |
| orange | `0xFFA500` | `16753920` | warning (template) |
| grey | `0x9A9A9A` | `10132122` | not judged (template) |
| amber | `0xFFCC00` | `16763904` | zones (template) |

- `Status(Value, Label+, Label0, Label-, Color+, Color0, Color-)`: for a 0/1 pass cell, Color+ shows pass and Color0
  shows fail. The negative label only appears for values < 0.
- The user's own jobs show PASS/FAIL as two gated cells in 32-36 pt, rather than one `If` text cell:
  `[enabled-if pass] PlotString($A$0,"PASS",200,300,3329330,36,0,1)` and
  `[enabled-if NOT(pass)] PlotString($A$0,"FAIL",200,300,0xFF0000,36,0,1)`.

## Speed: always measure and report it

- `SetJobTimeOut($A$0, Setting_TimeLimitMs)` sets the time limit. `GetJobTimedOut($A$0)` is 1 if it was exceeded.
- `Speed_TotalMs = GetJobTimeOutElapsed(<every result cell>)` is the total inspection time.
- Per step, `GetJobTimeOutElapsed(<the step's last cell>)` gives a finish time. Subtract consecutive finish times to get
  each step's duration. The layout template builds all of this from `"timed": true`.
- `vision_suite_run_images` reports the total time per image, and the job report lists the slowest time, the average
  and where the time goes.
- **Firmware.** New jobs target firmware 26.2 or newer. `SetJobTimeOut`, `GetJobTimeOutElapsed`,
  `GetJobTimeOutRemaining` and `GetJobTimedOut` exist from 26.1.0, so the 26.2 target has them. Legacy jobs saved on
  24.x-25.x time their steps with `GetTime(cell1, cell2, ...)`, which returns the sum of their execution times (the
  snippets also pass ranges, e.g. `GetTime(A3:H11,A12:F12)`), and the whole job with `GetAllTime(A0)` in a cell of its
  own. Keep that style when editing such a job. The tool's own Timeout argument (FindPatMaxRedLine: 0-30000 ms,
  default 5000) is the time limit there.
- **Edge AI time** depends on the camera hardware. Time each Edge AI step on the target camera and report what it adds;
  keep the rule-based version when it meets the cycle time and the accuracy.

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
