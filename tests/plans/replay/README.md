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
| `{"setup": {"project", "job_folder", "model", "images_json", "memory", "memory_raw"}}` | Makes the folders under a fresh temp folder and sets them for the connector (never the user's own config). |
| `{"call": "job_plan", "args": {...}}` | Calls a real tool. |
| `{"tool": "vision_suite_run_images", "args": {...}, "evidence": {...}, "text": "..."}` | Feeds a made-up tool result to the plan, as the tool would after a real run. `"facts": "starter"` takes the dry-run facts of the plan's starter design, compiled as a dry run would. |
| `{"long_task": "import_to_vision_suite", "args", "evidence", "text", "work_ms", "wait_ms"}` | The same result delivered as a long Vision Suite task: the call hands back a task id, then `wait_for_task` returns the result. |
| `{"external_write": "name.png"}` | Another chat writes the plan file. |
| `"expect": {"node", "state", "loop", "line", "contains", "flag", "plan", "ledger_has", "ledger_added", "plan_lines", "exists", ...}` | Checks the plan and the text afterwards. |
| `"expect": {..., "case": "test_failure_to_accept"}` | Names the scenario the expectation proves. `--selftest plans` needs every scenario of the design (section 11.5) tagged and met. |

`{temp}` and `{today}` are filled in when the script runs. Every Plan line is also checked against its limits (400
characters, 4 lines) and every job_plan brief against 2,200 characters. The script prints how long each update took.

| Script | Covers |
|---|---|
| `routing-examples.jsonl` | The router on the design's worked examples, a colour check on a mono camera, an L38, and block suggestions. |
| `orientation-walk.jsonl` | Study and measure before the plan, the calibration run (not counted), a refine, a build without its dry run, a `none` image with a negative margin passing, a failed test going to the user, a test re-run flagged, the report. |
| `presence-loop-cap.jsonl` | `many_parts` with the counters block, a design missing a result, failed verify and #ERR runs, the loop cap, raising it, a restart as `fixed_station`, a reversed calibration, back, skip and an added block. |
| `long-task.jsonl` | A build that outlives the tool call: recorded once, one Plan line, nothing added when `wait_for_task` is called again. |
| `memory.jsonl` | Project memory through the tool: the `.bad` rename, user words, supersede with the change named, answer, forget, approvals reaching the plan, two chats on one plan, pruning to 300 entries. |

Every fragment variant, alone and with each block, at 2448x2048 and 1920x1200, is compiled by the fragment section of
`--selftest plans` itself.
