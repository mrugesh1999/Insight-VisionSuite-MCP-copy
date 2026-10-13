using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    /// <summary>The reference library (cameras, lenses, lights, wiring, communications, validation, the spreadsheet
    /// playbook and function catalogue) and the optics calculator.</summary>
    public sealed partial class Toolbox
    {
        private void RegisterReferenceTools(McpServer server)
        {
            server.Tools.Add(new ToolDef
            {
                Name = "camera_reference",
                Title = "Camera & topic reference",
                Description =
                    "Curated Cognex reference card for a camera model or family (IS3905M, 3800, L38 ...): models with sensor resolution, pixel size, " +
                    "frame rate, lens options and FOV tables, integrated lights, I/O and wiring pin-outs, power, protocols, Edge AI licensing, accessories " +
                    "and job-design notes - with the source documents and their dates. Also topics: lighting, lenses-optics, accessories, communications, " +
                    "validation, vision-suite-tools, product-guide, spreadsheet-playbook (how an expert solves each application type: tools, regions, " +
                    "filters, fixturing, speed), function-catalog (every In-Sight 26.2 function by category), events-registers (events, registers, " +
                    "timers and counters: patterns P01-P15, one section each). topic='list' lists them; topic='library' " +
                    "shows the document library (manuals installed with In-Sight, the user's folders, cloud-only and unreadable files). Read the card for " +
                    "the chosen camera before designing a job; check online (cognex.com, support.cognex.com) when a newer document may exist.",
                InputSchema = S.Object(S.Props(
                    "topic", S.Str("A camera model (IS3905M), a family (is3900, 3800, l38) or a topic id; 'list' for all; 'library' for the document library."),
                    "section", S.Str("Only this section, e.g. 'I/O and wiring', 'Optics', 'Models' (default: the whole card)."),
                    "max_chars", S.Int("Maximum characters (default 16000).", 1000, 100000)), "topic"),
                Handler = CameraReference
            });
            server.Tools.Add(new ToolDef
            {
                Name = "search_reference",
                Title = "Search reference library",
                Description =
                    "Full-text search of the reference cards, the manuals installed with In-Sight (reference manuals and quick references per camera " +
                    "family - the same on every PC with that version) and the user's own Cognex documents (datasheets, manuals, lighting and lens " +
                    "catalogues, I/O, PLC and FTP guides - by default the 'Helpful Resources' folder in Documents/OneDrive; PDF, Word, text). Indexed on " +
                    "this PC and kept current when files change; newer versions of a document rank above older ones. Returns short passages with their " +
                    "source and an id for read_reference. Use it for wiring, pin-outs, cable part numbers, protocol set-up, lens and light choice, specs.",
                InputSchema = S.Object(S.Props(
                    "query", S.Str("Words, e.g. 'breakout cable pinout trigger input', 'EtherNet/IP assembly', 'ring light red 625'."),
                    "camera", S.Str("Prefer documents for this camera / family (e.g. IS3905M)."),
                    "limit", S.Int("Maximum passages (default 8).", 1, 30)), "query"),
                Handler = SearchReference
            });
            server.Tools.Add(new ToolDef
            {
                Name = "read_reference",
                Title = "Read reference passage",
                Description = "The full text of a passage found by search_reference (its id), plus the passages that follow it.",
                InputSchema = S.Object(S.Props("id", S.Str("Passage id from search_reference, e.g. 'doc:1a2b3c4d5e#12' or 'card:is3800#4'.")), "id"),
                Handler = ReadReference
            });
            server.Tools.Add(new ToolDef
            {
                Name = "optics_calculator",
                Title = "Optics calculator",
                Description =
                    "Lens, working distance and resolution for a camera model from its sensor data: give the field of view (or the part size + margin) " +
                    "and either the working distance or the focal length; it returns the field of view, mm per pixel, pixels across the smallest feature, " +
                    "the working distance for each standard / offered focal length (using Cognex FOV tables where the manuals give them) and checks " +
                    "against rules of thumb (presence, gauging, OCR, 1D/2D codes). Use it for the proposed system in feasibility reports.",
                InputSchema = S.Object(S.Props(
                    "camera", S.Str("Camera model, e.g. IS3905M."),
                    "fov_mm", S.Array(Json.Obj("type", "number"), "Required field of view [width, height] in mm (height optional)."),
                    "part_mm", S.Array(Json.Obj("type", "number"), "Part size [width, height] in mm, instead of fov_mm (a margin is added)."),
                    "margin_pct", S.Num("Margin around the part in % (default 20)."),
                    "working_distance_mm", S.Num("Distance from the lens to the part, if fixed by the machine."),
                    "focal_mm", S.Num("Lens focal length, if already chosen."),
                    "min_feature_mm", S.Num("Smallest feature or defect to detect / tolerance to measure, in mm."),
                    "application", S.Enum("What the feature is used for (rule of thumb for pixels per feature).", "presence", "gauging", "ocr", "barcode_1d", "datamatrix", "defect")), "camera"),
                Handler = OpticsCalculator
            });
            server.Tools.Add(new ToolDef
            {
                Name = "report_issue",
                Title = "Report a connector issue",
                ReadOnly = false,
                Description =
                    "Writes a connector problem to the local issue log (%LOCALAPPDATA%\\ISVS-MCP\\issues.md) for the connector's developers: what you called, " +
                    "the exact error, the root cause you suspect and the workaround you used. Use it when a tool fails in a way that looks like a connector bug " +
                    "(not a design mistake) - instead of trying to find, clone or edit the connector's source code, which you cannot change from the chat.",
                InputSchema = S.Object(S.Props(
                    "title", S.Str("One line, e.g. 'Save Job As menu item not found after verify'."),
                    "tool", S.Str("The tool and the key arguments."),
                    "error", S.Str("The exact error text."),
                    "cause", S.Str("Suspected root cause."),
                    "workaround", S.Str("What you did instead.")), "title", "error"),
                Handler = ReportIssue
            });
        }

        // ------------------------------------------------------------------ handlers

        private ToolResult CameraReference(JsonObject args)
        {
            var topic = (args.Str("topic") ?? "").Trim();
            int max = Json.AsInt(args["max_chars"] ?? 16000, 16000);
            if (topic.Length == 0 || topic == "list")
            {
                var sb = new StringBuilder("Reference cards (camera_reference topic=<id>):\n");
                foreach (var c in Reference.Cards) sb.AppendLine("- " + c.Id + ": " + c.Title + (string.IsNullOrEmpty(c.Covers) ? "" : " - " + Clip(c.Covers, 140)));
                sb.AppendLine("Camera data: " + Reference.Cameras.Count + " models, " + Reference.Lenses.Count + " lenses, " + Reference.FovTables.Count + " FOV tables.");
                sb.AppendLine(Reference.LibrarySummary());
                return new ToolResult().Text(sb.ToString().TrimEnd());
            }
            if (string.Equals(topic, "library", StringComparison.OrdinalIgnoreCase))
            {
                Reference.StartIndex(Cfg, Install);
                Reference.WaitForIndex(25000);
                var lib = Reference.LibraryStatus();
                if (Reference.Building) lib = "(Still indexing - " + Reference.IndexStatus + ".)\n" + lib;
                return new ToolResult().Text(lib);
            }
            var card = Reference.FindCard(topic);
            if (card == null) throw new ToolException("No reference card for '" + topic + "'. Cards: " + string.Join(", ", Reference.Cards.Select(c => c.Id).ToArray()) + ". Or use search_reference.");
            var text = new StringBuilder();
            var cam = Reference.Camera(topic);
            if (cam != null)
                text.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} ({1}): {2} x {3} px{4}{5}{6}{7}, {8}, Edge AI: {9}{10}",
                    cam.Model, cam.Family, cam.Width, cam.Height, cam.Megapixels > 0 ? ", " + cam.Megapixels.ToString("0.#", CultureInfo.InvariantCulture) + " MP" : "",
                    cam.PixelUm > 0 ? ", " + cam.PixelUm.ToString("0.##", CultureInfo.InvariantCulture) + " um pixels" : "",
                    cam.SensorWidthMm > 0 ? ", sensor " + cam.SensorWidthMm.ToString("0.0", CultureInfo.InvariantCulture) + " x " + cam.SensorHeightMm.ToString("0.0", CultureInfo.InvariantCulture) + " mm" : "",
                    cam.MaxFps > 0 ? ", up to " + cam.MaxFps.ToString("0", CultureInfo.InvariantCulture) + " fps" : "",
                    cam.Color ? "colour" : "mono", cam.EdgeAi ?? "?", string.IsNullOrEmpty(cam.Notes) ? "" : ". " + cam.Notes)).AppendLine();
            var section = args.Str("section");
            if (!string.IsNullOrEmpty(section))
            {
                var hits = card.Sections.Where(s => s.Key.IndexOf(section, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (hits.Count == 0) throw new ToolException("Card '" + card.Id + "' has no section like '" + section + "'. Sections: " + string.Join("; ", card.Sections.Select(s => s.Key).ToArray()));
                foreach (var h in hits) text.AppendLine("## " + h.Key).AppendLine(h.Value).AppendLine();
            }
            else text.AppendLine("# " + card.Title).AppendLine(card.Text);
            var docs = Reference.Documents.Where(d => d.Family == card.Id && !d.Superseded).OrderByDescending(d => d.Installed).ThenByDescending(d => d.Date).Take(12).ToList();
            if (docs.Count > 0)
            {
                text.AppendLine().AppendLine("Documents on this PC for " + card.Id + " (search_reference finds passages in them):");
                foreach (var d in docs) text.AppendLine("- " + d.Rel + " (" + d.Date.ToString("yyyy-MM") + (d.Installed ? ", installed with In-Sight" : "") + ")");
            }
            if (!string.IsNullOrEmpty(card.Sources)) text.AppendLine().AppendLine("Card sources: " + card.Sources);
            var s2 = text.ToString().TrimEnd();
            if (s2.Length > max) s2 = s2.Substring(0, max) + "\n… (truncated; ask for a section, e.g. section='I/O')";
            return new ToolResult().Text(s2);
        }

        private ToolResult SearchReference(JsonObject args)
        {
            Reference.StartIndex(Cfg, Install);
            Reference.WaitForIndex(25000);
            var hits = Reference.Search(args.Str("query"), args.Str("camera"), Json.AsInt(args["limit"] ?? 8, 8), true);
            var sb = new StringBuilder();
            if (Reference.Building) sb.AppendLine("(The document index is still being built - " + Reference.IndexStatus + "; results so far cover the reference cards.)");
            if (hits.Count == 0)
            {
                sb.AppendLine("Nothing matched. Try other words, or camera_reference topic='list'.");
                return new ToolResult().Text(sb.Append(Reference.LibrarySummary()).ToString());
            }
            foreach (var h in hits)
            {
                var p = h.Passage;
                sb.AppendLine("[" + p.Id + "] " + p.Title + (p.Curated ? "" : "  (" + p.Source + ", " + p.Date.ToString("yyyy-MM") + (p.Superseded ? ", OLDER VERSION" : "") + ")"));
                sb.AppendLine("  " + h.Snippet);
            }
            sb.AppendLine("read_reference id=<id> gives the full passage.");
            sb.Append(Reference.LibrarySummary());
            return new ToolResult().Text(sb.ToString());
        }

        private ToolResult ReadReference(JsonObject args)
        {
            Reference.StartIndex(Cfg, Install);
            Reference.WaitForIndex(25000);
            List<RefPassage> next;
            var p = Reference.Passage(args.Str("id"), out next);
            if (p == null) throw new ToolException("Unknown passage id '" + args.Str("id") + "' (ids come from search_reference; a document's ids change when the document changes).");
            var sb = new StringBuilder();
            sb.AppendLine("# " + p.Title + (p.Curated ? "" : "  (" + p.Source + ", " + p.Date.ToString("yyyy-MM-dd") + ")"));
            sb.AppendLine(Reference.Readable(p.Text));
            foreach (var n in next) sb.AppendLine().AppendLine("[" + n.Id + "]").AppendLine(Reference.Readable(n.Text));
            return new ToolResult().Text(sb.ToString().TrimEnd());
        }

        private static string Clip(string s, int n) { return s == null || s.Length <= n ? s : s.Substring(0, n - 1) + "…"; }

        // ------------------------------------------------------------------ optics

        private ToolResult OpticsCalculator(JsonObject args)
        {
            var cam = Reference.Camera(args.Str("camera"));
            if (cam == null || cam.Width <= 0) throw new ToolException("No sensor data for '" + args.Str("camera") + "' (models with data: " + string.Join(", ", Reference.Cameras.Where(c => c.Width > 0).Select(c => c.Model).Take(40).ToArray()) + ").");
            double sw = cam.SensorWidthMm, sh = cam.SensorHeightMm;
            if (sw <= 0) throw new ToolException(cam.Model + " has no pixel size in the reference data, so its sensor size is unknown.");
            double fovW = 0, fovH = 0;
            var fov = args.Arr("fov_mm");
            var part = args.Arr("part_mm");
            double margin = args.Num("margin_pct", 20);
            if (fov != null && fov.Count > 0) { fovW = Json.AsDouble(fov[0]); fovH = fov.Count > 1 ? Json.AsDouble(fov[1]) : 0; }
            else if (part != null && part.Count > 0) { fovW = Json.AsDouble(part[0]) * (1 + margin / 100); fovH = part.Count > 1 ? Json.AsDouble(part[1]) * (1 + margin / 100) : 0; }
            double wd = args.Num("working_distance_mm"), f = args.Num("focal_mm"), feat = args.Num("min_feature_mm");
            var app = args.Str("application") ?? "presence";
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine(string.Format(inv, "{0}: {1} x {2} px, {3:0.##} um pixels, sensor {4:0.00} x {5:0.00} mm ({6}).", cam.Model, cam.Width, cam.Height, cam.PixelUm, sw, sh, cam.Family));
            // the field of view needed in sensor proportions: whichever axis limits
            double need = 0;
            if (fovW > 0 || fovH > 0)
            {
                double byW = fovW > 0 ? fovW : 0, byH = fovH > 0 ? fovH * sw / sh : 0;
                need = Math.Max(byW, byH);
                sb.AppendLine(string.Format(inv, "Required field of view: {0:0.#} x {1:0.#} mm -> {2:0.#} x {3:0.#} mm on this sensor's {4:0.##}:1 format{5}.",
                    fovW, fovH, need, need * sh / sw, sw / sh, part != null ? " (part + " + margin.ToString("0", inv) + " % margin)" : ""));
            }
            Func<double, double, double> fovAt = (focal, dist) => sw * (dist - focal) / focal;     // thin lens
            Func<double, double, double> wdFor = (focal, fw) => focal * (fw / sw + 1);
            var standard = new List<double> { 6, 8, 12, 16, 25, 35, 50, 75 };
            var offered = Reference.Lenses.Where(l => l.Fits.Any(x => Setup.ModelKey(x).StartsWith(Setup.ModelKey(cam.Model).Substring(0, 2)) || string.Equals(x, cam.FamilyId, StringComparison.OrdinalIgnoreCase)))
                                          .GroupBy(l => l.FocalMm).Select(g => g.First()).OrderBy(l => l.FocalMm).ToList();
            if (f > 0 && wd > 0)
            {
                var fw = fovAt(f, wd);
                sb.AppendLine(string.Format(inv, "{0:0.#} mm lens at {1:0} mm: field of view {2:0.#} x {3:0.#} mm, {4:0.000} mm/pixel.", f, wd, fw, fw * sh / sw, fw / cam.Width));
                need = need > 0 ? need : fw;
            }
            if (need > 0)
            {
                double mmPx = need / cam.Width;
                sb.AppendLine(string.Format(inv, "Resolution at that field of view: {0:0.0000} mm/pixel ({1:0.#} pixels per mm).", mmPx, 1 / mmPx));
                if (feat > 0)
                {
                    double px = feat / mmPx;
                    double wanted = app == "gauging" ? 10 : app == "ocr" ? 20 : app == "barcode_1d" ? 2 : app == "datamatrix" ? 5 : app == "defect" ? 4 : 3;
                    string rule = app == "gauging" ? "10+ pixels across the tolerance (sub-pixel tools reach ~1/10 px; keep the tolerance at 10x the pixel size)"
                                : app == "ocr" ? "character height 20-30 px, stroke 3+ px"
                                : app == "barcode_1d" ? "2+ px per narrow bar" : app == "datamatrix" ? "5+ px per module (4 minimum)"
                                : app == "defect" ? "a defect should cover 4+ px across (blob area 16+ px)" : "a feature should cover 3-4+ px across";
                    sb.AppendLine(string.Format(inv, "Smallest feature {0:0.###} mm = {1:0.#} pixels ({2}: {3}) -> {4}.", feat, px, app, rule, px >= wanted ? "OK" : "TOO FEW PIXELS: shrink the field of view or use a higher-resolution camera"));
                }
                if (wd > 0 && f <= 0)
                {
                    double fNeed = wd * sw / (need + sw);
                    sb.AppendLine(string.Format(inv, "Focal length for {0:0.#} mm at {1:0} mm: {2:0.#} mm; nearest standard lenses: {3}.", need, wd, fNeed,
                        string.Join(", ", standard.OrderBy(x => Math.Abs(x - fNeed)).Take(2).Select(x => x.ToString("0", inv) + " mm (FOV " + fovAt(x, wd).ToString("0", inv) + " mm)").ToArray())));
                }
                sb.AppendLine("Working distance per lens for a " + need.ToString("0.#", inv) + " mm field of view (thin-lens estimate; allow +/-10 %):");
                var lensList = offered.Count > 0 ? offered.Select(l => new { focal = l.FocalMm, label = (l.Part ?? "") + " " + (l.Type ?? ""), mod = l.MinWdMm }).ToList()
                                                 : standard.Select(x => new { focal = x, label = "standard C-mount", mod = 0.0 }).ToList();
                foreach (var l in lensList)
                {
                    double w = wdFor(l.focal, need);
                    var table = FovFromTables(cam.Model, l.focal, need);
                    sb.AppendLine(string.Format(inv, "  {0,5:0.#} mm  {1,-34} WD {2,6:0} mm{3}{4}", l.focal, Clip(l.label.Trim(), 34), table > 0 ? table : w,
                        table > 0 ? " (from the Cognex FOV table)" : "", l.mod > 0 && (table > 0 ? table : w) < l.mod ? "  < minimum focus " + l.mod.ToString("0", inv) + " mm" : ""));
                }
                sb.AppendLine("Pick the lens whose WD fits the machine (clearance, light position); longer focal lengths = less perspective and more room for lights.");
            }
            else sb.AppendLine("Give fov_mm or part_mm (and optionally working_distance_mm / focal_mm / min_feature_mm).");
            return new ToolResult().Text(sb.ToString().TrimEnd());
        }

        /// <summary>Working distance for a field of view from the manuals' FOV tables (linear interpolation), or 0.</summary>
        private static double FovFromTables(string model, double focal, double fovW)
        {
            var key = Setup.ModelKey(model);
            var t = Reference.FovTables.FirstOrDefault(x => Math.Abs(x.FocalMm - focal) < 0.6 && key.StartsWith(Setup.ModelKey(x.Model)));
            if (t == null || t.Rows.Count < 2) return 0;
            var rows = t.Rows.OrderBy(r => r[1]).ToList();
            for (int i = 1; i < rows.Count; i++)
                if (fovW >= rows[i - 1][1] && fovW <= rows[i][1] && rows[i][1] > rows[i - 1][1])
                    return rows[i - 1][0] + (fovW - rows[i - 1][1]) * (rows[i][0] - rows[i - 1][0]) / (rows[i][1] - rows[i - 1][1]);
            return 0;
        }

        // ------------------------------------------------------------------ issues

        public static string IssuesPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ISVS-MCP", "issues.md"); } }

        private ToolResult ReportIssue(JsonObject args)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(IssuesPath));
            var sb = new StringBuilder();
            sb.AppendLine("## " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "  " + (args.Str("title") ?? "issue") + "  (connector " + ServerVersion + ")");
            foreach (var k in new[] { "tool", "error", "cause", "workaround" })
                if (!string.IsNullOrEmpty(args.Str(k))) sb.AppendLine("- " + k + ": " + args.Str(k).Replace("\n", "\n  "));
            sb.AppendLine();
            File.AppendAllText(IssuesPath, sb.ToString(), new UTF8Encoding(false));
            Log.Write("Issue reported: " + args.Str("title"));
            return new ToolResult().Text("Logged in " + IssuesPath + " for the connector's developers. Carry on with the workaround; do not try to edit the connector's code from the chat.");
        }
    }
}
