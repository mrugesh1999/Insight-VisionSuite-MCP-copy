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
    /// Writes the job and application report: a self-contained HTML document in the Cognex deck style (16:9 pages,
    /// printed to PDF next to it) that an application engineer can hand to a customer as a feasibility or demo
    /// summary. Cover, assessment and findings, system and requirements, camera / optics / lighting, results per
    /// image set (training and held-back test images), inspection evidence, how the job works, appendix (settings,
    /// named outputs, functions) and maintenance. Everything comes from the saved (signed) job, its recorded test runs,
    /// the reference data for the camera and the text Claude supplies (the design's "application" block).
    /// </summary>
    public static class JobDocument
    {
        public sealed class ImageRun
        {
            public string Name;
            public Dictionary<string, string> Results = new Dictionary<string, string>();
            public string ScreenshotPath;
            public string Set;   // "train" (developed on) or "test" (held back), when the job has image sets
        }

        /// <summary>What the report shows about the camera (from the reference data).</summary>
        public sealed class ReportCamera
        {
            public string Model, Family;
            public int Width, Height;
            public double PixelUm, SensorW, SensorH;
            public bool Color;
        }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string H(string s) { return WebUtility.HtmlEncode(s ?? ""); }

        /// <summary>Paragraphs separated by blank lines; lines starting with "- " become bullet lists.</summary>
        static string Prose(string text, string pClass = null)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            var sb = new StringBuilder();
            foreach (var block in Regex.Split(text.Trim(), @"\r?\n\s*\r?\n"))
            {
                var lines = block.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
                if (lines.All(l => l.TrimStart().StartsWith("- ")))
                    sb.Append("<ul>").Append(string.Concat(lines.Select(l => "<li>" + H(l.TrimStart().Substring(2)) + "</li>"))).Append("</ul>");
                else sb.Append(pClass == null ? "<p>" : "<p class=\"" + pClass + "\">").Append(H(string.Join(" ", lines))).Append("</p>");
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
                   (c.Style.Contains("background-color:rgba(255,204,0") || c.Style.Contains("background-color: rgba(255,204,0") ||
                    c.Style.Contains("background-color:rgba(255,242,0") || c.Style.Contains("background-color: rgba(255,242,0"));
        }

        public static string Write(string jobPath, string displayPath, string outPath, string title, string summary, string maintenance,
            IList<ImageRun> runs, Func<string, string> functionSummary, string designPath, string sheetPng, string legend)
        {
            return Write(jobPath, displayPath, outPath, title, summary, maintenance, runs, functionSummary, designPath, sheetPng, legend, null, null);
        }

        public static string Write(string jobPath, string displayPath, string outPath, string title, string summary, string maintenance,
            IList<ImageRun> runs, Func<string, string> functionSummary, string designPath, string sheetPng, string legend, JsonObject app, ReportCamera camera)
        {
            app = app ?? new JsonObject();
            runs = runs ?? new List<ImageRun>();
            var a = JobArchive.Load(jobPath);
            Sheet sheet;
            if (!a.Sheets.TryGetValue("Inspection", out sheet)) sheet = a.Sheets.Values.First();
            var cells = sheet.Cells.ToList();
            var named = cells.Where(c => c.Name.Length > 0).ToList();
            var jobName = Path.GetFileNameWithoutExtension(jobPath);
            var appTitle = app.Str("title") ?? title;
            var bandName = appTitle.ToUpperInvariant();
            Func<ImageRun, string, string> val = (r, k) => { string x; return r.Results.TryGetValue(k, out x) ? x : ""; };
            var times = runs.Select(r => Json.AsDouble(val(r, "Speed_TotalMs"), double.NaN)).Where(t => !double.IsNaN(t) && !double.IsInfinity(t) && t >= 0).ToList();
            int passed = runs.Count(r => ResultState(r) == "pass"), failed = runs.Count(r => ResultState(r) == "fail");
            // one number per image, in the order the results table lists them, used on every page that shows the image
            var listed = runs.GroupBy(r => r.Set ?? "").OrderBy(g => g.Key == "train" ? 0 : g.Key == "test" ? 1 : 2).SelectMany(g => g).ToList();
            var number = new Dictionary<ImageRun, int>();
            for (int k = 0; k < listed.Count; k++) number[listed[k]] = k + 1;
            var wordmark = Presentation.Wordmark("wm");

            var sb = new StringBuilder();
            sb.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
            sb.Append("<title>").Append(H(appTitle)).Append("</title><style>").Append(Presentation.Styles()).Append("</style></head><body class=\"deck\">");
            Func<string, string> band = label => "<div class=\"band\"><span>" + H(label) + "</span>" + wordmark + "</div>";
            Func<string, string, string> head = (h, extra) => "<div class=\"title\"><div><h2>" + H(h) + "</h2><div class=\"rule\"></div></div>" + (extra ?? "") + "</div>";

            // ---------------- cover
            var assessment = (app.Str("assessment") ?? "").ToLowerInvariant();
            sb.Append("<section class=\"slide cover\">");
            sb.Append("<div class=\"eyebrow\">").Append(H(app.Str("eyebrow") ?? ("Cognex application engineering · " + (assessment.Length > 0 ? "feasibility assessment" : "job report")))).Append("</div>");
            sb.Append("<h1>").Append(H(appTitle)).Append("</h1>");
            sb.Append("<div class=\"sub\">").Append(H(app.Str("subtitle") ?? jobName)).Append("</div>");
            var lead = app.Str("goal_short") ?? app.Str("lead") ?? FirstSentence(summary);
            if (!string.IsNullOrEmpty(lead)) sb.Append("<p class=\"lead\">").Append(H(lead)).Append("</p>");
            if (!string.IsNullOrEmpty(app.Str("prepared_for"))) sb.Append("<p class=\"lead\">Prepared for ").Append(H(app.Str("prepared_for"))).Append("</p>");
            sb.Append("<div class=\"facts\">");
            Action<string, string, bool> fact = (k, x, yellow) => { if (!string.IsNullOrEmpty(x)) sb.Append("<div><span class=\"eyebrow\">").Append(H(k)).Append("</span><b").Append(yellow ? " class=\"y\"" : "").Append(">").Append(H(x)).Append("</b></div>"); };
            fact("Vision system", camera != null ? "In-Sight " + Regex.Replace(camera.Model ?? "", "^IS", "") : null, false);
            fact("Images tested", runs.Count > 0 ? runs.Count.ToString(Inv) : null, false);
            fact("Result", runs.Count > 0 && passed + failed > 0 ? passed + " OK / " + failed + " NG" : null, false);
            fact("Inspection time", times.Count > 0 ? times.Average().ToString("0", Inv) + " ms avg" : null, true);
            sb.Append("</div>");
            sb.Append("<p class=\"byline\">").Append(H(app.Str("prepared_by") != null ? app.Str("prepared_by") + "  |  " : "")).Append(H(DateTime.Now.ToString("MMMM d, yyyy", Inv))).Append("</p>");
            sb.Append("<span class=\"conf\">").Append(H(app.Str("footer") ?? ("Job " + Path.GetFileName(jobPath)))).Append("</span>");
            sb.Append(Presentation.Wordmark("brand")).Append("<div class=\"strip\"></div></section>");

            // ---------------- assessment
            string verdict = null;
            if (assessment.Length > 0)
            {
                var cls = assessment.StartsWith("not") ? "no" : assessment.Contains("condition") ? "conditional" : assessment.Contains("progress") ? "progress" : "";
                var text = assessment.StartsWith("not") ? "Not feasible" : assessment.Contains("condition") ? "Feasible with conditions" : assessment.Contains("progress") ? "In progress" : "Feasible";
                verdict = "<span class=\"verdict " + cls + "\">" + text + "</span>";
            }
            sb.Append("<section class=\"slide\">").Append(head("Assessment", verdict));
            sb.Append("<div class=\"lead-text\">").Append(Prose(app.Str("summary") ?? summary)).Append("</div>");
            var findings = (app.Arr("findings") ?? new List<object>()).OfType<JsonObject>().Take(4).ToList();
            if (findings.Count == 0) findings = AutoFindings(runs, times, passed, failed, cells, a.HasSignature);
            if (findings.Count > 0)
            {
                sb.Append("<div class=\"findings\">");
                int n = 0;
                foreach (var f in findings)
                    sb.Append("<div class=\"finding\"><span class=\"eyebrow\">Finding ").Append((++n).ToString("00", Inv)).Append("</span><h3>").Append(H(f.Str("title"))).Append("</h3><div class=\"rule\"></div>")
                      .Append(Prose(f.Str("text"))).Append("</div>");
                sb.Append("</div>");
            }
            sb.Append(band(bandName + " · assessment")).Append("</section>");

            // ---------------- system overview and requirements
            var groups = RequirementGroups(app);
            var proposed = app.Obj("proposed_system");
            if (!string.IsNullOrEmpty(app.Str("goal")) || groups.Count > 0 || proposed != null)
            {
                sb.Append("<section class=\"slide alt\">").Append(head("System overview and requirements", null));
                if (!string.IsNullOrEmpty(app.Str("goal"))) sb.Append("<p class=\"lead-text\"><b>Goal:</b> ").Append(H(app.Str("goal"))).Append("</p>");
                if (groups.Count > 0)
                {
                    sb.Append("<div class=\"twocol\">");
                    foreach (var g in groups)
                    {
                        sb.Append("<div><div class=\"eyebrow\" style=\"margin-bottom:8px\">").Append(H(g.Key)).Append("</div><table class=\"kv\">");
                        foreach (var row in g.Value) sb.Append("<tr><td>").Append(H(row[0])).Append("</td><td>").Append(H(row[1])).Append("</td></tr>");
                        sb.Append("</table></div>");
                    }
                    sb.Append("</div>");
                }
                var ps = proposed == null ? null : proposed.Str("summary") ?? ProposedLine(proposed, camera);
                if (!string.IsNullOrEmpty(ps)) sb.Append("<div class=\"callout\"><b>Proposed system:</b> ").Append(H(ps)).Append("</div>");
                sb.Append(band("System overview · requirements")).Append("</section>");
            }

            // ---------------- camera, optics and lighting
            if (camera != null || proposed != null)
            {
                sb.Append("<section class=\"slide\">").Append(head("Camera, optics and lighting", null)).Append("<div class=\"twocol\"><div><table class=\"kv\">");
                Action<string, string> kv = (k, x) => { if (!string.IsNullOrEmpty(x)) sb.Append("<tr><td>").Append(H(k)).Append("</td><td>").Append(H(x)).Append("</td></tr>"); };
                var p = proposed ?? new JsonObject();
                kv("Vision system", camera != null ? camera.Model + (camera.Family != null ? " (" + camera.Family + ")" : "") : p.Str("camera"));
                if (camera != null && camera.Width > 0)
                {
                    kv("Sensor", camera.Width + " x " + camera.Height + " px, " + (camera.Color ? "colour" : "mono") +
                       (camera.PixelUm > 0 ? ", " + camera.PixelUm.ToString("0.##", Inv) + " um pixels" : ""));
                }
                kv("Lens", p.Str("lens"));
                double wd = p.Num("working_distance_mm"), focal = p.Num("focal_mm");
                if (focal <= 0) { var m = Regex.Match(p.Str("lens") ?? "", @"(\d+(?:\.\d+)?)\s*mm", RegexOptions.IgnoreCase); if (m.Success) focal = double.Parse(m.Groups[1].Value, Inv); }
                var fovArr = p.Arr("fov_mm");
                double fovW = fovArr != null && fovArr.Count > 0 ? Json.AsDouble(fovArr[0]) : 0, fovH = fovArr != null && fovArr.Count > 1 ? Json.AsDouble(fovArr[1]) : 0;
                if (fovW <= 0 && camera != null && camera.PixelUm > 0 && wd > focal && focal > 0)
                {
                    var sw = camera.SensorW > 0 ? camera.SensorW : camera.Width * camera.PixelUm / 1000;
                    fovW = sw * (wd - focal) / focal; fovH = fovW * camera.Height / Math.Max(1, camera.Width);
                }
                kv("Working distance", wd > 0 ? wd.ToString("0", Inv) + " mm" : p.Str("working_distance"));
                if (fovW > 0) kv("Field of view", fovW.ToString("0.#", Inv) + (fovH > 0 ? " x " + fovH.ToString("0.#", Inv) : "") + " mm");
                if (fovW > 0 && camera != null && camera.Width > 0) kv("Resolution", (fovW / camera.Width).ToString("0.000", Inv) + " mm per pixel (" + (camera.Width / fovW).ToString("0.#", Inv) + " px/mm)");
                kv("Lighting", p.Str("light"));
                kv("Filter", p.Str("filter"));
                kv("Mounting", p.Str("mounting"));
                kv("Trigger and I/O", p.Str("io"));
                kv("Communication", p.Str("communication"));
                sb.Append("</table></div><div style=\"display:flex;flex-direction:column;gap:14px\">");
                foreach (var k in new[] { "lighting_notes", "mounting_notes", "optics_notes" })
                    if (!string.IsNullOrEmpty(app.Str(k)))
                        sb.Append("<div class=\"finding\"><span class=\"eyebrow\">").Append(H(k.Replace("_notes", "").Replace("optics", "optics"))).Append("</span>").Append(Prose(app.Str(k))).Append("</div>");
                if (!string.IsNullOrEmpty(app.Str("limits"))) sb.Append("<div class=\"callout\"><b>Limits:</b> ").Append(H(app.Str("limits"))).Append("</div>");
                if (string.IsNullOrEmpty(app.Str("lighting_notes")) && string.IsNullOrEmpty(app.Str("mounting_notes")) && camera != null)
                    sb.Append("<p class=\"small\">Field of view and resolution follow from the sensor and lens (thin-lens estimate). Confirm the working distance on the machine.</p>");
                sb.Append("</div></div>").Append(band("Camera · optics · lighting")).Append("</section>");
            }

            // ---------------- results (the table per image runs over as many pages as it needs)
            if (runs.Count == 0)
                sb.Append("<section class=\"slide\">").Append(head("Results", null))
                  .Append("<div class=\"callout y\"><b>No test runs recorded.</b> Run the job on the training images while developing and once on the held-back test images to fill this page.</div>")
                  .Append(band("Results · " + appTitle)).Append("</section>");
            else
            {
                var bySet = runs.GroupBy(r => r.Set ?? "").ToList();
                var intro = new StringBuilder("<div class=\"metrics\">");
                foreach (var g in bySet.OrderBy(g => g.Key == "train" ? 0 : g.Key == "test" ? 1 : 2))
                {
                    var p2 = g.Count(r => ResultState(r) == "pass"); var f2 = g.Count(r => ResultState(r) == "fail");
                    intro.Append("<div class=\"metric\"><b>").Append(g.Count()).Append("</b><span>").Append(H(g.Key == "train" ? "Training images" : g.Key == "test" ? "Test images (held back)" : "Images tested"))
                         .Append(": ").Append(p2).Append(" OK, ").Append(f2).Append(" NG</span></div>");
                }
                if (times.Count > 0)
                {
                    intro.Append("<div class=\"metric\"><b>").Append(times.Average().ToString("0", Inv)).Append(" ms</b><span>Average inspection time</span></div>");
                    intro.Append("<div class=\"metric\"><b>").Append(times.Max().ToString("0", Inv)).Append(" ms</b><span>Slowest inspection time</span></div>");
                    var limit = runs.Select(r => Json.AsDouble(val(r, "Speed_LimitMs"), double.NaN)).FirstOrDefault(t => !double.IsNaN(t));
                    if (limit > 0) intro.Append("<div class=\"metric\"><b>").Append(limit.ToString("0", Inv)).Append(" ms</b><span>Time limit in the job</span></div>");
                }
                intro.Append("</div>");
                bool hasPass = runs.Any(r => r.Results.ContainsKey("Result_Pass"));
                var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in named) if (!order.ContainsKey(c.Name)) order[c.Name] = c.Row * 100 + c.Col;
                var keys = runs.SelectMany(r => r.Results.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                               .Where(k => k.StartsWith("Result_", StringComparison.OrdinalIgnoreCase) && !k.Equals("Result_Pass", StringComparison.OrdinalIgnoreCase))
                               .OrderBy(k => order.ContainsKey(k) ? order[k] : int.MaxValue).Take(6).ToList();
                Func<string, string> label = k => Label(sheet, named, k);
                var thead = new StringBuilder("<thead><tr><th>Image</th>").Append(hasPass ? "<th>Result</th>" : "");
                foreach (var k in keys) thead.Append("<th>").Append(H(label(k))).Append("</th>");
                thead.Append("<th>Total time</th></tr></thead>");
                var rows = new List<string>();
                foreach (var g in bySet.OrderBy(g => g.Key == "train" ? 0 : g.Key == "test" ? 1 : 2))
                {
                    if (bySet.Count > 1 || g.Key.Length > 0)
                        rows.Add("<tr class=\"group\"><td colspan=\"" + (keys.Count + (hasPass ? 3 : 2)) + "\">" +
                                 H(g.Key == "train" ? "Training set (the job was developed on these)" : g.Key == "test" ? "Test set (held back, never used for tuning)" : "Other images") + "</td></tr>");
                    foreach (var r in g)
                    {
                        var st = ResultState(r);
                        // the image itself next to its number and file name: a name like Frame_0016_... says nothing
                        var row = new StringBuilder("<tr><td><div class=\"imgcell\">").Append(Thumb(r.ScreenshotPath, 150, r.Name, "thumb"))
                            .Append("<div><b class=\"no\">#").Append(number[r]).Append("</b><span class=\"fname\">").Append(Breakable(r.Name)).Append("</span></div></div></td>");
                        if (hasPass) row.Append("<td><span class=\"chip ").Append(st == "pass" ? "ok" : st == "fail" ? "ng" : "na").Append("\">").Append(st == "pass" ? "OK" : st == "fail" ? "NG" : "Not reported").Append("</span></td>");
                        foreach (var k in keys) row.Append("<td class=\"num\">").Append(H(Num(val(r, k)))).Append("</td>");
                        rows.Add(row.Append("<td class=\"num\">").Append(H(Ms(val(r, "Speed_TotalMs")))).Append("</td></tr>").ToString());
                    }
                }
                // where the time goes, under the last rows (or on a page of its own when they fill it)
                var after = new StringBuilder();
                var parts = runs.SelectMany(r => r.Results.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Where(k => k.StartsWith("Speed_", StringComparison.OrdinalIgnoreCase) && k.EndsWith("Ms", StringComparison.OrdinalIgnoreCase) &&
                                !k.Equals("Speed_TotalMs", StringComparison.OrdinalIgnoreCase) && !k.Equals("Speed_LimitMs", StringComparison.OrdinalIgnoreCase) &&
                                k.IndexOf("DoneAt", StringComparison.OrdinalIgnoreCase) < 0)
                    .OrderBy(k => order.ContainsKey(k) ? order[k] : int.MaxValue).ToList();
                if (parts.Count > 0 && times.Count > 0)
                {
                    var total = times.Average();
                    after.Append("<div class=\"table-scroll\" role=\"region\" aria-label=\"Timing per step\" tabindex=\"0\"><table class=\"data\"><thead><tr><th>Where the time goes</th><th>Average</th><th>Share</th></tr></thead><tbody>");
                    foreach (var k in parts)
                    {
                        var vals = runs.Select(r => Json.AsDouble(val(r, k), double.NaN)).Where(t => !double.IsNaN(t) && !double.IsInfinity(t) && t >= 0).ToList();
                        if (vals.Count == 0) continue;
                        var avg = vals.Average();
                        after.Append("<tr><td>").Append(H(label(k))).Append("</td><td class=\"num\">").Append(avg.ToString("0.0", Inv)).Append(" ms</td><td class=\"num\">")
                             .Append(total > 0 ? (100 * avg / total).ToString("0", Inv) + " %" : "").Append("</td></tr>");
                    }
                    after.Append("</tbody></table></div>");
                }
                after.Append("<p class=\"small\">OK and NG are the job's own Result_Pass values on each recorded image. A run on test images is evidence for this image set, not a production qualification.</p>");
                sb.Append(PagedTable(head, band, "", "Results", intro.ToString(), thead.ToString(), rows, 6, 10, "Results · " + appTitle, after.ToString(), 6, "Results per image"));

                // every image the job ran on, side by side: the variation in the sample set at a glance
                var all = listed.Where(r => r.ScreenshotPath != null && File.Exists(r.ScreenshotPath)).ToList();
                for (int pg = 0; pg * 8 < all.Count; pg++)
                {
                    sb.Append("<section class=\"slide\">").Append(head(pg == 0 ? "All test images" : "All test images (continued)", null));
                    if (pg == 0)
                        sb.Append("<p>Every image the job was run on, as Vision Suite showed it with the job's graphics, numbered as in the results table (")
                          .Append(all.Count).Append(" image(s): ").Append(all.Count(r => ResultState(r) == "pass")).Append(" OK, ").Append(all.Count(r => ResultState(r) == "fail")).Append(" NG).</p>");
                    sb.Append("<div class=\"gallery\">");
                    foreach (var r in all.Skip(pg * 8).Take(8))
                    {
                        var st = ResultState(r);
                        sb.Append("<figure>").Append(Thumb(r.ScreenshotPath, 760, r.Name, "")).Append("<figcaption><b class=\"no\">#").Append(number[r]).Append("</b>")
                          .Append("<span class=\"chip ").Append(st == "pass" ? "ok" : st == "fail" ? "ng" : "na").Append("\">").Append(st == "pass" ? "OK" : st == "fail" ? "NG" : "?").Append("</span>")
                          .Append("<span class=\"fname\">").Append(H(r.Name)).Append("</span></figcaption></figure>");
                    }
                    sb.Append("</div>").Append(band("Results · all test images")).Append("</section>");
                }
            }

            // ---------------- how the job measures: images with the job's regions drawn on them (application.figures)
            // grouped by section: "How the job measures" (no section) first, then each named section (for example the
            // previous working distance, for comparison)
            var figures = new List<KeyValuePair<string, string>>();
            foreach (var f in (app.Arr("figures") ?? new List<object>()).OfType<JsonObject>())
            {
                var img = Figure(f);
                if (img == null) continue;
                figures.Add(new KeyValuePair<string, string>(f.Str("section"), "<figure>" + img + "<figcaption><b>" + H(f.Str("title") ?? "") + "</b>" +
                            (string.IsNullOrEmpty(f.Str("caption")) ? "" : "<span>" + H(f.Str("caption")) + "</span>") + "</figcaption></figure>"));
            }
            foreach (var group in figures.GroupBy(g => g.Key))
            {
                var items = group.Select(g => g.Value).ToList();
                var sectionTitle = group.Key ?? "How the job measures";
                for (int pg = 0; pg * 2 < items.Count; pg++)
                    sb.Append("<section class=\"slide\">").Append(head(pg == 0 ? sectionTitle : sectionTitle + " (continued)", null))
                      .Append("<div class=\"figures\">").Append(string.Concat(items.Skip(pg * 2).Take(2))).Append("</div>")
                      .Append(band("Results · " + sectionTitle.ToLowerInvariant())).Append("</section>");
            }

            // ---------------- evidence, large enough to examine (two per page): up to 6 failures and a spread of passes,
            // 10 at most (every image is in the "All test images" pages)
            var shots = runs.Where(r => r.ScreenshotPath != null && File.Exists(r.ScreenshotPath)).ToList();
            if (shots.Count > 0)
            {
                var fails = shots.Where(r => ResultState(r) == "fail").ToList();
                var oks = shots.Where(r => ResultState(r) != "fail").ToList();
                var pickFails = Spread(fails, Math.Max(6, 10 - oks.Count));
                var pickOks = Spread(oks, 10 - pickFails.Count);
                var ordered = pickFails.Concat(pickOks).OrderBy(r => number.ContainsKey(r) ? number[r] : 0).ToList();
                for (int pg = 0; pg * 2 < ordered.Count; pg++)
                {
                    sb.Append("<section class=\"slide dark\">").Append(head(pg == 0 ? "Inspection evidence" : "Inspection evidence (continued)", null));
                    if (pg == 0 && !string.IsNullOrEmpty(legend)) sb.Append("<p>").Append(H(legend)).Append("</p>");
                    sb.Append("<div class=\"evidence\">");
                    foreach (var r in ordered.Skip(pg * 2).Take(2))
                    {
                        var st = ResultState(r);
                        var mime = r.ScreenshotPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg";
                        sb.Append("<figure><img alt=\"").Append(H(r.Name)).Append("\" src=\"data:").Append(mime).Append(";base64,").Append(Convert.ToBase64String(File.ReadAllBytes(r.ScreenshotPath))).Append("\"><figcaption>")
                          .Append("<span class=\"chip ").Append(st == "pass" ? "ok" : st == "fail" ? "ng" : "na").Append("\">").Append(st == "pass" ? "OK" : st == "fail" ? "NG" : "?").Append("</span>")
                          .Append(r.Set != null ? "<span class=\"chip " + (r.Set == "train" ? "train" : "set") + "\">" + H(r.Set) + "</span>" : "")
                          .Append(number.ContainsKey(r) ? "<b class=\"no\">#" + number[r] + "</b>" : "")
                          .Append("<span>").Append(H(r.Name)).Append(Ms(val(r, "Speed_TotalMs")) != "Not reported" ? "  " + H(Ms(val(r, "Speed_TotalMs"))) : "").Append("</span></figcaption></figure>");
                    }
                    sb.Append("</div>").Append(band("Results · inspection evidence")).Append("</section>");
                }
            }

            // ---------------- how the job works
            sb.Append("<section class=\"slide alt\">").Append(head("How the job works", null));
            sb.Append("<p>Spreadsheet sections, in execution order. Every tool is a standard Cognex In-Sight function; Vision Suite saved and signed the job (signature ")
              .Append(a.HasSignature ? "present" : "not present").Append(").</p>");
            sb.Append(Walkthrough(sheet, cells));
            sb.Append(band("How it works · " + jobName)).Append("</section>");
            // the spreadsheet picture gets a page of its own: under the walkthrough it never fits
            if (sheetPng != null && File.Exists(sheetPng))
                sb.Append("<section class=\"slide alt\">").Append(head("How the job works: the spreadsheet", null))
                  .Append("<img class=\"sheetpic\" alt=\"Spreadsheet layout\" src=\"data:image/png;base64,").Append(Convert.ToBase64String(File.ReadAllBytes(sheetPng))).Append("\">")
                  .Append("<p class=\"small\">The top of the spreadsheet as laid out in Vision Suite (formulas show the function they call).</p>")
                  .Append(band("How it works · " + jobName)).Append("</section>");

            // ---------------- appendix: settings, named outputs, functions
            // what an operator changes: the Setting_ controls and the regions they drag; a build switch (…OnBuild) is the
            // connector's own and stays out
            var settings = named.Where(c => (c.Name.StartsWith("Setting", StringComparison.OrdinalIgnoreCase) && !c.Name.EndsWith("OnBuild", StringComparison.OrdinalIgnoreCase)) ||
                                            (c.Name.StartsWith("Region_", StringComparison.OrdinalIgnoreCase) && IsRegionControl(c)))
                                .OrderBy(c => c.Row).ThenBy(c => c.Col).ToList();
            var settingRows = new List<string>();
            foreach (var c in settings)
            {
                var st = c.State as JsonObject;
                var kind = Regex.Match(c.Expression, @"^\s*(\w+)\(").Groups[1].Value;
                var value = st != null && st.Has("value") ? Json.AsString(st["value"]) : IsRegionControl(c) ? "drag in Vision Suite" : c.ResultSummary(20);
                settingRows.Add("<tr><td>" + H(SettingLabel(sheet, c)) + "</td><td><code>" + H(c.Name) + "</code></td><td>" + c.Address + "</td><td class=\"num\">" +
                                H(value) + " " + H(Unit(sheet, c)) + "</td><td>" + H(st != null && st.Has("min") ? Json.AsString(st["min"]) + " to " + Json.AsString(st["max"]) : kind) + "</td></tr>");
            }
            var outputs = named.Where(c => c.Name.StartsWith("Result", StringComparison.OrdinalIgnoreCase) || c.Name.StartsWith("Speed", StringComparison.OrdinalIgnoreCase) || c.Name.StartsWith("Model", StringComparison.OrdinalIgnoreCase)).OrderBy(c => c.Row).ToList();
            var outputRows = outputs.Select(c => "<tr><td>" + H(TextLeftOf(sheet, c)) + "</td><td><code>" + H(c.Name) + "</code></td><td>" + c.Address + "</td><td class=\"num\">" + H(c.ResultSummary(24)) + "</td></tr>").ToList();
            const string settingHead = "<thead><tr><th>Setting</th><th>Name</th><th>Cell</th><th>Value</th><th>Allowed</th></tr></thead>";
            const string outputHead = "<thead><tr><th>Named output (PLC / HMI)</th><th>Name</th><th>Cell</th><th>Value on the saved image</th></tr></thead>";
            if (settingRows.Count + outputRows.Count <= 13)
            {
                sb.Append("<section class=\"slide\">").Append(head("Appendix: settings and outputs", null));
                if (settingRows.Count > 0) sb.Append(TableHtml("Settings", settingHead, settingRows));
                if (outputRows.Count > 0) sb.Append(TableHtml("Named outputs", outputHead, outputRows));
                sb.Append(band("Appendix · " + jobName)).Append("</section>");
            }
            else
            {
                if (settingRows.Count > 0) sb.Append(PagedTable(head, band, "", "Appendix: settings", null, settingHead, settingRows, 13, 13, "Appendix · " + jobName, null, 0, "Settings"));
                if (outputRows.Count > 0) sb.Append(PagedTable(head, band, "", "Appendix: named outputs", null, outputHead, outputRows, 13, 13, "Appendix · " + jobName, null, 0, "Named outputs"));
            }

            var uses = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in cells)
                foreach (var f in c.Functions())
                {
                    List<string> l;
                    if (!uses.TryGetValue(f, out l)) uses[f] = l = new List<string>();
                    l.Add(c.Address);
                }
            if (uses.Count > 0)
            {
                var funcRows = new List<string>();
                foreach (var kv in uses.OrderByDescending(k => IsVisionTool(k.Key)).ThenBy(k => k.Key))
                {
                    var first = sheet.Get(kv.Value[0]);
                    var lab = first == null ? "" : TextLeftOf(sheet, first);
                    funcRows.Add("<tr><td><code>" + H(kv.Key) + "</code></td><td>" + (kv.Value.Count == 1 ? kv.Value[0] : kv.Value.Count + " cells (" + kv.Value[0] + " ...)") + "</td><td>" +
                                 H(functionSummary == null ? "" : functionSummary(kv.Key)) + (lab.Length > 0 && kv.Value.Count <= 4 ? "<br><span class=\"small\">In this job: " + H(lab) + "</span>" : "") + "</td></tr>");
                }
                sb.Append(PagedTable(head, band, "", "Appendix: Cognex functions used", null,
                                     "<thead><tr><th>Function</th><th>Cells</th><th>What it does (In-Sight help)</th></tr></thead>", funcRows, 11, 11, "Appendix · functions", null, 0, "Functions"));
            }

            // ---------------- maintenance and next steps
            sb.Append("<section class=\"slide alt\">").Append(head("Maintenance and next steps", null)).Append("<div class=\"twocol\"><div>")
              .Append("<div class=\"eyebrow\" style=\"margin-bottom:8px\">Looking after the job</div>").Append(Prose(maintenance)).Append("</div><div>");
            var next = (app.Arr("next_steps") ?? new List<object>()).Select(Json.AsString).Where(s => !string.IsNullOrEmpty(s)).ToList();
            if (next.Count > 0)
            {
                sb.Append("<div class=\"eyebrow\" style=\"margin-bottom:8px\">Next steps</div><ul>");
                foreach (var s in next) sb.Append("<li>").Append(H(s)).Append("</li>");
                sb.Append("</ul>");
            }
            sb.Append("<div class=\"eyebrow\" style=\"margin:14px 0 8px\">Package</div><ul><li>Job: <code>").Append(H(displayPath)).Append("</code></li>");
            if (designPath != null) sb.Append("<li>Design (rebuilds every cell): <code>").Append(H(designPath)).Append("</code></li>");
            sb.Append("<li>This report (HTML and PDF), the sheet picture, screenshots and a .zip of everything: <code>Claude-Docs\\").Append(H(jobName)).Append("</code></li></ul>");
            sb.Append("</div></div><div class=\"callout y\"><b>Edit the job in Vision Suite only.</b> Re-run the test images after changing settings, lighting or the camera position, and compare with this report.</div>");
            sb.Append("<p class=\"legal\">Generated ").Append(H(DateTime.Now.ToString("yyyy-MM-dd HH:mm zzz", Inv))).Append(" by the In-Sight Vision Suite connector for Claude. ")
              .Append(cells.Count).Append(" cells. Cognex and In-Sight are trademarks of Cognex Corporation.</p>");
            sb.Append(band("Maintenance · next steps")).Append("</section>");
            sb.Append("<script>").Append(FitScript).Append("</script>");
            sb.Append("</body></html>");

            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            return outPath;
        }

        /// <summary>
        /// Runs when the report loads (also in the headless browser that prints the PDF): switches the print rules on,
        /// measures every page at its printed size (13.333 x 7.5 in) and, where the content is taller than the page,
        /// stores a shrink factor (--fit, at least 0.55) that the print rules apply. Pages that fit are left as they are,
        /// so no page ever spills onto a mostly empty next one.
        /// </summary>
        const string FitScript = @"(function () {
  var rules = [];
  for (var i = 0; i < document.styleSheets.length; i++) {
    var rs; try { rs = document.styleSheets[i].cssRules; } catch (e) { continue; }
    for (var j = 0; j < rs.length; j++) if (rs[j].media && /print/.test(rs[j].media.mediaText) && !/screen/.test(rs[j].media.mediaText)) rules.push(rs[j]);
  }
  rules.forEach(function (r) { r.media.appendMedium('screen'); });
  var slides = document.querySelectorAll('.slide');
  for (var s = 0; s < slides.length; s++) {
    var el = slides[s], z = 1;
    el.style.setProperty('--fit', '1');
    for (var k = 0; k < 8 && el.scrollHeight > el.clientHeight + 1; k++) {
      var cs = getComputedStyle(el), pad = parseFloat(cs.paddingTop) + parseFloat(cs.paddingBottom);
      z = Math.max(0.55, z * Math.min(0.97, (el.clientHeight - pad) / Math.max(1, el.scrollHeight - pad)));
      el.style.setProperty('--fit', z.toFixed(3));
      if (z <= 0.55) break;
    }
  }
  rules.forEach(function (r) { r.media.deleteMedium('screen'); });
})();";

        /// <summary>A table whose rows run over as many pages as they need, each with the column headings: the first
        /// page takes <paramref name="firstCap"/> rows under <paramref name="intro"/>, the next ones <paramref name="restCap"/>.
        /// <paramref name="afterLast"/> goes under the last rows, or on a page of its own when those are more than
        /// <paramref name="afterFitsBelow"/>. A group heading row never ends a page.</summary>
        static string PagedTable(Func<string, string, string> head, Func<string, string> band, string cls, string title, string intro, string thead,
                                 List<string> rows, int firstCap, int restCap, string bandText, string afterLast, int afterFitsBelow, string aria)
        {
            var sb = new StringBuilder();
            var open = "<section class=\"slide" + (string.IsNullOrEmpty(cls) ? "" : " " + cls) + "\">";
            int i = 0, page = 0, lastCount = 0;
            do
            {
                int take = Math.Min(page == 0 ? firstCap : restCap, rows.Count - i);
                if (take > 1 && i + take < rows.Count && rows[i + take - 1].StartsWith("<tr class=\"group\"", StringComparison.Ordinal)) take--;
                sb.Append(open).Append(head(page == 0 ? title : title + " (continued)", null));
                if (page == 0 && !string.IsNullOrEmpty(intro)) sb.Append(intro);
                sb.Append(TableHtml(aria, thead, rows.Skip(i).Take(take)));
                i += take; page++; lastCount = take;
                bool last = i >= rows.Count;
                if (last && !string.IsNullOrEmpty(afterLast) && lastCount <= afterFitsBelow) { sb.Append(afterLast); afterLast = null; }
                sb.Append(band(bandText)).Append("</section>");
            } while (i < rows.Count);
            if (!string.IsNullOrEmpty(afterLast))
                sb.Append(open).Append(head(title + " (continued)", null)).Append(afterLast).Append(band(bandText)).Append("</section>");
            return sb.ToString();
        }

        /// <summary>Draws an image for the report: (file, figure {crop, stretch, overlays} or null, longest side in pixels)
        /// to JPEG bytes. The connector plugs in its renderer (System.Drawing); without one the images are left out (the
        /// report test harness).</summary>
        public static Func<string, JsonObject, int, byte[]> RenderImage;
        /// <summary>Where a note about an image that could not be drawn goes (the connector's log).</summary>
        public static Action<string> Note = s => { };

        /// <summary>A small JPEG copy of an image (a run's screenshot) embedded in the report; empty when it is missing.</summary>
        static string Thumb(string path, int maxSize, string alt, string cls)
        {
            if (RenderImage == null || string.IsNullOrEmpty(path) || !File.Exists(path)) return "";
            try
            {
                var bytes = RenderImage(path, null, maxSize);
                return "<img" + (string.IsNullOrEmpty(cls) ? "" : " class=\"" + cls + "\"") + " alt=\"" + H(alt) + "\" src=\"data:image/jpeg;base64," + Convert.ToBase64String(bytes) + "\">";
            }
            catch (Exception ex) { Note("Report: could not read " + path + ": " + ex.Message); return ""; }
        }

        /// <summary>An application figure: an image with shapes drawn on it in image pixels (the regions the job measures),
        /// optionally cropped and contrast-stretched. Null when the image is missing.</summary>
        static string Figure(JsonObject f)
        {
            var path = f.Str("image");
            if (RenderImage == null) return null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) { Note("Report: figure image not found: " + path); return null; }
            try
            {
                var bytes = RenderImage(path, f, 1100);
                return "<img alt=\"" + H(f.Str("title") ?? Path.GetFileName(path)) + "\" src=\"data:image/jpeg;base64," + Convert.ToBase64String(bytes) + "\">";
            }
            catch (Exception ex) { Note("Report: figure " + path + ": " + ex.Message); return null; }
        }

        /// <summary>A file name that wraps only after its underscores (Frame_0016_20261014171520).</summary>
        static string Breakable(string name)
        {
            return H(name).Replace("_", "_<wbr>");
        }

        /// <summary>Up to <paramref name="n"/> items spread evenly over the list (first and last included).</summary>
        static List<T> Spread<T>(List<T> items, int n)
        {
            if (n <= 0) return new List<T>();
            if (items.Count <= n) return items.ToList();
            return Enumerable.Range(0, n).Select(i => items[(int)Math.Round(i * (items.Count - 1) / (double)Math.Max(1, n - 1))]).Distinct().ToList();
        }

        static string TableHtml(string aria, string thead, IEnumerable<string> rows)
        {
            return "<div class=\"table-scroll\" role=\"region\" aria-label=\"" + H(aria) + "\" tabindex=\"0\"><table class=\"data\">" + thead + "<tbody>" + string.Concat(rows) + "</tbody></table></div>";
        }

        static bool IsRegionControl(Cell c)
        {
            return Regex.IsMatch(c.Expression ?? "", @"^\s*Edit(Composite)?Region\s*\(", RegexOptions.IgnoreCase);
        }

        /// <summary>The label of a setting: the text left of it; a Show checkbox next to a region says what it shows.</summary>
        static string SettingLabel(Sheet sheet, Cell c)
        {
            var left = sheet.Get(CellAddr.Format(Math.Max(0, c.Col - 1), c.Row));
            if (c.Col > 0 && left != null && IsRegionControl(left) && Regex.IsMatch(c.Expression ?? "", @"^\s*CheckBox\s*\(", RegexOptions.IgnoreCase))
                return "Show on the image: " + TextLeftOf(sheet, left);
            return TextLeftOf(sheet, c);
        }

        /// <summary>The unit written right of a setting ("ms", "% of flange"). Longer text there is another panel's
        /// label (for example the result panel next to a build switch), not a unit.</summary>
        static string Unit(Sheet sheet, Cell c)
        {
            var t = TextRightOf(sheet, c).Trim();
            return t.Length <= 24 ? t : "";
        }

        static string FirstSentence(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var t = Regex.Replace(text.Trim(), @"\s+", " ");
            var m = Regex.Match(t, @"^(.{20,220}?[.!?])(\s|$)");
            return m.Success ? m.Groups[1].Value : (t.Length > 200 ? t.Substring(0, 199) + "…" : t);
        }

        static string ProposedLine(JsonObject p, ReportCamera camera)
        {
            var parts = new List<string>();
            var cam = p.Str("camera") ?? (camera != null ? "In-Sight " + Regex.Replace(camera.Model ?? "", "^IS", "") : null);
            foreach (var x in new[] { cam, p.Str("lens"), p.Str("filter"), p.Str("light"), p.Has("working_distance_mm") ? p.Num("working_distance_mm").ToString("0", Inv) + " mm working distance" : null })
                if (!string.IsNullOrEmpty(x)) parts.Add(x);
            return parts.Count == 0 ? null : string.Join(", ", parts.ToArray()) + ".";
        }

        /// <summary>requirements: {"Product": [["label","value"],...], ...} or [{group, rows:[[l,v]]}].</summary>
        static List<KeyValuePair<string, List<string[]>>> RequirementGroups(JsonObject app)
        {
            var list = new List<KeyValuePair<string, List<string[]>>>();
            Func<object, List<string[]>> rows = o =>
            {
                var r = new List<string[]>();
                var arr = o as List<object>;
                if (arr != null)
                    foreach (var x in arr)
                    {
                        var pair = x as List<object>;
                        var obj = x as JsonObject;
                        if (pair != null && pair.Count >= 2) r.Add(new[] { Json.AsString(pair[0]), Json.AsString(pair[1]) });
                        else if (obj != null) r.Add(new[] { obj.Str("label") ?? obj.Str("name"), obj.Str("value") });
                    }
                var dict = o as JsonObject;
                if (dict != null) foreach (var kv in dict) r.Add(new[] { kv.Key, Json.AsString(kv.Value) });
                return r;
            };
            var req = app["requirements"];
            var groups = req as JsonObject;
            if (groups != null) foreach (var kv in groups) { var r = rows(kv.Value); if (r.Count > 0) list.Add(new KeyValuePair<string, List<string[]>>(kv.Key, r)); }
            var arrGroups = req as List<object>;
            if (arrGroups != null)
                foreach (var g in arrGroups.OfType<JsonObject>()) { var r = rows(g["rows"]); if (r.Count > 0) list.Add(new KeyValuePair<string, List<string[]>>(g.Str("group") ?? g.Str("title") ?? "Requirements", r)); }
            return list.Take(4).ToList();
        }

        static List<JsonObject> AutoFindings(IList<ImageRun> runs, List<double> times, int passed, int failed, List<Cell> cells, bool signed)
        {
            var list = new List<JsonObject>();
            if (runs.Count > 0)
            {
                var test = runs.Where(r => r.Set == "test").ToList();
                var on = test.Count > 0 ? test : runs.ToList();
                int p = on.Count(r => ResultState(r) == "pass"), f = on.Count(r => ResultState(r) == "fail");
                list.Add(Json.Obj("title", test.Count > 0 ? "Held-back test images" : "Test images",
                                  "text", on.Count + " image(s) " + (test.Count > 0 ? "the job was never tuned on" : "run through the finished job") + ": " + p + " OK, " + f + " NG" +
                                          (on.Count - p - f > 0 ? ", " + (on.Count - p - f) + " not reported" : "") + "."));
            }
            if (times.Count > 0)
                list.Add(Json.Obj("title", "Inside " + Math.Ceiling(times.Max() / 10) * 10 + " ms", "text",
                                  "Average total inspection time " + times.Average().ToString("0", Inv) + " ms, slowest " + times.Max().ToString("0", Inv) + " ms, measured in Vision Suite on " + times.Count + " image(s)."));
            var funcs = cells.SelectMany(c => c.Functions()).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            list.Add(Json.Obj("title", "Standard Cognex tools", "text", cells.Count + " cells, " + funcs + " In-Sight functions, built and " + (signed ? "signed" : "saved") + " by In-Sight Vision Suite. The design file rebuilds it from scratch."));
            return list;
        }

        static string Label(Sheet sheet, List<Cell> named, string k)
        {
            var c = named.FirstOrDefault(x => x.Name.Equals(k, StringComparison.OrdinalIgnoreCase));
            var t = c == null ? "" : TextLeftOf(sheet, c);
            if (t.Length == 0) t = k.Substring(k.IndexOf('_') + 1);
            var paren = t.IndexOf("  (", StringComparison.Ordinal);
            if (Regex.IsMatch(t, @"^\d+\.\s")) t = t.Substring(t.IndexOf(' ') + 1);
            return paren > 0 ? t.Substring(0, paren) : t;
        }

        /// <summary>One entry per coloured section bar, described from what is under it.</summary>
        static string Walkthrough(Sheet sheet, List<Cell> cells)
        {
            var sb = new StringBuilder("<ol class=\"walk\">");
            var sections = cells.Where(IsSection).OrderBy(c => c.Row).ThenBy(c => c.Col).ToList();
            Func<Cell, bool> fullWidth = sec => sec.Col < 11 && !sections.Any(x => x.Row == sec.Row && x.Col >= 11) &&
                                               cells.Any(c => c.Row == sec.Row && c.Col >= 11 && (c.Style.Contains("rgba(255,204,0") || c.Style.Contains("rgba(255,242,0")));
            foreach (var sec in sections)
            {
                bool right = sec.Col >= 11, full = fullWidth(sec);
                var nextRow = sections.Where(x => x.Row > sec.Row && (full || fullWidth(x) || (x.Col >= 11) == right)).Select(x => x.Row).DefaultIfEmpty(CellAddr.MaxRows).Min();
                var block = cells.Where(c => c.Row > sec.Row && c.Row < nextRow && (full || (right ? c.Col >= 11 : c.Col < 11))).ToList();
                sb.Append("<li><b>").Append(H(sec.Expression.Substring(1))).Append("</b>");
                var heads = block.Where(c => c.IsText && c.Style.Contains("rgba(64,64,64")).OrderBy(c => c.Col).ToList();
                // the controls an operator uses (a build switch, ...OnBuild, is the connector's own)
                var controls = block.Where(c => Regex.IsMatch(c.Expression, @"^\s*(Edit\w*|CheckBox|Button|ListBox)\s*\(", RegexOptions.IgnoreCase) &&
                                                !c.Name.EndsWith("OnBuild", StringComparison.OrdinalIgnoreCase)).ToList();
                var namedHere = block.Where(c => c.Name.Length > 0 && !c.Name.StartsWith("Setting", StringComparison.OrdinalIgnoreCase)).ToList();
                if (heads.Count > 2)
                {
                    var dataRows = block.Where(c => c.Row > heads[0].Row && !c.IsText).Select(c => c.Row).Distinct().Count();
                    sb.Append("<div class=\"what\">A table with one row per item (" + dataRows + " rows). Columns: ")
                      .Append(H(string.Join(", ", heads.Select(c => c.Expression.Substring(1)).ToArray()))).Append(".</div>");
                }
                else if (controls.Count > 0)
                {
                    sb.Append("<div class=\"what\">").Append(controls.Count).Append(controls.Count == 1 ? " control" : " controls")
                      .Append(" a person can change in Vision Suite (numbers, checkboxes, buttons and regions you drag on the image).</div><ul>");
                    foreach (var control in controls.Take(10)) sb.Append("<li>").Append(H(SettingLabel(sheet, control))).Append("</li>");
                    sb.Append("</ul>");
                }
                else if (namedHere.Count > 0 && block.All(c => c.IsText || c.Name.Length > 0 || c.Col >= 11))
                {
                    sb.Append("<ul>");
                    foreach (var output in namedHere.Take(10)) sb.Append("<li>").Append(H(TextLeftOf(sheet, output).Length > 0 ? TextLeftOf(sheet, output) : output.Name)).Append("</li>");
                    sb.Append("</ul>");
                }
                else
                {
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
                            if (funcs.Count > 0) sb.Append(" <code>").Append(string.Join("</code> <code>", funcs.Select(H).ToArray())).Append("</code>");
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
            return sb.Append("</ol>").ToString();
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
            return Regex.IsMatch(f, "^(Train|Find|Extract|Annulus|Plot|Hist|Get|Set|EdgeAI|Inspect|Detect)", RegexOptions.IgnoreCase);
        }
    }
}
