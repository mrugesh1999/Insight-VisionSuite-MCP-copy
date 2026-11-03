using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    public sealed class JobBuildResult
    {
        public JobArchive Archive;
        public byte[] Bytes;
        public readonly List<Issue> Issues = new List<Issue>();
        public readonly List<string> Changes = new List<string>();
        public string SheetName;
        public Sheet Sheet;           // the resulting sheet (blank builds have no Archive)
        public List<string> TouchedCells = new List<string>();
    }

    /// <summary>
    /// Applies a cell/setting specification to a template job and produces a new .jobx archive.
    /// The template file on disk is never modified. Output jobs carry no signature: In-Sight
    /// firmware signs jobs itself when they are saved from Vision Suite or a device.
    /// </summary>
    public static class JobBuilder
    {
        /// <summary>cameraModel (e.g. "IS3812M", the emulator chosen in Quick Start) turns on the per-camera discrete I/O
        /// checks; without it the template job's own camera is used.</summary>
        public static JobBuildResult Build(string templatePath, JsonObject spec, Func<string, bool> isKnown, Func<string, int[]> arity,
            Func<string, Formula.Signature> documented = null, string cameraModel = null)
        {
            var a = JobArchive.Load(templatePath);
            if (a.IsSnippet || a.Manifest == null) throw new ToolException("Template must be a .jobx job file (snippets are not supported as templates).");
            if (a.Sheets.Count == 0) throw new ToolException("Template has no spreadsheet (EasyBuilder-only jobs are not supported).");
            var res = new JobBuildResult { Archive = a };

            var sheetName = spec.Str("sheet") ?? (a.Sheets.ContainsKey("Inspection") ? "Inspection" : a.Sheets.Keys.First());
            Sheet sheet;
            if (!a.Sheets.TryGetValue(sheetName, out sheet)) throw new ToolException("Template has no sheet named '" + sheetName + "'. Sheets: " + string.Join(", ", a.Sheets.Keys.ToArray()));
            res.SheetName = sheetName;

            // 1. clear / delete
            if (spec.Bool("clear_sheet"))
            {
                var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var keepSpec = spec.Str("keep_cells");
                if (!string.IsNullOrEmpty(keepSpec)) foreach (var k in CellAddr.Expand(keepSpec)) keep.Add(k);
                int before = sheet.Cells.Count();
                foreach (var c in sheet.Cells.ToList()) if (!keep.Contains(c.Address)) sheet.Remove(c.Address);
                res.Changes.Add("cleared sheet (" + before + " cells" + (keep.Count > 0 ? ", kept " + string.Join(",", keep.ToArray()) : "") + ")");
            }
            var del = spec.Str("delete");
            if (!string.IsNullOrEmpty(del))
            {
                int n = 0;
                foreach (var addr in CellAddr.Expand(del)) if (sheet.Remove(addr)) n++;
                res.Changes.Add("deleted " + n + " cell(s) in " + del);
            }

            // 2. cell edits
            ApplyCells(sheet, spec.Arr("cells") ?? new List<object>(), res);
            sheet.SortRowMajor();

            // 3. sheet-level settings
            var ss = spec.Obj("sheet_settings");
            if (ss != null)
            {
                foreach (var kv in ss)
                {
                    if (!sheet.Root.Has(kv.Key) || kv.Key == "cells" || kv.Key == "$type")
                        throw new ToolException("Unknown sheet setting '" + kv.Key + "'. Allowed: " +
                            string.Join(", ", sheet.Root.Keys.Where(k => k != "cells" && k != "$type").ToArray()));
                    sheet.Root[kv.Key] = Coerce(sheet.Root[kv.Key], kv.Value, "sheet setting " + kv.Key);
                    res.Changes.Add("sheet " + kv.Key + " = " + Json.Write(sheet.Root[kv.Key]));
                }
            }

            // 4. acquisition settings (only keys that already exist in the template, range-checked)
            var acq = spec.Obj("acquisition");
            if (acq != null)
            {
                var tacq = a.Manifest.Obj("AcqSettings");
                if (tacq == null) throw new ToolException("Template has no AcqSettings.");
                foreach (var kv in acq)
                {
                    if (!tacq.Has(kv.Key) || kv.Key.EndsWith("Range") || kv.Key.EndsWith("Values") || kv.Key == "$type")
                        throw new ToolException("Unknown acquisition setting '" + kv.Key + "'. Editable keys: " +
                            string.Join(", ", tacq.Keys.Where(k => !k.EndsWith("Range") && !k.EndsWith("Values") && k != "$type").ToArray()));
                    var nv = Coerce(tacq[kv.Key], kv.Value, "acquisition " + kv.Key);
                    var range = tacq.Arr(kv.Key + "Range");
                    if (range != null && range.Count == 2 && range[0] is JsonNumber && nv is JsonNumber)
                    {
                        double lo = Json.AsDouble(range[0]), hi = Json.AsDouble(range[1]), v = ((JsonNumber)nv).Value;
                        if (v < lo || v > hi) throw new ToolException("Acquisition " + kv.Key + "=" + v + " is outside the camera range [" + lo + ", " + hi + "].");
                    }
                    var values = tacq.Obj(kv.Key + "Values");
                    if (values != null && nv is JsonNumber && !values.Has(((JsonNumber)nv).Raw))
                        throw new ToolException("Acquisition " + kv.Key + " must be one of: " + string.Join(", ", values.Select(x => x.Key + " (" + Json.AsString(x.Value) + ")").ToArray()));
                    tacq[kv.Key] = nv;
                    res.Changes.Add("acquisition " + kv.Key + " = " + Json.Write(nv));
                }
            }

            // 5. validate
            var meta = a.Manifest.Obj("Metadata");
            var model = !string.IsNullOrEmpty(cameraModel) ? cameraModel : meta == null ? null : meta.Str("CameraType");
            res.Issues.AddRange(Formula.ValidateSheet(sheet, isKnown, arity, null, documented, model));
            res.Issues.AddRange(Formula.ValidateNames(sheet, res.TouchedCells));
            res.Issues.AddRange(Formula.LegacyIssues(sheet, res.TouchedCells));
            res.Issues.AddRange(Formula.OperatorIssues(sheet, res.TouchedCells));
            res.Sheet = sheet;

            // 6. rebuild archive: drop orphaned data files, re-encode sheet, update manifest
            var referenced = new HashSet<string>(StringComparer.Ordinal);
            CollectFileRefs(a.Manifest, referenced);
            foreach (var s in a.Sheets.Values) CollectFileRefs(s.Root, referenced);
            var removed = a.Entries.Where(e => e.Name.StartsWith("data/") && !referenced.Contains(e.Name)).Select(e => e.Name).ToList();
            a.Entries.RemoveAll(e => removed.Contains(e.Name));
            if (removed.Count > 0) res.Changes.Add("removed " + removed.Count + " unreferenced model/data file(s)");

            foreach (var kv in a.Sheets.ToList())
            {
                var oldName = a.SheetEntryNames[kv.Key];
                var encoded = a.EncodeSheet(kv.Value);
                var newName = "sheets/" + JobArchive.Sha256Hex(encoded);
                var entry = a.Find(oldName);
                entry.Name = newName;
                entry.Data = encoded;
                a.SheetEntryNames[kv.Key] = newName;
                var fref = a.Manifest.Obj("Sheets").Obj(kv.Key);
                fref["id"] = newName;
            }

            if (!spec.Has("new_job_id") || spec.Bool("new_job_id")) a.Manifest["JobID"] = Guid.NewGuid().ToString();
            a.Entries.RemoveAll(e => e.Name == "Job.json.sig");
            a.Find("Job.json").Data = Encoding.UTF8.GetBytes(Json.Write(a.Manifest));

            res.Bytes = Tar.Write(a.Entries);
            var check = JobArchive.FromBytes(res.Bytes);
            if (check.Sheets.Count != a.Sheets.Count) throw new InvalidOperationException("Internal check failed: rebuilt archive did not re-open cleanly.");
            return res;
        }

        /// <summary>Writes cell specs ({cell, formula|text, name, enable, style, graphics_style, state}) into a sheet. New cells
        /// are put in row order once, at the end: a look through the sheet and a sort for every cell made a 4,900-cell design
        /// take a minute to check, longer than a client waits for the build's task id.</summary>
        public static void ApplyCells(Sheet sheet, List<object> cells, JobBuildResult res)
        {
            var byAddr = new Dictionary<string, Cell>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in sheet.Cells) if (!byAddr.ContainsKey(c.Address)) byAddr[c.Address] = c;
            bool added = false;
            foreach (var o in cells)
            {
                var cs = o as JsonObject;
                if (cs == null) throw new ToolException("Each entry in 'cells' must be an object like {\"cell\":\"A0\",\"formula\":\"AcquireImage()\"}.");
                var addr = cs.Str("cell");
                if (string.IsNullOrEmpty(addr)) throw new ToolException("A cell entry is missing 'cell'.");
                int col, row;
                if (!CellAddr.TryParse(addr, out col, out row) || col >= CellAddr.MaxCols || row >= CellAddr.MaxRows)
                    throw new ToolException("Cell '" + addr + "' is outside A0:Z399.");
                addr = CellAddr.Format(col, row);

                string expr = null;
                if (cs.Has("text")) expr = "'" + (cs.Str("text") ?? "");
                else if (cs.Has("formula"))
                {
                    expr = (cs.Str("formula") ?? "").Trim();
                    if (expr.StartsWith("=")) expr = expr.Substring(1).TrimStart();
                }
                Cell cell;
                bool existed = byAddr.TryGetValue(addr, out cell);
                if (!existed)
                {
                    cell = Cell.Create(addr, "");
                    sheet.RawCells.Add(cell.Raw);
                    byAddr[addr] = cell;
                    added = true;
                }
                var detail = new List<string>();
                if (expr != null && expr != cell.Expression)
                {
                    cell.Expression = expr;
                    cell.Result = null;
                    if (!cs.Has("state")) cell.State = null;
                    detail.Add(expr.Length == 0 ? "(empty)" : expr);
                }
                if (cs.Has("name")) { cell.Name = cs.Str("name") ?? ""; detail.Add("name=" + cell.Name); }
                if (cs.Has("enable"))
                {
                    var en = cs["enable"];
                    if (en is bool) cell.Enable = new JsonNumber((bool)en ? "1" : "0");
                    else if (en is JsonNumber) cell.Enable = new JsonNumber(((JsonNumber)en).Value != 0 ? "1" : "0");
                    else
                    {
                        var s = Json.AsString(en) ?? "";
                        if (!Formula.IsCellRef(s))
                            throw new ToolException("Cell " + addr + ": 'enable' must be true/false or one cell reference like \"P9\"" + (s.Trim().Length > 0 ? ", not '" + Cell.Clip(s, 80) +
                                                    "'. Put an expression in a cell of its own and enable with that cell (a layout step row or table column does this for you)." : "."));
                        cell.Enable = CellAddr.Normalize(s.Replace("$", ""));
                    }
                    detail.Add("enable=" + Json.AsString(cell.Enable));
                }
                if (cs.Has("style")) { cell.Style = cs.Str("style") ?? ""; detail.Add("style"); }
                if (cs.Has("graphics_style")) { cell.GraphicsStyle = cs.Str("graphics_style") ?? ""; detail.Add("graphics_style"); }
                if (cs.Has("state")) { cell.State = cs["state"]; detail.Add("state"); }
                res.TouchedCells.Add(addr);
                res.Changes.Add((existed ? "set " : "add ") + addr + (detail.Count > 0 ? ": " + string.Join(" | ", detail.ToArray()) : " (unchanged)"));
            }
            if (added) sheet.SortRowMajor();
        }

        /// <summary>
        /// Builds a design onto a blank job — what File > New Job gives: only A0 = AcquireImage(). Used to validate
        /// jobs that are created from scratch (every tool, including trained patterns, placed by the design).
        /// </summary>
        public static JobBuildResult BuildBlank(JsonObject spec, Func<string, bool> isKnown, Func<string, int[]> arity, Func<string, Formula.Signature> documented = null,
            string cameraModel = null)
        {
            var res = new JobBuildResult { SheetName = spec.Str("sheet") ?? "Inspection" };
            var sheet = new Sheet(new JsonObject());
            sheet.GetOrCreate("A0").Expression = "AcquireImage()";
            ApplyCells(sheet, spec.Arr("cells") ?? new List<object>(), res);
            foreach (var step in (spec.Arr("then") ?? new List<object>()).OfType<JsonObject>())
                ApplyCells(sheet, step.Arr("cells") ?? new List<object>(), res);
            sheet.SortRowMajor();
            res.Issues.AddRange(Formula.ValidateSheet(sheet, isKnown, arity, null, documented, cameraModel));
            var touched = res.TouchedCells.Distinct().ToList();
            res.Issues.AddRange(Formula.ValidateNames(sheet, touched));
            res.Issues.AddRange(Formula.LegacyIssues(sheet, touched));
            res.Issues.AddRange(Formula.OperatorIssues(sheet, touched));
            res.Sheet = sheet;
            return res;
        }

        private static object Coerce(object existing, object value, string what)
        {
            if (existing is JsonNumber)
            {
                if (value is bool) return new JsonNumber((bool)value ? "1" : "0");
                double d = Json.AsDouble(value, double.NaN);
                if (double.IsNaN(d)) throw new ToolException(what + " must be a number.");
                bool wasInt = ((JsonNumber)existing).Raw.IndexOfAny(new[] { '.', 'e', 'E' }) < 0;
                return wasInt ? JsonNumber.From((long)Math.Round(d)) : JsonNumber.From(d);
            }
            if (existing is bool)
            {
                if (value is bool) return value;
                return Json.AsDouble(value) != 0;
            }
            if (existing is string || existing == null) return Json.AsString(value) ?? "";
            return value;
        }

        /// <summary>
        /// True when a cell keeps trained or labelled data in its state, which a paste cannot carry: a file anywhere in
        /// the state (a PatMax pattern, Edge AI samples and model, a OneVision archive), Edge AI dataset keys (small
        /// datasets are inline only), or an Edge AI / ViDi EL / OneVision tool with any state at all.
        /// </summary>
        public static bool HoldsTrainedData(Cell c)
        {
            if (c == null || c.State == null) return false;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            CollectFileRefs(c.State, ids);
            if (ids.Count > 0) return true;
            var o = c.State as JsonObject;
            if (o == null) return false;
            foreach (var k in new[] { "classification_dataset_bv", "training_result_bv", "training_artifact", "images", "masks" })
                if (o.Has(k)) return true;
            return o.Count > 0 && EdgeAiState.IsLearnedTool(c.Expression);
        }

        public static void CollectFileRefs(object node, HashSet<string> ids)
        {
            var o = node as JsonObject;
            if (o != null)
            {
                if (o.Str("$type") == "FileRef" && o.Str("id") != null) ids.Add(o.Str("id"));
                foreach (var kv in o) CollectFileRefs(kv.Value, ids);
                return;
            }
            var l = node as List<object>;
            if (l != null) foreach (var x in l) CollectFileRefs(x, ids);
        }
    }
}
