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
    ///   tables        one row per found part (zebra rows, column headers)
    ///
    /// Formulas refer to other items by name in braces: {SliceTopPct} becomes $I$4, {FindCans} becomes $D$23.
    /// Inside tables: {i} (0-based row index), {n} (1-based), {r} (sheet row), {c:Head} (this row's cell in column
    /// Head), {c:Table/Head} (same index in another table), {first:Head} / {last:Head} (column ends, for Sum ranges).
    /// </summary>
    public static class JobLayout
    {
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
            public int LastRow;
            internal readonly List<Table> Tables = new List<Table>();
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
            cells.Add(Text(Rel(B, top), "STEP 1  -  SETTINGS  (safe to change)", SectionStyle));
            Band(cells, top, C, J, SectionStyle);
            int row = top + 1;
            var thenCells = new List<object>();
            var plots = new List<string[]>();   // { formula, label } drawn in the "show on the image" step
            var pendingRegions = new List<JsonObject>();
            foreach (var s in settings)
            {
                var name = CheckName(s.Str("name"), "A setting");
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
            string statusCell = null, totalCell = null;
            var resultCells = new List<string>();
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
                resultCells.Add(Rel(T, row));
                if (r == pass)
                {
                    cells.Add(Formula(Rel(U, row), "If(" + Rel(T, row) + ",\"PASS\",\"FAIL\")", BigStyle));
                    statusCell = Rel(U, row);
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

            // ---- steps: placed after the panels; rows are numbered now so names resolve everywhere
            var steps = (layout.Arr("steps") ?? new List<object>()).OfType<JsonObject>().ToList();
            var timed = new List<string[]>();   // { label, cell to wait for, or null + helper formula }
            int speedRows = speedOn ? 3 : 0;   // header + limit + timed-out
            // timed items are known before placement: count them for the speed panel size
            int timedCount = steps.Sum(st => (st.Arr("rows") ?? new List<object>()).OfType<JsonObject>().Count(rw => rw.Bool("timed")) + (st.Bool("timed") ? 1 : 0)) +
                             (layout.Arr("tables") ?? new List<object>()).OfType<JsonObject>().Count(t => t.Bool("timed"));
            if (speedOn) speedRows += timedCount + (timedCount > 0 ? 1 : 0);
            int speedTop = resultsEnd + 2;
            int stepsTop = Math.Max(settingsEnd, speedOn ? speedTop + speedRows - 1 : resultsEnd) + 2;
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
                    for (int k = 0; k < formulas.Count; k++, col++)
                    {
                        if (formulas[k] == null) continue;
                        var nm = k == 0 && rw.Has("name") ? CheckName(rw.Str("name"), "A tool row") : null;
                        var cell = Formula(Rel(col, row), formulas[k], NamedStyle(rw.Str("style"), Json.AsInt(rw["decimals"] ?? 0, 0), false) ?? ToolValueStyle(), nm);
                        if (rw.Has("enable") && k == 0) cell["enable"] = rw["enable"];
                        pending.Add(new KeyValuePair<JsonObject, string>(cell, "step row " + (rw.Str("label") ?? "")));
                        cells.Add(cell);
                        stepCells.Add(Rel(col, row));
                        if (nm != null) res.Names[nm] = Abs(col, row);
                    }
                    if (!string.IsNullOrEmpty(rw.Str("note"))) cells.Add(Text(Rel(col, row), rw.Str("note"), NoteStyle));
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
                if (details != null)
                {
                    var dcell = Formula(Rel(D, row), details, MachineStyle);
                    pending.Add(new KeyValuePair<JsonObject, string>(dcell, "banner details"));
                    cells.Add(dcell);
                    col++;
                }
                if (statusCell != null) { cells.Add(Formula(Rel(col, row), "PlotString($A$0," + statusCell + "," + xy(40, 40) + "," + color + ",24,0,1)", MachineStyle)); col++; }
                if (details != null) { cells.Add(Formula(Rel(col, row), "PlotString($A$0," + Rel(D, row) + "," + xy(40, statusCell != null ? 270 : 40) + "," + color + "," + (statusCell != null ? 12 : 16) + ",0,1)", MachineStyle)); col++; }
                if (statusCell != null || details != null)
                    cells.Add(Text(Rel(col, row), "PASS/FAIL (24 pt) and the details line (12 pt) are drawn inside the image, top-left of the screen" + (rot != null ? " (setting " + rot.Replace("$", "") + ")." : "."), NoteStyle));
                // one row per four regions: each plot shows while its Show box is ticked
                for (int k = 0; k < plots.Count; k += 4)
                {
                    row++;
                    cells.Add(Text(Rel(B, row), k == 0 ? "Regions on the image" : "", ToolStyle));
                    Band(cells, row, C, C, ToolStyle);
                    for (int j = 0; j < 4 && k + j < plots.Count; j++) cells.Add(Formula(Rel(D + j, row), plots[k + j][0], MachineStyle));
                    if (k == 0) cells.Add(Text(Rel(D + Math.Min(4, plots.Count), row), "Tick a Show box in STEP 1 (or next to the region) to draw it; double-click a region cell to drag it on the image.", NoteStyle));
                }
                stepMap.Add("STEP " + stepNo + " (result text" + (plots.Count > 0 ? ", regions" : "") + ") rows " + headRow + "-" + row);
                stepNo++;
                row++;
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
                            if (cs.Has("enable")) cell["enable"] = TableText(Json.AsString(cs["enable"]), t, tables, i, r);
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
            if (thenCells.Count > 0) res.Then.Add(Json.Obj("note", "set trigger settings back after the first run (e.g. stop training)", "cells", thenCells));
            return res;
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
        /// locator's [x, y, angle] on that training image.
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
            var formula = composite
                ? "EditCompositeRegion($A$0," + fixture + ",1,1,1,1,1," + Q(cap) + ",0)"
                : "EditRegion($A$0," + fixture + ",1,1,1," + (s.Bool("bend") ? "1" : "0") + "," + Q(cap) + ",0)";
            var cell = Formula(Rel(col, row), formula, ControlStyle, "Region_" + name);
            cell["state"] = ControlStates.Bytes(composite ? ControlStates.EditCompositeRegion(shapes, rel, cap) : ControlStates.EditRegion(shapes[0], rel[0], cap));
            cells.Add(cell);
            if (fixture.IndexOf('{') >= 0) pendingRegions.Add(cell);
            var at2 = Abs(col, row);
            res.Names[name] = at2;
            res.Names["Region_" + name] = at2;
            // Show checkbox next to it
            var showName = "Show" + name;
            var show = Formula(Rel(col + 1, row), "CheckBox(\"Show\")", ControlStyle, "Setting_" + showName);
            show["state"] = ControlStates.Bytes(ControlStates.CheckBox("Show", !s.Has("show") || s.Bool("show")));
            cells.Add(show);
            res.Names[showName] = Abs(col + 1, row);
            var color = s.Str("color") ?? "0x00AEEF";
            var r = at2;
            plots.Add(new[]
            {
                composite ? "PlotCompositeRegion($A$0," + r + "," + Q(cap) + "," + color + "," + Abs(col + 1, row) + ")"
                          : "PlotRegion($A$0,GetX(" + r + "),GetY(" + r + "),GetWidth(" + r + "),GetHeight(" + r + "),GetAngle(" + r + "),GetCurve(" + r + ")," + Q(cap) + "," + color + "," + Abs(col + 1, row) + ")",
                label
            });
        }

        static string Num(double v, bool isFloat)
        {
            return isFloat ? v.ToString("0.0###", CultureInfo.InvariantCulture) : ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture);
        }

        static readonly Regex TablePlaceholder = new Regex(@"\{(i|n|r|c:[^{}]+)\}");

        /// <summary>Table-only placeholders ({i} {n} {r} {c:Head}); {Name}, {first:..} and {last:..} are resolved later.</summary>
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

        static readonly Regex NamePlaceholder = new Regex(@"\{((?:first|last):[^{}]+|[A-Za-z_][A-Za-z0-9_]*)\}");

        static string Resolve(string s, Dictionary<string, string> names, List<Table> tables, string where)
        {
            return NamePlaceholder.Replace(s, m =>
            {
                var k = m.Groups[1].Value;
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
