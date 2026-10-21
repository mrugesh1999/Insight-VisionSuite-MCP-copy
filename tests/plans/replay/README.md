# Plan replay scripts

Scripted tool results played through the application plan without Vision Suite. Every value is synthetic.
`isvs-mcp.exe --selftest plans` runs them all (with the router cases, the memory cases and the other plan checks in
`tests/plans`); one script runs on its own with:

```
isvs-mcp.exe --plan-replay tests/plans/replay/orientation-walk.jsonl
```

One JSON object per line:

| Line | Does |
|---|---|
| `{"setup": {"project", "job_folder", "model", "images_json", "memory", "memory_raw", "confirmed", "default_job"}}` | Makes the folders under a fresh temp folder and sets them for the connector (never the user's own config). `"confirmed": false` is a fresh Quick Start that only suggests the project. |
| `{"call": "job_plan", "args": {...}}` | Calls a real tool. |
| `{"tool": "vision_suite_run_images", "args": {...}, "evidence": {...}, "text": "..."}` | Feeds a made-up tool result to the plan, as the tool would after a real run. `"facts": "starter"` takes the dry-run facts of the plan's starter design, compiled as a dry run would. `"hold_plan": true` changes plan.json and holds it without read sharing during the update. |
| `{"long_task": "import_to_vision_suite", "args", "evidence", "text", "work_ms", "wait_ms", "switch_job_folder"}` | The same result delivered as a long Vision Suite task: the call hands back a task id, then `wait_for_task` returns the result. `switch_job_folder` picks another job while the task runs. |
| `{"external_write": "name.png"}` | Another chat writes the plan file. |
| `{"build_gate": "Job"}` | Asks what `import_to_vision_suite` asks before a real build of that job (nothing is built): the refusal, or `(build allowed)`. |
| `{"legacy_plan": true}` | Turns the plan into one frozen with spine 1.0.0, before the approach step. |
| `"expect": {"node", "state", "loop", "line", "contains", "lacks", "flag", "plan", "ledger_has", "ledger_lacks", "ledger_added", "plan_lines", "exists", "file_has", "memory_has", "memory_lacks", "bad_files", "no_plan", "summary_has", "summary_lacks", ...}` | Checks the plan and the text afterwards. |
| `"expect": {..., "case": "test_failure_to_accept"}` | Names the scenario the expectation proves (a tag or a list of tags). `--selftest plans` needs every scenario of the design (section 11.5) and of the review fixes tagged and met. |

`{temp}` and `{today}` are filled in when the script runs. Every Plan line is also checked against its limits (400
characters, 4 lines) and every job_plan brief against 2,200 characters. The script prints how long each update took.

| Script | Covers |
|---|---|
| `approach.jsonl` | The researched approach: a malformed and a thin one, a complete one, the build waiting for the user's agreement, Comment and Tweak from the dashboard reaching Claude once, an approach changed meanwhile, Agree, the agreed tools in the design check, and a plan made before the step (upgrade adopts it). |
| `routing-examples.jsonl` | The router on the design's worked examples, a colour check on a mono camera, an L38, and block suggestions. |
| `orientation-walk.jsonl` | Study and measure before the plan, the calibration run (not counted), a refine, a build without its dry run, a `none` image with a negative margin passing, a failed test going to the user, a test re-run flagged, a reviewed test image counted wrong (document_job `reviewed`), the report. |
| `presence-loop-cap.jsonl` | `many_parts` with the counters block, a design missing a result, failed verify and #ERR runs, the loop cap, raising it, a restart as `fixed_station`, a reversed calibration, back, skip and an added block. |
| `long-task.jsonl` | A build that outlives the tool call: recorded once, one Plan line, nothing added when `wait_for_task` is called again. |
| `memory.jsonl` | Project memory through the tool: the `.bad` rename, user words, supersede with the change named, answer, forget, approvals reaching the plan, two chats on one plan, pruning to 300 entries. |
| `test-set.jsonl` | Every look at the held-back test set counts (before the plan, an `all` run, files named one by one) and the test run after one is a re-run; moving a failing test image into training starts a new baseline; a restart keeps the flags. |
| `steps.jsonl` | A later step skipped, refine not skippable, the design step's Next from what is missing, a dry run recorded at a later step, another station's dry run, an edit undone (the build counts again), back to accept, a new design after the report. |
| `labels.jsonl` | Defect words and an unknown Edge AI class count as FAIL and are named; present/missing and ok/flipped pass the measure step; a label that fits no class waits; too few images; approve at refine without a node. |
| `refine.jsonl` | #ERR in a result stops the training run but #ERR only in working cells (a part not found) does not, the starter reads scores through `ErrFree` on a cell, a calibration with nothing to propose, the same design run again at refine (not judged), a fixed label (judged again), the speed budget from the line rate. |
| `variants.jsonl` | two_views waits for the backward model, edge_ai is a hybrid with its own checks, many_parts chosen from the counts with the expected number of parts. |
| `privacy.jsonl` | A project not chosen in this session gets nothing, a held plan.json is never renamed, a second job keeps its own plan and decisions, a long build stays with the job it started on. |
| `runs.jsonl` | Filmstrip frames that hold every training image (named by their files) count as the training run, 11 of 12 do not; a run stopped because the emulator lost its tool licence (an error, no evidence) is not recorded, so the next test run is the first. |

Every fragment variant, alone and with each block, at 2448x2048 and 1920x1200, is compiled by the fragment section of
`--selftest plans` itself.
