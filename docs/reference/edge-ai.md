---
id: edge-ai
title: Edge AI inspections in In-Sight spreadsheet jobs
covers: EdgeAIClassify, EdgeAISegment, EdgeAIAnomalyDetect, EdgeAIRead, GetClassLabel, GetScore, GetPassed, GetModelHealth, GetAnomalyScore, GetOutputMask, licence dongle, training workflow, hybrid PatMax + Edge AI
sources: installed In-Sight 26.2 help (EdgeAI* topics, revision 26.2.0.88, 2026-08-08); spreadsheet-playbook and function-catalog cards; the user's jobs (EdgeAIClassify 28 uses, EdgeAISegment 3, EdgeAIAnomalyDetect 4); WP_EdgeLearning (WPEL-EN-04-2023)
---
# Edge AI inspections in In-Sight spreadsheet jobs

Edge AI tools learn from labelled example images instead of hand-tuned rules. Use them where rules struggle: high
part-to-part variation, cosmetic or texture defects, deformable parts, appearance classes, and applications where
tuning rules would take long and still leave escapes. Keep rule-based tools for gauging, precise position, counting
clean objects and code reading: they are faster, deterministic and need no licence.

## Choose the approach

| Situation | Best tool | Why |
|---|---|---|
| Is it the right part, variant, orientation or colour, with subtle cues | EdgeAIClassify | learns the look of each class from a few labelled images per class |
| Find and outline scratches, stains, cracks, missing coating, foreign material | EdgeAISegment | pixel masks per painted class; the mask feeds blob or histogram tools for size limits |
| Anything that differs from good parts, unknown defect types | EdgeAIAnomalyDetect | trained mostly on good parts (at least 2 OK and 1 NG) |
| Text on difficult backgrounds or varying fonts | EdgeAIRead | pre-trained models read without font training |
| Clean, high-contrast features with fixed geometry | rule-based (PatMax RedLine, blob, edge, histogram) | microseconds to milliseconds, numbers with traceable limits |

A strong default is the **hybrid**: locate the part with PatMax RedLine, put a small region on it that follows the
fixture, and run the Edge AI tool only inside that region. Small fixtured regions are faster and more robust.

## Licence (check first)

- The camera needs the Edge AI tools in its toolset (part numbers ending -SA include them; -SR are rule-based only).
- The **PC emulator needs a CodeMeter licence** for Edge AI: the USB licence key, or a cloud credential file in
  CodeMeter Control Center. The Quick Start panel and `workspace_setup` status show whether the USB key is plugged in.
- Without it, EdgeAI* cells show errors in the emulator. Tell the user, and either build the rule-based version, or
  build the AI job with the AI step clearly marked "needs the licence key" and test it on the camera.

## Exact formulas (26.2)

Region arguments are image or fixture coordinates; with an EditRegion control pass its values and fixture 0,0,0:

```text
EdgeAIClassify($A$0,0,0,0,GetX({Window}),GetY({Window}),GetWidth({Window}),GetHeight({Window}),GetAngle({Window}),<classes>,<unclassified>,<confidence 70>,<show>)   13 args
EdgeAIAnomalyDetect($A$0,0,0,0,X,Y,Width,Height,Angle,AnomalyThreshold,Show)                                         11 args
EdgeAISegment($A$0,0,0,0,X,Y,Width,Height,Angle,FeatureSize 16|32|64|128,Threshold,Show)                              12 args
```

Real uses from the user's jobs: `EdgeAIClassify($A$0,0,0,0,0,0,2448,2048,0,H14,1,70,0)`,
`EdgeAIAnomalyDetect($A$0,0,0,0,14,1247.333,2426.667,116.667,0,50,0)`, `EdgeAISegment($A$0,0,0,0,0,0,2448,2048,0,32,50,0)`.
Always run `lookup_function` for the exact meaning of the classifier's 10th to 12th arguments before writing them.
Show: 0 hidden unless the cell is selected, 1 results, 2 input and results.

Results to read (Result_* cells): `GetClassLabel(tool)`, `GetScore(tool)`, `GetPassed(tool)`, `GetModelHealth(tool)`
(train until it is high), `GetIsUnclassified(tool)`, `GetAnomalyScore(tool,0)`, `GetAnomalyThreshold(tool)`,
`GetOutputMask(segment,"Scratch")` (an image: run DetectBlobs or ExtractHistogram on it for size limits).

## Layout recipe (hybrid, classification)

```json
"settings": [
  {"name": "SearchRegion", "label": "Where to look for the part", "type": "region", "x": 300, "y": 400, "w": 1800, "h": 1200},
  {"name": "PartModel", "label": "Part pattern", "type": "composite_region", "shapes": [{"shape": "rect", "x": 900, "y": 800, "w": 400, "h": 300}]},
  {"name": "TrainPart", "label": "Train the part pattern on this image", "type": "button", "caption": "Train part", "build_trigger": true},
  {"name": "MinConfidence", "label": "Lowest classifier confidence that counts", "type": "float", "min": 0, "max": 100, "value": 70}
],
"steps": [
  {"title": "LOCATE THE PART", "rows": [
    {"name": "Model", "label": "Part pattern", "formula": "TrainPatMaxRedLine($A$0,0,0,0,0,0,100,100,0,0,{PartModel},0,0,1,1,0,0,20,{TrainPart},0,0,0)"},
    {"name": "Find", "label": "Find the part", "formula": "FindPatMaxRedLine($A$0,0,0,0,0,0,100,100,0,0,{SearchRegion},{Model},1,50,0,1,0,0,-30,30,100,100,70,0,60,{TimeLimitMs},0)", "timed": true},
    {"name": "Window", "label": "Area the classifier looks at (follows the part)", "region": {"x": 980, "y": 860, "w": 240, "h": 180,
      "fixture": ["GetX({Find},0)", "GetY({Find},0)", "GetAngle({Find},0)"], "fixture_at": [1100, 950, 0]}}
  ]},
  {"title": "CLASSIFY", "rows": [
    {"name": "Classifier", "label": "Edge AI classifier (train it in Vision Suite)", "formula": "EdgeAIClassify($A$0,0,0,0,GetX({Window}),GetY({Window}),GetWidth({Window}),GetHeight({Window}),GetAngle({Window}),<see lookup_function>,1,{MinConfidence},0)", "timed": true,
     "note": "Property sheet: add the training images, label each class, train until Model Health is high."}
  ]}
],
"results": [
  {"name": "Pass", "label": "Part is the expected class", "formula": "If(ErrFree(GetPassed({Classifier})),GetPassed({Classifier}),0)", "pass": true},
  {"name": "Class", "label": "Class found", "formula": "GetClassLabel({Classifier})"},
  {"name": "Confidence", "label": "Classifier confidence", "formula": "GetScore({Classifier})", "unit": "%"},
  {"name": "ModelHealth", "label": "Model health (train more if low)", "formula": "GetModelHealth({Classifier})"}
]
```

## Training workflow with the connector

1. `image_sets`: pick a training set that covers every class and variation (5-10 images per class to start), keep the
   rest as the test set. For anomaly detection, train on good parts plus at least one NG.
2. Build the job (`import_to_vision_suite`). Untrained Edge AI cells show an error until they are trained: allow them in
   `verify` (`max_errors` = the AI cells plus the results that read them) and say so.
3. `vision_suite_filmstrip images='train'` loads the training images into Record/Playback.
4. The user trains in Vision Suite: select the Edge AI cell, open its property sheet, add the filmstrip images, label
   each one (class, painted defect, OK/NG), train, and repeat until Model Health is high. Explain this step by step;
   training is interactive and cannot be pasted.
5. Save in Vision Suite, then `vision_suite_run_images images='test'` and report accuracy per class and the time.

## Speed

- Edge AI tools are usually the slowest cells: time them on the target camera, not the emulator. Smaller regions and
  larger feature sizes (Segment) are faster.
- `SetJobTimeOut` does not interrupt an Edge AI tool. Guard it: compare `GetJobTimeOutRemaining(...)` with the tool's
  expected time in an `If`, and use it as the tool's enable.
- The first inspection after a restart, and after a run-time change of region size, is slower.

## Sources

- Installed In-Sight 26.2 help, EdgeAIClassify / EdgeAISegment / EdgeAIAnomalyDetect / EdgeAIRead topics (revision 26.2.0.88): parameters, outputs, training rules.
- spreadsheet-playbook and function-catalog cards (this library): when to use AI, getters, licensing, timing.
- The user's own jobs (search_jobs): argument counts and real formulas above.
- WP_EdgeLearning (WPEL-EN-04-2023): training with few images.
