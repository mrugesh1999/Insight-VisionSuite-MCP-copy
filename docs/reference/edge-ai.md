---
id: edge-ai
title: Edge AI inspections in In-Sight spreadsheet jobs
covers: EdgeAIClassify, EdgeAISegment, EdgeAIAnomalyDetect, EdgeAIRead, ViDiELClassify, ViDiELSegment, ViDiELRead, Collect Samples, GetClassLabel, GetScore, GetPassed, GetModelHealth, GetAnomalyScore, GetOutputMask, Exact, licence dongle, training workflow, hybrid PatMax + Edge AI, decision patterns
sources: installed In-Sight 26.2 help (EdgeAI* topics, revision 26.2.0.88, 2026-08-08); spreadsheet-playbook and function-catalog cards; review of the user's own jobs (46 classifier, 14 segmenter and 4 anomaly detector calls under EdgeAI* and legacy ViDiEL* names; anonymised); WP_EdgeLearning (WPEL-EN-04-2023)
---
# Edge AI inspections in In-Sight spreadsheet jobs

Edge AI tools learn from labelled example images instead of hand-tuned rules. The most practical, bulletproof
deployments are still rules-based: PatMax RedLine to locate, edge and defect tools to inspect, measurement tools to
gauge. Add Edge AI (classify, segment, anomaly) in a hybrid only when it makes the job simpler: part variability too
high for a pattern match, anomalies with no fixed form, or segmenting scratches and similar cosmetic defects. Edge AI
adds processing time that depends on the camera hardware, so measure what it adds on the target before choosing it.
Simplicity over complexity, if it does the job. Keep rule-based tools for gauging, precise position, counting clean
objects and code reading: they are faster, deterministic and need no licence.

## Choose the approach

| Situation | Best tool | Why |
|---|---|---|
| Is it the right part, variant, orientation or colour, with subtle cues | EdgeAIClassify | learns the look of each class from a few labelled images per class |
| Find and outline scratches, stains, cracks, missing coating, foreign material | EdgeAISegment | pixel masks per painted class; the mask feeds blob or histogram tools for size limits |
| Anything that differs from good parts, unknown defect types | EdgeAIAnomalyDetect | trained mostly on good parts (at least 2 OK and 1 NG) |
| Text on difficult backgrounds or varying fonts | EdgeAIRead | pre-trained models read without font training |
| Clean, high-contrast features with fixed geometry | rule-based (PatMax RedLine, blob, edge, histogram) | microseconds to milliseconds, numbers with traceable limits |

Start with the rule-based version. When Edge AI is needed, the default is the **hybrid**: locate the part with PatMax
RedLine, put a small region on it that follows the fixture, and run the Edge AI tool only inside that region. Small
fixtured regions are faster and more robust. A segment mask can also feed rule-based tools (blob, edge, measurement)
so the limits stay numeric.

## Licence (check first)

- The camera needs the Edge AI tools in its toolset (part numbers ending -SA include them; -SR are rule-based only).
- The **PC emulator needs a CodeMeter licence** for Edge AI: the USB licence key, or a cloud credential file in
  CodeMeter Control Center. The Quick Start panel and `workspace_setup` status show whether the USB key is plugged in.
- Without it, EdgeAI* cells show errors in the emulator. Tell the user, and either build the rule-based version, or
  build the AI job with the AI step clearly marked "needs the licence key" and test it on the camera.

## Exact formulas (26.2)

Region arguments are image or fixture coordinates; with an EditRegion control pass its values and fixture 0,0,0:

```text
EdgeAIClassify($A$0,0,0,0,X,Y,Width,Height,Angle,CollectSamples,Unclassified 0|1,Confidence 70,Show)              13 args
EdgeAIAnomalyDetect($A$0,0,0,0,X,Y,Width,Height,Angle,AnomalyThreshold,Show)                                         11 args
EdgeAISegment($A$0,0,0,0,X,Y,Width,Height,Angle,FeatureSize 16|32|64|128,Threshold,Show)                              12 args
```

`EdgeAIClassify` has 13 arguments. The classes are defined in the property sheet (Train tab), not in the formula. The
26.2 help order is: Image, Fixture X/Y/Theta, Region X/Y/Width/Height/Angle, **Collect Samples**, Unclassified
Detection, Confidence Threshold, Show. All 46 classifier calls in the user's jobs pass a cell holding the Collect
Samples check box as the 10th argument, and every box is unticked (0) in the saved job:

```text
H14  CheckBox("Collect Samples")     tick only while loading training images; 0 in a saved job
A14  EdgeAIClassify($A$0,0,0,0,X,Y,Width,Height,Angle,$H$14,<unclassified 0|1>,<confidence, default 70>,<show 0|1|2>)
```

Confidence is 70 in 41 of 45 calls. Unclassified Detection is split about evenly (0 in 22, 1 in 21). Other real uses:
`EdgeAIAnomalyDetect($A$0,0,0,0,14,1247.333,2426.667,116.667,0,50,0)`, `EdgeAISegment($A$0,0,0,0,0,0,2448,2048,0,32,50,0)`.
Show: 0 hidden unless the cell is selected, 1 results, 2 input and results.

**EdgeAISegment region: at most 2448 x 2448 px.** Vision Suite 26.2 refuses a larger one ("The ROI Width cannot exceed
2448. The ROI Height cannot exceed 2448."), and validation flags it. EdgeAIClassify took a whole 4096 x 3000 image. On a
larger image, put the segment region around the surface to inspect (an EditRegion control of at most that size).

**Names by firmware.** New jobs target firmware 26.2 or newer and use the EdgeAI* names above. Before 26.1.0 the tools
were `ViDiELClassify`, `ViDiELSegment` and `ViDiELRead`, with the same arguments. The user's 24.4-25.3 jobs use only the
ViDiEL names and their 26.1 jobs only the EdgeAI names: read the legacy names in old jobs, never write them in new ones.

Dropping a classifier on the sheet inserts its result block. The user's jobs keep it beside the tool:

```text
row r-1  'Health | 'Num Classes | 'Index | 'Label | 'Num Images | 'Score
row r    A EdgeAIClassify(...)  B GetModelHealth(A)  C GetNClasses(A)  D 0  E GetClassLabel(A,0)  F GetNImages(A,0)  G GetScore(A,0)  H CheckBox("Collect Samples")
row r+1                                                     D 1  E GetClassLabel(A,1)  F GetNImages(A,1)  G GetScore(A,1)  H 'Is Unclassified  I GetIsUnclassified(A)
row r+2                                                          E 'Unlabeled          F GetNImages(A,-2)
```

Results to read (Result_* cells):
- **Classifier.** Pass a class index: `GetClassLabel(tool,i)` and `GetScore(tool,i)`. The help marks the index optional,
  but the user's jobs always pass it (256 + 256 calls). **Index 0 is the predicted class:** the result table is ranked
  (index 1 is the runner-up). In all 44 saved results GetScore(tool,0) is the highest score, and Cognex's Classify
  snippet and the user's jobs name the GetClassLabel(tool,0) cell "PredictedClass". Also
  read `GetModelHealth(tool)` (train until it is high) and `GetIsUnclassified(tool)`.
- **Anomaly detector** (one application, two jobs): `GetClassLabel(tool,0,1)` ("OK"/"NG"), `GetAnomalyScore(tool)`,
  `GetPassed(tool)` and `GetOutputMask(tool)`. The help lists an Index argument for GetAnomalyScore; the jobs use the
  one-argument form. `GetAnomalyThreshold(tool)` gives the threshold in use.
- **Segmenter:** `GetOutputMask(seg,<class name>)`, usually with the name from a label cell, `GetClassLabel(seg,0)`. The
  mask is an image: run DetectBlobs or ExtractHistogram on it for size limits.

### Decision patterns in the user's jobs

- **One classifier per region, then And.** Per classifier, `E3 GetClassLabel(A3,0)` and `K3 Exact(E3,"OK")`. Then
  `K96 And(K3,K13,...)`, `K97 Not(K96)`, `[enabled-if K96] PlotString($A$0,"PASS",200,300,0x32CD32,32,0,1)` and
  `[enabled-if K97] PlotString($A$0,"FAIL",200,300,0xFF0000,32,0,1)`. One job does this over 10 classifiers. The user's
  jobs compare labels with `Exact` (54 calls in 14 jobs), never with `=`.
- **Cascade.** A first classifier picks the view or variant (`A30 Exact(E29,"Side")`, `A31 Exact(E29,"Top")`). Later
  tools run only on that branch (`[enabled-if A30] EdgeAIClassify(...)`). A disabled cell is not executed and **keeps its
  last value** (help: Cell State), so a branch that did not run shows results from an earlier image. AND every branch
  result with its selection bit, e.g. `If(And(C17=1,C18=1,C19=1),1,0)`, and wrap results in `ErrFree` so that an
  untrained or failed tool counts as 0.
- **Segment, then measure.** `GetOutputMask(seg,label)`, then `DetectBlobs(mask,0,0,0,X,Y,W,H,0,0,0,0,10,0,1,1,0,50,2000000,1)`,
  then `SortBlobs(blobs,...)`. The blob X/Y fixtures InspectEdge / FindLine measurements. This chain is in 10 of the 11
  jobs that use GetOutputMask.
- **Fixed regions.** 64 of 71 Edge AI calls in the user's distinct jobs use fixture 0,0,0 with a fixed region. For parts
  that move, the PatMax-fixtured hybrid is still the default.

## Layout recipe (hybrid, classification)

```json
"settings": [
  {"name": "SearchRegion", "label": "Where to look for the part", "type": "region", "x": 300, "y": 400, "w": 1800, "h": 1200},
  {"name": "PartModel", "label": "Part pattern", "type": "composite_region", "shapes": [{"shape": "rect", "x": 900, "y": 800, "w": 400, "h": 300}]},
  {"name": "TrainPart", "label": "Train the part pattern on this image", "type": "button", "caption": "Train part", "build_trigger": true},
  {"name": "MinConfidence", "label": "Lowest classifier confidence that counts", "type": "float", "min": 0, "max": 100, "value": 70},
  {"name": "CollectSamples", "label": "Collect training images (tick only while loading images)", "type": "checkbox", "checked": false}
],
"steps": [
  {"title": "LOCATE THE PART", "rows": [
    {"name": "Model", "label": "Part pattern", "formula": "TrainPatMaxRedLine($A$0,0,0,0,0,0,100,100,0,0,{PartModel},0,0,1,1,0,0,20,{TrainPart},0,0,0)"},
    {"name": "Find", "label": "Find the part", "formula": "FindPatMaxRedLine($A$0,0,0,0,0,0,100,100,0,0,{SearchRegion},{Model},1,50,0,1,0,0,-30,30,100,100,70,0,60,{TimeLimitMs},0)", "timed": true},
    {"name": "Window", "label": "Area the classifier looks at (follows the part)", "region": {"x": 980, "y": 860, "w": 240, "h": 180,
      "fixture": ["GetX({Find},0)", "GetY({Find},0)", "GetAngle({Find},0)"], "fixture_at": [1100, 950, 0]}}
  ]},
  {"title": "CLASSIFY", "rows": [
    {"name": "Classifier", "label": "Edge AI classifier (trained from the labelled images)", "formula": "EdgeAIClassify($A$0,0,0,0,GetX({Window}),GetY({Window}),GetWidth({Window}),GetHeight({Window}),GetAngle({Window}),{CollectSamples},1,{MinConfidence},0)", "timed": true,
     "note": "Trained with edge_ai_train from the labelled training images; Model Health should be high."}
  ]}
],
"results": [
  {"name": "Class", "label": "Class found (error until trained)", "formula": "GetClassLabel({Classifier},0)"},
  {"name": "ClassText", "label": "Class found (empty until trained)", "formula": "ErrFree({Class})"},
  {"name": "Pass", "label": "Part is the expected class", "formula": "Exact({ClassText},\"OK\")", "pass": true},
  {"name": "Confidence", "label": "Classifier confidence", "formula": "GetScore({Classifier},0)", "unit": "%"},
  {"name": "ModelHealth", "label": "Model health (train more if low)", "formula": "GetModelHealth({Classifier})"}
]
```

"OK" stands for the good class exactly as named in the Train tab. `ErrFree` takes a cell, never a formula
(`ErrFree(Exact(...))` is refused at paste), so the class text gets its own cell first. `GetPassed(tool)` is what Cognex's Classify snippet
uses, but the user's own cells never use it. The layout checkbox (`CollectSamples`, a CheckBox cell) works as the Collect
Samples switch: `edge_ai_train` ticks and unticks it (checked on the emulator, 2026-10-15).

## Training workflow with the connector

1. `image_sets`: pick a training set that covers every class and variation (5-10 images per class to start), keep the
   rest as the test set. For anomaly detection, train on good parts plus at least one NG.
2. Build the job (`import_to_vision_suite`). Untrained Edge AI cells show an error until they are trained: allow them in
   `verify` (`max_errors` = the AI cells plus the results that read them) and say so.
3. **Classifier:** `edge_ai_train` trains the EdgeAIClassify cell from the labelled training images on the emulator,
   the way an engineer does it, one class at a time: the class's images go into Record/Playback, Collect Samples is
   ticked on frame 1 (an unsaved edit; that run collects frame 1) and Next collects the rest, the box is unticked,
   then the property sheet's Images tab labels the new images (one image selected, Ctrl+A, the class, Apply Label) and
   OK keeps them. Missing classes are added first (Train tab, Add Class). The job is saved once at the end and the
   counts per class and Model Health are reported. Run `dry_run=true` first; pass `classes={label: class name}` when
   the image-set labels are not the classifier's class names (for example `{"good": "FORWARD"}`). After a stop or a
   crash, `only=['<class>'] collect=false` labels the images already collected. The filmstrip holds only so many
   frames (62 images of 5 MP): a larger class is collected in batches of what it holds, and the result gives collected
   against asked per class.
   **Several identical classifiers** (one per slot or row): train one, then `edge_ai_train cell=<it>
   copy_to=['J342', 'J343:J345']` copies it with Vision Suite's own Copy and Paste. The samples, labels and model go
   along (they are data files inside the job, which a JSON paste cannot carry) and relative references move with the
   paste, so each copy reads its own row's region; the job is saved once and each copy is checked in the saved file.
   `copy_to` alone copies a classifier that is already trained, without training it again.
4. **Segment and anomaly tools** are trained by the user in Vision Suite: `vision_suite_filmstrip images='train'` loads
   the training images, then the property sheet (segment: an embedded web view the connector cannot drive) takes the
   painted defects or OK/NG labels; train and repeat until Model Health is high. Explain this step by step.
5. Save in Vision Suite, then `vision_suite_run_images images='train'`, and `images='test'` once at the end; report
   accuracy per class and the time.

Facts the training relies on (Vision Suite 3.1, In-Sight 26.2): the Images tab lists one row per class, "FORWARD 12
(6)" = 12 images in the row, 6 labelled, not in collection order; the unlabelled images sit in one list per row (the
class the tool guesses), and Ctrl+A selects one list (UI Automation multi-select does not work); labels are kept only
on OK. Walking the image grid again and again while the classifier retrains crashed the spreadsheet editor: recover
with `workspace_setup action='connect'` and Yes to "Break Existing Connection?" (classes and samples are kept, labels
not confirmed with OK are lost), and save a trained job right away.

## Speed

- Edge AI tools are usually the slowest cells, and how slow depends on the camera hardware: time them on the target
  camera, not the emulator, and report what each one adds to the total (`timed: true`, Profile Job). If the rules-based
  version meets the cycle time and the accuracy, keep it. Smaller regions and larger feature sizes (Segment) are faster.
- `SetJobTimeOut` does not interrupt an Edge AI tool. Guard it: compare `GetJobTimeOutRemaining(...)` with the tool's
  expected time in an `If`, and use it as the tool's enable.
- The first inspection after a restart, and after a run-time change of region size, is slower.

## Sources

- Installed In-Sight 26.2 help, EdgeAIClassify / EdgeAISegment / EdgeAIAnomalyDetect / EdgeAIRead topics (revision 26.2.0.88): parameters, outputs, training rules.
- spreadsheet-playbook and function-catalog cards (this library): when to use AI, getters, licensing, timing.
- The user's own jobs (search_jobs and a review of 101 exported jobs, anonymised): argument counts, result blocks,
  decision patterns and real formulas above.
- Application-engineering guidance from the user: rules first, Edge AI in a hybrid only where it makes the job simpler.
- WP_EdgeLearning (WPEL-EN-04-2023): training with few images.
