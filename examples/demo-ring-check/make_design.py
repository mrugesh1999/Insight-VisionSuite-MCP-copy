"""Writes demo-ring-check.design.json: the demo job described with the connector's layout template.

The design is what Claude writes for a real job: plain settings, the Cognex tools step by step, the results, and two
tables (one row per ring, and the slice histograms behind it). The connector turns it into a styled In-Sight sheet.

    python make_design.py
"""
import json
import os

ANGLES = [0, 45, 90, 135, 180, 225, 270, 315]
slices = ",".join("{c:Slice %d}" % a for a in ANGLES)

design = {
    "start_from": "blank",
    "image": "images/demo_01_good.png",
    "save_as": "Demo-Ring-Check.jobx",
    "title": "Demo ring check",
    "about": ("Checks every ring in a tray image for gaps. Cognex PatMax RedLine finds each ring; its model is trained on one good ring "
              "inside this job. Each ring is cut into 8 slices and the job measures how bright each slice is (HistTailPercentage on "
              "ExtractHistogram). A ring FAILS when its dimmest slice is far darker than its brightest - a gap in the ring. Because the "
              "check compares slices of the same ring, it still works when the whole image is darker. The image PASSES when every ring "
              "found is complete. This demo uses synthetic images, so it can be shared freely."),
    "maintenance": ("- Stricter or looser: STEP 1 'FAIL if the dimmest slice < this % of the brightest' (default 40 %).\n"
                    "- Rings missed: lower the PatMax accept score or widen the search region.\n"
                    "- New ring type: show a good ring inside the training ring, set 'Train the ring model now?' to 1, then back to 0.\n"
                    "- After any change, run the test images again and compare with this report."),
    "legend": "Green circle = PASS, red = FAIL (gap in the ring). The PASS/FAIL line at the top-left of the image summarises the tray.",
    "layout": {
        "title": "DEMO RING CHECK   |   every ring in the tray checked for gaps   |   built by Claude with standard Cognex In-Sight tools",
        "notes": [
            "How it works:  PatMax finds every ring.  Each ring is cut into 8 slices.  A ring FAILS when one slice is far darker than the brightest one (a gap).",
            "Built from a blank job: every tool below is a standard Cognex In-Sight function.  Change only the yellow boxes."
        ],
        "settings": [
            {"name": "SliceTopPct", "label": "Slice level: top % of a slice's pixels", "min": 1, "max": 50, "value": 5, "unit": "%"},
            {"name": "FailBelowPct", "label": "FAIL if the dimmest slice < this % of the brightest", "min": 5, "max": 95, "value": 40, "unit": "%"},
            {"name": "ShowSlices", "label": "Show the 8 slice boxes?  (1 = yes)", "min": 0, "max": 1, "value": 0},
            {"name": "RegionLeft", "label": "Search region: left edge", "min": 0, "max": 4096, "value": 0, "unit": "x px"},
            {"name": "RegionTop", "label": "Search region: top edge", "min": 0, "max": 3000, "value": 0, "unit": "y px"},
            {"name": "RegionRight", "label": "Search region: right edge", "min": 0, "max": 4096, "value": 4096, "unit": "x px"},
            {"name": "RegionBottom", "label": "Search region: bottom edge", "min": 0, "max": 3000, "value": 3000, "unit": "y px"},
            {"name": "AcceptScore", "label": "PatMax accept score", "min": 10, "max": 100, "value": 50},
            {"name": "TrainModel", "label": "Train the ring model now?  (1 = yes)", "min": 0, "max": 1, "value": 1, "after_build": 0}
        ],
        "speed": {"time_limit_ms": 10000},
        "results": [
            {"name": "Pass", "pass": True, "label": "INSPECTION RESULT  (1 = PASS)", "formula": "({RingsFound}>0)&&({RingsFail}<1)"},
            {"name": "RingsFound", "label": "Rings found", "formula": "GetNFound({FindRings})"},
            {"name": "RingsFail", "label": "Rings with a gap  (FAIL, red)", "formula": "Sum({first:Rings/FAIL?}:{last:Rings/FAIL?})"},
            {"name": "ModelTrained", "label": "Ring model trained?  (1 = yes)", "formula": "{Model_Trained}"}
        ],
        "steps": [
            {"title": "FIND THE RINGS  (Cognex PatMax RedLine)", "rows": [
                {"name": "TrainRing", "label": "Training ring (1 good ring)",
                 "formula": "Annulus($A$0,0,0,0,560,780,62,132,0)",
                 "note": "Ring-shaped area the ring model is taught on: ring 1 of demo_01_good.png (x 560, y 780)."},
                {"name": "RingModel", "label": "Ring model (PatMax)",
                 "formula": "TrainPatMaxRedLine($A$0,0,0,0,0,0,440,320,0,0,{TrainRing},0,0,1,1,4,1,20,{TrainModel},0,0,0)",
                 "note": "Learns the ring inside the training ring. To retrain: show a good ring there, set 'Train' to 1, then back to 0."},
                {"name": "Model_Trained", "label": "Model trained?  (1 = yes)", "formula": "GetTrained({RingModel})"},
                {"name": "FindRings", "label": "Find all rings (PatMax)", "timed": True,
                 "formula": "FindPatMaxRedLine($A$0,0,0,0,{RegionLeft},{RegionTop},{RegionRight}-{RegionLeft},{RegionBottom}-{RegionTop},0,0,0,{RingModel},30,{AcceptScore},0,1,0,0,0,0,100,100,25,0,60,5000,0)",
                 "note": "Searches the region (settings) for up to 30 rings."}
            ]}
        ],
        "banner": {
            "details": "FormatString(\"%.0f rings  |  %.0f FAIL  |  %.0f ms\",{RingsFound},{RingsFail},{Speed_TotalMs})",
            "rotated_setting": True, "rotated_default": False
        },
        "tables": [
            {"name": "Rings", "rows": 30, "timed": True, "timed_column": "Dim %", "timed_label": "Measure 8 slices per ring",
             "title": "CHECK EACH RING  (one row per ring, up to 30)      Slices:  0 = right,  90 = bottom,  180 = left,  270 = top",
             "columns": (
                 [{"head": "Ring #", "formula": "{i}"},
                  {"head": "Found?", "formula": "{c:Ring #}<{RingsFound}"},
                  {"head": "X", "formula": "GetX({FindRings},{c:Ring #})", "enable": "{c:Found?}", "decimals": 1},
                  {"head": "Y", "formula": "GetY({FindRings},{c:Ring #})", "enable": "{c:Found?}", "decimals": 1}] +
                 [{"head": "Slice %d" % a, "formula": "HistTailPercentage({c:Slices/%d},{SliceTopPct})" % a, "enable": "{c:Found?}"} for a in ANGLES] +
                 [{"head": "Brightest", "formula": "Max(%s)" % slices, "enable": "{c:Found?}"},
                  {"head": "Dimmest", "formula": "Min(%s)" % slices, "enable": "{c:Found?}"},
                  {"head": "Dim %", "formula": "Round(100*{c:Dimmest}/Max({c:Brightest},1))", "enable": "{c:Found?}"},
                  {"head": "Code", "formula": "If({c:Found?},If(CountError({c:Brightest},{c:Dim %})>0,1,If(Sum(ErrFree({c:Dim %}))<{FailBelowPct},1,0)),2)"},
                  {"head": "Result", "formula": "Choose({c:Code},\"PASS\",\"FAIL\",\"-\")", "style": "bold"},
                  {"head": "FAIL?", "formula": "{c:Code}==1"},
                  {"head": "Circle", "formula": "PlotCircle($A$0,{c:X},{c:Y},125,{c:Result},Choose({c:Code},0x32CD32,0xFF0000,0x9A9A9A),1)",
                   "enable": "{c:Found?}", "style": "grey"}])},
            {"name": "Slices", "rows": 30, "step": False,
             "title": "ENGINE ROOM  -  one brightness histogram per slice (70-120 px from the ring centre, 60 px wide).  No need to edit.",
             "columns": (
                 [{"head": "Ring #", "formula": "{c:Rings/Ring #}"}] +
                 [{"head": str(a), "formula": "ExtractHistogram($A$0,{c:Rings/X},{c:Rings/Y},%d,70,-30,50,60,0,0,0,{ShowSlices})" % a,
                   "enable": "{c:Rings/Found?}"} for a in ANGLES])}
        ]
    },
    "verify": {"trained_cell": "{Model_Trained}", "max_errors": 0, "expect": {"Result_RingsFound": [24, 24]}}
}

out = os.path.join(os.path.dirname(os.path.abspath(__file__)), "demo-ring-check.design.json")
with open(out, "w", encoding="utf-8") as f:
    json.dump(design, f, indent=2)
print("wrote", out)
