# Application graphs

An **application graph** is the working method for one kind of In-Sight job, written as data: which steps to take,
which proven Cognex functions to use, a starter design for the layout template, and the checks the connector verifies
from real tool results (dry run, build, image runs). The graphs live in `docs/reference/graphs/` and are built into the
exe (`IsvsMcp.graphs.<file name>`), so every PC plans the same way. `job_plan` routes a request to a graph and keeps the
plan in `<job folder>\plan.json`; each tool result then ends with a `Plan:` line.

"Graphs over loops" at every level:

- **The process** is a fixed graph with one bounded loop: evaluate, refine, design, at most 5 times. A failed test goes
  to the user, never back into the loop.
- **The sheet** does per-part work in unrolled table rows (layout `tables`), never `Repeat` (0 of 85 field jobs use
  it).
- **Events** come from add-on blocks and the `events-registers` card.

In version 1.2 the checks are advisory: a failed check is reported, nothing is refused. One exception: a build waits
until the user agreed the researched approach (below).

## Files

| File | Holds |
|---|---|
| `spine.json` | The shared working method: 11 nodes, their gates and the edges |
| `<type>.json` | A type overlay: what the type adds to each node, its variants and the starter fragments (`orientation.json`, `presence.json`) |
| `types.json` | The route index: all 14 application types and the 15 event blocks P01-P15 |
| `block-<name>.json` | An add-on block with its own fragment (`block-counters_reset.json`) |

The folder is flat, so file names are unique resource names. Every file has an `id` and a `version`.

## How a plan is put together

```
resolved = spine + type overlay + variant + blocks (alphabetical) + approvals from project memory
```

- The overlay can append to a node's `do` list, add gates or replace the parameters of a spine gate of the same
  `kind`, and set `fragment`, `verify`, `on_fail`, `say`, `calibrate` and `accept_rate`.
- A variant's `nodes` are merged the same way after the type's, and its `patch` changes the fragment (for example
  `{"settings": {"TrainBack": {"build_trigger": false}}}`). Checks that only one variant can pass (the two-model
  `design_has`, `verify` and `run_value` of orientation) belong in that variant's `nodes`, because a merge cannot take a
  gate away.
- A block adds its fragment's settings, steps and results to the starter design and its `camera_checks` to project
  memory.
- The resolved graph, the ids, versions and a content hash are frozen in plan.json. A new exe never changes a running
  plan; `job_plan start upgrade=true` adopts newer graphs.

## The spine

| Node | Kind | Done when |
|---|---|---|
| `study` | judge | contact_sheet and view_image used (2 or more calls) |
| `measure` | auto | analyze_image on 3 or more images; 5 or more training images, every image labelled |
| `strategy` | user | Research and agree the approach: the researched approach is recorded and complete (`approach`), and the user agreed it (in the dashboard or the chat) |
| `design` | auto | the dry run has the type's functions, results and settings, timed rows, 0 errors, a preview of the same design, and (if asked for) the user's approval |
| `build` | auto | a live build of that design passed verify |
| `train_run` | auto | the training set ran on the built design with no #ERR in a result |
| `evaluate` | auto | every training image decided as labelled, margins positive, time within the budget |
| `refine` | judge | Claude changed the design (back to `design`; at most 5 loops) |
| `test_run` | auto | the held-back test set ran once on the current design |
| `accept` | user | the user accepted the test result |
| `document` | auto | document_job ran with an `application` block |

Node kinds: `auto` advances by itself when all its gates pass on recorded evidence; `user` waits for an approval (from
the panel, or from the chat with the user's own words) and is skipped when the approval is not in the plan's list
(default: `strategy` and `test_result`); `judge` advances when Claude calls `job_plan complete` with a note.

Going back and leaving out: `job_plan back node=...` starts that step and every later one again. Only evidence from
then on counts for them, and their approvals are asked again. `job_plan skip node=...` leaves out the current step or a
later one (not refine); the plan moves past it when it gets there, and going back keeps it skipped.

**The held-back test set.** Every run that shows test images counts: the test run itself, an `all` run, a mix or test
files named one by one, and runs before the plan (adopted from the pre-plan buffer) or before a restart. Any of them
before the test run is flagged, and the test run after one is a flagged re-run. When test images that were run move
into the training set (`image_sets move`), a new baseline starts: the earlier test runs are set aside, the plan goes
back to the training run, and the next test run counts as the first of the baseline.

**One job per plan.** The plan follows the job it is built as (the starter design's `save_as`; the first build's job
when there is no starter). A dry run or build of another job (another station's design) is recorded and named in the
Plan line, but it never moves the plan. When the design goes back to one the job on disk was already built from, that
build counts again.

`rules`: a failed test goes to the user (`test_failure: to_user`), the loop cap goes to the user, and the calibration
run does not count as a refine.

## The researched approach

Before the design, Claude researches the approach instead of taking the type's starter way (PatMax and a histogram
for most types) as given. The `strategy` step (spine 1.1.0, titled "Research and agree the approach") holds it:

1. Claude splits the job into its sub-problems (find the part, decide, measure, read) and, per sub-problem, compares
   tools from several families of the function catalog: edge (FindLine, FindCircle, Caliper, InspectEdge), blob
   (DetectBlobs), filter (Filter: median, morphology), geometry (LineToLine, PointToLine), PatMax, histogram, Edge AI,
   each measured on the images with `analyze_image`.
2. It records the result: `job_plan complete approach=[{problem, candidates: [{tool, evidence}], choice, why}]` (a list,
   or the same as JSON text). Each record is a new revision. A tool is any tool of the function catalog, or a chain
   (`"Filter + DetectBlobs"`); its family is the catalog section it is listed under (getters are left out).
3. The `approach` check names what a thin approach lacks: a candidate that names no catalog tool, too few candidates,
   candidates from one family, a candidate without evidence, a choice that is not one of the candidates, no numbers
   for the choice, no why. Until it passes, Claude fixes it and records it again.
4. The user agrees it. While the plan waits at this step, the live dashboard (side pane and chat panel) shows the
   approach above the picture: per sub-problem the recommended tool first, the others with their family and numbers,
   and **Agree**, **Tweak** and **Comment**. The page calls the panel tool `approach_feedback` (answered on the panels'
   own thread, and allowed on the page's `/call`):
   - Agree records the approval with the user's words ("Agreed in the dashboard", via `dashboard`) and moves the plan
     on to the design.
   - Tweak and Comment record the user's text in the plan (`approach_feedback`); the plan stays at the approach. A Tweak
     is shown in the step's Next until Claude records a revised approach.
   - Claude's next tool call, whatever the tool, carries the answer once ("DASHBOARD - the user agreed ..."), before
     its Plan line; the brief shows the user's answers to the current revision. The chat panel also says the answer in
     the chat, so Claude goes on at once; from the side pane the user tells Claude in the chat if it is waiting.
   - The page sends the revision it shows: an approach Claude changed meanwhile is never agreed unseen.
   - In the chat the user agrees with `job_plan approve user_words=...`. An approval needs a complete approach, and an
     approval given before the approach was recorded is set aside when it is: the user agrees what they have seen.
5. Nothing is built before. `import_to_vision_suite` refuses a build (not a dry run, not an unsaved edit) of the plan's
   job while its approach step is not agreed or skipped, with what to do; `job_plan skip node=strategy` (on the user's
   word) lets it go. A project that asks for no strategy approval (project memory `approvals`) moves on as soon as the
   approach passes its check.
6. The agreed tools decide the design check: `design_has` asks for every agreed tool, and the starter's tools of
   families the approach does not use give way (an agreed FindCircle replaces the starter's PatMax). The starter's
   result and setting names stay, because the later checks read them. The brief shows the agreed approach from the
   design to the evaluation.

A plan made with spine 1.0.0 has no `approach` check: it goes on as before (approve in the chat, no dashboard card, no
build hold), and `job_plan start upgrade=true` adopts the step. A restart keeps the recorded approach for the user to
agree again; `job_plan back node=strategy` asks for the agreement again.

## Gates

Gates read only evidence the connector recorded from its own tools, and only `Result_*` and `Speed_*` cells.

| Kind | Parameters | Passes when |
|---|---|---|
| `evidence` | `tools`, `min`, `same_design` | at least `min` calls of the listed tools (for the current design hash) |
| `sets` | `min_train`, `labelled`, `classes`, `min_per_class` | enough training images, every image labelled, each class with enough images |
| `user` | `approval` | the approval is recorded, or not in the plan's list |
| `design_has` | `functions` (name: count), `results`, `settings` | the dry run's facts contain them |
| `timed` | | `Speed_TotalMs` exists and every vision step has a timed row (or is a timed step) |
| `dry_run` | `errors` | the latest dry run is of this design, with at most `errors` errors |
| `verified` | | a live build of that design passed verify |
| `run` | `set`, `max_errors` | the set ran on the built design with at most `max_errors` images with #ERR in a result (communication cells excluded; #ERR only in working cells, such as a getter on a part that is not there, is reported, not counted) |
| `labels_match` | `result`, `map`, `alias`, `show`, `min_rate` | the share of images whose `result` maps to their label (default `Result_Pass`, good 1, bad 0, none 0); `alias` maps a class to a map key (orientation: good counts as forward), `show` names extra cells shown with a mismatch |
| `margin` | `result`, `sign`, `min`, `comfort` | the lowest `result` x `sign[label]` is at least `min`; images below `comfort` are listed as fragile |
| `run_value` | `result`, `equals` or `range`, `wait`, `wait_note` | the value holds on every image; with `wait` a miss waits (with the note) instead of counting a refine, for a value the user sets by hand |
| `speed` | `default_budget_ms` | max `Speed_TotalMs` within the budget (project memory `processing_budget_ms`, else the part cycle at `line_rate_ppm`, else this default); reported as emulator time |
| `test_once` | | the test set ran on the current design; a re-run (or a run after the test images were seen) is flagged |
| `approach` | `min_candidates`, `min_families` | the researched approach is recorded: per sub-problem at least `min_candidates` candidates from at least `min_families` tool families of the function catalog, each with evidence, a choice among them with numbers and why |
| `documented` | `application` | document_job ran (with an application block) |

## A type overlay

```json
{"id": "orientation", "kind": "type", "version": "1.0.0", "insight": "24.4-26.2",
 "title": "...", "summary": "...", "evidence": "...", "playbook": "Orientation and polarity",
 "route": {...}, "variants": [...], "functions": [...], "nodes": {...},
 "pitfalls": [...], "blocks": {"suggest": [...], "optional": [...]}, "fragments": {...}}
```

| Field | Meaning |
|---|---|
| `insight` | Firmware range the graph is proven on. New designs target 26.2 or newer. |
| `summary`, `evidence` | One line each for the brief. Evidence gives counts only ("4 field application families"). |
| `playbook` | A `###` heading of the `spreadsheet-playbook` card (matched from its start); its section goes into the brief. |
| `route` | As in `types.json` (below). When present it replaces the index entry's route, so keep the two the same. |
| `variants` | `id`, `default`, `fragment` (a key of `fragments`, or null when the user builds it in Vision Suite), `when`, `patch`, `nodes`, `requires` (for example `{"edge_ai_key": true}`: unavailable without the key), `build_note`, `summary` (replaces the type's "How" when the variant works differently) and `prefer_when` (a router signal, e.g. `multi_blob`: the variant is chosen when the signal is on and Claude names none). |
| `functions` | `name`, `note` (proven settings) and `seen` (counts from field jobs). |
| `nodes` | Per spine node: `do` (steps added to the brief), `say` (the type's way; at the approach step it is one candidate to compare, not the answer), `gates`, `fragment`, `verify` (the build check, as in a design), `calibrate`, `on_fail` (a hint per gate kind), `accept_rate` (test run) and `findings_hint` (report). |
| `pitfalls` | `id`, `text`, `seen`. |
| `blocks` | Block names or P ids suggested at the strategy step, and optional ones. |
| `fragments` | Named starter layouts (next section). |

**Calibration build** (threshold types). The starter design ships with neutral thresholds. The first training run is
reported but not gated and does not count as a refine:

```json
"calibrate": {"separation": [{"cell": "Result_FwdScore", "high_for": ["forward"]}],
              "propose": {"Setting_MinScore": "midpoint", "Setting_WinBy": "half_gap"}}
```

For each `separation` cell the Plan line gives the range on the `high_for` labels and on the others, and the gap.
`midpoint` proposes the middle of the gap, `half_gap` half its width. When the order is reversed (the `high_for`
labels read lower) the line says so instead of proposing. Claude sets the values and records each one with
`job_memory remember kind=decision param=... why=...`.

## Fragments

A fragment is a `layout` object of the design-file schema (`read_guide design-files`): `notes`, `settings`, `steps`,
`results`, `banner`, `speed`, `tables`. Plans.cs writes it into the starter design
`Claude-Designs/<Job>.design.json`, with the chosen blocks added. Every fragment follows these conventions:

- **`Result_Pass`** is the job decision (`"pass": true`).
- **`Result_Code`** is the class when there is one (orientation: 0 no decision, 1 forward, 2 backward).
- **`Result_Margin`** (or `Result_Margin_<check>`) is the **signed** distance from the decision line in the check's
  units: positive is the PASS (or decided) side, negative the other. Where several conditions must all hold, it is the
  lowest of their margins. The `margin` gate multiplies it by `sign[label]`, so a bad image far on the FAIL side, or
  an image labelled `none` with a clear NO DECISION, counts as robust.
- **`Result_ModelTrained`** (or `Result_ModelsTrained`) is 1 when every pattern is trained; the build verifies it.
- Gates read only `Result_*` and `Speed_*` cells, so anything a gate or a calibration needs is a result.
- **Sizes from the image.** Any number of a region (`x`, `y`, `w`, `h`, `r`, `inner`, `outer`, shapes and
  `fixture_at`) may be `{"img": "w" | "h", "f": 0.3}`: a fraction of the image width or height. Plans.cs resolves
  them from the `images.json` size before the layout is compiled. Claude then moves the regions to the measured
  positions.
- **`ErrFree` takes a cell, never a formula**: Vision Suite refuses `ErrFree(GetScore(...))` at paste time. A getter
  that can fail (`GetScore`, `HistMean` in a window that follows a part that is not there) sits in its own cell and the
  decision reads `If(GetNFound(f)>0,ErrFree(<that cell>),0)`. Such working cells show #ERR on a missing part, as in
  field jobs; the training run counts only #ERR in a result.
- **Values from the measurements.** A setting with `"value_from": "part_count"` gets the count analyze_image found on
  the passing images (the most frequent one), and `verify_result` names the result the build then checks against it.
- **Real argument counts**, as Vision Suite stores them: `FindPatMaxRedLine` 27, `TrainPatMaxRedLine` 22,
  `ExtractHistogram` 12 (External Region 11th). Copy a working formula; `lookup_function` gives the syntax.
- **Names are unique** across settings, step rows, results and blocks, because `{Name}` must resolve to one cell. A
  setting and a result never share a name (`WinBy` and `Margin`, not `Margin` twice).
- Every vision tool row is `"timed": true` (or its step is), so the SPEED panel shows what costs time.
- Patterns train with a `button` setting and `"build_trigger": true`; text from `If` or `Choose` sits in its own cell.
- Locate first (PatMax RedLine), then fixtured windows; rule-based tools before Edge AI. An Edge AI variant joins as a
  hybrid only where rules cannot decide.

## The route index: `types.json`

```json
{"id": "types", "kind": "index", "version": "1.0.0",
 "defaults": {"signals": {"l38_camera": -2}, "neutral_labels": ["good", "bad", "ok", "ng", "pass", "fail", "none"]},
 "types": [{"id": "gauging", "depth": "index", "title": "Gauging and measurement", "families": 13,
            "playbook": "Gauging and measurement",
            "route": {"keywords": {"width": 3, "tolerance": 3}, "negative": {"barcode": -3},
                      "signals": {"unit_number": 3, "plus_minus": 2}, "label_classes": [["undersize", "oversize"]],
                      "combines_with": ["presence", "counting", "3d"]},
            "ask": "Is this a measurement against limits, or a check that something is there?"}],
 "blocks": [{"id": "P11", "name": "reject_tracking", "title": "Reject tracking",
             "card": "events-registers#P11 Reject tracking", "seen": "help only",
             "triggers": {"rejector": 3, "downstream": 3}, "online_only": ["WriteDiscrete"], "fragment": null}]}
```

**Types.** `depth` is `overlay` (planned from the graph file named by `graph`) or `index` (the spine with no
fragment; the brief includes the playbook section). Optional: `cards` (further reference cards for the brief), `note`
(one line for the brief) and `requires` (for example `{"colour_camera": true}`). `families` counts field application
families.

**Score per type** = keywords + labels + signals + memory:

- **Keywords.** The request is lower-cased and each `keywords` / `negative` phrase is matched once on word boundaries;
  the sum is capped at 12.
- **Labels.** +4 when the image label classes equal one of `label_classes` (in any order), +2 when one class word
  matches. Neutral labels (good, bad, ok, ...) score nothing.
- **Signals**, computed by the connector:

| Signal | True when |
|---|---|
| `unit_number` | the request has a number with mm, in, µm or deg |
| `plus_minus` | the request has a ± tolerance |
| `all_n` | the request names a quantity of items ("all 8", "8 of the") |
| `multi_blob` | analyze_image counted 3 or more objects on 3 or more images |
| `many_classes` | the labels have 3 or more classes besides the neutral ones |
| `l38_camera` | the camera is an L38 (default -2 for every type; 3D +5) |

- **Memory.** +3 for the type in the project's `application_type` decision.
- A type whose `requires` fails (colour on a mono camera) scores -10 and comes with a warning.

**Decision.** Confident: the top score is 5 or more and leads by 3 or more. Composite: two types score 5 or more and
list each other in `combines_with` (one plan, both overlays). Otherwise ambiguous: no plan, and the `ask` of the top
two types goes to the user. A `type` given by Claude skips the scoring.

**Blocks.** P01-P15 are the patterns of the `events-registers` card. `name` is the block name used in
`job_plan blocks=[...]` (the P id works too); `fragment` names a `block-<name>.json` file, or is null when the card
section is the recipe; `online_only` lists the functions that behave differently Offline and in the emulator (they run,
fire or read 1 only Online), which become camera checks in project memory. `triggers` are scored like keywords; blocks scoring 3 or more are suggested at the strategy
step, never added silently.

## Add-on blocks: `block-<name>.json`

```json
{"id": "counters_reset", "kind": "block", "version": "1.0.0", "pattern": "P06",
 "title": "...", "card": "events-registers#P06 Counters with resets", "seen": "35 field jobs (16 families)",
 "fragment": {"settings": [...], "steps": [...], "results": [...]},
 "camera_checks": ["Counts are saved with the job ... (inferred): reset before release."]}
```

The fragment's settings go to STEP 1, its steps after the type's steps, its results to the RESULT panel. It may use
`{Result_Pass}` and any name the type's fragment defines.

## Labels

Every image of a plan is labelled (`image_sets labels`): `forward` / `backward` / `none` for orientation, `good` /
`bad` (and `none` for an empty station) for presence and most rule-based checks, and the class names of an Edge AI
tool. A label is proposed from folder and file names (ok, ng, good, bad, fwd, bwd, none, empty, present, missing,
flipped, gap ...), and Claude confirms it with the user before it counts.

One table of words (`PlansLabels.cs`) serves image_sets, the router and the checks:

- **Stored as the class:** ok and pass (good), ng, nok and fail (bad), fwd (forward), bwd (backward), empty (none).
  Other words stay as the user said them, because they also tell the router the type (present/missing: presence).
- **Read as the class by the checks:** present, full, complete, read, lit, on, straight (good); missing, absent,
  short, scratch, dent, gap, off, skewed and other defect words (bad); up, normal (forward); down, flipped, reversed
  (backward).
- **Any other class** (an Edge AI class name) counts as FAIL in a pass/fail check and is named in the result. A label
  that fits no class of the check (forward on a presence plan) makes the measure step wait and the decisions fail until
  it is relabelled; `job_plan start` says so. Nothing is skipped as unlabelled.

## Adding a type

1. Collect the evidence: the field application families, what decides PASS or FAIL, the proven functions and their
   settings, and the pitfalls (counts only).
2. Copy `presence.json` to `<type>.json`; set `id`, `title`, `version` 1.0.0, `insight`, `summary`, `evidence` and
   `playbook`.
3. Copy the type's `route` from `types.json` into the overlay, change the index entry to `"depth": "overlay"` and
   `"graph": "<type>"`, and keep the two routes the same.
4. Write one fragment per variant with the layout template. Follow the fragment conventions above, then build it
   once with `import_to_vision_suite dry_run=true` on real images.
5. Fill `nodes`: the `measure` classes, the `design_has` gate (functions, results, settings), the build `verify`, the
   `evaluate` gates with `map` and `sign` for the type's labels, `calibrate` for threshold types, an `on_fail` hint per
   gate and the test `accept_rate`.
6. Add routing cases to `tests/plans/routing.json` (synthetic sentences only) and run `isvs-mcp.exe --selftest plans`
   and `--selftest knowledge`.
7. Run one emulator plan from `study` to `document` on images that can be shared.

## Adding a block

1. Write the pattern's cells in the `events-registers` card first (one `## Pnn` section).
2. Create `block-<name>.json` with a fragment that uses only `{Result_*}` names every type has, and `camera_checks` for
   anything inferred or to check Online on the camera.
3. Set `"fragment": "<name>"` on the block's entry in `types.json`.

## Rules for embedded content

- No customer, company, person or site names, job file names, paths, hosts, IP addresses, credentials, part codes or
  job ids. Evidence is counted: "seen in N field jobs", "from the help", "(inferred)".
- Change a graph only with a version bump: `--selftest plans` compares each file's content hash and version with
  `tests/plans/graph-hashes.txt` and fails on a change without a bump. After the bump, put the line it prints there.
- Keep graphs lightweight: one simple, proven approach per variant. Simplicity over complexity, if it does the job.
