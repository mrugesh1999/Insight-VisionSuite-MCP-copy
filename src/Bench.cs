using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace IsvsMcp
{
    // =====================================================================================================================
    // The bench: a design's spreadsheet worked out on this PC, without Vision Suite.
    //
    // A vision job has three layers. The image tools (PatMax, Edge AI, blobs, edges, histograms ...) turn pixels into
    // numbers; getters (GetX, GetScore, HistMean ...) read those numbers out of the tools' structures; and the decision
    // layer (thresholds, InRange, If, And, counts, the pass cell) turns them into PASS/FAIL. Almost every round of tuning
    // changes only the decision layer or a region, so the bench does not try to be an In-Sight clone:
    //
    //   - the decision layer (math, logic, text, statistics, controls, structures, geometry) is worked out exactly;
    //   - what Cognex's tools produced is replayed from a Vision Suite run that recorded every cell (a read='copy' run),
    //     matched by content (the formula and everything it reads, not the address), so a moved row still matches and a
    //     changed tool, region or setting does not;
    //   - a few cheap measurements are worked out locally when there is no recording for them (ExtractHistogram and the
    //     Hist* getters), and a locator can be stood in for by the connector's own ring or blob finder, or by positions
    //     Claude measured. Those values are approximate and are labelled so.
    //
    // Nothing here counts as a run in the application plan: the bench predicts, Vision Suite verifies.
    // =====================================================================================================================

    public enum BKind { Number, Text, Empty, Error, Struct, List }

    /// <summary>A value on the bench: number, text, empty, error, structure or a range of values.</summary>
    public sealed class BVal
    {
        public BKind Kind;
        public double Num;
        /// <summary>The text, or an error's message.</summary>
        public string Text;
        public BStruct Obj;
        public List<BVal> Items;

        public static readonly BVal EmptyVal = new BVal { Kind = BKind.Empty };
        public static BVal N(double d) { return new BVal { Kind = BKind.Number, Num = d }; }
        public static BVal B(bool b) { return N(b ? 1 : 0); }
        public static BVal T(string s) { return new BVal { Kind = BKind.Text, Text = s ?? "" }; }
        public static BVal E(string message) { return new BVal { Kind = BKind.Error, Text = message ?? "error" }; }
        public static BVal S(BStruct o) { return new BVal { Kind = BKind.Struct, Obj = o }; }
        public static BVal L(List<BVal> items) { return new BVal { Kind = BKind.List, Items = items }; }

        public bool IsError { get { return Kind == BKind.Error; } }
        public bool IsNumber { get { return Kind == BKind.Number || Kind == BKind.Empty; } }

        /// <summary>The value as In-Sight shows it in a report line.</summary>
        public string Show()
        {
            switch (Kind)
            {
                case BKind.Number: return Bench.Fmt(Num);
                case BKind.Text: return Text;
                case BKind.Empty: return "";
                case BKind.Error: return "#ERR";
                case BKind.Struct: return Obj.Type;
                default: return "(" + (Items == null ? 0 : Items.Count) + " cells)";
            }
        }

        /// <summary>The value for a JSON record: a number, a text, {"err": message}, or null for a structure.</summary>
        public object ToJson()
        {
            switch (Kind)
            {
                case BKind.Number: return JsonNumber.From(Num);
                case BKind.Empty: return JsonNumber.From(0L);
                case BKind.Text: return Text;
                case BKind.Error: return Json.Obj("err", Text);
                default: return null;
            }
        }

        public static BVal FromJson(object v)
        {
            if (v == null) return null;
            if (v is JsonNumber) return N(((JsonNumber)v).Value);
            var s = v as string;
            if (s != null) return T(s);
            var o = v as JsonObject;
            if (o != null && o.Has("err")) return E(o.Str("err"));
            if (v is bool) return B((bool)v);
            return null;
        }
    }

    /// <summary>A structure a function returns: a region, a histogram, found patterns, a control ...</summary>
    public sealed class BStruct
    {
        public string Type;
        /// <summary>Pose in image coordinates: the origin corner of a region, the centre of a circle or annulus, a point,
        /// the first end of a line.</summary>
        public double X, Y, Angle, W, H, Curve, R1, R2, X1, Y1, Dist;
        public int[] Hist;
        public long Count;
        /// <summary>Found items: x, y, angle, score, scale.</summary>
        public List<double[]> Found;
        /// <summary>A composite region's shapes: true adds, false subtracts.</summary>
        public List<KeyValuePair<bool, BStruct>> Shapes;
        /// <summary>A colour histogram's channels: R, G, B, H, S, I.</summary>
        public int[][] Channels;
        public string Text;
        public GrayImage Image;
        /// <summary>Where a stand-in came from, for the report ("rings stand-in").</summary>
        public string Note;
        /// <summary>Found items with named results (blobs: x, y, area, angle, perimeter ...), best first.</summary>
        public List<Dictionary<string, double>> Items;
        /// <summary>Per item, the outline points in image coordinates (x0, y0, x1, y1 ...), for BoundingRectangle.</summary>
        public List<float[]> Outlines;
        /// <summary>Named results of the structure itself (score, contrast, chi2, sigma, thresh ...).</summary>
        public Dictionary<string, double> F;
        /// <summary>A fit's signed distance of each input point.</summary>
        public double[] Dists;
        /// <summary>A trained pattern (the bench's template).</summary>
        public object Template;
        /// <summary>The fields of an output or input buffer (FormatOutputBuffer, ReadUserDataBuffer).</summary>
        public List<BenchField> Fields;
        /// <summary>What a StoreData holds, newest first (numbers, texts or structures).</summary>
        public List<BVal> Held;

        public BStruct Copy() { return (BStruct)MemberwiseClone(); }

        public double Field(string name, double fallback)
        {
            double v;
            return F != null && F.TryGetValue(name, out v) ? v : fallback;
        }
    }

    /// <summary>A locator stood in for on the bench: positions found by the connector's own finders, or given.</summary>
    public sealed class BenchStandIn
    {
        /// <summary>rings | blobs | found</summary>
        public string Kind;
        public double Radius, MinSpacing, MinScore = 0.35;
        public int Threshold = -1, MinArea = 50, MaxItems = 100;
        public bool Dark;
        /// <summary>Given positions (x, y, angle, score) for every image, or per image name (without extension).</summary>
        public List<double[]> Found;
        public Dictionary<string, List<double[]>> FoundByImage;

        public static BenchStandIn Parse(object spec)
        {
            var o = spec as JsonObject;
            if (o == null) throw new ToolException("A stand-in is an object such as {\"rings\": {\"radius\": 95}}, {\"blobs\": {\"threshold\": 90, \"dark\": true}} or {\"found\": [[x, y, angle, score], ...]}.");
            var s = new BenchStandIn();
            if (o.Has("rings"))
            {
                var r = o.Obj("rings") ?? new JsonObject();
                s.Kind = "rings";
                s.Radius = r.Num("radius", 0);
                if (s.Radius <= 0) throw new ToolException("A rings stand-in needs \"radius\" (the ring's radius in pixels, as analyze_image mode='rings' takes it).");
                s.MinSpacing = r.Num("min_spacing", s.Radius * 1.5);
                s.MinScore = r.Num("min_score", 0.35);
                s.MaxItems = (int)r.Num("max", 100);
            }
            else if (o.Has("blobs"))
            {
                var b = o.Obj("blobs") ?? new JsonObject();
                s.Kind = "blobs";
                s.Threshold = (int)b.Num("threshold", -1);
                s.Dark = b.Bool("dark");
                s.MinArea = (int)b.Num("min_area", 50);
                s.MaxItems = (int)b.Num("max", 100);
            }
            else if (o.Has("found"))
            {
                s.Kind = "found";
                var f = o["found"];
                if (f is List<object>) s.Found = Points((List<object>)f);
                else if (f is JsonObject)
                {
                    s.FoundByImage = new Dictionary<string, List<double[]>>(StringComparer.OrdinalIgnoreCase);
                    foreach (var kv in (JsonObject)f)
                    {
                        var key = System.IO.Path.GetFileNameWithoutExtension(kv.Key);
                        if (kv.Value is List<object>) s.FoundByImage[kv.Key == "*" ? "*" : key] = Points((List<object>)kv.Value);
                    }
                }
                else throw new ToolException("\"found\" is a list of [x, y, angle, score] or an object of such lists by image name ('*' for the rest).");
            }
            else throw new ToolException("A stand-in names its finder: rings, blobs or found.");
            return s;
        }

        static List<double[]> Points(List<object> list)
        {
            var res = new List<double[]>();
            foreach (var p in list)
            {
                var a = p as List<object>;
                if (a == null || a.Count < 2) throw new ToolException("Each found item is [x, y] or [x, y, angle, score].");
                res.Add(new[] { Json.AsDouble(a[0]), Json.AsDouble(a[1]), a.Count > 2 ? Json.AsDouble(a[2]) : 0, a.Count > 3 ? Json.AsDouble(a[3]) : 100, 1 });
            }
            return res;
        }

        public string Describe()
        {
            switch (Kind)
            {
                case "rings": return "rings stand-in (radius " + Bench.Fmt(Radius) + " px)";
                case "blobs": return "blobs stand-in (" + (Dark ? "dark" : "bright") + ", threshold " + (Threshold < 0 ? "auto" : Threshold.ToString(CultureInfo.InvariantCulture)) + ")";
                default: return "given positions";
            }
        }
    }

    /// <summary>One cell whose local value was compared with what Vision Suite recorded for the same content.</summary>
    public sealed class BenchAgreement
    {
        public string Cell, Function;
        public bool Approx, Same;
        public BVal Local, Recorded;
    }

    /// <summary>What one image's bench run worked out.</summary>
    public sealed class BenchResult
    {
        public string Image;
        public readonly Dictionary<string, BVal> Values = new Dictionary<string, BVal>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Per cell: 0 exact (decision layer or recorded by Vision Suite), 1 approximate (a local measurement or
        /// a stand-in was used), 2 missing (needs a Vision Suite recording).</summary>
        public readonly Dictionary<string, int> Quality = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Cells that need Vision Suite (no recording, no local version), with the function they call.</summary>
        public readonly Dictionary<string, string> Missing = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Cells the bench does not run at all (timing, training, outputs), with why.</summary>
        public readonly Dictionary<string, string> Skipped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<BenchAgreement> Agreement = new List<BenchAgreement>();
        public int RecordedUsed, LocalMeasured;
        /// <summary>The Cognex tools the bench worked out itself on this image, with the number of cells each.</summary>
        public readonly Dictionary<string, int> LocalTools = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Per output cell, what the camera would send Online on this image ("WriteDiscrete: OUT0=1 ...";
        /// "...: -" when its event did not fire).</summary>
        public readonly Dictionary<string, string> Outputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public int QualityOf(string addr) { int q; return Quality.TryGetValue(addr, out q) ? q : 0; }
    }

    /// <summary>A design's sheet on the bench: parsed once, worked out per image.</summary>
    public sealed class BenchSheet
    {
        public const int Exact = 0, Approx = 1, Vision = 2;

        readonly Dictionary<string, Cell> cells = new Dictionary<string, Cell>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Bench.Node> parsed = new Dictionary<string, Bench.Node>();
        Dictionary<string, string> hashes;
        readonly Dictionary<string, int> tclass = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, BVal> overrides = new Dictionary<string, BVal>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, BenchStandIn> standIns = new Dictionary<string, BenchStandIn>(StringComparer.OrdinalIgnoreCase);
        // values from outside the camera (inputs=), per cell: by image name, "*" for every image
        readonly Dictionary<string, Dictionary<string, BVal>> inputs = new Dictionary<string, Dictionary<string, BVal>>(StringComparer.OrdinalIgnoreCase);
        public readonly Sheet Sheet;
        /// <summary>The image patterns are trained on (the design's training image, as the build trains them); null: the
        /// image being run.</summary>
        public GrayImage TrainingImage;
        public string TrainingImageName;

        public BenchSheet(Sheet sheet)
        {
            Sheet = sheet;
            foreach (var c in sheet.Cells)
            {
                int col, row;
                if (CellAddr.TryParse(c.Address, out col, out row)) cells[CellAddr.Format(col, row)] = c;
            }
        }

        public IEnumerable<Cell> Cells { get { return cells.Values; } }

        public Cell CellAt(string addr)
        {
            Cell c;
            return cells.TryGetValue(Bench.Norm(addr), out c) ? c : null;
        }

        /// <summary>The cell a setting name ('FailBelowPct', 'Setting_FailBelowPct'), a cell name or an address means.</summary>
        public string Resolve(string nameOrAddress)
        {
            if (string.IsNullOrWhiteSpace(nameOrAddress)) return null;
            var n = nameOrAddress.Trim().Trim('{', '}');
            int col, row;
            if (CellAddr.TryParse(n, out col, out row)) return CellAddr.Format(col, row);
            foreach (var cand in new[] { n, "Setting_" + n, "Result_" + n })
            {
                var c = cells.Values.FirstOrDefault(x => string.Equals(x.Name, cand, StringComparison.OrdinalIgnoreCase));
                if (c != null) return Bench.Norm(c.Address);
            }
            return null;
        }

        /// <summary>Sets a control's value (a setting the operator would change) for the next runs.</summary>
        public void Override(string addr, BVal v)
        {
            overrides[Bench.Norm(addr)] = v;
            hashes = null;
            tclass.Clear();
        }

        public void ClearOverrides() { overrides.Clear(); hashes = null; tclass.Clear(); }

        public void StandIn(string addr, BenchStandIn s) { standIns[Bench.Norm(addr)] = s; tclass.Clear(); }

        public bool HasStandIn(string addr) { return standIns.ContainsKey(Bench.Norm(addr)); }

        /// <summary>What a read cell receives, whether an Event fires, whether a Button is pressed: by image name (without
        /// extension), "*" for every other image.</summary>
        public void Input(string addr, Dictionary<string, BVal> perImage)
        {
            inputs[Bench.Norm(addr)] = new Dictionary<string, BVal>(perImage, StringComparer.OrdinalIgnoreCase);
            hashes = null;
            tclass.Clear();
        }

        public bool HasInput(string addr) { return inputs.ContainsKey(Bench.Norm(addr)); }

        /// <summary>The input of a cell on an image, or null (none given for it, or not for this image).</summary>
        internal BVal InputOf(string addr, string image)
        {
            Dictionary<string, BVal> per;
            if (addr == null || !inputs.TryGetValue(Bench.Norm(addr), out per)) return null;
            BVal v;
            if (image != null && per.TryGetValue(image, out v)) return v;
            return per.TryGetValue("*", out v) ? v : null;
        }

        internal Bench.Node Parse(string expr)
        {
            Bench.Node n;
            if (!parsed.TryGetValue(expr, out n)) { n = Bench.Parse(expr); parsed[expr] = n; }
            return n;
        }

        internal Bench.Node FormulaNode(Cell c)
        {
            var body = Formula.Body(c.Expression);
            return body.Length == 0 ? null : Parse(body);
        }

        internal Bench.Node EnableNode(Cell c)
        {
            var s = c.Enable as string;
            return string.IsNullOrWhiteSpace(s) ? null : Parse(s);
        }

        internal BVal OverrideOf(string addr)
        {
            BVal v;
            return overrides.TryGetValue(addr, out v) ? v : null;
        }

        // ------------------------------------------------------------------ content hashes

        /// <summary>Per address, a hash of what the cell computes: its formula with every reference replaced by the hash
        /// of the cell it reads, its enable, and a control's value. Two cells with the same hash compute the same thing on
        /// the same image, wherever they sit, so a Vision Suite recording is matched by content, not by address.</summary>
        public Dictionary<string, string> Hashes
        {
            get
            {
                if (hashes == null)
                {
                    hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var a in cells.Keys.ToList()) HashOf(a, visiting);
                }
                return hashes;
            }
        }

        string HashOf(string addr, HashSet<string> visiting)
        {
            string h;
            if (hashes.TryGetValue(addr, out h)) return h;
            Cell c;
            if (!cells.TryGetValue(addr, out c) || c.Expression.Length == 0) return "e";
            if (!visiting.Add(addr)) return "cycle";
            string text;
            if (c.IsText) text = "t|" + c.Expression;
            else if (addr == "A0") text = "img";
            else
            {
                Bench.Node node;
                try { node = FormulaNode(c); } catch (ToolException ex) { node = null; text = "bad|" + c.Expression + "|" + ex.Message; }
                if (node == null) text = "bad|" + c.Expression;
                else
                {
                    var sb = new StringBuilder();
                    Func<string, string> refHash = a => HashOf(a, visiting);
                    Bench.Canon(node, sb, refHash);
                    var call = node as Bench.CallNode;
                    text = call != null && Bench.IsControl(call.Name) ? "ctl|" + sb + "|" + ControlKey(addr, c, call) : "f|" + sb;
                    // the bench works out what the camera sends Online, the emulator shows #ERR: never the same content
                    if (Formula.FunctionNames(Formula.Body(c.Expression)).Any(Bench.IsSend)) text += "|online";
                    Dictionary<string, BVal> given;
                    if (inputs.TryGetValue(addr, out given))
                        text += "|in:" + string.Join(";", given.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => kv.Key + "=" + Bench.CanonInput(kv.Value)).ToArray());
                    var en = c.Enable as JsonNumber;
                    if (en != null && en.Value == 0) text += "|off";
                    var ex = EnableNode(c);
                    if (ex != null) { var esb = new StringBuilder(); Bench.Canon(ex, esb, refHash); text += "|en:" + esb; }
                }
            }
            visiting.Remove(addr);
            h = Bench.Sha(text);
            hashes[addr] = h;
            return h;
        }

        /// <summary>The value a control holds, for its hash: an override, else what the design or the saved job keeps.</summary>
        string ControlKey(string addr, Cell c, Bench.CallNode call)
        {
            var o = OverrideOf(addr);
            if (o != null) return "v:" + Bench.CanonValue(o);
            var v = Bench.ControlValue(this, c, call.Name);
            return v == null ? "?" : "v:" + Bench.CanonValue(v);
        }

        // ------------------------------------------------------------------ what can be worked out locally

        /// <summary>The worst function class over a cell and everything it reads: Exact (decision layer only), Approx (a
        /// local measurement or a stand-in), Vision (a Cognex tool the bench has no version of).</summary>
        public int TClass(string addr)
        {
            return TClass(Bench.Norm(addr), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        int TClass(string addr, HashSet<string> visiting)
        {
            int k;
            if (tclass.TryGetValue(addr, out k)) return k;
            Cell c;
            if (!cells.TryGetValue(addr, out c) || c.Expression.Length == 0 || c.IsText || addr == "A0") return Exact;
            if (standIns.ContainsKey(addr)) { tclass[addr] = Approx; return Approx; }
            if (!visiting.Add(addr)) return Exact;
            k = OwnClass(c);
            var refs = new List<string>();
            try
            {
                var n = FormulaNode(c);
                if (n != null) Bench.Refs(n, refs);
                var en = EnableNode(c);
                if (en != null) Bench.Refs(en, refs);
            }
            catch (ToolException) { k = Vision; }
            foreach (var r in refs) { if (k == Vision) break; k = Math.Max(k, TClass(r, visiting)); }
            visiting.Remove(addr);
            tclass[addr] = k;
            return k;
        }

        /// <summary>The worst class of the functions a cell itself calls.</summary>
        public int OwnClass(Cell c)
        {
            if (c == null || c.IsText || c.Expression.Length == 0) return Exact;
            if (standIns.ContainsKey(Bench.Norm(c.Address))) return Approx;
            int k = Exact;
            bool given = inputs.ContainsKey(Bench.Norm(c.Address));
            foreach (var f in Formula.FunctionNames(Formula.Body(c.Expression)))
                k = Math.Max(k, given && Bench.IsInput(f) ? Exact : Bench.FunctionClass(f));
            return k;
        }

        /// <summary>The first function of a cell the bench has no local version of (for the "needs Vision Suite" list).</summary>
        public string VisionFunction(Cell c)
        {
            if (c == null) return null;
            return Formula.FunctionNames(Formula.Body(c.Expression)).FirstOrDefault(f => Bench.FunctionClass(f) == Vision);
        }

        // ------------------------------------------------------------------ running

        /// <summary>Works out every cell on one image. <paramref name="recorded"/>: what a Vision Suite run recorded on this
        /// image, by content hash (null when there is none).</summary>
        public BenchResult Run(string imageName, GrayImage image, Dictionary<string, BVal> recorded, bool compare = true, string sequence = "")
        {
            var run = new BenchEval(this, imageName, image, recorded, compare);
            run.State = StateOf(sequence ?? "");
            // from what the job decides: the Result_* cells and the cells nothing reads; a tool whose readers all come
            // from the recording is never needed itself. Graphics come last and only draw: what they lack is not listed
            var all = Roots();
            // loops first: the cells they repeat hold their last pass when anything else reads them
            foreach (var a in TopLoops()) run.Value(a);
            foreach (var a in all.Where(a => !IsGraphic(a))) run.Value(a);
            run.Probe(() => { foreach (var a in all.Where(IsGraphic)) run.Value(a); });
            return run.Result;
        }

        /// <summary>Works out every cell, needed or not (the self-test's stand-in for a saved copy).</summary>
        public BenchResult RunAll(string imageName, GrayImage image)
        {
            var run = new BenchEval(this, imageName, image, null, false);
            foreach (var a in cells.Keys.ToList()) run.Value(a);
            return run.Result;
        }

        List<string> roots, topLoops;

        /// <summary>The Repeat and RepeatUntil cells that are not inside another loop's range, in address order.</summary>
        public List<string> TopLoops()
        {
            if (topLoops != null) return topLoops;
            var loops = new List<KeyValuePair<string, Bench.RangeNode>>();
            foreach (var c in cells.Values.OrderBy(x => x.Row).ThenBy(x => x.Col))
            {
                if (c.IsText || c.Expression.Length == 0) continue;
                Bench.CallNode call = null;
                try { call = FormulaNode(c) as Bench.CallNode; } catch (ToolException) { }
                if (call == null || !(call.Name.Equals("Repeat", StringComparison.OrdinalIgnoreCase) || call.Name.Equals("RepeatUntil", StringComparison.OrdinalIgnoreCase))) continue;
                loops.Add(new KeyValuePair<string, Bench.RangeNode>(Bench.Norm(c.Address), call.Args.Count > 0 ? Bench.LoopRange(call.Args[call.Args.Count - 1]) : null));
            }
            topLoops = loops.Where(l => !loops.Any(o => o.Key != l.Key && o.Value != null && Bench.InRange(o.Value, l.Key))).Select(l => l.Key).ToList();
            return topLoops;
        }

        /// <summary>A cell that only draws (Plot*, Status, ColorLabel ...).</summary>
        public bool IsGraphic(string addr)
        {
            var c = CellAt(addr);
            if (c == null || c.IsText) return false;
            Bench.CallNode call = null;
            try { call = FormulaNode(c) as Bench.CallNode; } catch (ToolException) { }
            return call != null && Bench.IsGraphicFunction(call.Name);
        }

        /// <summary>The Result_* cells and the cells no other cell reads, in address order.</summary>
        public List<string> Roots()
        {
            if (roots != null) return roots;
            var read = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in cells.Values)
            {
                if (c.IsText || c.Expression.Length == 0) continue;
                var refs = new List<string>();
                try
                {
                    var n = FormulaNode(c);
                    if (n != null) Bench.Refs(n, refs);
                    var en = EnableNode(c);
                    if (en != null) Bench.Refs(en, refs);
                }
                catch (ToolException) { }
                foreach (var r in refs) read.Add(r);
            }
            roots = cells.Values.Where(c => !c.IsText && c.Expression.Length > 0 &&
                                            (c.Name.StartsWith("Result_", StringComparison.OrdinalIgnoreCase) || !read.Contains(Bench.Norm(c.Address))))
                                .OrderBy(c => c.Row).ThenBy(c => c.Col).Select(c => Bench.Norm(c.Address)).ToList();
            return roots;
        }

        /// <summary>Values that do not change between the runs of one bench call (a sweep of a threshold): stand-ins and
        /// local measurements, by image and content hash, with their quality.</summary>
        internal readonly Dictionary<string, KeyValuePair<BVal, int>> Cache = new Dictionary<string, KeyValuePair<BVal, int>>(StringComparer.Ordinal);

        // what counters, registers and statistics hold, per run sequence (one per sweep combination), by cell
        readonly Dictionary<string, Dictionary<string, object>> states = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);

        internal Dictionary<string, object> StateOf(string sequence)
        {
            Dictionary<string, object> st;
            if (!states.TryGetValue(sequence, out st)) { st = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); states[sequence] = st; }
            return st;
        }

        /// <summary>Starts every counter, register and statistic afresh (as a job load does).</summary>
        public void ResetState() { states.Clear(); }

        readonly Dictionary<string, bool> dependsOnState = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The cell or something it reads keeps values between images: its value depends on the images before.</summary>
        public bool DependsOnState(string addr)
        {
            return DependsOnState(Bench.Norm(addr), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        bool DependsOnState(string addr, HashSet<string> visiting)
        {
            bool d;
            if (dependsOnState.TryGetValue(addr, out d)) return d;
            Cell c;
            if (!cells.TryGetValue(addr, out c) || c.IsText || c.Expression.Length == 0 || !visiting.Add(addr)) return false;
            d = Formula.FunctionNames(Formula.Body(c.Expression)).Any(Bench.IsStateful);
            if (!d)
            {
                var refs = new List<string>();
                try { var n = FormulaNode(c); if (n != null) Bench.Refs(n, refs); var en = EnableNode(c); if (en != null) Bench.Refs(en, refs); }
                catch (ToolException) { }
                d = refs.Any(r => DependsOnState(r, visiting));
            }
            visiting.Remove(addr);
            dependsOnState[addr] = d;
            return d;
        }

        internal BenchStandIn StandInOf(string addr)
        {
            BenchStandIn s;
            return standIns.TryGetValue(addr, out s) ? s : null;
        }
    }

    /// <summary>One image's evaluation: memoised cell values, the quality of each, the comparisons with the recording.</summary>
    internal sealed class BenchEval
    {
        readonly BenchSheet bs;
        readonly GrayImage image;
        readonly Dictionary<string, BVal> recorded;
        readonly bool compare;
        readonly HashSet<string> busy = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly BenchResult Result;
        int curQ;
        // while a recorded cell is worked out locally only to compare it, what it lacks is not what the job needs
        int probing;
        readonly Dictionary<string, KeyValuePair<bool, string>> probeLacks = new Dictionary<string, KeyValuePair<bool, string>>(StringComparer.OrdinalIgnoreCase);

        public BenchEval(BenchSheet bs, string imageName, GrayImage image, Dictionary<string, BVal> recorded, bool compare)
        {
            this.bs = bs;
            this.image = image;
            this.recorded = recorded;
            this.compare = compare;
            Result = new BenchResult { Image = imageName };
        }

        public GrayImage Image { get { return image; } }
        public BenchSheet Sheet { get { return bs; } }
        /// <summary>What the counters and registers of this run sequence hold, by cell.</summary>
        public Dictionary<string, object> State;
        /// <summary>The cell being worked out (a control reads its own state).</summary>
        public string CurrentAddr { get; private set; }
        /// <summary>The loops running now (Repeat, RepeatUntil), by their cell: the index and reset of this pass.</summary>
        public readonly Dictionary<string, BVal> ActiveLoops = new Dictionary<string, BVal>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Forgets a cell's value, so a loop works it out again in its next pass.</summary>
        public void Forget(string addr)
        {
            Result.Values.Remove(addr);
            Result.Quality.Remove(addr);
        }

        /// <summary>Raises the quality of the cell being worked out (a local measurement makes it approximate).</summary>
        public void Raise(int q) { if (q > curQ) curQ = q; }

        /// <summary>The cell being worked out needs Vision Suite after all (a filter type or option the bench does not model).</summary>
        public BVal NeedsVisionSuite(string what)
        {
            Raise(2);
            if (CurrentAddr != null) Lacks(CurrentAddr, true, what);
            return BVal.E("needs Vision Suite: " + what);
        }

        // image pyramids of this image's evaluation, by image and reduction factor
        readonly Dictionary<GrayImage, Dictionary<int, float[]>> pyramids = new Dictionary<GrayImage, Dictionary<int, float[]>>();

        internal float[] Reduced(GrayImage g, int f)
        {
            Dictionary<int, float[]> byF;
            if (!pyramids.TryGetValue(g, out byF)) { byF = new Dictionary<int, float[]>(); pyramids[g] = byF; }
            float[] r;
            if (!byF.TryGetValue(f, out r)) { r = Bench.Reduce(g, f); byF[f] = r; }
            return r;
        }

        public BVal Value(string addr)
        {
            addr = Bench.Norm(addr);
            BVal v;
            if (Result.Values.TryGetValue(addr, out v))
            {
                Raise(Result.QualityOf(addr));
                KeyValuePair<bool, string> lack;
                if (probing == 0 && probeLacks.TryGetValue(addr, out lack)) { Lacks(addr, lack.Key, lack.Value); probeLacks.Remove(addr); }
                return v;
            }
            if (busy.Contains(addr))
            {
                // a cell inside a running loop reads the loop cell: its index and reset (GetLoopCount, GetLoopReset)
                BVal loop;
                return ActiveLoops.TryGetValue(addr, out loop) ? loop : BVal.E("circular reference");
            }
            var c = bs.CellAt(addr);
            if (c == null || c.Expression.Length == 0) return BVal.EmptyVal;
            int save = curQ;
            var saveAddr = CurrentAddr;
            curQ = BenchSheet.Exact;
            busy.Add(addr);
            CurrentAddr = addr;
            try { v = Compute(addr, c); }
            catch (ToolException ex) { v = BVal.E(ex.Message); }
            finally { busy.Remove(addr); CurrentAddr = saveAddr; }
            Result.Values[addr] = v;
            Result.Quality[addr] = curQ;
            curQ = Math.Max(save, curQ);
            return v;
        }

        BVal Compute(string addr, Cell c)
        {
            if (c.IsText) return BVal.T(c.Expression.Substring(1));
            if (addr == "A0") return BVal.S(new BStruct { Type = "Image", Image = image });
            // a cell that is switched off keeps its last value on the camera: on the bench that is unknown
            var en = c.Enable as JsonNumber;
            if (en != null && en.Value == 0) return BVal.E("disabled");
            var enNode = bs.EnableNode(c);
            if (enNode != null)
            {
                var e = Bench.Eval(enNode, this);
                if (e.IsError || Bench.Num(e) == 0) return BVal.E("disabled");
            }
            string hash;
            bs.Hashes.TryGetValue(addr, out hash);
            var stand = bs.StandInOf(addr);
            if (stand != null)
            {
                Raise(BenchSheet.Approx);
                KeyValuePair<BVal, int> hit;
                var key = Result.Image + "|stand-in|" + addr;
                if (bs.Cache.TryGetValue(key, out hit)) return hit.Key;
                var sv = Bench.StandInValue(stand, image, Result.Image);
                bs.Cache[key] = new KeyValuePair<BVal, int>(sv, BenchSheet.Approx);
                return sv;
            }
            BVal rec = null;
            if (recorded != null && hash != null) recorded.TryGetValue(hash, out rec);
            int tc = bs.TClass(addr);
            int own = bs.OwnClass(c);
            bool history = bs.DependsOnState(addr);
            if (rec != null && tc != BenchSheet.Exact && !history)
            {
                // Cognex's own value for the same content; the local version (when there is one) is worked out only to
                // say how close the bench comes
                Result.RecordedUsed++;
                if (compare && own != BenchSheet.Vision && rec.Kind != BKind.Error)
                {
                    int save = curQ;
                    probing++;
                    BVal local;
                    try { local = Bench.Eval(bs.FormulaNode(c), this); }
                    finally { probing--; }
                    bool approx = curQ >= BenchSheet.Approx || own == BenchSheet.Approx;
                    curQ = save;
                    if (!local.IsError && (local.IsNumber || local.Kind == BKind.Text)) AddAgreement(addr, c, local, rec, approx);
                }
                return rec;
            }
            if (own == BenchSheet.Vision)
            {
                Raise(2);
                var fns = Formula.FunctionNames(Formula.Body(c.Expression)).Where(f => Bench.FunctionClass(f) == BenchSheet.Vision).ToList();
                var tool = fns.FirstOrDefault(f => Bench.SkipReason(f) == null);
                if (tool == null)
                {
                    var why = Bench.SkipReason(fns.FirstOrDefault() ?? "") ?? "not modelled";
                    Lacks(addr, false, why);
                    return BVal.E("not on the bench (" + why + ")");
                }
                Lacks(addr, true, tool);
                return BVal.E("needs Vision Suite: " + tool);
            }
            BVal v;
            if (own == BenchSheet.Approx)
            {
                var tool = Formula.FunctionNames(Formula.Body(c.Expression)).FirstOrDefault(f => Bench.FunctionClass(f) == BenchSheet.Approx);
                if (tool != null) { int cnt; Result.LocalTools.TryGetValue(tool, out cnt); Result.LocalTools[tool] = cnt + 1; }
            }
            if (own == BenchSheet.Approx && hash != null && !history)
            {
                // a local measurement: the same content on the same image measures the same, whatever else a sweep changes
                KeyValuePair<BVal, int> hit;
                var key = (Bench.IsTraining(c) ? "training" : Result.Image) + "|" + hash;
                if (bs.Cache.TryGetValue(key, out hit)) { v = hit.Key; Raise(hit.Value); }
                else { v = Bench.Eval(bs.FormulaNode(c), this); Raise(BenchSheet.Approx); bs.Cache[key] = new KeyValuePair<BVal, int>(v, curQ); }
                Result.LocalMeasured++;
            }
            else v = Bench.Eval(bs.FormulaNode(c), this);
            if (own == BenchSheet.Approx) Raise(BenchSheet.Approx);
            if (rec != null && compare && !history && (v.IsNumber || v.Kind == BKind.Text || v.IsError)) AddAgreement(addr, c, v, rec, curQ >= BenchSheet.Approx);
            return v;
        }

        /// <summary>Works something out without listing what it lacks (graphics, comparisons).</summary>
        public void Probe(Action work)
        {
            probing++;
            try { work(); } finally { probing--; }
        }

        /// <summary>A cell the bench cannot work out: an image tool without a recording (<paramref name="tool"/>) or a
        /// function it does not run (timing, training, outputs).</summary>
        void Lacks(string addr, bool tool, string what)
        {
            if (probing > 0) { probeLacks[addr] = new KeyValuePair<bool, string>(tool, what); return; }
            if (tool) Result.Missing[addr] = what; else Result.Skipped[addr] = what;
        }

        void AddAgreement(string addr, Cell c, BVal local, BVal rec, bool approx)
        {
            bool same;
            if (local.IsNumber && rec.IsNumber) same = Math.Abs(Bench.Num(local) - Bench.Num(rec)) <= 1e-6 * Math.Max(1, Math.Abs(Bench.Num(rec))) + 5e-4;
            else if (local.IsError || rec.IsError) same = local.IsError == rec.IsError;
            else same = local.Show() == rec.Show();
            Result.Agreement.Add(new BenchAgreement
            {
                Cell = addr, Function = Formula.FunctionNames(Formula.Body(c.Expression)).FirstOrDefault() ?? "value",
                Approx = approx, Same = same, Local = local, Recorded = rec
            });
        }
    }

    public static partial class Bench
    {
        // ================================================================= parsing

        internal abstract class Node { }
        internal sealed class NumNode : Node { public double V; }
        internal sealed class StrNode : Node { public string V, Raw; }
        internal sealed class RefNode : Node { public string Addr; }
        internal sealed class RangeNode : Node { public int C1, R1, C2, R2; }
        internal sealed class CallNode : Node { public string Name; public List<Node> Args; }
        internal sealed class UnNode : Node { public string Op; public Node X; }
        internal sealed class BinNode : Node { public string Op; public Node A, B; }

        internal static Node Parse(string expr)
        {
            var errors = new List<string>();
            var raw = Formula.Tokenize(expr, errors);
            if (errors.Count > 0) throw new ToolException(errors[0]);
            // only In-Sight's operators: a formula that uses another one would not be taken by Vision Suite as written
            var toks = Formula.SplitOperators(raw);
            foreach (var t in toks)
                if (t.Kind == TokKind.Op)
                {
                    var problem = Formula.OperatorProblem(t.Text);
                    if (problem != null) throw new ToolException(problem + ".");
                }
            var p = new Parser { Toks = toks };
            var n = p.Expr();
            if (p.I < toks.Count) throw new ToolException("Unexpected '" + toks[p.I].Text + "' at position " + toks[p.I].Pos);
            return n;
        }

        sealed class Parser
        {
            public List<Token> Toks;
            public int I;
            static readonly string[][] Levels =
            {
                new[] { "||" }, new[] { "&&" }, new[] { "==", "=", "!=", "<>" }, new[] { "<", ">", "<=", ">=" },
                new[] { "+", "-" }, new[] { "*", "/" }
            };

            Token Peek { get { return I < Toks.Count ? Toks[I] : null; } }

            public Node Expr() { return Level(0); }

            Node Level(int k)
            {
                if (k >= Levels.Length) return Unary();
                var a = Level(k + 1);
                while (Peek != null && Peek.Kind == TokKind.Op && Levels[k].Contains(Peek.Text))
                {
                    var op = Toks[I++].Text;
                    var b = Level(k + 1);
                    a = new BinNode { Op = op == "=" ? "==" : op == "<>" ? "!=" : op, A = a, B = b };
                }
                return a;
            }

            Node Unary()
            {
                var t = Peek;
                if (t != null && t.Kind == TokKind.Op && (t.Text == "!" || t.Text == "-" || t.Text == "+"))
                {
                    I++;
                    return new UnNode { Op = t.Text, X = Unary() };
                }
                return Primary();
            }

            Node Primary()
            {
                var t = Peek;
                if (t == null) throw new ToolException("The formula ends too early.");
                I++;
                switch (t.Kind)
                {
                    case TokKind.Number:
                        return new NumNode { V = ParseNumber(t.Text) };
                    case TokKind.String:
                        return new StrNode { V = Unescape(t.Text), Raw = t.Text };
                    case TokKind.LParen:
                        {
                            var e = Expr();
                            Expect(TokKind.RParen, ")");
                            return e;
                        }
                    case TokKind.Ident:
                        {
                            if (Peek != null && Peek.Kind == TokKind.LParen)
                            {
                                I++;
                                var args = new List<Node>();
                                if (Peek != null && Peek.Kind == TokKind.RParen) { I++; return new CallNode { Name = t.Text, Args = args }; }
                                while (true)
                                {
                                    // an empty argument (f(a,,b)) is 0
                                    if (Peek != null && (Peek.Kind == TokKind.Comma || Peek.Kind == TokKind.RParen)) args.Add(new NumNode { V = 0 });
                                    else args.Add(Expr());
                                    if (Peek != null && Peek.Kind == TokKind.Comma) { I++; continue; }
                                    Expect(TokKind.RParen, ")");
                                    break;
                                }
                                return new CallNode { Name = t.Text, Args = args };
                            }
                            int c1, r1;
                            if (!CellAddr.TryParse(t.Text, out c1, out r1)) throw new ToolException("'" + t.Text + "' is not a cell, a function or a number.");
                            if (Peek != null && Peek.Kind == TokKind.Colon)
                            {
                                I++;
                                var t2 = Peek;
                                int c2, r2;
                                if (t2 == null || t2.Kind != TokKind.Ident || !CellAddr.TryParse(t2.Text, out c2, out r2)) throw new ToolException("A range needs a second cell after ':'.");
                                I++;
                                return new RangeNode { C1 = Math.Min(c1, c2), R1 = Math.Min(r1, r2), C2 = Math.Max(c1, c2), R2 = Math.Max(r1, r2) };
                            }
                            return new RefNode { Addr = CellAddr.Format(c1, r1) };
                        }
                    case TokKind.LBrace:
                        throw new ToolException("A {Name} reference is left in the formula: the layout did not resolve it.");
                    default:
                        throw new ToolException("Unexpected '" + t.Text + "' at position " + t.Pos);
                }
            }

            void Expect(TokKind k, string what)
            {
                if (Peek == null || Peek.Kind != k) throw new ToolException("Missing '" + what + "'.");
                I++;
            }
        }

        static double ParseNumber(string s)
        {
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return long.Parse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        static string Unescape(string quoted)
        {
            var s = quoted.Length >= 2 ? quoted.Substring(1, quoted.Length - 2) : "";
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch == '\\' && i + 1 < s.Length)
                {
                    char n = s[++i];
                    sb.Append(n == 'n' ? '\n' : n == 'r' ? '\r' : n == 't' ? '\t' : n);
                }
                else if (ch == '"' && i + 1 < s.Length && s[i + 1] == '"') { sb.Append('"'); i++; }
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        internal static void Refs(Node n, List<string> into)
        {
            var r = n as RefNode;
            if (r != null) { into.Add(r.Addr); return; }
            var g = n as RangeNode;
            if (g != null) { for (int row = g.R1; row <= g.R2; row++) for (int col = g.C1; col <= g.C2; col++) into.Add(CellAddr.Format(col, row)); return; }
            var c = n as CallNode;
            if (c != null) { foreach (var a in c.Args) Refs(a, into); return; }
            var u = n as UnNode;
            if (u != null) { Refs(u.X, into); return; }
            var b = n as BinNode;
            if (b != null) { Refs(b.A, into); Refs(b.B, into); }
        }

        /// <summary>A canonical print of a formula for its hash: function names in lower case, numbers in one form (hex as
        /// decimal), every operator in brackets, references as the hash of the cell they read. So whitespace, redundant
        /// brackets, 0xFF0000 against 16711680 and CountError against counterror do not change it.</summary>
        internal static void Canon(Node n, StringBuilder sb, Func<string, string> refHash)
        {
            if (n is NumNode) { sb.Append(CanonNumber(((NumNode)n).V)); return; }
            if (n is StrNode) { sb.Append('"').Append(((StrNode)n).V.Replace("\"", "\"\"")).Append('"'); return; }
            var r = n as RefNode;
            if (r != null) { sb.Append('@').Append(refHash(r.Addr)); return; }
            var g = n as RangeNode;
            if (g != null)
            {
                sb.Append('[');
                for (int row = g.R1; row <= g.R2; row++) for (int col = g.C1; col <= g.C2; col++) sb.Append(refHash(CellAddr.Format(col, row))).Append(';');
                sb.Append(']');
                return;
            }
            var c = n as CallNode;
            if (c != null)
            {
                sb.Append(c.Name.ToLowerInvariant()).Append('(');
                for (int i = 0; i < c.Args.Count; i++) { if (i > 0) sb.Append(','); Canon(c.Args[i], sb, refHash); }
                sb.Append(')');
                return;
            }
            var u = n as UnNode;
            if (u != null) { sb.Append('(').Append(u.Op); Canon(u.X, sb, refHash); sb.Append(')'); return; }
            var b = (BinNode)n;
            sb.Append('('); Canon(b.A, sb, refHash); sb.Append(b.Op); Canon(b.B, sb, refHash); sb.Append(')');
        }

        static string CanonNumber(double v)
        {
            return v == Math.Floor(v) && Math.Abs(v) < 1e15 ? ((long)v).ToString(CultureInfo.InvariantCulture) : v.ToString("R", CultureInfo.InvariantCulture);
        }

        internal static string CanonValue(BVal v)
        {
            switch (v.Kind)
            {
                case BKind.Number: return "n" + Math.Round(v.Num, 6).ToString("R", CultureInfo.InvariantCulture);
                case BKind.Empty: return "n0";
                case BKind.Text: return "s" + v.Text;
                case BKind.Error: return "err";
                case BKind.Struct:
                    {
                        var o = v.Obj;
                        var sb = new StringBuilder(o.Type);
                        foreach (var d in new[] { o.X, o.Y, o.Angle, o.W, o.H, o.Curve, o.R1, o.R2, o.X1, o.Y1 })
                            sb.Append(',').Append(Math.Round(d, 3).ToString("R", CultureInfo.InvariantCulture));
                        if (o.Shapes != null) foreach (var s in o.Shapes) sb.Append(s.Key ? "+" : "-").Append(CanonValue(BVal.S(s.Value)));
                        return sb.ToString();
                    }
                default: return "?";
            }
        }

        public static string Sha(string text)
        {
            using (var sha = SHA1.Create())
            {
                var b = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                var sb = new StringBuilder();
                for (int i = 0; i < 8; i++) sb.Append(b[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public static string Norm(string addr)
        {
            int c, r;
            return CellAddr.TryParse(addr, out c, out r) ? CellAddr.Format(c, r) : addr;
        }

        public static string Fmt(double d)
        {
            if (double.IsNaN(d)) return "NaN";
            return Math.Abs(d - Math.Round(d)) < 1e-9 ? Math.Round(d).ToString("0", CultureInfo.InvariantCulture) : d.ToString("0.###", CultureInfo.InvariantCulture);
        }

        // ================================================================= function classes

        /// <summary>Functions the bench works out exactly: math, logic, lookup, statistics, trigonometry, text, controls,
        /// structures, geometry without image data, the getters that read them and graphics (which draw only).</summary>
        static readonly HashSet<string> ExactFns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AcquireImage",
            // logic and lookup
            "And", "Or", "Not", "If", "InRange", "InTolerance", "BitAnd", "BitOr", "BitXor", "BitNot",
            "Choose", "Switch", "MaxI", "MinI", "NthMaxI", "NthMinI", "CountError", "ErrFree", "Column", "Row",
            // math, statistics, trigonometry
            "Abs", "Exp", "Int", "Mod", "Power", "Round", "RoundDown", "RoundUp", "Sqrt", "Sum", "Trunc",
            "Max", "Min", "Mean", "NthMax", "NthMin", "SDev", "SDevUnbiased",
            "ACos", "ASin", "ATan", "ATan2", "Cos", "Sin", "Tan", "Degrees", "Radians",
            // text
            "Code", "Concatenate", "Exact", "Find", "FormatString", "Stringf", "Left", "Right", "Len", "Lower", "Upper", "Mid",
            "Replace", "Strtol", "Substitute", "Token", "Trim", "Value",
            // controls
            "EditInt", "EditFloat", "CheckBox", "ListBox", "Button", "EditString", "EditRegion", "EditCompositeRegion", "EditPoint",
            // structures and geometry from numbers
            "Region", "Annulus", "Circle", "Point", "Line", "Fixture", "Cross",
            "PointToPointDistance", "PointToPointAngle", "PointToPoint", "PointToCircle", "CircleToCircle", "PointToLine",
            // getters (local when the structure they read is)
            "GetX", "GetY", "GetAngle", "GetWidth", "GetHeight", "GetCurve", "GetRadius", "GetString", "GetNFound", "GetScore",
            "GetScale", "GetDistance", "GetArea", "GetCount", "GetErrorString", "GetNSubregions",
            "HistCount", "HistMean", "HistSDev", "HistMin", "HistMax", "HistHead", "HistTail", "HistHeadPercentage",
            "HistTailPercentage", "HistThresh", "HistContrast", "HistSum", "HistSumSquare",
            "GetTrained", "GetPerimeter", "GetElongation", "GetHoles", "GetColor", "GetMinX", "GetMaxX", "GetMinY", "GetMaxY",
            "GetThresh", "GetChi2", "GetSigma", "GetNPointsUsed", "GetNPointUsed", "GetMaxDist", "GetMaxDistIndex", "GetContrast",
            // values kept between images (run in image order) and their getters
            "OneShot", "Count", "CountPassFail", "Accumulate", "ShiftRegister", "ComputeStats", "Latch", "LatchString",
            "ClockedSum", "Maximum", "Minimum", "StoreData", "Repeat", "RepeatUntil", "GetLoopCount", "GetLoopReset",
            "GetValue", "GetLatest", "GetMean", "GetMin", "GetMax", "GetSum", "GetSDev", "GetRange", "GetVariance", "GetNumSamples",
            "GetErrorCount", "GetPassCount", "GetFailCount", "GetTotalCount",
            // graphics and displays: they draw, nothing reads their value
            "PlotArc", "PlotCircle", "PlotCross", "PlotLine", "PlotPoint", "PlotRegion", "PlotString", "PlotCompositeRegion",
            "PlotGraphics", "Status", "MultiStatus", "ColorLabel", "Jump",
        };

        /// <summary>Cognex tools the bench has its own version of. Approximate: Cognex's algorithms (PatMax's geometric
        /// matching, its sub-pixel edge models, its blob and filter details) are its own, so a Vision Suite recording of the
        /// same cell always wins, and the bench says how close its version came where there is one.</summary>
        static readonly HashSet<string> ApproxFns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ExtractHistogram",
            // pattern match: a masked normalised correlation on an image pyramid, trained on the design's training image
            "TrainPatMaxRedLine", "FindPatMaxRedLine",
            // blobs
            "DetectBlobs", "BoundingRectangle",
            // edges
            "FindLine", "FindCircle",
            // image filters
            "Filter",
            // geometry fits and measures
            "LineFromNPoints", "CircleFromNPoints", "LineToLine", "LineToCircle", "MidLineToMidLine", "SegmentFromLines",
            // fixtures, sorting, pixels and colour
            "Fixtures", "SortBlobs", "GetPixelValue", "ExtractColorHistogram",
        };

        /// <summary>A cell whose value is a trained model: the same on every image, so it is worked out once per call.</summary>
        internal static bool IsTraining(Cell c)
        {
            var b = Formula.Body(c.Expression).TrimStart();
            return b.StartsWith("TrainPatMaxRedLine(", StringComparison.OrdinalIgnoreCase);
        }

        static readonly HashSet<string> ControlFns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "EditInt", "EditFloat", "CheckBox", "ListBox", "Button", "EditString", "EditRegion", "EditCompositeRegion", "EditPoint"
        };

        public static int FunctionClass(string name)
        {
            if (ExactFns.Contains(name) || CommsFns.Contains(name)) return BenchSheet.Exact;
            if (ApproxFns.Contains(name)) return BenchSheet.Approx;
            return BenchSheet.Vision;
        }

        public static bool IsControl(string name) { return ControlFns.Contains(name); }

        public static bool IsGraphicFunction(string name)
        {
            var fn = name.ToLowerInvariant();
            return fn.StartsWith("plot") || fn == "status" || fn == "multistatus" || fn == "colorlabel" || fn == "jump";
        }

        static readonly HashSet<string> TimingFns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SetJobTimeOut", "GetJobTimeOutElapsed", "GetJobTimeOutRemaining", "GetJobTimedOut", "GetTime", "GetAllTime", "GetElapsedTime",
            "GetExposureTimestamp", "Now", "GetClock", "Rand"
        };

        /// <summary>Values kept between images the bench does not model: image latches, and ClockedMax / ClockedMin, whose
        /// card does not say whether they sample before or after the update (no field job uses them).</summary>
        static readonly HashSet<string> StateFns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "LatchImage", "ClockedMax", "ClockedMin"
        };

        /// <summary>Functions that keep values between images, which the bench runs image after image in the order of the
        /// run (events-registers card): their values depend on the images before, so they are never replayed from a
        /// recording (Vision Suite's history is not the bench's) or cached.</summary>
        static readonly HashSet<string> StatefulFns = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "OneShot", "Count", "CountPassFail", "Accumulate", "ShiftRegister", "ComputeStats", "Latch", "LatchString",
            "ClockedSum", "Maximum", "Minimum", "StoreData", "Repeat", "RepeatUntil", "GetLoopCount", "GetLoopReset"
        };

        public static bool IsStateful(string name) { return StatefulFns.Contains(name); }

        /// <summary>Why the bench does not run a function at all, or null: timing (measured in Vision Suite and on the
        /// camera), training (patterns and classifiers are trained in Vision Suite), outputs (I/O, PLC, files, network) and
        /// values kept between images. Such cells are listed apart from the image tools that need a recording.</summary>
        public static string SkipReason(string name)
        {
            if (TimingFns.Contains(name)) return "timing";
            if (InputFns.Contains(name)) return "an input from outside the camera (give it with inputs=)";
            if (string.Equals(name, "Timer", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "Trigger", StringComparison.OrdinalIgnoreCase)) return "Online only (it raises events or acquisitions on the camera)";
            if (name.StartsWith("Train", StringComparison.OrdinalIgnoreCase) && FunctionClass(name) == BenchSheet.Vision) return "training";
            if (name.StartsWith("Write", StringComparison.OrdinalIgnoreCase) || Formula.CommsFunctions.Contains(name)) return "outputs";
            if (string.Equals(name, "LatchImage", StringComparison.OrdinalIgnoreCase)) return "kept between images (an image latch)";
            if (StateFns.Contains(name)) return "kept between images (when it samples its value is not documented)";
            return null;
        }

        /// <summary>The functions the bench works out locally (for the tool description and the guide).</summary>
        public static IEnumerable<string> LocalFunctions() { return ExactFns.Concat(CommsFns).Concat(ApproxFns).OrderBy(x => x, StringComparer.OrdinalIgnoreCase); }
    }
}
