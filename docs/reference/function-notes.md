---
id: function-notes
title: Function notes measured in Vision Suite (where the help is unclear)
covers: FindLine, FindMultiLine, FindSegment, FindCurve, Caliper, InspectEdge, LineFromNPoints, CircleFromNPoints, EdgeAIClassify, GetClassLabel, Filter, GetThresh, GetPixelValue, SortBlobs, DetectBlobs, ExtractHistogram, Minimum, Maximum, ClockedMin, ClockedMax, ClockedSum, Accumulate, ShiftRegister, StoreData, TCPClient, refused paste, argument count, region direction, scan direction, edge arrow, edge polarity, Find By first, region angle clockwise, #ERR points, predicted class, copy a trained classifier
sources: tests on the In-Sight 26.2 emulator with Vision Suite (2026-10-20, 2026-10-21, 2026-11-10 and 2026-11-11); installed In-Sight 26.2 help (revision 26.2.0.88); edge-ai card
---
# Function notes measured in Vision Suite (where the help is unclear)

What the In-Sight 26.2 help leaves unclear or gets wrong for a few functions, measured in Vision Suite on the
emulator. `lookup_function` shows the sections that name a function under its help page. A section says when a fact
was measured on one tool only; for the others it gives what the help says and what to check.

## FindLine: region direction (measured)

- **The region's arrow is its X axis.** FindLine searches for the edge along +X, the way the arrow points, and returns
  a line that lies along the region's Y axis: the line's two endpoints span the region's Y extent (its Height). A
  120 x 6 region (Width 120, Height 6) found a vertical edge, endpoints 6 px apart at X 1940.8; a 6 x 120 region over
  the same edge found nothing.
- **Polarity is relative to the arrow:** 0 black-to-white means dark first, then light, going along +X; 1
  white-to-black; 2 either.
- **Find By 1 (first) is the first edge along the arrow**, 2 (last) the last one, 0 the best.
- **Size the region from that:** Width = how far to search across the edge, Height = how much of the edge to fit. For
  an edge that runs at angle a, set the region Angle to a + 90 so that the arrow crosses the edge, pointing from the
  side where the search should start.
- **Angles are positive clockwise on screen** (image Y points down): region Angle, fixture Theta and PatMax angles.
  Region X, Y is the region's origin corner, and the region rotates about that corner.
- The help describes the projection as scanned in the positive y-direction. That is the direction of the summing
  lines, not of the search: the test above is what the tool does.

## FindMultiLine, FindSegment, FindCurve, Caliper, InspectEdge: region direction (measured)

One test image (640 x 480: a bright bar 100 px wide across X, another across Y, a bright disc), each tool's region laid
along X and along Y over the same edges, in Vision Suite on the 26.2 emulator (2026-11-11). Angles and origin as for
FindLine: region Angle positive clockwise on screen, X, Y the origin corner.

| Tool | Scans along | Edges run along | What was found |
|---|---|---|---|
| FindLine | region X (the arrow) | region Y | (above) |
| FindMultiLine | region X | region Y | a 200 x 20 region across the vertical bar: both edges, x 299.5 and 399.5, from y 90 to 110, in scan order; score +100 for dark-to-light along X, -100 for light-to-dark. The same region 20 x 200 found none |
| FindSegment | region X | region Y | the bar as one segment, edges at x 299.5 and 399.5, PairDistance 100, score 100. The help says Height lies along X: it does not, Width does, as for every other tool (the 20 x 200 region found nothing) |
| Caliper | region X | region Y | edge pair (Edge Mode 1, first edge dark-to-light, second light-to-dark, Distance 100): the pair's first edge at x 300, from y 90 to 110, contrast +140. Single edges (Edge Mode 0) found nothing as pasted: their scoring methods live in the cell's state, which a paste without state leaves empty, so set them in its property sheet |
| FindCurve | region Y | region X (arcs, the region's curve) | over the horizontal bar with Curve 10: the light-to-dark edge near y 380, score -26.6 (negative is light-to-dark along +Y), centre of curvature on the +Y side. With the region's long side across the edge (Curve 10, vertical bar), and on the disc, it found nothing |
| InspectEdge | region Y, in each caliper | region X | calipers step along region X (caliper 0 at 15 px, then every Repeat Offset 15), each as tall as the region: GetCaliperWidth is the region's Height, GetCaliperHeight the caliper size, GetCaliperAngle 0. Over the vertical bar's edge nothing is found; over the horizontal bar InspectEdgePosition found y 380 in every caliper |

So FindLine, FindMultiLine, FindSegment and Caliper look across the region's long side (Width along X, the arrow),
while FindCurve and InspectEdge look along its Y: for those two, lay the region with the edge running along X.

## LineFromNPoints, CircleFromNPoints: points and #ERR

- **Any number of points:** Image, then X, Y pairs (two or more for a line, three or more for a circle), then Show.
  The help's syntax line lists three points with "Point X 1" twice; the validator accepts any number of pairs.
- **One #ERR point makes the whole fit #ERR** (LineFromNPoints in 26.2, measured: "Error in input arguments" as soon
  as one of 8 PatMax results was missing, and every PointToLine fed by the fit failed too; with all 8 found it worked).
  The help's "two or more valid points" reads as if invalid points were skipped; they are not. CircleFromNPoints was
  not tested: guard its points the same way.
- **Guard each point** before the fit: give it a value that is always valid, e.g. a table column
  `If(<found>, <X>, <X of row 0>)` and the same for Y. A repeated point counts twice in the fit, so it pulls the line
  slightly unless the points lie on one line; count the real points in a cell of their own and report it.
- **Read table rows with `{cell:Table/Head/N}`** in a layout design, e.g.
  `LineFromNPoints($A$0,{cell:Fits/Fit X/0},{cell:Fits/Fit Y/0},{cell:Fits/Fit X/1},{cell:Fits/Fit Y/1},...,1)`: the
  addresses follow the table when the layout grows (design-files guide).

## EdgeAIClassify, ViDiELClassify, GetClassLabel: the result table

- **The result table is ranked.** Row 0 is the predicted class: `GetClassLabel(cell,0)` is the class and
  `GetScore(cell,0)` its score; index 1 is the runner-up, and so on. Cognex's Classify snippet and the user's jobs name
  the `GetClassLabel(cell,0)` cell PredictedClass. Compare it with `Exact(label,"OK")`, as the user's jobs do.
- **One classifier cell per region.** A classifier judges one region. For several regions (several slots, sides or
  places on the part) use several EdgeAIClassify cells, each with its own region, and combine their results, e.g.
  `And` over each cell's `Exact(GetClassLabel(cell,0),"OK")`.
- **A trained classifier can be copied in Vision Suite with its samples.** Copy the trained cell in the spreadsheet and
  paste it into the other cells: the copy keeps the collected images, their labels and the classes, so identical
  classifiers for other regions need no new labelling. Then change each copy's region. Relative references in the
  formula move with the paste: anchor shared cells ($A$0, the Collect Samples box). A design's paste cannot carry
  trained data (it lives in data files of the job), so this is a Vision Suite step, after `edge_ai_train` has trained
  the first cell.

## Argument forms Vision Suite refuses (measured)

A paste of one of these is refused with "WebException: NotFound" and names no cell. The dry run reports them as errors.

| Function | Takes | Refused |
|---|---|---|
| `GetPixelValue` | `(Image, Fixture X, Y, Theta, Point X, Point Y)`, six arguments, X before Y | the help's `(Image, Fixture, Point)`, also with a Point cell |
| `SortBlobs` | `(Blobs, Number to Sort, Sort By, Fixture X, Y, Theta, Show)` | a Point or Fixture cell in the fixture's place |
| `DetectBlobs` | 20 arguments, with External Region (0 for none) | 19 arguments (no External Region), as older jobs hold it |
| `ExtractHistogram` | 12 arguments, with External Region | 11 arguments |
| `Minimum`, `Maximum`, `ClockedMin`, `ClockedMax`, `ClockedSum` | `(Event, Value, Reset, Preset)` | three arguments: the Preset is not optional |
| `StoreData` | `(Event, Data, Number of Steps, Reset)` | a fifth argument |

A Preset outside the help's range is accepted as it is (`Maximum(...,-16777217)` shows -16777217).

**TCPClient Packet Type (measured Online against a listener on the PC):** Packet 0 sent `P0` + CR LF and 5 sent `P5`
+ its terminator, on every trigger. With Packet 4 or 6 the cell gives a Device and no #ERR, but the client never
connects and nothing is sent. A FormatOutputBuffer buffer written with WriteDevice went out as the terminator alone
(CR LF, or `#`): send text, built with Stringf.

## Registers: which value they read (measured)

Five triggers on a counter (`Count`, 0 before the first) and on a constant 7, registers in the cells beside them:

| Register | Counter at 5 | Constant 7 | Reads |
|---|---|---|---|
| `Maximum` / `Minimum` | 5 / 1 | 7 / 7 | this image's value |
| `Accumulate` | 15 | 35 | this image's value |
| `ShiftRegister`, `GetValue(SR,0)` / `(SR,1)` | 5 / 4 | 7 / 7 | this image's value; index 0 is the newest |
| `ClockedMax` / `ClockedMin` | 4 / 0 | 7 / 7 | the value from before this trigger: one image behind |
| `ClockedSum` | 10 | 35 | the value from before this trigger |

The help words Maximum and Minimum as reading the value before it is updated and ClockedMax and ClockedMin as after:
Vision Suite does the opposite, as it does for Accumulate and ClockedSum (which the help itself notes). On the first
image a register one image behind reads what the cell held when the job was saved.

## Filter: what each type does (measured)

Two test images, 1,355 pixel and result values compared; the bench gives the same values for all of them except the two
noted under SortBlobs.

- **An even Kernel Rows or Columns is #ERR for every type**, also the ones that do not use the kernel ("The Kernel
  Columns parameter must be an odd number."). Kernel Rows is the height, Kernel Columns the width.
- **0 Binarize, Auto Threshold:** the threshold between the two groups of grey levels in the region (Otsu's; 128 on an
  even ramp). `GetThresh` returns the Threshold parameter, also when the automatic one decides.
- **13 Greyscale Distance:** the distance from the level on either side of it. Auto Threshold uses the automatic Binarize
  threshold of the region, not its mean. `GetThresh` is #ERR on this type, and on Sharpen.
- **10, 11, 12 Gradients:** the difference of the two neighbours, so a step of 100 grey levels reads 100 on both sides
  of it. 11 Horizontal is bright on horizontal edges (the neighbours above and below), 12 Vertical on vertical edges,
  10 Full is the larger of the two (not their sum or length).
- **5 Edge Magnitude:** a dilation minus an erosion with the kernel.
- **14 High Pass:** (pixel - local mean, rounded) shifted right by one, plus 128: the same form as Local Median
  Normalization (18) with the mean in place of the median. 19 Low Pass is the rounded local mean.
- **23 Sharpen:** pixel + Gain x (pixel - smoothed pixel), the smoothed value rounded first. Smoothness is the reach in
  pixels: 1 is 1-6-1 over 8 along rows and columns, 2 is 1-4-6-4-1 over 16, 3 reaches three pixels and 4 four. The
  Threshold changed nothing (0, 40 and 255 gave the same picture), nor did Auto Threshold.
- **24 Stretch:** Min to 0 and Max to 255, rounded down. **2 Clip** clamps to Min and Max.
- **25 Threshold Range:** from Min to Max, both included, a pixel keeps its value and the rest turns white (255). With
  Auto Threshold the band turns black (0) instead. With Min above Max the two colours swap: the rest black, the band
  kept (or white with Auto Threshold).
- **22 Optical Density:** 100 x log(255) - 100 x log(pixel), as the help writes it.
- There is no type 16: the cell shows an image but everything that reads it is #ERR.

## SortBlobs (measured)

Seven blobs sorted from a fixture at (320, 240), also turned 30 degrees, and two rows of blob pairs:

- **0 Y, 1 X:** the signed coordinate along the fixture's axis, small to large.
- **2 Angle:** 0 to 360 from the fixture's Y axis towards its X axis, small to large.
- **3 Angular Distance:** the same angle as -180 to 180, by its absolute value. From the Y axis, not the X axis the help
  names.
- **4 Distance:** from the fixture's origin, nearest first.
- **5 Grid Y, 6 Grid X:** rows (columns) first, then along them. Two blobs share a row or column while they lie closer
  along that axis than the smaller one is wide: 5 px blobs 4 px apart did and 6 px apart did not; 21 px blobs did at
  16 px and not at 24 px; a 5 px blob 25 px from the centre of a 264 px one did not.
- **7 Width, 8 Height:** largest first. Blobs of equal width or height come out in an order of Vision Suite's own (not
  the incoming one), so do not rely on it; the bench keeps the incoming order there.
- **Number to Sort 0 gives one blob**, as 1 does. A Sort By outside 0 to 8 gives no blobs (`GetNFound` 0).
- **The fixture's Theta:** at 90 the fixture's X axis points up the image and its Y axis to the right: a blob's
  coordinates are x' = dx cos - dy sin and y' = dx sin + dy cos.

Curved regions (ExtractHistogram with Curve 360, 180, 90, -90 and 45) gave the bench's mean and counts, within 2 pixels
of 8,824 on the full ring.

## The bench's PatMax and histograms against a recorded run (measured)

The demo job run in Vision Suite on its ten images with `record=true` (about five minutes), then benched against the
recording:

- **Decision layer:** 2,627 of 2,627 cell values identical to Vision Suite's.
- **Rings found:** the same number on all ten images (24, and 23 where one is missing), and the same PASS or FAIL.
- **PatMax positions** (the bench's template match against FindPatMaxRedLine): 239 positions, mean difference 0.01 px,
  largest 0.2 px. Compared as sets per image: each finder lists what it found in its own order, so result 1 of one is
  not result 1 of the other (a job must not depend on that order).
- **Ring slices** (HistTailPercentage of 1,912 bent ExtractHistogram regions): mean difference 0.04 grey levels,
  largest 1.

These are synthetic rings on a clean background: real parts will be less exact, and PatMax scores are not compared.

## Sources

- Tests on the In-Sight 26.2 emulator (IS3905M) with Vision Suite: FindLine regions of 120 x 6 and 6 x 120 px over one
  vertical edge (2026-10-20); LineFromNPoints over 8 PatMax results with some missing (2026-10-20); copying a trained
  EdgeAIClassify cell to four more cells in Vision Suite (2026-10-21).
- Two check jobs on the In-Sight 26.2 emulator (IS2802M) with Vision Suite, 2026-11-10: synthetic 640 x 480 images
  (squares with holes and bars, ramps, a ring, one bright pixel, rows of blob pairs), 41 and 26 Filter cells read
  with GetPixelValue, SortBlobs with every Sort By, registers triggered five times, single cells pasted to see which
  forms are refused. The bench was run on the same designs and compared value by value.
- Installed In-Sight 26.2 help (revision 26.2.0.88): FindLine, FindMultiLine, FindSegment, FindCurve, Caliper,
  InspectEdge, LineFromNPoints and CircleFromNPoints topics.
- The edge-ai card (result tables and decision patterns in the user's jobs).
