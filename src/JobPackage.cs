using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace IsvsMcp
{
    /// <summary>
    /// Everything about one job in one place, next to the job:
    ///
    ///   &lt;job folder&gt;\Claude-Docs\&lt;Job&gt;\
    ///       &lt;Job&gt;.html              the report: overview, results and speed per test image, step-by-step
    ///                                walkthrough, settings, Cognex functions, screenshots, maintenance
    ///       &lt;Job&gt;-sheet.png         picture of the spreadsheet layout
    ///       &lt;Job&gt;.design.json       the design (layout template) the job was built from - re-import or adapt it
    ///       screenshots\*.png        the job running on each test image
    ///       runs.json                named results per test image
    ///       &lt;Job&gt;-package.zip       all of the above plus the signed .jobx, to download or e-mail
    ///
    /// The design is also kept in &lt;job folder&gt;\Claude-Designs\ so it can be reused for the next job.
    /// </summary>
    public static class JobPackage
    {
        public static string Folder(string jobPath)
        {
            return Path.Combine(Path.GetDirectoryName(jobPath), "Claude-Docs", Path.GetFileNameWithoutExtension(jobPath));
        }

        public static string DesignPath(string jobPath)
        {
            return Path.Combine(Path.GetDirectoryName(jobPath), "Claude-Designs", Path.GetFileNameWithoutExtension(jobPath) + ".design.json");
        }

        /// <summary>Keeps the design a job was built from (the import request, layout and all). <paramref name="builtHash"/>:
        /// the design hash of the build that saved the job, so later runs name the design they ran on.</summary>
        public static string SaveDesign(string jobPath, JsonObject design, string builtHash = null)
        {
            var copy = new JsonObject();
            copy["about_this_file"] = "Design of " + Path.GetFileName(jobPath) + ", saved by the In-Sight Vision Suite connector for Claude on " +
                                      DateTime.Now.ToString("yyyy-MM-dd HH:mm") + ". Re-build it with import_to_vision_suite spec_file=<this file>, or ask Claude to adapt it.";
            foreach (var kv in design)
                if (kv.Key != "spec_file" && kv.Key != "dry_run" && kv.Key != "about_this_file" && kv.Key != "built_design") copy[kv.Key] = kv.Value;
            if (!string.IsNullOrEmpty(builtHash)) copy["built_design"] = builtHash;
            var path = DesignPath(jobPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, Json.Write(copy, true), new UTF8Encoding(false));
            return path;
        }

        /// <summary>A small edit of an existing job (start_from='open'): its cells replace the same addresses in the
        /// saved design's hand-placed cells, so the design keeps rebuilding the job as it is now.</summary>
        public static string MergePatch(string jobPath, JsonObject patch, string baseJob = null, string builtHash = null)
        {
            var path = DesignPath(jobPath);
            if (!File.Exists(path) && baseJob != null)
            {
                // the edit was made on another file (e.g. a Claude-Runs copy "Job__check"): start from that job's design
                var from = DesignPath(baseJob);
                if (!File.Exists(from))
                {
                    var dir = Path.GetDirectoryName(baseJob);
                    if (string.Equals(Path.GetFileName(dir), "Claude-Runs", StringComparison.OrdinalIgnoreCase)) dir = Path.GetDirectoryName(dir);
                    from = Path.Combine(dir, "Claude-Designs", VisionSuiteImport.BaseJobName(Path.GetFileNameWithoutExtension(baseJob)) + ".design.json");
                }
                if (File.Exists(from)) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.Copy(from, path, true); }
            }
            if (!File.Exists(path)) return SaveDesign(jobPath, patch, builtHash);
            var design = Json.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject ?? new JsonObject();
            var add = (patch.Arr("cells") ?? new List<object>()).OfType<JsonObject>().ToList();
            var addrs = new HashSet<string>(add.Select(c => CellAddr.Normalize(c.Str("cell"))), StringComparer.OrdinalIgnoreCase);
            var cells = (design.Arr("cells") ?? new List<object>()).OfType<JsonObject>().Where(c => !addrs.Contains(CellAddr.Normalize(c.Str("cell")))).Cast<object>().ToList();
            cells.AddRange(add.Cast<object>());
            design["cells"] = cells;
            var log = design.Arr("edits") ?? new List<object>();
            log.Add(Json.Obj("at", DateTime.Now.ToString("s"), "cells", string.Join(",", addrs.ToArray())));
            design["edits"] = log;
            return SaveDesign(jobPath, design, builtHash);
        }

        /// <summary>Notes in the job's design file that the delivered job had <paramref name="range"/> cleared (the
        /// emulator-only test log rows). The design keeps them, so a rebuild for more development has its test log again;
        /// the built design (and with it the application plan) stays as it is.</summary>
        public static void NoteDelivery(string jobPath, string range, IEnumerable<string> cleared)
        {
            var path = DesignPath(jobPath);
            if (!File.Exists(path)) return;
            var design = Json.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject;
            if (design == null) return;
            design["delivered"] = Json.Obj("at", DateTime.Now.ToString("s"), "cleared", range, "cells", cleared.Cast<object>().ToList(),
                                           "note", "Cleared in the delivered job only: these rows are Claude's test log on the emulator.");
            SaveDesign(jobPath, design, design.Str("built_design"));
        }

        /// <summary>The design hash of the build that saved the job (kept in its design file), or null.</summary>
        public static string BuiltDesign(string jobPath)
        {
            try
            {
                var path = DesignPath(jobPath);
                if (!File.Exists(path)) return null;
                var d = Json.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject;
                return d == null ? null : d.Str("built_design");
            }
            catch (Exception) { return null; }
        }

        /// <summary>Forgets earlier test-image results (the job was rebuilt, so they no longer apply), screenshots included
        /// (JPEG since 1.1.0, PNG before).</summary>
        public static void ClearRuns(string jobPath)
        {
            var dir = Folder(jobPath);
            try
            {
                var runs = Path.Combine(dir, "runs.json");
                if (File.Exists(runs)) File.Delete(runs);
                var shots = Path.Combine(dir, "screenshots");
                if (Directory.Exists(shots))
                    foreach (var f in Directory.GetFiles(shots).Where(f => Regex.IsMatch(f, @"\.(jpe?g|png)$", RegexOptions.IgnoreCase))) File.Delete(f);
            }
            catch (Exception ex) { Log.Write("Could not clear old runs: " + ex.Message); }
        }

        /// <summary>The report's image renderer: a JPEG of the file at most <paramref name="maxSize"/> pixels on its longest
        /// side; a figure spec adds a crop, a contrast stretch and shapes in image pixels, drawn as view_image draws them.</summary>
        internal static byte[] ReportImage(string path, JsonObject figure, int maxSize)
        {
            var overlays = new List<Overlay>();
            System.Drawing.Rectangle? crop = null;
            if (figure != null)
            {
                foreach (var o in (figure.Arr("overlays") ?? new List<object>()).OfType<JsonObject>())
                    overlays.Add(new Overlay
                    {
                        Type = o.Str("type"), X = o.Num("x"), Y = o.Num("y"), R = o.Num("r"), R2 = o.Num("r2"), W = o.Num("w"), H = o.Num("h"),
                        X2 = o.Num("x2"), Y2 = o.Num("y2"), Label = o.Str("label"), Color = ImageTools.ParseColor(o.Str("color"), System.Drawing.Color.Lime)
                    });
                var c = figure.Obj("crop");
                if (c != null) crop = new System.Drawing.Rectangle((int)c.Num("x"), (int)c.Num("y"), (int)c.Num("w"), (int)c.Num("h"));
            }
            string mime; int w, h; double scale; System.Drawing.Size src;
            return ImageTools.Render(path, crop, maxSize, figure != null ? 4 : 1, figure != null && figure.Bool("stretch"), overlays, "jpeg", out mime, out w, out h, out scale, out src);
        }

        /// <summary>
        /// The clean-up at the end of a job (document_job clean_up=true): what the builds and test runs left beside the
        /// job goes to the Recycle Bin, so the project keeps one job file, its design, the image sets and the final
        /// report. Removed: every copy in Claude-Runs (check and run copies), every backup in Claude-Backups, screenshots
        /// no recorded run refers to, designs and report folders of jobs that are not in the folder any more (probes,
        /// earlier versions), a spec file beside the job that duplicates its kept design, and the connector's playback
        /// folders for the job (hard links, the images stay). Returns one line per item removed.
        /// </summary>
        public static List<string> CleanUp(string jobPath, Func<string, string> display)
        {
            var removed = new List<string>();
            var jobDir = Path.GetDirectoryName(jobPath);
            var name = Path.GetFileNameWithoutExtension(jobPath);
            Func<string, bool> jobExists = n => File.Exists(Path.Combine(jobDir, n + ".jobx"));
            Action<string> file = f =>
            {
                try
                {
                    long size = new FileInfo(f).Length;
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    removed.Add(display(f) + " (" + (size / 1024) + " KB)");
                }
                catch (Exception ex) { Log.Write("Clean-up: could not remove " + f + ": " + ex.Message); }
            };
            Action<string> folder = d =>
            {
                try
                {
                    if (!Directory.Exists(d)) return;
                    int n = Directory.GetFiles(d, "*", SearchOption.AllDirectories).Length;
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(d, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    removed.Add(display(d) + "\\ (" + n + " file(s))");
                }
                catch (Exception ex) { Log.Write("Clean-up: could not remove " + d + ": " + ex.Message); }
            };
            Action<string> dropIfEmpty = d =>
            {
                try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch (Exception) { }
            };

            // copies made while building and testing: none of them is the job
            var runs = Path.Combine(jobDir, "Claude-Runs");
            if (Directory.Exists(runs)) { foreach (var f in Directory.GetFiles(runs, "*", SearchOption.AllDirectories)) file(f); foreach (var d in Directory.GetDirectories(runs)) folder(d); dropIfEmpty(runs); }
            var backups = Path.Combine(jobDir, "Claude-Backups");
            if (Directory.Exists(backups)) { foreach (var f in Directory.GetFiles(backups, "*", SearchOption.AllDirectories)) file(f); dropIfEmpty(backups); }

            // designs and report folders of jobs that are gone (probes, bisects, versions kept as backups)
            var designs = Path.Combine(jobDir, "Claude-Designs");
            if (Directory.Exists(designs))
                foreach (var f in Directory.GetFiles(designs, "*.design.json"))
                {
                    var n = Path.GetFileName(f); n = n.Substring(0, n.Length - ".design.json".Length);
                    if (!jobExists(n)) file(f);
                }
            var docs = Path.Combine(jobDir, "Claude-Docs");
            if (Directory.Exists(docs))
                foreach (var d in Directory.GetDirectories(docs))
                    if (!jobExists(Path.GetFileName(d))) folder(d);

            // screenshots of runs that are not in the report (an earlier job version, another working distance)
            var dir = Folder(jobPath);
            var shots = Path.Combine(dir, "screenshots");
            if (Directory.Exists(shots))
            {
                var keep = new HashSet<string>(LoadRuns(jobPath).Where(r => r.ScreenshotPath != null).Select(r => Path.GetFullPath(r.ScreenshotPath)), StringComparer.OrdinalIgnoreCase);
                foreach (var f in Directory.GetFiles(shots)) if (!keep.Contains(Path.GetFullPath(f))) file(f);
            }

            // the spec file a design was imported from, when it duplicates the design kept in Claude-Designs
            var spec = Path.Combine(jobDir, name + ".design.json");
            var kept = DesignPath(jobPath);
            if (File.Exists(spec) && File.Exists(kept) && SameLayout(spec, kept)) file(spec);

            // playback folders the connector made for this job (hard links: the images themselves stay)
            try
            {
                var pb = Housekeeping.PlaybackRoot;
                if (Directory.Exists(pb))
                    foreach (var d in Directory.GetDirectories(pb, VisionSuiteImport.BaseJobName(name) + "-*"))
                    {
                        int n = Directory.GetFiles(d).Length;
                        Directory.Delete(d, true);
                        removed.Add("playback folder " + Path.GetFileName(d) + " (" + n + " link(s); the images stay)");
                    }
            }
            catch (Exception ex) { Log.Write("Clean-up: playback folders: " + ex.Message); }
            return removed;
        }

        /// <summary>True when two design files describe the same job (same layout, cells and verify).</summary>
        private static bool SameLayout(string a, string b)
        {
            try
            {
                var x = Json.Parse(File.ReadAllText(a, Encoding.UTF8)) as JsonObject;
                var y = Json.Parse(File.ReadAllText(b, Encoding.UTF8)) as JsonObject;
                if (x == null || y == null) return false;
                foreach (var k in new[] { "layout", "cells", "verify" })
                    if (Json.Write(x[k]) != Json.Write(y[k])) return false;
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Stores one test image's named results and screenshot, with the design hash of the job it ran on.</summary>
        public static void RecordRun(string jobPath, string image, Dictionary<string, string> results, byte[] screenshotPng, string set = null, string design = null)
        {
            var dir = Folder(jobPath);
            Directory.CreateDirectory(Path.Combine(dir, "screenshots"));
            // '#' and '%' are allowed in file names but break the report's links to the picture (a frame run by position, '#12')
            var safe = string.Concat(image.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) || ch == '#' || ch == '%' ? '_' : ch));
            string shot = null;
            if (screenshotPng != null && screenshotPng.Length > 1000)
            {
                // JPEG at report size: a tenth of the PNG, so a 50-image report and its PDF stay small
                shot = Path.Combine(dir, "screenshots", safe + ".jpg");
                try { File.WriteAllBytes(shot, ToJpeg(screenshotPng, 1400, 84)); }
                catch (Exception) { shot = Path.ChangeExtension(shot, ".png"); File.WriteAllBytes(shot, screenshotPng); }
                var other = Path.ChangeExtension(shot, shot.EndsWith(".jpg") ? ".png" : ".jpg");
                if (File.Exists(other)) File.Delete(other);
            }
            var runsPath = Path.Combine(dir, "runs.json");
            var all = File.Exists(runsPath) ? Json.Parse(File.ReadAllText(runsPath, Encoding.UTF8)) as JsonObject ?? new JsonObject() : new JsonObject();
            var entry = new JsonObject();
            foreach (var kv in results) entry[kv.Key] = kv.Value;
            var before = all.Obj(image);
            var run = Json.Obj("at", DateTime.Now.ToString("s"), "results", entry, "screenshot", shot == null ? null : "screenshots/" + Path.GetFileName(shot), "set", set, "design", design);
            // a person's verdict and a description stay with the image while it runs on the same design; a changed job is
            // reviewed again
            if (before != null && before.Str("design") == design)
                foreach (var k in new[] { "reviewed", "description" }) if (before.Str(k) != null) run[k] = before.Str(k);
            all[image] = run;
            File.WriteAllText(runsPath, Json.Write(all, true), new UTF8Encoding(false));
        }

        /// <summary>
        /// Records what a person said about the recorded runs (document_job reviewed= and descriptions=), by image name
        /// (with or without its extension; a path is fine): a reviewed verdict ("OK: why" or "NG: why", in the sense of the
        /// job's own OK/NG) and a one-line description of what the job found. An empty text removes one. Nothing is
        /// written when an image has no recorded run or a verdict starts with neither OK nor NG. Returns one line per
        /// change.
        /// </summary>
        public static List<string> Annotate(string jobPath, JsonObject reviewed, JsonObject descriptions)
        {
            var notes = new List<string>();
            var runsPath = Path.Combine(Folder(jobPath), "runs.json");
            var all = File.Exists(runsPath) ? Json.Parse(File.ReadAllText(runsPath, Encoding.UTF8)) as JsonObject : null;
            if (all == null || all.Count == 0)
                throw new ToolException("No recorded runs for " + Path.GetFileName(jobPath) + " to review: run the job on its images first (vision_suite_run_images).");
            Func<string, string> find = name =>
            {
                if (string.IsNullOrWhiteSpace(name)) return null;
                var n = name.Trim();
                string bare;
                try { bare = Path.GetFileNameWithoutExtension(n); } catch (ArgumentException) { bare = n; }
                return all.Select(kv => kv.Key).FirstOrDefault(k => string.Equals(k, n, StringComparison.OrdinalIgnoreCase)) ??
                       all.Select(kv => kv.Key).FirstOrDefault(k => string.Equals(k, bare, StringComparison.OrdinalIgnoreCase) ||
                                                                     string.Equals(Path.GetFileNameWithoutExtension(k), bare, StringComparison.OrdinalIgnoreCase));
            };
            var changes = new List<KeyValuePair<string, KeyValuePair<string, string>>>();
            var unknown = new List<string>();
            foreach (var pair in new[] { new KeyValuePair<string, JsonObject>("reviewed", reviewed), new KeyValuePair<string, JsonObject>("description", descriptions) })
            {
                if (pair.Value == null) continue;
                foreach (var kv in pair.Value)
                {
                    var key = find(kv.Key);
                    if (key == null) { unknown.Add(kv.Key); continue; }
                    var text = (Json.AsString(kv.Value) ?? "").Trim();
                    string why;
                    if (pair.Key == "reviewed" && text.Length > 0 && JobDocument.ReviewState(text, out why) == null)
                        throw new ToolException("reviewed['" + kv.Key + "'] must start with OK or NG, then why, e.g. 'NG: wrong pick - the taller part was not found' " +
                                                "(OK and NG as the job's own: a good part or a right pick; a bad part, a wrong pick or none).");
                    changes.Add(new KeyValuePair<string, KeyValuePair<string, string>>(key, new KeyValuePair<string, string>(pair.Key, text)));
                }
            }
            if (unknown.Count > 0)
                throw new ToolException("No recorded run for " + string.Join(", ", unknown.Select(u => "'" + u + "'").ToArray()) + ". Recorded images: " +
                                        string.Join(", ", all.Select(kv => kv.Key).Take(12).ToArray()) + (all.Count > 12 ? " ... (" + all.Count + ")" : "") + ".");
            foreach (var c in changes)
            {
                var run = all.Obj(c.Key);
                if (run == null) continue;
                var field = c.Value.Key;
                var text = c.Value.Value;
                if (text.Length == 0) { if (run.Has(field)) { run.Remove(field); notes.Add(c.Key + ": " + field + " removed"); } continue; }
                run[field] = text;
                if (field == "description") { notes.Add(c.Key + ": description '" + text + "'"); continue; }
                string why;
                var state = JobDocument.ReviewState(text, out why);
                var res = run.Obj("results");
                var pass = res == null ? null : res.Str("Result_Pass");
                var job = pass == "1" ? "pass" : pass == "0" ? "fail" : null;
                notes.Add(c.Key + ": reviewed " + (state == "pass" ? "OK" : "NG") +
                          (job == null ? " (the job reported no OK/NG)" : job == state ? " (as the job decided)" : " (the job returned " + (job == "pass" ? "OK" : "NG") + ": the report counts it " + (state == "pass" ? "OK" : "NG") + ")"));
            }
            File.WriteAllText(runsPath, Json.Write(all, true), new UTF8Encoding(false));
            return notes;
        }

        /// <summary>The reviewed held-back test images, for the application plan: {name, pass (the job's own Result_Pass, or
        /// null), reviewed ("ok" / "ng"), values (the numeric Result_* cells, as a run reports them)}.</summary>
        public static List<object> TestReviews(string jobPath)
        {
            var list = new List<object>();
            foreach (var r in LoadRuns(jobPath).Where(x => x.Set == "test" && x.Reviewed != null))
            {
                string why, pass;
                var state = JobDocument.ReviewState(r.Reviewed, out why);
                if (state == null) continue;
                r.Results.TryGetValue("Result_Pass", out pass);
                var values = new JsonObject();
                foreach (var kv in r.Results)
                {
                    double v;
                    if (kv.Key.StartsWith("Result_", StringComparison.OrdinalIgnoreCase) &&
                        double.TryParse(kv.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) values[kv.Key] = JsonNumber.From(v);
                }
                list.Add(Json.Obj("name", r.Name, "pass", pass == "1" ? (object)true : pass == "0" ? (object)false : null, "reviewed", state == "pass" ? "ok" : "ng", "values", values));
            }
            return list;
        }

        public static List<JobDocument.ImageRun> LoadRuns(string jobPath)
        {
            var list = new List<JobDocument.ImageRun>();
            var dir = Folder(jobPath);
            var runsPath = Path.Combine(dir, "runs.json");
            if (!File.Exists(runsPath)) return list;
            var all = Json.Parse(File.ReadAllText(runsPath, Encoding.UTF8)) as JsonObject;
            if (all == null) return list;
            foreach (var kv in all)
            {
                var o = kv.Value as JsonObject;
                if (o == null) continue;
                var run = new JobDocument.ImageRun { Name = kv.Key, Set = o.Str("set"), Reviewed = o.Str("reviewed"), Description = o.Str("description") };
                var res = o.Obj("results");
                if (res != null) foreach (var r in res) run.Results[r.Key] = Json.AsString(r.Value);
                var shot = o.Str("screenshot");
                if (shot != null) run.ScreenshotPath = Path.Combine(dir, shot.Replace('/', '\\'));
                list.Add(run);
            }
            return list;
        }

        /// <summary>Builds (or refreshes) the package. Text fields fall back to the design's "about"/"maintenance".</summary>
        public static JsonObject Build(Toolbox tb, string jobPath, string title, string summary, string maintenance)
        {
            var name = Path.GetFileNameWithoutExtension(jobPath);
            var dir = Folder(jobPath);
            Directory.CreateDirectory(dir);
            JsonObject design = null;
            var designPath = DesignPath(jobPath);
            if (File.Exists(designPath)) { try { design = Json.Parse(File.ReadAllText(designPath, Encoding.UTF8)) as JsonObject; } catch (Exception) { } }
            var layout = design == null ? null : design.Obj("layout");
            title = title ?? (design == null ? null : design.Str("title")) ?? (layout == null ? null : layout.Str("title")) ?? name;
            summary = summary ?? (design == null ? null : design.Str("about")) ??
                      "This In-Sight spreadsheet job was designed by Claude and built in In-Sight Vision Suite, which also saved and signed it. " +
                      "Every tool in it is a standard Cognex In-Sight function. The sections below explain what each part of the sheet does, which settings " +
                      "are safe to change, what the job reports and how fast it runs.";
            maintenance = maintenance ?? (design == null ? null : design.Str("maintenance")) ??
                          "- Change settings only in the yellow boxes of STEP 1; they are named Setting_* so they can also be set from an HMI or PLC.\n" +
                          "- After changing the part, lighting or camera position, run the test images again (ask Claude: run the job on the test images) and compare the results and times with this report.\n" +
                          "- Keep this package with the job: the design file rebuilds the job from scratch if it is ever lost.";
            var legend = design == null ? null : design.Str("legend");

            // picture of the sheet
            var sheetPng = Path.Combine(dir, name + "-sheet.png");
            int lastRow = 60;
            try
            {
                var a = JobArchive.Load(jobPath);
                Sheet sh;
                if (!a.Sheets.TryGetValue("Inspection", out sh)) sh = a.Sheets.Values.First();
                // show the top of the sheet (title, settings, results, steps) and the first rows of any table
                var firstTable = sh.Cells.Where(c => c.Style.Contains("rgba(64,64,64") && c.IsText).Select(c => c.Row).DefaultIfEmpty(55).Min();
                lastRow = Math.Min(Math.Max(firstTable + 8, 20), 70);
                File.WriteAllBytes(sheetPng, SheetPreview.Render(sh, 0, lastRow, 0, 23, 2000));
            }
            catch (Exception ex) { Log.Write("Sheet picture failed: " + ex.Message); sheetPng = null; }

            if (File.Exists(designPath)) File.Copy(designPath, Path.Combine(dir, name + ".design.json"), true);
            var runs = LoadRuns(jobPath);
            // the image labels (images.json in the job folder): the report flags an OK or NG against its label
            var sets = JobFolders.Load(Path.GetDirectoryName(jobPath));
            if (sets != null) foreach (var r in runs) r.Label = sets.LabelOf(r.Name);
            var html = Path.Combine(dir, name + ".html");
            var app = WithProjectMemory(tb, jobPath, design == null ? null : design.Obj("application"));
            // the camera: as the application names it, else the camera chosen in Quick Start
            var proposed = app == null ? null : app.Obj("proposed_system");
            var info = Reference.Camera(proposed != null && proposed.Str("camera") != null ? Regex.Match(proposed.Str("camera"), @"IS\s?[\w-]+|ISL38-\d+", RegexOptions.IgnoreCase).Value.Replace(" ", "") : null)
                       ?? Reference.Camera(tb.Cfg.DefaultModel);
            JobDocument.ReportCamera cam = info == null ? null : new JobDocument.ReportCamera
            {
                Model = info.Model, Family = info.Family, Width = info.Width, Height = info.Height, PixelUm = info.PixelUm,
                SensorW = info.SensorWidthMm, SensorH = info.SensorHeightMm, Color = info.Color
            };
            JobDocument.RenderImage = ReportImage;
            JobDocument.Note = Log.Write;
            JobDocument.Write(jobPath, tb.Cfg.Display(jobPath), html, title, summary, maintenance, runs, f =>
            {
                try { return tb.Help.SummaryOf(f); } catch (Exception) { return ""; }
            }, File.Exists(designPath) ? tb.Cfg.Display(designPath) : null, sheetPng, legend, app, cam);
            var pdf = Path.Combine(dir, name + ".pdf");
            string pdfNote;
            if (!PrintToPdf(html, ref pdf, out pdfNote)) { pdf = null; Log.Write("No PDF: " + pdfNote); }
            else if (pdfNote != null) Log.Write(pdfNote);

            // one file to download: the folder plus the signed job
            var zip = Path.Combine(dir, name + "-package.zip");
            var tmp = Path.Combine(Path.GetTempPath(), "isvs-pkg-" + Guid.NewGuid().ToString("N") + ".zip");
            using (var z = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                z.CreateEntryFromFile(jobPath, Path.GetFileName(jobPath), CompressionLevel.Optimal);
                foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    if (string.Equals(f, zip, StringComparison.OrdinalIgnoreCase)) continue;
                    // the bench's working files (every cell of every recorded image, its predictions) are Claude's, not the customer's
                    var fn = Path.GetFileName(f);
                    if (string.Equals(fn, BenchRecordings.RecordedFile, StringComparison.OrdinalIgnoreCase) || string.Equals(fn, BenchRecordings.PredictedFile, StringComparison.OrdinalIgnoreCase)) continue;
                    z.CreateEntryFromFile(f, f.Substring(dir.Length + 1).Replace('\\', '/'), CompressionLevel.Optimal);
                }
            }
            if (File.Exists(zip)) File.Delete(zip);
            File.Move(tmp, zip);

            return Json.Obj("folder", dir, "report", html, "pdf", pdf, "pdfNote", pdfNote, "sheet", sheetPng, "design", File.Exists(designPath) ? designPath : null, "zip", zip, "runs", runs.Count);
        }

        /// <summary>
        /// The report's application block with the project memory added (the design file is not changed): the user's
        /// requirements (source user only) as rows the block does not already have, and open questions and camera checks
        /// as next steps. Only for a job inside the chosen project folder.
        /// </summary>
        static JsonObject WithProjectMemory(Toolbox tb, string jobPath, JsonObject app)
        {
            var project = tb.Cfg.DefaultProject;
            if (string.IsNullOrEmpty(project) || !Session.ProjectConfirmed || !Setup.IsInside(jobPath, project)) return app;
            var path = Memory.PathFor(project);
            if (!File.Exists(path)) return app;
            List<JsonObject> active;
            try { active = Memory.Entries(Memory.Load(path)).Where(Memory.IsActive).ToList(); }
            catch (Exception) { return app; }
            var reqs = active.Where(e => e.Str("kind") == "requirement" && e.Str("source") == "user").ToList();
            var open = active.Where(e => e.Str("kind") == "question" || e.Str("kind") == "camera_check").ToList();
            if (reqs.Count == 0 && open.Count == 0) return app;
            var o = app == null ? new JsonObject() : (JsonObject)Json.Parse(Json.Write(app));

            // rows the block already has (same label or same value) stay as Claude wrote them
            var have = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string, string> row = (l, v) => { have.Add((l ?? "").Trim()); if (!string.IsNullOrWhiteSpace(v)) have.Add("=" + v.Trim()); };
            Action<object> collect = rows =>
            {
                foreach (var r in (rows as List<object>) ?? new List<object>())
                {
                    var pair = r as List<object>;
                    var obj = r as JsonObject;
                    if (pair != null && pair.Count > 0) row(Json.AsString(pair[0]), pair.Count > 1 ? Json.AsString(pair[1]) : null);
                    else if (obj != null) row(obj.Str("label") ?? obj.Str("name"), obj.Str("value"));
                }
                var dict = rows as JsonObject;
                if (dict != null) foreach (var kv in dict) row(kv.Key, Json.AsString(kv.Value));
            };
            var groups = o["requirements"] as JsonObject;
            var list = o["requirements"] as List<object>;
            if (groups != null) foreach (var kv in groups) collect(kv.Value);
            if (list != null) foreach (var g in list.OfType<JsonObject>()) collect(g["rows"]);
            var add = new List<object>();
            foreach (var e in reqs)
            {
                var label = RequirementLabel(e);
                var value = Memory.Show(e["value"]);
                value = value.Length > 0 ? value + (e.Str("unit") != null ? " " + e.Str("unit") : "") : e.Str("text") ?? "";
                if (value.Length == 0 || have.Contains(label) || have.Contains("=" + value.Trim())) continue;
                row(label, value);
                add.Add(Json.Arr(label, value));
            }
            if (add.Count > 0)
            {
                if (list != null) list.Add(Json.Obj("group", "Stated requirements", "rows", add));
                else
                {
                    if (groups == null) { groups = new JsonObject(); o["requirements"] = groups; }
                    var stated = groups.Arr("Stated requirements");
                    if (stated != null) stated.AddRange(add); else groups["Stated requirements"] = add;
                }
            }
            var next = o.Arr("next_steps") ?? new List<object>();
            foreach (var e in open.Take(6))
            {
                var text = (e.Str("kind") == "question" ? "Open question: " : "Camera check: ") + (e.Str("text") ?? Memory.Describe(e, 160));
                if (!next.Any(x => string.Equals(Json.AsString(x), text, StringComparison.OrdinalIgnoreCase))) next.Add(text);
            }
            if (next.Count > 0) o["next_steps"] = next;
            return o;
        }

        /// <summary>"processing_budget_ms" → "Processing budget"; a requirement without a key is labelled by its kind.</summary>
        static string RequirementLabel(JsonObject e)
        {
            var key = e.Str("key");
            if (string.IsNullOrEmpty(key)) return "Requirement";
            var words = key.Split(new[] { '_', '-', ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (words.Count > 1 && new[] { "ms", "ppm", "mm", "um", "deg", "s", "pct", "hz", "px" }.Contains(words[words.Count - 1].ToLowerInvariant())) words.RemoveAt(words.Count - 1);
            var s = string.Join(" ", words.ToArray());
            return s.Length == 0 ? "Requirement" : char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        private static byte[] ToJpeg(byte[] png, int maxSide, long quality)
        {
            using (var ms = new MemoryStream(png))
            using (var src = new System.Drawing.Bitmap(ms))
            {
                double s = Math.Min(1.0, (double)maxSide / Math.Max(src.Width, src.Height));
                int w = Math.Max(1, (int)(src.Width * s)), h = Math.Max(1, (int)(src.Height * s));
                using (var dst = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                {
                    using (var g = System.Drawing.Graphics.FromImage(dst))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.DrawImage(src, 0, 0, w, h);
                    }
                    var enc = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);
                    var ep = new System.Drawing.Imaging.EncoderParameters(1);
                    ep.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                    using (var outMs = new MemoryStream()) { dst.Save(outMs, enc, ep); return outMs.ToArray(); }
                }
            }
        }

        /// <summary>
        /// Prints the report to PDF with Microsoft Edge (part of Windows 10/11; Chrome as a fallback) in headless mode
        /// with its own temporary profile, so it never touches the user's browser. The report's CSS sets 16:9 pages.
        /// </summary>
        /// <remarks>When the old PDF is open in a viewer it cannot be replaced: the new one is saved beside it as
        /// "&lt;name&gt; (HH.mm).pdf", <paramref name="pdf"/> points to it and <paramref name="note"/> says so.</remarks>
        public static bool PrintToPdf(string html, ref string pdf, out string note)
        {
            note = null;
            var browser = FindBrowser();
            if (browser == null) { note = "Microsoft Edge / Chrome not found"; return false; }
            // a profile of its own each time: a second headless browser on a profile that is in use hands the job to the
            // first one and exits without printing
            var profile = Path.Combine(Path.GetTempPath(), "isvs-mcp-pdf-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            // profiles left by earlier prints whose browser was still closing
            try
            {
                foreach (var d in Directory.GetDirectories(Path.GetTempPath(), "isvs-mcp-pdf-*"))
                    if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddHours(-1)) try { Directory.Delete(d, true); } catch (Exception) { }
            }
            catch (Exception) { }
            var tmp = pdf + ".tmp";
            try
            {
                if (File.Exists(tmp)) File.Delete(tmp);
                var args = "--headless=new --disable-gpu --no-first-run --no-default-browser-check --disable-extensions --no-pdf-header-footer " +
                           "--run-all-compositor-stages-before-draw --virtual-time-budget=8000 --user-data-dir=\"" + profile + "\" " +
                           "--print-to-pdf=\"" + tmp + "\" \"" + new Uri(html).AbsoluteUri + "\"";
                var psi = new System.Diagnostics.ProcessStartInfo(browser, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    var errTask = p.StandardError.ReadToEndAsync();
                    p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(90000)) { try { p.Kill(); } catch (Exception) { } note = "the browser did not finish in 90 s"; return false; }
                    // the browser that was started can hand the printing to a child process and exit first: wait until the
                    // file is there and has stopped growing
                    long last = -1;
                    for (int t0 = Environment.TickCount; Environment.TickCount - t0 < 30000; System.Threading.Thread.Sleep(300))
                    {
                        long len = File.Exists(tmp) ? new FileInfo(tmp).Length : -1;
                        if (len >= 1000 && len == last) break;
                        last = len;
                    }
                    if (!File.Exists(tmp) || new FileInfo(tmp).Length < 1000)
                    {
                        var err = errTask.IsCompleted ? (errTask.Result ?? "").Trim().Split('\n').LastOrDefault() : null;
                        note = "no PDF written" + (string.IsNullOrEmpty(err) ? "" : " (" + err + ")");
                        return false;
                    }
                }
                try
                {
                    if (File.Exists(pdf)) File.Delete(pdf);
                    File.Move(tmp, pdf);
                    // copies saved while the PDF was open are out of date now
                    foreach (var old in Directory.GetFiles(Path.GetDirectoryName(pdf), Path.GetFileNameWithoutExtension(pdf) + " (*).pdf"))
                        try { File.Delete(old); } catch (IOException) { }
                }
                catch (IOException)
                {
                    // open in a PDF viewer or a browser tab: keep it and save the new report beside it
                    var alt = Path.Combine(Path.GetDirectoryName(pdf), Path.GetFileNameWithoutExtension(pdf) + " (" + DateTime.Now.ToString("HH.mm") + ").pdf");
                    if (File.Exists(alt)) File.Delete(alt);
                    File.Move(tmp, alt);
                    note = Path.GetFileName(pdf) + " is open in another program, so the new report is " + Path.GetFileName(alt) + ".";
                    pdf = alt;
                }
                return true;
            }
            catch (Exception ex) { note = ex.Message; return false; }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { }
                try { if (Directory.Exists(profile)) Directory.Delete(profile, true); } catch (Exception) { }
            }
        }

        private static string FindBrowser()
        {
            foreach (var exe in new[] { "msedge.exe", "chrome.exe" })
            {
                foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
                {
                    try
                    {
                        using (var k = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe))
                        {
                            var v = k == null ? null : k.GetValue("") as string;
                            if (!string.IsNullOrEmpty(v) && File.Exists(v.Trim('"'))) return v.Trim('"');
                        }
                    }
                    catch (Exception) { }
                }
            }
            foreach (var p in new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) + @"\Microsoft\Edge\Application\msedge.exe",
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + @"\Microsoft\Edge\Application\msedge.exe",
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + @"\Google\Chrome\Application\chrome.exe"
            })
                if (File.Exists(p)) return p;
            return null;
        }

        /// <summary>Where a job's package files are (for the in-chat job report panel).</summary>
        public static JsonObject Paths(string jobPath)
        {
            var dir = Folder(jobPath);
            var name = Path.GetFileNameWithoutExtension(jobPath);
            var pdf = Path.Combine(dir, name + ".pdf");
            return Json.Obj("job", jobPath, "folder", dir, "report", File.Exists(pdf) ? pdf : Path.Combine(dir, name + ".html"), "html", Path.Combine(dir, name + ".html"),
                            "pdf", File.Exists(pdf) ? pdf : null, "zip", Path.Combine(dir, name + "-package.zip"),
                            "design", File.Exists(DesignPath(jobPath)) ? DesignPath(jobPath) : null);
        }

        /// <summary>Text + links for a tool result.</summary>
        public static ToolResult Describe(Toolbox tb, JsonObject pkg, ToolResult r, bool withPicture)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Job package (open it, or download the .zip):");
            if (pkg["pdf"] != null) sb.AppendLine("  Report PDF (job and application overview, Cognex style):  " + Json.AsString(pkg["pdf"]));
            if (pkg.Str("pdfNote") != null) sb.AppendLine("  (" + pkg.Str("pdfNote") + ")");
            sb.AppendLine("  Report:  " + Json.AsString(pkg["report"]));
            if (pkg["sheet"] != null) sb.AppendLine("  Sheet picture:  " + Json.AsString(pkg["sheet"]));
            if (pkg["design"] != null) sb.AppendLine("  Design (layout template, reusable):  " + Json.AsString(pkg["design"]));
            sb.AppendLine("  Everything incl. the signed job (.zip):  " + Json.AsString(pkg["zip"]));
            sb.AppendLine("  Folder:  " + Json.AsString(pkg["folder"]) + "   (" + Json.AsInt(pkg["runs"]) + " test image(s) in the report)");
            sb.Append("Offer to open the report (open_path) or send these files to the user if your app can attach files.");
            r.Text(sb.ToString());
            var job = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Json.AsString(pkg["folder"]))), Path.GetFileName(Json.AsString(pkg["folder"])) + ".jobx");
            var st = r.Structured ?? new JsonObject();
            foreach (var kv in Paths(job)) st[kv.Key] = kv.Value;
            r.Structured = st;
            if (pkg["pdf"] != null) r.FileLink(Json.AsString(pkg["pdf"]), "Job and application report (PDF)");
            r.FileLink(Json.AsString(pkg["report"]), "Job report (HTML, opens in any browser)");
            r.FileLink(Json.AsString(pkg["zip"]), "Job package: report, design, screenshots and the signed .jobx");
            if (withPicture && pkg["sheet"] != null && File.Exists(Json.AsString(pkg["sheet"])))
                r.Image(File.ReadAllBytes(Json.AsString(pkg["sheet"])), "image/png");
            return r;
        }
    }
}
