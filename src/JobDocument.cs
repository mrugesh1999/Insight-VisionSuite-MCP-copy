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
    /// summary. Cover, assessment and findings, system and requirements, camera / optics / lighting, results (the
    /// figures, the held-back test images large with the job's own graphics and a line on what it found, the training
    /// images worth a look, then ONE overall test results page with the statistics cards), how the job works (the steps
    /// in plain English), maintenance, and the appendix (settings) last. A page that runs on is titled by what it holds,
    /// never "(continued)", and the page script fills every page (see FitScript). Everything comes from
    /// the saved (signed) job, its recorded test runs (with any reviewed verdicts), the reference data for the camera
    /// and the text Claude supplies (the design's "application" block).
    /// </summary>
    public static class JobDocument
    {
        public sealed class ImageRun
        {
            public string Name;
            public Dictionary<string, string> Results = new Dictionary<string, string>();
            public string ScreenshotPath;
            public string Set;          // "train" (developed on) or "test" (held back), when the job has image sets
            public string Label;        // the image's label in the image sets ("good", "bad", a class name), when it has one
            public string Reviewed;     // a person's verdict after looking at the result: "OK: why" or "NG: why" (document_job reviewed)
            public string Description;  // what the job found on the image, in one line (document_job descriptions)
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
            // OK / NG as reviewed: a person's verdict on an image replaces the job's own Result_Pass in every count
            int passed = runs.Count(r => Final(r) == "pass"), failed = runs.Count(r => Final(r) == "fail");
            int reviewed = runs.Count(r => Review(r) != null), changed = runs.Count(r => Review(r) != null && Review(r) != ResultState(r));
            // one number per image, in the order the results pages show them, used on every page that shows the image
            var listed = runs.GroupBy(r => r.Set ?? "").OrderBy(g => SetRank(g.Key)).SelectMany(g => g).ToList();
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
            fact(changed > 0 ? "Result after review" : "Result", runs.Count > 0 && passed + failed > 0 ? passed + " OK / " + failed + " NG" : null, false);
            if (changed > 0) fact("The job's own result", runs.Count(r => ResultState(r) == "pass") + " OK / " + runs.Count(r => ResultState(r) == "fail") + " NG", false);
            else if (reviewed > 0) fact("Reviewed", reviewed + " confirmed", false);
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
                    // the groups flow down two columns (a long group beside two short ones), sized to fill the page
                    sb.Append("<div class=\"cols\" data-cols=\"2\">");
                    foreach (var g in groups)
                    {
                        sb.Append("<div class=\"group\"><div class=\"eyebrow\">").Append(H(g.Key)).Append("</div><table class=\"kv\">");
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

            // ---------------- how the job measures: images with the job's regions drawn on them (application.figures)
            // grouped by section: "How the job measures" (no section) first, then each named section (for example the
            // previous working distance, for comparison). Three to a page at most, spread evenly; the page script lays
            // them out as large as the page allows. A later page is titled by its figures.
            var figures = new List<string[]>();   // section, html, title
            foreach (var f in (app.Arr("figures") ?? new List<object>()).OfType<JsonObject>())
            {
                string ar;
                var img = Figure(f, out ar);
                if (img == null) continue;
                figures.Add(new[] { f.Str("section"), "<figure" + ar + ">" + img + "<figcaption><b>" + H(f.Str("title") ?? "") + "</b>" +
                            (string.IsNullOrEmpty(f.Str("caption")) ? "" : "<span>" + H(f.Str("caption")) + "</span>") + "</figcaption></figure>", f.Str("title") ?? "" });
            }
            foreach (var group in figures.GroupBy(g => g[0]))
            {
                var sectionTitle = group.Key ?? "How the job measures";
                var pages = Even(group.ToList(), 3);
                for (int pg = 0; pg < pages.Count; pg++)
                    sb.Append("<section class=\"slide pictures\">").Append(head(pg == 0 ? sectionTitle : sectionTitle + ": " + ListOf(pages[pg].Select(x => x[2])), null))
                      .Append("<div class=\"figures\" data-grid>").Append(string.Concat(pages[pg].Select(x => x[1]))).Append("</div>")
                      .Append(band("Results · " + sectionTitle.ToLowerInvariant())).Append("</section>");
            }

            // ---------------- results: the held-back test images large, as Vision Suite showed them with the job's own graphics,
            // each with its line on what the job found and a person's verdict where one was given; then the training images
            // worth a look (changed on review, against their label, NG without a label, #ERR, no OK/NG, over the time limit).
            // Without a test set every image, set by set. No per-image tables: the numbers are summarised once, after them.
            var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in named) if (!order.ContainsKey(c.Name)) order[c.Name] = c.Row * 100 + c.Col;
            var keys = KeyResults(runs, order, app);
            Func<string, string> labelOf = k => Label(sheet, named, k);
            Func<string, string> unit = k =>
            {
                var c = named.FirstOrDefault(x => x.Name.Equals(k, StringComparison.OrdinalIgnoreCase));
                return c == null ? "" : Unit(sheet, c);
            };
            var bySet = runs.GroupBy(r => r.Set ?? "").OrderBy(g => SetRank(g.Key)).ToList();
            var limit = runs.Select(r => Json.AsDouble(val(r, "Speed_LimitMs"), double.NaN)).FirstOrDefault(t => !double.IsNaN(t) && t > 0);
            var shown = new List<KeyValuePair<string, List<ImageRun>>>();
            if (runs.Any(r => r.Set == "test"))
            {
                shown.Add(new KeyValuePair<string, List<ImageRun>>("Test images", runs.Where(r => r.Set == "test").ToList()));
                var look = runs.Where(r => r.Set != "test" && NeedsLook(r, limit)).ToList();
                if (look.Count > 0) shown.Add(new KeyValuePair<string, List<ImageRun>>("Training images to look at", look));
            }
            else
                foreach (var g in bySet)
                    shown.Add(new KeyValuePair<string, List<ImageRun>>(g.Key == "train" ? "Training images" : bySet.Count > 1 ? "Other images" : "Images", g.ToList()));
            // one number per image shown, in page order; the statistics name an image that is not shown by its file name
            number.Clear();
            foreach (var sg in shown) foreach (var r in sg.Value) number[r] = number.Count + 1;
            // application.images_per_page: 1 (largest), 2 (default) or 4 (a set of more than 30 images gets 4). A page
            // is titled by the images on it ("Test images #3–#4"), its OK / NG on the right; the page script lays the
            // pictures out as large as the page allows (a lone picture gets its caption beside it)
            int wanted = (int)app.Num("images_per_page", 0);
            bool firstPage = true;
            foreach (var sg in shown)
            {
                var items = sg.Value;
                int per = wanted == 1 || wanted == 2 || wanted == 4 ? wanted : items.Count > 30 ? 4 : 2;
                for (int pg = 0; pg * per < items.Count; pg++)
                {
                    var slice = items.Skip(pg * per).Take(per).ToList();
                    int ok = slice.Count(r => Final(r) == "pass"), ng = slice.Count(r => Final(r) == "fail"), un = slice.Count - ok - ng;
                    var tally = new[] { ok > 0 ? ok + " OK" : null, ng > 0 ? ng + " NG" : null, un > 0 ? un + " not reported" : null }.Where(x => x != null).ToArray();
                    var pageTitle = items.Count <= per ? sg.Key
                                  : sg.Key + " #" + number[slice[0]] + (slice.Count > 1 ? "–#" + number[slice[slice.Count - 1]] : "");
                    sb.Append("<section class=\"slide shots-page pictures\">").Append(head(pageTitle, "<span class=\"pager\">" + H(string.Join(" · ", tally)) + "</span>"));
                    if (firstPage && !string.IsNullOrEmpty(legend)) sb.Append("<p class=\"legend\">").Append(H(Clip(legend, 220))).Append("</p>");
                    firstPage = false;
                    sb.Append("<div class=\"shots n").Append(per).Append("\" data-grid>");
                    foreach (var r in slice) sb.Append(Shot(r, number[r], per, Describe(r, keys, labelOf, unit)));
                    sb.Append("</div>").Append(band("Results · " + sg.Key.ToLowerInvariant())).Append("</section>");
                }
            }

            // ---------------- ONE overall test results page, after the pictures: OK / NG of each image set (as reviewed) and
            // the time, then the cards - Claude's reading of the results (application.results), the statistics of each
            // set (min / mean / max of the key results and the time, flagged images) and where the time goes. The page
            // script packs the cards into the columns; those that do not fit go onto a page titled by what they hold
            // (data-pack, see FitScript).
            sb.Append("<section class=\"slide alt\">").Append(head("Overall test results", null));
            if (runs.Count == 0)
                sb.Append("<div class=\"callout y\"><b>No test runs recorded.</b> Run the job on the training images while developing and once on the held-back test images to fill this page.</div>");
            else
            {
                sb.Append("<div class=\"metrics\" data-pack-first>");
                foreach (var g in bySet.OrderBy(g => g.Key == "test" ? 0 : g.Key == "train" ? 1 : 2))
                {
                    int ok = g.Count(r => Final(r) == "pass"), ng = g.Count(r => Final(r) == "fail"), un = g.Count() - ok - ng;
                    sb.Append("<div class=\"metric\"><b>").Append(ok).Append(" / ").Append(g.Count()).Append("</b><span>")
                      .Append(H(g.Key == "test" ? "Test images (held back) OK" : g.Key == "train" ? "Training images OK" : bySet.Count > 1 ? "Other images OK" : "Images OK"))
                      .Append(ng > 0 ? ", " + ng + " NG" : "").Append(un > 0 ? ", " + un + " not reported" : "")
                      .Append(g.Any(r => Review(r) != null) ? " (after review)" : "").Append("</span></div>");
                }
                if (times.Count > 0)
                {
                    sb.Append("<div class=\"metric\"><b>").Append(times.Average().ToString("0", Inv)).Append(" ms</b><span>Average inspection time</span></div>");
                    sb.Append("<div class=\"metric\"><b>").Append(times.Max().ToString("0", Inv)).Append(" ms</b><span>Slowest inspection time")
                      .Append(limit > 0 ? " (limit " + limit.ToString("0", Inv) + " ms)" : "").Append("</span></div>");
                }
                sb.Append("</div>");
                var cards = new List<string>();
                foreach (var f in (app.Arr("results") ?? new List<object>()).OfType<JsonObject>().Take(3))
                    cards.Add("<div class=\"stat note\" data-kind=\"" + H(f.Str("title")) + "\">" + (string.IsNullOrEmpty(f.Str("eyebrow")) ? "" : "<span class=\"eyebrow\">" + H(f.Str("eyebrow")) + "</span>") +
                              "<h3>" + H(f.Str("title")) + "</h3><div class=\"rule\"></div>" + Prose(f.Str("text")) + "</div>");
                cards.AddRange(bySet.Select(g => StatCard(g.Key, bySet.Count > 1, g.ToList(), keys, labelOf, unit, number, limit)));
                var parts = runs.SelectMany(r => r.Results.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Where(k => k.StartsWith("Speed_", StringComparison.OrdinalIgnoreCase) && k.EndsWith("Ms", StringComparison.OrdinalIgnoreCase) &&
                                !k.Equals("Speed_TotalMs", StringComparison.OrdinalIgnoreCase) && !k.Equals("Speed_LimitMs", StringComparison.OrdinalIgnoreCase) &&
                                k.IndexOf("DoneAt", StringComparison.OrdinalIgnoreCase) < 0)
                    .OrderBy(k => order.ContainsKey(k) ? order[k] : int.MaxValue).ToList();
                // where the time goes: a card only when the job times its steps (else the metrics above say it all)
                if (times.Count > 0)
                {
                    var total = times.Average();
                    var tc = new StringBuilder("<div class=\"stat\" data-kind=\"Inspection time\"><span class=\"eyebrow\">Where the time goes</span><h3>Inspection time</h3><div class=\"rule\"></div>");
                    tc.Append("<div class=\"counts\"><div><b>").Append(times.Min().ToString("0", Inv)).Append("</b><span>ms fastest</span></div><div><b>")
                      .Append(total.ToString("0", Inv)).Append("</b><span>ms average</span></div><div><b>")
                      .Append(times.Max().ToString("0", Inv)).Append("</b><span>ms slowest</span></div></div>");
                    tc.Append("<p class=\"small\">Measured in Vision Suite on ").Append(times.Count).Append(times.Count == 1 ? " image" : " images")
                      .Append(limit > 0 ? "; the job's time limit is " + limit.ToString("0", Inv) + " ms" : "").Append(".</p>");
                    var trows = new StringBuilder();
                    foreach (var k in parts)
                    {
                        var vals = runs.Select(r => Json.AsDouble(val(r, k), double.NaN)).Where(t => !double.IsNaN(t) && !double.IsInfinity(t) && t >= 0).ToList();
                        if (vals.Count == 0) continue;
                        var avg = vals.Average();
                        trows.Append("<tr><td>").Append(H(labelOf(k))).Append("</td><td class=\"num\">").Append(avg.ToString("0.0", Inv)).Append(" ms</td><td class=\"num\">")
                             .Append(total > 0 ? (100 * avg / total).ToString("0", Inv) + " %" : "").Append("</td></tr>");
                    }
                    if (trows.Length > 0)
                    {
                        tc.Append("<div class=\"table-scroll\" role=\"region\" aria-label=\"Timing per step\" tabindex=\"0\"><table class=\"data\"><thead><tr><th>Step</th><th>Average</th><th>Share</th></tr></thead><tbody>")
                          .Append(trows).Append("</tbody></table></div>");
                        cards.Add(tc.Append("</div>").ToString());
                    }
                }
                sb.Append("<div class=\"stats\" data-pack=\"Overall test results\" data-cols=\"3,4\">").Append(string.Concat(cards)).Append("</div>");
                sb.Append("<p class=\"small\" data-pack-first>OK and NG are the job's own Result_Pass values, replaced by the reviewed verdict where a person reviewed the image. ")
                  .Append(times.Count > 0 ? "Inspection times measured in Vision Suite on " + times.Count + (times.Count == 1 ? " image" : " images") + ", " + times.Min().ToString("0", Inv) + " to " + times.Max().ToString("0", Inv) + " ms. " : "")
                  .Append("A run on test images is evidence for this image set, not a production qualification.</p>");
            }
            sb.Append(band("Results · overall")).Append("</section>");

            // ---------------- how the job works: the steps in plain English, numbered (HowItWorks), nine to a page, in the
            // columns that let the text be largest. The working tables and helper ("engine room") sections stay out: they
            // are the arithmetic behind the steps (user, 2026-10-29). No spreadsheet picture, named-output or function
            // lists: the .jobx is the sheet (user, 2026-10-21).
            var walk = Walkthrough(sheet, cells);
            var howTo = HowItWorks(app, cells, walk);
            var tools = walk.Where(w => !string.IsNullOrEmpty(w.Tool) && w.Number != null && !w.IsSettings && !w.IsSpeed && !w.IsResults && !w.IsTable)
                            .Select(w => Regex.Replace(w.Tool, @"^Cognex\s+", "", RegexOptions.IgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            for (int pg = 0; pg * 9 < howTo.Count; pg++)
            {
                var part = howTo.Skip(pg * 9).Take(9).ToList();
                sb.Append("<section class=\"slide alt\">").Append(head(pg == 0 ? "How the job works" : "How the job works: steps " + (pg * 9 + 1) + "–" + (pg * 9 + part.Count), null));
                if (pg == 0)
                    sb.Append("<p class=\"intro\">Standard Cognex In-Sight tools").Append(tools.Count > 0 ? " (" + H(ListOf(tools)) + ")" : "")
                      .Append(a.HasSignature ? ", saved and signed by Vision Suite. " : ", saved by Vision Suite. ").Append("Change only the settings in the appendix, in Vision Suite.</p>");
                sb.Append("<ol class=\"howto cols\" data-cols=\"2,3\" start=\"").Append(pg * 9 + 1).Append("\" style=\"counter-reset:step ").Append(pg * 9).Append("\">");
                foreach (var s in part) sb.Append("<li>").Append(s[0] == null ? "" : "<b>" + H(s[0]) + "</b>").Append("<span>").Append(H(s[1])).Append("</span></li>");
                sb.Append("</ol>").Append(band("How it works · " + jobName)).Append("</section>");
            }

            // ---------------- maintenance and next steps: the groups flow down two or three columns, the text as large as the
            // page allows; the project's camera checks and open questions (WithProjectMemory) in groups of their own
            var next = (app.Arr("next_steps") ?? new List<object>()).Select(Json.AsString).Where(s => !string.IsNullOrEmpty(s)).ToList();
            Func<string, List<string>> withPrefix = p => next.Where(s => s.StartsWith(p, StringComparison.OrdinalIgnoreCase)).Select(s => Capital(s.Substring(p.Length).Trim())).ToList();
            sb.Append("<section class=\"slide alt\">").Append(head("Maintenance and next steps", null)).Append("<div class=\"cols notes\" data-cols=\"2,3\">")
              .Append("<div class=\"group\"><div class=\"eyebrow\">Looking after the job</div>").Append(Prose(maintenance)).Append("</div>");
            Action<string, List<string>> noteGroup = (heading, items) =>
            {
                if (items.Count == 0) return;
                sb.Append("<div class=\"group\"><div class=\"eyebrow\">").Append(H(heading)).Append("</div><ul>");
                foreach (var s in items) sb.Append("<li>").Append(H(s)).Append("</li>");
                sb.Append("</ul></div>");
            };
            noteGroup("Next steps", next.Where(s => !s.StartsWith("Camera check:", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("Open question:", StringComparison.OrdinalIgnoreCase)).ToList());
            noteGroup("Camera checks", withPrefix("Camera check:"));
            noteGroup("Open questions", withPrefix("Open question:"));
            sb.Append("<div class=\"group\"><div class=\"eyebrow\">Package</div><ul><li>Job: <code>").Append(H(displayPath)).Append("</code></li>");
            if (designPath != null) sb.Append("<li>Design (rebuilds every cell): <code>").Append(H(designPath)).Append("</code></li>");
            sb.Append("<li>This report (HTML and PDF), the sheet picture, screenshots and a .zip of everything: <code>Claude-Docs\\").Append(H(jobName)).Append("</code></li></ul></div>");
            sb.Append("</div><div class=\"callout y\"><b>Edit the job in Vision Suite only.</b> Re-run the test images after changing settings, lighting or the camera position, and compare with this report.</div>");
            sb.Append("<p class=\"legal\">Generated ").Append(H(DateTime.Now.ToString("yyyy-MM-dd HH:mm zzz", Inv))).Append(" by the In-Sight Vision Suite connector for Claude. ")
              .Append(cells.Count).Append(" cells. Cognex and In-Sight are trademarks of Cognex Corporation.</p>");
            sb.Append(band("Maintenance · next steps")).Append("</section>");
            // ---------------- appendix, always the last pages: the settings (what an operator may change: the Setting_ controls
            // and the regions they drag; a build switch, ...OnBuild, is the connector's own and stays out)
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
            const string settingHead = "<thead><tr><th>Setting</th><th>Name</th><th>Cell</th><th>Value</th><th>Allowed</th></tr></thead>";
            if (settingRows.Count > 0) sb.Append(PagedTable(head, band, "", "Appendix: settings", null, settingHead, settingRows, 13, 13, "Appendix · " + jobName, null, 0, "Settings"));
            sb.Append("<script>").Append(FitScript).Append("</script>");
            sb.Append("</body></html>");

            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
            return outPath;
        }

        /// <summary>
        /// Runs when the report loads (also in the headless browser that prints the PDF): switches the print rules on and
        /// lays out every page at its printed size (13.333 x 7.5 in), clear of the footer, filling the page:
        /// - cards (data-pack): each goes into the shortest of the columns it fits in at 85 % size or larger (data-cols,
        ///   e.g. "3,4": the count that fits the most cards; the last few cards get fewer, wider columns); those that fit
        ///   nowhere go onto a new page after it, without the parts marked data-pack-first, titled by the cards it holds
        ///   (their data-kind / data-name / data-one), never "(continued)";
        /// - text in columns (.cols with data-cols, e.g. "2,3"): the fewest columns that keep the text at full size;
        /// - pictures (data-grid): the columns, and the caption under or beside the picture, that show them largest
        ///   (their aspect ratio from data-ar), as --iw / --pw / --ph that the print rules apply;
        /// - then every page's content as large as fits (--fit): text pages grow up to 1.25 to fill the page, picture
        ///   pages and the cover only shrink, and nothing shrinks below 0.55.
        /// </summary>
        const string FitScript = @"(function () {
  var rules = [];
  for (var i = 0; i < document.styleSheets.length; i++) {
    var rs; try { rs = document.styleSheets[i].cssRules; } catch (e) { continue; }
    for (var j = 0; j < rs.length; j++) if (rs[j].media && /print/.test(rs[j].media.mediaText) && !/screen/.test(rs[j].media.mediaText)) rules.push(rs[j]);
  }
  rules.forEach(function (r) { r.media.appendMedium('screen'); });
  var GROW = 1.25;
  var all = function (s, root) { return Array.prototype.slice.call((root || document).querySelectorAll(s)); };
  var over = function (el) { return el.scrollHeight > el.clientHeight + 1; };
  var zoom = function (page, z) { page.style.setProperty('--fit', z.toFixed(3)); };
  // the largest zoom (0.55 to max) at which the page's content stays clear of the footer
  var fit = function (page, max) {
    zoom(page, 1);
    var lo = 0.55, hi = max;
    if (over(page)) hi = 1; else if (max <= 1) return 1; else lo = 1;
    for (var n = 0; n < 7; n++) { var z = (lo + hi) / 2; zoom(page, z); if (over(page)) hi = z; else lo = z; }
    zoom(page, lo);
    return lo;
  };
  var list = function (a) { return a.length < 2 ? a.join('') : a.slice(0, -1).join(', ') + ' and ' + a[a.length - 1]; };
  // a page of cards is titled by what it holds: 'Test set statistics', 'Image set statistics · Inspection time'
  var titleFor = function (cards) {
    var groups = [];
    cards.forEach(function (c) {
      var kind = c.getAttribute('data-kind'), g = null;
      if (!kind) return;
      groups.forEach(function (x) { if (x.kind === kind) g = x; });
      if (!g) groups.push(g = { kind: kind, names: [], one: c.getAttribute('data-one') });
      if (c.getAttribute('data-name')) g.names.push(c.getAttribute('data-name'));
    });
    var t = groups.map(function (g) { return g.names.length === 1 && g.one ? g.one : g.names.length ? g.kind + ': ' + list(g.names) : g.kind; }).join(' · ');
    return t.length > 58 ? groups.map(function (g) { return g.kind; }).join(' · ') : t;
  };
  // cards into n columns, each into the shortest column it fits in (first fit: a later, smaller card may still go on
  // this page); returns the cards left over. A card fits when the page can show it at PACK size or larger. On a page of
  // its own (keep) the first card stays however tall, and the others may then fill the other columns to its height.
  var PACK = 0.85;
  var place = function (box, page, cards, n, keep) {
    while (box.firstChild) box.removeChild(box.firstChild);
    box.classList.add('packed');
    var cols = [], left = [], placed = 0, forced = 0;
    for (var c = 0; c < n; c++) { var col = document.createElement('div'); col.className = 'pcol'; box.appendChild(col); cols.push(col); }
    cards.forEach(function (card) {
      var order = cols.slice().sort(function (a, b) { return a.offsetHeight - b.offsetHeight; });
      for (var o = 0; o < order.length; o++) {
        order[o].appendChild(card);
        if (!over(page) || box.offsetHeight <= forced) { placed++; return; }
        if (keep && !placed) { forced = box.offsetHeight; placed++; return; }
        order[o].removeChild(card);
      }
      left.push(card);
    });
    return left;
  };
  all('.slide [data-pack]').forEach(function (box) {
    var page = box.closest('.slide'), cards = Array.prototype.slice.call(box.children), first = true;
    var counts = (box.getAttribute('data-cols') || '3').split(',').map(Number);
    zoom(page, PACK);
    // a first page where no card fits at PACK takes its first cards at down to 0.7 rather than show only its header
    if (place(box, page, cards, counts[0], false).length === cards.length) zoom(page, 0.7);
    while (cards.length) {
      var best = counts[0], most = -1;
      // a count whose columns are too narrow for a card (a table wider than it) does not count
      counts.forEach(function (n) {
        var placed = cards.length - place(box, page, cards, n, !first).length;
        if (cards.some(function (c) { return c.isConnected && c.scrollWidth > c.clientWidth + 1; })) placed = 0;
        if (placed > most) { most = placed; best = n; }
      });
      // the last cards, fewer than the columns: fewer, wider columns (two at least)
      if (most === cards.length && most < best && Math.max(2, most) < best) {
        if (place(box, page, cards, Math.max(2, most), !first).length === 0) best = Math.max(2, most);
      }
      var rest = place(box, page, cards, best, !first);
      if (!first) page.querySelector('.title h2').textContent = titleFor(cards.filter(function (c) { return rest.indexOf(c) < 0; })) || box.getAttribute('data-pack');
      if (!rest.length) break;
      var next = page.cloneNode(true), nbox = next.querySelector('[data-pack]');
      while (nbox.firstChild) nbox.removeChild(nbox.firstChild);
      all('[data-pack-first]', next).forEach(function (e) { e.parentNode.removeChild(e); });
      page.parentNode.insertBefore(next, page.nextSibling);
      page = next; box = nbox; cards = rest; first = false;
      zoom(page, PACK);
    }
  });
  // text in columns: the fewest columns that keep it at full size or larger, else the count that lets it be largest
  all('.slide .cols[data-cols]').forEach(function (box) {
    var page = box.closest('.slide'), best = null;
    box.getAttribute('data-cols').split(',').map(Number).forEach(function (n) {
      box.style.setProperty('--cols', n);
      var z = fit(page, GROW);
      if (!best || (best.z < 1 && z > best.z)) best = { n: n, z: z };
    });
    box.style.setProperty('--cols', best.n);
  });
  // pictures: every arrangement (1 to k columns, the caption under or, for one or two columns, beside the picture),
  // keeping the one with the largest pictures; then smaller until the page is clear of the footer
  all('.slide [data-grid]').forEach(function (box) {
    var page = box.closest('.slide'), items = Array.prototype.slice.call(box.children), k = items.length;
    if (!k) return;
    zoom(page, 1);
    box.classList.add('gridded');
    var ar = parseFloat(items[0].getAttribute('data-ar')) || 4 / 3, GX = 28, GY = 18, GAP = 8, SIDE = 24;
    var W = box.clientWidth, H = page.getBoundingClientRect().bottom - parseFloat(getComputedStyle(page).paddingBottom) - box.getBoundingClientRect().top - 4;
    var capH = function (w) {
      var m = 0;
      items.forEach(function (it) { var fc = it.querySelector('figcaption'); if (!fc) return; fc.style.width = w + 'px'; m = Math.max(m, fc.offsetHeight); fc.style.width = ''; });
      return m;
    };
    var best = null, consider = function (o) { if (o.h > 40 && (!best || o.h > best.h * 1.03)) best = o; };
    for (var c = 1; c <= k; c++) {
      var r = Math.ceil(k / c), cw = (W - (c - 1) * GX) / c;
      // the caption is as wide as its picture: measured again once the picture's width is known
      var below = function (w) { return Math.min(cw / ar, (H - r * (capH(w) + GAP) - (r - 1) * GY) / r); }, hb = below(cw);
      if (hb * ar < cw) hb = below(Math.max(160, hb * ar));
      consider({ side: false, cw: cw, h: hb });
      if (c <= 2) {
        var sw = Math.max(220, Math.min(380, cw * 0.3)), h = Math.min((cw - sw - SIDE) / ar, (H - (r - 1) * GY) / r);
        if (capH(sw) <= h) consider({ side: true, cw: cw, h: h });
      }
    }
    if (!best) return;
    var apply = function () {
      var pw = best.h * ar;
      box.classList.toggle('side', best.side);
      items.forEach(function (it) {
        it.style.setProperty('--iw', Math.min(best.cw, best.side ? pw + SIDE + 420 : pw) + 'px');
        it.style.setProperty('--pw', pw + 'px');
        it.style.setProperty('--ph', best.h + 'px');
      });
    };
    apply();
    for (var t = 0; t < 10 && over(page); t++) { best.h *= 0.95; apply(); }
  });
  all('.slide').forEach(function (page) { fit(page, page.classList.contains('cover') || page.querySelector('[data-grid]') ? 1 : GROW); });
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
                // a table over several pages: each page titled by its rows ("Appendix: settings 14–26 of 30")
                sb.Append(open).Append(head(rows.Count <= firstCap ? title : title + " " + (i + 1) + "–" + (i + take) + " of " + rows.Count, null));
                if (page == 0 && !string.IsNullOrEmpty(intro)) sb.Append(intro);
                sb.Append(TableHtml(aria, thead, rows.Skip(i).Take(take)));
                i += take; page++; lastCount = take;
                bool last = i >= rows.Count;
                if (last && !string.IsNullOrEmpty(afterLast) && lastCount <= afterFitsBelow) { sb.Append(afterLast); afterLast = null; }
                sb.Append(band(bandText)).Append("</section>");
            } while (i < rows.Count);
            if (!string.IsNullOrEmpty(afterLast))
                sb.Append(open).Append(head(title, null)).Append(afterLast).Append(band(bandText)).Append("</section>");
            return sb.ToString();
        }

        /// <summary>Draws an image for the report: (file, figure {crop, stretch, overlays} or null, longest side in pixels)
        /// to JPEG bytes. The connector plugs in its renderer (System.Drawing); without one the images are left out (the
        /// report test harness).</summary>
        public static Func<string, JsonObject, int, byte[]> RenderImage;
        /// <summary>Where a note about an image that could not be drawn goes (the connector's log).</summary>
        public static Action<string> Note = s => { };

        /// <summary>A JPEG copy of an image (a run's screenshot) at report size, embedded in the report; empty when it is
        /// missing. A renderer that hands back the file as it is (PNG) gets the right type. <paramref name="ar"/>: the
        /// picture's aspect ratio as a data-ar attribute for the page script, empty when it is not known.</summary>
        static string Thumb(string path, int maxSize, string alt, string cls, out string ar)
        {
            ar = "";
            if (RenderImage == null || string.IsNullOrEmpty(path) || !File.Exists(path)) return "";
            try
            {
                var bytes = RenderImage(path, null, maxSize);
                var mime = bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 ? "image/png" : "image/jpeg";
                ar = AspectAttr(bytes);
                return "<img" + (string.IsNullOrEmpty(cls) ? "" : " class=\"" + cls + "\"") + " alt=\"" + H(alt) + "\" src=\"data:" + mime + ";base64," + Convert.ToBase64String(bytes) + "\">";
            }
            catch (Exception ex) { Note("Report: could not read " + path + ": " + ex.Message); return ""; }
        }

        /// <summary>An application figure: an image with shapes drawn on it in image pixels (the regions the job measures),
        /// optionally cropped and contrast-stretched, in its picture box. Null when the image is missing.</summary>
        static string Figure(JsonObject f, out string ar)
        {
            ar = "";
            var path = f.Str("image");
            if (RenderImage == null) return null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) { Note("Report: figure image not found: " + path); return null; }
            try
            {
                var bytes = RenderImage(path, f, 1100);
                ar = AspectAttr(bytes);
                return "<div class=\"pic\"><img alt=\"" + H(f.Str("title") ?? Path.GetFileName(path)) + "\" src=\"data:image/jpeg;base64," + Convert.ToBase64String(bytes) + "\"></div>";
            }
            catch (Exception ex) { Note("Report: figure " + path + ": " + ex.Message); return null; }
        }

        /// <summary>' data-ar="1.333"' for a PNG or JPEG (its width over height, from the header), else empty.</summary>
        static string AspectAttr(byte[] b)
        {
            int w = 0, h = 0;
            if (b.Length > 24 && b[0] == 0x89 && b[1] == 0x50) { w = (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19]; h = (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23]; }
            else if (b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8)
            {
                // the frame header (SOF0..SOF15, not DHT C4, JPG C8 or DAC CC) holds the size
                for (int i = 2; i + 9 < b.Length; )
                {
                    if (b[i] != 0xFF) { i++; continue; }
                    int m = b[i + 1], len = (b[i + 2] << 8) | b[i + 3];
                    if (m >= 0xC0 && m <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC) { h = (b[i + 5] << 8) | b[i + 6]; w = (b[i + 7] << 8) | b[i + 8]; break; }
                    if (m == 0xD8 || m == 0x01 || (m >= 0xD0 && m <= 0xD7)) { i += 2; continue; }
                    i += 2 + len;
                }
            }
            return w > 0 && h > 0 ? " data-ar=\"" + ((double)w / h).ToString("0.###", Inv) + "\"" : "";
        }

        /// <summary>The items in pages of at most <paramref name="max"/>, spread evenly (at 3 a page: 4 = 2 + 2, not 3 + 1;
        /// 5 = 3 + 2).</summary>
        static List<List<T>> Even<T>(List<T> items, int max)
        {
            var pages = new List<List<T>>();
            int count = Math.Max(1, (items.Count + max - 1) / max), per = (items.Count + count - 1) / count;
            for (int i = 0; i < items.Count; i += per) pages.Add(items.Skip(i).Take(per).ToList());
            return pages;
        }

        /// <summary>"a, b and c" with each name after the first in lower case unless it starts with a capitalised word
        /// ("PatMax RedLine", "OK parts").</summary>
        static string ListOf(IEnumerable<string> names)
        {
            var l = names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim())
                         .Select((n, i) => i == 0 || (n.Length > 1 && char.IsUpper(n[1])) || Regex.IsMatch(n, @"^\S*[A-Z]\S*[A-Z]") ? n : char.ToLowerInvariant(n[0]) + n.Substring(1)).ToList();
            return l.Count < 2 ? string.Concat(l) : string.Join(", ", l.Take(l.Count - 1).ToArray()) + " and " + l[l.Count - 1];
        }

        static string Capital(string s) { return string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        static int SetRank(string set) { return set == "train" ? 0 : set == "test" ? 1 : 2; }

        /// <summary>
        /// A reviewed verdict: "pass" when the text starts with OK (or PASS, GOOD), "fail" when it starts with NG (or NOK,
        /// FAIL, BAD), null when it starts with neither. <paramref name="why"/> is the rest ("wrong pick - the taller
        /// part was not found"). OK and NG mean what the job's own OK and NG mean (a good part or a right pick; a bad
        /// part, a wrong pick or none), so a verdict that differs from the job's result is a result the job got wrong.
        /// </summary>
        public static string ReviewState(string text, out string why)
        {
            why = null;
            if (string.IsNullOrWhiteSpace(text)) return null;
            var m = Regex.Match(text.Trim(), @"^(OK|PASS|GOOD|NG|NOK|FAIL|BAD)\b[\s:;,.\-–—]*(.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!m.Success) return null;
            why = m.Groups[2].Value.Trim();
            var v = m.Groups[1].Value.ToUpperInvariant();
            return v == "OK" || v == "PASS" || v == "GOOD" ? "pass" : "fail";
        }

        static string Review(ImageRun r) { string why; return ReviewState(r.Reviewed, out why); }

        /// <summary>The image's OK/NG as the report counts it: the reviewed verdict when a person gave one, else the job's own.</summary>
        static string Final(ImageRun r) { return Review(r) ?? ResultState(r); }

        /// <summary>What a pass/fail label says the job should decide: "pass" (good, ok, pass), "fail" (bad, ng, nok, fail,
        /// reject, defect) or null for other labels (an orientation, a class name).</summary>
        static string LabelExpects(string label)
        {
            var l = (label ?? "").Trim().ToLowerInvariant();
            if (l == "good" || l == "ok" || l == "pass") return "pass";
            if (l == "bad" || l == "ng" || l == "nok" || l == "fail" || l == "reject" || l == "defect" || l == "defective") return "fail";
            return null;
        }

        static string Chip(string state, string unknown)
        {
            return "<span class=\"chip " + (state == "pass" ? "ok" : state == "fail" ? "ng" : "na") + "\">" + (state == "pass" ? "OK" : state == "fail" ? "NG" : unknown) + "</span>";
        }

        /// <summary>Text on one line, cut before <paramref name="max"/> characters with an ellipsis: at the end of a clause
        /// when there is one in the second half, else at a word.</summary>
        static string Clip(string s, int max)
        {
            s = Regex.Replace((s ?? "").Trim(), @"\s+", " ");
            if (s.Length <= max) return s;
            var clause = new[] { "; ", ", ", ") " }.Select(sep => s.LastIndexOf(sep, max - 2, StringComparison.Ordinal)).Max();
            if (clause > max / 2) return s.Substring(0, s[clause] == ')' ? clause + 1 : clause) + "…";
            var cut = s.LastIndexOf(' ', max - 1);
            return s.Substring(0, cut > max / 2 ? cut : max - 1).TrimEnd(',', ';', ':', ' ', '-') + "…";
        }

        /// <summary>A text result that is the job's own line on what it found (Result_Details, Result_PickDetails,
        /// ...Banner, ...Text, ...Message, ...Summary, ...Description; the word capitalised, so Result_Context is not one):
        /// the image's description when it is recorded.</summary>
        static bool IsDetailsName(string name)
        {
            return Regex.IsMatch(name ?? "", @"^Result_\w*?(Details?|Banner|Text|Message|Summary|Description)$");
        }

        /// <summary>The results the report summarises (the description line and the statistics): application.key_results
        /// when given, else every Result_* the runs recorded except a details line, in sheet order, at most 6. Never
        /// Result_Pass (the OK / NG chips and counts show it) or a Speed_ cell (the time has its own place).</summary>
        static List<string> KeyResults(IList<ImageRun> runs, Dictionary<string, int> order, JsonObject app)
        {
            var recorded = runs.SelectMany(r => r.Results.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                               .Where(k => !k.Equals("Result_Pass", StringComparison.OrdinalIgnoreCase) && !k.StartsWith("Speed_", StringComparison.OrdinalIgnoreCase)).ToList();
            var given = (app.Arr("key_results") ?? new List<object>()).Select(Json.AsString)
                .Select(k => recorded.FirstOrDefault(x => string.Equals(x, k, StringComparison.OrdinalIgnoreCase))).Where(k => k != null).Distinct().ToList();
            if (given.Count > 0) return given.Take(8).ToList();
            return recorded.Where(k => k.StartsWith("Result_", StringComparison.OrdinalIgnoreCase) && !IsDetailsName(k))
                           .OrderBy(k => order.ContainsKey(k) ? order[k] : int.MaxValue).Take(6).ToList();
        }

        /// <summary>One line on what the job found on an image: the description given for it, else the job's own details
        /// line when it was recorded, else its key results with their labels and units in sheet order ("Rings found 24,
        /// Gaps 0").</summary>
        static string Describe(ImageRun r, List<string> keys, Func<string, string> label, Func<string, string> unit)
        {
            if (!string.IsNullOrWhiteSpace(r.Description)) return Clip(r.Description, 200);
            foreach (var kv in r.Results)
            {
                double d;
                var v = (kv.Value ?? "").Trim();
                if (IsDetailsName(kv.Key) && v.Length > 0 && !v.StartsWith("#ERR", StringComparison.OrdinalIgnoreCase) &&
                    !double.TryParse(v, NumberStyles.Float, Inv, out d)) return Clip(v, 200);
            }
            var parts = new List<string>();
            foreach (var k in keys)
            {
                string v;
                if (!r.Results.TryGetValue(k, out v) || string.IsNullOrWhiteSpace(v)) continue;
                var u = v.StartsWith("#ERR", StringComparison.OrdinalIgnoreCase) ? "" : unit(k);
                parts.Add(label(k) + " " + Num(v) + (u.Length > 0 ? " " + u : ""));
                if (parts.Count == 4) break;
            }
            return parts.Count == 0 ? null : Clip(string.Join(", ", parts.ToArray()), 200);
        }

        /// <summary>One image on a results page: the run's screenshot (the job's own graphics) as large as the page allows,
        /// its number, OK/NG (as reviewed), file name, time, the line on what the job found and the reviewed verdict.</summary>
        static string Shot(ImageRun r, int no, int perPage, string description)
        {
            string why;
            var rev = ReviewState(r.Reviewed, out why);
            var job = ResultState(r);
            string ar;
            var img = Thumb(r.ScreenshotPath, perPage == 1 ? 1800 : perPage == 2 ? 1300 : 900, r.Name, "", out ar);
            var sb = new StringBuilder("<figure class=\"shot\"" + ar + "><div class=\"pic\">");
            sb.Append(img.Length > 0 ? img : "<span class=\"noshot\">No screenshot recorded</span>");
            sb.Append("</div><figcaption><div class=\"cap\"><b class=\"no\">#").Append(no).Append("</b>").Append(Chip(rev ?? job, "Not reported"));
            if (rev != null) sb.Append("<span class=\"chip rev\">Reviewed</span>");
            sb.Append("<span class=\"fname\">").Append(H(r.Name)).Append("</span>");
            if (!string.IsNullOrEmpty(r.Label)) sb.Append("<span class=\"lab\">label ").Append(H(r.Label)).Append("</span>");
            string ms;
            if (r.Results.TryGetValue("Speed_TotalMs", out ms) && Ms(ms) != "Not reported") sb.Append("<span class=\"ms\">").Append(H(Ms(ms))).Append("</span>");
            sb.Append("</div>");
            if (!string.IsNullOrEmpty(description)) sb.Append("<p class=\"desc\">").Append(H(description)).Append("</p>");
            if (rev != null)
                sb.Append("<p class=\"review ").Append(rev == "pass" ? "ok" : "ng").Append("\"><b>Reviewed ").Append(rev == "pass" ? "OK" : "NG").Append(why.Length > 0 ? ":" : "").Append("</b> ")
                  .Append(H(Clip(why, 160)))
                  .Append(job == "unknown" ? "" : rev == job ? " (as the job decided)" : " (the job returned " + (job == "pass" ? "OK" : "NG") + ")").Append("</p>");
            return sb.Append("</figcaption></figure>").ToString();
        }

        static string Stat(double d)
        {
            return Math.Abs(d - Math.Round(d)) < 1e-9 ? d.ToString("0", Inv) : Math.Abs(d) >= 100 ? d.ToString("0.#", Inv) : d.ToString("0.##", Inv);
        }

        /// <summary>
        /// The statistics card of one image set: OK / NG as reviewed (and the job's own counts when a review changed one),
        /// min / mean / max of the key results and the inspection time (a text result: how often each value came), and the
        /// images that need a look: a result changed on review, a decision against the image's label, NG where no label
        /// says what to expect, #ERR in a result, no OK/NG reported, over the job's time limit.
        /// </summary>
        static string StatCard(string set, bool otherSets, List<ImageRun> items, List<string> keys, Func<string, string> label, Func<string, string> unit,
                               Dictionary<ImageRun, int> number, double limit)
        {
            // data-kind / data-name / data-one: what a page of these cards is called (FitScript titleFor)
            var setName = set == "train" ? "training set" : set == "test" ? "test set" : otherSets ? "other images" : null;
            var sb = new StringBuilder("<div class=\"stat\" data-kind=\"" + (setName == null ? "Image statistics" : "Image set statistics\" data-name=\"" + setName + "\" data-one=\"" + Capital(setName) + " statistics") + "\">");
            sb.Append("<span class=\"eyebrow\">").Append(set == "train" ? "Training set · developed on these" : set == "test" ? "Test set · held back from tuning" : otherSets ? "Other images" : "Images tested").Append("</span>");
            sb.Append("<h3>").Append(items.Count).Append(set == "train" ? " training image" : set == "test" ? " test image" : otherSets ? " other image" : " image").Append(items.Count == 1 ? "" : "s").Append("</h3><div class=\"rule\"></div>");
            int ok = items.Count(r => Final(r) == "pass"), ng = items.Count(r => Final(r) == "fail");
            sb.Append("<div class=\"counts\"><div><b class=\"ok\">").Append(ok).Append("</b><span>OK</span></div><div><b class=\"ng\">").Append(ng).Append("</b><span>NG</span></div>");
            if (items.Count - ok - ng > 0) sb.Append("<div><b>").Append(items.Count - ok - ng).Append("</b><span>not reported</span></div>");
            sb.Append("</div>");
            var reviewed = items.Where(r => Review(r) != null).ToList();
            if (reviewed.Count > 0)
            {
                int changed = reviewed.Count(r => Review(r) != ResultState(r));
                sb.Append("<p class=\"small\">Reviewed by a person: ").Append(reviewed.Count).Append(reviewed.Count == 1 ? " image" : " images")
                  .Append(changed > 0 ? ", " + changed + " changed. The job's own result: " + items.Count(r => ResultState(r) == "pass") + " OK, " + items.Count(r => ResultState(r) == "fail") + " NG."
                                      : ", all as the job decided.").Append("</p>");
            }

            var rows = new StringBuilder();
            foreach (var k in keys)
            {
                var raw = items.Select(r => { string v; return r.Results.TryGetValue(k, out v) ? (v ?? "").Trim() : ""; })
                               .Where(v => v.Length > 0 && !v.StartsWith("#ERR", StringComparison.OrdinalIgnoreCase)).ToList();
                if (raw.Count == 0) continue;
                var nums = new List<double>();
                foreach (var v in raw) { double d; if (double.TryParse(v, NumberStyles.Float, Inv, out d) && !double.IsNaN(d) && !double.IsInfinity(d)) nums.Add(d); }
                var u = unit(k);
                var name = H(label(k)) + (u.Length > 0 ? " <span class=\"u\">" + H(u) + "</span>" : "");
                if (nums.Count > 0)
                    rows.Append("<tr><td>").Append(name).Append("</td><td class=\"num\">").Append(Stat(nums.Min())).Append("</td><td class=\"num\">").Append(Stat(nums.Average()))
                        .Append("</td><td class=\"num\">").Append(Stat(nums.Max())).Append("</td></tr>");
                else
                {
                    var counts = raw.GroupBy(v => v, StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x.Count()).ToList();
                    if (counts.Count <= 4)
                        rows.Append("<tr><td>").Append(name).Append("</td><td class=\"txt\" colspan=\"3\">")
                            .Append(H(string.Join("  ·  ", counts.Select(x => x.Key + " " + x.Count()).ToArray()))).Append("</td></tr>");
                }
            }
            var t = items.Select(r => { string v; return r.Results.TryGetValue("Speed_TotalMs", out v) ? Json.AsDouble(v, double.NaN) : double.NaN; })
                         .Where(x => !double.IsNaN(x) && !double.IsInfinity(x) && x >= 0).ToList();
            if (t.Count > 0)
                rows.Append("<tr class=\"time\"><td>Inspection time <span class=\"u\">ms</span></td><td class=\"num\">").Append(t.Min().ToString("0", Inv)).Append("</td><td class=\"num\">")
                    .Append(t.Average().ToString("0.#", Inv)).Append("</td><td class=\"num\">").Append(t.Max().ToString("0", Inv)).Append("</td></tr>");
            if (rows.Length > 0)
                sb.Append("<div class=\"table-scroll\" role=\"region\" aria-label=\"Statistics\" tabindex=\"0\"><table class=\"data\"><thead><tr><th>Result</th><th>Min</th><th>Mean</th><th>Max</th></tr></thead><tbody>")
                  .Append(rows).Append("</tbody></table></div>");

            var flags = Flagged(items, number, limit);
            if (flags.Count > 0)
            {
                sb.Append("<div class=\"flags\"><span class=\"eyebrow\">Flagged</span><ul>");
                foreach (var f in flags.Take(5)) sb.Append("<li>").Append(f).Append("</li>");
                if (flags.Count > 5) sb.Append("<li class=\"more\">and ").Append(flags.Count - 5).Append(" more (see their pages)</li>");
                sb.Append("</ul></div>");
            }
            else sb.Append("<p class=\"small\">Nothing flagged: ").Append(items.Any(r => LabelExpects(r.Label) != null) ? "every OK and NG as the image's label says" : "no NG")
                   .Append(", no #ERR in a result").Append(limit > 0 ? ", every image inside the " + limit.ToString("0", Inv) + " ms limit" : "").Append(".</p>");
            return sb.Append("</div>").ToString();
        }

        /// <summary>A training image worth showing next to the test images: its result changed on review, an OK or NG
        /// against its label, NG where no label says what to expect, #ERR in a result, no OK/NG, or over the time limit
        /// (the reasons a statistics card flags an image).</summary>
        static bool NeedsLook(ImageRun r, double limit)
        {
            if (Review(r) != null) return Review(r) != ResultState(r);
            var expects = LabelExpects(r.Label);
            if (expects != null && ResultState(r) != "unknown" && ResultState(r) != expects) return true;
            if (expects == null && ResultState(r) == "fail") return true;
            if (ResultState(r) == "unknown") return true;
            if (r.Results.Any(kv => kv.Key.StartsWith("Result_", StringComparison.OrdinalIgnoreCase) && (kv.Value ?? "").Trim().StartsWith("#ERR", StringComparison.OrdinalIgnoreCase))) return true;
            string v;
            return limit > 0 && r.Results.TryGetValue("Speed_TotalMs", out v) && Json.AsDouble(v, double.NaN) > limit;
        }

        /// <summary>The flagged lines of a statistics card (HTML): one per result changed on review (with the reason), then
        /// one per kind of problem with the image numbers.</summary>
        static List<string> Flagged(List<ImageRun> items, Dictionary<ImageRun, int> number, double limit)
        {
            var lines = new List<string>();
            Func<ImageRun, string> no = r => number.ContainsKey(r) ? "#" + number[r] : H(r.Name);
            foreach (var r in items.Where(x => Review(x) != null && Review(x) != ResultState(x)))
            {
                string why;
                var rev = ReviewState(r.Reviewed, out why);
                var job = ResultState(r);
                lines.Add("<b class=\"no\">" + no(r) + "</b> " + (rev == "pass" ? "OK" : "NG") + " on review" +
                          (job == "unknown" ? "" : " (the job returned " + (job == "pass" ? "OK" : "NG") + ")") + (why.Length > 0 ? ": " + H(Clip(why, 90)) : ""));
            }
            var plain = items.Where(x => Review(x) == null).ToList();
            Action<string, IEnumerable<string>> group = (what, nos) =>
            {
                var l = nos.ToList();
                if (l.Count > 0) lines.Add("<b>" + H(what) + "</b> " + string.Join(", ", (l.Count > 12 ? l.Take(12).Concat(new[] { "+" + (l.Count - 12) }) : l).ToArray()));
            };
            group("Against the label:", plain.Where(r => LabelExpects(r.Label) != null && ResultState(r) != "unknown" && ResultState(r) != LabelExpects(r.Label))
                                            .Select(r => no(r) + " (" + H(r.Label) + ", " + (ResultState(r) == "pass" ? "OK" : "NG") + ")"));
            group("NG:", plain.Where(r => LabelExpects(r.Label) == null && ResultState(r) == "fail").Select(no));
            group("#ERR in a result:", items.Where(r => r.Results.Any(kv => kv.Key.StartsWith("Result_", StringComparison.OrdinalIgnoreCase) &&
                                                                         (kv.Value ?? "").Trim().StartsWith("#ERR", StringComparison.OrdinalIgnoreCase))).Select(no));
            group("No OK/NG reported:", plain.Where(r => ResultState(r) == "unknown").Select(no));
            if (limit > 0)
                group("Over the " + limit.ToString("0", Inv) + " ms limit:", items.Select(r => { string v; return new { r, ms = r.Results.TryGetValue("Speed_TotalMs", out v) ? Json.AsDouble(v, double.NaN) : double.NaN }; })
                                                                   .Where(x => !double.IsNaN(x.ms) && x.ms > limit).Select(x => no(x.r) + " (" + x.ms.ToString("0", Inv) + " ms)"));
            return lines;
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
                int p = on.Count(r => Final(r) == "pass"), f = on.Count(r => Final(r) == "fail");
                int changed = on.Count(r => Review(r) != null && Review(r) != ResultState(r));
                list.Add(Json.Obj("title", test.Count > 0 ? "Held-back test images" : "Test images",
                                  "text", on.Count + " image(s) " + (test.Count > 0 ? "the job was never tuned on" : "run through the finished job") + ": " + p + " OK, " + f + " NG" +
                                          (on.Count - p - f > 0 ? ", " + (on.Count - p - f) + " not reported" : "") +
                                          (changed > 0 ? " (" + changed + " changed when a person reviewed the result)" : "") + "."));
            }
            if (times.Count > 0)
                list.Add(Json.Obj("title", "Inside " + Math.Ceiling(times.Max() / 10) * 10 + " ms", "text",
                                  "Average total inspection time " + times.Average().ToString("0", Inv) + " ms, slowest " + times.Max().ToString("0", Inv) + " ms, measured in Vision Suite on " + times.Count + " image(s)."));
            var funcs = cells.SelectMany(c => c.Functions()).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            list.Add(Json.Obj("title", "Standard Cognex tools", "text", cells.Count + " cells, " + funcs + " In-Sight functions, built and " + (signed ? "signed" : "saved") + " by In-Sight Vision Suite. The design file rebuilds it from scratch."));
            return list;
        }

        /// <summary>A result's label: the text left of it. One label over several results in a row ("Glue %  /  emptiest
        /// slice %  /  gap run  (first part)" left of three cells) gives each result its own part, in column order.</summary>
        static string Label(Sheet sheet, List<Cell> named, string k)
        {
            var c = named.FirstOrDefault(x => x.Name.Equals(k, StringComparison.OrdinalIgnoreCase));
            var t = c == null ? "" : TextLeftOf(sheet, c);
            if (t.Length == 0) t = k.Substring(k.IndexOf('_') + 1);
            if (Regex.IsMatch(t, @"^\d+\.\s")) t = t.Substring(t.IndexOf(' ') + 1);
            var paren = t.IndexOf("  (", StringComparison.Ordinal);
            if (paren > 0) t = t.Substring(0, paren);
            var parts = Regex.Split(t, @"\s+/\s+").Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (c != null && parts.Count > 1)
            {
                // the results in this row from the first one right of the label up to the next text
                int start = c.Col;
                while (start > 0 && !(sheet.Get(CellAddr.Format(start - 1, c.Row)) ?? c).IsText) start--;
                var row = named.Where(x => x.Row == c.Row && x.Col >= start && !x.IsText).OrderBy(x => x.Col).ToList();
                int index = row.IndexOf(c);
                if (row.Count == parts.Count && index >= 0) return Capital(parts[index]);
            }
            return t;
        }

        /// <summary>One section of the sheet, as a step card shows it: STEP number, name, the Cognex tool (the bar's
        /// bracket), and up to a few lines (label + what it does).</summary>
        sealed class WalkStep
        {
            public string Number, Name, Tool, What;
            public bool IsTable, IsSettings, IsSpeed, IsResults;
            public int Rows;
            public List<string[]> Lines = new List<string[]>();
        }

        /// <summary>One entry per coloured section bar, described from what is under it.</summary>
        static List<WalkStep> Walkthrough(Sheet sheet, List<Cell> cells)
        {
            var list = new List<WalkStep>();
            var sections = cells.Where(IsSection).OrderBy(c => c.Row).ThenBy(c => c.Col).ToList();
            Func<Cell, bool> fullWidth = sec => sec.Col < 11 && !sections.Any(x => x.Row == sec.Row && x.Col >= 11) &&
                                               cells.Any(c => c.Row == sec.Row && c.Col >= 11 && (c.Style.Contains("rgba(255,204,0") || c.Style.Contains("rgba(255,242,0")));
            foreach (var sec in sections)
            {
                bool right = sec.Col >= 11, full = fullWidth(sec);
                var nextRow = sections.Where(x => x.Row > sec.Row && (full || fullWidth(x) || (x.Col >= 11) == right)).Select(x => x.Row).DefaultIfEmpty(CellAddr.MaxRows).Min();
                var block = cells.Where(c => c.Row > sec.Row && c.Row < nextRow && (full || (right ? c.Col >= 11 : c.Col < 11))).ToList();
                var w = new WalkStep();
                var text = Regex.Replace(sec.Expression.Substring(1), @"\s+", " ").Trim();
                var m = Regex.Match(text, @"^STEP\s+(\d+)\s*-\s*(.*)$", RegexOptions.IgnoreCase);
                if (m.Success) { w.Number = m.Groups[1].Value; text = m.Groups[2].Value.Trim(); }
                var br = Regex.Match(text, @"^(.*?)\s*\(([^()]*)\)\s*$");
                if (br.Success && br.Groups[1].Value.Length > 0) { w.Name = Sentence(br.Groups[1].Value); w.Tool = br.Groups[2].Value.Trim(); }
                else w.Name = Sentence(text);
                var heads = block.Where(c => c.IsText && c.Style.Contains("rgba(64,64,64")).OrderBy(c => c.Col).ToList();
                // the controls an operator uses (a build switch, ...OnBuild, is the connector's own)
                var controls = block.Where(c => Regex.IsMatch(c.Expression, @"^\s*(Edit\w*|CheckBox|Button|ListBox)\s*\(", RegexOptions.IgnoreCase) &&
                                                !c.Name.EndsWith("OnBuild", StringComparison.OrdinalIgnoreCase)).ToList();
                var namedHere = block.Where(c => c.Name.Length > 0 && !c.Name.StartsWith("Setting", StringComparison.OrdinalIgnoreCase)).ToList();
                if (heads.Count > 2)
                {
                    w.IsTable = true;
                    w.Rows = block.Where(c => c.Row > heads[0].Row && !c.IsText).Select(c => c.Row).Distinct().Count();
                }
                else if (controls.Count > 0 && Regex.IsMatch(text, @"SETTING", RegexOptions.IgnoreCase))
                {
                    w.IsSettings = true;
                    w.What = controls.Count + (controls.Count == 1 ? " control" : " controls") + " a person can change in Vision Suite.";
                }
                else if (namedHere.Count > 0 && block.All(c => c.IsText || c.Name.Length > 0 || c.Col >= 11))
                {
                    w.IsSpeed = Regex.IsMatch(text, @"^SPEED", RegexOptions.IgnoreCase) || namedHere.All(c => c.Name.StartsWith("Speed", StringComparison.OrdinalIgnoreCase));
                    w.IsResults = !w.IsSpeed;
                    foreach (var output in namedHere.Where(c => !c.Name.StartsWith("Speed", StringComparison.OrdinalIgnoreCase)).Take(8))
                        w.Lines.Add(new[] { TextLeftOf(sheet, output).Length > 0 ? TextLeftOf(sheet, output) : output.Name, null });
                }
                else
                {
                    // the tool rows: the label in column B (bold) and the note written next to the formula
                    foreach (var lab in block.Where(c => c.Col == 1 && c.IsText && c.Style.Contains("bold")).OrderBy(c => c.Row))
                    {
                        var label = lab.Expression.Substring(1).Trim();
                        // the "trained? (1 = yes)" checks and the region's own Show box say nothing about the step
                        if (label.Length == 0 || Regex.IsMatch(label, @"\?\s*(\(.*\))?$") || label.StartsWith("Show on the image", StringComparison.OrdinalIgnoreCase)) continue;
                        var note = cells.Where(c => c.Row == lab.Row && c.Col > 2 && c.Col < 11 && c.IsText && c.Expression.Length > 1).Select(c => c.Expression.Substring(1)).FirstOrDefault();
                        w.Lines.Add(new[] { label, string.IsNullOrEmpty(note) ? null : Clip(FirstSentence(note), 150) });
                    }
                    if (w.Lines.Count == 0)
                    {
                        var n = block.Count(c => !c.IsText && c.Expression.Length > 0);
                        if (n > 0) w.What = n + " working cells (no need to edit).";
                    }
                }
                list.Add(w);
            }
            return list;
        }

        /// <summary>
        /// The job's steps in plain English, each [bold name or null, text]: application.how_it_works when Claude wrote
        /// them (strings, or {title, text}); else the sheet's own "How it works:" note (the layout's notes rows), one
        /// sentence a step, a "NO GLUE = under 8 % glue in the band." rule as its name and the rule; else the numbered
        /// STEP sections in number order, each with what its first working tool does. The settings, the speed and the
        /// unnumbered helper sections and tables ("engine room") are not steps.
        /// </summary>
        static List<string[]> HowItWorks(JsonObject app, List<Cell> cells, List<WalkStep> walk)
        {
            var list = new List<string[]>();
            foreach (var x in app.Arr("how_it_works") ?? new List<object>())
            {
                var o = x as JsonObject;
                var text = ((o != null ? o.Str("text") : Json.AsString(x)) ?? "").Trim();
                var title = o == null || string.IsNullOrWhiteSpace(o.Str("title")) ? null : o.Str("title").Trim();
                if (text.Length > 0 || title != null) list.Add(new[] { title, text });
            }
            if (list.Count > 0) return list;
            var note = cells.Where(c => c.Row < 6 && c.IsText && Regex.IsMatch(c.Expression, @"^'\s*How it works\s*:", RegexOptions.IgnoreCase))
                            .Select(c => Regex.Replace(c.Expression.Substring(1), @"^\s*How it works\s*:\s*", "", RegexOptions.IgnoreCase)).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(note))
            {
                // the layout's notes separate sentences with two spaces
                var parts = Regex.Split(note.Trim(), @"(?<=[.!?])\s{2,}");
                if (parts.Length < 2) parts = Regex.Split(note.Trim(), @"(?<=[.!?])\s+(?=[A-Z])");
                foreach (var p in parts.Select(p => Regex.Replace(p, @"\s+", " ").Trim()).Where(p => p.Length > 0))
                {
                    var rule = Regex.Match(p, @"^([^=,]{2,24}?)\s*=\s*([^=]+)$");
                    list.Add(rule.Success ? new[] { rule.Groups[1].Value.Trim(), Capital(rule.Groups[2].Value.Trim()) } : new[] { null, p });
                }
                if (list.Count > 0) return list;
            }
            foreach (var w in walk.Where(w => w.Number != null && !w.IsSettings && !w.IsSpeed).OrderBy(w => int.Parse(w.Number, Inv)))
            {
                // what the step does: the note of its first working tool, not the training region or pattern
                var line = w.Lines.FirstOrDefault(l => l[1] != null && !l[0].StartsWith("Training", StringComparison.OrdinalIgnoreCase) &&
                                                       !l[1].StartsWith("Taught", StringComparison.OrdinalIgnoreCase));
                list.Add(new[] { Clip(w.Name, 70), line != null ? line[1] : "" });
            }
            return list;
        }

        /// <summary>A section bar's capitals as a sentence ("FIND THE TOP PARTS" -> "Find the top parts"), keeping the
        /// words that are capitals on purpose (UP, DOWN, PICK, AI, X / Y, TIP_L, names with digits) and mixed-case names.</summary>
        static string Sentence(string caps)
        {
            var keep = new HashSet<string>(new[] { "UP", "DOWN", "PICK", "AI", "PLC", "HMI", "CSV", "FTP", "TCP", "ID", "OCR", "LED", "OK", "NG",
                                                   "PASS", "FAIL", "X", "Y", "ROI", "IO", "RGB", "UV", "QR" }, StringComparer.Ordinal);
            var words = Regex.Replace(caps ?? "", @"\s+", " ").Trim().Split(' ');
            for (int i = 0; i < words.Length; i++)
            {
                var core = words[i].Trim(',', ':', ';', '.', '(', ')', '/', '"', '\'');
                if (core.Length == 0 || keep.Contains(core) || Regex.IsMatch(core, @"\d|_") || core != core.ToUpperInvariant() || core == core.ToLowerInvariant()) continue;
                words[i] = words[i].ToLowerInvariant();
            }
            var s = string.Join(" ", words);
            return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;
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
