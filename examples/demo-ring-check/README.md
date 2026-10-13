# Demo: ring check

A complete, shareable example: 4 synthetic images of a tray with 24 bright rings, and the design of a job that finds
every ring with Cognex PatMax RedLine and fails the tray if a ring has a gap. No customer data. Use it to see the whole
flow, to show the connector to someone, or to test changes to the connector.

| Image | What is in it | Expected |
|---|---|---|
| `images/demo_01_good.png` | 24 complete rings (the training image) | PASS, 24 found |
| `images/demo_02_gap.png` | one ring with a gap | FAIL, 1 gap |
| `images/demo_03_two_gaps.png` | two rings with gaps, one ring missing | FAIL, 23 found, 2 gaps |
| `images/demo_04_dim.png` | all good, much darker exposure | PASS (the check is relative) |

## Try it (about 5 minutes)

1. Copy this folder somewhere in your documents, e.g. `Documents\Accounts\Demo-Ring-Check`.
2. In Claude, type **quick start**. Choose camera model **IS3812M** and the copied folder as the project folder, then
   click **Get everything ready**.
3. Ask Claude:

   > *Build the demo job from demo-ring-check.design.json, then run it on all test images and show me the job report.*

Claude builds the job from a blank job, trains the ring model on `demo_01_good.png` and checks that 24 rings are found
before saving. It then runs all four images and writes the job report to `Claude-Docs/Demo-Ring-Check/`.

## Files

| File | What it is |
|---|---|
| `demo-ring-check.design.json` | The design, written with the [layout template](../../docs/design-files.md). Read it to see how a job is described. |
| `demo-ring-outputs.design.json` | A smaller design that counts the rings and shows the `outputs` block: OUT0 rejects, OUT1 passes, FAIL images go to an FTP server (fill in the server boxes on site). |
| `make_design.py` | Writes the design. It's easier to read than the JSON because the 8 slice columns are generated. |
| `make_images.py` | Draws the four images (Python with numpy and Pillow). |
