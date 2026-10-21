---
id: function-notes
title: Function notes measured in Vision Suite (where the help is unclear)
covers: FindLine, FindMultiLine, FindSegment, FindCurve, Caliper, InspectEdge, LineFromNPoints, CircleFromNPoints, EdgeAIClassify, GetClassLabel, region direction, scan direction, edge arrow, edge polarity, Find By first, region angle clockwise, #ERR points, predicted class, copy a trained classifier
sources: tests on the In-Sight 26.2 emulator with Vision Suite (2026-10-20 and 2026-10-21); installed In-Sight 26.2 help (revision 26.2.0.88); edge-ai card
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

## FindMultiLine, FindSegment, FindCurve, Caliper, InspectEdge: region direction

Only FindLine was measured. What applies to these tools:

- **Every edge region has an arrow, its scan direction.** The help gives polarity relative to the scan direction
  (FindCurve, Caliper), and Find By "first" means first along it. Look at the arrow on the image before trusting a
  polarity or a "first".
- **Angles and origin as for FindLine:** region Angle positive clockwise on screen; X, Y is the origin corner.
- **FindMultiLine:** its help uses the same words as FindLine's (positive y-direction), so expect FindLine's
  convention: arrow = region X, lines along region Y. Not measured: check one test image first.
- **FindSegment:** its help sums pixel values along the region's x-direction, which would put its scan along region Y,
  the other way round from FindLine. Not measured: check the arrow on a test image before sizing the region.
- **FindCurve:** its help words the scan the way FindLine's does (concentric arcs scanned in the region's
  x-direction), and for FindLine that wording describes the summing lines, not the search. Not measured: check the arrow
  on a test image.
- **Caliper:** the help asks for the scan direction to point towards the first edge to find; edge positions and
  polarities of the edge model are along that direction.
- **InspectEdge:** the help draws the search direction of each caliper as a dashed yellow line; Height is the length
  analysed along that direction.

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

## Sources

- Tests on the In-Sight 26.2 emulator (IS3905M) with Vision Suite: FindLine regions of 120 x 6 and 6 x 120 px over one
  vertical edge (2026-10-20); LineFromNPoints over 8 PatMax results with some missing (2026-10-20); copying a trained
  EdgeAIClassify cell to four more cells in Vision Suite (2026-10-21).
- Installed In-Sight 26.2 help (revision 26.2.0.88): FindLine, FindMultiLine, FindSegment, FindCurve, Caliper,
  InspectEdge, LineFromNPoints and CircleFromNPoints topics.
- The edge-ai card (result tables and decision patterns in the user's jobs).
