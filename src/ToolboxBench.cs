using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    /// <summary>
    /// bench_design: a design worked out on this PC, on the training images, without Vision Suite (Bench.cs). The
    /// decision layer is exact, Cognex's own tool results come from a Vision Suite run that recorded every cell, and what
    /// is neither is measured locally (approximate) or named as needing Vision Suite. Claude iterates here and goes to
    /// Vision Suite once the design is finished: to build it, train what needs training and verify.
    /// </summary>
    public sealed partial class Toolbox
    {
        const int MaxSweepRuns = 60;

        private void RegisterBenchTools(McpServer server)
        {
            server.Tools.Add(new ToolDef
            {
                Name = "bench_design",
                Title = "Bench a design on this PC",
                ReadOnly = true,
                Description =
                    "Works out a design's spreadsheet on the training images on this PC, without Vision Suite, in seconds: the result cells per image, " +
                    "PASS/FAIL against the image labels, and what changes when a setting changes (settings=, sweep=). Use it for every round of tuning, " +
                    "and go to Vision Suite (import_to_vision_suite, then vision_suite_run_images) once the design is finished, to build, train and verify. " +
                    "The decision layer (math, logic, text, statistics, controls, regions, geometry) is exact. Cognex's tools are replayed from a Vision " +
                    "Suite run that recorded every cell (vision_suite_run_images record=true), matched by content, so a moved row still matches and a " +
                    "changed tool, region or setting is worked out again. Without a recording the bench runs its own approximate versions of the tools " +
                    "the user's jobs use most: TrainPatMaxRedLine/FindPatMaxRedLine (a template match trained on the design's training image, over the " +
                    "angle range), DetectBlobs and BoundingRectangle, FindLine, FindCircle, Filter (every documented type), ExtractHistogram and the Hist* " +
                    "getters, LineFromNPoints, CircleFromNPoints, LineToLine, LineToCircle, MidLineToMidLine and SegmentFromLines (Filter and SortBlobs checked against Vision Suite value by value). stand_ins replaces a " +
                    "locator with the connector's ring or blob finder or positions measured with analyze_image. Also Fixtures, SortBlobs (every Sort By), " +
                    "GetPixelValue and ExtractColorHistogram (colour images keep their colour). Count, CountPassFail, Accumulate, ShiftRegister, " +
                    "ComputeStats, OneShot and Latch run image after image in the order given, each sweep combination with its own history. Events: $A$0 and " +
                    "Event(1) fire on every image, Event(35) before the first; other events and Buttons fire where inputs= says. Outputs are worked out to " +
                    "what the camera sends Online, per image (WriteDiscrete lines, FormatOutputBuffer/WriteResultsBuffer fields, WriteImage/WriteData " +
                    "files, WriteDevice/WriteSerial strings, SetEvent); nothing is sent. Reads (ReadDiscrete, ReadUserDataBuffer, ReadDevice, ReadSerial) " +
                    "take inputs=. The design gets the dry run's validation first, so what is benched is what gets pasted. Edge AI, ID and OCR readers, " +
                    "InspectEdge, Caliper, bead tools and MatchColor need Vision Suite. Timing and other training are never run here. Never runs the " +
                    "held-back test images. Results are predictions: the plan still needs the Vision Suite run.",
                InputSchema = S.Object(S.Props(
                    "spec_file", S.Str("JSON file holding the design (as for import_to_vision_suite); fields passed directly override it."),
                    "layout", S.FreeObject("The design in the layout template, as for import_to_vision_suite."),
                    "cells", S.Array(S.FreeObject("A cell: {cell, formula | text, name, enable, state}."), "Hand-placed cells, as for import_to_vision_suite."),
                    "start_from", S.Enum("As for import_to_vision_suite: 'blank' or 'open' (base_job + these cells).", "blank", "open"),
                    "base_job", S.Str("The .jobx a design edits (start_from 'open'), as for import_to_vision_suite."),
                    "image", S.Str("The design's training image: sets the layout's image size, and the bench trains patterns on it as the build does."),
                    "images", S.StrArray("'train' (default: the job's training set), or image files / a folder that are not held-back test images."),
                    "settings", S.FreeObject("Setting values to try, by setting or cell name: {\"FailBelowPct\": 35, \"ShowSlices\": 0}; an EditRegion takes " +
                                             "{\"x\", \"y\", \"w\", \"h\", \"angle\", \"curve\"} and an EditPoint {\"x\", \"y\"}, relative to its fixture. The design itself is not changed."),
                    "sweep", S.FreeObject("Values to try for up to 3 settings, every combination (at most " + MaxSweepRuns + " runs): {\"FailBelowPct\": [30, 35, 40, 45]}."),
                    "stand_ins", S.FreeObject("Locators to stand in for, by cell name: {\"FindParts\": {\"rings\": {\"radius\": 96}}}, " +
                                              "{\"blobs\": {\"threshold\": 90, \"dark\": false, \"min_area\": 500}} or {\"found\": [[x, y, angle, score], ...]} " +
                                              "(or {\"found\": {\"<image>\": [[...]], \"*\": [[...]]}}). Approximate: positions from this PC, not PatMax."),
                    "job_file", S.Str("The job whose Vision Suite recordings to replay (default: the job Claude works on)."),
                    "use_recorded", S.Bool("Replay Vision Suite's recorded values (default true). false = only what the bench works out itself."),
                    "inputs", S.FreeObject("What comes from outside the camera, by cell name or address: a read's value (ReadDiscrete a word, " +
                                           "ReadUserDataBuffer a list in its FormatInputBuffer's types, ReadDevice/ReadSerial a text), 1 for an Event(code) " +
                                           "cell that fires or a Button that is pressed. For every image, or per image: {\"RecipeBits\": 2, \"PlcData\": [12, 3.5], " +
                                           "\"PartInPlace\": {\"img_003\": 1, \"*\": 0}}."),
                    "show", S.StrArray("More cells to show per image, by name or address (Result_* cells are always shown)."))),
                Handler = BenchDesign
            });
        }

        /// <summary>Getters that read one of a locator's found results by its index.</summary>
        static readonly HashSet<string> FoundGetters = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "GetX", "GetY", "GetRow", "GetCol", "GetAngle", "GetScale", "GetScore" };

        /// <summary>The sheet a design builds, exactly as import_to_vision_suite builds it (the same layout expansion,
        /// button presses, blank job or base_job with the paste block cleared, then the 'then' cells), its hash and the
        /// same validation as the dry run: what the bench works out is what gets pasted.</summary>
        private Sheet DesignSheet(JsonObject args, List<string> notes, out string designHash, out List<Issue> issues)
        {
            args = PressByName(ExpandDesign(args, notes));
            var cells = args.Arr("cells") ?? new List<object>();
            var thenSteps = (args.Arr("then") ?? new List<object>()).OfType<JsonObject>().ToList();
            JobBuildResult built;
            if (args.Str("start_from") == "blank" || !args.Has("base_job"))
                built = JobBuilder.BuildBlank(Json.Obj("cells", cells, "then", thenSteps.Cast<object>().ToList()), IsKnownFunction, Library.ObservedArity, DocumentedSignature, Cfg.DefaultModel);
            else
            {
                var all = new List<object>(cells);
                foreach (var st in thenSteps) all.AddRange(st.Arr("cells") ?? new List<object>());
                var spec = Json.Obj("cells", all);
                var block = PasteRange(args, cells);
                if (block != null) spec["delete"] = block;
                built = JobBuilder.Build(Cfg.Resolve(args.Str("base_job")), spec, IsKnownFunction, Library.ObservedArity, DocumentedSignature, Cfg.DefaultModel);
            }
            designHash = DesignHashOf(built.Sheet, cells, thenSteps);
            issues = built.Issues;
            return built.Sheet;
        }

        /// <summary>The validation lines of a bench or preview: the dry run's checks on the cells that get pasted.</summary>
        void ValidationLines(StringBuilder sb, List<Issue> issues, string designHash, int max)
        {
            var errors = issues.Where(i => i.Severity == "error").ToList();
            var warnings = issues.Where(i => i.Severity == "warning").ToList();
            sb.AppendLine("Validation (the dry run's checks on the cells that get pasted" + (string.IsNullOrEmpty(Cfg.DefaultModel) ? "" : ", for an " + Cfg.DefaultModel) + "): " +
                          errors.Count + " error(s), " + warnings.Count + " warning(s); design hash " + designHash + " (the dry run and the build give the same)." +
                          (errors.Count > 0 ? " import_to_vision_suite refuses the design until the errors are fixed." : ""));
            // the same message on many cells is one line, errors first
            var groups = errors.Concat(warnings).GroupBy(i => i.Severity + "|" + i.Message).ToList();
            foreach (var gr in groups.Take(max))
            {
                var first = gr.First();
                var cells = gr.Select(i => i.Cell).Distinct().ToList();
                sb.AppendLine("  " + first.Severity.ToUpperInvariant() + " " + string.Join(", ", cells.Take(4).ToArray()) + (cells.Count > 4 ? " +" + (cells.Count - 4) : "") + ": " + first.Message);
            }
            if (groups.Count > max) sb.AppendLine("  ... " + (groups.Count - max) + " more kind(s) (import_to_vision_suite dry_run=true lists them all).");
        }

        static BVal InputValue(object v, string name)
        {
            var list = v as List<object>;
            if (list != null) return BVal.L(list.Select(x => SettingValue(x, name)).ToList());
            return SettingValue(v, name);
        }

        static BVal SettingValue(object v, string name)
        {
            var o = v as JsonObject;
            if (o != null)
            {
                // a region or a point the engineer would drag, in the control's fixture: {x, y[, w, h, angle, curve]}
                Func<string, double> num = k => o.Has(k) ? Json.AsDouble(o[k], double.NaN) : 0;
                if (!o.Has("x") || !o.Has("y") || o.Keys.Any(k => !new[] { "x", "y", "w", "h", "angle", "curve" }.Contains(k)))
                    throw new ToolException("Setting '" + name + "': a region is {\"x\", \"y\", \"w\", \"h\", \"angle\", \"curve\"} and a point {\"x\", \"y\"}, relative to the control's fixture.");
                var shape = o.Has("w") || o.Has("h")
                    ? new BStruct { Type = "Region", X = num("x"), Y = num("y"), W = num("w"), H = num("h"), Angle = num("angle"), Curve = num("curve") }
                    : new BStruct { Type = "Point", X = num("x"), Y = num("y") };
                if (new[] { shape.X, shape.Y, shape.W, shape.H, shape.Angle, shape.Curve }.Any(double.IsNaN)) throw new ToolException("Setting '" + name + "': the region's values must be numbers.");
                return BVal.S(shape);
            }
            if (v is JsonNumber) return BVal.N(((JsonNumber)v).Value);
            if (v is bool) return BVal.B((bool)v);
            var s = v as string;
            if (s != null) return BVal.T(s);
            throw new ToolException("Setting '" + name + "': give a number, true/false or a text.");
        }

        private ToolResult BenchDesign(JsonObject args)
        {
            var design = WithSpecFile(args);
            var notes = new List<string>();
            string designHash;
            List<Issue> issues;
            var sheet = DesignSheet(design, notes, out designHash, out issues);
            var bs = new BenchSheet(sheet);
            // patterns are trained on the design's training image, as the build trains them
            string trainNote = null;
            if (design.Str("image") != null)
            {
                try
                {
                    var tf = ResolveInProject(design.Str("image"));
                    bs.TrainingImage = ImageTools.LoadGray(tf, true);
                    bs.TrainingImageName = Path.GetFileName(tf);
                }
                catch (Exception ex) { trainNote = "the training image " + design.Str("image") + " could not be read (" + ex.Message + "): patterns are trained on each image itself"; }
            }

            // ---- images: the training set, never the held-back test images
            var jobFile = args.Has("job_file") ? ResolveInProject(args.Str("job_file")) : (Cfg.DefaultJob != null && File.Exists(Cfg.DefaultJob) ? Cfg.DefaultJob : null);
            var setsFolder = Cfg.JobFolder != null && Directory.Exists(Cfg.JobFolder) ? Cfg.JobFolder : jobFile != null ? Path.GetDirectoryName(jobFile) : null;
            var sets = setsFolder == null ? null : JobFolders.Load(setsFolder);
            var images = new List<string>();
            var asked = (args.Arr("images") ?? new List<object> { "train" }).Select(Json.AsString).ToList();
            foreach (var s in asked)
            {
                var low = (s ?? "").Trim().ToLowerInvariant();
                if (low == "test" || low == "testing" || low == "validation" || low == "all")
                    throw new ToolException("The bench never runs the held-back test images: they are run once, in Vision Suite, at the end, so the test result says how the job does on images it was never tuned on. Use images='train'.");
                if (low == "train" || low == "training")
                {
                    if (sets == null || sets.Train.Count == 0) throw new ToolException("There is no training set for this job yet: create the image sets with image_sets, or pass image files or a folder.");
                    images.AddRange(sets.Train);
                    continue;
                }
                var p = ResolveInProject(s);
                if (Directory.Exists(p)) images.AddRange(Directory.GetFiles(p).Where(ImageTools.IsImage).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
                else images.Add(p);
            }
            images = images.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (sets != null)
            {
                var held = images.Where(f => sets.Test.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList();
                if (held.Count > 0)
                    throw new ToolException("These are held-back test images, which the bench never runs (they are run once, in Vision Suite, at the end): " +
                                            string.Join(", ", held.Take(5).Select(Path.GetFileName).ToArray()) + (held.Count > 5 ? " +" + (held.Count - 5) : "") + ".");
            }
            if (images.Count == 0) throw new ToolException("No images to bench: pass images='train' (the job's training set), image files or a folder.");
            foreach (var f in images) if (!File.Exists(f)) throw new ToolException("Image not found: " + Cfg.Display(f));

            // ---- settings, sweep, stand-ins
            var fixedSettings = new List<KeyValuePair<string, BVal>>();
            var settings = args.Obj("settings");
            Func<string, string> settingCell = name =>
            {
                var a = bs.Resolve(name);
                if (a == null) throw new ToolException("No setting or cell named '" + name + "' in the design.");
                var c = bs.CellAt(a);
                var fn = c == null ? null : Formula.FunctionNames(Formula.Body(c.Expression)).FirstOrDefault();
                if (fn == null || !Bench.IsControl(fn)) throw new ToolException("'" + name + "' (" + a + ") is not a setting: only controls the operator sets (EditInt, EditFloat, CheckBox, ListBox, EditString, EditRegion, EditPoint) take a value on the bench.");
                return a;
            };
            Action<string, BVal> shapeFits = (a, v) =>
            {
                var c = bs.CellAt(a);
                var fn = Formula.FunctionNames(Formula.Body(c.Expression)).First();
                bool shape = v.Kind == BKind.Struct, wantShape = fn.Equals("EditRegion", StringComparison.OrdinalIgnoreCase) || fn.Equals("EditPoint", StringComparison.OrdinalIgnoreCase);
                if (fn.Equals("EditCompositeRegion", StringComparison.OrdinalIgnoreCase))
                    throw new ToolException("'" + a + "' is an EditCompositeRegion: change its shapes in the design (composite_region) and bench it again.");
                if (shape != wantShape || (shape && (v.Obj.Type == "Point") != fn.Equals("EditPoint", StringComparison.OrdinalIgnoreCase)))
                    throw new ToolException("'" + a + "' is " + fn + ": " + (fn.Equals("EditRegion", StringComparison.OrdinalIgnoreCase) ? "give a region {\"x\", \"y\", \"w\", \"h\", \"angle\", \"curve\"}" :
                                            fn.Equals("EditPoint", StringComparison.OrdinalIgnoreCase) ? "give a point {\"x\", \"y\"}" : "give a number, true/false or a text") + ".");
            };
            if (settings != null)
                foreach (var kv in settings)
                {
                    var a = settingCell(kv.Key);
                    var v = SettingValue(kv.Value, kv.Key);
                    shapeFits(a, v);
                    fixedSettings.Add(new KeyValuePair<string, BVal>(a, v));
                }
            var sweepAxes = new List<KeyValuePair<string, List<BVal>>>();
            var sweepNames = new List<string>();
            var sweep = args.Obj("sweep");
            if (sweep != null)
            {
                if (sweep.Count > 3) throw new ToolException("sweep: at most 3 settings at once.");
                foreach (var kv in sweep)
                {
                    var list = kv.Value as List<object>;
                    if (list == null || list.Count == 0) throw new ToolException("sweep '" + kv.Key + "': give a list of values, e.g. [30, 35, 40].");
                    var sa = settingCell(kv.Key);
                    var values = list.Select(x => SettingValue(x, kv.Key)).ToList();
                    foreach (var v in values) shapeFits(sa, v);
                    sweepAxes.Add(new KeyValuePair<string, List<BVal>>(sa, values));
                    sweepNames.Add(kv.Key);
                }
            }
            var combos = new List<List<KeyValuePair<string, BVal>>> { new List<KeyValuePair<string, BVal>>() };
            foreach (var axis in sweepAxes)
                combos = combos.SelectMany(c => axis.Value.Select(v => c.Concat(new[] { new KeyValuePair<string, BVal>(axis.Key, v) }).ToList())).ToList();
            if (combos.Count > MaxSweepRuns) throw new ToolException("sweep: " + combos.Count + " combinations; keep it to " + MaxSweepRuns + " (fewer values, or one setting at a time).");
            var standNotes = new List<string>();
            var stand = args.Obj("stand_ins");
            if (stand != null)
                foreach (var kv in stand)
                {
                    var a = bs.Resolve(kv.Key);
                    if (a == null) throw new ToolException("stand_ins: no cell named '" + kv.Key + "' in the design.");
                    var si = BenchStandIn.Parse(kv.Value);
                    bs.StandIn(a, si);
                    standNotes.Add(kv.Key + " (" + a + ") = " + si.Describe());
                }

            var inputNotes = new List<string>();
            var given = args.Obj("inputs");
            if (given != null)
                foreach (var kv in given)
                {
                    var a = bs.Resolve(kv.Key);
                    if (a == null) throw new ToolException("inputs: no cell named '" + kv.Key + "' in the design.");
                    var c = bs.CellAt(a);
                    var fn = c == null ? null : Formula.FunctionNames(Formula.Body(c.Expression)).FirstOrDefault(f => Bench.IsInput(f) || f.Equals("Event", StringComparison.OrdinalIgnoreCase) || f.Equals("Button", StringComparison.OrdinalIgnoreCase));
                    if (fn == null)
                        throw new ToolException("inputs: '" + kv.Key + "' (" + a + ") is not a read (ReadDiscrete, ReadUserDataBuffer, ReadLatchedUserDataBuffer, ReadDevice, ReadSerial), an Event(code) or a Button cell. A setting takes its value with settings=.");
                    var per = new Dictionary<string, BVal>(StringComparer.OrdinalIgnoreCase);
                    var byImage = kv.Value as JsonObject;
                    if (byImage != null) foreach (var iv in byImage) per[iv.Key == "*" ? "*" : Path.GetFileNameWithoutExtension(iv.Key)] = InputValue(iv.Value, kv.Key);
                    else per["*"] = InputValue(kv.Value, kv.Key);
                    bs.Input(a, per);
                    inputNotes.Add(kv.Key + " (" + a + ", " + fn + ")" + (byImage != null ? " on " + per.Count + " image(s)" : ""));
                }

            // ---- what Vision Suite recorded
            string recInfo = null;
            var recorded = args.Has("use_recorded") && !args.Bool("use_recorded") ? new Dictionary<string, Dictionary<string, BVal>>()
                                                                                  : BenchRecordings.Load(jobFile, out recInfo);

            // ---- the labels and what they must decide
            var resultNames = bs.Cells.Where(c => c.Name.StartsWith("Result_", StringComparison.OrdinalIgnoreCase)).OrderBy(c => c.Row).ThenBy(c => c.Col).Select(c => c.Name).ToList();
            var showNames = (args.Arr("show") ?? new List<object>()).Select(Json.AsString).Where(x => !string.IsNullOrEmpty(x)).ToList();
            foreach (var n in showNames) if (bs.Resolve(n) == null) throw new ToolException("show: no cell named '" + n + "' in the design.");

            // ---- run: per image, every combination (the image is read once)
            var runs = combos.Select(c => new ComboRun { Settings = c }).ToList();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var missing = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var skipped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var agreement = new List<BenchAgreement>();
            var localTools = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int recordedImages = 0, recordedUsed = 0, measured = 0;
            foreach (var file in images)
            {
                var name = Path.GetFileNameWithoutExtension(file);
                GrayImage g;
                try { g = ImageTools.LoadGray(file, true); }
                catch (Exception ex) { throw new ToolException("Could not read " + Cfg.Display(file) + ": " + ex.Message); }
                Dictionary<string, BVal> rec;
                recorded.TryGetValue(name, out rec);
                if (rec != null) recordedImages++;
                var label = sets == null ? null : sets.LabelOf(file);
                string expectCell;
                double want;
                bool labelled = Plans.ExpectedDecision(label, out expectCell, out want);
                for (int k = 0; k < runs.Count; k++)
                {
                    bs.ClearOverrides();
                    foreach (var kv in fixedSettings.Concat(runs[k].Settings)) bs.Override(kv.Key, kv.Value);
                    // each combination is its own run sequence: counters and registers build up image after image
                    var r = bs.Run(name, g, rec, k == 0, k.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    if (k == 0)
                    {
                        foreach (var kv in r.Missing) missing[kv.Key] = kv.Value;
                        foreach (var kv in r.Skipped) skipped[kv.Key] = kv.Value;
                        agreement.AddRange(r.Agreement);
                        recordedUsed += r.RecordedUsed;
                        measured += r.LocalMeasured;
                        foreach (var kv in r.LocalTools) { int c0; localTools.TryGetValue(kv.Key, out c0); localTools[kv.Key] = Math.Max(c0, kv.Value); }
                    }
                    var img = new ImageRun { File = file, Name = name, Label = label, Result = r, ExpectCell = expectCell };
                    if (labelled) img.Want = want;
                    var a = bs.Resolve(expectCell);
                    BVal got;
                    if (a != null && r.Values.TryGetValue(a, out got)) { img.Got = got; img.Quality = r.QualityOf(a); }
                    runs[k].Images.Add(img);
                }
            }
            var ms = sw.ElapsedMilliseconds;

            // ---- report
            var sb = new StringBuilder();
            var main = runs[0];
            sb.AppendLine("Bench (on this PC, nothing sent to Vision Suite): " + (design.Str("save_as") != null ? Path.GetFileNameWithoutExtension(design.Str("save_as")) + " design, " : "") +
                          bs.Cells.Count() + " cells, on " + images.Count + " image(s)" + (asked.Count == 1 && asked[0] == "train" ? " (the training set)" : "") +
                          ", " + runs.Count + " run(s) in " + (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s.");
            ValidationLines(sb, issues, designHash, 8);
            if (fixedSettings.Count > 0) sb.AppendLine("Settings tried (the design is unchanged): " + string.Join(", ", fixedSettings.Select(kv => Short(bs, kv.Key) + " = " + SettingText(kv.Value)).ToArray()) + ".");
            sb.AppendLine(recordedImages > 0
                ? "Vision Suite recordings: " + recordedImages + " of " + images.Count + " image(s) (" + recInfo + "); " + recordedUsed + " cell value(s) replayed from Cognex's own results" +
                  (measured > 0 ? ", " + measured + " measured locally (approximate)" : "") + "."
                : "Vision Suite recordings: none for these images" + (jobFile == null ? " (no job built yet)" : "") + (measured > 0 ? "; " + measured + " cell value(s) measured locally (approximate)" : "") +
                  ". Record them with one Vision Suite run of the built job: vision_suite_run_images images='train' record=true.");
            if (localTools.Count > 0)
                sb.AppendLine("Cognex tools worked out on this PC (approximate, where nothing is recorded): " +
                              string.Join(", ", localTools.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + " " + kv.Value + (kv.Value == 1 ? " cell" : " cells")).ToArray()) +
                              (localTools.ContainsKey("TrainPatMaxRedLine") || localTools.ContainsKey("FindPatMaxRedLine")
                                  ? ". PatMax is a template match" + (bs.TrainingImageName != null ? " trained on " + bs.TrainingImageName : "") + ": positions are close, scores are its own" : "") + ".");
            if (trainNote != null) sb.AppendLine("Note: " + trainNote + ".");
            if (standNotes.Count > 0) sb.AppendLine("Stand-ins (approximate positions): " + string.Join("; ", standNotes.ToArray()) + ".");
            if (inputNotes.Count > 0) sb.AppendLine("Inputs from outside the camera (given): " + string.Join("; ", inputNotes.ToArray()) + ".");
            if (missing.Count > 0)
            {
                var byFn = missing.GroupBy(kv => kv.Value).Select(gr => gr.Key + " (" + string.Join(", ", gr.Select(x => x.Key).Take(4).ToArray()) + (gr.Count() > 4 ? " +" + (gr.Count() - 4) : "") + ")").ToList();
                sb.AppendLine("Needs Vision Suite: " + string.Join(", ", byFn.ToArray()) + ". The results that read these are not predicted: stand the locator in (stand_ins) or record a Vision Suite run (record=true).");
            }
            if (skipped.Count > 0)
                sb.AppendLine("Not run on the bench: " + string.Join(", ", skipped.GroupBy(kv => kv.Value).Select(gr => gr.Key + " (" + string.Join(", ", gr.Select(x => NameOrAddr(bs, x.Key)).Take(3).ToArray()) + (gr.Count() > 3 ? " +" + (gr.Count() - 3) : "") + ")").ToArray()) + ".");

            sb.AppendLine();
            sb.AppendLine(sweepAxes.Count > 0 ? "Per image (" + Combo(bs, main.Settings) + "):" : "Per image:");
            foreach (var img in main.Images)
            {
                // the cells asked for with show= are always listed; the job's own results fill the line up to 12 values
                Func<IEnumerable<string>, List<string>> listed = names => names
                    .Select(n => { var a = bs.Resolve(n); BVal v; return a != null && img.Result.Values.TryGetValue(a, out v) ? ShortName(n) + "=" + Shown(v) : null; })
                    .Where(x => x != null).ToList();
                var shown = listed(showNames.Distinct(StringComparer.OrdinalIgnoreCase));
                var vals = listed(resultNames.Where(n => !showNames.Contains(n, StringComparer.OrdinalIgnoreCase))).Take(Math.Max(0, 12 - shown.Count)).Concat(shown).ToList();
                sb.AppendLine("- " + img.Name + (img.Label != null ? " [" + img.Label + "]" : "") + ": " + img.Verdict() + "   " + string.Join("  ", vals.ToArray()) +
                              (img.Quality == 1 ? "   (approximate)" : img.Quality == 2 ? "   (needs Vision Suite)" : ""));
            }
            sb.AppendLine(main.Summary());
            OutputLines(sb, bs, main);
            if (sweepAxes.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Sweep of " + string.Join(", ", sweepNames.ToArray()) + ":");
                foreach (var run in runs)
                    sb.AppendLine("- " + Combo(bs, run.Settings) + ": " + run.Short());
                var best = runs.Where(x => x.Considered > 0).OrderByDescending(x => x.Right).ThenBy(x => runs.IndexOf(x)).ToList();
                if (best.Count > 0 && best[0].Right == best[0].Considered)
                {
                    var allRight = runs.Where(x => x.Considered > 0 && x.Right == x.Considered).ToList();
                    sb.AppendLine("Every labelled image decided as labelled with " + string.Join("; ", allRight.Take(8).Select(x => Combo(bs, x.Settings)).ToArray()) +
                                  (allRight.Count > 8 ? " +" + (allRight.Count - 8) : "") + ". Pick the value in the middle of that range for margin, and record why (job_memory kind=decision).");
                }
            }
            var exact = agreement.Where(x => !x.Approx).ToList();
            var approx = agreement.Where(x => x.Approx).ToList();
            if (agreement.Count > 0)
            {
                sb.AppendLine();
                sb.Append("Check against the recording: ");
                if (exact.Count > 0)
                {
                    var bad = exact.Where(x => !x.Same).ToList();
                    sb.Append("decision layer " + (exact.Count - bad.Count) + " of " + exact.Count + " cell value(s) identical to Vision Suite's" +
                              (bad.Count > 0 ? " (different: " + string.Join("; ", bad.Take(3).Select(x => x.Cell + " " + x.Function + " bench " + x.Local.Show() + ", Vision Suite " + x.Recorded.Show()).ToArray()) + ")" : "") + ". ");
                }
                var numeric = approx.Where(x => x.Local.IsNumber && x.Recorded.IsNumber).ToList();
                if (numeric.Count > 0)
                    sb.Append("Local measurements against Cognex's on the same regions: " + numeric.Count + " value(s), by the function that reads them:");
                sb.AppendLine();
                // one line per function: a mean over everything hides which tool is off (a found-order mix-up in a locator
                // reads as hundreds of pixels, next to histograms that agree)
                Func<BenchAgreement, double> diff = x => Math.Abs(Bench.Num(x.Local) - Bench.Num(x.Recorded));
                foreach (var gr in numeric.GroupBy(x => x.Function, StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Count()).Take(12))
                {
                    // what a locator found is compared as a set: the bench's finder lists its results in its own order, so the
                    // first one's X against Cognex's first is the distance between two different parts
                    if (FoundGetters.Contains(gr.Key))
                    {
                        var ranked = gr.GroupBy(x => x.Image).SelectMany(im =>
                            im.Select(x => Bench.Num(x.Local)).OrderBy(v => v).Zip(im.Select(x => Bench.Num(x.Recorded)).OrderBy(v => v), (a, b) => Math.Abs(a - b))).ToList();
                        sb.AppendLine("  " + gr.Key + ": " + gr.Count() + " value(s), mean difference " + Bench.Fmt(ranked.Average()) + ", largest " + Bench.Fmt(ranked.Max()) +
                                      " (each image's values compared in sorted order: the found order is each finder's own)");
                        continue;
                    }
                    var worst = gr.OrderByDescending(diff).First();
                    sb.AppendLine("  " + gr.Key + ": " + gr.Count() + " value(s), mean difference " + Bench.Fmt(gr.Average(diff)) + ", largest " + Bench.Fmt(diff(worst)) +
                                  " (" + worst.Cell + ": bench " + worst.Local.Show() + ", Vision Suite " + worst.Recorded.Show() + ")");
                }
            }
            var approximate = main.Images.Any(i => i.Quality == 1);
            var incomplete = main.Images.Any(i => i.Quality == 2 || i.Got == null);
            sb.AppendLine();
            sb.AppendLine(incomplete
                ? "Not a full prediction yet: some results need Vision Suite (see above)."
                : (approximate ? "Prediction (approximate where local measurements or stand-ins were used)" : "Prediction from Cognex's recorded tool results and the exact decision layer") +
                  ". Vision Suite still decides: when the design is finished, build it once (import_to_vision_suite) and run the training images there.");
            if (fixedSettings.Count > 0 || sweepAxes.Count > 0) sb.AppendLine("To keep a value, change it in the design (the setting's \"value\") and bench the design again before building.");

            // the prediction of the design as written, for the next Vision Suite run of it
            if (fixedSettings.Count == 0 && !incomplete)
            {
                var per = new Dictionary<string, Dictionary<string, BVal>>(StringComparer.OrdinalIgnoreCase);
                foreach (var img in main.Images)
                {
                    var d = new Dictionary<string, BVal>(StringComparer.OrdinalIgnoreCase);
                    foreach (var n in resultNames) { var a = bs.Resolve(n); BVal v; if (a != null && img.Result.Values.TryGetValue(a, out v)) d[n] = v; }
                    per[img.Name] = d;
                }
                BenchRecordings.SavePrediction(jobFile, designHash, per, approximate);
            }
            var res = new ToolResult().Text(sb.ToString().TrimEnd());
            res.Evidence = Json.Obj("kind", "bench", "design", designHash, "errors", issues.Count(i => i.Severity == "error"), "n", images.Count, "right", main.Right, "considered", main.Considered,
                                    "approximate", approximate, "incomplete", incomplete, "recorded", recordedImages, "runs", runs.Count);
            Session.Note("bench", "Benched " + images.Count + " image(s) on this PC: " + main.Right + " of " + main.Considered + " as labelled" +
                                  (runs.Count > 1 ? ", " + runs.Count + " settings tried" : "") + (incomplete ? " (needs Vision Suite)" : approximate ? " (approximate)" : ""));
            return res;
        }

        /// <summary>What the job sends per image (the camera Online; the emulator shows #ERR in these cells): one line per
        /// image with each output cell that sent something, then the cells that sent nothing on any image.</summary>
        static void OutputLines(StringBuilder sb, BenchSheet bs, ComboRun run)
        {
            var cells = run.Images.SelectMany(i => i.Result.Outputs.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                           .Select(a => { int c, r; CellAddr.TryParse(a, out c, out r); return new { a, c, r }; })
                           .OrderBy(x => x.r).ThenBy(x => x.c).Select(x => x.a).ToList();
            if (cells.Count == 0) return;
            sb.AppendLine();
            sb.AppendLine("Outputs (what the camera sends Online, nothing is sent from here; Vision Suite's emulator shows #ERR in these cells):");
            string previous = null;
            int same = 0, shown = 0;
            foreach (var img in run.Images)
            {
                var parts = cells.Select(a => { string o; return img.Result.Outputs.TryGetValue(a, out o) && !o.EndsWith(": -") ? Short(bs, a) + " " + o : null; })
                                 .Where(x => x != null).ToList();
                var line = parts.Count == 0 ? "nothing sent" : string.Join(" | ", parts.ToArray());
                if (line == previous) { same++; continue; }
                if (same > 0) { sb.AppendLine("  (the same on the next " + same + " image(s))"); same = 0; }
                if (shown++ >= 12) { sb.AppendLine("- ... (" + (run.Images.Count - run.Images.IndexOf(img)) + " more image(s))"); previous = null; break; }
                sb.AppendLine("- " + img.Name + ": " + line);
                previous = line;
            }
            if (same > 0) sb.AppendLine("  (the same on the next " + same + " image(s))");
            var never = cells.Where(a => run.Images.All(i => { string o; return !i.Result.Outputs.TryGetValue(a, out o) || o.EndsWith(": -"); })).ToList();
            if (never.Count > 0)
                sb.AppendLine("Sent on no image (their event did not fire; give Event or Button cells with inputs=): " + string.Join(", ", never.Select(a => Short(bs, a)).ToArray()) + ".");
        }

        static string Short(BenchSheet bs, string addr) { return ShortName(NameOrAddr(bs, addr)); }

        static string NameOrAddr(BenchSheet bs, string addr)
        {
            var c = bs.CellAt(addr);
            return c != null && c.Name.Length > 0 ? c.Name : addr;
        }

        static string ShortName(string n)
        {
            foreach (var p in new[] { "Result_", "Setting_" }) if (n.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return n.Substring(p.Length);
            return n;
        }

        /// <summary>A value in a report line; what only Vision Suite knows (training, timing, a tool without a recording)
        /// says so instead of #ERR.</summary>
        static string Shown(BVal v)
        {
            if (!v.IsError) return v.Show();
            if (v.Text != null && (v.Text.StartsWith("not on the bench", StringComparison.Ordinal) || v.Text.StartsWith("needs Vision Suite", StringComparison.Ordinal))) return "(Vision Suite)";
            return "#ERR";
        }

        static string Combo(BenchSheet bs, List<KeyValuePair<string, BVal>> settings)
        {
            return settings.Count == 0 ? "the design's values" : string.Join(", ", settings.Select(kv => Short(bs, kv.Key) + " " + SettingText(kv.Value)).ToArray());
        }

        /// <summary>A setting as the engineer would read it: a number or text, or a region / point's numbers.</summary>
        static string SettingText(BVal v)
        {
            if (v.Kind != BKind.Struct) return v.Show();
            var o = v.Obj;
            if (o.Type == "Point") return "(" + Bench.Fmt(o.X) + ", " + Bench.Fmt(o.Y) + ")";
            return "(" + Bench.Fmt(o.X) + ", " + Bench.Fmt(o.Y) + ", " + Bench.Fmt(o.W) + " x " + Bench.Fmt(o.H) +
                   (o.Angle != 0 ? ", angle " + Bench.Fmt(o.Angle) : "") + (o.Curve != 0 ? ", curve " + Bench.Fmt(o.Curve) : "") + ")";
        }

        sealed class ImageRun
        {
            public string File, Name, Label, ExpectCell;
            public BenchResult Result;
            public BVal Got;
            public double? Want;
            public int Quality;

            public bool? Right
            {
                get
                {
                    if (Want == null || Got == null || Got.IsError || Quality == 2) return null;
                    return Math.Abs(Bench.Num(Got) - Want.Value) < 1e-6;
                }
            }

            public string Verdict()
            {
                string got;
                if (Got == null) got = "?";
                else if (Got.IsError) got = Quality == 2 ? "needs Vision Suite" : "#ERR";
                else if (ExpectCell == "Result_Pass") got = Bench.Num(Got) != 0 ? "PASS" : "FAIL";
                else got = ShortName(ExpectCell) + " " + Got.Show();
                var right = Right;
                return got + (right == true ? " ✓" : right == false ? " ✗ (labelled " + Label + ")" : "");
            }
        }

        sealed class ComboRun
        {
            public List<KeyValuePair<string, BVal>> Settings;
            public readonly List<ImageRun> Images = new List<ImageRun>();
            public int Right { get { return Images.Count(i => i.Right == true); } }
            public int Considered { get { return Images.Count(i => i.Right != null); } }

            public string Summary()
            {
                int unlabelled = Images.Count(i => i.Want == null), unknown = Images.Count(i => i.Want != null && i.Right == null);
                var wrong = Images.Where(i => i.Right == false).Select(i => i.Name).ToList();
                return "Predicted: " + Right + " of " + Considered + " labelled image(s) decided as labelled" +
                       (wrong.Count > 0 ? " (not: " + string.Join(", ", wrong.Take(6).ToArray()) + (wrong.Count > 6 ? " +" + (wrong.Count - 6) : "") + ")" : "") +
                       (unknown > 0 ? "; " + unknown + " not predicted" : "") + (unlabelled > 0 ? "; " + unlabelled + " unlabelled" : "") + ".";
            }

            public string Short()
            {
                var wrong = Images.Where(i => i.Right == false).Select(i => i.Name).ToList();
                var pass = Images.Where(i => i.ExpectCell == "Result_Pass" && i.Got != null && !i.Got.IsError).ToList();
                var counts = pass.Count > 0 ? pass.Count(i => Bench.Num(i.Got) != 0) + " PASS, " + pass.Count(i => Bench.Num(i.Got) == 0) + " FAIL" : null;
                var labelled = Considered > 0 ? Right + " of " + Considered + " as labelled" + (wrong.Count > 0 ? " (not: " + string.Join(", ", wrong.Take(4).ToArray()) + (wrong.Count > 4 ? " +" + (wrong.Count - 4) : "") + ")" : "") : null;
                return string.Join("; ", new[] { counts, labelled }.Where(x => x != null).ToArray()) + (counts == null && labelled == null ? "no result predicted" : "");
            }
        }
    }
}
