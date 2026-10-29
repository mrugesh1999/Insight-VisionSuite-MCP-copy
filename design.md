# In-Sight Vision Suite MCP: design system

Version 1.2, 15 October 2026. Applies to the one in-chat panel and live dashboard (`ui/quick-start.html`, also the
side-pane dashboard), the job and application report (HTML and PDF, `src/JobDocument.cs`), the extension icon and
the README screenshots. It does not govern the imported In-Sight spreadsheet (its cells, colours and formulas are set
by `JobLayout`).

## 1. Source

The visual language is the **Cognex Design System** (Helpful Resources / AI Tools / Cognex Design System 2), which
reconstructs the brand from Cognex's own customer decks and product UI, and the Cognex feasibility deck format the
application engineers use (black cover, Arial Black titles over a yellow rule, finding cards, black callouts, a yellow
footer band with the wordmark). Precedence: the user's words, then that system, then this file.

## 2. Principles

- **Two colours do the work: Cognex yellow and black.** Everything else is grey. Colour that is not yellow, black or
  grey is data: green passed, red failed.
- **Square.** Panels, cards, bands and image frames have no rounding; controls get 2 px, inputs 4 px.
- **One obvious next action** per screen, in yellow. Secondary actions are outlined or plain.
- **Evidence first.** Real images, real numbers, the source of each number. Missing data reads "Not reported".
- **Static layouts.** No collapsing sections in the panels; a page changes only when its step changes. Panels report
  their exact content height, so nothing leaves empty space in the chat.

## 3. Tokens (`ui/assets/design-tokens.css`)

| Token | Light | Dark | Use |
|---|---|---|---|
| `--yellow` | `#FFF200` | `#FFF200` | primary action, rules, active step, brand |
| `--black` | `#000000` | `#000000` | product bar, callouts, cover |
| `--bg` / `--surface` | `#FFFFFF` / `#F2F2F2` | `#121212` / `#1C1C1C` | page, step strip, quiet fills |
| `--ink` / `--muted` | `#1A1A1A` / `#5F6266` | `#F2F2F2` / `#B4B6B9` | text |
| `--line` / `--line-strong` | `#D9D9D9` / `#BFBFBF` | `#333333` / `#4A4A4A` | rules, borders |
| `--ok-chip` / `--fail-chip` | `#2F8A39` / `#D2232A` | same | OK / NG chips (white text) |
| `--focus` | `#0072A8` | `#00AEEF` | keyboard focus (Cognex ROI cyan in dark) |

Type: **Arial Black** for titles (display), **Arial** for text, **Consolas / Roboto Mono** for values, paths and model
codes. All are system fonts: nothing is downloaded. Labels and buttons are uppercase with +0.04 to +0.12 em tracking;
prose is sentence case. Titles sit on a 4-5 px yellow rule (48-84 px wide).

## 4. Components

| Component | Spec |
|---|---|
| Product bar | Black, 44 px; yellow COGNEX wordmark (inline SVG, `currentColor`), a grey divider, the product name in caps, status chip and Expand on the right |
| Step strip | Cognex StepNav: square chips with a numbered badge; current step yellow with a black badge; finished steps get a green badge and can be clicked |
| Primary button | Yellow fill, black bold caps, 2 px radius, 36 px high |
| Status row | 16 px square mark (green check, red cross, yellow exclamation, outlined to-do), bold label, muted detail, mono value |
| Chip | Square, 10.5 px bold caps: OK green, NG red, brand yellow, dark (black with yellow text) |
| Activity callout | Black block with a yellow caps label: Claude's current operation (spinner, step, seconds), run chips, a short timeline |
| Progress | A thin yellow scan line moving linearly; no bounce, no invented percentages |
| Folder browser | Bordered list with a crumb bar (up, starting places, path), folder rows with job and image counts, "Use this folder" |
| Footer rule | 4 px yellow at the bottom of every panel |

## 5. The Quick Start panel

Four steps, one per page: **1 Check PC** (installed software and firmware, what is running, the Edge AI USB licence
key), **2 Choose** (camera with sensor size and image-size matches, project folder in the panel's own browser with
recent projects as one-click suggestions, new or existing job, test images), **3 Prepare** (one button starts or
reuses Vision Suite, starts or switches the emulator, connects the editor, opens the job, loads an image), **4 Ready**
(recap and live activity). It always opens at step 1 and never preselects last time's project or camera. It polls the
connector's session state, so it moves to Ready by itself when Claude starts working, and an older panel shrinks to one
line when a newer one opens.

## 6. The live dashboard

One surface for the whole session (the in-chat panel after Quick Start, and the same page in the browser pane); no
panel opens per step. Left: Claude's steps (drawn checks, the running row's travelling underline, a red square for a
stopped step). Right: the picture pane, the picture of the selected step on a black frame with Claude's note under it
in body text; it follows the newest picture until the user picks an earlier step (Latest goes back). Above it, once
the report exists, the black deliverables card. The setup is a chip in the top-right corner (camera model and an
"i"), with camera, project, job and images in a popover on hover or tap. **Stop** is a red-outlined button beside the
running step's clock; after a stop the strip turns into a grey card with a red rule and square ("Stopped: <step>",
the time, whether Vision Suite is free), and the header badge turns red (Stopped). In the side pane the page fills the
pane and the picture stays in view while the stream scrolls.

## 7. The job and application report

16:9 pages (13.333 x 7.5 in), printed to PDF next to the job: cover (black, yellow eyebrow and subtitle, facts row,
wordmark, yellow strip), Assessment (verdict chip, summary, three findings), System overview and requirements (two
tables, black "Proposed system" callout), Camera, optics and lighting (sensor, lens, working distance, field of view,
mm per pixel), the figures (the job's measured marks drawn on full-resolution images, a caption each), the test images
in Vision Suite (every held-back test image large with the job's own graphics, two per page, four for more than 30: its
number, OK/NG chip, a Reviewed chip and the reviewed verdict, file name, time and a line on what the job found; then the
training images worth a look; every image when there is no test set), ONE Overall test results page (a tile per image
set with OK/NG after review, the time; then the cards: Claude's reading of the results, one statistics card per set with
min / mean / max of the key results and the inspection time and the flagged images, and where the time goes; never a
table per image), How the job works (the steps in plain English, a yellow number each, down two or three columns; no
working tables or helper sections), Maintenance and next steps (the groups flowing down two or three columns), and the
Appendix (settings) always last. No spreadsheet pictures, named-output or function lists: the .jobx is the sheet.
Every page is laid out to fill it and no page runs under its footer: the page script packs cards into the columns that
hold the most, picks the arrangement that shows pictures largest (a lone picture gets its caption beside it), picks the
text columns, and sizes each page's content (text pages grow up to 1.25, anything too tall shrinks). A page that runs
on is titled by what it holds ("Test images #3–#4", "Image set statistics · Inspection time", "Appendix: settings
14–26 of 30"), never "(continued)". Every page carries the yellow footer band with its section name and the wordmark. Paper
colours are fixed so the report looks the same in a dark chat and on paper.

## 8. Copy

Second person, plain, short. Sentence case for headings and copy; caps only for labels and buttons. Name things the
way an engineer would (camera model, project folder, test images, emulator). Errors say what happened and what to do.

## 9. Maintenance

Edit the stylesheet in `ui/assets`, run `python scripts/sync-ui-assets.py`, then the presentation checks
(`tests/presentation`: the C# report harness and `widgets.cjs`, which also regenerates the README screenshots).
