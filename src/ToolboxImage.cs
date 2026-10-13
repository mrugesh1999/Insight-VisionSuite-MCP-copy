using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    /// <summary>Image viewing and measurement tools.</summary>
    public sealed partial class Toolbox
    {
        private readonly List<KeyValuePair<string, GrayImage>> _grayCache = new List<KeyValuePair<string, GrayImage>>();

        private GrayImage Gray(string fullPath)
        {
            var key = fullPath + "|" + File.GetLastWriteTimeUtc(fullPath).Ticks;
            var hit = _grayCache.FirstOrDefault(kv => kv.Key == key);
            if (hit.Value != null) return hit.Value;
            var g = ImageTools.LoadGray(fullPath);
            _grayCache.Insert(0, new KeyValuePair<string, GrayImage>(key, g));
            while (_grayCache.Count > 3) _grayCache.RemoveAt(_grayCache.Count - 1);
            return g;
        }

        private string ResolveImage(string arg)
        {
            // a number or name from the current image sets ("12", "Image_0045_...")
            var sets = CurrentSets();
            if (sets != null && !string.IsNullOrEmpty(arg) && !arg.Contains("\\") && !arg.Contains("/"))
            {
                var all = sets.All.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                int n;
                if (int.TryParse(arg, out n) && n >= 1 && n <= all.Count) return all[n - 1];
                var hit = all.FirstOrDefault(f => string.Equals(Path.GetFileName(f), arg, StringComparison.OrdinalIgnoreCase) || string.Equals(Path.GetFileNameWithoutExtension(f), arg, StringComparison.OrdinalIgnoreCase));
                if (hit != null) return hit;
            }
            var p = ResolveInProject(arg);
            if (!ImageTools.IsImage(p)) throw new ToolException("Not a supported image (" + string.Join(", ", ImageTools.Extensions) + "): " + Cfg.Display(p));
            return p;
        }

        private void RegisterImageTools(McpServer server)
        {
            var overlayItem = S.Object(S.Props(
                "type", S.Enum("Shape type.", "circle", "annulus", "rect", "line", "point"),
                "x", S.Num("Centre X (circle/annulus/point), left (rect) or start X (line), in image pixels."),
                "y", S.Num("Centre Y / top / start Y in image pixels."),
                "r", S.Num("Radius (circle) or one radius (annulus)."),
                "r2", S.Num("Second radius (annulus)."),
                "w", S.Num("Width (rect)."),
                "h", S.Num("Height (rect)."),
                "x2", S.Num("End X (line)."),
                "y2", S.Num("End Y (line)."),
                "label", S.Str("Optional text label."),
                "color", S.Str("Colour name or hex, e.g. 'lime', 'red', '#FFFF00'.")), "type");

            RegisterImageSetTools(server);
            server.Tools.Add(new ToolDef
            {
                Name = "view_image",
                Title = "View image",
                Meta = UiMeta(WalkthroughUi),
                Description = "Shows an inspection image (bmp/jpg/png/tif) to you, downscaled to fit, optionally cropped/zoomed, contrast-stretched, and with overlay shapes (circles, annuli, rectangles, lines, points) drawn in image-pixel coordinates — use overlays to check where regions/ROIs would land before writing them into a job. " +
                              "Runs locally on the PC (never upload the customer's images anywhere). In Claude Desktop the image shows large in the chat with your 'note': say what you are checking and what you see, so the user can follow your reasoning image by image.",
                InputSchema = S.Object(S.Props(
                    "path", S.Str("Image path (or a 1-based number / name from the current image sets)."),
                    "title", S.Str("Short title shown above the image in the chat, e.g. 'Image 12 - hinge side, grey cap'."),
                    "note", S.Str("What you are checking and what you notice - shown with the image in the chat."),
                    "crop", S.Object(S.Props("x", S.Int("Left"), "y", S.Int("Top"), "w", S.Int("Width"), "h", S.Int("Height")), "x", "y", "w", "h"),
                    "max_size", S.Int("Longest side of the returned image in pixels (default 1400).", 64, 4096),
                    "max_zoom", S.Num("Maximum up-scaling for small crops (default 6)."),
                    "stretch", S.Bool("Contrast-stretch (1st–99th percentile) for dim images (default false)."),
                    "overlays", S.Array(overlayItem, "Shapes to draw, in full-resolution image coordinates."),
                    "format", S.Enum("Returned encoding (default jpeg).", "jpeg", "png")), "path"),
                Handler = ViewImage
            });
            server.Tools.Add(new ToolDef
            {
                Name = "analyze_image",
                Title = "Measure image",
                Description = "Quantitative brightness measurements on an image (converted to 8-bit grey):\n" +
                              "- stats: histogram statistics for the whole image or a region (rect/circle/annulus) incl. Otsu threshold\n" +
                              "- bands: mean brightness over an nx×ny grid + column/row profiles and fall-off % (vignetting/illumination across the web); foreground_only=true measures only the lit part, not the background\n" +
                              "- radial: brightness vs radius around (cx,cy) — locate rings/edges and their radii\n" +
                              "- sectors: per-angle statistics inside an annulus — ring coverage gaps, uneven coating, side-to-side vignetting\n" +
                              "- blobs: bright (or dark) connected regions with centre, bbox, diameter, mean and fill ratio — find parts/cans/rings automatically\n" +
                              "- part_sectors: for every part, brightness of n rotated rectangles around its centre exactly like an In-Sight ExtractHistogram array — tune per-part uniformity/coverage thresholds offline\n" +
                              "- rings: find every ring-shaped part (e.g. each can's rim) - a local stand-in for PatMax to check what a job should find\n" +
                              "- ring_inspection: simulate a whole ring-coverage job locally (search region, edge band, 8 slices, PASS/FAIL/LOW LIGHT/EDGE) and return an annotated image - verify a design on every test image BEFORE importing it",
                InputSchema = S.Object(S.Props(
                    "path", S.Str("Image path."),
                    "mode", S.Enum("Measurement.", "stats", "bands", "radial", "sectors", "blobs", "part_sectors", "rings", "ring_inspection"),
                    "ring_radius", S.Num("rings / ring_inspection: expected ring radius in pixels (default 87)."),
                    "min_spacing", S.Num("rings / ring_inspection: minimum distance between part centres (default 180)."),
                    "min_score", S.Num("rings / ring_inspection: minimum ring contrast score 0-1 (default 0.3; real parts score ~0.4-1, gaps between neighbours ~0.15-0.26)."),
                    "region_left", S.Num("ring_inspection: left edge of the search region in x (default 0)."),
                    "region_top", S.Num("ring_inspection: top edge of the search region in y (default 0)."),
                    "region_right", S.Num("ring_inspection: right edge of the search region in x (default image width)."),
                    "region_bottom", S.Num("ring_inspection: bottom edge of the search region in y (default image height)."),
                    "edge_margin", S.Num("ring_inspection: parts closer than this to the region edge are EDGE, not judged (default 150)."),
                    "fail_pct", S.Num("ring_inspection: FAIL if dimmest slice < this % of the brightest (default 40)."),
                    "low_light", S.Num("ring_inspection: LOW LIGHT if the brightest slice is below this level (default 110)."),
                    "list_all", S.Bool("ring_inspection: list every part, not only the non-PASS ones."),
                    "slice_start", S.Num("ring_inspection: slice box starts this far from the part centre (default 72)."),
                    "slice_depth", S.Num("ring_inspection: slice box size along the radius (default 30)."),
                    "centers", S.Array(Json.Obj("type", "array", "items", Json.Obj("type", "number")), "part_sectors: part centres [[x,y],...] (e.g. from blobs or a job's GetX/GetY). Omit to auto-detect bright ring/part blobs."),
                    "min_diameter", S.Num("part_sectors auto-detect: minimum blob diameter in pixels."),
                    "max_diameter", S.Num("part_sectors auto-detect: maximum blob diameter in pixels."),
                    "max_fill", S.Num("part_sectors auto-detect: maximum fill ratio (e.g. 0.3 keeps rings, rejects solid glare)."),
                    "x0", S.Num("part_sectors: sector rectangle start distance from the centre (default 72)."),
                    "depth", S.Num("part_sectors: rectangle size along the radius (default 30)."),
                    "width", S.Num("part_sectors: rectangle size across the radius (default 60)."),
                    "tail_pct", S.Num("part_sectors: level = grey value exceeded by this % of sector pixels (default 15)."),
                    "refine_rmin", S.Num("part_sectors: refine each centre by fitting a circle to the brightest rim points between refine_rmin and refine_rmax pixels (use for rings)."),
                    "refine_rmax", S.Num("part_sectors: see refine_rmin."),
                    "region", S.FreeObject("stats: {type:'rect',x,y,w,h} | {type:'circle',cx,cy,r} | {type:'annulus',cx,cy,r1,r2}. Omit for whole image."),
                    "nx", S.Int("bands: columns (default 16).", 1, 64),
                    "ny", S.Int("bands: rows (default 4).", 1, 64),
                    "cx", S.Num("radial/sectors: centre X."),
                    "cy", S.Num("radial/sectors: centre Y."),
                    "r1", S.Num("radial: start radius / sectors: inner radius."),
                    "r2", S.Num("radial: end radius / sectors: outer radius."),
                    "step", S.Num("radial: ring width in pixels (default (r2-r1)/60)."),
                    "sectors", S.Int("sectors: number of angular sectors (default 24).", 1, 360),
                    "threshold", S.Int("sectors/blobs: grey threshold 0-255 (default Otsu). bands: only count pixels at or above this level.", 0, 255),
                    "foreground_only", S.Bool("bands: only count pixels above the Otsu threshold, i.e. measure fall-off on the lit part/coating rather than the background (default false)."),
                    "polarity", S.Enum("blobs: look for bright (default) or dark regions.", "bright", "dark"),
                    "min_area", S.Int("blobs: minimum area in full-resolution pixels (default 2000).", 0),
                    "max_blobs", S.Int("blobs: maximum blobs returned (default 60).", 1, 500)), "path", "mode"),
                Handler = AnalyzeImage
            });
        }

        private ToolResult ViewImage(JsonObject args)
        {
            var p = ResolveImage(args.Str("path"));
            Rectangle? crop = null;
            var c = args.Obj("crop");
            if (c != null) crop = new Rectangle((int)c.Num("x"), (int)c.Num("y"), (int)c.Num("w"), (int)c.Num("h"));
            var overlays = new List<Overlay>();
            var ovs = args.Arr("overlays");
            if (ovs != null)
                foreach (var o in ovs.OfType<JsonObject>())
                    overlays.Add(new Overlay
                    {
                        Type = o.Str("type"), X = o.Num("x"), Y = o.Num("y"), R = o.Num("r"), R2 = o.Num("r2"), W = o.Num("w"), H = o.Num("h"),
                        X2 = o.Num("x2"), Y2 = o.Num("y2"), Label = o.Str("label"), Color = ImageTools.ParseColor(o.Str("color"), Color.Lime)
                    });
            string mime; int w, h; double scale; Size src;
            var bytes = ImageTools.Render(p, crop, Json.AsInt(args["max_size"] ?? 1400, 1400), Json.AsDouble(args["max_zoom"] ?? 6.0, 6),
                args.Bool("stretch"), overlays, args.Str("format") ?? "jpeg", out mime, out w, out h, out scale, out src);
            var fi = new FileInfo(p);
            var r = crop.HasValue ? Rectangle.Intersect(crop.Value, new Rectangle(0, 0, src.Width, src.Height)) : new Rectangle(0, 0, src.Width, src.Height);
            var sets = CurrentSets();
            var set = sets == null ? null : sets.SetOf(p);
            var text = string.Format(CultureInfo.InvariantCulture,
                "{0}: {1}x{2} px, {3:0.0} MB, modified {4:yyyy-MM-dd HH:mm}. Showing region x={5} y={6} w={7} h={8} at scale {9:0.###} ({10}x{11}). " +
                "Image pixel = region origin + displayed pixel / {9:0.###}.",
                Cfg.Display(p), src.Width, src.Height, fi.Length / 1048576.0, fi.LastWriteTime, r.X, r.Y, r.Width, r.Height, scale, w, h) + (set != null ? " Image set: " + set + "." : "");
            var res = new ToolResult().Image(bytes, mime).Text(text);
            res.Structured = Json.Obj("kind", "image", "title", args.Str("title"), "note", args.Str("note"), "name", Path.GetFileName(p), "path", p,
                                      "width", src.Width, "height", src.Height, "set", set, "crop", crop.HasValue ? Json.Arr(r.X, r.Y, r.Width, r.Height) : null);
            return res;
        }

        private ToolResult AnalyzeImage(JsonObject args)
        {
            var p = ResolveImage(args.Str("path"));
            var g = Gray(p);
            var mode = (args.Str("mode") ?? "stats").ToLowerInvariant();
            var o = new JsonObject();
            o["image"] = Cfg.Display(p);
            o["size"] = g.Width + "x" + g.Height;
            o["source"] = g.Format + (g.WasColor ? " (colour, analysed as luminance)" : " (greyscale)");
            switch (mode)
            {
                case "stats":
                    o["region"] = args.Obj("region") ?? (object)"whole image";
                    o["stats"] = ImageTools.RegionStats(g, args.Obj("region"));
                    break;
                case "bands":
                    {
                        int minLevel = -1;
                        if (args.Has("threshold")) minLevel = Json.AsInt(args["threshold"]);
                        else if (args.Bool("foreground_only"))
                        {
                            var hist = new int[256];
                            foreach (var v in g.Px) hist[v]++;
                            minLevel = ImageTools.Otsu(hist);
                        }
                        return new ToolResult().Text(o["image"] + " (" + o["size"] + "), " + o["source"] + "\n" +
                            ImageTools.Bands(g, Json.AsInt(args["nx"] ?? 16, 16), Json.AsInt(args["ny"] ?? 4, 4), minLevel));
                    }
                case "radial":
                    {
                        RequireArgs(args, "cx", "cy", "r2");
                        double r1 = args.Num("r1"), r2 = args.Num("r2");
                        o["centre"] = Json.Arr(args.Num("cx"), args.Num("cy"));
                        o["profile"] = ImageTools.Radial(g, args.Num("cx"), args.Num("cy"), r1, r2, args.Num("step"));
                        break;
                    }
                case "sectors":
                    RequireArgs(args, "cx", "cy", "r1", "r2");
                    o["centre"] = Json.Arr(args.Num("cx"), args.Num("cy"));
                    o["annulus"] = Json.Arr(args.Num("r1"), args.Num("r2"));
                    o["result"] = ImageTools.Sectors(g, args.Num("cx"), args.Num("cy"), args.Num("r1"), args.Num("r2"),
                        Json.AsInt(args["sectors"] ?? 24, 24), args.Has("threshold") ? Json.AsInt(args["threshold"]) : -1);
                    o["angleConvention"] = "0° = +X (right), increasing clockwise (image Y points down)";
                    break;
                case "blobs":
                    {
                        var r = ImageTools.Blobs(g, args.Has("threshold") ? Json.AsInt(args["threshold"]) : -1,
                            string.Equals(args.Str("polarity"), "dark", StringComparison.OrdinalIgnoreCase),
                            Json.AsInt(args["min_area"] ?? 2000, 2000), Json.AsInt(args["max_blobs"] ?? 60, 60));
                        var sb = new StringBuilder();
                        sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} ({1}), {2}. {3} {4} blob(s) at threshold {5} ({6}); showing {7}, sorted top-to-bottom then left-to-right.",
                            o["image"], o["size"], o["source"], r["blobCount"], r["polarity"], r["threshold"], r["thresholdSource"], ((List<object>)r["blobs"]).Count));
                        sb.AppendLine("     cx      cy   diam    w    h     area   mean  fill  edge");
                        foreach (var b in ((List<object>)r["blobs"]).OfType<JsonObject>())
                            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0,7:0.0} {1,7:0.0} {2,6:0} {3,4:0} {4,4:0} {5,8:0} {6,6:0.0} {7,5:0.00}  {8}",
                                b.Num("cx"), b.Num("cy"), b.Num("approxDiameter"), b.Num("w"), b.Num("h"), b.Num("area"), b.Num("meanIntensity"), b.Num("fillRatio"), b.Bool("touchesEdge") ? "yes" : ""));
                        sb.AppendLine("fill ≈ 0.785 solid disc; much lower = ring/hollow shape (centre = cx,cy). Coordinates are full-resolution pixels.");
                        return new ToolResult().Text(sb.ToString().TrimEnd());
                    }
                case "part_sectors":
                    {
                        var centers = new List<double[]>();
                        var given = args.Arr("centers");
                        if (given != null)
                            foreach (var c in given.OfType<List<object>>()) centers.Add(new[] { Json.AsDouble(c[0]), Json.AsDouble(c[1]) });
                        else
                        {
                            double dmin = args.Num("min_diameter", 0), dmaxd = args.Num("max_diameter", 1e9), fillMax = args.Num("max_fill", 1.0);
                            var r = ImageTools.Blobs(g, args.Has("threshold") ? Json.AsInt(args["threshold"]) : -1, false, Json.AsInt(args["min_area"] ?? 2000, 2000), 500);
                            foreach (var b in ((List<object>)r["blobs"]).OfType<JsonObject>())
                            {
                                double d = b.Num("approxDiameter"), fill = b.Num("fillRatio");
                                if (d >= dmin && d <= dmaxd && fill <= fillMax && !b.Bool("touchesEdge")) centers.Add(new[] { b.Num("cx"), b.Num("cy") });
                            }
                        }
                        if (args.Has("refine_rmin") && args.Has("refine_rmax"))
                        {
                            double rmin = args.Num("refine_rmin"), rmax = args.Num("refine_rmax");
                            centers = centers.Select(c => { var f = ImageTools.RefineRingCentre(g, c[0], c[1], rmin, rmax); return new[] { f[0], f[1] }; })
                                // merge duplicates (two blobs from one ring) after refinement
                                .Aggregate(new List<double[]>(), (acc, c) => { if (!acc.Any(a => Math.Abs(a[0] - c[0]) < 20 && Math.Abs(a[1] - c[1]) < 20)) acc.Add(c); return acc; });
                        }
                        int n = Json.AsInt(args["sectors"] ?? 8, 8);
                        double x0 = args.Num("x0", 72), w = args.Num("depth", 30), h = args.Num("width", 60), tail = args.Num("tail_pct", 15);
                        var rows = ImageTools.PartSectors(g, centers, n, x0, w, h, tail);
                        var sb = new StringBuilder();
                        sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                            "{0} ({1}). {2} part(s); {3} sectors; region per sector = ExtractHistogram(img, X, Y, k*{4:0.#}, {5:0.#}, {6:0.#}, {7:0.#}, {8:0.#}, 0,0,0,0); level = HistTailPercentage(hist, {9:0.#}).",
                            o["image"], o["size"], rows.Count, n, 360.0 / n, x0, -h / 2, w, h, tail));
                        sb.AppendLine("     cx      cy  dist%  levels (sector 0°,45°,… clockwise)           min/max  weak°  weak-vs-outward°  inside");
                        foreach (var r in rows)
                            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0,7:0.0} {1,7:0.0} {2,5:0.0}  {3,-42} {4,6:0.00} {5,6:0} {6,10:0} {7,8}",
                                r.Num("cx"), r.Num("cy"), r.Num("distFromCentrePct"), string.Join(" ", r.Arr("levels").Select(v => Json.AsDouble(v).ToString("0", CultureInfo.InvariantCulture).PadLeft(3)).ToArray()),
                                r.Num("minOverMax"), r.Num("weakestSectorDeg"), r.Num("weakestVsOutwardDeg"), r.Bool("fullyInside") ? "yes" : "NO"));
                        sb.AppendLine("weak-vs-outward° = angle between the weakest sector and the direction pointing away from the image centre (0 = outer side is weakest).");
                        return new ToolResult().Text(sb.ToString().TrimEnd());
                    }
                case "rings":
                case "ring_inspection":
                    {
                        double rr = args.Num("ring_radius", 87), spacing = args.Num("min_spacing", 180), minScore = args.Num("min_score", 0.3);
                        var rings = ImageTools.FindRings(g, rr, spacing, minScore);
                        var sb = new StringBuilder();
                        if (mode == "rings")
                        {
                            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0} ({1}): {2} ring(s) of radius ~{3:0} px (min score {4}).", o["image"], o["size"], rings.Count, rr, minScore));
                            sb.AppendLine("      x       y   radius  score");
                            foreach (var q in rings) sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0,7:0.0} {1,7:0.0} {2,7:0.0} {3,6:0.000}", q[0], q[1], q[2], q[3]));
                            return new ToolResult().Text(sb.ToString().TrimEnd());
                        }
                        double left = args.Num("region_left", 0), top = args.Num("region_top", 0);
                        double right = args.Num("region_right", g.Width), bottom = args.Num("region_bottom", g.Height), margin = args.Num("edge_margin", 150);
                        var sim = ImageTools.SimulateRingInspection(g, rings, left, top, right, bottom, margin, args.Num("tail_pct", 5), args.Num("fail_pct", 40), args.Num("low_light", 110),
                            args.Num("slice_start", 72), args.Num("slice_depth", 30));
                        sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                            "{0} ({1}): {2} cans found in the search region, {3} inspected: {4} PASS, {5} FAIL, {6} LOW LIGHT, {7} EDGE (within {8:0} px of the region edge, not judged).",
                            o["image"], o["size"], sim["found"], sim["inspected"], sim["pass"], sim["fail"], sim["lowLight"], sim["edge"], margin));
                        sb.AppendLine("      x       y  result      bright  dim%  weak  slice levels 0..315");
                        var overlays = new List<Overlay>
                        {
                            new Overlay { Type = "rect", X = left, Y = top, W = right - left, H = bottom - top, Color = Color.Red, Label = "search region" },
                            new Overlay { Type = "rect", X = left + margin, Y = top + margin, W = right - left - 2 * margin, H = bottom - top - 2 * margin, Color = Color.Gold, Label = "judged zone" }
                        };
                        foreach (var c in ((List<object>)sim["cans"]).OfType<JsonObject>())
                        {
                            var res = c.Str("result");
                            if (res != "PASS" || args.Bool("list_all"))
                                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0,7:0.0} {1,7:0.0}  {2,-10} {3,5} {4,5} {5,5}  {6}",
                                    c.Num("x"), c.Num("y"), res, c.Has("brightest") ? c.Num("brightest").ToString("0") : "", c.Has("dimmestPct") ? c.Num("dimmestPct").ToString("0") : "",
                                    c.Has("weakSide") ? c.Num("weakSide").ToString("0") : "", c.Has("levels") ? string.Join(" ", c.Arr("levels").Select(v => Json.AsDouble(v).ToString("0", CultureInfo.InvariantCulture)).ToArray()) : ""));
                            overlays.Add(new Overlay
                            {
                                Type = "circle", X = c.Num("x"), Y = c.Num("y"), R = 118, Label = res,
                                Color = res == "PASS" ? Color.LimeGreen : res == "FAIL" ? Color.Red : res == "LOW LIGHT" ? Color.Orange : Color.Gray
                            });
                        }
                        if (!args.Bool("list_all")) sb.AppendLine("(PASS cans not listed; pass list_all=true to list every can.)");
                        string mime; int w2, h2; double scale; Size src;
                        var png = ImageTools.Render(ResolveImage(args.Str("path")), null, Json.AsInt(args["max_size"] ?? 1400, 1400), 1, false, overlays, "jpeg", out mime, out w2, out h2, out scale, out src);
                        return new ToolResult().Text(sb.ToString().TrimEnd()).Image(png, mime);
                    }
                default:
                    throw new ToolException("Unknown mode '" + mode + "'. Use stats, bands, radial, sectors, blobs, part_sectors, rings or ring_inspection.");
            }
            if (mode == "radial" || mode == "sectors") return new ToolResult().Text(CompactTables(o));
            return new ToolResult().Text(Json.Write(o, true));
        }

        /// <summary>Renders radial/sector results as aligned tables instead of verbose JSON.</summary>
        private static string CompactTables(JsonObject o)
        {
            var sb = new StringBuilder();
            sb.AppendLine(o["image"] + " (" + o["size"] + "), " + o["source"]);
            var profile = o.Arr("profile");
            if (profile != null)
            {
                sb.AppendLine("centre " + Json.Write(o["centre"]) + "  — brightness by radius:");
                sb.AppendLine("      r   mean   min   max");
                foreach (var p in profile.OfType<JsonObject>())
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0,7:0.0} {1,6:0.0} {2,5:0} {3,5:0}", p.Num("r"), p.Num("mean"), p.Num("min"), p.Num("max")));
            }
            var res = o.Obj("result");
            if (res != null)
            {
                sb.AppendLine("centre " + Json.Write(o["centre"]) + ", annulus r " + Json.Write(o["annulus"]) + ", threshold " + res.Str("threshold") + " (" + res.Str("thresholdSource") + "); " + o["angleConvention"]);
                sb.AppendLine("worst sector: " + res.Str("worstSectorPctAbove") + "% of pixels above threshold");
                sb.AppendLine("   from→to°   mean   p10   p90  %above");
                foreach (var s in res.Arr("sectors").OfType<JsonObject>())
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0,5:0}→{1,-5:0} {2,6:0.0} {3,5:0} {4,5:0} {5,6:0.0}", s.Num("fromDeg"), s.Num("toDeg"), s.Num("mean"), s.Num("p10"), s.Num("p90"), s.Num("pctAboveThreshold")));
            }
            return sb.ToString().TrimEnd();
        }

        private static void RequireArgs(JsonObject args, params string[] names)
        {
            var missing = names.Where(n => !args.Has(n)).ToArray();
            if (missing.Length > 0) throw new ToolException("Missing argument(s): " + string.Join(", ", missing));
        }
    }
}
