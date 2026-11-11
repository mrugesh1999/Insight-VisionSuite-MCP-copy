---
id: function-catalog
title: In-Sight 26.2 spreadsheet function catalog
covers: all spreadsheet functions by category
sources: Vision Suite 25.2 spreadsheet help on docs.cognex.com, read 2026-11-03 (Filter types and parameters); installed In-Sight 26.2 help read through the connector on 2026-11-05 (Filter, SortBlobs, TCPClient); installed In-Sight 26.2 help (Help_InSight revision 26.2.0.88 and Help_InSight3D); the user's job library
---
# In-Sight 26.2 spreadsheet function catalog

Every spreadsheet function documented in the In-Sight 26.2 help installed with Vision Suite, grouped the way the help's
In-Sight Toolbox groups them. One line per function: name, then what it does. Vision Data Access (VDA) getters are
listed under the tool whose structure they read. The 3D (In-Sight L38) functions from the separate 3D help are at the
end. Use `lookup_function` for the full parameter list and `search_jobs` for the argument order the user actually uses.

Notes that apply everywhere:

- Index arguments are zero-based. Angles are in degrees. Image coordinates: X right, Y down, angle clockwise.
- Most vision tools take `Image, Fixture X, Fixture Y, Fixture Theta, Region X, Y, Width, Height, Angle[, Curve]` first.
  Tools marked [ER] also take an External Region cell that replaces Fixture and Region (see the playbook card). The
  colour training functions (TrainMatchColor, TrainExtractColor) take an External Region but no fixture or region numbers.
- [licence] = needs the Edge AI licence on the camera; in the PC emulator Edge AI needs a CodeMeter licence (USB
  dongle, or a Cloud Credential File imported into CodeMeter with internet access).
- New jobs target firmware 26.2 or newer and use the EdgeAI* names. The ViDiEL* names (ViDiELClassify, ViDiELSegment,
  ViDiELRead, ViDiELAnomalyDetect) are the pre-26.1 legacy: same arguments, found only in the user's jobs saved on
  24.4-25.3 firmware. Read them in old jobs; do not write them in new ones.
- Usage notes come from the user's own Vision Suite jobs (101 exported jobs, 85 with cells, firmware 24.2-26.2),
  excluding jobs built by this connector and their Claude-* copies. Counts in brackets are calls in those jobs. One
  family of 18-19 near-identical jobs inflates job counts, so the number of independent applications (families, about
  61-64 in 85 jobs) is the better guide. Most widespread across independent applications: GetX/GetY (70 jobs, about 46
  families), GetScore (68, about 45), GetAngle (63, about 40), CheckBox (51, about 30), GetClassLabel (27, about 26),
  TrainPatMaxRedLine/FindPatMaxRedLine (44, about 22), If (42, about 21), Status (40, about 20). Most calls: If 989,
  ListBox 985, Status 722, Power 673, Switch 666; about 60-65% of the ListBox, Status, Power and Switch calls come from
  that one family's I/O snippet. Argument counts that never vary in real calls: TrainPatMaxRedLine 22,
  FindPatMaxRedLine 27, ExtractHistogram 12, DetectBlobs 20, FindLine 17, FindCircle 14, Filter 19, InspectEdge 20,
  InspectEdgeForDefect 34, InspectEdgePosition 14, EditRegion 10, EditCompositeRegion 11, MatchColor 14, PlotString 8,
  PlotLine 10, Status 7.
- Where the help's syntax line and the user's jobs disagree (WriteImage, WriteData, WriteDiscrete, TransFixtureToPixel,
  GetClock, Button), the entry gives the form the jobs store. `lookup_function` prints the help's syntax line.

## Vision tools - Edge AI [licence]

- EdgeAIAnomalyDetect - deep-learning anomaly detector trained on images labelled OK and NG (at least 2 OK and 1 NG); flags unexpected defects; outputs label, anomaly score and output mask. Expects fixtured input images.
- EdgeAIClassify - deep-learning classifier: assigns the region to one of the classes you define and label; optional unclassified (outlier) detection; confidence threshold default 70.
- EdgeAIRead - deep-learning OCR; User-Trained or Pre-Trained (v1 Standard, v2 Standard default, v2 Complete) models; variable, fixed or flexible fielding.
- EdgeAISegment - deep-learning pixel segmentation of defects or features you paint per class (label at least 5 images per class); feature size 16/32/64/128; GPU on In-Sight 6900 when trained on the controller.
- ViDiELAnomalyDetect - pre-26.1 name of EdgeAIAnomalyDetect (legacy jobs only).
- ViDiELClassify - pre-26.1 name of EdgeAIClassify (legacy jobs only).
- ViDiELRead - pre-26.1 name of EdgeAIRead (legacy jobs only).
- ViDiELSegment - pre-26.1 name of EdgeAISegment (legacy jobs only).

Argument lists used in real jobs (the legacy ViDiEL names take the same arguments):

- `EdgeAIClassify(Image, FixX, FixY, FixTheta, X, Y, Width, Height, Angle, CollectSamples, UnclassifiedDetection, ConfidenceThreshold, Show)` - 13 arguments (46 of 46 calls). The classes are defined in the property sheet, not in the formula. CollectSamples is a cell holding `CheckBox("Collect Samples")`, ticked only while loading training images and 0 in a saved job; confidence 70 in 41 of 45 calls.
- `EdgeAISegment(Image, FixX, FixY, FixTheta, X, Y, Width, Height, Angle, FeatureSize, ConfidenceThreshold, Show)` - 12 arguments (14 of 14). FeatureSize 16, 32, 64 or 128 seen; threshold 50.
- `EdgeAIAnomalyDetect(Image, FixX, FixY, FixTheta, X, Y, Width, Height, Angle, AnomalyThreshold, Show)` - 11 arguments (4 of 4).
- EdgeAIRead: the 26.2 help table lists 13 settings `(Image, FixX, FixY, FixTheta, X, Y, Width, Height, Angle, TrainingMode, CharacterFindThreshold, ExternalCharacterSize, Show)`, and the three legacy ViDiELRead calls use 13 (`...,2,50,"",0`). Cognex's 26.1-era sample job TimeoutForELTool uses 16. Copy the formula from a job saved by the target firmware (search_jobs) or insert the tool in Vision Suite.
- Result table kept in 20 real jobs: `GetModelHealth(T)`, `GetNClasses(T)`, `GetIsUnclassified(T)`, then one row per class index i with `GetClassLabel(T,i)`, `GetNImages(T,i)` and `GetScore(T,i)`. Index 0 is the predicted class. Decide with `Exact(LabelCell,"<label>")` (the user's own cells) or `GetPassed(T)` (Cognex's Classify snippet).

### Edge AI vision data access

- GetAnomalyDetectScoreMap(EdgeAIAnomalyDetect) - score map image of the anomaly detector.
- GetAnomalyScore(EdgeAIAnomalyDetect[, Index]) - non-negative anomaly score. Every real call passes only the tool cell (the help prints the Index form).
- GetAnomalyThreshold(EdgeAIAnomalyDetect) - anomaly threshold in use (score above it is NG).
- GetClassLabel(EdgeAI tool, [Index], [Mode]) - class label; `GetClassLabel(tool,0)` is the predicted class. The help marks Index optional, but the user's jobs always pass it. On an anomaly detector `GetClassLabel(tool,0,1)` gives "OK"/"NG".
- GetIsUnclassified - unclassified (outlier) flag of EdgeAIClassify when Unclassified Detection is on.
- GetModelHealth(EdgeAI tool) - model health 0 to 100; keep labelling until it is high.
- GetNClasses(EdgeAIClassify) - number of classes.
- GetNImages(EdgeAIClassify, [Index], [Mode]) - number of images per class (Index -2 = unlabelled images, as Vision Suite's result table uses).
- GetPassed(EdgeAI tool, [Index]) - 1 pass, 0 fail.
- GetScore(EdgeAI tool, [Index1], [Index2]) - confidence score 0 to 100; `GetScore(tool,0)` is the confidence of the predicted class.
- GetOutputMask(EdgeAISegment, ClassName) - mask image of the pixels predicted as that class (class names from `GetClassLabel(tool,i)`), usable by blob or histogram tools. Usually followed by `DetectBlobs(mask, same fixture and region, 0, 0, 10, 0, 1, 1, 0, 50, 2000000, Show)` (28 of 32 mask blob cells in the user's jobs). `GetOutputMask(EdgeAIAnomalyDetect)` with one argument returns the anomaly mask image (4 cells in two jobs); the help lists an Output Mask output for the anomaly tool but no syntax.
- GetScoreMap(EdgeAISegment) - score map image.
- GetCharacterHeight(EdgeAIRead) / GetCharacterWidth(EdgeAIRead) - character size in use.
- GetFieldingPattern(EdgeAIRead) - name of the fixed fielding pattern that matched.
- GetFlexibleFieldingScore(EdgeAIRead) - score 0 to 100 of the flexible fielding result.
- GetAngle / GetHeight / GetWidth / GetX / GetY (EdgeAIRead, [Index]) - pose and size of a found character.

## Advanced AI

- OneVision - links the camera to a OneVision (cloud-trained) project: collects images and runs the exported toolchain in the sheet.
- GetImageFolder(OneVision) - folder of the collected images.
- GetNumImages(OneVision) - number of collected images.
- GetOneVisionToolResult(OneVision, ToolName) - result object of one tool of the toolchain.
- GetOneVisionView(ToolResult, ViewName) - one view of a tool result (26.2 help). A working 26.1 job uses `GetOneVisionToolView(ResultCell, 0)` (view index) instead, which is not in the 26.2 help; confirm the name with lookup_function on the target firmware. Read a view's outputs with `GetProperty(view,"<property>")`.
- OneVision as used in that job: `OneVision(Image, FixX, FixY, FixTheta, X, Y, Width, Height, Angle, CheckBoxCell, ButtonCell, 0, 0, 0)` (14 arguments), then `GetOneVisionToolResult(OneVisionCell,"<tool>")` and the view getter above.
- GetOneVisionOutputMask(View, ClassName, Show) - binarised mask of the blobs of one class in a view.
- Toolchain, GetToolchainToolResult, GetToolchainView - older names seen in the user's jobs for the OneVision functions (not in the 26.2 help).

## Vision tools - bead

- TrainBead - finds and trains a bead (glue, sealant) path and its width and position as a baseline.
- InspectBead - inspects a trained bead for width, position, gaps and coverage defects.
- GetBeadColor(BeadFind) - bead polarity (0 dark on light, 1 light on dark).
- GetBeadContrastThreshold(BeadFind) - computed contrast threshold.
- GetBeadCount(BeadFind) - number of bead path candidates found.
- GetBeadEdgeOffset(BeadFind, [Caliper], [Edge]) - edge offset from the path.
- GetBeadEnclosed(BeadFind) - 1 if the path is a closed loop.
- GetBeadExtremeWidth(BeadFind, [Extreme]) - caliper index of minimum or maximum width.
- GetBeadNumPoints(BeadFind) - number of path points.
- GetBeadPoint(BeadFind, [Index], [Dimension]) - X or Y of a path point.
- GetBeadSearchWidth(BeadFind) - half search width in pixels.
- GetBeadSelected(BeadFind) - index of the selected path.
- GetBeadTrained(BeadFind) - 1 when the path is trained.
- GetBeadWidth(BeadFind, [Caliper]) - bead width at a caliper or on average.
- GetNumCalipers(BeadFind or BeadInspect) - number of calipers along the bead.
- GetBeadDefectArea(BeadInspect, [Index], [Type]) - area change of a defect against the trained bead.
- GetBeadDefectBoundAngle / GetBeadDefectBoundCol / GetBeadDefectBoundHigh / GetBeadDefectBoundRow / GetBeadDefectBoundWide (BeadInspect, [Index]) - bounding box of a defect.
- GetBeadDefectCaliperIndex(BeadInspect, [Index], [Type]) - first or last caliper of a defect.
- GetBeadDefectCol / GetBeadDefectRow (BeadInspect, [Index], [Type]) - X or Y of a defect.
- GetBeadDefectContrast(BeadInspect, [Index], [Type], [Edge]) - contrast statistics of a defect.
- GetBeadDefectCount(BeadInspect, [Type]) - number of defects, optionally of one type (pass if 0).
- GetBeadDefectCoverage / GetBeadDefectEdgeOffset / GetBeadDefectLength / GetBeadDefectStep / GetBeadDefectType / GetBeadDefectWidth (BeadInspect, [Index] ...) - per-defect coverage, offset, length, step change, type and width statistics.
- GetBeadCaliperContrast / GetBeadCaliperCoverage / GetBeadCaliperEdgeOffset / GetBeadCaliperMax / GetBeadCaliperMin / GetBeadCaliperStep / GetBeadCaliperWidth (BeadInspect, ...) - statistics over a caliper range (Max and Min return the caliper index of the extreme).
- GetTotalArea(BeadInspect) - total bead area in pixels.
- ShowBeadCaliperGraphic(BeadInspect, ...) - shows region or edge graphics for a caliper range.

## Vision tools - blob

- DetectBlobs [ER] - thresholds a region and returns connected blobs filtered by colour and area. Syntax (all 20 arguments: Vision Suite refuses the paste without External Region, 0 for none): Image, Fixture(3), Region(6), External Region, Number to Sort (0 all, 1-4096), Threshold (-1 auto), Fill Holes, Boundary Blobs, Color: Blob (0 black, 1 white, 2 either), Color: Background (0 black, 1 white), Area Min, Area Max, Show.
- FindBlobs - scores and filters the blobs of a Blobs structure against weighted ideal values.
- SortBlobs(Blobs, Number to Sort, Sort By, Fixture X, Y, Theta, Show) - sorts blobs by position or property relative to a fixture (seven arguments; a Point or Fixture cell in the fixture's place is refused). Number to Sort 1-4096 (0 gives one blob). Sort By, as measured in Vision Suite (function-notes card): 0 Y (default) and 1 X from small to large, 2 Angle (0-360 from the fixture's Y axis towards its X axis), 3 Angular Distance (that angle as -180 to 180, by its absolute value), 4 Distance from its origin, 5 Grid Y (rows, then X), 6 Grid X (columns, then Y; blobs closer along the axis than the smaller one is wide share a row or column), 7 Width and 8 Height from the largest (equal ones in no dependable order). Grid Y / Grid X return #ERR on a calibrated (world) image.
- GetAngle(Blobs, [Index]) - blob angle about its centre of mass.
- GetArea(Blobs, [Index]) - blob area in pixels.
- GetColor(Blobs, [Index]) - blob colour (0 black, 1 white).
- GetElongation(Blobs, Index) - elongation (shape) value.
- GetHeight / GetWidth (Blobs, [Index]) - blob bounding size in pixels.
- GetHoles(Blobs, [Index]) - number of holes.
- GetMaxX / GetMaxXY / GetMaxY / GetMaxYX / GetMinX / GetMinXY / GetMinY / GetMinYX (Blobs, [Index]) - extreme points of the blob.
- GetNFound(Blobs) - number of blobs found.
- GetPerimeter(Blobs, [Index]) - perimeter in pixels.
- GetPolygon(Blobs, Index, [Show]) - blob outline as a Polygon usable as an External Region.
- GetScore(Blobs, [Index]) - blob score 0 to 100 (after FindBlobs).
- GetSpread(Blobs, [Index]) - spread value.
- GetThresh(Blobs) - threshold used (-1 means automatic).
- GetX / GetY (Blobs, [Index]) - centre of mass.

## Vision tools - colour (colour cameras and colour emulators)

- TrainMatchColor(Image, TrainEvent, ExternalRegion, ColorName, DarkerLimit, LighterLimit) - colour library for MatchColor. Colours are trained in the property sheet and stored in the cell. All real calls have 6 arguments, e.g. `TrainMatchColor($A$0,0,0,"",1,1)`. There are no fixture or region numbers; the External Region is argument 3.
- MatchColor [ER] (Image, FixX, FixY, FixTheta, X, Y, Width, Height, Angle, Curve, ExternalRegion, MatchColorLib, ColorSpace, Show) - tells which trained colour the region matches, with scores and distances; 14 arguments (13 of 13 real calls); ColorSpace 0 RGB, 1 HSI.
- TrainExtractColor - colour models for ExtractColor. No fixture or region numbers; the help puts the External Region 2nd (Image, External Region, Event, Train Procedure, ...). The one real call has 14 arguments while the help table lists 11, so copy a working formula (search_jobs) or insert the function in Vision Suite instead of writing it from the table.
- ExtractColor [ER] - finds and optionally counts the pixels that match colour models; can output an image.
- Colorize - false-colours a greyscale image with the 3D height palette.
- GreyscaleDistance - converts a colour region to greyscale by Euclidean distance to a chosen RGB or HSI colour (white = match); more flexible than ColorToGreyscaleFilter (page exists but is not in the help contents).
- ColorToGreyscaleFilter - converts a colour region to greyscale by one channel: R, G, B, hue, saturation, intensity, luminance and similar (listed under Image).
- ExtractColorHistogram - colour histogram of a region (listed under Histogram).
- GetActiveMatchClrColorName(Colors, Index) - name of an active colour.
- GetBlue / GetGreen / GetRed (Colors) - average RGB component in the region.
- GetHue / GetSaturation / GetIntensity (Colors) - average HSI component in the region.
- GetColorLibraryName(Color structure) - library name or source TrainMatchColor.
- GetConfidenceScore(Colors) - confidence that the best match is right (gap between best and second best).
- GetMatchClrColorByRank(Colors, Rank) - index of the colour at a rank (0 best).
- GetMatchClrColorState(Colors, Name) - enabled state of a colour.
- GetMatchClrDistByIndex / GetMatchClrDistByName (Colors, ...) - colour distance.
- GetMatchClrScoreByIndex / GetMatchClrScoreByName (Colors, ...) - colour match score.
- GetNActiveMatchClrColors(MatchColorLib) - number of active colours.
- GetNTrainMatchClrColors(MatchColorLib) - number of trained colours.
- GetTrainMatchClrColorName(MatchColorLib, Index) - name of a trained colour.
- GetNTrainExtClrModels(ExtractColorLib) - number of colour models.
- GetTrainExtClrModelName(ExtractColorLib, Index) - name of a colour model.
- GetActiveExtClrModelName / GetExtClrModelByRank / GetPixelCountByIndex / GetOverallPixelCount (ExtractColor) - active model names, ranking and pixel counts of ExtractColor.
- SetMatchClrColorState(Colors, Enable, Name...) - enables or disables colours of MatchColor at run time (button-driven).

## Vision tools - edge

- Caliper - finds single edges or edge pairs across a rectangle (widths, positions, spacing) with scoring rules. Syntax (help): Image, Fixture(3), Region(6, with Curve), Edge Mode, Number to Find (default 1), Minimum Contrast, Thresh: Accept, Edge Width, Edge: First, Edge: Second, Edge: Distance, Show (19 arguments); Edge Mode with Edge: First, Second and Distance is the edge model (polarity, position, spacing). It scans along the region's X axis, edges running along Y (measured, function-notes card); single edges need scoring methods set in its property sheet (a pasted Caliper without them finds none). The bench leaves it to a Vision Suite recording.
- FindCircle - finds one circular edge in an annulus (centre and radius). Syntax: Image, Fixture(3), Annulus(X, Y, Inner, Outer), Polarity, Find By, Accept Thresh, Normalize Score, Edge Width, Show.
- FindCircleMinMax - measures circularity of a circular edge (min, max and sdev of radii); not for locating.
- FindCurve - finds one circular arc edge in a curved region.
- FindLine - finds one straight edge in a region. Syntax: Image, Fixture(3), Region(6), Polarity (0 black-to-white, 1 white-to-black, 2 either), Find By (0 best, 1 first, 2 last), Accept Thresh (default 25), Normalize Score, Angle Range (0-10), Edge Width, Show. The edge is searched along the region's X axis (its arrow) and the line found runs along region Y (measured; function-notes card).
- FindMultiLine - finds several straight edges in a region.
- FindSegment - finds an edge pair and its arc distance in a region.
- PairDistance - distance between two indexed edges of an Edge structure.
- PairEdges - pairs edges within a tolerance (even and odd indices).
- PairMaxDistance / PairMeanDistance / PairMinDistance / PairSDevDistance - statistics of edge-pair distances.
- PairsToEdges - converts edge pairs back to single (averaged) edges.
- SortEdges - sorts edges by a criterion.
- GetAngle(Edges, [Index]) - edge angle.
- GetContrast(Edges) - average edge contrast (FindCircleMinMax).
- GetEdgeDistance(Edges, [Index]) - edge-pair width from Caliper.
- GetMax / GetMin / GetSDev (Edges) - deviation radii from FindCircleMinMax.
- GetNFound(Edges) - number of edges found.
- GetPosition(Edges, [Index]) - position along the region.
- GetRadius(Edges, [Index]) - radius of a found circle or arc.
- GetScore(Edges, [Index]) - edge score (sign = polarity).
- GetX / GetY (Edges, [Index1], [Index2]) - edge point or end point.

## Vision tools - histogram

- ExtractHistogram [ER] - greyscale histogram of a region; the base of most brightness checks. Syntax: Image, Fixture X, Y, Theta, Region X, Y, Width, Height, Angle, Curve, External Region, Show.
- Default result table: when ExtractHistogram is inserted, Vision Suite adds `HistThresh(H,0,255)`, `HistContrast(H,0,255)`, `HistCount(H,0,Thresh-1)` (dark count), `HistCount(H,Thresh,255)` (bright count) and `HistMean(H,0,255)`. The user's own jobs keep this table and decide on these values. ExtractHistogram is in 27 of them, from about 7 independent applications (19 of the 27 are one near-identical job family, and one job holds 320 of the 424 calls). HistTailPercentage and HistHeadPercentage appear in no job the user built.
- ExtractColorHistogram - colour histogram of a region (12 arguments); the Hist* functions read it (HSI values differ from MatchColor, which averages pixels first).
- HistContrast(Hist, First, Last) - difference of mean above and below the optimum threshold, 0 to 255.
- HistCount(Hist, First, Last) - number of pixels between two grey levels (dark or bright pixel count).
- HistHead(Hist, ...) - smallest grey level present.
- HistHeadPercentage(Hist, Percentage, ...) - grey level below which the given percentage of pixels lie (robust minimum).
- HistMax(Hist, ...) - most frequent grey level (mode).
- HistMean(Hist, FirstBin, LastBin[, Channel]) - mean level. On an ExtractColorHistogram result, Channel selects 0 R, 1 G, 2 B, 3 H, 4 S or 5 I (ExtractColorHistogram help page; 45 calls in two colour jobs). The HistMean help page lists only the first three.
- HistMin(Hist, ...) - least frequent grey level.
- HistSDev(Hist, ...) - standard deviation of grey levels (texture or uniformity).
- HistSum(Hist, ...) - sum of grey levels.
- HistSumSquare(Hist, ...) - sum of squared grey levels.
- HistTail(Hist, ...) - largest grey level present.
- HistTailPercentage(Hist, Percentage, ...) - grey level above which the given percentage of pixels lie (robust maximum).
- HistThresh(Hist, First, Last) - optimum binary threshold of the region.
- GetArea(Hist, Index) - number of pixels in the histogram region.
- GetValue(Hist, Index) - pixel count in one bin.

## Vision tools - ID (1D and 2D codes)

- ReadIDMax - finds and decodes 1D and 2D codes (both at once), with optional quality verification. Its help page has no syntax line, and its argument count follows the firmware: 60 arguments in 26.2 jobs (the target), 58 in 25.1 and 52 in 24.4. Copy the whole formula from a job saved by the same firmware (search_jobs) or insert the tool in Vision Suite, then change only Image, the fixture and the region (arguments 1-9).
- ValidateIDData - validates decoded data against GS1 or MIL-STD-130 (UID) rules.
- TruCheckSettings - configures TruCheck (ISO 15415, 15416, 29158 grading) standards, aperture and light.
- TruCheckResults - extracts TruCheck grading results from a ReadIDMax set to TruCheck (SBG) verification (its help page also shows the internal name TruCheckIDVerification).
- TruCheckCalibration - holds the TruCheck calibration (RMax, RMin) from a calibration image.
- TruCheckReport - builds an HTML grading report (send with WriteData).
- GetAngle / GetHeight / GetWidth / GetX / GetY (IDMax, ...) - pose, size and corners of a symbol.
- GetCodeName(IDMax, [Index]) - symbology name.
- GetColor(IDMax, [Index]) - foreground colour of a 2D symbol.
- GetContrast / GetDecodability / GetDefect / GetECMin / GetModulation (IDMax, [Index]) - 1D verification metrics.
- GetDecoded(IDMax, Index) / GetFound(IDMax, Index) - 1 if the indexed symbol was found and decoded.
- GetErrorCode / GetErrorString (IDMax, [Index]) - decode failure diagnostics.
- GetErrorCount(IDMax, [Index]) - erroneous codewords in a 2D symbol.
- GetFormat(IDMax, [Index]) - 2D symbol format code (see GetFormat values page).
- GetGrade(IDMax, [Structure]) - overall verification grade (4 A to 0 F).
- GetGridCols / GetGridRows (IDMax, [Index]) - 2D symbol size in modules.
- GetGrowth / GetNonUniformity / GetUnusedEC / GetResolution (IDMax, [Index]) - 2D verification metrics.
- GetLearned / GetLearnedGridCol / GetLearnedGridRow / GetLearnedSymbology (IDMax, ...) - trained symbol data.
- GetMirror(IDMax, [Index]) - 1 if mirrored.
- GetModuleSize(IDMax, [Index]) - module size of a 2D symbol.
- GetNumResults(IDMax) - number of decoded results.
- GetRawStream(IDMax, [Index]) - undecoded Code 128 stream.
- GetString(IDMax, [Index]) - decoded text.
- GetStringIDMax(IDMax, TranslationMode, [Index]) - decoded text with a chosen handling of non-printable characters.
- GetSymbologyIdentifier(IDMax, [Index]) - ISO 15424 symbology identifier.
- SetSymbolMinStringLength(IDMax, Symbology, MinLength) - sets the minimum string length for a symbology.
- TruCheckResults getters (TruCheckResults, [Index]): GetAlignmentPattern, GetAperture, GetAppStandardOverallCheck, GetBWGHorizontal, GetBWGVertical, GetCalibrationStatus, GetClockTrackHorizontal, GetClockTrackRight, GetClockTrackTop, GetClockTrackVertical, GetCodeOnImageDescription, GetCodewordValue, GetCodewordErasure, GetCodewordError, GetCodewordsData, GetCodewordsTotal, GetContrastUniformity, GetDataFormatCheck, GetDataFormatData, GetDataFormatFields, GetDataFormatIdentifier, GetDataFormatName, GetDataMaskPattern, GetECI, GetEncodedCharacterCount, GetErrorCapacityUsed, GetErrorCorrectionBudget, GetErrorCorrectionLevel, GetErrorCorrectionType, GetErrorsCorrected, GetGrade, GetGradeAG, GetGradeANU, GetGradeCC, GetGradeCMOD, GetGradeDCD, GetGradeDDG, GetGradeDEC, GetGradeDEF, GetGradeEDGE, GetGradeFIB, GetGradeFPD, GetGradeGNU, GetGradeMinEC, GetGradeMOD, GetGradeMR, GetGradeQZ, GetGradeRM, GetGradeSC, GetGradeUEC, GetGradeVIB, GetInspectionZoneHeight, GetISOFormalGrade, GetLighting, GetLowerLeftPattern, GetLSideBottom, GetLSideLeft, GetMagnification, GetNominalXDimension, GetPixelsPerModule, GetQuietZoneBottom, GetQuietZoneLeft, GetQuietZoneRight, GetQuietZoneTop, GetSymbologyName, GetTransitionRatioRight, GetTransitionRatioTop, GetUpperLeftPattern, GetUpperRightPattern, GetValueANU, GetValueCC, GetValueDCD, GetValueDEC, GetValueDEF, GetValueEDGE, GetValueGNU, GetValueMinEC, GetValueMOD, GetValueQZ, GetValueSC, GetValueUEC, GetWavelength, IsCalibrated - individual ISO grades, values and symbol facts (GetGrade* = grade 0-4, GetValue* = measured value).
- IDValidate getters (IDValid, [Index]): GetAIDescription, GetCAGECode, GetCAGECodeID, GetDataFormat, GetDiagnosticCode, GetDiagnosticString, GetFieldData, GetFieldIdentifier, GetGTIN, GetGTINID, GetInvalidDataLength, GetInvalidDataPosition, GetNumDataFormats, GetNumFields, GetPartNum, GetPartNumID, GetSerialNum, GetSerialNumID, GetUID, GetUIDID, GetValid - parsed GS1 or UID fields and validity.

## Vision tools - image (filters and image processing)

- Filter - image enhancement in a region; returns a new image. Syntax seen in all user jobs (19 arguments): Image, Fixture X, Y, Theta, Region X, Y, Width, Height, Angle, Filter Type, Kernel Rows, Kernel Columns, Auto Threshold, Threshold, Min, Max, Gain, Smoothness, Show. Filter types: 0 Binarize, 1 Bottom Hat, 2 Clip, 3 Close, 4 Dilate, 5 Edge Magnitude, 6 Equalize, 7 Erode, 8 Fill Dark Holes, 9 Fill Light Holes, 10 Gradient Full, 11 Gradient Horizontal, 12 Gradient Vertical, 13 Greyscale Distance, 14 High Pass, 15 Invert, 17 Local Median, 18 Local Median Normalization, 19 Low Pass, 20 Max (Top Hat/Bottom Hat), 21 Open, 22 Optical Density, 23 Sharpen, 24 Stretch, 25 Threshold Range, 26 Top Hat. Kernels 1-25, odd, unweighted. From the Filter help: Binarize with Auto Threshold computes the level from the region's grey values (pixels at or above it are white); Greyscale Distance outputs each pixel's distance from the threshold (100 at threshold 25 gives 75) and its Auto Threshold is the region's mean; Fill Dark Holes turns dark pixels surrounded by light ones light (Fill Light Holes the reverse); Local Median Normalization subtracts the local median, shifts the result right by one and adds 128; Optical Density inverts the pixel values on a logarithmic scale; Gain (0-10, default 1) and Smoothness (1-4, default 1, the width of a Gaussian) apply to Sharpen only; Threshold, Min and Max default to 128. When the type comes from a ListBox, map the list index to the type code with Switch, because there is no type 16: `Switch(idx,0,0,0,1,1,...,15,15,16,17,...,25,26)` (Vision Suite "Filter an Image" snippet). Kernel Rows (height) and Kernel Columns (width) are 1-25 (default 3) and must be odd for every type, or the cell is #ERR. What each type computes was measured in Vision Suite (function-notes card): 5 Edge Magnitude is a dilation minus an erosion; 10-12 gradients are the difference of the two neighbours (11 bright on horizontal edges, 12 on vertical ones, 10 the larger); 13 Greyscale Distance is the distance from the level on either side (Auto Threshold: the automatic Binarize threshold, not the mean); 14 High Pass is (pixel - local mean) shifted right by one plus 128, 18 the same with the median; 22 Optical Density is 100 log(255) - 100 log(pixel); 23 Sharpen adds Gain times the difference from a smoothing that reaches Smoothness pixels (its Threshold changed nothing); 24 Stretch maps Min to 0 and Max to 255, rounded down; 25 Threshold Range keeps a pixel from Min to Max and turns the rest white (the band black with Auto Threshold; colours swapped when Min > Max). GetThresh reads only a Binarize filter and returns its Threshold parameter.
- ColorToGreyscaleFilter - colour to greyscale by one colour channel (colour systems only).
- CompareImage - golden-template comparison: white pixels where the region differs from a trained template.
- ComputeImageSharpness - relative focus measure for focusing a lens.
- FindCircleDefects - binarises an annulus so non-circular or non-radial features show white; pixel counts via VDA.
- ImageMath - pixel arithmetic of two images: 0 Difference, 1 Subtract, 2 Add, 3 Max, 4 Min, 5 Average.
- ScaleColorImage - resamples a colour region: reduce, enlarge, unrotate or unbend.
- ScaleImage - resamples a greyscale region: reduce, enlarge, unrotate or unbend (also useful to straighten a curved region).
- Stitch - combines regions of several acquisitions into one image.
- GetArea(Image, [Index]) - pixels processed (FindCircleDefects).
- GetBrightPixelCount / GetDarkPixelCount (Image) - pixels above or below threshold (FindCircleDefects).
- GetHeight / GetWidth (Image, [Index]) - image size in pixels.
- GetImageBufferCount(Event) - image buffers in use.
- GetImageFileName(Image) - file name of the current image (A0 only); useful when testing from a folder.
- GetImageOverrunBufferCount(Event) - acquisitions lost for lack of buffers.
- GetPixelValue(Image, Fixture X, Y, Theta, Point X, Point Y) - grey value at a point given in the fixture's coordinates. Six arguments, X before Y: Vision Suite refuses the help's (Image, Fixture, Point) and a Point cell (function-notes card).
- GetRegion(Image) - region of an image function as a Region structure usable as an External Region.
- GetStitchComplete(Image) - 1 when stitching is complete.
- GetString(Image) - string sent by a primary camera with a network trigger.
- GetThresh(Image) - threshold used by Filter (Binarize, Greyscale Distance, Sharpen).
- GetX / GetY (Image, ...) - image origin coordinates.

## Vision tools - InspectEdge (edge defect analysis)

- InspectEdge [ER, also Path] - places an array of calipers along a region or path and extracts edges for the functions below.
- InspectEdgeForDefect - fits a line or circle to InspectEdge edges and reports defects and gaps (nicks, bumps, cracks).
- InspectEdgePosition - edge positions relative to a fit or the region, per caliper.
- InspectEdgeTrainBeadPath - traces the centre of an edge-based bead and makes a polyline path for InspectEdge.
- InspectEdgeWidth - analyses edge-pair widths along the calipers (gaps, width defects).
- GetCaliperAngle / GetCaliperHeight / GetCaliperWidth / GetCaliperX / GetCaliperY (InspectEdge, [Caliper]) - caliper geometry.
- GetDefectExtremumCaliper - caliper of a defect nearest or furthest from the fit.
- GetDefectFilterCount - number of defects filtered out.
- GetDefectGapBoundsAngle / GetDefectGapBoundsCurve / GetDefectGapBoundsHeight / GetDefectGapBoundsWidth / GetDefectGapBoundsX / GetDefectGapBoundsY - bounding rectangle of a defect or gap.
- GetDefectGapCaliperIndex - caliper where a defect or gap starts or ends.
- GetDefectGapCount - number of defects or gaps.
- GetDefectGapExtremumValue - largest or smallest defect or gap size, area or width.
- GetDefectGapValue - size, area or width of one or all defects or gaps.
- GetEdgeContrast / GetEdgeCount / GetEdgeScore - edge contrast, count and score per caliper.
- GetEdgeFromCenter / GetEdgeFromFit / GetEdgeFromRegion - edge distance from region centre, fit line or region border.
- GetEdgePairCount / GetEdgePairWidth / GetEdgePairX / GetEdgePairY - edge pairs per caliper (InspectEdgeWidth).
- GetEdgePosContrast / GetEdgePosFromCenter / GetEdgePosFromFit / GetEdgePosFromRegion / GetEdgePosScore / GetEdgePosX / GetEdgePosY - per-caliper results of InspectEdgePosition.
- GetEdgeX / GetEdgeY - edge coordinates in a caliper.
- GetExtremePoints / GetExtremePosPoints - caliper whose edge is furthest from the fit.
- GetExtremeWidth - caliper with thinnest or thickest width.
- GetFitEdgeAngle / GetFitEdgeCenterX / GetFitEdgeCenterY / GetFitEdgeRadius / GetFitEdgeX / GetFitEdgeY - fitted line or circle (InspectEdgeForDefect).
- GetFitEdgePosAngle / GetFitEdgePosCenterX / GetFitEdgePosCenterY / GetFitEdgePosRadius / GetFitEdgePosX / GetFitEdgePosY - fitted line or circle (InspectEdgePosition).
- GetIEFitError - error of the line or circle fit.
- GetNumCalipers / GetNumCalipersUsed - calipers in the region and calipers used in the fit.
- GetTotalCount - total results of an InspectEdge family function.
- GetWidth / GetWidthAverage / GetWidthStdDev - widths from InspectEdgeWidth.
- GetWidthCaliperCount / GetWidthCaliperExtremum / GetWidthCount / GetWidthThresholdCount / GetWidthThresholdExtremum / GetWidthTotalCaliperSize / GetWidthTotalDefectSize - width defect statistics.

## Vision tools - OCV/OCR

- OCRMax - reads or verifies text with a user-trained font; segmentation, fielding and diagnostics tabs. Keep the region off the image border (known crash issue).
- OCRMaxSettings - run-time access to OCRMax segmentation, classification and fielding settings.
- VerifyString(String, Field String, Field Definitions) - checks a string against a field pattern, pass or fail (listed under Text).
- GetAngle(OCRMax, [Index]) - text angle.
- GetChar(OCRMax, [Index1], [Index2]) - character read (Index2 1 = second choice).
- GetCharacterRegion(OCRMax, Index, Show) - rectangle around one character as a Region.
- GetCharConfused / GetCharFailedValidation / GetCharMisMatch (OCRMax, [Index]) - per-character or string flags.
- GetCharsTrained(OCRMax) - trained characters.
- GetFontName(OCRMax) - font name.
- GetHeight / GetWidth / GetSize / GetX / GetY (OCRMax or CharacterRegion, ...) - character geometry.
- GetIgnoredCharacters(OCRMax) - characters ignored by fielding.
- GetInternalSettings(OCRMax) - segmentation settings as a Settings structure for another OCRMax.
- GetNumCharTrainedInstances(OCRMax, Character) - trained instances of a character.
- GetPassed(OCRMax, [Index]) - pass status of a character or the whole string.
- GetScore(OCRMax, Index0, [Index1]) - character match score.
- GetString(OCRMax) - text read.

## Vision tools - pattern match

- TrainPatMaxRedLine [ER] - trains a PatMax RedLine geometric pattern from a region; about 1 MB per pattern. Syntax: Image, Fixture(3), Region(6), External Region, Origin Offset X, Offset Y, Auto Select Coarse, Auto Select Fine, Coarse Granularity (1-30, default 4), Fine Granularity (1-10, default 1), Feature Threshold (default 20), Train Event, Reuse Training Image, Timeout, Show. 22 arguments in every real call; PatMax always runs in image coordinates (fixture 0,0,0) in the user's jobs.
- FindPatMaxRedLine [ER] - finds trained patterns: position, angle, scale, score; 27 arguments in every real call. In the user's jobs Accept Threshold is 15-78 (most often 50 or 65) and Timeout mostly the 5000 ms default. Syntax: Image, Fixture(3), Region(6), External Region, Pattern, Number to Find (default 1), Accept Threshold (default 50), Ignore Polarity, Accuracy Mode (0 low and fast, 1 high), Clutter in Score, Contrast Threshold, Angle Start, Angle End (default -15 to 15), Scale Start, Scale End (default 100), XY Overlap (default 70), Use Coarse Percentage, Coarse Accept Percentage (default 60), Timeout (ms, default 5000), Show.
- SortPatterns - sorts found patterns by X, Y, angle or score relative to a fixture.
- GetAngle / GetX / GetY (Patterns, [Index]) - pose of a match.
- GetClutter(Patterns, [Index]) - features found that are not in the pattern.
- GetContrast(Patterns, [Index]) - relative contrast against the trained pattern (about 100 = same).
- GetCoverage(Patterns, [Index]) - percentage of pattern features found.
- GetFitError(Patterns, [Index]) - fit error.
- GetGranCoarse / GetGranFine (Patterns) - granularity chosen by training.
- GetInfoCode / GetInfoString (Patterns, [Index]) - diagnostics.
- GetNFound(Patterns) - number of matches (0 when nothing found; the tool does not error).
- GetOutsideArea / GetOutsideFeatures (Patterns, [Index]) - fraction of the match outside the search region.
- GetScale / GetScaleX / GetScaleY (Patterns, [Index]) - match size relative to the pattern.
- GetScore(Patterns, [Index]) - match score.
- GetTrained(Patterns) - 1 when trained.
- FindPatMaxPatterns, FindPatterns - In-Sight Explorer names mentioned only in comparisons; not 26.2 spreadsheet functions.

## Geometry - fit

- BoundingRectangle(Blobs, Index, Alignment, Theta, PadWidth, PadHeight, Show) - Region around one blob (Alignment 0 blob frame, 1 image frame at 0 deg, 2 the given Theta). GetX/GetY return the region origin corner in image coordinates, plus GetWidth, GetHeight and GetAngle. With TransFixtureToPixel it gives the other corners.
- CircleFromNPoints(Image, X0, Y0, X1, Y1, X2, Y2, ...) - best-fit circle through points.
- LineFromNPoints(Image, X0, Y0, X1, Y1, ...) - best-fit line through points (any number of X, Y pairs, then Show). One #ERR point makes the whole fit #ERR (measured in 26.2): guard each point first (function-notes card).
- SegmentFromLines(Image, line 1, line 2, Show) - average (mid) line of two lines.
- GetDistance(CircleFit or LineFit, [Index]) - distance of a point from the fit.
- GetMaxDist / GetMaxDistIndex (fit) - furthest point from the fit.
- GetNPointsUsed(CircleFit) / GetNPointUsed(LineFit) - points used.
- GetRadius(CircleFit) - fitted radius.
- GetSigma(CircleFit) - RMS distance of points to the circle.
- GetChi2(LineFit) - sum of squared distances to the line.
- GetX / GetY (fit, ...) - fitted centre or points.

## Geometry - measure

- BlobToBlob(Blobs0, Index0, Blobs1, Index1, Find By, Show) - minimum or maximum distance between two blob boundaries.
- BlobToLine(Blobs, Index, X0, Y0, X1, Y1, Find By, Show) - blob boundary to line distance.
- BlobToPoint(Blobs, Index, X, Y, Find By, Show) - blob boundary to point distance.
- BlobToRadian(Blobs, Index, X, Y, Find By, Show) - distance from a point to the blob boundary along an angle.
- CircleToCircle(Image, X, Y, R, X, Y, R, Show) - gap between circles (negative if one is inside the other).
- LineToCircle(Image, X0, Y0, X1, Y1, X, Y, R, Show) - minimum line to circle distance.
- LineToLine(Image, line 1, line 2, Show) - intersection point and angle, or distance if parallel.
- MidLineToMidLine(Image, line 1, line 2, Show) - distance between the midpoints of two segments.
- PointToCircle(Image, X, Y, X, Y, R, Show) - point to circle distance (negative inside).
- PointToLine(Image, X, Y, line, Show) - point to line distance.
- PointToPoint(Image, X, Y, X, Y, Show) - directed distance and angle between points, with graphics.
- PointToPointAngle(X, Y, X, Y) - angle between two points, no graphics.
- PointToPointDistance(X, Y, X, Y) - distance between two points, no graphics.
- GetAngle / GetDistance / GetNFound / GetX / GetY (Dist, ...) - results of a measure function.

## Graphics - controls (sheet and HMI inputs, interactive regions)

- Button(Name[, Event]) - push button, 1 while pressed; it raises an event on press and on release. Real jobs: `Button("Train")` / `Button("Reset")` with one argument (64 of 77 calls), `Button("...",-1)` (10), or a number such as 100, 101 or 32 (3; 32 is the Manual Acquire event code). The meaning of the second argument is inferred from the Event help; the help's syntax line shows it without brackets. Used as the Train Event of TrainPatMaxRedLine, the Reset of CountPassFail and the Reset of WriteImage.
- CheckBox(Name) - 0/1 check box.
- Dialog(Label, Title, AccessLevel, CellRange) - WebHMI dialog showing a cell range.
- EditAnnulus(Image, X, Y, Theta, Move, Size, Name, Show) - draggable ring region.
- EditCircle(Image, X, Y, Theta, Move, Size, Name, Show) - draggable circle region.
- EditCompositeRegion(Image, X, Y, Theta, AddSubregions, RemoveSubregions, EditSubregions, MoveEntireComposite, Rotate, Name, Show) - draggable region built from up to 32 add or subtract subregions (Region, Circle, Annulus, Polygon).
- EditFloat(Min, Max) - decimal number box.
- EditInt(Min, Max) - integer number box.
- EditLine(Image, X, Y, Theta, MovePoint0, MovePoint1, Name, Show) - draggable line.
- EditMaskedRegion(Image, X, Y, AddMasks, RemoveMasks, EditMasks, Move, Size, Rotate, Bend, Name, Show) - rectangle with masked (ignored) areas.
- EditMultiGraphics(Image, Name, ShowLabels, Control0, ...) - edits several shape controls at once.
- EditPassword(MaxLength) - masked text box.
- EditPoint(Image, X, Y, Theta, Move, Name, Show) - draggable point.
- EditPolygon(Image, X, Y, Theta, AddPoints, RemovePoints, MovePoints, MoveEntirePolygon, Scale, Rotate, Name, Show) - draggable polygon region.
- EditPolylinePath(Image, X, Y, Theta, AddPoints, RemovePoints, MovePoints, MoveEntirePolyline, Scale, Rotate, Name, Show) - draggable open path for InspectEdge.
- EditRegion(Image, X, Y, Theta, Move, Size, Rotate, Bend, Name, Show) - draggable rectangle (with curve).
- EditString(MaxLength) - text box.
- Jump(Label, Location) - link that jumps to a cell.
- ListBox(String0, String1, ...) - drop-down list returning the index.
- Wizard(Name, Mode, Dialog1, ...) - groups WebHMI dialogs into steps.
- GetString(ListBox or control) - text of the selected item or entered string.

## Graphics - displays

- ColorLabel(Name, ForeColor, BackColor) - coloured text label in the cell.
- MultiStatus(Value, StartBit, NumberOfBits, Reverse, Color0, Color1) - row of LEDs from bits.
- Status(Value, Label+, Label0, Label-, Color+, Color0, Color-) - LED showing positive, zero or negative. For a 0/1 pass cell Color+ shows pass and Color0 fail; the negative label only appears for values below 0. The user's jobs use `65280, 16711680, 16776960` (green, red, yellow) or `65280, 0x808080, 16711680`.

## Graphics - image (plots on the image)

- PlotArc(Image, CX, CY, SX, SY, EX, EY, Name, Color, Show) - arc.
- PlotCircle(Image, X, Y, Radius, Name, Color, Show) - circle.
- PlotCompositeRegion(Image, CompositeRegion, Name, Color, Show) - outline of a composite or masked region.
- PlotCross(Image, X, Y, Angle, Width, Height, Name, Color, Show) - cross.
- PlotData(Data) - plots graphics stored by StoreData (loops).
- PlotGraphics(Cell, OverrideColor, Color, ShowInput, ShowOutput, ShowExtra) - redraws another cell's graphics in a chosen colour.
- PlotImage - draws one image onto another.
- PlotLine(Image, X0, Y0, X1, Y1, Name, Color, Show, StartAdornment, EndAdornment) - line or arrow.
- PlotPoint(Image, X, Y, Name, Color, Show) - point crosshair.
- PlotPolygon(Image, Polygon, Name, Color, Show) - polygon outline.
- PlotRegion(Image, X, Y, Width, Height, Angle, Curve, Name, Color, Show) - rectangle outline.
- PlotString(Image, String, X, Y, Color, FontSize, Font, Show) - text on the image.

## Mathematics - logic

- And(V1, V2, ...) - 1 if all are non-zero.
- BitAnd / BitOr / BitXor (V1, V2, ...) - bitwise operations on 32-bit integers.
- BitNot(V) - bitwise inverse.
- If(Cond, A, B) - A if Cond is non-zero, else B (empty counts as 0).
- InRange(V, Start, End) - 1 if V is between Start and End (order free).
- InTolerance(Actual, Expected, Tolerance%, Margin) - 1 if Actual is within a relative tolerance of Expected.
- Not(V) - logical inverse.
- OneShot(V) - 1 only on a 0 to non-zero transition.
- Or(V1, V2, ...) - 1 if any is non-zero.

## Mathematics - lookup

- Choose(Index, V0, V1, ...) - picks the Index-th value, counting from 0.
- Column(Cell) - column number (A = 0).
- CountError(Cell or range, ...) - number of cells holding #ERR. A multi-column range over filled cells works in saved jobs (`counterror($B$42:$D$42)==0` in a Vision Suite block); over empty cells it was rejected by the paste (see the spreadsheet-primer).
- ErrFree(Cell or range) - turns #ERR into empty so errors stop propagating.
- MaxI / MinI (V0, V1, ...) - index of the largest or smallest value.
- NthMaxI / NthMinI (N, V0, ...) - index of the N-th largest or smallest value.
- Row(Cell) - row number (no dependency created).
- Switch(FindCase, Default, Case0, Value0, ...) - value of the first matching case.

## Mathematics - math

- Abs(V) - absolute value.
- Exp(V) - e to the power V.
- Int(V) - rounds down (same as RoundDown).
- Mod(A, B) - remainder.
- Power(Base, Exp) - power.
- Rand(Event) - random number 0 to 1 per event (must be alone in its cell).
- Round(V) - nearest integer.
- RoundDown(V) / RoundUp(V) - round down or up.
- Sqrt(V) - square root.
- Sum(V1, ...) - sum of values or ranges.
- Trunc(V) - truncates toward zero.

## Mathematics - operators

- Operators - `+ - * /`, comparisons `= == <> != > < >= <=`, logical `! && ||`.

## Mathematics - statistics

- Max / Min (V0, ...) - largest or smallest value.
- Mean(V0, ...) - average.
- NthMax / NthMin (N, V0, ...) - N-th largest or smallest value.
- SDev(V0, V1, ...) - standard deviation (N-1).
- SDevUnbiased(V0, V1, ...) - standard deviation (N).
- ComputeStats(Event, Value, Reset) - running statistics of a value over inspections.
- GetErrorCount / GetLatest / GetMax / GetMean / GetMin / GetNumSamples / GetRange / GetSDev / GetSum / GetVariance (Stats) - results of ComputeStats.

## Mathematics - trigonometry (degrees)

- ACos / ASin / ATan (V) - inverse trigonometry in degrees.
- ATan2(DY, DX) - angle of a vector, plus or minus 180.
- Cos / Sin / Tan (Angle) - trigonometry of an angle in degrees.
- Degrees(Radians) / Radians(Degrees) - unit conversion.

## Robotics string functions (vision-guided robotics)

- VGRProcessCommand(CommandString, Show) - executes VGR commands received from a robot.
- VGRCommandInfo(Event) - details of the command being processed.
- VGRDefinePart(PartID, ClearData, CalibID, X, Y, Angle, Score, Valid) - defines a part for alignment from one feature.
- VGRDefineMultiFeaturePart(...) - defines a part from two features.
- VGRDefinePartAdvanced(...) - defines a part with manual StepID and shuttling.
- VGRHandEyeCalibration(...) - hand-eye calibration settings and stored calibrations.
- GetReceivedID / GetReceivedIDType (VGRCommandInfo) - ID and ID type of the received command.
- GetPartTrained / GetMotionTrained / GetAssignedPartId / GetAssignedCalibId (VGRDefine*) - training state and IDs.
- GetNumOfCalibrated / GetCalibId / GetCalibrated / GetFovWidth / GetFovHeight / GetPixelSizeX / GetPixelSizeY / GetRmsImage2D / GetRmsHome2D (VgrHandEyeCalib, ...) - hand-eye calibration data and errors.

## Text functions

- Code(Text, [Index]) - Unicode code point of a character.
- Concatenate(A, B, ...) - joins strings (numbers converted).
- Exact(T1, T2) - 1 if identical (case-sensitive).
- Find(FindText, SrcText, [Start]) - position of a substring (case-sensitive).
- FormatString(Format, ...) - C-style formatted string, set up with the Format String dialog.
- Left(Text, N) / Right(Text, N) - leftmost or rightmost characters.
- Len(Text) - number of characters.
- Lower(Text) / Upper(Text) - case conversion.
- Mid(Text, Start, N) - substring.
- Replace(Src, Start, N, New) - replaces characters at a position.
- StrByte(Text, [Index]) - raw byte value.
- StrByteLen(Text) - number of bytes.
- Stringf(Format, ...) - C-style formatted string written by hand.
- Strtol(Text) - integer from decimal, hex (0x) or octal text.
- Substitute(Src, Old, New, [Instance]) - replaces occurrences of text.
- Token(Text, Delimiter, Instance) - field of a delimited string.
- Trim(Text) - removes leading, trailing and repeated spaces and control characters.
- Value(Text) - number from numeric text.
- VerifyString(String, FieldString, FieldDefinitions) - pass or fail check of a string format.

## Coordinate transforms - calibrate

- Calibrate(pixel and world point pairs, up to 32) - pixel to world transform from point pairs.
- CalibrateGrid - transform from a checkerboard or dot grid, including lens distortion.
- CalibrateImage(Image, Calib) - attaches a calibration to an image so tools report world units.
- CalibratePoints(CalibPoints, LensDistortion, Timeout) - transform with perspective and lens models from extracted points.
- ExtractCalibration(Image) - transform from the undistorted image of TransformImage.
- ExtractCalibrationPoints - finds checkerboard (with fiducial) grid points for CalibratePoints.
- TransformImage(Image, Calib, X, Y, Width, Height, ImageScale, ReferencePoint, Show) - removes distortion: an undistorted, world-scaled image.
- TransBlobsToWorld / TransEdgesToWorld / TransPatternsToWorld (Calib, Structure, Number) - converts results to world units.
- TransFixtureToWorld(Calib, Fixture, Show) - fixture to world units.
- TransIDToWorld(Calib, IDMax, Number) - code results to world units.
- TransInspEdgeDefectToWorld / TransInspEdgeWidthToWorld (Calib, structure) - InspectEdge results to world units.
- TransOCRMaxToWorld(Calib, OCRMax) - OCR results to world units.
- TransPixelToWorld(Image, Calib, X, Y, Show) - pixel point to world point.
- TransWorldToPixel(Image, Calib, X, Y, Show) - world point to pixel point.
- GetMaxError / GetMeanError (Calib) - expected mapping error in pixels.
- GetNFound(CalibPoints) - calibration points found.
- GetWorldUnits(Calib) - unit string (um, mm, cm, in).
- Note: results in world units cannot be used as a fixture or region input of another tool.

## Coordinate transforms - fixture

- TransBlobsToFixture(X, Y, Theta, Blobs, Number) - blobs into fixture coordinates.
- TransEdgesToFixture(X, Y, Theta, Edges, Number) - edges into fixture coordinates.
- TransFixtureToPixel(Image, FixtureX, FixtureY, FixtureTheta, PointX, PointY, Show) - point from fixture to image coordinates; returns a Point (read it with GetX/GetY). Every real call has 7 arguments with the image first and Show last, e.g. `TransFixtureToPixel($A$0,$B$11,$C$11,$F$11,$D$11,$E$11,0)` (20 calls, one job). The help's syntax line `(X, Y, Theta, X, Y, Number to Convert)` and its parameter table (Fixture X/Y/Theta, Point X/Y, Show) both leave out the Image argument.
- TransPatternsToFixture(X, Y, Theta, Patterns, Number) - patterns into fixture coordinates; with fixture 0,0,0 it turns found patterns into a Fixtures list.
- TransPixelToFixture(X, Y, Theta, X, Y, Show) - point from image to fixture coordinates (help syntax). Not used in any of the user's jobs; given TransFixtureToPixel's extra Image argument, check lookup_function and test it before relying on this argument list.

## Input/output

- AcquireImage() - the image acquisition, always in A0; also the main event for event parameters.
- ApplyAcquisitionSettings(ApplyImmediately, Value1, ...) - run-time acquisition override (exposure, light, etc.). The parameter each value sets is bound by dragging it from the AcquireImage property sheet and is kept in the cell state, not the formula; typed or pasted text has no binding (help), so leave it as a manual step in Vision Suite. Reading the first argument as Apply Immediately is inferred from the user's jobs.
- CombineOutputBuffers(Buffer1, ...) - merges several FormatOutputBuffer buffers into one packet (max 128 elements and 4,000 bytes).
- ReadDiscrete(Event, StartBit, NumberOfBits) - input word (decimal of the bits read). Start bit 1-3 and 1-3 bits on 2800/3800/3900, start 2-5 and 1-4 bits on 6900; not on L38. IN0 is the acquisition trigger, so inputs start at bit 1.
- WriteDiscrete(Event, StartBit, NumberOfBits, Value[, OverrideOutputDelay, OutputDelayMs]) - output word, Online only. Real jobs pass 4 arguments (37 of 38 calls), usually the packed value of the Cognex Outputs block: `WriteDiscrete($A$0,0,7,$W$67)` with `W67 = Sum($W$68:$W$83)` and one row per line `$V68*Power(2,$S68)`. Set the bit count to the model's limit. Start bit / bits max: 2800 6/7, 3800 5/6, 3900 5/6, 8900 3/4, 6900 15/16, L38 3/4. Each written line needs Signal Type = Programmed in Discrete I/O Settings. The help's syntax line shows only the first three parameters; its table and its example (`WriteDiscrete($A$0,0,4,$D$3,0,0)`) use six. OverrideOutputDelay works only when Output Delay is enabled in Discrete I/O Settings, otherwise #ERR; the one 6-argument call in the user's jobs caches #ERR, so the delay options are unproven.
- Event(Trigger) - spreadsheet event on a source: 0 acquisition missed, 1 acquisition job done, 3 autofocus complete, 22 network error, 32 manual acquire, 33 online/offline, 35 job loaded, 36 serial data, 100-107 discrete inputs (rising edge; `Event(101)` = IN1), 200-207 external (soft) events. Use events to sequence images (a different focus or exposure per image, started from a discrete input) or to toggle a cell's state; the inspection itself runs on `$A$0`.
- ExportData(Event, Storage, Host, User, Password, Path, File, Data) - exports a cell to a .cxd file.
- FormatInputBuffer(Format) - format of incoming user data (for example "il:il:d").
- FormatOutputBuffer(WithErr, Format, Value1, ...) - packs results into a buffer: b bit, i int8, u uint8, il int16, ul uint16, d int32, f float32, uq uint64, sN string.
- GetBufferData(ReadBuffer, Index) - one value from received user data.
- GetImage(AcquireImage, Index) - one image of a multi-image acquisition (SurfaceFX, glare removal, sequence).
- GetOnline(Event) - 1 when Online.
- GetTemperature(Event, Component) - temperature of a component.
- ImportData(Event, Host, User, Password, File) - imports a .cxd file.
- ReadMessage(Event) / WriteMessage(Event, String) - strings over a Native Mode connection.
- ReadFile(Event, Storage, Host, User, Password, Path, File) - reads a file from the camera or an (S)FTP server.
- GetFileChecksum / GetFileContent / GetFileLength (ReadFile) - SHA-256, content array and size of the file.
- SetEvent(Trigger) - queues a trigger (manual 32, external 200-207) after the current job.
- SideCarTool(TemplatePath, Event) - writes results into a template file (txt, html, xml).
- Trigger(Event, Count, Interval) - fires acquisitions at an interval (Online only; max 30 acquisitions, interval max 10000 ms). Online, AutoFocus does not fire a trigger when it completes, so the user's jobs chain `Event(3)` -> `Trigger(Event3Cell,1,200)`.
- WriteData - writes or appends data to a file. 10 arguments in all 28 real calls (Cognex 'Write Data FTP' snippet): `WriteData(Data, Event, Storage, Server, User, Password, FilePath, FileName, DataFormat, Append)`. Storage 0 local device, 1 FTP, 2 SFTP (the snippet list adds 3 MQTT Server). DataFormat 0 TXT, 1 HTML, 2 XML, 3 CSV (help; the snippet list adds 4 JSON and 5 No type). Append 0 overwrite, 1 append. Data Format before Append matches the help's parameter table; the help's syntax line, `WriteData(Data, Event, Storage, Server, User Name, Password, Block Execution, Timeout, File Path, File Name, Append, Data Format, File Retention Enabled, Minimum Free Space, Desired Free Space)`, has them the other way round. All 28 real cells are disabled snippets that cache `#ERR Invalid field data`, and the MQTT and JSON options are not in the 26.2 help, so test on the camera.
- WriteImage - saves images locally or to FTP, SFTP or TCP. Two argument orders exist; never mix them:
  - 12 arguments (all 30 real calls in 30 jobs, firmware 24.4-26.2; 28 are the Cognex 'Write Image FTP' snippet): `WriteImage(Image, Event, Storage, Server, User, Password, FilePath, FileName, FileType, MaxAppend, Reset, OverlayGraphics)`. Storage 0 local device, 1 FTP, 2 SFTP (the help also lists TCP Server). FileType 0 BMP, 1 JPEG, 2 PNG. MaxAppend -1 = no counter, otherwise the counter wraps at that value (the snippet passes `if(AppendOn, MaxAppend, -1)`; help default 999). Reset is a Button cell. OverlayGraphics 0 off, 1 SVG overlay, 2 render on image (help; the snippets use a 0/1 CheckBox). Example: `WriteImage($A$0,$A$0,1,<server>,<user>,<password>,"<folder>",FileNameCell,1,-1,0,0)`. This is the form to write.
  - Long form in the 26.2 help: syntax line `WriteImage(Image, Event, Storage, Server, User Name, Password, Block Execution, Timeout, File Path, Image Name, Image Format, Resolution, Max Append Value, Reset, Include Graphics, File Retention Enabled, Minimum Free Space, Desired Free Space)` (18); the parameter table has no Resolution row (17). No real job uses it; test it in the 26.2 editor first. Position 7 is Block Execution here but File Path in the 12-argument form.
  - Run-time history is never kept on the camera: send images and data to the user's own (S)FTP server. Writing every image to Local Device can exhaust the camera's storage (help).
- WriteImageSerial(Image, Event) - sends an image over serial.

### Network functions

- ClearResultsBuffer(Event) - clears buffered factory-protocol results.
- GetByteCount(Buffer) - bytes in a buffer.
- GetConnectionStatus(Protocol) - status of a protocol connection.
- ReadLatchedUserDataBuffer(Event, Buffer, Protocol, Validate, Order) - user data latched with a buffered acquisition.
- ReadUserDataBuffer(Event, FormatInputBuffer, Protocol, Validate, Order) - user data from the PLC.
- TCPClient(Host, Port, Packet, Timeout, Terminator, MaxSize) - TCP client device; packet 0 CR+LF, 1 CR, 2 LF, 3 NUL, 5 custom terminator (argument 5; the 26.2 help lists no 4); timeout 1000-15000 ms. Connection errors appear on WriteDevice; TCPClient returns #ERR only on bad arguments (for example an empty host).
- TCPServer(Port, Packet, Terminator, MaxSize) - TCP server device; accepts one connection at a time.
- ReadDevice(Device) - data received on a TCP device.
- WriteDevice(Event, Device, Data1, ...) - sends data on a TCP device; `CountError(WriteDeviceCell)>0` flags no connection or a timeout.
- ReadSerial(Event) - reads the serial input buffer. Event is a cell holding `Event(36)` (serial data received; the help recommends it). Show the text with `Stringf(ReadSerialCell)` (28 jobs, all the Cognex 'Read Serial' snippet). Not in the emulator.
- WriteSerial(Event, Message, SendRawBytes) - sends a message with the output terminator appended. Message from FormatString, Stringf or a format output buffer; SendRawBytes 0 = UTF-8, 1 = raw bytes (28 jobs). Point `GetErrorCode` / `GetErrorString` at the WriteSerial or ReadSerial cell itself to report failures. Not in the emulator.
- WriteResultsBuffer(Event, InspectionID, Buffer, ResultCode, Protocol, ByteOrder) - sends a FormatOutputBuffer buffer and result code over EtherNet/IP (1), PROFINET (2), SLMP (3), Modbus TCP (4) or the enabled protocol (100).

### Time and timer

- GetClock(Time, Format[, Local/GMT]) - formatted date and time text; Local/GMT 0 = local with DST (default), 1 = GMT, 2 = local standard time. All 61 real calls pass 2 arguments: `GetClock(NowCell, FormatCell)` with `NowCell = Now($A$0)`, the format usually picked by `Choose(ListBoxCell,"%m%d%y","%Y%m%d_%H%M%S",...)`, or a literal such as `"%m/%d/%Y %H:%M:%S"`. Help formats: %m %d %Y %H %M %S %3N %6N %9N; snippets also use %y. Use a format without `/` or `:` in file names.
- GetTimeValue(Time) - 64-bit microsecond time value.
- Now(Event) - current date and time as a Time structure.
- Sleep(Duration, Cell) - pauses the job 5 to 5000 ms.
- Timer(TimeString, Trigger) - raises events on an interval or at set times (Online only).

## Clocked data storage (values kept between inspections)

- Accumulate(Event, Value, Reset, Preset) - running total.
- ClockedMax / ClockedMin / ClockedSum (Event, Value, Reset, Preset) - running maximum, minimum or sum.
- Count(Event, MaxValue, Reset, Preset) - event counter.
- CountPassFail(Event, Value, Reset) - pass, fail and error counter.
- Latch(Event, Value) - holds a value captured on an event.
- LatchImage(Image, Fixture, Region, Event, Colorize, Show) - holds a copy of an image region (for example the trained pattern picture).
- LatchString(Event, Value) - holds a string captured on an event.
- Maximum / Minimum (Event, Value, Reset, Preset) - running maximum or minimum.
- Repeat(Event, Iterations, CellsToRepeat) - loops a block of cells N times.
- RepeatUntil(Event, ExitCondition, MaxIterations, CellsToRepeat) - loops until a condition.
- ShiftRegister(Event, Value, Steps, Reset) - delay line of past values (1-5000 steps, default 10); the first value after a Reset fills it. Use it to compare the previous result with the current one, or for a drift or self-learning limit over the last N parts (GetMean, GetSDev, GetMin, GetMax). The history lives only in the running job: nothing is kept on the camera.
- StoreData(Event, Data, Steps, Reset) - stores per-iteration results or graphics in a loop.
- GetCount / GetErrorCount / GetFailCount / GetPassCount / GetTotalCount (Count structure) - counter values.
- GetLoopCount(Loop) - current loop index.
- GetLoopReset(Loop) - 1 before the first iteration.
- GetMax / GetMean / GetMin / GetSDev / GetSum / GetValue (Delay structure, ...) - values of a ShiftRegister.

## Vision data access - general

- GetErrorCode(Structure) - diagnostic code of an #ERR.
- GetErrorString(Structure) - diagnostic text of an #ERR.
- GetAngle / GetX / GetY / GetWidth / GetHeight / GetCurve (Structure, [Index]) - pose and size of Region, Fixture, Cross, Line, Point, Annulus, Circle structures and of Edit* controls (in image coordinates).
- GetCount(Structure) - count value of a structure.
- GetNPoints(Structure) - number of points.
- GetRadius(Structure, Index) - radius of an Annulus or Circle.
- GetNSubregions(CompositeRegion) - number of subregions.
- GetOperation(CompositeRegion, Index) - add or subtract of a subregion.
- GetSubregionType(CompositeRegion, Index) - shape type of a subregion.
- GetSegmentArea / GetSegmentX / GetSegmentY (Mask, Index) - segments of a Mask structure.
- GetString(Structure) - text of a control or structure.

### Timing and job timeout

- GetAllTime(Image) - ms from acquisition start to the end of the job. It must reference A0 and stand alone in its cell (help): `GetAllTime(A0)`, never inside a formula.
- GetElapsedTime(Image) - ms between the last two acquisitions.
- GetExposureTimestamp(Image) - start of exposure as a Time structure.
- GetTime(Cell or range, ...) - sum of the execution times of the cells in ms; the snippets time a block with ranges, e.g. `GetTime(A3:H11,A12:F12)`. Jobs saved before 26.1 time their steps this way.
- SetJobTimeOut(Image, Milliseconds) - job time limit; vision tools stop with a timeout error when it runs out (Edge AI tools do not). One per job. The SetJobTimeOut family needs firmware 26.1.0 or newer, which the 26.2 target has.
- GetJobTimedOut(Image) - 1 if this inspection timed out.
- GetJobTimeOutElapsed(Cell, ...) - ms since the timeout timer started, after the referenced cells ran.
- GetJobTimeOutRemaining(Cell, ...) - ms left after the referenced cells ran.

### Line scan

- GetLineScanEncoderSteps / GetLineScanExposureConflict / GetLineScanFillLines / GetLineScanLineCount / GetLineScanLineOverrunCount / GetLineScanOverlappedLines (Image) - line scan acquisition statistics.
- LineScanStatReset(Event) - resets line scan statistics.
- GetAcqStepsPerSecond - acquisition (encoder) steps per second of a line scan acquisition.
- GetSystemProperty(Path) - system property such as PTP status.

## White balance (colour IS3800 and IS8900)

- GetWhiteBalanceGain(Channel) - gain of the red (0), green (1) or blue (2) channel.
- SetWhiteBalanceGains(Channel, Gain) - sets a channel gain.
- WhiteBalance(Image, Fixture, Region, Event, Show) - equalises RGB on a white reference region.

## Focus (liquid lens and autofocus models)

- AutoFocus(Image, X, Y, Width, Height, Event, Show) - automatic focus operation (parts of different heights, moving camera); 7 arguments (help table and 3 real calls). The Event must be a Button or Event cell, not the acquisition; `Event(3)` fires when it completes. Read it with GetAutoFocusDistance(AF) and GetAutoFocusPosition(AF), which are named on the AutoFocus help page.
- GetFocusPosition - current focus position.
- SetFocusPosition - sets the focus position (not on the PC emulator).
- SetFocusDistance(mm) - one argument, e.g. `SetFocusDistance(230)`; used in 19 jobs that are all one near-identical family; not in the 26.2 help.

## Structures (fixed geometry, fixturable)

- Annulus(Image, FixX, FixY, FixTheta, X, Y, InnerRadius, OuterRadius, Show) - ring structure; usable as an External Region.
- Circle(Image, FixX, FixY, FixTheta, X, Y, Radius, Show) - circle structure.
- Cross(Image, FixX, FixY, FixTheta, X, Y, Angle, Width, Height, Show) - cross structure.
- Fixture(Image, X, Y, Theta, Show) - fixture (coordinate system) structure.
- Fixtures(Cell0, Cell1, ...) - list of fixtures from several tool results; GetNFound/GetX/GetY/GetAngle(Fixtures, Index).
- Line(Image, FixX, FixY, FixTheta, X0, Y0, X1, Y1, Show) - line structure.
- Point(Image, FixX, FixY, FixTheta, X, Y, Show) - point structure.
- Region(Image, FixX, FixY, FixTheta, X, Y, Width, Height, Angle, Curve, Show) - rectangle structure; usable as an External Region.
- Mask - binary care / don't-care mask built from edges or segments of an image (labels, text, logos excluded); read with GetSegmentArea, GetSegmentX, GetSegmentY. Documented in the 3D help contents (2D Structures), referenced by the 2D Structures VDA page.

## Scripting

- Script(...) - runs JavaScript (ECMAScript 5) stored in the cell; returns values or objects read with Get.

## Arrays and objects (Script and OneVision results)

- FilterEqualTo / FilterGreaterThan / FilterLessThan / FilterNotEqualTo (Array, Value, [Property]) - filters array elements.
- Flatten(Array, ...) - joins arrays into one.
- Get(Object, Property, [Index]) - property or element of an object or array.
- GetProperty(Object, Property) - top-level property of an object.
- GetPropertyNames(Object, [Levels]) - names of an object's properties.
- Map(Array, Property) - array of one property of every element.
- SortAscending / SortDescending (Array, [Property, ...]) - sorts an array.

## Legacy help pages not in any 26.2 contents

These pages ship in the 3D help folder but are not linked from its contents, and the Flaw Detection page says the tools
are not supported on the In-Sight L38. Treat them as In-Sight Explorer legacy; check `lookup_function` before using them.

- SurfaceFlaw - model-free detection of local intensity or colour variations (scratches, nicks, stains) on a uniform surface; accepts a Mask.
- TrainFlawModel - trains a golden-part model for DetectFlaw.
- FlexFlawModel - compensates acceptable process variation (displacement) for DetectFlaw.
- DetectFlaw - compares the image with a TrainFlawModel for area, missing-edge and extra-edge defects.
- TransSurfaceFlawToWorld(Calib, SurfaceFlaw) - SurfaceFlaw results to world units (listed in the 3D contents).
- GetAverageIntensity / GetRoundedness / GetTotalFlawArea (SurfaceFlaw, ...) - flaw getters besides GetArea, GetAngle, GetHeight, GetWidth, GetPerimeter, GetNFound, GetX, GetY.

## Functions seen in the user's jobs but not in the 26.2 2D help

- choose (lower case) - same as Choose; the sheet is case-insensitive.
- GetBoundingBox, GetCenterOfMass, GetVolume, GetZ, GetRotation, GetSizeX, GetSizeY, GetVertex, GetCentroid, GetMeanHeight, GetGreyscale, InputPointCloud, PixelFromPoint3D, ProfileExtractPoint3D, ProfileFixtureFromPoint3D, GetProfile, GetXp, GetZp, ExtractPoint3D, ExtractPlane3D, Region3DFromRegion2D, CompRegion3DFromCompRegion2D, FindPatMax3D, TrainPatMax3D, ViDiELSegment3D, ViDiELClassify3D - In-Sight L38 3D functions (see below).
- SetFocusDistance, GetOneVisionToolView, Toolchain, GetToolchainToolResult, GetToolchainView - older or model-specific functions (GetAutoFocusDistance is named on the AutoFocus help page; see Focus).
- ViDiEL* names - the pre-26.1 Edge AI names (see Vision tools - Edge AI).

## 3D functions (In-Sight L38, from the In-Sight 3D Spreadsheet help)

The L38 sheet also has the 2D functions above (they work on its greyscale and height-map images). Its 3D functions
take a point cloud (usually A0 on an L38) and 3D structures. The groups follow the 3D help.

### 3D Edge AI [licence]

- EdgeAIClassify3D - classifies point clouds (height images) into trained classes; getters as EdgeAIClassify (ViDiELClassify3D before 26.1).
- EdgeAISegment3D - segments features or flaws on a 2D projection of the point cloud; GetArea, GetBoundingBox, GetCenterOfMass, GetHeight, GetNFound, GetVolume, GetClassLabel, GetModelHealth (ViDiELSegment3D before 26.1).

### 3D cross-section and profile

- ExtractCrossSection3D - one profile (cross-section) along a region of the point cloud.
- ExtractParallelCrossSections3D - several parallel profiles.
- ExtractPolylineCrossSections3D - profiles along a polyline.
- ExtractRadialCrossSections3D - radial profiles around a centre.
- GetNumSections / GetProfile / GetRectangle / GetNPoints / GetNFound (cross-section) - profiles and their geometry.
- ProfileExtractCircle3D - circle fitted to a profile.
- ProfileExtractCornerPoint3D - corner points of a profile (GetCorner, GetCornerAngle, GetCornerSegment0/1, GetCornerType, GetTangentAngle).
- ProfileExtractEdgePoint3D - points where a reference line crosses the profile (GetEdgeType, GetPoint).
- ProfileExtractLine3D - line fitted to profile points in a region (GetLine, GetMidpoint, GetRMSError, GetX0/X1/Y0/Y1/Z0/Z1).
- ProfileExtractPoint3D - extreme points of a profile (GetAverageZPoint, GetMaximumXPoint, GetMaximumZPoint, GetMinimumXPoint, GetMinimumZPoint).
- ProfileExtractTangentLine3D - tangent line above or below a profile (GetFarPoint, GetNearPoint, GetLine).
- ProfileFixtureFromPoint3D / ProfileFixtureFromTwoLines3D / ProfileFixtureFromTwoPoints3D - profile fixtures (GetAngle, GetX/GetXp, GetZ/GetZp).
- ProfileArea3D - area between a profile and a line (GetArea and extreme points).
- ProfileFlatness3D - flatness of a profile (GetFlatness, GetLineAbove, GetLineBelow, GetPointAbove, GetPointBelow).

### 3D extract

- ExtractBlob3D - 3D blobs above or below a reference (GetBoundingBox, GetCenterOfMass, GetHeight, GetHeightHistogram, GetNPoints, GetPrincipalBoundingBox, GetType, GetTypeText, GetVolume).
- ExtractBlobFromCylinder3D / ExtractBlobFromSphere3D - 3D blobs relative to a cylinder or sphere.
- ExtractCircle3D - 3D circles (GetAxis, GetCenter, GetCircle, GetCoverage, GetRadius, GetTransitionType).
- ExtractClearSpot3D / ExtractClearSpotFromBlob3D - free (feature-less) areas of a given size, for example for suction cups (GetSpotHeight, GetSpotPlaneTilt, GetSpotPointCoverage and related).
- ExtractCylinder3D - cylinders (GetCylinder, GetNumInliers, GetResidualsMax, GetResidualsRMS).
- ExtractDirectionHistogram3D / ExtractDistanceHistogram3D - 3D direction or distance histograms (GetMean, GetStandardDeviation, GetSumOfFrequencies, GetThreshold).
- ExtractEdge3D - height edges as Line3D (GetLine, GetMidpoint, GetSharpness, GetHorizontalAngle, GetVerticalAngle, GetTransitionTypeText).
- ExtractPlane3D - planes (GetPlane, GetPatch, GetTilt, GetTiltDirection, GetRelativeTilt, GetNumInliers).
- ExtractPoint3D - highest, lowest and mean height points (GetMaxPoint, GetMinPoint, GetMaxHeight, GetMinHeight, GetMeanHeight, GetCentroid).
- ExtractSphere3D - spheres (GetSphere, GetRadius, GetCenter).
- Histogram3D getters: GetBinSize, GetDataValueAtPercentile, GetEndValueOfBins, GetFrequency, GetHead, GetMax, GetMaxInPercentileRange, GetMean, GetMin, GetNumberofBins, GetStandardDeviation, GetStartValueOfBins, GetSumOfFrequencies, GetTail, GetThreshold.

### 3D fixture and pattern match

- FixtureFromLines3D / FixtureFromPointAndLine3D / FixtureFromPoints3D / FixtureFromPointsAndPlane3D / FixtureFromPointsToPoints3D - build a Fixture3D from features (GetX, GetY, GetZ, GetRotation, GetTilt, GetTiltDirection).
- Fixture3D - fixture from explicit values.
- ComposeFixtures3D - combines robot and vision fixtures (hand-eye chain).
- TrainPatMax3D - trains a 3D pattern from the point cloud (GetOrigin, GetTrained).
- FindPatMax3D - finds trained 3D patterns: pose, score, fixture (GetFixture, GetNFound, GetScore, GetX, GetY, GetZ, GetRotation, GetTilt).
- SortBlob3D / SortEdge3D / SortPatMax3D / SortPlane3D - sorted result lists.

### 3D construct

- BoxFromRectangle3D - box from a rectangle.
- CircleFromNPoints3D - best-fit 3D circle.
- CylinderFromCircle2D / CylinderFromCircle3D - cylinder from a circle.
- LineFromLinesOnPlane3D / LineFromNPoints3D / LineFromPoints3D / LineFromProfile3D / LineFromRectangles3D / ProjectionLineOnPlane3D - 3D line constructions.
- ParallelPlane3D / PerpendicularPlane3D / PlaneFromNPoints3D / PlaneFromPoints3D / PlaneXY / PlaneXZ / PlaneYZ - plane constructions.
- PointFromLineAndPlane3D / PointFromLines3D / PointFromPixel / PointFromPixelAndPlane3D / PointFromPlanes3D / PointFromProfile3D / ProjectionPointOnPlane3D - point constructions (PointFromPixel maps a 2D pixel to 3D).
- PixelFromPoint3D - maps a 3D point to a 2D pixel.
- ParallelRectangle3D / PerpendicularRectangle3D / RectangleFromLineSegment2D / RotatedRectangle3D - rectangle constructions.
- Region3DFromRegion2D - 3D region from a 2D Region or EditRegion (the 2D control a human drags).
- CompRegion3DFromCompRegion2D - 3D composite region from a 2D EditCompositeRegion.

### 3D measure

- CompareHistogram3D - compares two 3D histograms.
- LineToLineAngle3D / LineToPlaneAngle3D / LineToRectangleAngles3D / PlaneToPlaneAngle3D - angles between 3D features.
- PointToLine3D / PointToPlane3D / PointToPoint3D - distance and angles (GetDistance, GetAngleX/Y/Z).
- PointToLineDistance3D / PointToPlaneDistance3D / PointToPointDistance3D - distance only.

### 3D controls, graphics and structures

- EditBox3D - draggable 3D box control.
- EditRegion3D - draggable 3D region control.
- PlotArc3D / PlotBox3D / PlotCircle3D / PlotCylinder3D / PlotExternalRegion3D / PlotFixture3D / PlotLine3D / PlotPlane3D / PlotPoint3D / PlotProfile3D / PlotRectangle3D / PlotRegion3D / PlotSphere3D / PlotString3D - 3D view graphics.
- SetHeightColorRange - height colour range of the 3D view (GetHeightColorStart, GetHeightColorEnd, GetMinZ, GetMaxZ).
- Box3D / Circle3D / Cylinder3D / Line3D / MultiBoxRegion3D / Plane3D / Point3D / Rectangle3D / Region3D / Sphere3D - fixtured 3D structures.
- Pose3D / Pose3DFormat / Pose3DFromFixture3D - robot pose conversions (Quaternion getter).
- Structures getters: GetAngleX/Y/Z, GetAxis, GetBoundingBox, GetCenter, GetCenterAxisX/Y/Z, GetCircle, GetCurve, GetEdge, GetFace, GetHeight, GetInverse, GetLength, GetMidpoint, GetNPoints, GetNSubregions, GetOffset, GetPerimeter, GetPlane, GetRadius, GetRotation, GetSizeX/Y/Z, GetSurfaceArea, GetTilt, GetTiltDirection, GetVertex, GetVolume, GetX, GetY, GetZ.

### 3D image and input/output

- Create2dHeightMapFromPointCloud - relative 2D height map of a region, for 2D tools.
- ApplyAcquisitionSettings3d - changes 3D acquisition settings at run time.
- WritePointCloud - saves the point cloud.
- PointCloud getters: GetCount, GetEncoderOverrun, GetEncoderStats, GetGreyscale, GetMinProfileTime, GetROIMaxZ, GetROIMinZ, GetScanTime, GetX, GetY, GetZ.
- GetPoint3DFrom2D(Image, X, Y) - 3D point (mm) under a pixel of a height map.
