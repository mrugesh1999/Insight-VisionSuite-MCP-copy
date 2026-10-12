using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace IsvsMcp
{
    /// <summary>
    /// Writes a self-contained HTML document for a job: high-level breakdown, step-by-step walkthrough of the sheet,
    /// settings / results / speed tables, the Cognex functions used (with the In-Sight help summary), per-image test
    /// results with screenshots, and maintenance notes. Everything comes from the saved (signed) job, its per-image
    /// result copies in Claude-Runs, and the text Claude supplies; it opens in any browser or in Word and prints to PDF.
    /// </summary>
    public static class JobDocument
    {
        public sealed class ImageRun
        {
            public string Name;
            public Dictionary<string, string> Results = new Dictionary<string, string>();
            public string ScreenshotPath;
        }

        static string H(string s) { return WebUtility.HtmlEncode(s ?? ""); }

        /// <summary>Paragraphs separated by blank lines; lines starting with "- " become bullet lists.</summary>
        static string Prose(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            var sb = new StringBuilder();
            foreach (var block in Regex.Split(text.Trim(), @"\r?\n\s*\r?\n"))
            {
                var lines = block.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
                if (lines.All(l => l.TrimStart().StartsWith("- ")))
                    sb.Append("<ul>").Append(string.Concat(lines.Select(l => "<li>" + H(l.TrimStart().Substring(2)) + "</li>"))).Append("</ul>");
                else sb.Append("<p>").Append(H(string.Join(" ", lines))).Append("</p>");
            }
            return sb.ToString();
        }

        static string TextLeftOf(Sheet sheet, Cell c)
        {
            for (int col = c.Col - 1; col >= 0; col--)
            {
                var t = sheet.Get(CellAddr.Format(col, c.Row));
                if (t != null && t.IsText && t.Expression.Length > 1) return t.Expression.Substring(1);
            }
            return "";
        }

        static string TextRightOf(Sheet sheet, Cell c)
        {
            var t = sheet.Get(CellAddr.Format(c.Col + 1, c.Row));
            return t != null && t.IsText ? t.Expression.Substring(1) : "";
        }

        /// <summary>A section bar: bold text on the yellow fill (the layout template's SECTION style).</summary>
        static bool IsSection(Cell c)
        {
            return c.IsText && c.Style.Contains("bold") && c.Expression.Length > 4 &&
                   (c.Style.Contains("background-color:rgba(255,204,0") || c.Style.Contains("background-color: rgba(255,204,0"));
        }

        public static string Write(string jobPath, string displayPath, string outPath, string title, string summary, string maintenance,
            IList<ImageRun> runs, Func<string, string> functionSummary, string designPath, string sheetPng, string legend)
        {
            int section = 0;
            Func<string, string> h2 = t => "<h2>" + (++section) + ". " + H(t) + "</h2>";
            var a = JobArchive.Load(jobPath);
            Sheet sheet;
            if (!a.Sheets.TryGetValue("Inspection", out sheet)) sheet = a.Sheets.Values.First();
            var cells = sheet.Cells.ToList();
            var named = cells.Where(c => c.Name.Length > 0).ToList();
            var cam = a.Manifest == null ? null : a.Manifest.Obj("DeviceInfo") ?? a.Manifest;
            var acq = a.Manifest == null ? null : a.Manifest.Obj("AcqSettings");

            var sb = new StringBuilder();
            sb.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
            sb.Append("<title>").Append(H(title)).Append("</title><style>");
            sb.Append(@"
:root{--ink:#1e1e1e;--muted:#5a5a5a;--line:#dcdcdc;--band:#f2f2f2;--accent:#ffcc00;--dark:#1e1e1e;--pass:#1f8a3a;--fail:#c62828;--low:#e07b00;--edge:#7a7a7a}
*{box-sizing:border-box}body{margin:0;font:15px/1.55 'Segoe UI',Arial,sans-serif;color:var(--ink);background:#fff}
header{background:var(--dark);color:#fff;padding:28px 40px 22px;border-bottom:6px solid var(--accent)}
header h1{margin:0 0 6px;font-size:26px;color:var(--accent)}header .meta{color:#d8d8d8;font-size:13px}
main{max-width:1100px;margin:0 auto;padding:10px 40px 60px}
h2{font-size:20px;margin:34px 0 10px;padding-bottom:6px;border-bottom:3px solid var(--accent)}
h3{font-size:16px;margin:22px 0 6px}
table{border-collapse:collapse;width:100%;margin:10px 0 18px;font-size:14px}
th{background:#404040;color:#fff;text-align:left;padding:7px 10px;font-weight:600}
td{padding:6px 10px;border-bottom:1px solid var(--line);vertical-align:top}tr:nth-child(even) td{background:#fafafa}
td.num{text-align:right;font-variant-numeric:tabular-nums}code{background:var(--band);padding:1px 5px;border-radius:3px;font-size:13px}
.cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(170px,1fr));gap:12px;margin:14px 0}
.card{border:1px solid var(--line);border-left:5px solid var(--accent);padding:10px 14px;border-radius:4px}
.card b{display:block;font-size:22px}.card span{color:var(--muted);font-size:13px}
.pass{color:var(--pass);font-weight:700}.fail{color:var(--fail);font-weight:700}.low{color:var(--low);font-weight:700}.edge{color:var(--edge);font-weight:700}
figure{margin:14px 0}figure img{max-width:100%;border:1px solid var(--line)}figcaption{color:var(--muted);font-size:13px}
.note{background:#fff8d6;border-left:5px solid var(--accent);padding:10px 14px;margin:12px 0}
ol.walk>li{margin:0 0 10px}ol.walk .what{color:var(--muted)}ol.walk ul{margin:4px 0 0;padding-left:20px}ol.walk .note2{color:var(--muted);font-size:13.5px}
footer{color:var(--muted);font-size:12px;border-top:1px solid var(--line);margin-top:40px;padding-top:12px}
@media print{header{-webkit-print-color-adjust:exact;print-color-adjust:exact}h2{break-after:avoid}figure,table{break-inside:avoid}}
@media (max-width:640px){header,main{padding-left:16px;padding-right:16px}}");
            sb.Append("</style></head><body>");

            // header
            sb.Append("<header><h1>").Append(H(title)).Append("</h1><div class=\"meta\">");
            sb.Append(H(displayPath)).Append(" &nbsp;|&nbsp; ").Append(H(string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd HH:mm}", File.GetLastWriteTime(jobPath))));
            sb.Append(" &nbsp;|&nbsp; signature: ").Append(a.HasSignature ? "present (saved by Vision Suite)" : "NONE");
            var iw = acq == null ? null : Json.AsString(acq["imageWidth"] ?? acq["width"]);
            if (!string.IsNullOrEmpty(iw)) sb.Append(" &nbsp;|&nbsp; image width ").Append(H(iw));
            sb.Append("</div></header><main>");

            // high-level breakdown
            sb.Append(h2("Overview")).Append(Prose(summary));
            if (runs != null && runs.Count > 0)
            {
                Func<ImageRun, string, string> v = (r, k) => { string x; return r.Results.TryGetValue(k, out x) ? x : ""; };
                bool hasPass = runs.Any(r => r.Results.ContainsKey("Result_Pass"));
                // one column per Result_* cell, in sheet order, labelled with the sheet's own label
                var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in named) if (!order.ContainsKey(c.Name)) order[c.Name] = c.Row * 100 + c.Col;
                var keys = runs.SelectMany(r => r.Results.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                               .Where(k => k.StartsWith("Result_", StringComparison.OrdinalIgnoreCase) && !k.Equals("Result_Pass", StringComparison.OrdinalIgnoreCase))
                               .OrderBy(k => order.ContainsKey(k) ? order[k] : int.MaxValue).Take(10).ToList();
                Func<string, string> label = k =>
                {
                    var c = named.FirstOrDefault(x => x.Name.Equals(k, StringComparison.OrdinalIgnoreCase));
                    var t = c == null ? "" : TextLeftOf(sheet, c);
                    if (t.Length == 0) t = k.Substring(k.IndexOf('_') + 1);
                    var paren = t.IndexOf("  (", StringComparison.Ordinal);
                    return paren > 0 ? t.Substring(0, paren) : t;
                };
                sb.Append("<h3>Results on the test images</h3><table><tr><th>Image</th>").Append(hasPass ? "<th>Result</th>" : "");
                foreach (var k in keys) sb.Append("<th>").Append(H(label(k))).Append("</th>");
                sb.Append("<th>Total time</th></tr>");
                foreach (var r in runs)
                {
                    sb.Append("<tr><td>").Append(H(r.Name)).Append("</td>");
                    if (hasPass) sb.Append("<td class=\"").Append(v(r, "Result_Pass") == "1" ? "pass\">PASS" : "fail\">FAIL").Append("</td>");
                    foreach (var k in keys) sb.Append("<td class=\"num\">").Append(H(Num(v(r, k)))).Append("</td>");
                    sb.Append("<td class=\"num\">").Append(H(Ms(v(r, "Speed_TotalMs")))).Append("</td></tr>");
                }
                sb.Append("</table>");
                var times = runs.Select(r => Json.AsDouble(v(r, "Speed_TotalMs"), double.NaN)).Where(t => !double.IsNaN(t)).ToList();
                if (times.Count > 0)
                {
                    sb.Append("<div class=\"cards\"><div class=\"card\"><b>").Append(times.Max().ToString("0", CultureInfo.InvariantCulture)).Append(" ms</b><span>slowest total inspection time</span></div>")
                      .Append("<div class=\"card\"><b>").Append(times.Average().ToString("0", CultureInfo.InvariantCulture)).Append(" ms</b><span>average over ").Append(times.Count).Append(" image(s)</span></div>");
                    var limit = runs.Select(r => Json.AsDouble(v(r, "Speed_LimitMs"), double.NaN)).FirstOrDefault(t => !double.IsNaN(t));
                    if (limit > 0) sb.Append("<div class=\"card\"><b>").Append(limit.ToString("0", CultureInfo.InvariantCulture)).Append(" ms</b><span>time limit set in the job</span></div>");
                    sb.Append("</div>");
                    // where the time goes: every other Speed_*Ms value, averaged
                    var parts = runs.SelectMany(r => r.Results.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                        .Where(k => k.StartsWith("Speed_", StringComparison.OrdinalIgnoreCase) && k.EndsWith("Ms", StringComparison.OrdinalIgnoreCase) &&
                                    !k.Equals("Speed_TotalMs", StringComparison.OrdinalIgnoreCase) && !k.Equals("Speed_LimitMs", StringComparison.OrdinalIgnoreCase) &&
                                    k.IndexOf("DoneAt", StringComparison.OrdinalIgnoreCase) < 0)
                        .OrderBy(k => order.ContainsKey(k) ? order[k] : int.MaxValue).ToList();
                    if (parts.Count > 0)
                    {
                        sb.Append("<h3>Where the time goes (average)</h3><table><tr><th>Step</th><th>Time</th><th>Share of the total</th></tr>");
                        var total = times.Average();
                        foreach (var k in parts)
                        {
                            var vals = runs.Select(r => Json.AsDouble(v(r, k), double.NaN)).Where(t => !double.IsNaN(t)).ToList();
                            if (vals.Count == 0) continue;
                            var avg = vals.Average();
                            sb.Append("<tr><td>").Append(H(label(k))).Append("</td><td class=\"num\">").Append(avg.ToString("0.0", CultureInfo.InvariantCulture)).Append(" ms</td><td class=\"num\">")
                              .Append(total > 0 ? (100 * avg / total).ToString("0", CultureInfo.InvariantCulture) + " %" : "").Append("</td></tr>");
                        }
                        sb.Append("</table>");
                    }
                }
            }

            // walkthrough: one entry per coloured section bar, described from what is under it
            sb.Append(h2("How the job works, step by step")).Append("<p>The sheet reads top to bottom. Each item below is one coloured bar in the sheet and what sits under it.</p><ol class=\"walk\">");
            var sections = cells.Where(IsSection).OrderBy(c => c.Row).ThenBy(c => c.Col).ToList();
            // a bar across the whole sheet (its yellow band reaches column L+) splits the sheet; the settings bar (left) and
            // the result / speed bars (right) share rows, so their blocks are limited to their own side
            Func<Cell, bool> fullWidth = sec => sec.Col < 11 && !sections.Any(x => x.Row == sec.Row && x.Col >= 11) &&
                                               cells.Any(c => c.Row == sec.Row && c.Col >= 11 && c.Style.Contains("rgba(255,204,0"));
            foreach (var sec in sections)
            {
                bool right = sec.Col >= 11, full = fullWidth(sec);
                var nextRow = sections.Where(x => x.Row > sec.Row && (full || fullWidth(x) || (x.Col >= 11) == right)).Select(x => x.Row).DefaultIfEmpty(CellAddr.MaxRows).Min();
                var block = cells.Where(c => c.Row > sec.Row && c.Row < nextRow && (full || (right ? c.Col >= 11 : c.Col < 11))).ToList();
                sb.Append("<li><b>").Append(H(sec.Expression.Substring(1))).Append("</b>");
                var heads = block.Where(c => c.IsText && c.Style.Contains("rgba(64,64,64")).OrderBy(c => c.Col).ToList();
                var controls = block.Where(c => c.Expression.StartsWith("Edit", StringComparison.OrdinalIgnoreCase)).ToList();
                var namedHere = block.Where(c => c.Name.Length > 0 && !c.Name.StartsWith("Setting", StringComparison.OrdinalIgnoreCase)).ToList();
                if (heads.Count > 2)
                {
                    var dataRows = block.Where(c => c.Row > heads[0].Row && !c.IsText).Select(c => c.Row).Distinct().Count();
                    sb.Append("<div class=\"what\">A table with one row per item (" + dataRows + " rows). Columns: ")
                      .Append(H(string.Join(", ", heads.Select(c => c.Expression.Substring(1)).ToArray()))).Append(".</div>");
                }
                else if (controls.Count > 0)
                {
                    sb.Append("<div class=\"what\">").Append(controls.Count).Append(" setting(s) in the yellow boxes: ")
                      .Append(H(string.Join("; ", controls.Take(8).Select(c => TextLeftOf(sheet, c)).ToArray()))).Append(controls.Count > 8 ? "; ..." : "")
                      .Append(". See <i>Settings you can change</i>.</div>");
                }
                else if (namedHere.Count > 0 && block.All(c => c.IsText || c.Name.Length > 0 || c.Col >= 11))
                {
                    sb.Append("<div class=\"what\">").Append(H(string.Join("; ", namedHere.Take(10).Select(c => (TextLeftOf(sheet, c).Length > 0 ? TextLeftOf(sheet, c) : c.Name)).ToArray())))
                      .Append(". See <i>Results and speed</i>.</div>");
                }
                else
                {
                    // tool rows: a bold label in column B, the Cognex function(s) to its right, a note at the end
                    var labels = block.Where(c => c.Col == 1 && c.IsText && c.Style.Contains("bold")).OrderBy(c => c.Row).ToList();
                    if (labels.Count > 0)
                    {
                        sb.Append("<ul>");
                        foreach (var lab in labels.Take(14))
                        {
                            var rowCells = cells.Where(c => c.Row == lab.Row && c.Col > 2 && c.Col < 11).OrderBy(c => c.Col).ToList();
                            var funcs = rowCells.Where(c => !c.IsText).SelectMany(c => c.Functions()).Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToList();
                            var note = rowCells.Where(c => c.IsText && c.Expression.Length > 1).Select(c => c.Expression.Substring(1)).FirstOrDefault();
                            sb.Append("<li>").Append(H(lab.Expression.Substring(1)));
                            if (funcs.Count > 0) sb.Append(" &ndash; <code>").Append(H(string.Join("</code>, <code>", funcs.ToArray())).Replace("&lt;/code&gt;, &lt;code&gt;", "</code>, <code>")).Append("</code>");
                            if (!string.IsNullOrEmpty(note)) sb.Append("<br><span class=\"note2\">").Append(H(note)).Append("</span>");
                            sb.Append("</li>");
                        }
                        sb.Append("</ul>");
                    }
                    else
                    {
                        var n = block.Count(c => !c.IsText && c.Expression.Length > 0);
                        if (n > 0) sb.Append("<div class=\"what\">").Append(n).Append(" working cells (no need to edit).</div>");
                    }
                }
                sb.Append("</li>");
            }
            sb.Append("</ol>");
            if (sheetPng != null && File.Exists(sheetPng))
                sb.Append("<figure><img alt=\"Spreadsheet layout\" src=\"data:image/png;base64,").Append(Convert.ToBase64String(File.ReadAllBytes(sheetPng)))
                  .Append("\"><figcaption>The top of the spreadsheet as laid out in Vision Suite (formulas show the function they call).</figcaption></figure>");

            // settings
            var settings = named.Where(c => c.Name.StartsWith("Setting", StringComparison.OrdinalIgnoreCase)).OrderBy(c => c.Row).ToList();
            if (settings.Count > 0)
            {
                sb.Append(h2("Settings you can change")).Append("<table><tr><th>Setting</th><th>Cell</th><th>Value</th><th>Allowed</th><th>Unit</th></tr>");
                foreach (var c in settings)
                {
                    var st = c.State as JsonObject;
                    sb.Append("<tr><td>").Append(H(TextLeftOf(sheet, c))).Append("<br><code>").Append(H(c.Name)).Append("</code></td><td>").Append(c.Address).Append("</td><td class=\"num\">")
                      .Append(H(st != null && st.Has("value") ? Json.AsString(st["value"]) : c.ResultSummary(20))).Append("</td><td>")
                      .Append(H(st != null && st.Has("min") ? Json.AsString(st["min"]) + " to " + Json.AsString(st["max"]) : "")).Append("</td><td>").Append(H(TextRightOf(sheet, c))).Append("</td></tr>");
                }
                sb.Append("</table>");
            }

            // results and speed
            var results = named.Where(c => c.Name.StartsWith("Result", StringComparison.OrdinalIgnoreCase) || c.Name.StartsWith("Speed", StringComparison.OrdinalIgnoreCase) || c.Name.StartsWith("Model", StringComparison.OrdinalIgnoreCase)).OrderBy(c => c.Row).ToList();
            if (results.Count > 0)
            {
                sb.Append(h2("Results and speed reported by the job")).Append("<p>These cells are named, so a PLC, HMI or report can read them by name. Values are from the image loaded when the job was saved.</p>");
                sb.Append("<table><tr><th>Meaning</th><th>Name</th><th>Cell</th><th>Value</th></tr>");
                foreach (var c in results)
                    sb.Append("<tr><td>").Append(H(TextLeftOf(sheet, c))).Append("</td><td><code>").Append(H(c.Name)).Append("</code></td><td>").Append(c.Address).Append("</td><td class=\"num\">").Append(H(c.ResultSummary(24))).Append("</td></tr>");
                sb.Append("</table>");
            }

            // Cognex functions used
            var uses = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in cells)
                foreach (var f in c.Functions())
                {
                    List<string> l;
                    if (!uses.TryGetValue(f, out l)) uses[f] = l = new List<string>();
                    l.Add(c.Address);
                }
            sb.Append(h2("Cognex In-Sight functions used")).Append("<p>Every tool in the job is a standard In-Sight spreadsheet function (no scripts or custom code).</p>");
            sb.Append("<table><tr><th>Function</th><th>Cells</th><th>What it does (In-Sight help)</th></tr>");
            foreach (var kv in uses.OrderByDescending(k => IsVisionTool(k.Key)).ThenBy(k => k.Key))
            {
                var first = sheet.Get(kv.Value[0]);
                var label = first == null ? "" : TextLeftOf(sheet, first);
                sb.Append("<tr><td><code>").Append(H(kv.Key)).Append("</code></td><td>").Append(kv.Value.Count == 1 ? kv.Value[0] : kv.Value.Count + " cells (" + kv.Value[0] + " ...)").Append("</td><td>")
                  .Append(H(functionSummary == null ? "" : functionSummary(kv.Key))).Append(label.Length > 0 && kv.Value.Count <= 4 ? "<br><span style=\"color:var(--muted)\">In this job: " + H(label) + "</span>" : "").Append("</td></tr>");
            }
            sb.Append("</table>");

            // screenshots
            var shots = (runs ?? new List<ImageRun>()).Where(r => r.ScreenshotPath != null && File.Exists(r.ScreenshotPath)).ToList();
            if (shots.Count > 0)
            {
                sb.Append(h2("What the job shows in Vision Suite"));
                foreach (var r in shots)
                {
                    var bytes = File.ReadAllBytes(r.ScreenshotPath);
                    var mime = r.ScreenshotPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg";
                    sb.Append("<figure><img alt=\"").Append(H(r.Name)).Append("\" src=\"data:").Append(mime).Append(";base64,").Append(Convert.ToBase64String(bytes)).Append("\"><figcaption>")
                      .Append(H(r.Name)).Append("</figcaption></figure>");
                }
                if (!string.IsNullOrEmpty(legend)) sb.Append("<p>").Append(H(legend)).Append("</p>");
            }

            // maintenance
            sb.Append(h2("Looking after the job")).Append(Prose(maintenance));
            sb.Append("<div class=\"note\">The job file was saved and signed by In-Sight Vision Suite. Edit it only in Vision Suite: a .jobx changed by any other tool no longer opens.</div>");

            // files
            sb.Append("<h3>Files</h3><ul><li>Job: <code>").Append(H(displayPath)).Append("</code></li>");
            if (designPath != null) sb.Append("<li>Design (source of every cell): <code>").Append(H(designPath)).Append("</code></li>");
            sb.Append("<li>This report, the sheet picture, screenshots and a .zip of everything: <code>Claude-Docs\\").Append(H(Path.GetFileNameWithoutExtension(jobPath))).Append("</code> next to the job</li>");
            sb.Append("<li>Per-image result copies: <code>Claude-Runs</code> next to the job</li><li>Backups made before each build: <code>Claude-Backups</code> next to the job</li></ul>");
            sb.Append("<footer>Generated by the In-Sight Vision Suite connector for Claude on ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))
              .Append(". ").Append(cells.Count).Append(" cells.</footer></main></body></html>");

            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            return outPath;
        }

        static string Num(string v)
        {
            double d;
            if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return v;
            return Math.Abs(d - Math.Round(d)) < 1e-9 ? d.ToString("0", CultureInfo.InvariantCulture) : d.ToString("0.##", CultureInfo.InvariantCulture);
        }

        static string Ms(string v)
        {
            double d;
            return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d.ToString("0", CultureInfo.InvariantCulture) + " ms" : v;
        }

        static bool IsVisionTool(string f)
        {
            return Regex.IsMatch(f, "^(Train|Find|Extract|Annulus|Plot|Hist|Get|Set)", RegexOptions.IgnoreCase);
        }
    }
}
