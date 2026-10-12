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
            Func<string, string> h2 = t => "<h2><span class=\"section-no\">" + (++section).ToString("00") + "</span>" + H(t) + "</h2>";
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
            sb.Append(Presentation.Styles());
            sb.Append("</style></head><body>");
            sb.Append("<div class=\"report-brand\">").Append(Presentation.Logo()).Append("<span class=\"eyebrow\">In-Sight Vision Suite MCP</span></div>");
            sb.Append("<header class=\"report-cover\"><div class=\"cover-inner\"><div class=\"cover-heading\"><div><div class=\"eyebrow\">Inspection report</div><h1>").Append(H(title)).Append("</h1></div>").Append(Presentation.Mark()).Append("</div>");
            sb.Append("<div class=\"meta\"><span><b>Job</b> ").Append(H(Path.GetFileName(jobPath))).Append("</span><span><b>Saved</b> ")
              .Append(H(File.GetLastWriteTime(jobPath).ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture))).Append("</span><span><b>Signature</b> ")
              .Append(a.HasSignature ? "Present" : "Not present").Append("</span>");
            var iw = acq == null ? null : Json.AsString(acq["imageWidth"] ?? acq["width"]);
            if (!string.IsNullOrEmpty(iw)) sb.Append("<span><b>Image width</b> ").Append(H(iw)).Append(" px</span>");
            sb.Append("</div></div></header><main>");

            // high-level breakdown
            sb.Append(h2("Inspection summary"));
            if (runs != null && runs.Count > 0)
            {
                var passed = runs.Count(r => ResultState(r) == "pass");
                var failed = runs.Count(r => ResultState(r) == "fail");
                var unknown = runs.Count - passed - failed;
                sb.Append("<div class=\"cards\"><div class=\"card\"><b>").Append(runs.Count).Append("</b><span>Test images</span></div>")
                  .Append("<div class=\"card\"><b class=\"pass\">").Append(passed).Append("</b><span>Passed</span></div>")
                  .Append("<div class=\"card\"><b class=\"fail\">").Append(failed).Append("</b><span>Failed</span></div>")
                  .Append("<div class=\"card\"><b class=\"unknown\">").Append(unknown).Append("</b><span>Not reported</span></div></div>");
                sb.Append("<p class=\"hint\">Recorded test-image outcomes.</p>");
            }
            else sb.Append("<div class=\"note\">No test runs recorded. Run the test images to add results and inspection times.</div>");
            sb.Append("<div class=\"summary-text\">").Append(Prose(summary)).Append("</div>");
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
                sb.Append("<h3>Image results</h3><table><tr><th>Image</th>").Append(hasPass ? "<th>Result</th>" : "");
                foreach (var k in keys) sb.Append("<th>").Append(H(label(k))).Append("</th>");
                sb.Append("<th>Total time</th></tr>");
                foreach (var r in runs)
                {
                    sb.Append("<tr><td>").Append(H(r.Name)).Append("</td>");
                    if (hasPass) sb.Append("<td><span class=\"result-chip ").Append(ResultState(r)).Append("\">").Append(ResultState(r) == "pass" ? "Pass" : ResultState(r) == "fail" ? "Fail" : "Not reported").Append("</span></td>");
                    foreach (var k in keys) sb.Append("<td class=\"num\">").Append(H(Num(v(r, k)))).Append("</td>");
                    sb.Append("<td class=\"num\">").Append(H(Ms(v(r, "Speed_TotalMs")))).Append("</td></tr>");
                }
                sb.Append("</table>");
                var times = runs.Select(r => Json.AsDouble(v(r, "Speed_TotalMs"), double.NaN)).Where(t => !double.IsNaN(t) && !double.IsInfinity(t) && t >= 0).ToList();
                if (times.Count > 0)
                {
                    sb.Append("<div class=\"cards\"><div class=\"card\"><b>").Append(times.Max().ToString("0", CultureInfo.InvariantCulture)).Append(" ms</b><span>Slowest inspection time</span></div>")
                      .Append("<div class=\"card\"><b>").Append(times.Average().ToString("0", CultureInfo.InvariantCulture)).Append(" ms</b><span>Average across ").Append(times.Count).Append(times.Count == 1 ? " test image</span></div>" : " test images</span></div>");
                    var limit = runs.Select(r => Json.AsDouble(v(r, "Speed_LimitMs"), double.NaN)).FirstOrDefault(t => !double.IsNaN(t));
                    if (limit > 0) sb.Append("<div class=\"card\"><b>").Append(limit.ToString("0", CultureInfo.InvariantCulture)).Append(" ms</b><span>Time limit in job</span></div>");
                    sb.Append("</div>");
                    // where the time goes: every other Speed_*Ms value, averaged
                    var parts = runs.SelectMany(r => r.Results.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                        .Where(k => k.StartsWith("Speed_", StringComparison.OrdinalIgnoreCase) && k.EndsWith("Ms", StringComparison.OrdinalIgnoreCase) &&
                                    !k.Equals("Speed_TotalMs", StringComparison.OrdinalIgnoreCase) && !k.Equals("Speed_LimitMs", StringComparison.OrdinalIgnoreCase) &&
                                    k.IndexOf("DoneAt", StringComparison.OrdinalIgnoreCase) < 0)
                        .OrderBy(k => order.ContainsKey(k) ? order[k] : int.MaxValue).ToList();
                    if (parts.Count > 0)
                    {
                        sb.Append("<details class=\"report-details\"><summary>Timing breakdown</summary><p>Average recorded time per step.</p><table><tr><th>Step</th><th>Time</th><th>Share of the total</th></tr>");
                        var total = times.Average();
                        foreach (var k in parts)
                        {
                            var vals = runs.Select(r => Json.AsDouble(v(r, k), double.NaN)).Where(t => !double.IsNaN(t) && !double.IsInfinity(t) && t >= 0).ToList();
                            if (vals.Count == 0) continue;
                            var avg = vals.Average();
                            sb.Append("<tr><td>").Append(H(label(k))).Append("</td><td class=\"num\">").Append(avg.ToString("0.0", CultureInfo.InvariantCulture)).Append(" ms</td><td class=\"num\">")
                              .Append(total > 0 ? (100 * avg / total).ToString("0", CultureInfo.InvariantCulture) + " %" : "").Append("</td></tr>");
                        }
                        sb.Append("</table></details>");
                    }
                }
            }

            // walkthrough: one entry per coloured section bar, described from what is under it
            sb.Append("<details class=\"report-details\"><summary>How the job works</summary><p>Spreadsheet sections, in execution order.</p><ol class=\"walk\">");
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
                    sb.Append("<div class=\"what\">").Append(controls.Count).Append(controls.Count == 1 ? " setting in the yellow boxes." : " settings in the yellow boxes.").Append(" See <i>Settings</i>.</div><ul class=\"detail-list\">");
                    foreach (var control in controls.Take(8)) sb.Append("<li>").Append(H(TextLeftOf(sheet, control))).Append("</li>");
                    if (controls.Count > 8) sb.Append("<li>Additional settings are listed in Settings.</li>");
                    sb.Append("</ul>");
                }
                else if (namedHere.Count > 0 && block.All(c => c.IsText || c.Name.Length > 0 || c.Col >= 11))
                {
                    sb.Append("<div class=\"what\">See <i>Named outputs</i> for these values.</div><ul class=\"detail-list\">");
                    foreach (var output in namedHere.Take(10)) sb.Append("<li>").Append(H(TextLeftOf(sheet, output).Length > 0 ? TextLeftOf(sheet, output) : output.Name)).Append("</li>");
                    sb.Append("</ul>");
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
                            if (funcs.Count > 0) sb.Append("<br><code>").Append(H(string.Join("</code>, <code>", funcs.ToArray())).Replace("&lt;/code&gt;, &lt;code&gt;", "</code>, <code>")).Append("</code>");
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

            sb.Append("</details>");

            // settings
            var settings = named.Where(c => c.Name.StartsWith("Setting", StringComparison.OrdinalIgnoreCase)).OrderBy(c => c.Row).ToList();
            if (settings.Count > 0)
            {
                sb.Append("<details class=\"report-details\"><summary>Settings</summary><table><tr><th>Setting</th><th>Cell</th><th>Value</th><th>Allowed</th><th>Unit</th></tr>");
                foreach (var c in settings)
                {
                    var st = c.State as JsonObject;
                    sb.Append("<tr><td>").Append(H(TextLeftOf(sheet, c))).Append("<br><code>").Append(H(c.Name)).Append("</code></td><td>").Append(c.Address).Append("</td><td class=\"num\">")
                      .Append(H(st != null && st.Has("value") ? Json.AsString(st["value"]) : c.ResultSummary(20))).Append("</td><td>")
                      .Append(H(st != null && st.Has("min") ? Json.AsString(st["min"]) + " to " + Json.AsString(st["max"]) : "")).Append("</td><td>").Append(H(TextRightOf(sheet, c))).Append("</td></tr>");
                }
                sb.Append("</table></details>");
            }

            // results and speed
            var results = named.Where(c => c.Name.StartsWith("Result", StringComparison.OrdinalIgnoreCase) || c.Name.StartsWith("Speed", StringComparison.OrdinalIgnoreCase) || c.Name.StartsWith("Model", StringComparison.OrdinalIgnoreCase)).OrderBy(c => c.Row).ToList();
            if (results.Count > 0)
            {
                sb.Append("<details class=\"report-details\"><summary>Named outputs</summary><p>Saved-image values for PLC and HMI integration. These are not live readings.</p>");
                sb.Append("<table><tr><th>Meaning</th><th>Name</th><th>Cell</th><th>Value</th></tr>");
                foreach (var c in results)
                    sb.Append("<tr><td>").Append(H(TextLeftOf(sheet, c))).Append("</td><td><code>").Append(H(c.Name)).Append("</code></td><td>").Append(c.Address).Append("</td><td class=\"num\">").Append(H(c.ResultSummary(24))).Append("</td></tr>");
                sb.Append("</table></details>");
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
            sb.Append("<details class=\"report-details\"><summary>Function reference</summary><p>Cognex In-Sight functions found in this job.</p>");
            sb.Append("<table><tr><th>Function</th><th>Cells</th><th>What it does (In-Sight help)</th></tr>");
            foreach (var kv in uses.OrderByDescending(k => IsVisionTool(k.Key)).ThenBy(k => k.Key))
            {
                var first = sheet.Get(kv.Value[0]);
                var label = first == null ? "" : TextLeftOf(sheet, first);
                sb.Append("<tr><td><code>").Append(H(kv.Key)).Append("</code></td><td>").Append(kv.Value.Count == 1 ? kv.Value[0] : kv.Value.Count + " cells (" + kv.Value[0] + " ...)").Append("</td><td>")
                  .Append(H(functionSummary == null ? "" : functionSummary(kv.Key))).Append(label.Length > 0 && kv.Value.Count <= 4 ? "<br><span style=\"color:var(--muted)\">In this job: " + H(label) + "</span>" : "").Append("</td></tr>");
            }
            sb.Append("</table></details>");

            // screenshots
            var shots = (runs ?? new List<ImageRun>()).Where(r => r.ScreenshotPath != null && File.Exists(r.ScreenshotPath)).ToList();
            if (shots.Count > 0)
            {
                sb.Append(h2("Inspection evidence"));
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
            sb.Append(h2("Maintenance")).Append(Prose(maintenance));
            sb.Append("<div class=\"note\">Edit .jobx files in Vision Suite. Re-run test images after changing settings, lighting, or camera position.</div>");

            // files
            sb.Append("<details class=\"report-details\"><summary>Package files</summary><ul><li>Job: <code>").Append(H(displayPath)).Append("</code></li>");
            if (designPath != null) sb.Append("<li>Design (source of every cell): <code>").Append(H(designPath)).Append("</code></li>");
            sb.Append("<li>This report, the sheet picture, screenshots and a .zip of everything: <code>Claude-Docs\\").Append(H(Path.GetFileNameWithoutExtension(jobPath))).Append("</code> next to the job</li>");
            sb.Append("<li>Per-image result copies: <code>Claude-Runs</code> next to the job</li><li>Backups made before each build: <code>Claude-Backups</code> next to the job</li></ul></details>");
            sb.Append("<footer>").Append(Presentation.Logo()).Append("<div><p>In-Sight Vision Suite MCP</p><p>Generated ")
              .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture)).Append("</p><p>Contains ").Append(cells.Count)
              .Append(" cells.</p><p>Cognex and In-Sight are trademarks of Cognex Corporation.</p></div></footer></main>");
            // Expand disclosures for PDF/print, then restore the reader's view.
            sb.Append("<script>(function(){var closed=[];addEventListener('beforeprint',function(){closed=Array.from(document.querySelectorAll('details:not([open])'));closed.forEach(function(d){d.open=true;});});addEventListener('afterprint',function(){closed.forEach(function(d){d.open=false;});});})();</script></body></html>");

            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            // Keep wide technical tables scrollable inside narrow chat cards. Headers repeat on printed pages.
            var html = Regex.Replace(sb.ToString(), "<table><tr>(.*?)</tr>", "<div class=\"table-scroll\" role=\"region\" aria-label=\"Report data table\" tabindex=\"0\"><table><thead><tr>$1</tr></thead><tbody>", RegexOptions.Singleline)
                .Replace("</table>", "</tbody></table></div>");
            File.WriteAllText(outPath, html, new UTF8Encoding(false));
            return outPath;
        }

        // Display semantics only: absent or non-binary results are not failed inspections.
        static string ResultState(ImageRun run)
        {
            string value;
            if (!run.Results.TryGetValue("Result_Pass", out value)) return "unknown";
            return value == "1" ? "pass" : value == "0" ? "fail" : "unknown";
        }

        static string Num(string v)
        {
            if (string.IsNullOrWhiteSpace(v)) return "Not reported";
            double d;
            if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return v;
            return Math.Abs(d - Math.Round(d)) < 1e-9 ? d.ToString("0", CultureInfo.InvariantCulture) : d.ToString("0.##", CultureInfo.InvariantCulture);
        }

        static string Ms(string v)
        {
            if (string.IsNullOrWhiteSpace(v)) return "Not reported";
            double d;
            return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d.ToString("0", CultureInfo.InvariantCulture) + " ms" : v;
        }

        static bool IsVisionTool(string f)
        {
            return Regex.IsMatch(f, "^(Train|Find|Extract|Annulus|Plot|Hist|Get|Set)", RegexOptions.IgnoreCase);
        }
    }
}

