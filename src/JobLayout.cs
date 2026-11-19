using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace IsvsMcp
{
    /// <summary>
    /// The standard Claude job layout ("layout template"). A design describes the job in plain terms - title, notes,
    /// settings, steps of Cognex tools, results, per-part tables - and this class places every cell in one consistent,
    /// easy-to-read Cognex-styled sheet:
    ///
    ///   row 0         title bar (A0 stays the image)
    ///   rows 1..3     how-it-works notes
    ///   STEP 1        settings (yellow EditInt/EditFloat boxes, named Setting_*)      | RESULT panel (named Result_*,
    ///                                                                                  |  total time Speed_TotalMs)
    ///                                                                                  | SPEED panel (per step, Speed_*)
    ///   STEP 2..      the tools, one labelled row each (formula in column D, note to its right)
    ///   last step     PASS/FAIL text drawn inside the image, top-left of the screen
    ///   outputs       SEND THE RESULT (optional "outputs" block): discrete lines, PLC packet, images, CSV log, all
    ///                 named Output_* in columns B..R, so the Cognex snippet framework columns S..Z stay free
    ///   tables        one row per found part (zebra rows, column headers)
    ///
    /// Formulas refer to other items by name in braces: {SliceTopPct} becomes $I$4, {FindCans} becomes $D$23.
    /// Inside tables: {i} (0-based row index), {n} (1-based), {r} (sheet row), {c:Head} (this row's cell in column
    /// Head), {c:Table/Head} (same index in another table), {first:Head} / {last:Head} (column ends, for Sum ranges).
    /// Anywhere: {cell:Table/Head/N} (row N of a table column, from 0, e.g. $H$161), fixed when the layout is placed.
    /// An 'enable' may be an expression ({c:Left?}&amp;&amp;{c:Right?}): it gets a helper cell and the enable points there.
    /// </summary>
    public static class JobLayout
    {

        /// <summary>
        /// Expands a design's "layout" (the standard layout template) into cells for an image of w x h pixels (0 when not
        /// known), merges the hand-placed "cells" (they win at the same address), resolves {Name} references and turns
        /// then.press into its steps. Designs without a layout pass through. import_to_vision_suite, preview_sheet and the
        /// bench all compile a design here, so they work on the same cells.
        /// </summary>
        public static JsonObject ExpandDesign(JsonObject args, int w, int h, List<string> notes)
        {
            var layout = args.Obj("layout");
            if (layout == null) return args;
            var lay = JobLayout.Expand(layout, w, h);
            var raw = (args.Arr("cells") ?? new List<object>()).OfType<JsonObject>().Select(c => { var x = new JsonObject(); foreach (var kv in c) x[kv.Key] = kv.Value; return (object)x; }).ToList();
            JobLayout.ResolveCells(raw, lay);
            var rawAddrs = new HashSet<string>(raw.OfType<JsonObject>().Select(c => CellAddr.Normalize(c.Str("cell"))), StringComparer.OrdinalIgnoreCase);
            // a hand-placed cell on the helper of an 'enable' expression would silently become that enable
            var onHelper = lay.EnableHelpers.Where(rawAddrs.Contains).ToList();
            if (onHelper.Count > 0)
                throw new ToolException("Hand-placed cell(s) " + string.Join(", ", onHelper.ToArray()) + " sit where the layout put the helper cell of an 'enable' expression " +
                                        "(right after a step row's formulas, or right of a table): move them, or give that row or column room.");
            var merged = new List<object>();
            int replaced = 0;
            foreach (var c in lay.Cells.OfType<JsonObject>())
            {
                if (rawAddrs.Contains(CellAddr.Normalize(c.Str("cell")))) { replaced++; continue; }
                merged.Add(c);
            }
            merged.AddRange(raw);
            var copy = new JsonObject();
            foreach (var kv in args) if (kv.Key != "layout") copy[kv.Key] = kv.Value;
            copy["cells"] = merged;
            var then = new List<object>(lay.Then);
            foreach (var st in (args.Arr("then") ?? new List<object>()).OfType<JsonObject>())
            {
                var stc = (st.Arr("cells") ?? new List<object>()).OfType<JsonObject>().Select(c => { var x = new JsonObject(); foreach (var kv in c) x[kv.Key] = kv.Value; return (object)x; }).ToList();
                JobLayout.ResolveCells(stc, lay);
                var st2 = new JsonObject(); foreach (var kv in st) if (kv.Key != "press") st2[kv.Key] = kv.Value; st2["cells"] = stc;
                var press = st.Str("press");
                if (press != null)
                {
                    // press a Train button on its own image: its build switch stays 0 in the first paste, goes to 1 with
                    // this step's image shown (the pattern trains as the job runs on it) and back to 0
                    if (press.StartsWith("Setting_", StringComparison.OrdinalIgnoreCase)) press = press.Substring(8);
                    string sw;
                    if (!lay.Names.TryGetValue("Setting_" + press + "OnBuild", out sw))
                        throw new ToolException("then.press '" + press + "': the layout has no button setting '" + press + "' with \"build_trigger\": true.");
                    if (!st.Has("frame") && !st.Has("image"))
                        throw new ToolException("then.press '" + press + "' needs the image to train on: \"frame\" (a Record/Playback frame) or \"image\" (an image file).");
                    var addr = CellAddr.Normalize(sw.Replace("$", ""));
                    var tpl = merged.OfType<JsonObject>().FirstOrDefault(c => CellAddr.Normalize(c.Str("cell")) == addr);
                    if (tpl == null || !(tpl["state"] is JsonObject)) throw new ToolException("then.press '" + press + "': its switch " + addr + " is not in the design.");
                    Func<long, JsonObject> at = val => { var c = (JsonObject)Json.Parse(Json.Write(tpl)); ((JsonObject)c["state"])["value"] = JsonNumber.From(val); return c; };
                    ((JsonObject)tpl["state"])["value"] = JsonNumber.From(0L);
                    stc.Add(at(1));
                    if (!st2.Has("note")) st2["note"] = "press " + press + " on " + (st.Str("frame") != null ? "frame " + st.Str("frame") : System.IO.Path.GetFileName(st.Str("image")));
                    then.Add(st2);
                    then.Add(Json.Obj("note", "release " + press, "cells", new List<object> { at(0) }, "wait_ms", 300));
                    continue;
                }
                then.Add(st2);
            }
            copy["then"] = then;
            var v = copy.Obj("verify");
            if (v != null)
            {
                // verify may name layout items too, e.g. trained_cell: "{Model_Trained}"
                var v2 = new JsonObject();
                foreach (var kv in v) v2[kv.Key] = kv.Value is string && ((string)kv.Value).IndexOf('{') >= 0 ? JobLayout.ResolveText((string)kv.Value, lay) : kv.Value;
                copy["verify"] = v2;
            }
            var js = copy.Obj("job_status");
            if (js != null && (js.Str("cell") ?? "").IndexOf('{') >= 0)
            {
                // job_status may name a layout item too, e.g. cell: "{Pass}"
                var js2 = new JsonObject();
                foreach (var kv in js) js2[kv.Key] = kv.Value;
                js2["cell"] = JobLayout.ResolveText(js.Str("cell"), lay).Replace("$", "");
                copy["job_status"] = js2;
            }
            // the layout's operator view is set in Sensor > Custom View Settings by the build (a top-level custom_view wins)
            if (lay.CustomView != null && !copy.Has("custom_view")) copy["custom_view"] = lay.CustomView;
            notes.Add("Layout template: " + string.Join("; ", lay.Map.ToArray()) + "." + (replaced > 0 ? " " + replaced + " layout cell(s) replaced by hand-placed cells." : ""));
            notes.Add("Named cells: " + string.Join(", ", lay.Names.Where(kv => kv.Key.Contains("_") || !lay.Names.ContainsKey("Setting_" + kv.Key) && !lay.Names.ContainsKey("Result_" + kv.Key))
                                                                    .Select(kv => kv.Key + "=" + kv.Value.Replace("$", "")).Take(80).ToArray()));
            return copy;
        }

        // ------------------------------------------------------------------ Cognex styles

        static readonly int[] Charcoal = { 30, 30, 30 }, Yellow = { 255, 204, 0 }, DarkGrey = { 64, 64, 64 }, Light = { 242, 242, 242 },
                              Zebra = { 248, 248, 248 }, EditBg = { 255, 236, 153 }, White = { 255, 255, 255 }, Grey = { 90, 90, 90 };

        public static string Css(int[] bg, int[] fg, bool bold = false, bool italic = false, int size = 9, string align = null, string fmt = null)
        {
            var parts = new List<string>();
            Func<int[], string> rgba = c => string.Format(CultureInfo.InvariantCulture, "rgba({0},{1},{2},1.0)", c[0], c[1], c[2]);
            if (fg != null) parts.Add("color:" + rgba(fg) + ";");
            if (bg != null) parts.Add("background-color:" + rgba(bg) + ";");
            if (fmt != null) parts.Add("number-format: \"" + fmt + "\";");
            if (align != null) parts.Add("text-align: " + align + ";");
            if (bold || italic || size != 9) parts.Add("font: " + (bold ? "bold " : "") + (italic ? "italic " : "") + "\"Arial\" " + size + "pt ;");
            return ".cell {" + string.Join(" ", parts.ToArray()) + " }";
        }

        public static readonly string TitleStyle = Css(Charcoal, Yellow, bold: true, size: 10);
        public static readonly string SectionStyle = Css(Yellow, Charcoal, bold: true);
        public static readonly string ColHeadStyle = Css(DarkGrey, White, bold: true, align: "center");
        public static readonly string LabelStyle = Css(Light, Charcoal);
        public static readonly string ToolStyle = Css(Light, Charcoal, bold: true);
        public static readonly string NoteStyle = Css(null, Grey, italic: true);
        public static readonly string UnitStyle = Css(Light, Grey);
        public static readonly string BigStyle = Css(White, Charcoal, bold: true, size: 11, align: "center");
        public static readonly string MachineStyle = Css(null, Grey, align: "center");

        static string Fmt(int decimals) { return decimals <= 0 ? "0." : "0." + new string('0', Math.Min(decimals, 4)); }
        static string EditStyle(int decimals) { return Css(EditBg, Charcoal, bold: true, align: "center", fmt: Fmt(decimals)); }
        static string ValueStyle(int decimals, bool big = false) { return Css(White, Charcoal, bold: true, size: big ? 11 : 9, align: "center", fmt: Fmt(decimals)); }
        static string ToolValueStyle() { return Css(null, Charcoal, align: "center", fmt: "0."); }

        /// <summary>Named styles a design may use instead of raw CSS.</summary>
        static string NamedStyle(string s, int decimals, bool zebra)
        {
            if (string.IsNullOrEmpty(s)) return null;
            if (s.StartsWith(".cell", StringComparison.Ordinal)) return s;
            var bg = zebra ? Zebra : null;
            switch (s.ToLowerInvariant())
            {
                case "title": return TitleStyle;
                case "section": return SectionStyle;
                case "label": return LabelStyle;
                case "tool": return ToolStyle;
                case "note": return NoteStyle;
                case "unit": return UnitStyle;
                case "big": return BigStyle;
                case "machine": return MachineStyle;
                case "value": return ValueStyle(decimals);
                case "edit": return EditStyle(decimals);
                case "bold": return Css(bg, Charcoal, bold: true, align: "center");
                case "grey": return Css(bg, Grey, align: "center");
                case "number": return Css(bg, Charcoal, align: "center", fmt: Fmt(decimals));
                case "text": return Css(bg, Charcoal);
                default: throw new ToolException("Unknown style '" + s + "'. Use title, section, label, tool, note, unit, big, machine, value, edit, bold, grey, number, text or raw CSS (.cell {...}).");
            }
        }

        // ------------------------------------------------------------------ expansion

        public sealed class Result
        {
            public readonly List<object> Cells = new List<object>();
            public readonly List<object> Then = new List<object>();        // then-steps (e.g. training trigger back to 0)
            public readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Map = new List<string>();          // human-readable placement summary
            public readonly List<string> EnableHelpers = new List<string>(); // helper cells made for 'enable' expressions, e.g. E17
            public int LastRow;
            internal readonly List<Table> Tables = new List<Table>();
            /// <summary>The operator view the build sets in Sensor > Custom View Settings: {range, name, show_image,
            /// show_graphics}, or null.</summary>
            public JsonObject CustomView;
        }

        internal sealed class Table
        {
            public string Name;
            public int FirstRow, Rows;
            public readonly List<string> Heads = new List<string>();
            public readonly List<int> Cols = new List<int>();
            public int Col(string head)
            {
                for (int k = 0; k < Heads.Count; k++) if (string.Equals(Heads[k], head, StringComparison.OrdinalIgnoreCase)) return Cols[k];
                return -1;
            }
        }

        /// <summary>A layout cell with an 'enable', and where its helper cell goes should the enable turn out to be an
        /// expression: a step row's helper sits right after the row's formulas (its note moves one column right), a table
        /// column's helpers fill a column right of the table.</summary>
        sealed class EnableSlot
        {
            public JsonObject Cell, Note;
            public Table Table;          // null for a step row
            public int Column, Row;      // a step row: the helper's column; a table: the index of the enabled column
            public bool Zebra;
        }

        static string Abs(int col, int row) { return "$" + (char)('A' + col) + "$" + row.ToString(CultureInfo.InvariantCulture); }
        static string Rel(int col, int row) { return ((char)('A' + col)).ToString() + row.ToString(CultureInfo.InvariantCulture); }
        static int ColOf(string letter) { return char.ToUpperInvariant(letter[0]) - 'A'; }

        static JsonObject Text(string addr, string text, string style)
        {
            var o = Json.Obj("cell", addr, "text", text ?? "");
            if (style != null) o["style"] = style;
            return o;
        }

        static JsonObject Formula(string addr, string formula, string style, string name = null)
        {
            var o = Json.Obj("cell", addr, "formula", formula);
            if (style != null) o["style"] = style;
            if (!string.IsNullOrEmpty(name)) o["name"] = name;
            return o;
        }

        static void Band(List<object> cells, int row, int fromCol, int toCol, string style)
        {
            for (int c = fromCol; c <= toCol; c++) cells.Add(Json.Obj("cell", Rel(c, row), "style", style));
        }

        static int Decimals(JsonObject o, double value)
        {
            if (o.Has("decimals")) return Json.AsInt(o["decimals"], 0);
            return Math.Abs(value - Math.Round(value)) > 1e-9 ? 2 : 0;
        }

        static string CheckName(string name, string what)
        {
            if (string.IsNullOrEmpty(name)) throw new ToolException(what + " needs a 'name' (letters, digits and _ only, e.g. 'FindCans').");
            if (!Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]{0,120}$"))
                throw new ToolException(what + " name '" + name + "' is not allowed: In-Sight cell names use only letters, digits and _ and cannot start with a digit (no dots or spaces).");
            return name;
        }

        /// <summary>{Name} must mean one thing: a setting and a result both called "Confidence" made {Confidence} point at
        /// the result, and the job then failed with a misleading circular reference.</summary>
        private static void CheckUniqueNames(JsonObject layout, List<JsonObject> settings)
        {
            var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Action<string, string> claim = (name, where) =>
            {
                if (string.IsNullOrEmpty(name)) return;
                string first;
                if (seen.TryGetValue(name, out first))
                    throw new ToolException("The name '" + name + "' is used twice in the layout (" + first + " and " + where + "): {" + name +
                                            "} would point at only one of them. Rename one, e.g. '" + name + "Value'.");
                seen[name] = where;
            };
            foreach (var s in settings) claim(s.Str("name"), "a setting");
            foreach (var st in (layout.Arr("steps") ?? new List<object>()).OfType<JsonObject>())
                foreach (var r in (st.Arr("rows") ?? new List<object>()).OfType<JsonObject>()) claim(r.Str("name"), "a step row");
            foreach (var r in (layout.Arr("results") ?? new List<object>()).OfType<JsonObject>()) claim(r.Str("name"), "a result");
            foreach (var t in (layout.Arr("tables") ?? new List<object>()).OfType<JsonObject>()) claim(t.Str("name"), "a table");
        }

        /// <summary>Expands a layout into cell specs. Image size (width, height) places the result text when the
        /// display is rotated; pass 0 if unknown.</summary>
        public static Result Expand(JsonObject layout, int imageWidth, int imageHeight)
        {
            var res = new Result();
            var cells = res.Cells;
            const int B = 1, C = 2, D = 3, H = 7, I = 8, J = 9, L = 11, M = 12, S = 18, T = 19, U = 20, V = 21, W = 22, X = 23;
            var sz = layout.Arr("image_size");
            if (sz != null && sz.Count == 2) { imageWidth = Json.AsInt(sz[0]); imageHeight = Json.AsInt(sz[1]); }

            // ---- title and notes
            cells.Add(Text("B0", layout.Str("title") ?? "IN-SIGHT JOB", TitleStyle));
            Band(cells, 0, C, X, TitleStyle);
            var notes = (layout.Arr("notes") ?? new List<object>()).Select(Json.AsString).Where(n => !string.IsNullOrEmpty(n)).Take(3).ToList();
            for (int k = 0; k < notes.Count; k++) cells.Add(Text(Rel(B, 1 + k), notes[k], NoteStyle));
            int top = 1 + notes.Count;
            res.Map.Add("title row 0" + (notes.Count > 0 ? ", notes rows 1-" + notes.Count : ""));

            // ---- settings (left)
            var speed = layout["speed"];
            bool speedOn = !(speed is bool && !(bool)speed);
            var speedObj = speed as JsonObject ?? new JsonObject();
            var banner = layout.Obj("banner");
            var settings = (layout.Arr("settings") ?? new List<object>()).OfType<JsonObject>().ToList();
            if (speedOn && !settings.Any(s => string.Equals(s.Str("name"), "TimeLimitMs", StringComparison.OrdinalIgnoreCase)))
                settings.Add(Json.Obj("name", "TimeLimitMs", "label", "Time limit for the vision tools", "min", 100, "max", 60000,
                                      "value", Json.AsInt(speedObj["time_limit_ms"] ?? 10000, 10000), "unit", "ms"));
            bool rotSetting = banner != null && banner.Bool("rotated_setting") && imageWidth > 0 && imageHeight > 0;
            if (rotSetting)
                settings.Add(Json.Obj("name", "DisplayRotated", "label", "Image shown rotated 180 deg in Vision Suite?  (1 = yes)", "min", 0, "max", 1,
                                      "value", banner.Bool("rotated_default") ? 1 : 0, "unit", ""));
            // the outputs' switches and file server boxes are settings too (the outputs step comes after the result on the image)
            var outputs = layout.Obj("outputs");
            if (layout.Has("outputs") && outputs == null) throw new ToolException("'outputs' must be an object: {\"discrete\": [...], \"plc\": {...}, \"images\": {...}, \"data\": {...}}.");
            if (outputs != null) AddOutputSettings(outputs, settings);
            CheckUniqueNames(layout, settings);
            var decimalsOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);   // for PLC types and log formats
            cells.Add(Text(Rel(B, top), "STEP 1  -  SETTINGS  (safe to change)", SectionStyle));
            Band(cells, top, C, J, SectionStyle);
            int row = top + 1;
            var thenCells = new List<object>();
            var plots = new List<string[]>();   // { formula, label } drawn in the "show on the image" step
            var pendingRegions = new List<JsonObject>();
            // the operator view's range settings are its own controls: they are placed in the view, not in STEP 1
            var view = layout.Obj("custom_view");
            if (layout.Has("custom_view") && view == null) throw new ToolException("'custom_view' must be an object: {\"name\": \"Operator view\", \"rows\": [{\"label\", \"value\", \"min\", \"max\", \"unit\"}]}.");
            var viewSettings = ViewSettingNames(view, settings);
            foreach (var s in settings)
            {
                var name = CheckName(s.Str("name"), "A setting");
                if (viewSettings.Contains(name)) continue;
                var type = (s.Str("type") ?? (s.Bool("float") ? "float" : "number")).ToLowerInvariant();
                if (type != "number" && type != "int" && type != "float")
                {
                    row = PlaceControl(res, cells, thenCells, plots, pendingRegions, s, name, type, row);
                    continue;
                }
                double lo = s.Num("min", 0), hi = s.Num("max", 100), val = s.Num("value", lo);
                int dec = Decimals(s, val);
                bool isFloat = dec > 0 || s.Bool("float") || type == "float";
                if (isFloat && dec == 0 && type == "float") dec = 1;
                cells.Add(Text(Rel(B, row), s.Str("label") ?? name, LabelStyle));
                Band(cells, row, C, H, LabelStyle);
                Func<double, JsonNumber> num = x => isFloat ? JsonNumber.From(x) : JsonNumber.From((long)Math.Round(x));
                var ctl = Formula(Rel(I, row), (isFloat ? "EditFloat(" : "EditInt(") + Num(lo, isFloat) + "," + Num(hi, isFloat) + ")", EditStyle(dec), "Setting_" + name);
                ctl["state"] = Json.Obj("max", num(hi), "min", num(lo), "value", num(val));
                cells.Add(ctl);
                cells.Add(Text(Rel(J, row), s.Str("unit") ?? "", UnitStyle));
                res.Names[name] = Abs(I, row);
                res.Names["Setting_" + name] = Abs(I, row);
                decimalsOf[name] = decimalsOf["Setting_" + name] = isFloat ? Math.Max(dec, 1) : 0;
                if (s.Has("after_build"))
                {
                    var after = Formula(Rel(I, row), ctl.Str("formula"), ctl.Str("style"), "Setting_" + name);
                    after["state"] = Json.Obj("max", num(hi), "min", num(lo), "value", num(s.Num("after_build", 0)));
                    thenCells.Add(after);
                }
                row++;
            }
            int settingsEnd = row - 1;
            res.Map.Add("STEP 1 settings rows " + top + "-" + settingsEnd + " (values in column I)");

            // ---- results and speed (right)
            var results = (layout.Arr("results") ?? new List<object>()).OfType<JsonObject>().ToList();
            var pass = results.FirstOrDefault(r => r.Bool("pass"));
            if (pass != null) { results.Remove(pass); results.Insert(0, pass); }
            cells.Add(Text(Rel(L, top), "RESULT FOR THIS IMAGE", SectionStyle));
            Band(cells, top, M, X, SectionStyle);
            row = top + 1;
            string statusCell = null, totalCell = null, passName = null;
            var resultCells = new List<string>();
            var resultNames = new List<string>();
            var pending = new List<KeyValuePair<JsonObject, string>>();    // formulas resolved after every name is known
            foreach (var r in results)
            {
                var name = CheckName(r.Str("name"), "A result");
                int dec = Json.AsInt(r["decimals"] ?? 0, 0);
                cells.Add(Text(Rel(L, row), r.Str("label") ?? name, LabelStyle));
                Band(cells, row, M, S, LabelStyle);
                var cell = Formula(Rel(T, row), r.Str("formula") ?? "0", ValueStyle(dec, r.Bool("big")), "Result_" + name);
                pending.Add(new KeyValuePair<JsonObject, string>(cell, "result " + name));
                cells.Add(cell);
                res.Names[name] = Abs(T, row);
                res.Names["Result_" + name] = Abs(T, row);
                // -1 marks a text result (a CSV log prints it with %s)
                decimalsOf[name] = decimalsOf["Result_" + name] = IsTextFormula(r.Str("formula")) ? -1 : dec;
                resultCells.Add(Rel(T, row));
                resultNames.Add("Result_" + name);
                if (r == pass)
                {
                    cells.Add(Formula(Rel(U, row), "If(" + Rel(T, row) + ",\"PASS\",\"FAIL\")", BigStyle));
                    statusCell = Rel(U, row);
                    passName = "Result_" + name;
                    row++;
                    if (speedOn)
                    {
                        cells.Add(Text(Rel(L, row), "TOTAL INSPECTION TIME", LabelStyle));
                        Band(cells, row, M, S, LabelStyle);
                        totalCell = Rel(T, row);
                        res.Names["Speed_TotalMs"] = Abs(T, row);
                        cells.Add(Text(Rel(U, row), "ms", Css(null, Grey)));
                        row++;
                    }
                    continue;
                }
                if (!string.IsNullOrEmpty(r.Str("unit"))) cells.Add(Text(Rel(U, row), r.Str("unit"), Css(null, Grey)));
                row++;
            }
            if (speedOn && totalCell == null)
            {
                cells.Add(Text(Rel(L, row), "TOTAL INSPECTION TIME", LabelStyle));
                Band(cells, row, M, S, LabelStyle);
                totalCell = Rel(T, row);
                res.Names["Speed_TotalMs"] = Abs(T, row);
                cells.Add(Text(Rel(U, row), "ms", Css(null, Grey)));
                row++;
            }
            int resultsEnd = row - 1;
            res.Map.Add("RESULT panel L" + top + ":U" + resultsEnd + " (values in column T)");

            // ---- the operator view: an In-Sight Custom View for the HMI under STEP 1 (columns B..I)
            int viewEnd = settingsEnd;
            if (view != null) viewEnd = PlaceCustomView(res, cells, pending, view, settings, decimalsOf, passName, settingsEnd + 2, layout.Str("title"));

            // ---- steps: placed after the panels; rows are numbered now so names resolve everywhere
            var steps = (layout.Arr("steps") ?? new List<object>()).OfType<JsonObject>().ToList();
            var timed = new List<string[]>();   // { label, cell to wait for, or null + helper formula }
            var enableSlots = new List<EnableSlot>();
            int speedRows = speedOn ? 3 : 0;   // header + limit + timed-out
            // timed items are known before placement: count them for the speed panel size
            int timedCount = steps.Sum(st => (st.Arr("rows") ?? new List<object>()).OfType<JsonObject>().Count(rw => rw.Bool("timed")) + (st.Bool("timed") ? 1 : 0)) +
                             (layout.Arr("tables") ?? new List<object>()).OfType<JsonObject>().Count(t => t.Bool("timed"));
            if (speedOn) speedRows += timedCount + (timedCount > 0 ? 1 : 0);
            int speedTop = resultsEnd + 2;
            int stepsTop = Math.Max(viewEnd, speedOn ? speedTop + speedRows - 1 : resultsEnd) + 2;
            row = stepsTop;
            int stepNo = 2;
            var stepMap = new List<string>();
            foreach (var st in steps)
            {
                int headRow = row;
                cells.Add(Text(Rel(B, row), "STEP " + stepNo + "  -  " + (st.Str("title") ?? "TOOLS"), SectionStyle));
                Band(cells, row, C, X, SectionStyle);
                row++;
                var stepCells = new List<string>();
                foreach (var rw in (st.Arr("rows") ?? new List<object>()).OfType<JsonObject>())
                {
                    cells.Add(Text(Rel(B, row), rw.Str("label") ?? rw.Str("name") ?? "", ToolStyle));
                    Band(cells, row, C, C, ToolStyle);
                    var reg = rw.Obj("region");
                    if (reg != null)
                    {
                        // a region that follows a locator: placed right after it, so the fixture is known when it runs
                        var rn = CheckName(rw.Str("name"), "A region row");
                        PlaceRegion(res, cells, plots, pendingRegions, reg, rn, rw.Str("label") ?? rn, D, row);
                        if (!string.IsNullOrEmpty(rw.Str("note"))) cells.Add(Text(Rel(D + 2, row), rw.Str("note"), NoteStyle));
                        stepCells.Add(Rel(D, row));
                        row++;
                        continue;
                    }
                    var formulas = rw.Arr("formulas") != null ? rw.Arr("formulas").Select(Json.AsString).ToList() : new List<string> { rw.Str("formula") };
                    int col = D;
                    JsonObject enabled = null, noteCell = null;
                    for (int k = 0; k < formulas.Count; k++, col++)
                    {
                        if (formulas[k] == null) continue;
                        var nm = k == 0 && rw.Has("name") ? CheckName(rw.Str("name"), "A tool row") : null;
                        if (nm != null && rw.Has("decimals")) decimalsOf[nm] = Json.AsInt(rw["decimals"], 0);
                        var cell = Formula(Rel(col, row), formulas[k], NamedStyle(rw.Str("style"), Json.AsInt(rw["decimals"] ?? 0, 0), false) ?? ToolValueStyle(), nm);
                        if (rw.Has("enable") && k == 0) { cell["enable"] = rw["enable"]; enabled = cell; }
                        pending.Add(new KeyValuePair<JsonObject, string>(cell, "step row " + (rw.Str("label") ?? "")));
                        cells.Add(cell);
                        stepCells.Add(Rel(col, row));
                        if (nm != null) res.Names[nm] = Abs(col, row);
                    }
                    if (!string.IsNullOrEmpty(rw.Str("note"))) cells.Add(noteCell = Text(Rel(col, row), rw.Str("note"), NoteStyle));
                    if (enabled != null) enableSlots.Add(new EnableSlot { Cell = enabled, Note = noteCell, Column = col, Row = row });
                    if (rw.Bool("timed")) timed.Add(new[] { rw.Str("label") ?? rw.Str("name"), Rel(D, row), null });
                    row++;
                }
                if (st.Bool("timed") && stepCells.Count > 0) timed.Add(new[] { st.Str("title"), stepCells.Last(), null });
                stepMap.Add("STEP " + stepNo + " rows " + headRow + "-" + (row - 1));
                stepNo++;
            }

            // ---- result text on the image (inside it, top-left of the screen), and the regions with their Show boxes
            if (statusCell != null || (banner != null && banner.Has("details")) || plots.Count > 0)
            {
                int headRow = row;
                cells.Add(Text(Rel(B, row), "STEP " + stepNo + "  -  SHOW THE RESULT ON THE IMAGE", SectionStyle));
                Band(cells, row, C, X, SectionStyle);
                row++;
                cells.Add(Text(Rel(B, row), "Text on the image", ToolStyle));
                Band(cells, row, C, C, ToolStyle);
                string rot = rotSetting ? res.Names["DisplayRotated"] : null;
                Func<int, int, string> xy = (dx, dy) => rot == null
                    ? dx.ToString(CultureInfo.InvariantCulture) + "," + dy.ToString(CultureInfo.InvariantCulture)
                    : string.Format(CultureInfo.InvariantCulture, "If({0},{1},{2}),If({0},{3},{4})", rot, imageWidth - dx, dx, imageHeight - dy, dy);
                var color = statusCell != null ? "If(" + resultCells[0] + ",0x32CD32,0xFF0000)" : "0xFFCC00";
                int col = D;
                string details = banner != null ? banner.Str("details") : null;
                // where the text starts, in image pixels: banner "at" for PASS/FAIL (default 40,40), "details_at" for the
                // details line (default under it); put both where no part is, e.g. a free band along the top edge
                var at = BannerPoint(banner, "at", 40, 40, imageWidth, imageHeight);
                var dat = BannerPoint(banner, "details_at", at[0], statusCell != null ? at[1] + 230 : at[1], imageWidth, imageHeight);
                if (details != null)
                {
                    var dcell = Formula(Rel(D, row), details, MachineStyle);
                    pending.Add(new KeyValuePair<JsonObject, string>(dcell, "banner details"));
                    cells.Add(dcell);
                    col++;
                }
                if (statusCell != null) { cells.Add(Formula(Rel(col, row), "PlotString($A$0," + statusCell + "," + xy(at[0], at[1]) + "," + color + ",24,0,1)", MachineStyle)); col++; }
                if (details != null) { cells.Add(Formula(Rel(col, row), "PlotString($A$0," + Rel(D, row) + "," + xy(dat[0], dat[1]) + "," + color + "," + (statusCell != null ? 12 : 16) + ",0,1)", MachineStyle)); col++; }
                bool placed = banner != null && (banner.Has("at") || banner.Has("details_at"));
                if (statusCell != null || details != null)
                    cells.Add(Text(Rel(col, row), "PASS/FAIL (24 pt) and the details line (12 pt) are drawn inside the image, " +
                                                  (placed ? "at x " + at[0] + ", y " + at[1] + (details != null ? " and x " + dat[0] + ", y " + dat[1] : "") + " (image pixels), clear of the parts"
                                                          : "top-left of the screen") +
                                                  (rot != null ? " (setting " + rot.Replace("$", "") + ")." : "."), NoteStyle));
                // one row per four regions: each plot shows while its Show box is ticked
                for (int k = 0; k < plots.Count; k += 4)
                {
                    row++;
                    cells.Add(Text(Rel(B, row), k == 0 ? "Regions on the image" : "", ToolStyle));
                    Band(cells, row, C, C, ToolStyle);
                    for (int j = 0; j < 4 && k + j < plots.Count; j++)
                    {
                        // resolved later: a region's image and color may name other cells, e.g. If({Result_Pass},0x32CD32,0xFF0000)
                        var plot = Formula(Rel(D + j, row), plots[k + j][0], MachineStyle);
                        pending.Add(new KeyValuePair<JsonObject, string>(plot, "region " + plots[k + j][1]));
                        cells.Add(plot);
                    }
                    if (k == 0) cells.Add(Text(Rel(D + Math.Min(4, plots.Count), row), "Tick a Show box in STEP 1 (or next to the region) to draw it; double-click a region cell to drag it on the image.", NoteStyle));
                }
                stepMap.Add("STEP " + stepNo + " (result text" + (plots.Count > 0 ? ", regions" : "") + ") rows " + headRow + "-" + row);
                stepNo++;
                row++;
            }

            // ---- send the result: discrete lines, PLC packet, images, CSV log (columns B..R)
            if (outputs != null)
            {
                row = PlaceOutputs(res, cells, pending, stepMap, outputs, passName, decimalsOf, resultNames, stepNo, row);
                stepNo++;
            }

            // ---- tables
            var tables = new List<Table>();
            var tableSpecs = (layout.Arr("tables") ?? new List<object>()).OfType<JsonObject>().ToList();
            int tRow = row + 1;
            foreach (var ts in tableSpecs)
            {
                var t = new Table { Name = ts.Str("name") ?? ("Table" + (tables.Count + 1)), Rows = Json.AsInt(ts["rows"] ?? 1, 1) };
                int c0 = ts.Has("first_column") ? ColOf(ts.Str("first_column")) : B;
                var cols = (ts.Arr("columns") ?? new List<object>()).OfType<JsonObject>().ToList();
                if (cols.Count == 0) throw new ToolException("Table '" + t.Name + "' has no columns.");
                if (c0 + cols.Count - 1 > 25) throw new ToolException("Table '" + t.Name + "' has too many columns (the sheet ends at column Z).");
                for (int k = 0; k < cols.Count; k++) { t.Heads.Add(cols[k].Str("head") ?? ("Col" + k)); t.Cols.Add(c0 + k); }
                t.FirstRow = tRow + 2;
                if (t.FirstRow + t.Rows - 1 > CellAddr.MaxRows - 1)
                    throw new ToolException("Table '" + t.Name + "' would end at row " + (t.FirstRow + t.Rows - 1) + "; the sheet ends at row " + (CellAddr.MaxRows - 1) + ". Use fewer rows.");
                tables.Add(t);
                tRow = t.FirstRow + t.Rows + 1;
            }
            res.Tables.AddRange(tables);
            for (int ti = 0; ti < tables.Count; ti++)
            {
                var t = tables[ti]; var ts = tableSpecs[ti];
                var cols = ts.Arr("columns").OfType<JsonObject>().ToList();
                int titleRow = t.FirstRow - 2, headRow = t.FirstRow - 1;
                var tTitle = ts.Str("title") ?? t.Name;
                // tables are numbered steps too, unless the design says otherwise (e.g. a helper "engine room")
                if ((!ts.Has("step") || ts.Bool("step")) && !tTitle.StartsWith("STEP", StringComparison.OrdinalIgnoreCase)) tTitle = "STEP " + (stepNo++) + "  -  " + tTitle;
                cells.Add(Text(Rel(B, titleRow), tTitle, SectionStyle));
                Band(cells, titleRow, C, X, SectionStyle);
                for (int k = 0; k < cols.Count; k++) cells.Add(Text(Rel(t.Cols[k], headRow), t.Heads[k], ColHeadStyle));
                for (int i = 0; i < t.Rows; i++)
                {
                    int r = t.FirstRow + i;
                    bool zebra = ts.Has("zebra") ? ts.Bool("zebra") && i % 2 == 1 : i % 2 == 1;
                    for (int k = 0; k < cols.Count; k++)
                    {
                        var cs = cols[k];
                        int dec = Json.AsInt(cs["decimals"] ?? 0, 0);
                        var style = NamedStyle(cs.Str("style"), dec, zebra) ?? Css(zebra ? Zebra : null, Charcoal, align: "center", fmt: Fmt(dec));
                        JsonObject cell;
                        if (cs.Has("text")) cell = Text(Rel(t.Cols[k], r), TableText(cs.Str("text"), t, tables, i, r), style);
                        else
                        {
                            cell = Formula(Rel(t.Cols[k], r), TableText(cs.Str("formula") ?? "", t, tables, i, r), style);
                            if (cs.Has("enable"))
                            {
                                // true / false stay as they are; a reference or an expression such as {c:A?}&&{c:B?} is
                                // resolved with the names, and an expression then gets a helper column (PlaceEnableHelpers)
                                var en = cs["enable"];
                                cell["enable"] = en is bool || en is JsonNumber ? en : TableText(Json.AsString(en), t, tables, i, r);
                                enableSlots.Add(new EnableSlot { Cell = cell, Table = t, Column = k, Row = r, Zebra = zebra });
                            }
                        }
                        pending.Add(new KeyValuePair<JsonObject, string>(cell, "table " + t.Name));
                        cells.Add(cell);
                    }
                }
                res.Map.Add("table " + t.Name + " rows " + titleRow + "-" + (t.FirstRow + t.Rows - 1) + " (" + t.Rows + " data rows from row " + t.FirstRow + ", columns " +
                            (char)('A' + t.Cols.First()) + "-" + (char)('A' + t.Cols.Last()) + ")");
                if (ts.Bool("timed"))
                {
                    // "all rows done" marker: a sum over the table's last column (timer functions take single cells only)
                    var markCol = ts.Has("timed_column") ? t.Col(ts.Str("timed_column")) : t.Cols.Last();
                    if (markCol < 0) throw new ToolException("Table '" + t.Name + "': timed_column '" + ts.Str("timed_column") + "' is not one of its columns.");
                    timed.Add(new[] { ts.Str("timed_label") ?? ts.Str("title") ?? t.Name, null, "Sum(ErrFree(" + Rel(markCol, t.FirstRow) + ":" + Rel(markCol, t.FirstRow + t.Rows - 1) + "))" });
                }
                res.LastRow = t.FirstRow + t.Rows - 1;
            }
            if (tables.Count == 0) res.LastRow = row - 1;

            // ---- speed panel (needs the step and table positions)
            if (speedOn)
            {
                int r = speedTop;
                cells.Add(Text(Rel(L, r), "SPEED  (ms after the image is taken)", SectionStyle));
                Band(cells, r, M, X, SectionStyle);
                r++;
                cells.Add(Text(Rel(L, r), "Time limit in force", LabelStyle));
                Band(cells, r, M, S, LabelStyle);
                cells.Add(Formula(Rel(T, r), "SetJobTimeOut($A$0," + res.Names["TimeLimitMs"] + ")", ValueStyle(0), "Speed_LimitMs"));
                cells.Add(Text(Rel(U, r), "ms", Css(null, Grey)));
                r++;
                // finish times (column V, small grey) and durations (column T)
                string prevDone = null;
                int k = 0;
                foreach (var tm in timed)
                {
                    string waitFor = tm[1];
                    if (waitFor == null)
                    {
                        cells.Add(Formula(Rel(W, r), tm[2], MachineStyle));
                        waitFor = Rel(W, r);
                    }
                    var done = Rel(V, r);
                    cells.Add(Formula(done, "GetJobTimeOutElapsed(" + waitFor + ")", MachineStyle));
                    var words = Regex.Matches(tm[0] ?? ("Step" + (k + 1)), "[A-Za-z0-9]+").Cast<Match>().Select(w => char.ToUpperInvariant(w.Value[0]) + w.Value.Substring(1)).Take(5);
                    var nm = "Speed_" + string.Concat(words.ToArray()) + "Ms";
                    if (res.Names.ContainsKey(nm)) nm = "Speed_Step" + (k + 1) + "Ms";
                    res.Names[nm] = Abs(T, r);
                    cells.Add(Text(Rel(L, r), (++k) + ". " + (tm[0] ?? "step"), LabelStyle));
                    Band(cells, r, M, S, LabelStyle);
                    cells.Add(Formula(Rel(T, r), prevDone == null ? done : done + "-" + prevDone, ValueStyle(1), nm));
                    cells.Add(Text(Rel(U, r), "ms", Css(null, Grey)));
                    prevDone = done;
                    r++;
                }
                if (prevDone != null)
                {
                    cells.Add(Text(Rel(L, r), (++k) + ". Decide and draw", LabelStyle));
                    Band(cells, r, M, S, LabelStyle);
                    cells.Add(Formula(Rel(T, r), totalCell + "-" + prevDone, ValueStyle(1), "Speed_DecideMs"));
                    cells.Add(Text(Rel(U, r), "ms", Css(null, Grey)));
                    r++;
                }
                cells.Add(Text(Rel(L, r), "Ran out of time?  (1 = yes)", LabelStyle));
                Band(cells, r, M, S, LabelStyle);
                cells.Add(Formula(Rel(T, r), "GetJobTimedOut($A$0)", ValueStyle(0), "Speed_TimedOut"));
                res.Map.Add("SPEED panel L" + speedTop + ":U" + r);
                // total time: when every result is known (the timer takes single cells, not ranges)
                var waitList = resultCells.Count > 0 ? resultCells : timed.Select(x => x[1]).Where(x => x != null).ToList();
                if (waitList.Count == 0) waitList.Add("A0");
                cells.Add(Formula(totalCell, "GetJobTimeOutElapsed(" + string.Join(",", waitList.ToArray()) + ")", ValueStyle(1, true), "Speed_TotalMs"));
            }
            res.Map.AddRange(stepMap);

            // ---- resolve {Name} references now that every position is known
            foreach (var p in pending)
            {
                var f = p.Key.Str("formula");
                if (f != null) p.Key["formula"] = Resolve(f, res.Names, tables, p.Value);
                var en = p.Key["enable"] as string;
                if (en != null) p.Key["enable"] = Resolve(en, res.Names, tables, p.Value);
            }
            foreach (var rc in pendingRegions) rc["formula"] = Resolve(rc.Str("formula"), res.Names, tables, "region " + rc.Str("name"));
            PlaceEnableHelpers(res, cells, enableSlots);
            if (thenCells.Count > 0) res.Then.Add(Json.Obj("note", "set trigger settings back after the first run (e.g. stop training)", "cells", thenCells));
            return res;
        }

        /// <summary>"true", "1", "false" and "0" as true / false (a table's text enable); anything else as it is.</summary>
        static object EnableValue(object en)
        {
            var s = en as string;
            if (s == null) return en;
            switch (s.Trim().ToLowerInvariant())
            {
                case "true": case "1": return true;
                case "false": case "0": return false;
                default: return en;
            }
        }

        /// <summary>True for an 'enable' that is neither true/false nor one cell reference.</summary>
        static bool IsEnableExpression(object en)
        {
            var s = en as string;
            return s != null && s.Trim().Length > 0 && !IsvsMcp.Formula.IsCellRef(s.Trim());
        }

        /// <summary>
        /// In-Sight enables a cell from one other cell (or not at all), so an 'enable' that resolved to an expression -
        /// {c:LeftPlane/Found?}&amp;&amp;{c:RightPlane/Found?}, or a button that has a build switch - gets a helper cell that
        /// computes it, and the enable points at that cell. A step row's helper is the cell right after its formulas (the
        /// note moves one column right); a table column's helpers fill a machine-styled column right of the table, one cell
        /// per row (a column with an expression in any row uses the helper in every row).
        /// </summary>
        static void PlaceEnableHelpers(Result res, List<object> cells, List<EnableSlot> slots)
        {
            foreach (var s in slots) s.Cell["enable"] = EnableValue(s.Cell["enable"]);
            foreach (var s in slots.Where(x => x.Table == null && IsEnableExpression(x.Cell["enable"])))
            {
                var at = s.Cell.Str("cell");
                if (s.Column + (s.Note != null ? 1 : 0) > 25)
                    throw new ToolException("Step row " + at + ": its 'enable' is an expression, which needs a helper cell after the row's formulas, but the sheet ends at column Z. " +
                                            "Put the expression in a step row of its own and enable with {ThatRowName}.");
                var addr = Rel(s.Column, s.Row);
                cells.Add(Formula(addr, ((string)s.Cell["enable"]).Trim(), MachineStyle));
                s.Cell["enable"] = addr;
                if (s.Note != null) s.Note["cell"] = Rel(s.Column + 1, s.Row);
                res.EnableHelpers.Add(addr);
                res.Map.Add("enable helper " + addr + " (the 'enable' expression of " + at + ")");
            }
            foreach (var byTable in slots.Where(x => x.Table != null).GroupBy(x => x.Table))
            {
                var t = byTable.Key;
                int next = t.Cols.Last() + 1;
                foreach (var byColumn in byTable.GroupBy(x => x.Column).OrderBy(g => g.Key))
                {
                    if (!byColumn.Any(x => IsEnableExpression(x.Cell["enable"]))) continue;
                    var head = t.Heads[byColumn.Key];
                    if (next > 25)
                        throw new ToolException("Table '" + t.Name + "': the 'enable' of column '" + head + "' is an expression, which needs a helper column right of the table, but the sheet ends at column Z. " +
                                                "Add a column for it, e.g. {\"head\": \"" + head + " on\", \"formula\": \"<the expression>\"}, and enable with {c:" + head + " on}.");
                    cells.Add(Text(Rel(next, t.FirstRow - 1), "Enable " + head, ColHeadStyle));
                    foreach (var s in byColumn)
                    {
                        var en = s.Cell["enable"];
                        var formula = en is bool ? ((bool)en ? "1" : "0") : en is JsonNumber ? ((JsonNumber)en).Raw : ((string)en).Trim();
                        var addr = Rel(next, s.Row);
                        cells.Add(Formula(addr, formula, Css(s.Zebra ? Zebra : null, Grey, align: "center")));
                        s.Cell["enable"] = addr;
                        res.EnableHelpers.Add(addr);
                    }
                    res.Map.Add("table " + t.Name + ": column " + (char)('A' + next) + " holds the 'enable' of column '" + head + "' (an expression)");
                    next++;
                }
            }
        }

        // ------------------------------------------------------------------ operator view (Custom View)

        /// <summary>A setting named by a custom_view row: "WidthMin", "{WidthMin}" or "Setting_WidthMin" all name WidthMin.</summary>
        static string SettingRef(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim().Trim('{', '}').Trim();
            if (s.StartsWith("Setting_", StringComparison.OrdinalIgnoreCase)) s = s.Substring(8);
            return s.Length == 0 ? null : s;
        }

        static JsonObject SettingNamed(List<JsonObject> settings, string name)
        {
            return name == null ? null : settings.FirstOrDefault(x => string.Equals(x.Str("name"), name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The number settings a custom_view's rows use as their Lowest / Highest boxes (checked here: each a
        /// number setting of the layout, used once).</summary>
        static HashSet<string> ViewSettingNames(JsonObject view, List<JsonObject> settings)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (view == null) return set;
            var rows = (view.Arr("rows") ?? new List<object>()).OfType<JsonObject>().ToList();
            if (rows.Count == 0)
                throw new ToolException("custom_view needs 'rows', one per measurement: {\"label\": \"Width\", \"value\": \"{Width}\", \"min\": \"WidthMin\", \"max\": \"WidthMax\", \"unit\": \"mm\"}.");
            if (rows.Count > 30) throw new ToolException("custom_view has " + rows.Count + " rows: an operator view keeps to 30 at most.");
            foreach (var r in rows)
            {
                if (string.IsNullOrWhiteSpace(r.Str("value"))) throw new ToolException("custom_view row '" + (r.Str("label") ?? "") + "' needs a 'value' (a result or step row, e.g. \"{Width}\").");
                foreach (var k in new[] { "min", "max" })
                {
                    var n = SettingRef(r.Str(k));
                    if (n == null) continue;
                    var s = SettingNamed(settings, n);
                    if (s == null) throw new ToolException("custom_view row '" + (r.Str("label") ?? "") + "': its " + k + " '" + r.Str(k) + "' is not a setting of the layout (name a number setting, e.g. 'WidthMin').");
                    var type = (s.Str("type") ?? "number").ToLowerInvariant();
                    if (type != "number" && type != "int" && type != "float") throw new ToolException("custom_view row '" + (r.Str("label") ?? "") + "': its " + k + " '" + n + "' is a " + type + " setting; a range box is a number setting.");
                    if (s.Has("after_build")) throw new ToolException("custom_view: the setting '" + n + "' has after_build; a range box keeps the value the operator sets.");
                    if (!set.Add(n)) throw new ToolException("custom_view: the setting '" + n + "' is used twice.");
                }
            }
            return set;
        }

        /// <summary>A number setting as an EditInt / EditFloat control at a given cell (as STEP 1 places it).</summary>
        static void PlaceNumberSetting(Result res, List<object> cells, JsonObject s, string name, int col, int row, Dictionary<string, int> decimalsOf)
        {
            var type = (s.Str("type") ?? (s.Bool("float") ? "float" : "number")).ToLowerInvariant();
            double lo = s.Num("min", 0), hi = s.Num("max", 100), val = s.Num("value", lo);
            int dec = Decimals(s, val);
            bool isFloat = dec > 0 || s.Bool("float") || type == "float";
            if (isFloat && dec == 0 && type == "float") dec = 1;
            Func<double, JsonNumber> num = x => isFloat ? JsonNumber.From(x) : JsonNumber.From((long)Math.Round(x));
            var ctl = Formula(Rel(col, row), (isFloat ? "EditFloat(" : "EditInt(") + Num(lo, isFloat) + "," + Num(hi, isFloat) + ")", EditStyle(dec), "Setting_" + name);
            ctl["state"] = Json.Obj("max", num(hi), "min", num(lo), "value", num(val));
            cells.Add(ctl);
            res.Names[name] = Abs(col, row);
            res.Names["Setting_" + name] = Abs(col, row);
            decimalsOf[name] = decimalsOf["Setting_" + name] = isFloat ? Math.Max(dec, 1) : 0;
        }

        static readonly string ViewStatusStyle = Css(White, Charcoal, bold: true, align: "center");

        /// <summary>
        /// The operator view: a compact table under STEP 1 that an In-Sight Custom View shows on the HMI, as the user's
        /// "limits table" jobs have it. A title row, then per measurement its live value, its Lowest and Highest good values
        /// (the setting controls themselves, so the operator changes them on the HMI) and an OK / OUT light, and a last row
        /// with the job's result. The build sets Sensor > Custom View Settings to this block. Returns its last row.
        /// </summary>
        static int PlaceCustomView(Result res, List<object> cells, List<KeyValuePair<JsonObject, string>> pending, JsonObject view,
                                   List<JsonObject> settings, Dictionary<string, int> decimalsOf, string passName, int top, string layoutTitle)
        {
            const int B = 1, C = 2, D = 3, E = 4, F = 5, G = 6, H = 7, I = 8;
            var rows = view.Arr("rows").OfType<JsonObject>().ToList();
            var title = view.Str("title") ?? (layoutTitle ?? "INSPECTION").Split('|')[0].Trim();
            int row = top;
            cells.Add(Text(Rel(B, row), title, TitleStyle));
            Band(cells, row, C, I, TitleStyle);
            row++;
            var heads = new[] { "Measurement", "", "", "Value", "Lowest", "Highest", "Unit", "Result" };
            // the first heading runs left into the empty heading cells beside it (centred, it was cut to "easuremen")
            for (int k = 0; k < heads.Length; k++) cells.Add(Text(Rel(B + k, row), heads[k], k == 0 ? Css(DarkGrey, White, bold: true) : ColHeadStyle));
            row++;
            foreach (var r in rows)
            {
                cells.Add(Text(Rel(B, row), r.Str("label") ?? "", LabelStyle));
                Band(cells, row, C, D, LabelStyle);
                var value = r.Str("value").Trim();
                if (Regex.IsMatch(value, "^[A-Za-z_][A-Za-z0-9_]*$")) value = "{" + value + "}";
                string minName = SettingRef(r.Str("min")), maxName = SettingRef(r.Str("max"));
                JsonObject minS = SettingNamed(settings, minName), maxS = SettingNamed(settings, maxName);
                int dec = r.Has("decimals") ? Json.AsInt(r["decimals"], 0) : minS != null ? Decimals(minS, minS.Num("value", 0)) : maxS != null ? Decimals(maxS, maxS.Num("value", 0)) : 2;
                var v = Formula(Rel(E, row), value, ValueStyle(dec));
                pending.Add(new KeyValuePair<JsonObject, string>(v, "custom view row " + (r.Str("label") ?? "")));
                cells.Add(v);
                if (minS != null) PlaceNumberSetting(res, cells, minS, minS.Str("name"), F, row, decimalsOf);
                else cells.Add(Json.Obj("cell", Rel(F, row), "style", LabelStyle));
                if (maxS != null) PlaceNumberSetting(res, cells, maxS, maxS.Str("name"), G, row, decimalsOf);
                else cells.Add(Json.Obj("cell", Rel(G, row), "style", LabelStyle));
                cells.Add(Text(Rel(H, row), r.Str("unit") ?? (minS ?? maxS ?? new JsonObject()).Str("unit") ?? "", UnitStyle));
                if (minS != null || maxS != null)
                {
                    var cond = minS != null && maxS != null ? "InRange(" + Rel(E, row) + "," + Rel(F, row) + "," + Rel(G, row) + ")"
                             : minS != null ? "(" + Rel(E, row) + ">=" + Rel(F, row) + ")" : "(" + Rel(E, row) + "<=" + Rel(G, row) + ")";
                    cells.Add(Formula(Rel(I, row), "Status(" + cond + ",\"OK\",\"OUT\",\"\",65280,16711680,16776960)", ViewStatusStyle));
                }
                else cells.Add(Json.Obj("cell", Rel(I, row), "style", LabelStyle));
                row++;
            }
            var result = view.Str("result") ?? (passName == null ? null : "{" + passName + "}");
            if (result != null && !(view.Has("result_row") && !view.Bool("result_row")))
            {
                cells.Add(Text(Rel(B, row), view.Str("result_label") ?? "RESULT", ToolStyle));
                Band(cells, row, C, D, ToolStyle);
                var good = (view.Str("pass_text") ?? "GOOD").Replace("\"", "'");
                var bad = (view.Str("fail_text") ?? "NOT GOOD").Replace("\"", "'");
                var text = Formula(Rel(E, row), "If(" + result + ",\"" + good + "\",\"" + bad + "\")", BigStyle);
                pending.Add(new KeyValuePair<JsonObject, string>(text, "custom view result"));
                cells.Add(text);
                Band(cells, row, F, H, Css(White, Charcoal));
                var led = Formula(Rel(I, row), "Status(" + result + ",\"\",\"\",\"\",65280,16711680,16776960)", ViewStatusStyle);
                pending.Add(new KeyValuePair<JsonObject, string>(led, "custom view result light"));
                cells.Add(led);
                row++;
            }
            int end = row - 1;
            var name = (view.Str("name") ?? "Operator view").Trim();
            var range = Rel(B, top) + ":" + Rel(I, end);
            res.CustomView = Json.Obj("range", range, "name", name,
                                      "show_image", !view.Has("show_image") || view.Bool("show_image"),
                                      "show_graphics", !view.Has("show_graphics") || view.Bool("show_graphics"),
                                      "show_by_default", !view.Has("show_by_default") || view.Bool("show_by_default"));
            res.Map.Add("custom view '" + name + "' " + range + " (the operator's ranges; the build sets Sensor > Custom View Settings to it)");
            return end;
        }

        // ------------------------------------------------------------------ interactive controls

        static string Q(string s) { return "\"" + (s ?? "").Replace("\"", "'") + "\""; }
        static readonly string ControlStyle = Css(EditBg, Charcoal, bold: true, align: "center");
        static readonly string HelperStyle = Css(null, Grey, size: 8, align: "center");

        /// <summary>
        /// A STEP 1 setting that is not a number: checkbox (on/off, e.g. show a region), button (one-shot action such as
        /// training a pattern; build_trigger adds a hidden switch the build sets once), list (named options), text, or an
        /// interactive region (region / composite_region) the engineer drags on the image, with its own Show checkbox.
        /// </summary>
        static int PlaceControl(Result res, List<object> cells, List<object> thenCells, List<string[]> plots, List<JsonObject> pendingRegions, JsonObject s, string name, string type, int row)
        {
            const int B = 1, C = 2, H = 7, I = 8, J = 9, K = 10;
            var label = s.Str("label") ?? name;
            cells.Add(Text(Rel(B, row), label, LabelStyle));
            Band(cells, row, C, H, LabelStyle);
            string addr = Abs(I, row);
            switch (type)
            {
                case "checkbox":
                case "check":
                    {
                        var cap = s.Str("caption") ?? "";
                        bool on = s.Bool("checked") || s.Num("value", 0) != 0;
                        var ctl = Formula(Rel(I, row), "CheckBox(" + Q(cap) + ")", ControlStyle, "Setting_" + name);
                        ctl["state"] = ControlStates.Bytes(ControlStates.CheckBox(cap, on));
                        cells.Add(ctl);
                        break;
                    }
                case "button":
                    {
                        var cap = s.Str("caption") ?? "Train";
                        var ctl = Formula(Rel(I, row), "Button(" + Q(cap) + ")", ControlStyle, "Setting_" + name);
                        ctl["state"] = ControlStates.Bytes(ControlStates.Button(cap));
                        cells.Add(ctl);
                        if (s.Bool("build_trigger") || s.Has("after_build"))
                        {
                            // the build presses it once: a small switch next to the button, set to 1 while pasting and back to 0 after
                            var helper = Formula(Rel(K, row), "EditInt(0,1)", HelperStyle, "Setting_" + name + "OnBuild");
                            helper["state"] = Json.Obj("max", JsonNumber.From(1L), "min", JsonNumber.From(0L), "value", JsonNumber.From(1L));
                            cells.Add(helper);
                            // a build step can also press it with another image shown (then: press + frame or image)
                            res.Names["Setting_" + name + "OnBuild"] = Abs(K, row);
                            var reset = Formula(Rel(K, row), "EditInt(0,1)", HelperStyle, "Setting_" + name + "OnBuild");
                            reset["state"] = Json.Obj("max", JsonNumber.From(1L), "min", JsonNumber.From(0L), "value", JsonNumber.From(0L));
                            thenCells.Add(reset);
                            addr = "(" + Abs(I, row) + "||" + Abs(K, row) + ")";
                        }
                        break;
                    }
                case "list":
                    {
                        var items = (s.Arr("options") ?? new List<object>()).Select(Json.AsString).Where(x => !string.IsNullOrEmpty(x)).ToList();
                        if (items.Count < 2) throw new ToolException("List setting '" + name + "' needs options: at least two names.");
                        int sel = Math.Max(0, Math.Min(items.Count - 1, (int)s.Num("value", 0)));
                        var ctl = Formula(Rel(I, row), "ListBox(" + string.Join(",", items.Select(Q).ToArray()) + ")", ControlStyle, "Setting_" + name);
                        ctl["state"] = ControlStates.Bytes(ControlStates.ListBox(items, sel));
                        cells.Add(ctl);
                        break;
                    }
                case "text":
                    {
                        int max = (int)s.Num("max_length", 64);
                        var ctl = Formula(Rel(I, row), "EditString(" + max + ")", ControlStyle, "Setting_" + name);
                        ctl["state"] = Json.Obj("maxLength", JsonNumber.From((long)max), "value", s.Str("value") ?? "");
                        cells.Add(ctl);
                        break;
                    }
                case "region":
                case "composite_region":
                    PlaceRegion(res, cells, plots, pendingRegions, s, name, label, I, row);
                    return row + 1;
                default:
                    throw new ToolException("Setting '" + name + "': unknown type '" + type + "'. Use number (default), float, checkbox, button, list, text, region or composite_region.");
            }
            if (!string.IsNullOrEmpty(s.Str("unit"))) cells.Add(Text(Rel(J, row), s.Str("unit"), UnitStyle));
            res.Names[name] = addr;
            res.Names["Setting_" + name] = addr;
            return row + 1;
        }

        /// <summary>
        /// An EditRegion (one rectangle) or EditCompositeRegion (rectangles, circles, annuli; add and subtract) at
        /// (col,row), its starting shape stored in the cell so it appears where the part is, plus a Show checkbox one
        /// column to the right and a plot of it in the "show on the image" step. Shapes are in image pixels of the
        /// training image; a region that follows a locator gives fixture: [x, y, angle] formulas and fixture_at: the
        /// locator's [x, y, angle] on that training image. "image" names the image the control and its plot are drawn on
        /// (default $A$0), "color" may be a formula, "curve" bends a rectangle (+/-360 closes it into a ring) and "bend"
        /// lets the engineer change the curvature.
        /// </summary>
        static void PlaceRegion(Result res, List<object> cells, List<string[]> plots, List<JsonObject> pendingRegions, JsonObject s, string name, string label, int col, int row)
        {
            var shapes = (s.Arr("shapes") ?? new List<object>()).OfType<JsonObject>().Select(ControlStates.Shape.From).ToList();
            if (shapes.Count == 0) shapes.Add(ControlStates.Shape.From(s));
            bool composite = (s.Str("type") ?? "") == "composite_region" || shapes.Count > 1 || shapes[0].Kind != "rect" || s.Bool("composite");
            var fx = s.Arr("fixture");
            string fixture = "0,0,0";
            var rel = shapes;
            if (fx != null)
            {
                if (fx.Count != 3) throw new ToolException("Region '" + name + "': fixture needs three formulas [x, y, angle], e.g. [\"GetX({FindCap},0)\", \"GetY({FindCap},0)\", \"GetAngle({FindCap},0)\"].");
                var at = s.Arr("fixture_at");
                if (at == null || at.Count < 2) throw new ToolException("Region '" + name + "': with a fixture, give fixture_at = the locator's [x, y, angle] on the training image, so the region starts where the part is.");
                double ax = Json.AsDouble(at[0]), ay = Json.AsDouble(at[1]), aa = at.Count > 2 ? Json.AsDouble(at[2]) : 0;
                rel = shapes.Select(sh => sh.RelativeTo(ax, ay, aa)).ToList();
                fixture = string.Join(",", fx.Select(Json.AsString).ToArray());
            }
            var cap = s.Str("caption") ?? (label.Length > 40 ? label.Substring(0, 40) : label);
            // the image the control and its plot are drawn on: A0, or e.g. {Smoothed} (a Filter output on the same pixel grid)
            var img = s.Str("image") ?? "$A$0";
            var formula = composite
                ? "EditCompositeRegion(" + img + "," + fixture + ",1,1,1,1,1," + Q(cap) + ",0)"
                : "EditRegion(" + img + "," + fixture + ",1,1,1," + (s.Bool("bend") ? "1" : "0") + "," + Q(cap) + ",0)";
            var cell = Formula(Rel(col, row), formula, ControlStyle, "Region_" + name);
            cell["state"] = ControlStates.Bytes(composite ? ControlStates.EditCompositeRegion(shapes, rel, cap) : ControlStates.EditRegion(shapes[0], rel[0], cap));
            cells.Add(cell);
            if (formula.IndexOf('{') >= 0) pendingRegions.Add(cell);
            var at2 = Abs(col, row);
            res.Names[name] = at2;
            res.Names["Region_" + name] = at2;
            // Show checkbox next to it
            var showName = "Show" + name;
            var show = Formula(Rel(col + 1, row), "CheckBox(\"Show\")", ControlStyle, "Setting_" + showName);
            show["state"] = ControlStates.Bytes(ControlStates.CheckBox("Show", !s.Has("show") || s.Bool("show")));
            cells.Add(show);
            res.Names[showName] = Abs(col + 1, row);
            // a literal (0x00AEEF) or a formula such as If({Result_Pass},0x32CD32,0xFF0000); names resolve with the plot
            var color = s.Str("color") ?? "0x00AEEF";
            var r = at2;
            plots.Add(new[]
            {
                composite ? "PlotCompositeRegion(" + img + "," + r + "," + Q(cap) + "," + color + "," + Abs(col + 1, row) + ")"
                          : "PlotRegion(" + img + ",GetX(" + r + "),GetY(" + r + "),GetWidth(" + r + "),GetHeight(" + r + "),GetAngle(" + r + "),GetCurve(" + r + ")," + Q(cap) + "," + color + "," + Abs(col + 1, row) + ")",
                label
            });
        }

        /// <summary>A banner position [x, y] in image pixels (the default when the key is absent); refused when it is not
        /// two numbers or lies outside the image.</summary>
        static int[] BannerPoint(JsonObject banner, string key, int dx, int dy, int imageWidth, int imageHeight)
        {
            var a = banner != null ? banner.Arr(key) : null;
            if (a == null) return new[] { dx, dy };
            double x, y;
            if (a.Count != 2 || double.IsNaN(x = Json.AsDouble(a[0], double.NaN)) || double.IsNaN(y = Json.AsDouble(a[1], double.NaN)))
                throw new ToolException("banner." + key + " must be [x, y] in image pixels, e.g. [20, 10].");
            if (x < 0 || y < 0 || (imageWidth > 0 && x >= imageWidth) || (imageHeight > 0 && y >= imageHeight))
                throw new ToolException("banner." + key + " [" + x + ", " + y + "] is outside the image" + (imageWidth > 0 ? " (" + imageWidth + "x" + imageHeight + ")" : "") + ".");
            return new[] { (int)Math.Round(x), (int)Math.Round(y) };
        }

        // ------------------------------------------------------------------ outputs (send the result)

        static readonly Regex OneName = new Regex(@"^\{[A-Za-z_][A-Za-z0-9_]*\}$");

        /// <summary>A double quote, for the CSV log line: text results are logged as Concatenate(LogQuote, text, LogQuote).</summary>
        public const string LogQuote = "Stringf(\"%c\",34)";
        static readonly Regex FileWord = new Regex(@"^[A-Za-z0-9_-]{1,60}$");
        static readonly Regex BufferType = new Regex(@"^(?:b|i|u|il|ul|uq|d|f|~?s([0-9]{1,3}))$");
        static readonly string[] OutputKeys = { "discrete", "plc", "images", "data", "enabled" };

        static int StorageCode(JsonObject o, string what)
        {
            var s = (o.Str("storage") ?? "ftp").ToLowerInvariant();
            if (s == "local") return 0;
            if (s == "ftp") return 1;
            if (s == "sftp") return 2;
            throw new ToolException("outputs." + what + ".storage '" + s + "': use local, ftp (default) or sftp.");
        }

        static string When(JsonObject o, string what, string fallback)
        {
            var w = (o.Str("when") ?? fallback).ToLowerInvariant();
            if (w != "fail" && w != "all") throw new ToolException("outputs." + what + ".when '" + w + "': use fail or all.");
            return w;
        }

        /// <summary>The setting that holds the file server password: password_setting (a text setting of the design) or
        /// the empty box the build adds.</summary>
        static string PasswordSetting(JsonObject img, JsonObject data)
        {
            var pw = (img != null ? img.Str("password_setting") : null) ?? (data != null ? data.Str("password_setting") : null) ?? "OutputPassword";
            return pw.StartsWith("Setting_", StringComparison.OrdinalIgnoreCase) ? pw.Substring(8) : pw;
        }

        static readonly HashSet<string> TextFunctions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Concatenate", "FormatString", "GetClock", "Mid", "Left", "Right", "Upper", "Lower", "Substitute", "Trim", "String", "Text"
        };

        /// <summary>A formula that gives text: a quoted string, a text function (Concatenate, FormatString, GetClock...),
        /// or If / Choose picking between quoted strings, e.g. Choose({Code},"NONE","FORWARD","BACKWARD").</summary>
        internal static bool IsTextFormula(string formula)
        {
            var f = (formula ?? "").Trim().TrimStart('=').Trim();
            if (f.StartsWith("\"", StringComparison.Ordinal)) return true;
            var calls = IsvsMcp.Formula.CallArguments(f);
            if (calls.Count == 0 || !Regex.IsMatch(f, "^" + Regex.Escape(calls[0].Key) + @"\s*\(", RegexOptions.IgnoreCase)) return false;
            var top = calls[0];
            if (TextFunctions.Contains(top.Key)) return true;
            if (string.Equals(top.Key, "Choose", StringComparison.OrdinalIgnoreCase) || string.Equals(top.Key, "If", StringComparison.OrdinalIgnoreCase))
                return top.Value.Skip(1).Any(a => a.Trim().StartsWith("\"", StringComparison.Ordinal));
            return false;
        }

        static bool IsFloat(string name, Dictionary<string, int> decimalsOf)
        {
            int d;
            if (decimalsOf.TryGetValue(name, out d)) return d > 0;
            // times in the SPEED panel have one decimal
            return name.StartsWith("Speed_", StringComparison.OrdinalIgnoreCase) && name.EndsWith("Ms", StringComparison.Ordinal) &&
                   !string.Equals(name, "Speed_LimitMs", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The settings the outputs need, added to STEP 1 unless the design declares them: Send the outputs
        /// (Setting_OutputsEnabled), Save images / Write the log, and the file server, user, password and folders as
        /// text boxes the engineer fills in on site. A password never comes from the design.
        /// </summary>
        static void AddOutputSettings(JsonObject o, List<JsonObject> settings)
        {
            // an unknown key would be silently ignored (e.g. "log" for data, or "tcp", which the block does not build yet)
            foreach (var kv in o)
                if (Array.IndexOf(OutputKeys, kv.Key) < 0)
                    throw new ToolException("outputs." + kv.Key + " is not part of the outputs block: use " + string.Join(", ", OutputKeys) +
                                            (kv.Key == "log" ? " (the CSV log is 'data')" : "") + ". TCP or serial strings, PLC inputs, Event sequences and ShiftRegister are hand-placed cells for now.");
            Func<string, JsonObject> find = n => settings.FirstOrDefault(s => string.Equals(s.Str("name"), n, StringComparison.OrdinalIgnoreCase));
            Action<JsonObject> add = s => { if (find(s.Str("name")) == null) settings.Add(s); };
            var img = o.Obj("images");
            var data = o.Obj("data");
            if ((o.Has("images") && img == null) || (o.Has("data") && data == null))
                throw new ToolException("outputs.images and outputs.data are objects, e.g. \"images\": {\"storage\": \"ftp\", \"when\": \"fail\"}.");
            foreach (var f in new[] { img, data })
                if (f != null && f.Has("password"))
                    throw new ToolException("Never put a password in a design (it travels with every copy of the job). Leave it out: the build adds an empty " +
                                            "'File server password' box (Setting_OutputPassword) to fill in on site, or name your own empty text setting with password_setting.");
            // a master switch only when the design asks for one ("enabled": true or false): every control is one more thing
            // for the operator to get wrong
            if (o.Has("enabled"))
                add(Json.Obj("name", "OutputsEnabled", "type", "checkbox", "label", "Send the outputs  (lines, PLC, files)", "caption", "Send", "checked", o.Bool("enabled")));
            if (img != null)
                add(Json.Obj("name", "SaveImages", "type", "checkbox", "label", When(img, "images", "fail") == "fail" ? "Save the FAIL images" : "Save every image", "caption", "Save", "checked", true));
            if (data != null)
                add(Json.Obj("name", "LogData", "type", "checkbox", "label", "Log a line for every " + (When(data, "data", "all") == "fail" ? "FAIL" : "image"), "caption", "Log",
                             "checked", !data.Has("log") || data.Bool("log")));
            if ((img != null && StorageCode(img, "images") > 0) || (data != null && StorageCode(data, "data") > 0))
            {
                // one file server for images and log
                Func<string, string> one = key =>
                {
                    var a = img != null ? img.Str(key) : null;
                    var b = data != null ? data.Str(key) : null;
                    if (a != null && b != null && a != b) throw new ToolException("outputs.images and outputs.data share one file server: give '" + key + "' once, or the same in both.");
                    return a ?? b;
                };
                add(Json.Obj("name", "OutputServer", "type", "text", "label", "File server  (host name or IP, :port if not the default)", "value", one("server") ?? "", "max_length", 63));
                add(Json.Obj("name", "OutputUser", "type", "text", "label", "File server user", "value", one("user") ?? "", "max_length", 63));
                one("password_setting");
                var pw = PasswordSetting(img, data);
                if (pw == "OutputPassword")
                    add(Json.Obj("name", "OutputPassword", "type", "text", "label", "File server password  (type it in on site)", "value", "", "max_length", 63));
                else
                {
                    var ps = find(pw);
                    if (ps == null || !string.Equals(ps.Str("type"), "text", StringComparison.OrdinalIgnoreCase))
                        throw new ToolException("password_setting '" + pw + "' must name a text setting of this design, e.g. {\"name\": \"" + pw + "\", \"type\": \"text\", \"label\": \"FTP password\", \"value\": \"\"}.");
                    if (!string.IsNullOrEmpty(ps.Str("value")))
                        throw new ToolException("Setting '" + pw + "' holds the file server password: leave its value empty in the design and type the password in on site.");
                }
            }
            // a file server's folder is typed in on site; on the camera's own storage the design's folder is fixed in the job
            if (img != null && StorageCode(img, "images") > 0) add(Json.Obj("name", "ImageFolder", "type", "text", "label", "Folder for the images  (empty = default folder)", "value", img.Str("path") ?? "", "max_length", 255));
            if (data != null && StorageCode(data, "data") > 0) add(Json.Obj("name", "LogFolder", "type", "text", "label", "Folder for the log file  (empty = default folder)", "value", data.Str("path") ?? "", "max_length", 255));
        }

        /// <summary>
        /// A discrete line as a 0/1 formula: "fail" (reject: 1 when the part fails, and when the pass cell is #ERR),
        /// "pass", one {Name}, or a constant 0 or 1. Polarity "low" inverts the line.
        /// </summary>
        static string LineValue(JsonObject ln, int n, string pass, out string what)
        {
            var pol = (ln.Str("polarity") ?? "high").ToLowerInvariant();
            if (pol != "high" && pol != "low") throw new ToolException("outputs.discrete line " + n + ": polarity '" + pol + "' - use high (1 = true, the default) or low (inverted).");
            bool low = pol == "low";
            var v = (ln.Str("value") ?? "fail").Trim();
            var lower = v.ToLowerInvariant();
            if (lower == "0" || lower == "1")
            {
                int c = (lower == "1") != low ? 1 : 0;
                what = "always " + c;
                return c.ToString(CultureInfo.InvariantCulture);
            }
            string src, shown;
            bool onWhenTrue;
            if (lower == "fail" || lower == "reject" || lower == "pass")
            {
                if (pass == null) throw new ToolException("outputs.discrete line " + n + ": '" + v + "' needs a result with \"pass\": true.");
                src = "{" + pass + "}";
                onWhenTrue = lower == "pass";
                shown = onWhenTrue ? "PASS" : "FAIL";
            }
            else if (OneName.IsMatch(v))
            {
                src = v;
                onWhenTrue = true;
                shown = Regex.Replace(v.Substring(1, v.Length - 2), "^(Result|Setting)_", "");
            }
            else throw new ToolException("outputs.discrete line " + n + ": value '" + v + "' - use fail, pass, 0, 1 or one {Name} (make a result for anything else).");
            if (low) onWhenTrue = !onWhenTrue;
            if (lower == "fail" || lower == "reject" || lower == "pass")
                what = (lower == "pass" ? "PASS" : "REJECT") + "  (" + (low ? "0" : "1") + " = " + shown + ")";
            else
                what = shown + "  (" + (low ? "0" : "1") + " when " + shown + " is not 0)";
            // ErrFree turns #ERR into empty (false): an error rejects the part
            return "If(ErrFree(" + src + ")," + (onWhenTrue ? "1,0" : "0,1") + ")";
        }

        static string ProtocolName(int p)
        {
            switch (p)
            {
                case 1: return "EtherNet/IP";
                case 2: return "PROFINET";
                case 3: return "SLMP";
                case 4: return "Modbus TCP";
                default: return "the enabled protocol";
            }
        }

        /// <summary>
        /// STEP n SEND THE RESULT from the "outputs" block, in columns B..R only (older jobs carry the Cognex snippet
        /// framework in S..Z). Discrete: one 0/1 cell per line, the packed word Sum(value*2^line) and one
        /// WriteDiscrete($A$0,0,bits,word). PLC: FormatOutputBuffer + WriteResultsBuffer($A$0,$A$0,buffer,result code,
        /// protocol,byte order) and a byte map for the PLC programmer. Images: the 12-argument WriteImage the user's jobs
        /// store, with a time-stamped file name, gated on FAIL. Data: a CSV line and the 10-argument WriteData. Every
        /// write is enabled by Setting_OutputsEnabled; the cells are named Output_*.
        /// </summary>
        static int PlaceOutputs(Result res, List<object> cells, List<KeyValuePair<JsonObject, string>> pending, List<string> map, JsonObject o,
                                string pass, Dictionary<string, int> decimalsOf, List<string> resultNames, int stepNo, int row)
        {
            const int B = 1, C = 2, D = 3, E = 4, F = 5, R = 17;
            var dv = o["discrete"];
            var lines = dv as List<object> ?? (dv is JsonObject ? ((JsonObject)dv).Arr("lines") : null);
            if (dv != null && lines == null) throw new ToolException("outputs.discrete is a list of lines, e.g. [{\"line\": 0, \"value\": \"fail\"}, {\"line\": 1, \"value\": \"pass\"}].");
            var plc = o.Obj("plc");
            if (o.Has("plc") && plc == null) throw new ToolException("outputs.plc is an object: {\"protocol\": 1, \"fields\": [{\"value\": \"{Result_Pass}\", \"type\": \"b\"}]}.");
            var img = o.Obj("images");
            var data = o.Obj("data");
            if (lines == null && plc == null && img == null && data == null) throw new ToolException("outputs needs at least one of discrete, plc, images or data.");

            int head = row, at = map.Count;
            var names = new List<string>();
            cells.Add(Text(Rel(B, row), "STEP " + stepNo + "  -  SEND THE RESULT  (lines, PLC, files)", SectionStyle));
            Band(cells, row, C, R, SectionStyle);
            row++;
            Action<int, string> label = (r, text) => { cells.Add(Text(Rel(B, r), text, ToolStyle)); Band(cells, r, C, C, ToolStyle); };
            Action<int, int, string> note = (col, r, text) => cells.Add(Text(Rel(col, r), text, NoteStyle));
            Func<int, int, string, string, JsonObject> put = (col, r, formula, name) =>
            {
                var c = Formula(Rel(col, r), formula, ToolValueStyle(), name);
                pending.Add(new KeyValuePair<JsonObject, string>(c, "outputs " + name));
                cells.Add(c);
                res.Names[name] = Abs(col, r);
                names.Add(name);
                return c;
            };
            string enabled = o.Has("enabled") ? "{Setting_OutputsEnabled}" : null;   // the master switch, if the design has one
            Func<string, string> gated = sw => enabled != null ? enabled + "&&" + sw : sw;

            // ---- discrete lines: one value per line, one packed word, one write per image
            if (lines != null)
            {
                var specs = lines.OfType<JsonObject>().ToList();
                if (specs.Count == 0) throw new ToolException("outputs.discrete needs at least one line, e.g. [{\"line\": 0, \"value\": \"fail\"}].");
                var byLine = new SortedDictionary<int, JsonObject>();
                for (int k = 0; k < specs.Count; k++)
                {
                    int n = specs[k].Has("line") ? Json.AsInt(specs[k]["line"], -1) : k;
                    if (n < 0 || n > 15) throw new ToolException("outputs.discrete: line " + n + " is out of range (0-15; the camera allows 7 lines on the 2800, 6 on the 3800/3900, 4 on the 8900/L38, 16 on the 6900).");
                    if (byLine.ContainsKey(n)) throw new ToolException("outputs.discrete: line " + n + " is listed twice.");
                    byLine[n] = specs[k];
                }
                int first = row;
                var desc = new List<string>();
                foreach (var kv in byLine)
                {
                    string what;
                    var f = LineValue(kv.Value, kv.Key, pass, out what);
                    int weight = 1 << kv.Key;
                    label(row, kv.Value.Str("label") ?? ("OUT" + kv.Key + "  " + what));
                    put(D, row, f, "Output_Line" + kv.Key);
                    cells.Add(Formula(Rel(E, row), Rel(D, row) + "*" + weight.ToString(CultureInfo.InvariantCulture), MachineStyle));
                    note(F, row, "Line " + kv.Key + ": " + what + (what.StartsWith("REJECT", StringComparison.Ordinal) ? ", also when the result is #ERR" : "") + ".  Weight " + weight + " in the output word.");
                    desc.Add("OUT" + kv.Key + " " + what);
                    row++;
                }
                int bits = byLine.Keys.Max() + 1;
                label(row, "Discrete output word");
                put(D, row, "Sum(" + Rel(E, first) + ":" + Rel(E, row - 1) + ")", "Output_DiscreteWord");
                var wd = put(E, row, "WriteDiscrete($A$0,0," + bits + "," + Rel(D, row) + ")", "Output_WriteDiscrete");
                if (enabled != null) wd["enable"] = enabled;
                note(F, row, "One write per image, lines 0-" + (bits - 1) + (bits > byLine.Count ? " (lines not listed are written 0)" : "") +
                             ". On the camera set Signal Type = Programmed for each line. Online only: #ERR in the emulator is expected.");
                map.Add("outputs: discrete " + string.Join(", ", desc.ToArray()) + " -> WriteDiscrete($A$0,0," + bits + ",word) (at most 7 lines on the 2800, 6 on 3800/3900, 4 on 8900/L38, 16 on 6900)");
                row++;
            }

            // ---- PLC result packet and its byte map
            if (plc != null)
            {
                int protocol = Json.AsInt(plc["protocol"] ?? 1, 1), order = Json.AsInt(plc["byte_order"] ?? 100, 100);
                if (new[] { 1, 2, 3, 4, 100 }.All(x => x != protocol))
                    throw new ToolException("outputs.plc.protocol " + protocol + ": use 1 EtherNet/IP (default), 2 PROFINET, 3 SLMP, 4 Modbus TCP or 100 the enabled protocol.");
                if (new[] { 0, 1, 2, 3, 100 }.All(x => x != order))
                    throw new ToolException("outputs.plc.byte_order " + order + ": use 0 big endian, 1 little endian, 2 or 3 with 16-bit word swapping, or 100 the protocol default (default).");
                var fields = (plc.Arr("fields") ?? new List<object>()).OfType<JsonObject>().ToList();
                if (fields.Count == 0) throw new ToolException("outputs.plc needs fields, e.g. [{\"value\": \"{Result_Pass}\", \"type\": \"b\"}, {\"value\": \"{Result_WidthMm}\", \"type\": \"f\"}].");
                var types = new List<string>();
                var values = new List<string>();
                var byteMap = new List<string[]>();   // offset, field, type, bytes, source
                var warn = new List<string>();
                int offset = 0;
                bool misaligned = false;
                for (int k = 0; k < fields.Count; k++)
                {
                    var fd = fields[k];
                    var v = (fd.Str("value") ?? "").Trim();
                    if (v.Length == 0) throw new ToolException("outputs.plc field " + (k + 1) + " needs a value, e.g. \"{Result_Pass}\".");
                    var nm = OneName.IsMatch(v) ? v.Substring(1, v.Length - 2) : null;
                    bool isPass = nm != null && pass != null && (string.Equals(nm, pass, StringComparison.OrdinalIgnoreCase) || string.Equals("Result_" + nm, pass, StringComparison.OrdinalIgnoreCase));
                    var fname = fd.Str("name") ?? (nm != null ? Regex.Replace(nm, "^(Result|Setting|Speed)_", "") : "Field" + (k + 1));
                    // no type: the pass bit as b, everything else as a float, so no fraction is lost
                    var t = (fd.Str("type") ?? (isPass ? "b" : "f")).Trim();
                    var m = BufferType.Match(t);
                    if (!m.Success) throw new ToolException("outputs.plc field " + fname + ": type '" + t + "' - use b (bit, 1 byte), i or u (8-bit), il or ul (16-bit), d (32-bit integer), f (32-bit float), uq (64-bit) or sN (text of N bytes).");
                    int size = m.Groups[1].Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : t == "il" || t == "ul" ? 2 : t == "d" || t == "f" ? 4 : t == "uq" ? 8 : 1;
                    if (size == 0) throw new ToolException("outputs.plc field " + fname + ": a text field needs its size in bytes, e.g. s16.");
                    if (t == "d" && nm != null && IsFloat(nm, decimalsOf))
                        warn.Add("PLC field " + fname + " has decimals but is packed as 'd' (32-bit integer), so the fraction is lost: use 'f', or send Round({" + nm + "}*1000,0) as 'd'");
                    if (!m.Groups[1].Success && size >= 2 && offset % Math.Min(size, 4) != 0) misaligned = true;
                    byteMap.Add(new[] { offset.ToString(CultureInfo.InvariantCulture), fname, t, size.ToString(CultureInfo.InvariantCulture), nm ?? v });
                    types.Add(t);
                    values.Add(v);
                    offset += size;
                }
                var format = string.Join(":", types.ToArray());
                if (format.Length > 256) throw new ToolException("outputs.plc: the format \"" + format + "\" is " + format.Length + " characters; FormatOutputBuffer takes at most 256. Send fewer fields.");
                if (offset > 484) warn.Add("the PLC packet is " + offset + " bytes, more than the 484 bytes of EtherNet/IP Inspection Results: send fewer fields");
                if (misaligned) warn.Add("some 16- or 32-bit PLC fields do not start on a multiple of their size: put the 4-byte fields (d, f) first if the PLC reads them as aligned tags");
                // 1 PASS, 0 FAIL; an #ERR result code would stop the write, so the PLC would get no result for that part
                var code = plc.Str("result_code") ?? (pass != null ? "If(ErrFree({" + pass + "}),1,0)" : "0");
                label(row, "PLC packet  (" + (protocol == 100 ? "default" : ProtocolName(protocol)) + ")");
                put(D, row, "FormatOutputBuffer(0,\"" + format + "\"," + string.Join(",", values.ToArray()) + ")", "Output_PlcBuffer");
                var wr = put(E, row, "WriteResultsBuffer($A$0,$A$0," + Rel(D, row) + "," + code + "," + protocol + "," + order + ")", "Output_PlcWrite");
                if (enabled != null) wr["enable"] = enabled;
                note(F, row, offset + " bytes of Inspection Results, result code " +
                             (plc.Has("result_code") || pass == null ? code.Replace("{", "").Replace("}", "") : "1 = PASS, 0 = FAIL or #ERR") + ". Without a PLC connection (the emulator) #ERR is expected.");
                row++;
                foreach (var bm in byteMap)
                {
                    cells.Add(Text(Rel(B, row), "   byte " + bm[0], LabelStyle));
                    Band(cells, row, C, C, LabelStyle);
                    cells.Add(Text(Rel(D, row), bm[1], Css(null, Charcoal, bold: true, align: "center")));
                    cells.Add(Text(Rel(E, row), bm[2], MachineStyle));
                    note(F, row, bm[3] + (bm[3] == "1" ? " byte" : " bytes") + "  from " + bm[4]);
                    row++;
                }
                map.Add("PLC byte map (" + ProtocolName(protocol) + " Inspection Results, packed in this order, byte order " + order + "): " +
                        string.Join(", ", byteMap.Select(b => "byte " + b[0] + " " + b[1] + " " + b[2]).ToArray()) + "; " + offset + " bytes in all");
                foreach (var w in warn) map.Add("WARNING: " + w);
            }

            // ---- images and log: one time stamp for file names and log lines
            if (img != null || data != null)
            {
                // Now() in its own cell and GetClock reading it, as in the user's jobs: GetClock(Now($A$0),...) is refused at paste
                label(row, "Time stamp");
                put(D, row, "Now($A$0)", "Output_Now");
                put(E, row, "GetClock(" + Rel(D, row) + ",\"%Y%m%d_%H%M%S_%3N\")", "Output_Time");
                note(F, row, "Local time: year month day _ hour minute second _ milliseconds (no / or : in file names).");
                row++;
            }
            var server = "{Setting_OutputServer},{Setting_OutputUser},{Setting_" + PasswordSetting(img, data) + "}";
            if (img != null)
            {
                int storage = StorageCode(img, "images");
                var when = When(img, "images", "fail");
                if (when == "fail" && pass == null) throw new ToolException("outputs.images with when 'fail' needs a result with \"pass\": true.");
                var fmt = (img.Str("format") ?? "png").ToLowerInvariant();
                int fcode = fmt == "bmp" ? 0 : fmt == "jpeg" || fmt == "jpg" ? 1 : fmt == "png" ? 2 : -1;
                if (fcode < 0) throw new ToolException("outputs.images.format '" + fmt + "': use png (default), jpeg or bmp.");
                int maxAppend = Json.AsInt(img["max_append"] ?? -1, -1);
                if (maxAppend < -1 || maxAppend > 9999999) throw new ToolException("outputs.images.max_append " + maxAppend + ": -1 = no counter (default; the time stamp keeps names unique), or 0-9999999.");
                int graphics = Json.AsInt(img["graphics"] ?? 0, 0);
                if (graphics < 0 || graphics > 2) throw new ToolException("outputs.images.graphics " + graphics + ": 0 the image only (default), 1 also an SVG file with the graphics, 2 the graphics drawn into the image.");
                var prefix = img.Str("name") ?? "timestamp";
                if (prefix != "timestamp" && !FileWord.IsMatch(prefix))
                    throw new ToolException("outputs.images.name '" + prefix + "': use timestamp (default) or a short prefix of letters, digits, - and _ (no / \\ : * ? \" < > | or spaces).");
                var parts = new List<string>();
                if (prefix != "timestamp") parts.Add(Q(prefix + "_"));
                parts.Add("{Output_Time}");
                // PASS or FAIL; not the status text cell, which is #ERR (and would spoil the name) exactly when an error fails the part
                if (pass != null) { parts.Add("\"_\""); parts.Add("If(ErrFree({" + pass + "}),\"PASS\",\"FAIL\")"); }
                label(row, "Image file name");
                put(D, row, "Concatenate(" + string.Join(",", parts.ToArray()) + ")", "Output_ImageName");
                note(F, row, "For example " + (prefix != "timestamp" ? prefix + "_" : "") + "20260101_120000_000" + (pass != null ? "_FAIL" : "") +
                             "; WriteImage adds ." + new[] { "bmp", "jpg", "png" }[fcode] + ".");
                row++;
                label(row, "Save this image?");
                var gate = gated("{Setting_SaveImages}");
                put(D, row, when == "fail" ? "If(" + gate + ",If(ErrFree({" + pass + "}),0,1),0)" : gate, "Output_SaveImageNow");
                put(E, row, "WriteImage($A$0,$A$0," + storage + "," + (storage == 0 ? "\"\",\"\",\"\"" : server) + "," + (storage == 0 ? Q(img.Str("path") ?? "") : "{Setting_ImageFolder}") + "," + Rel(D, row - 1) + "," +
                            fcode + "," + maxAppend + ",0," + graphics + ")", "Output_WriteImage")["enable"] = Abs(D, row);
                note(F, row, (when == "fail" ? "FAIL images only. " : "Every image. ") + (storage == 0 ? "Saved on the camera (the emulator saves on this PC)." : "Saved to the file server in STEP 1.") +
                             " WriteImage in the 12-argument form the user's jobs store; it runs only when this cell is enabled.");
                if (storage == 0 && when == "all") map.Add("WARNING: saving every image on the camera can fill its storage (In-Sight help): use ftp or sftp, or when 'fail'");
                map.Add("outputs: " + (when == "fail" ? "FAIL images" : "every image") + " -> WriteImage (" + new[] { "camera", "FTP", "SFTP" }[storage] + ", " + new[] { "BMP", "JPEG", "PNG" }[fcode] + ")");
                row++;
            }

            // ---- CSV log line
            if (data != null)
            {
                int storage = StorageCode(data, "data");
                var when = When(data, "data", "all");
                if (when == "fail" && pass == null) throw new ToolException("outputs.data with when 'fail' needs a result with \"pass\": true.");
                var file = data.Str("file") ?? "inspection-log";
                if (!FileWord.IsMatch(file)) throw new ToolException("outputs.data.file '" + file + "': letters, digits, - and _ only (WriteData adds .csv).");
                var vals = data.Arr("values") != null
                    ? data.Arr("values").Select(Json.AsString).Where(x => !string.IsNullOrEmpty(x)).ToList()
                    : resultNames.Concat(res.Names.ContainsKey("Speed_TotalMs") ? new[] { "Speed_TotalMs" } : new string[0]).Select(x => "{" + x + "}").ToList();
                if (vals.Count == 0) throw new ToolException("outputs.data needs values, e.g. [\"{Result_Pass}\", \"{Result_WidthMm}\"], or results to log.");
                var fmt = new List<string> { "%s" };
                var cols = new List<string> { "time" };
                var args = new List<string>();
                foreach (var v in vals)
                {
                    var nm = OneName.IsMatch(v) ? v.Substring(1, v.Length - 2) : null;
                    int dec;
                    if (nm == null || !decimalsOf.TryGetValue(nm, out dec)) dec = nm != null && IsFloat(nm, decimalsOf) ? 1 : 3;
                    fmt.Add(dec < 0 ? "%s" : "%." + dec + "f");
                    // a text result goes in double quotes, so a comma in it stays in its column. Stringf has no escape for a
                    // quote (a backslash before another character just inserts it); %c of 34 is the documented way
                    args.Add(dec < 0 ? "Concatenate(" + LogQuote + "," + v + "," + LogQuote + ")" : v);
                    cols.Add(nm != null ? Regex.Replace(nm, "^(Result|Setting|Speed)_", "") : v);
                }
                label(row, "Log line  (CSV)");
                // Stringf, not FormatString: WriteData appends the text as it is, so the line carries its own CR LF
                put(D, row, "Stringf(\"" + string.Join(",", fmt.ToArray()) + "\\r\\n\",{Output_Time}," + string.Join(",", args.ToArray()) + ")", "Output_LogLine");
                note(F, row, "Columns: " + string.Join(", ", cols.ToArray()) + "." + (args.Any(x => x.StartsWith("Concatenate(" + LogQuote, StringComparison.Ordinal)) ? " Text in double quotes." : ""));
                row++;
                label(row, "Log this image?");
                var gate = gated("{Setting_LogData}");
                put(D, row, when == "fail" ? "If(" + gate + ",If(ErrFree({" + pass + "}),0,1),0)" : gate, "Output_LogNow");
                put(E, row, "WriteData(" + Rel(D, row - 1) + ",$A$0," + storage + "," + (storage == 0 ? "\"\",\"\",\"\"" : server) + "," + (storage == 0 ? Q(data.Str("path") ?? "") : "{Setting_LogFolder}") + "," + Q(file) + ",3,1)",
                    "Output_WriteData")["enable"] = Abs(D, row);
                note(F, row, (when == "fail" ? "FAIL only. " : "Every image. ") + "Appends one line to " + file + ".csv " + (storage == 0 ? "on the camera (the emulator: on this PC)" : "on the file server") + ". WriteData in the 10-argument form (CSV, append).");
                map.Add("outputs: CSV log " + file + ".csv (" + string.Join(", ", cols.ToArray()) + ") -> WriteData (" + new[] { "camera", "FTP", "SFTP" }[storage] + ")");
                row++;
            }
            map.Insert(at, "STEP " + stepNo + " (send the result) rows " + head + "-" + (row - 1) + ", columns B-R: " + string.Join(", ", names.ToArray()));
            return row;
        }

        static string Num(double v, bool isFloat)
        {
            return isFloat ? v.ToString("0.0###", CultureInfo.InvariantCulture) : ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture);
        }

        static readonly Regex TablePlaceholder = new Regex(@"\{(i|n|r|c:[^{}]+)\}");

        /// <summary>Table-only placeholders ({i} {n} {r} {c:Head}); {Name}, {first:..}, {last:..} and {cell:..} are resolved later.</summary>
        static string TableText(string s, Table t, List<Table> all, int i, int r)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return TablePlaceholder.Replace(s, m =>
            {
                var k = m.Groups[1].Value;
                if (k == "i") return i.ToString(CultureInfo.InvariantCulture);
                if (k == "n") return (i + 1).ToString(CultureInfo.InvariantCulture);
                if (k == "r") return r.ToString(CultureInfo.InvariantCulture);
                var spec = k.Substring(2);
                var tbl = t;
                var slash = spec.IndexOf('/');
                if (slash > 0)
                {
                    tbl = all.FirstOrDefault(x => string.Equals(x.Name, spec.Substring(0, slash), StringComparison.OrdinalIgnoreCase));
                    if (tbl == null) throw new ToolException("{c:" + spec + "}: no table named '" + spec.Substring(0, slash) + "'.");
                    spec = spec.Substring(slash + 1);
                }
                int col = tbl.Col(spec);
                if (col < 0) throw new ToolException("{c:" + k.Substring(2) + "}: table '" + tbl.Name + "' has no column '" + spec + "'. Columns: " + string.Join(", ", tbl.Heads.ToArray()));
                if (i >= tbl.Rows) throw new ToolException("{c:" + k.Substring(2) + "}: table '" + tbl.Name + "' has only " + tbl.Rows + " rows.");
                return Rel(col, tbl.FirstRow + i);
            });
        }

        static readonly Regex NamePlaceholder = new Regex(@"\{((?:first|last|cell):[^{}]+|[A-Za-z_][A-Za-z0-9_]*)\}");

        /// <summary>
        /// {cell:Table/Head/N}: the absolute address of row N (from 0) of a table column, e.g. $H$161. It is worked out
        /// when the layout is placed, so a formula that reads fixed rows of a table (a fit over rows 0-7, a duplicate
        /// check against row 3) follows the table when settings, results, steps or the SPEED panel grow. The table may be
        /// left out when only one table has the column ({cell:Head/N}).
        /// </summary>
        static string TableCell(string spec, List<Table> tables, string where)
        {
            var bad = "{cell:" + spec + "} in " + where + ": ";
            int slash = spec.LastIndexOf('/'), index;
            if (slash <= 0 || !int.TryParse(spec.Substring(slash + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out index))
                throw new ToolException(bad + "write {cell:Table/Head/N} with N the row index from 0, e.g. {cell:Parts/X/3}.");
            var head = spec.Substring(0, slash);
            var cands = tables;
            int ts = head.IndexOf('/');
            if (ts > 0)
            {
                var named = tables.Where(x => string.Equals(x.Name, head.Substring(0, ts), StringComparison.OrdinalIgnoreCase)).ToList();
                if (named.Count > 0) { cands = named; head = head.Substring(ts + 1); }
            }
            var hits = cands.Where(x => x.Col(head) >= 0).ToList();
            if (hits.Count == 0)
                throw new ToolException(bad + "no table column '" + head + "'" + (cands.Count == 1 ? " in table '" + cands[0].Name + "' (columns: " + string.Join(", ", cands[0].Heads.ToArray()) + ")" :
                                        tables.Count == 0 ? " (the layout has no tables)" : " (tables: " + string.Join(", ", tables.Select(x => x.Name).ToArray()) + ")") + ".");
            if (hits.Count > 1) throw new ToolException(bad + "column '" + head + "' is in several tables; write {cell:Table/" + head + "/" + index + "}.");
            var t = hits[0];
            if (index < 0 || index >= t.Rows) throw new ToolException(bad + "table '" + t.Name + "' has rows 0-" + (t.Rows - 1) + ".");
            return Abs(t.Col(head), t.FirstRow + index);
        }

        static string Resolve(string s, Dictionary<string, string> names, List<Table> tables, string where)
        {
            return NamePlaceholder.Replace(s, m =>
            {
                var k = m.Groups[1].Value;
                if (k.StartsWith("cell:")) return TableCell(k.Substring(5), tables, where);
                if (k.StartsWith("first:") || k.StartsWith("last:"))
                {
                    bool first = k.StartsWith("first:");
                    var spec = k.Substring(first ? 6 : 5);
                    var slash = spec.IndexOf('/');
                    List<Table> cands = tables;
                    if (slash > 0) { cands = tables.Where(x => string.Equals(x.Name, spec.Substring(0, slash), StringComparison.OrdinalIgnoreCase)).ToList(); spec = spec.Substring(slash + 1); }
                    var hits = cands.Where(x => x.Col(spec) >= 0).ToList();
                    if (hits.Count == 0) throw new ToolException("{" + k + "} in " + where + ": no table column '" + spec + "'.");
                    if (hits.Count > 1) throw new ToolException("{" + k + "} in " + where + ": column '" + spec + "' is in several tables; write {" + (first ? "first" : "last") + ":Table/" + spec + "}.");
                    var t = hits[0];
                    return Rel(t.Col(spec), first ? t.FirstRow : t.FirstRow + t.Rows - 1);
                }
                string addr;
                if (names.TryGetValue(k, out addr)) return addr;
                throw new ToolException("{" + k + "} in " + where + " is not a known name. Known: " + string.Join(", ", names.Keys.Where(n => !n.Contains("_") || n.StartsWith("Speed")).Take(60).ToArray()));
            });
        }

        /// <summary>Resolves {Name} references in a piece of text (e.g. a verify setting) against a layout.</summary>
        public static string ResolveText(string s, Result layout)
        {
            return Resolve(s, layout.Names, layout.Tables, "verify").Replace("$", "");
        }

        /// <summary>Resolves {Name} references in hand-placed cells of the same design.</summary>
        public static void ResolveCells(List<object> cells, Result layout)
        {
            foreach (var c in cells.OfType<JsonObject>())
            {
                var f = c.Str("formula");
                if (f != null && f.IndexOf('{') >= 0) c["formula"] = Resolve(f, layout.Names, layout.Tables, "cell " + c.Str("cell"));
                var en = c["enable"] as string;
                if (en != null && en.IndexOf('{') >= 0) c["enable"] = Resolve(en, layout.Names, layout.Tables, "cell " + c.Str("cell"));
            }
        }
    }
}
