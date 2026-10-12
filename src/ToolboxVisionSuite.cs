using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace IsvsMcp
{
    /// <summary>Tools that drive the running In-Sight Vision Suite (status, one-call import, snapshots).</summary>
    public sealed partial class Toolbox
    {
        private void RegisterVisionSuiteTools(McpServer server, JsonObject cellItem)
        {
            server.Tools.Add(new ToolDef
            {
                Name = "vision_suite_status",
                Title = "Vision Suite status",
                Description = "Reports whether In-Sight Vision Suite is running, which job is open, Online/Offline and the last run time; optionally returns a screenshot of the image, spreadsheet or whole window.",
                InputSchema = S.Object(S.Props(
                    "screenshot", S.Enum("Include a screenshot (default none).", "none", "image", "sheet", "display", "window"),
                    "max_size", S.Int("Longest side of the screenshot in pixels (default 1600).", 200, 4096))),
                Handler = VisionSuiteStatus
            });
            server.Tools.Add(new ToolDef
            {
                Name = "import_to_vision_suite",
                Title = "Build job in Vision Suite",
                ReadOnly = false,
                Meta = UiMeta(JobReportUi),
                Description =
                    "Turns a Claude design into a real, signed .jobx in one call, with no manual steps. Describe the job with 'layout' (the standard layout " +
                    "template: title, notes, settings, steps of Cognex tools, results, per-part tables; see isvs://guide/design-files) and/or exact 'cells'. " +
                    "Through Windows UI Automation it: (1) saves the job open in Vision Suite to a backup, (2) starts from a NEW BLANK JOB (start_from='blank': only " +
                    "A0 = AcquireImage exists; the design places every tool, including training its own PatMax pattern), opens base_job, or edits the open job " +
                    "(start_from='open'), (3) loads 'image' (the training image), (4) pastes all cells at once, (5) runs the 'then' steps (e.g. a Train setting back " +
                    "to 0), (6) checks the job on the image ('verify') - nothing is saved if a check fails, (7) Save Job As save_as (Vision Suite signs it), " +
                    "(8) re-reads the saved file, reports every named Result_*/Speed_* value (Speed_TotalMs = total inspection time) and writes the job package " +
                    "(report, sheet picture, design file, .zip) to Claude-Docs. ALWAYS run dry_run=true and preview_sheet first. Needs Vision Suite connected " +
                    "and Offline (quick_start); tell the user not to touch Vision Suite meanwhile. A long build returns a task id: then call wait_for_task. " +
                    "'WebException: NotFound' from Vision Suite means it rejected a cell (name, timer function or syntax rule), never the size.",
                InputSchema = S.Object(S.Props(
                    "spec_file", S.Str("JSON file holding the whole design (all other fields); fields passed directly override it."),
                    "start_from", S.Enum("'blank' = File > New Job (recommended: the job is built from scratch); 'open' = change only the listed cells of the job open in Vision Suite (base_job = its file); omit to start from base_job.", "blank", "open"),
                    "layout", S.FreeObject("The job in the standard layout template (see isvs://guide/design-files): {title, notes[], settings[{name,label,min,max,value,unit,after_build}], " +
                                           "results[{name,label,formula,pass,unit,decimals}], steps[{title,rows[{name,label,formula|formulas[],note,timed}]}], banner{details,rotated_setting}, " +
                                           "tables[{name,title,rows,timed,columns[{head,formula|text,enable,decimals,style}]}], speed{time_limit_ms}}. Formulas refer to items as {Name}; " +
                                           "tables use {i} {r} {c:Head} {first:Head} {last:Head}. Settings become Setting_*, results Result_*, timing Speed_*."),
                    "about", S.Str("Plain-English summary of what the job does and how (goes into the job report)."),
                    "maintenance", S.Str("What to look after / how to adjust it (job report). Lines starting with '- ' become bullets."),
                    "legend", S.Str("What the colours on the image mean (job report), e.g. 'Green = PASS, red = FAIL'."),
                    "base_job", S.Str("Existing signed .jobx to start from instead of a blank job (keeps its cells outside 'range')."),
                    "save_as", S.Str("Output .jobx. A bare file name goes into the project folder (blank start) or next to base_job. Never overwritten unless overwrite=true."),
                    "image", S.Str("Image file to load (Vision Suite Open Image) before pasting - the image a pattern is trained on. Preferred over 'frame'."),
                    "frame", S.Str("Filmstrip frame to show before pasting, e.g. '0012' (less reliable than 'image')."),
                    "verify", S.FreeObject("Checks on the loaded image before saving (nothing is saved if one fails): {max_errors:0 (cells allowed to show #ERR), " +
                                           "trained_cell:'D22' (must be 1), expect:{'Result_PartsFound':[10,200], 'Model_Trained':1}}. Ring-shaped parts can also be compared with " +
                                           "locally detected rings: {x_cells:'D29:D208', y_cells:'E29:E208', ring_radius:87, region:[l,t,r,b], band:280, max_offset:20, min_precision:0.9, min_recall:0.8}."),
                    "range", S.Str("Paste block, e.g. 'B0:X385'. Every cell in it is replaced: listed cells are written, the rest cleared. Default: bounding box of 'cells'. Must not include A0."),
                    "cells", S.Array(cellItem, "Cells to write."),
                    "then", S.Array(S.Object(S.Props(
                        "note", S.Str("What this step does, e.g. 'stop training'."),
                        "cells", S.Array(cellItem, "Cells to paste in this step."),
                        "wait_ms", S.Int("Wait after the step (default 1500).", 0, 60000))), "Steps after the main paste, in order (e.g. a training trigger set back to 0)."),
                    "sheet", S.Str("Sheet name (default 'Inspection')."),
                    "overwrite", S.Bool("Allow replacing an existing save_as file (default false)."),
                    "backup_current", S.Bool("Save the job that is open in Vision Suite to <save_as folder>/Claude-Backups first (default true). Only set false if the user said the open job can be discarded."),
                    "allow_errors", S.Bool("Continue even if static validation finds errors (default false)."),
                    "dry_run", S.Bool("Validate and show the plan without touching Vision Suite (default false)."))),
                Handler = ImportToVisionSuite
            });
            server.Tools.Add(new ToolDef
            {
                Name = "preview_sheet",
                Title = "Preview spreadsheet layout",
                Description = "Renders a design as the In-Sight spreadsheet will show it (fills, fonts, number formats, text running into empty " +
                              "neighbours, EditInt boxes) WITHOUT touching Vision Suite - show it to the user and fix the layout before import_to_vision_suite. " +
                              "Takes the same design as import_to_vision_suite (layout and/or cells, inline or spec_file). Formulas show the function they call.",
                InputSchema = S.Object(S.Props(
                    "spec_file", S.Str("JSON file holding the import design."),
                    "start_from", S.Enum("'blank' or omit to use base_job.", "blank"),
                    "base_job", S.Str("Existing .jobx the design is pasted onto."),
                    "layout", S.FreeObject("Layout template (as for import_to_vision_suite)."),
                    "image", S.Str("Training image (its size places the result text)."),
                    "cells", S.Array(cellItem, "Cells (as for import_to_vision_suite)."),
                    "rows", S.Str("Rows to show, e.g. '0-40' (default 0-45)."),
                    "cols", S.Str("Columns to show, e.g. 'A-X' (default A-X)."),
                    "max_width", S.Int("Width of the returned image in pixels (default 1800).", 400, 4000))),
                Handler = PreviewSheet
            });
            server.Tools.Add(new ToolDef
            {
                Name = "vision_suite_run_images",
                Title = "Run job on test images",
                ReadOnly = false,
                Meta = UiMeta(JobReportUi),
                Description = "Runs the job that is open in Vision Suite on each test image and reports, per image, every named result cell " +
                              "(Claude-built jobs name them Result_* and Speed_*; Speed_TotalMs is the total inspection time in ms), the #ERR count and a screenshot. " +
                              "Each image's numbers come from a copy Vision Suite saves into <job folder>/Claude-Runs; the job file itself is re-opened at the end, and the " +
                              "job package (report with a results table, screenshots, .zip) is refreshed. Always report the inspection time per image to the user. " +
                              "Takes about 5-25 s per image; a long run returns a task id (call wait_for_task).",
                InputSchema = S.Object(S.Props(
                    "images", S.StrArray("Image files or a folder to run on, loaded with Vision Suite's Open Image (recommended)."),
                    "frames", S.StrArray("Filmstrip frame labels to run instead, e.g. ['0012','0013']. Default: every frame in the filmstrip."),
                    "job_file", S.Str("The .jobx that is open in Vision Suite (default: found by the open job's name in the workspace)."),
                    "screenshots", S.Bool("Return an image-pane screenshot per frame (default true)."),
                    "max_size", S.Int("Longest side of each screenshot (default 1200).", 200, 4096))),
                Handler = VisionSuiteRunImages
            });
            server.Tools.Add(new ToolDef
            {
                Name = "vision_suite_snapshot",
                Title = "Run on image & capture",
                Description = "Shows what Vision Suite shows, big, in the chat: optionally loads an image file (or a filmstrip frame) so the job runs on it, " +
                              "then returns a screenshot of the In-Sight image with its graphics (or the sheet / whole display).",
                InputSchema = S.Object(S.Props(
                    "image", S.Str("Image file to load first (Open Image), e.g. 'images/part_07.bmp' in the project folder."),
                    "frame", S.Str("Filmstrip frame label, e.g. '0013'. Omit both to capture the current image."),
                    "part", S.Enum("What to capture (default image).", "image", "sheet", "display", "window"),
                    "max_size", S.Int("Longest side in pixels (default 1600).", 200, 4096)))
                ,
                Handler = VisionSuiteSnapshot
            });
            server.Tools.Add(new ToolDef
            {
                Name = "document_job",
                Title = "Job report & package",
                ReadOnly = false,
                Meta = UiMeta(JobReportUi),
                Description = "Writes (or refreshes) the job package next to a job: a well-formatted report (.html: overview, results and speed per test image, " +
                              "step-by-step walkthrough, settings, Cognex functions used, screenshots, maintenance), a picture of the sheet, the design file and a " +
                              ".zip of everything including the signed .jobx. import_to_vision_suite and vision_suite_run_images do this automatically; call it to " +
                              "change the wording (title, about, maintenance, legend) or after editing a job by hand. open=true opens the report on the user's PC.",
                InputSchema = S.Object(S.Props(
                    "job", S.Str("The .jobx (absolute or workspace-relative)."),
                    "title", S.Str("Report title (default: the layout title or job name)."),
                    "about", S.Str("Overview in plain English (default: the design's 'about')."),
                    "maintenance", S.Str("How to look after the job; '- ' lines become bullets (default: the design's 'maintenance')."),
                    "legend", S.Str("What the colours on the image mean."),
                    "open", S.Bool("Open the report in the browser on the user's PC (default false).")), "job"),
                Handler = DocumentJob
            });
            server.Tools.Add(new ToolDef
            {
                Name = "job_report_view",
                Title = "Job report (panel)",
                // only the in-chat job report panel calls this (it returns the whole report page)
                Meta = Json.Obj("ui", Json.Obj("visibility", Json.Arr("app"))),
                Description = "Returns the HTML of a job's report for the in-chat job report panel. Not for the model: use document_job.",
                InputSchema = S.Object(S.Props("job", S.Str("The .jobx.")), "job"),
                Handler = JobReportView
            });
        }

        private ToolResult JobReportView(JsonObject args)
        {
            var job = Cfg.Resolve(args.Str("job"));
            var html = Path.Combine(JobPackage.Folder(job), Path.GetFileNameWithoutExtension(job) + ".html");
            JsonObject pkg = null;
            if (!File.Exists(html) || File.GetLastWriteTimeUtc(html) < File.GetLastWriteTimeUtc(job)) pkg = JobPackage.Build(this, job, null, null, null);
            var r = new ToolResult().Text("Job report of " + Cfg.Display(job) + " shown in the chat.");
            var o = JobPackage.Paths(job);
            o["html"] = File.ReadAllText(html, Encoding.UTF8);
            o["title"] = Path.GetFileNameWithoutExtension(job);
            r.Structured = o;
            return r;
        }

        private ToolResult DocumentJob(JsonObject args)
        {
            var job = Cfg.Resolve(args.Str("job"));
            if (!job.EndsWith(".jobx", StringComparison.OrdinalIgnoreCase)) throw new ToolException("job must be a .jobx file.");
            if (args.Has("about") || args.Has("maintenance") || args.Has("legend") || args.Has("title"))
            {
                // keep the wording with the design so later refreshes reuse it
                var dp = JobPackage.DesignPath(job);
                var design = File.Exists(dp) ? Json.Parse(File.ReadAllText(dp, Encoding.UTF8)) as JsonObject ?? new JsonObject() : new JsonObject();
                foreach (var k in new[] { "title", "about", "maintenance", "legend" }) if (args.Has(k)) design[k] = args[k];
                JobPackage.SaveDesign(job, design);
            }
            var pkg = JobPackage.Build(this, job, null, null, null);
            var r = new ToolResult().Text("Job package for " + Cfg.Display(job) + " is ready.");
            JobPackage.Describe(this, pkg, r, true);
            if (args.Bool("open")) { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Json.AsString(pkg["report"])) { UseShellExecute = true }); r.Text("Opened the report on the user's PC."); }
            return r;
        }

        /// <summary>
        /// Expands a design's "layout" (the standard layout template) into cells, merges the hand-placed "cells"
        /// (they win at the same address) and resolves {Name} references. Designs without a layout pass through.
        /// </summary>
        private JsonObject ExpandDesign(JsonObject args, List<string> notes)
        {
            var layout = args.Obj("layout");
            if (layout == null) return args;
            int w = 0, h = 0;
            if (args.Has("image")) { try { var set = Setup.Images(ResolveInProject(args.Str("image"))); w = set.Width; h = set.Height; } catch (ToolException) { } }
            var lay = JobLayout.Expand(layout, w, h);
            var raw = (args.Arr("cells") ?? new List<object>()).OfType<JsonObject>().Select(c => { var x = new JsonObject(); foreach (var kv in c) x[kv.Key] = kv.Value; return (object)x; }).ToList();
            JobLayout.ResolveCells(raw, lay);
            var rawAddrs = new HashSet<string>(raw.OfType<JsonObject>().Select(c => CellAddr.Normalize(c.Str("cell"))), StringComparer.OrdinalIgnoreCase);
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
                var st2 = new JsonObject(); foreach (var kv in st) st2[kv.Key] = kv.Value; st2["cells"] = stc;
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
            notes.Add("Layout template: " + string.Join("; ", lay.Map.ToArray()) + "." + (replaced > 0 ? " " + replaced + " layout cell(s) replaced by hand-placed cells." : ""));
            notes.Add("Named cells: " + string.Join(", ", lay.Names.Where(kv => kv.Key.Contains("_") || !lay.Names.ContainsKey("Setting_" + kv.Key) && !lay.Names.ContainsKey("Result_" + kv.Key))
                                                                    .Select(kv => kv.Key + "=" + kv.Value.Replace("$", "")).Take(80).ToArray()));
            return copy;
        }

        /// <summary>A path given by the user: absolute, relative to the project folder chosen in quick_start, or
        /// relative to a workspace folder.</summary>
        public string ResolveInProject(string p, bool mustExist = true)
        {
            if (string.IsNullOrWhiteSpace(p)) throw new ToolException("A path is required.");
            p = Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'));
            if (!Path.IsPathRooted(p) && !string.IsNullOrEmpty(Cfg.DefaultProject) && Directory.Exists(Cfg.DefaultProject))
            {
                var inProject = Path.GetFullPath(Path.Combine(Cfg.DefaultProject, p.Replace('/', '\\')));
                if ((File.Exists(inProject) || Directory.Exists(inProject)) && Cfg.IsInsideRoots(inProject)) return inProject;
            }
            return Cfg.Resolve(p, mustExist);
        }

        /// <summary>Loads a design from spec_file (if given); fields passed directly override the file.</summary>
        private JsonObject WithSpecFile(JsonObject args)
        {
            var f = args.Str("spec_file");
            if (string.IsNullOrEmpty(f)) return args;
            var spec = Json.Parse(File.ReadAllText(ResolveInProject(f), Encoding.UTF8)) as JsonObject;
            if (spec == null) throw new ToolException("spec_file is not a JSON object.");
            foreach (var kv in args) if (kv.Key != "spec_file") spec[kv.Key] = kv.Value;
            return spec;
        }

        private ToolResult PreviewSheet(JsonObject args)
        {
            args = WithSpecFile(args);
            var layoutNotes = new List<string>();
            args = ExpandDesign(args, layoutNotes);
            var cells = args.Arr("cells") ?? new List<object>();
            Sheet sheet;
            if (args.Str("start_from") == "blank" || !args.Has("base_job"))
                sheet = JobBuilder.BuildBlank(Json.Obj("cells", cells, "then", args.Arr("then") ?? new List<object>()), null, null).Sheet;
            else
            {
                var spec = Json.Obj("cells", cells);
                if (args.Has("range")) spec["delete"] = args.Str("range");
                sheet = JobBuilder.Build(Cfg.Resolve(args.Str("base_job")), spec, null, null).Sheet;
            }
            var lastRow = sheet.Cells.Select(c => c.Row).DefaultIfEmpty(0).Max();
            var rows = (args.Str("rows") ?? ("0-" + Math.Min(lastRow, 45))).Split('-');
            var cols = (args.Str("cols") ?? "A-X").Split('-');
            int r0 = int.Parse(rows[0]), r1 = int.Parse(rows[rows.Length - 1]);
            int c0 = char.ToUpperInvariant(cols[0][0]) - 'A', c1 = char.ToUpperInvariant(cols[cols.Length - 1][0]) - 'A';
            var png = SheetPreview.Render(sheet, r0, r1, c0, c1, Json.AsInt(args["max_width"] ?? 1800, 1800));
            return new ToolResult().Text("Layout preview, rows " + r0 + "-" + r1 + ", columns " + (char)('A' + c0) + "-" + (char)('A' + c1) +
                                         " (" + sheet.Cells.Count() + " cells in the design, last row " + lastRow + "; formulas show the function they call - values appear once the job runs)." +
                                         (layoutNotes.Count > 0 ? "\n" + string.Join("\n", layoutNotes.ToArray()) : ""))
                                   .Image(png, "image/png");
        }

        private ToolResult VisionSuiteRunImages(JsonObject args)
        {
            var main = VisionSuiteUi.MainWindow();
            var status = VisionSuiteUi.Status();
            if (!string.Equals(status.Str("runMode"), "Offline", StringComparison.OrdinalIgnoreCase)) throw new ToolException("Put Vision Suite Offline first.");
            var title = VisionSuiteImport.CurrentJobTitle(main) ?? "";
            var jobName = title.Split('@')[0];
            string jobFile = args.Has("job_file") ? ResolveInProject(args.Str("job_file")) : FindJobFile(jobName);
            if (jobFile == null) throw new ToolException("Could not find '" + jobName + ".jobx' in the workspace folders; pass job_file (the file that is open in Vision Suite).");
            // Images by file (Vision Suite's Open Image) are reliable; filmstrip frames are the fallback.
            var images = new List<string>();
            foreach (var x in args.Arr("images") ?? new List<object>())
            {
                var pth = ResolveInProject(Json.AsString(x));
                if (Directory.Exists(pth)) images.AddRange(Directory.GetFiles(pth).Where(ImageTools.IsImage).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
                else images.Add(pth);
            }
            var frames = images.Count > 0 ? images : args.Arr("frames") != null ? args.Arr("frames").Select(Json.AsString).ToList() : VisionSuiteImport.FrameNames(main);
            if (frames.Count == 0) throw new ToolException("No images: pass 'images' (files or a folder) or load the test images into the Record/Playback filmstrip.");
            var runDir = Path.Combine(Path.GetDirectoryName(jobFile), "Claude-Runs");
            Directory.CreateDirectory(runDir);
            bool shots = !args.Has("screenshots") || args.Bool("screenshots");
            int maxSize = Json.AsInt(args["max_size"] ?? 1200, 1200);
            return Tasks.Run("vision_suite_run_images", say => RunImages(main, jobFile, frames, images.Count > 0, runDir, shots, maxSize, say));
        }

        private ToolResult RunImages(System.Windows.Automation.AutomationElement main, string jobFile, List<string> frames, bool byFile, string runDir, bool shots, int maxSize, Action<string> say)
        {
            var sb = new StringBuilder();
            var result = new ToolResult();
            sb.AppendLine("Job: " + Cfg.Display(jobFile) + " - " + frames.Count + " image(s). Each image's results come from a copy Vision Suite saved after running on it (" + Cfg.Display(runDir) + ").");
            var swAll = System.Diagnostics.Stopwatch.StartNew();
            int idx = 0;
            var times = new List<double>();
            foreach (var f in frames)
            {
                var label = byFile ? Path.GetFileNameWithoutExtension(f) : f;
                say("Image " + (++idx) + " of " + frames.Count + ": " + label);
                var note = byFile ? VisionSuiteImport.OpenImage(main, f) : VisionSuiteImport.RunFrame(main, f);
                var copy = Path.Combine(runDir, Path.GetFileNameWithoutExtension(jobFile) + "__" + label + ".jobx");
                VisionSuiteImport.SaveJobAs(main, copy, true, s2 => { });
                var a = JobArchive.Load(copy);
                Sheet sh;
                if (!a.Sheets.TryGetValue("Inspection", out sh)) sh = a.Sheets.Values.First();
                var errs = sh.Cells.Count(c => c.IsError);
                sb.AppendLine();
                var a0 = sh.Get("A0");
                var shown = a0 != null && a0.Result is JsonObject ? Path.GetFileName(((JsonObject)a0.Result).Str("name") ?? "") : "?";
                var named = NamedResultValues(sh);
                string total;
                if (named.TryGetValue("Speed_TotalMs", out total)) times.Add(Json.AsDouble(total, double.NaN));
                sb.AppendLine(label + ": " + (named.ContainsKey("Result_Pass") ? (named["Result_Pass"] == "1" ? "PASS" : "FAIL") + ", " : "") +
                              (total != null ? "total inspection time " + Json.AsDouble(total, 0).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " ms, " : "") +
                              note + "  [Vision Suite ran on: " + shown + "]");
                sb.AppendLine("  " + NamedResults(sh));
                sb.AppendLine("  #ERR cells: " + errs + "   saved copy: " + Cfg.Display(copy));
                byte[] png = null;
                using (var bmp = VisionSuiteUi.CaptureImagePane()) png = VisionSuiteUi.ToPng(bmp, Math.Max(maxSize, 1600));
                if (shots) result.Image(png.Length > 0 && maxSize < 1600 ? Rescale(png, maxSize) : png, "image/png");
                try { JobPackage.RecordRun(jobFile, label, named, png); } catch (Exception ex) { Log.Write("Could not record the run: " + ex.Message); }
            }
            // Leave Vision Suite on the user's own job file, not on the last result copy.
            say("Re-opening " + Path.GetFileName(jobFile));
            VisionSuiteImport.OpenJob(main, jobFile, true, s2 => { });
            sb.AppendLine();
            times = times.Where(t => !double.IsNaN(t)).ToList();
            if (times.Count > 0)
                sb.AppendLine("Total inspection time: slowest " + times.Max().ToString("0") + " ms, average " + times.Average().ToString("0") + " ms over " + times.Count + " image(s).");
            sb.AppendLine("Re-opened " + Cfg.Display(jobFile) + " in Vision Suite. Tool time: " + (swAll.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s.");
            result.Content.Insert(0, Json.Obj("type", "text", "text", sb.ToString().TrimEnd()));
            try { say("Writing the job report"); JobPackage.Describe(this, JobPackage.Build(this, jobFile, null, null, null), result, false); }
            catch (Exception ex) { result.Text("(Could not write the job package: " + ex.Message + ")"); }
            return result;
        }

        private static byte[] Rescale(byte[] png, int maxSize)
        {
            using (var ms = new MemoryStream(png))
            using (var bmp = new System.Drawing.Bitmap(ms)) return VisionSuiteUi.ToPng(bmp, maxSize);
        }

        private string FindJobFile(string jobName)
        {
            if (string.IsNullOrEmpty(jobName)) return null;
            return Cfg.Roots.SelectMany(r => JobLibrary.SafeEnumerate(r.Path))
                .Where(p => string.Equals(Path.GetFileName(p), jobName + ".jobx", StringComparison.OrdinalIgnoreCase) && p.IndexOf("Claude-Runs", StringComparison.OrdinalIgnoreCase) < 0)
                .OrderByDescending(p => File.GetLastWriteTimeUtc(p)).FirstOrDefault();
        }

        private ToolResult VisionSuiteStatus(JsonObject args)
        {
            var o = VisionSuiteUi.Status();
            if (o.Str("visionSuite") == "running")
            {
                try { o["job"] = VisionSuiteImport.CurrentJobTitle(VisionSuiteUi.MainWindow()); } catch (Exception) { }
                o["dialogs"] = VisionSuiteUi.Dialogs().Select(d => (object)d.Current.Name).ToList();
            }
            var r = new ToolResult().Text(Json.Write(o, true));
            var shot = args.Str("screenshot") ?? "none";
            if (shot != "none" && o.Str("visionSuite") == "running")
                using (var bmp = VisionSuiteUi.Capture(shot)) r.Image(VisionSuiteUi.ToPng(bmp, Json.AsInt(args["max_size"] ?? 1600, 1600)), "image/png");
            return r;
        }

        private ToolResult VisionSuiteSnapshot(JsonObject args)
        {
            var main = VisionSuiteUi.MainWindow();
            var sb = new StringBuilder();
            var frame = args.Str("frame");
            if (args.Has("image")) sb.AppendLine(VisionSuiteImport.OpenImage(main, ResolveInProject(args.Str("image"))));
            else if (!string.IsNullOrEmpty(frame)) sb.AppendLine(VisionSuiteImport.RunFrame(main, frame));
            sb.AppendLine("Job: " + VisionSuiteImport.CurrentJobTitle(main));
            var part = args.Str("part") ?? "image";
            var r = new ToolResult().Text(sb.ToString().TrimEnd());
            using (var bmp = VisionSuiteUi.Capture(part)) r.Image(VisionSuiteUi.ToPng(bmp, Json.AsInt(args["max_size"] ?? 1600, 1600)), "image/png");
            return r;
        }

        private ToolResult ImportToVisionSuite(JsonObject args)
        {
            args = WithSpecFile(args);
            var designArgs = args;   // what is saved to Claude-Designs (layout kept as written)
            var layoutNotes = new List<string>();
            args = ExpandDesign(args, layoutNotes);
            bool patchOpen = args.Str("start_from") == "open";   // edit the job already open in Vision Suite (base_job = its file)
            if (patchOpen && !args.Has("base_job")) throw new ToolException("start_from 'open' needs base_job = the .jobx that is open in Vision Suite (used to validate the edit).");
            if (patchOpen && !args.Has("range"))
            {
                // only the listed cells change: paste them one by one, never clear a block
                var firstCell = (args.Arr("cells") ?? new List<object>()).OfType<JsonObject>().Select(c => CellAddr.Normalize(c.Str("cell"))).FirstOrDefault();
                if (firstCell != null) args["range"] = firstCell + ":" + firstCell;
            }
            bool blank = !patchOpen && (args.Str("start_from") == "blank" || !args.Has("base_job"));
            string baseJob = null;
            if (!blank)
            {
                baseJob = Cfg.Resolve(args.Str("base_job"));
                if (!baseJob.EndsWith(".jobx", StringComparison.OrdinalIgnoreCase)) throw new ToolException("base_job must be a .jobx file.");
            }
            var cells = args.Arr("cells");
            if (cells == null || cells.Count == 0) throw new ToolException("cells is required.");

            // Output path
            var outArg = args.Str("save_as") ?? "";
            if (!outArg.EndsWith(".jobx", StringComparison.OrdinalIgnoreCase)) outArg += ".jobx";
            bool bare = outArg.IndexOfAny(new[] { '\\', '/' }) < 0 && !Path.IsPathRooted(outArg);
            // a new job from scratch with a bare name goes into the project folder chosen in quick_start
            if (bare && blank && string.IsNullOrEmpty(Cfg.DefaultProject))
                throw new ToolException("With a blank start, save_as needs a folder (or choose the project folder in quick_start), e.g. 'Accounts/Acme/Cap-Check/" + outArg + "'.");
            var output = Path.GetFullPath(bare ? Path.Combine(blank ? Cfg.DefaultProject : Path.GetDirectoryName(baseJob), outArg) : Cfg.Resolve(outArg, false));
            if (!Cfg.IsInsideRoots(output)) throw new ToolException("save_as must be inside a workspace root: " + output);
            if (baseJob != null && !patchOpen && string.Equals(output, baseJob, StringComparison.OrdinalIgnoreCase)) throw new ToolException("save_as must differ from base_job.");
            bool overwrite = args.Bool("overwrite");
            if (File.Exists(output) && !overwrite) throw new ToolException("Already exists: " + Cfg.Display(output) + " (choose another name or pass overwrite=true).");

            // Paste range
            var addrs = new List<int[]>();
            foreach (var o in cells.OfType<JsonObject>())
            {
                int c, r;
                if (!CellAddr.TryParse(o.Str("cell"), out c, out r)) throw new ToolException("Bad cell address '" + o.Str("cell") + "'.");
                addrs.Add(new[] { c, r });
            }
            var range = args.Str("range");
            if (string.IsNullOrEmpty(range))
                range = CellAddr.Format(addrs.Min(a => a[0]), addrs.Min(a => a[1])) + ":" + CellAddr.Format(addrs.Max(a => a[0]), addrs.Max(a => a[1]));
            var rb = range.Split(':');
            int c0, r0, c1, r1;
            if (rb.Length != 2 || !CellAddr.TryParse(rb[0], out c0, out r0) || !CellAddr.TryParse(rb[1], out c1, out r1) || c1 < c0 || r1 < r0)
                throw new ToolException("range must look like 'B0:Z90' (top-left:bottom-right).");
            range = CellAddr.Format(c0, r0) + ":" + CellAddr.Format(c1, r1);
            if (c0 == 0 && r0 == 0) throw new ToolException("range must not include A0 (the image acquisition cell).");
            // Cells outside the block (e.g. A9 next to a B0:X383 block) are pasted one at a time.
            var extraAddrs = addrs.Where(a => a[0] < c0 || a[0] > c1 || a[1] < r0 || a[1] > r1).Select(a => CellAddr.Format(a[0], a[1])).Distinct().ToList();
            if (extraAddrs.Contains("A0")) throw new ToolException("A0 (the image acquisition cell) cannot be replaced by an import.");

            // Static build + validation: exactly what the job will contain once every step has run
            var thenSteps = (args.Arr("then") ?? new List<object>()).OfType<JsonObject>().ToList();
            var spec = new JsonObject();
            spec["cells"] = cells;
            JobBuildResult res;
            Sheet baseSheet;
            string sheetName;
            if (blank)
            {
                spec["then"] = thenSteps.Cast<object>().ToList();
                res = JobBuilder.BuildBlank(spec, IsKnownFunction, Library.ObservedArity, DocumentedSignature);
                sheetName = res.SheetName;
                baseSheet = new Sheet(new JsonObject());
            }
            else
            {
                var baseArchive = JobArchive.Load(baseJob);
                sheetName = args.Str("sheet") ?? (baseArchive.Sheets.ContainsKey("Inspection") ? "Inspection" : baseArchive.Sheets.Keys.First());
                baseSheet = baseArchive.Sheets[sheetName];
                var lost = baseSheet.Cells.Where(c => (CellAddr.InRange(c.Address, range) || extraAddrs.Contains(c.Address)) && IsFileRef(c.State)).Select(c => c.Address).ToList();
                if (lost.Count > 0) throw new ToolException("range " + range + " would clear cell(s) holding trained model data: " + string.Join(", ", lost.ToArray()) + ". Move the block so these stay outside it.");
                spec["sheet"] = sheetName;
                spec["delete"] = range;
                var allCells = new List<object>(cells);
                foreach (var st in thenSteps) allCells.AddRange(st.Arr("cells") ?? new List<object>());
                spec["cells"] = allCells;
                res = JobBuilder.Build(baseJob, spec, IsKnownFunction, Library.ObservedArity, DocumentedSignature);
            }
            var sheet = res.Sheet;
            // What gets pasted first: the design's own cells (a 'then' step may later change some of them).
            var firstPass = blank ? JobBuilder.BuildBlank(Json.Obj("cells", cells), null, null).Sheet : sheet;
            var block = firstPass.Cells.Where(c => CellAddr.InRange(c.Address, range)).ToList();
            var extras = extraAddrs.Select(a => firstPass.Get(a)).Where(c => c != null).ToList();
            var badState = block.Concat(extras).Where(c => IsFileRef(c.State)).Select(c => c.Address).ToList();
            if (badState.Count > 0) throw new ToolException("Cells with model/file state cannot be pasted: " + string.Join(", ", badState.ToArray()));
            var errors = res.Issues.Where(i => i.Severity == "error").ToList();
            var warnings = res.Issues.Where(i => i.Severity == "warning").ToList();
            var chunks = VisionSuiteImport.SplitIntoChunks(block, c0, r0, c1, r1);

            var sb = new StringBuilder();
            sb.AppendLine(blank ? "Start: a new blank job (only A0 = AcquireImage), every tool placed by this design." : patchOpen ? "Edit: only the listed cells of the job open in Vision Suite (" + Cfg.Display(baseJob) + ")." : "Base job: " + Cfg.Display(baseJob));
            foreach (var n in layoutNotes) sb.AppendLine(n);
            if (args.Has("frame")) sb.AppendLine("Image: filmstrip frame " + args.Str("frame") + " is shown before pasting (training image).");
            foreach (var st in thenSteps) sb.AppendLine("Then: " + (st.Str("note") ?? "step") + " (" + (st.Arr("cells") ?? new List<object>()).Count + " cell(s))");
            sb.AppendLine("Paste block: " + range + " on sheet \"" + sheetName + "\" — " + block.Count + " cells written, the rest of the block cleared (" +
                          baseSheet.Cells.Count(c => CellAddr.InRange(c.Address, range)) + " base cells in the block replaced)" +
                          (extras.Count > 0 ? "; plus single cells " + string.Join(", ", extras.Select(c => c.Address).ToArray()) : "") + ".");
            sb.AppendLine("Pasted in " + chunks.Count + " part(s) of at most " + (VisionSuiteImport.ChunkBytes / 1000) + " KB each (" +
                          (chunks.Sum(k => (long)Json.Write(k.Value).Length) / 1024) + " KB in total).");
            sb.AppendLine("Save as: " + Cfg.Display(output));
            sb.AppendLine("Validation: " + errors.Count + " error(s), " + warnings.Count + " warning(s)");
            foreach (var i in errors.Concat(warnings).Take(60)) sb.AppendLine("  " + i);
            if (errors.Count > 0 && !args.Bool("allow_errors"))
                return ToolResult.Error(sb.AppendLine("Not imported because of validation errors (fix them or pass allow_errors=true).").ToString().TrimEnd());
            if (args.Bool("dry_run")) return new ToolResult().Text(sb.AppendLine("DRY RUN — Vision Suite was not touched.").ToString().TrimEnd());

            // Live import
            string how;
            var editorDir = VisionSuiteBridge.ResolveEditorDir(Install, out how);
            if (editorDir == null) throw new ToolException("No In-Sight spreadsheet editor is installed.");
            var main = VisionSuiteUi.MainWindow();
            var plan = new VisionSuiteImport.Plan
            {
                BaseJob = patchOpen ? null : baseJob,
                StartBlank = blank,
                Frame = args.Str("frame"),
                SaveAs = output,
                Overwrite = overwrite,
                FirstCell = block.Where(c => c.Expression.Length > 0).OrderBy(c => c.Row).ThenBy(c => c.Col).Select(c => c.Address).FirstOrDefault(),
                EditorDir = editorDir
            };
            plan.Chunks.AddRange(chunks);
            foreach (var x in extras) plan.Extras.Add(new KeyValuePair<string, JsonObject>(x.Address, VisionSuiteBridge.BuildCopyBuffer(new List<Cell> { x }, x.Address)));
            foreach (var st in thenSteps)
            {
                var stepSheet = JobBuilder.BuildBlank(Json.Obj("cells", st.Arr("cells") ?? new List<object>()), null, null).Sheet;
                var parts = stepSheet.Cells.Where(c => c.Address != "A0")
                    .Select(c => new KeyValuePair<string, JsonObject>(c.Address, VisionSuiteBridge.BuildCopyBuffer(new List<Cell> { c }, c.Address))).ToList();
                plan.Then.Add(new VisionSuiteImport.ThenStep { Note = st.Str("note") ?? "step", Cells = parts, WaitMs = Json.AsInt(st["wait_ms"] ?? 1500, 1500) });
            }
            if (args.Has("image")) plan.ImagePath = ResolveInProject(args.Str("image"));
            var verify = args.Obj("verify");
            if (verify != null) plan.Verify = say => VerifyJob(main, output, sheetName, plan.ImagePath, verify, say);
            plan.DiscardCurrent = args.Has("backup_current") && !args.Bool("backup_current");
            if (!plan.DiscardCurrent)
            {
                var title = VisionSuiteImport.CurrentJobTitle(main) ?? "VisionSuite";
                var name = title.Split('@')[0].Trim('[', ']', ' ');
                foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
                plan.BackupPath = Path.Combine(Path.GetDirectoryName(output), "Claude-Backups", (name.Length == 0 ? "job" : name) + "_backup_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".jobx");
            }
            return Tasks.Run("import_to_vision_suite", say =>
            {
                plan.OnStep = say;
                return RunImport(plan, sb, output, sheetName, sheet, range, extraAddrs, thenSteps, patchOpen, designArgs);
            });
        }

        private ToolResult RunImport(VisionSuiteImport.Plan plan, StringBuilder sb, string output, string sheetName, Sheet sheet, string range,
            List<string> extraAddrs, List<JsonObject> thenSteps, bool patchOpen, JsonObject designArgs)
        {
            var log = new StringBuilder();
            try { VisionSuiteImport.Run(plan, log); }
            catch (ToolException ex)
            {
                sb.AppendLine().AppendLine("Steps:").Append(log);
                return ToolResult.Error(sb.AppendLine("STOPPED: " + ex.Message).ToString().TrimEnd());
            }
            sb.AppendLine().AppendLine("Steps:").Append(log);

            // Verify the file Vision Suite wrote
            var saved = JobArchive.Load(output);
            Sheet savedSheet;
            if (!saved.Sheets.TryGetValue(sheetName, out savedSheet)) throw new ToolException("Saved job has no sheet '" + sheetName + "'.");
            int ok = 0;
            var problems = new List<string>();
            var finalCells = sheet.Cells.Where(c => CellAddr.InRange(c.Address, range) || extraAddrs.Contains(c.Address) ||
                                                   thenSteps.Any(st => (st.Arr("cells") ?? new List<object>()).OfType<JsonObject>().Any(x => CellAddr.Normalize(x.Str("cell")) == c.Address))).ToList();
            foreach (var want in finalCells)
            {
                var got = savedSheet.Get(want.Address);
                if (got == null) { if (want.Expression.Length > 0) problems.Add(want.Address + ": missing"); continue; }
                if (got.Expression != want.Expression) problems.Add(want.Address + ": expression is '" + Cell.Clip(got.Expression, 60) + "'");
                else if (Json.Write(got.Enable) != Json.Write(want.Enable)) problems.Add(want.Address + ": enable is " + Json.Write(got.Enable));
                else ok++;
            }
            var stray = savedSheet.Cells.Where(c => CellAddr.InRange(c.Address, range) && c.Expression.Length > 0 && finalCells.All(b => b.Address != c.Address)).Select(c => c.Address).ToList();
            if (stray.Count > 0) problems.Add("not cleared: " + string.Join(", ", stray.Take(20).ToArray()));
            var cachedErrors = savedSheet.Cells.Where(c => c.IsError).ToList();
            sb.AppendLine();
            sb.AppendLine("Verification of the saved file: signature " + (saved.HasSignature ? "present (written by Vision Suite)" : "MISSING") +
                          "; " + ok + "/" + finalCells.Count + " cells match the design" + (problems.Count > 0 ? "; PROBLEMS: " + string.Join("; ", problems.Take(20).ToArray()) : "") + ".");
            if (cachedErrors.Count > 0)
            {
                sb.AppendLine("Cells showing #ERR on the image Vision Suite had loaded (" + cachedErrors.Count + "):");
                foreach (var g in cachedErrors.GroupBy(c => c.ErrorMessage ?? "error").Take(8))
                    sb.AppendLine("  " + g.Key + ": " + string.Join(", ", g.Select(c => c.Address).Take(15).ToArray()) + (g.Count() > 15 ? " …" : ""));
            }
            else sb.AppendLine("No cell shows #ERR on the image Vision Suite had loaded.");
            var kpis = NamedResults(savedSheet);
            if (kpis.Length > 0) sb.AppendLine("Named results on that image: " + kpis);
            var result = new ToolResult().Text(sb.ToString().TrimEnd());
            try { using (var bmp = VisionSuiteUi.Capture("display")) result.Image(VisionSuiteUi.ToPng(bmp, 1600), "image/png"); }
            catch (Exception) { }
            if (problems.Count > 0) result.IsError = true;
            // the design and the job package travel with the job; quick start now points at it
            try { if (!problems.Any()) { Cfg.DefaultJob = output; Cfg.Save(); } } catch (Exception) { }
            try
            {
                if (patchOpen) JobPackage.MergePatch(output, designArgs);
                else JobPackage.SaveDesign(output, designArgs);
                JobPackage.ClearRuns(output);
                JobPackage.Describe(this, JobPackage.Build(this, output, null, null, null), result, false);
                result.Text("Next: run the job on every test image (vision_suite_run_images) - that adds results, speed and screenshots per image to the report.");
            }
            catch (Exception ex) { result.Text("(Could not write the job package: " + ex.Message + ")"); }
            return result;
        }

        /// <summary>
        /// Saves a check copy of the job being built and checks it on the loaded image before anything is saved:
        /// the image A0 ran on, #ERR cells (max_errors), a trained flag (trained_cell), expected named values
        /// (expect: {name: value or [min,max]}) and, for ring-shaped parts, found positions against rings detected
        /// locally in the same image. Returns null when everything agrees, otherwise the reason.
        /// </summary>
        private string VerifyJob(System.Windows.Automation.AutomationElement main, string output, string sheetName, string expectedImage, JsonObject v, Action<string> log)
        {
            var check = Path.Combine(Path.GetDirectoryName(output), "Claude-Runs", Path.GetFileNameWithoutExtension(output) + "__check.jobx");
            Directory.CreateDirectory(Path.GetDirectoryName(check));
            VisionSuiteImport.SaveJobAs(main, check, true, s2 => { });
            var a = JobArchive.Load(check);
            Sheet sh;
            if (!a.Sheets.TryGetValue(sheetName, out sh)) sh = a.Sheets.Values.First();
            var a0 = sh.Get("A0");
            var img = a0 != null && a0.Result is JsonObject ? ((JsonObject)a0.Result).Str("name") : null;
            if (string.IsNullOrEmpty(img)) return "could not tell which image Vision Suite had loaded (A0 has no image name).";
            if (expectedImage != null && !string.Equals(Path.GetFileName(img), Path.GetFileName(expectedImage), StringComparison.OrdinalIgnoreCase))
                return "Vision Suite had " + Path.GetFileName(img) + " loaded, not " + Path.GetFileName(expectedImage) + ".";
            var tc = v.Str("trained_cell");
            if (!string.IsNullOrEmpty(tc))
            {
                var t = sh.Get(tc.Replace("$", ""));
                if (t == null || Json.AsDouble(t.Result, 0) != 1) return "the pattern did not train (" + tc + " = " + (t == null ? "missing" : t.ResultSummary(20)) + ").";
            }
            if (v.Has("max_errors"))
            {
                var errs = sh.Cells.Where(c => c.IsError).ToList();
                if (errs.Count > Json.AsInt(v["max_errors"]))
                    return errs.Count + " cell(s) show #ERR on " + Path.GetFileName(img) + " (allowed " + Json.AsInt(v["max_errors"]) + "): " +
                           string.Join(", ", errs.Take(12).Select(c => c.Address + (c.ErrorMessage != null ? " (" + c.ErrorMessage + ")" : "")).ToArray()) + ".";
            }
            var expect = v.Obj("expect");
            if (expect != null)
                foreach (var kv in expect)
                {
                    var cell = sh.Cells.FirstOrDefault(c => string.Equals(c.Name, kv.Key, StringComparison.OrdinalIgnoreCase)) ?? sh.Get(kv.Key.Replace("$", ""));
                    if (cell == null) return "verify.expect names '" + kv.Key + "', which is not a cell name or address in the job.";
                    double got = Json.AsDouble(cell.Result, double.NaN);
                    var range = kv.Value as List<object>;
                    double lo = range != null ? Json.AsDouble(range[0]) : Json.AsDouble(kv.Value), hi = range != null ? Json.AsDouble(range[range.Count - 1]) : lo;
                    if (double.IsNaN(got) || got < lo || got > hi)
                        return kv.Key + " = " + cell.ResultSummary(20) + " on " + Path.GetFileName(img) + ", expected " + (lo == hi ? lo.ToString(System.Globalization.CultureInfo.InvariantCulture) : lo + " to " + hi) + ".";
                    log("Check: " + kv.Key + " = " + cell.ResultSummary(20) + " (expected " + (lo == hi ? lo.ToString(System.Globalization.CultureInfo.InvariantCulture) : lo + " to " + hi) + ")");
                }
            if (!v.Has("x_cells") || !v.Has("y_cells")) return null;
            var xs = CellAddr.Expand(v.Str("x_cells")); var ys = CellAddr.Expand(v.Str("y_cells"));
            var found = new List<double[]>();
            for (int i = 0; i < Math.Min(xs.Count, ys.Count); i++)
            {
                var cx = sh.Get(xs[i]); var cy = sh.Get(ys[i]);
                if (cx == null || cy == null || !(cx.Result is JsonNumber) || !(cy.Result is JsonNumber)) continue;
                found.Add(new[] { Json.AsDouble(cx.Result), Json.AsDouble(cy.Result) });
            }
            var imgPath = File.Exists(img) ? img : expectedImage;
            if (imgPath == null || !File.Exists(imgPath)) return "the loaded image file " + img + " is not accessible for the local check.";
            double r = v.Num("ring_radius", 87), maxOff = v.Num("max_offset", 20);
            var rings = ImageTools.FindRings(Gray(imgPath), r, v.Num("min_spacing", 180), v.Num("min_score", 0.3));
            var reg = v.Arr("region");
            double left = reg != null ? Json.AsDouble(reg[0]) : 0, top = reg != null ? Json.AsDouble(reg[1]) : 0;
            double right = reg != null ? Json.AsDouble(reg[2]) : 1e9, bottom = reg != null ? Json.AsDouble(reg[3]) : 1e9;
            // judge only the zone that matters: inside the region by 'band' (the job's edge band), else by one ring radius
            double band = v.Num("band", r);
            Func<double[], bool> inZone = q => q[0] >= left + band && q[0] <= right - band && q[1] >= top + band && q[1] <= bottom - band;
            var expected = rings.Where(inZone).ToList();
            found = found.Where(inZone).ToList();
            Func<double[], double[], double> d = (p, q) => Math.Sqrt((p[0] - q[0]) * (p[0] - q[0]) + (p[1] - q[1]) * (p[1] - q[1]));
            int good = found.Count(f => rings.Any(q => d(f, q) <= maxOff));
            int hit = expected.Count(q => found.Any(f => d(f, q) <= maxOff));
            double precision = found.Count == 0 ? 0 : (double)good / found.Count, recall = expected.Count == 0 ? 1 : (double)hit / expected.Count;
            log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Check on {0}: Vision Suite found {1} parts, {2} on a locally detected ring (within {3:0} px) = {4:0%}; {5} of {6} local rings found = {7:0%}.",
                Path.GetFileName(img), found.Count, good, maxOff, precision, hit, expected.Count, recall));
            if (precision < v.Num("min_precision", 0.9) || recall < v.Num("min_recall", 0.8))
            {
                var off = found.Where(f => !rings.Any(q => d(f, q) <= maxOff)).Take(5)
                    .Select(f => string.Format(System.Globalization.CultureInfo.InvariantCulture, "({0:0},{1:0})", f[0], f[1])).ToArray();
                return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "found positions do not match the cans: {0:0%} on a can (need {1:0%}), {2:0%} of cans found (need {3:0%}). Off-can examples: {4}.",
                    precision, v.Num("min_precision", 0.9), recall, v.Num("min_recall", 0.8), string.Join(" ", off));
            }
            return null;
        }

        /// <summary>"Name=value" for every named, non-control cell — by convention Claude-built jobs name their
        /// results (Result.*) and timing (Speed.*) cells so every run can report them.</summary>
        private static Dictionary<string, string> NamedResultValues(Sheet sheet)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in sheet.Cells.Where(c => c.Name.Length > 0 && !c.Name.StartsWith("Setting", StringComparison.OrdinalIgnoreCase)))
                d[c.Name] = c.Result is JsonNumber ? ((JsonNumber)c.Result).Raw : c.ResultSummary(40);
            return d;
        }

        private static string NamedResults(Sheet sheet)
        {
            return string.Join(", ", sheet.Cells
                .Where(c => c.Name.Length > 0 && !c.Name.StartsWith("Setting", StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Name + "=" + c.ResultSummary(24)).ToArray());
        }

        private static bool IsFileRef(object state)
        {
            var o = state as JsonObject;
            return o != null && o.Str("$type") == "FileRef";
        }
    }
}
