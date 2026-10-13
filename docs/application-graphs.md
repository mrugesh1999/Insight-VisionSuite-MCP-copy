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

In version 1.2 the checks are advisory: a failed check is reported, nothing is refused.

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
  `{"settings": {"TrainBack": {"build_trigger": false}}}`).
- A block adds its fragment's settings, steps and results to the starter design and its `camera_checks` to project
  memory.
- The resolved graph, the ids, versions and a content hash are frozen in plan.json. A new exe never changes a running
  plan; `job_plan start upgrade=true` adopts newer graphs.

## The spine

| Node | Kind | Done when |
|---|---|---|
| `study` | judge | contact_sheet and view_image used (2 or more calls) |
| `measure` | auto | analyze_image on 3 or more images; 5 or more training images, every image labelled |
| `strategy` | user | the user approved the strategy |
| `design` | auto | the dry run has the type's functions, results and settings, timed rows, 0 errors, a preview of the same design, and (if asked for) the user's approval |
| `build` | auto | a live build of that design passed verify |
| `train_run` | auto | the training set ran on the built design with no #ERR |
| `evaluate` | auto | every training image decided as labelled, margins positive, time within the budget |
| `refine` | judge | Claude changed the design (back to `design`; at most 5 loops) |
| `test_run` | auto | the held-back test set ran once on the current design |
| `accept` | user | the user accepted the test result |
| `document` | auto | document_job ran with an `application` block |

Node kinds: `auto` advances by itself when all its gates pass on recorded evidence; `user` waits for an approval (from
the panel, or from the chat with the user's own words) and is skipped when the approval is not in the plan's list
(default: `strategy` and `test_result`); `judge` advances when Claude calls `job_plan complete` with a note.

`rules`: a failed test goes to the user (`test_failure: to_user`), the loop cap goes to the user, and the calibration
run does not count as a refine.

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
| `run` | `set`, `max_errors` | the set ran on the built design with at most `max_errors` #ERR (communication cells excluded) |
| `labels_match` | `result`, `map`, `min_rate` | the share of images whose `result` maps to their label (default `Result_Pass`, good 1, bad 0) |
| `margin` | `result`, `sign`, `min`, `comfort` | the lowest `result` x `sign[label]` is at least `min`; images below `comfort` are listed as fragile |
| `run_value` | `result`, `equals` or `range` | the value holds on every image |
| `speed` | `default_budget_ms` | max `Speed_TotalMs` within the budget (project memory `processing_budget_ms`, else this default); reported as emulator time |
| `test_once` | | the test set ran on the current design; a second run is flagged |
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
| `variants` | `id`, `default`, `fragment` (a key of `fragments`, or null when the user builds it in Vision Suite), `when`, `patch`, `nodes`, `requires` (for example `{"edge_ai_key": true}`: unavailable without the key) and `build_note`. |
| `functions` | `name`, `note` (proven settings) and `seen` (counts from field jobs). |
| `nodes` | Per spine node: `do` (steps added to the brief), `say` (the strategy text), `gates`, `fragment`, `verify` (the build check, as in a design), `calibrate`, `on_fail` (a hint per gate kind), `accept_rate` (test run) and `findings_hint` (report). |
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
section is the recipe; `online_only` lists the functions that run only on a camera that is Online, which become camera
checks in project memory. `triggers` are scored like keywords; blocks scoring 3 or more are suggested at the strategy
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
tool. A label is proposed from folder and file names (ok, ng, good, bad, fwd, bwd, none, empty), and Claude confirms
it with the user before it counts.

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
   anything inferred or Online only.
3. Set `"fragment": "<name>"` on the block's entry in `types.json`.

## Rules for embedded content

- No customer, company, person or site names, job file names, paths, hosts, IP addresses, credentials, part codes or
  job ids. Evidence is counted: "seen in N field jobs", "from the help", "(inferred)".
- Change a graph only with a version bump: `--selftest plans` compares each file's content hash and version with
  `tests/plans/graph-hashes.txt` and fails on a change without a bump. After the bump, put the line it prints there.
- Keep graphs lightweight: one simple, proven approach per variant. Simplicity over complexity, if it does the job.
