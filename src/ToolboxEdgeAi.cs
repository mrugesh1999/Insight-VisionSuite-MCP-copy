using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace IsvsMcp
{
    /// <summary>Training an Edge AI classifier from the labelled training images, and preparing a finished job for delivery.</summary>
    public sealed partial class Toolbox
    {
        private void RegisterEdgeAiTools(McpServer server)
        {
            server.Tools.Add(new ToolDef
            {
                Name = "edge_ai_train",
                Title = "Train Edge AI classifier",
                ReadOnly = false,
                Description =
                    "Trains the EdgeAIClassify cell of the job open in Vision Suite (on the emulator) from the job's labelled training images, the way an " +
                    "engineer does it by hand, one class at a time: the class's images go into the Record/Playback filmstrip, Collect samples is ticked " +
                    "on frame 1 (an unsaved edit) and Next collects the other frames, Collect samples is unticked, then the classifier's property sheet " +
                    "labels the new images on its Images tab (one image, Ctrl+A, the class, Apply Label) and OK keeps them. Missing classes are added " +
                    "first. At the end the job is saved over its file and the counts per class are read back from the saved job, with Model Health. " +
                    "The classes come from image_sets labels; classes={label: class name} renames them when the classifier's classes differ (e.g. " +
                    "{\"good\": \"FORWARD\"}). A class that already has as many labelled images as the set is skipped unless named in only. The " +
                    "filmstrip holds only so many frames (62 images of 5 MP): a larger class is collected in batches of what it holds, and the " +
                    "result gives collected against asked per class. copy_to=['J342', 'J343:J345'] then copies the trained cell to other cells " +
                    "with Vision Suite's own Copy and Paste (its samples, labels and model go along; relative references move with the paste, as " +
                    "a per-row classifier wants), saves once and checks each copy in the saved job - instead of training each cell again. " +
                    "copy_to with no only/classes/images/collect copies a classifier that already holds labelled samples as it is, without " +
                    "training. Run dry_run=true first to see the plan. Tell the user not to touch the PC while it runs (Ctrl+A goes to the " +
                    "property sheet; nothing is typed when the focus is elsewhere). Takes 1-3 minutes per class: a long run returns a task id " +
                    "(call wait_for_task).",
                InputSchema = S.Object(S.Props(
                    "cell", S.Str("The EdgeAIClassify cell, e.g. 'D17' (default: the job's only classifier)."),
                    "classes", S.FreeObject("Image-set label -> the classifier's class name, e.g. {\"good\": \"FORWARD\", \"bad\": \"BACKWARD\", \"none\": \"NONE\"}. " +
                                            "Default: the classifier's class of the same name in any case, else the label in capitals (a new class)."),
                    "only", S.StrArray("Train only these classes (class names or labels), e.g. after a stop. Also collects a class again that already has its images."),
                    "images", S.Enum("Which images to collect: 'train' (default, the training set) or 'all' (training and test sets).", "train", "all"),
                    "collect", S.Bool("false = collect nothing: label the images the classifier already holds unlabelled as the one class in only (after a stop or a crash lost the labels). Default true."),
                    "add_classes", S.Bool("Allow adding classes to a classifier that already has others with different names (default false: a label with no class of its name stops the run, so the job's Exact(...) checks keep their names)."),
                    "copy_to", S.StrArray("Cells to copy the trained classifier cell to, e.g. ['J342', 'J343:J345'] (empty cells or other classifier cells, which are replaced). Alone (no only/classes/images/collect): copies a classifier that already holds labelled samples, without training."),
                    "job_file", S.Str("The .jobx open in Vision Suite (default: found by the open job's name)."),
                    "save", S.Bool("Save the job over its file at the end (default true; the training is lost if Vision Suite closes before a save)."),
                    "dry_run", S.Bool("Show the classes, images and steps without touching Vision Suite (default false)."))),
                Handler = EdgeAiTrain
            });
            server.Tools.Add(new ToolDef
            {
                Name = "prepare_delivery",
                Title = "Prepare job for delivery",
                ReadOnly = false,
                Description =
                    "Clears the job's emulator-only TEST LOG rows (the cells named Output_Test* that log a CSV line per image for Claude's test runs, " +
                    "with their 'TEST LOG' heading) in the job open in Vision Suite, saves the job over its file and checks the saved file. Nothing " +
                    "else changes: the design keeps the rows (a rebuild for more development has its log again) and the application plan stays " +
                    "where it is. Use it once the job is final, before document_job. range= clears other rows instead. dry_run=true shows what goes.",
                InputSchema = S.Object(S.Props(
                    "range", S.Str("Rows to clear, e.g. 'B50:E52' (default: the TEST LOG rows found in the job)."),
                    "job_file", S.Str("The .jobx open in Vision Suite (default: found by the open job's name)."),
                    "dry_run", S.Bool("Show what would be cleared without touching Vision Suite (default false)."))),
                Handler = PrepareDelivery
            });
        }

        // ------------------------------------------------------------------ the open job

        /// <summary>The job open in Vision Suite (Offline, on the emulator) and its file. <paramref name="title"/> is the
        /// document title ("Cap-EdgeAI@PC").</summary>
        private string OpenEmulatorJob(JsonObject args, out string title)
        {
            var main = VisionSuiteUi.MainWindow();
            VisionSuiteUi.ShowEditorTab(main);
            var status = VisionSuiteUi.Status();
            if (status.Str("spreadsheetEditor") != "open") throw new ToolException("The Vision Suite spreadsheet editor is not open: connect to the emulator first (workspace_setup action='ready').");
            var notOffline = VisionSuiteUi.NotOfflineReason(status);
            if (notOffline != null) throw new ToolException(notOffline);
            title = VisionSuiteImport.CurrentJobTitle(main) ?? "";
            if (!VisionSuiteImport.OnEmulator(title))
                throw new ToolException("Vision Suite is connected to '" + title + "', not the emulator on this PC: train and save the job on the emulator (workspace_setup), then load it on the camera.");
            var name = VisionSuiteImport.TabJobName(title);
            var jobFile = args.Has("job_file") ? ResolveInProject(args.Str("job_file")) : FindJobFile(name);
            if (jobFile == null) throw new ToolException("Could not find '" + name + ".jobx' in the workspace folders; pass job_file (the file that is open in Vision Suite).");
            if (!string.Equals(Path.GetFileNameWithoutExtension(jobFile), name, StringComparison.OrdinalIgnoreCase))
                throw new ToolException("Vision Suite has '" + name + "' open, not " + Path.GetFileName(jobFile) + ": open that job first (workspace_setup action='open_job').");
            return jobFile;
        }

        private static Sheet MainSheet(JobArchive a, out string sheetName)
        {
            sheetName = a.Sheets.ContainsKey("Inspection") ? "Inspection" : a.Sheets.Keys.First();
            return a.Sheets[sheetName];
        }

        /// <summary>Ticks or unticks the Collect Samples check box in the open job, unsaved (a paste of that one cell, as
        /// import_to_vision_suite start_from='open' save=false does).</summary>
        private static void SwitchCollect(System.Windows.Automation.AutomationElement main, string editorDir, Cell box, bool on)
        {
            var cell = EdgeAiTraining.SwitchedCopy(box, on);
            var plan = new VisionSuiteImport.Plan
            {
                EditorDir = editorDir,
                FirstCell = cell.Address,
                BlockCells = new List<Cell> { cell },
                OnStep = s => Log.Write("edge_ai_train: " + s)
            };
            plan.Chunks.Add(new KeyValuePair<string, JsonObject>(cell.Address, VisionSuiteBridge.BuildCopyBuffer(new List<Cell> { cell }, cell.Address)));
            VisionSuiteImport.Run(plan, new StringBuilder());
            // the job runs again on the frame shown (that run collects it when the box is ticked): let it finish first
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 6000)
            {
                string v;
                var vals = VisionSuiteUi.ReadCells(main, new[] { cell.Address });
                if (vals.TryGetValue(cell.Address, out v) && EdgeAiTraining.ShownTicked(v) == on) break;
                if (!vals.ContainsKey(cell.Address) || EdgeAiTraining.ShownTicked(v) == null) break;   // the grid does not say: rely on the waits
                Thread.Sleep(300);
            }
            VisionSuiteUi.WaitForIdle(main, 8000);
            Thread.Sleep(1200);
        }

        // ------------------------------------------------------------------ edge_ai_train

        private sealed class ClassDone
        {
            public string Class, Label, Note;
            public int Images, Frames, Collected, Labelled, Total, InClassifier, Batches, Holds, NotCollected;
            public bool Skipped;
        }

        private ToolResult EdgeAiTrain(JsonObject args)
        {
            string title;
            var jobFile = OpenEmulatorJob(args, out title);
            var archive = JobArchive.Load(jobFile);
            string sheetName;
            var sh = MainSheet(archive, out sheetName);
            var k = EdgeAiTraining.PickClassifier(sh, args.Str("cell"));
            string problem;
            var box = EdgeAiTraining.CollectSwitch(sh, k, out problem);
            // copies of the trained cell (copy_to): every target is checked before anything is touched
            var copies = EdgeAiTraining.PlanCopies(sh, k, (args.Arr("copy_to") ?? new List<object>()).Select(Json.AsString));
            int? savedUnlabelled;
            var saved = EdgeAiState.ClassCounts(sh.Get(k.Cell).State as JsonObject, archive.FileData, out savedUnlabelled) ?? new List<KeyValuePair<string, int>>();
            var savedClasses = saved.Select(kv => kv.Key).Where(c => c != "(no label)").ToList();
            // copy_to alone copies a classifier that is already trained, as it is: no filmstrip, no labels
            bool trainingArgs = args.Has("only") || args.Has("classes") || args.Has("images") || args.Has("collect") || args.Has("add_classes");
            if (copies.Count > 0 && !trainingArgs && saved.Where(kv => kv.Key != "(no label)").Sum(kv => kv.Value) > 0)
                return CopyClassifierOnly(args, jobFile, k, box, copies, archive);
            if (box == null) throw new ToolException("Cannot train " + k.Cell + ": " + problem + ".");
            var folder = Cfg.JobFolder != null && Setup.IsInside(jobFile, Cfg.JobFolder) ? Cfg.JobFolder : Path.GetDirectoryName(jobFile);
            var sets = JobFolders.Load(folder);
            if (sets == null) throw new ToolException("The job has no image sets (images.json in " + Cfg.Display(folder) + "): create them with image_sets and label every image." +
                                                      (copies.Count > 0 ? " (copy_to alone copies a classifier that already holds labelled samples; " + k.Cell + " holds none yet.)" : ""));
            var only = (args.Arr("only") ?? new List<object>()).Select(Json.AsString).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
            var map = args.Obj("classes");
            var batches = EdgeAiTraining.PlanClasses(sets, args.Str("images") ?? "train", map, savedClasses, only);
            if (batches.Count == 0) throw new ToolException("The " + (args.Str("images") ?? "train") + " images have no labels: label them with image_sets action='label'.");
            // a label with no class of its name in a classifier that has classes: its decisions compare other names
            var newClasses = batches.Where(b => !savedClasses.Contains(b.Class)).ToList();
            if (savedClasses.Count > 0 && newClasses.Count > 0 && !args.Bool("add_classes"))
                throw new ToolException("The classifier's classes are " + string.Join(", ", savedClasses.ToArray()) + "; the labels " +
                                        string.Join(", ", newClasses.Select(b => b.Label).ToArray()) + " have no class of that name. Pass classes={" +
                                        string.Join(", ", newClasses.Select(b => "\"" + b.Label + "\": \"<class>\"").ToArray()) + "} (the job's decisions compare the class names), " +
                                        "or add_classes=true to add " + string.Join(", ", newClasses.Select(b => b.Class).ToArray()) + " as new classes.");
            var unlabelledInSet = (sets.Get(args.Str("images") ?? "train") ?? new List<string>()).Count(f => sets.LabelOf(f) == null);

            var sb = new StringBuilder();
            sb.AppendLine("Classifier " + k.Cell + (k.Name.Length > 0 ? " (" + k.Name + ")" : "") + " of " + Path.GetFileName(jobFile) + "; Collect samples = " + box.Address +
                          (EdgeAiTraining.IsTicked(box) == true ? " (ticked in the saved job: it is unticked first)" : "") + ".");
            sb.AppendLine("Saved job: " + (saved.Count == 0 ? "no classes yet" : string.Join(", ", saved.Select(kv => kv.Key + " " + kv.Value).ToArray()) + " labelled") +
                          (savedUnlabelled.HasValue ? ", " + savedUnlabelled.Value + " unlabelled" : "") + ".");
            sb.AppendLine("Classes to train, one at a time (" + (args.Str("images") ?? "train") + " images):");
            foreach (var b in batches)
                sb.AppendLine("  " + b.Class + (string.Equals(b.Class, b.Label, StringComparison.OrdinalIgnoreCase) ? "" : " (label " + b.Label + ")") + ": " + b.Images.Count + " image(s)" +
                              (savedClasses.Contains(b.Class) ? "" : ", a new class"));
            if (unlabelledInSet > 0) sb.AppendLine(unlabelledInSet + " image(s) of the set have no label and are left out.");
            if (copies.Count > 0) CopyPlanLines(sb, k, copies, true);
            if (args.Bool("dry_run"))
                return new ToolResult().Text(sb.AppendLine("DRY RUN - Vision Suite was not touched. Each class: filmstrip (in batches of what it holds, for a large class), Collect samples on, " +
                                                           "Next per frame, off, label the new images, OK" + (copies.Count > 0 ? "; then the copies" : "") + "; then one save.").ToString().TrimEnd());

            string how;
            var editorDir = VisionSuiteBridge.ResolveEditorDir(Install, out how);
            if (editorDir == null) throw new ToolException("No In-Sight spreadsheet editor is installed.");
            bool save = !args.Has("save") || args.Bool("save");
            bool forced = only.Count > 0;
            bool collect = !args.Has("collect") || args.Bool("collect");
            if (!collect && batches.Count != 1) throw new ToolException("collect=false labels the images the classifier holds unlabelled as ONE class: pass only=['<that class>'].");
            var jobName = Path.GetFileNameWithoutExtension(jobFile);
            return Tasks.Run("edge_ai_train", say =>
                TrainClassifier(jobFile, jobName, k, box, batches, copies, editorDir, forced, collect, save, sb, say));
        }

        private ToolResult TrainClassifier(string jobFile, string jobName, EdgeAiTraining.Classifier k, Cell box, List<EdgeAiTraining.ClassBatch> batches,
                                           List<EdgeAiTraining.CellCopy> copies, string editorDir, bool forced, bool collect, bool save, StringBuilder sb, Action<string> say)
        {
            var sw = Stopwatch.StartNew();
            var main = VisionSuiteUi.MainWindow();
            VisionSuiteImport.CloseHiddenDialogs(say);
            var open = VisionSuiteUi.Dialogs();
            if (open.Count > 0) throw new ToolException("Vision Suite has a window open ('" + open[0].Current.Name + "'): close it and try again.");
            Action<string> quiet = s => Log.Write("edge_ai_train: " + s);
            var done = new List<ClassDone>();
            double? health = null;

            // 1. Collect samples must be off while images are loaded and shown: a ticked box would collect every run
            string shown;
            VisionSuiteUi.ReadCells(main, new[] { box.Address }).TryGetValue(box.Address, out shown);
            var ticked = EdgeAiTraining.ShownTicked(shown);
            if (ticked == true || (ticked == null && EdgeAiTraining.IsTicked(box) != false))
            {
                say("Collect samples switched off (not saved)");
                SwitchCollect(main, editorDir, box, false);
            }

            // 2. One look at the classifier: its classes and counts, missing classes added, no stray unlabelled images
            say("Opening the classifier's property sheet");
            var sheet = EdgeAiTraining.OpenSheet(main, k.Cell, say);
            EdgeAiTraining.SelectTab(sheet, "ClassifyDialog_ImagesTab", say);
            var rows = EdgeAiTraining.ReadRows(sheet, null);
            int stray = rows.Sum(r => r.Unlabelled);
            if (stray > 0 && collect)
            {
                EdgeAiTraining.PressCancel(sheet, say);
                throw new ToolException("The classifier already holds " + stray + " unlabelled image(s) (" + EdgeAiTraining.RowsText(rows) + "): they would get the wrong class. " +
                                        "Label them in its Images tab, or remove them (Remove Unlabeled), then call edge_ai_train again. Nothing was changed.");
            }
            var before = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var r in rows) before[r.Name] = r.Labelled;
            var added = new List<string>();
            foreach (var b in batches)
            {
                // the classifier's own spelling of a class that differs only in case
                var same = rows.FirstOrDefault(r => string.Equals(r.Name, b.Class, StringComparison.OrdinalIgnoreCase));
                if (same != null) { b.Class = same.Name; continue; }
                if (added.Contains(b.Class)) continue;
                say("Adding the class " + b.Class);
                EdgeAiTraining.AddClass(sheet, b.Class);
                added.Add(b.Class);
            }
            if (added.Count > 0) { EdgeAiTraining.PressOk(sheet, say); sb.AppendLine("Added the class(es) " + string.Join(", ", added.ToArray()) + "."); }
            else EdgeAiTraining.PressCancel(sheet, say);

            // 3. Each class: filmstrip, collect, label, OK
            int n = 0;
            foreach (var b in batches)
            {
                n++;
                var d = new ClassDone { Class = b.Class, Label = b.Label, Images = b.Images.Count };
                done.Add(d);
                int had;
                before.TryGetValue(b.Class, out had);
                if (collect && !forced && had >= b.Images.Count)
                {
                    d.Skipped = true;
                    d.InClassifier = had;
                    d.Note = "already has " + had + " labelled image(s): skipped (only=['" + b.Class + "'] collects them again)";
                    continue;
                }
                string step = b.Class + " (" + n + " of " + batches.Count + ")";
                int expected = 0;
                if (collect)
                {
                    // the filmstrip holds only so many frames (62 images of 5 MP): the files it did not take go in the next
                    // batch, each batch loaded once the one before is collected
                    var left = b.Images.ToList();
                    while (left.Count > 0 && d.Batches < 100)
                    {
                        d.Batches++;
                        var part = d.Holds > 0 ? left.Take(d.Holds).ToList() : left;
                        say(step + ": loading " + (d.Batches == 1 ? "its " + part.Count + " training image" + (part.Count == 1 ? "" : "s") : "the next " + part.Count + " (batch " + d.Batches + ")") + " into the filmstrip");
                        var playback = JobFolders.PlaybackFolder(jobName + "-train-" + JobFolders.Slug(b.Class) + "-" + JobFolders.ShortHash(string.Join("|", part.ToArray())), part);
                        var frames = VisionSuiteImport.LoadFilmstripFolder(main, playback, quiet);
                        var held = EdgeAiTraining.FilesInFilmstrip(frames, part);
                        if (held.Count < part.Count && (d.Holds == 0 || frames.Count < d.Holds))
                        {
                            d.Holds = frames.Count;
                            say(step + ": the filmstrip holds " + frames.Count + " of these images: collecting " + b.Images.Count + " in batches of " + frames.Count);
                        }
                        int pos = -1;
                        say(step + ": showing frame 1");
                        VisionSuiteImport.GoToFrame(main, "#1", ref pos);
                        bool collecting = false;
                        try
                        {
                            say(step + ": Collect samples switched on (not saved), collecting image " + (d.Frames + 1) + " of " + b.Images.Count);
                            collecting = true;
                            SwitchCollect(main, editorDir, box, true);
                            d.Collected++;
                            for (int f = 2; f <= frames.Count; f++)
                            {
                                say(step + ": collecting image " + (d.Frames + f) + " of " + b.Images.Count + (d.Batches > 1 || d.Holds > 0 ? " (filmstrip batch " + d.Batches + ")" : ""));
                                if (VisionSuiteImport.PressAndWait(main, "Next", 15000)) d.Collected++;
                                else Log.Write("edge_ai_train: frame " + f + " of " + b.Class + " (batch " + d.Batches + ") was not seen to run");
                            }
                            say(step + ": Collect samples switched off (not saved)");
                            SwitchCollect(main, editorDir, box, false);
                            collecting = false;
                        }
                        catch (ToolException)
                        {
                            if (collecting) { try { SwitchCollect(main, editorDir, box, false); } catch (Exception ex) { Log.Write("edge_ai_train: could not switch Collect samples off: " + ex.Message); } }
                            throw;
                        }
                        d.Frames += frames.Count;
                        left = left.Where(f => !held.Contains(f)).ToList();
                    }
                    d.NotCollected = left.Count;
                    expected = d.Frames;
                }

                say(step + ": labelling the " + (collect ? "collected" : "unlabelled") + " images in the classifier");
                sheet = EdgeAiTraining.OpenSheet(main, k.Cell, say);
                int labelled;
                try { rows = EdgeAiTraining.LabelAll(sheet, b.Class, expected, say, out labelled); }
                catch (ToolException ex)
                {
                    // never leave the property sheet open (every later step would stop at it): its labels go, the samples stay
                    try { if (EdgeAiTraining.OpenSheetWindow() != null) EdgeAiTraining.PressCancel(sheet, say); } catch (Exception) { }
                    throw new ToolException(ex.Message + " The " + b.Class + " images are " + (collect ? "collected but " : "") + "not labelled (the property sheet was closed with Cancel): " +
                                            "call edge_ai_train only=['" + b.Class + "'] collect=false to label them." +
                                            (n < batches.Count ? " The classes after it were not trained: then edge_ai_train only=[" + string.Join(", ", batches.Skip(n).Select(x => "'" + x.Class + "'").ToArray()) + "]." : ""));
                }
                d.Labelled = labelled;
                var row = rows.FirstOrDefault(r => r.Name == b.Class);
                d.InClassifier = row == null ? 0 : row.Labelled;
                d.Total = row == null ? 0 : row.Total;
                var h = EdgeAiTraining.ModelHealth(sheet);
                if (h.HasValue) health = h;
                say(step + ": OK keeps the labels");
                EdgeAiTraining.PressOk(sheet, say);
                if (collect && d.Collected < d.Frames) d.Note = "Next was not seen to run on " + (d.Frames - d.Collected) + " frame(s)";
                if (collect && d.NotCollected > 0) d.Note = (d.Note == null ? "" : d.Note + "; ") + d.NotCollected + " image(s) never reached the filmstrip and were not collected";
                Session.Note("info", b.Class + ": " + d.Labelled + " of " + b.Images.Count + " image(s) " + (collect ? "collected and " : "") + "labelled" +
                                     (d.Batches > 1 ? " (" + d.Batches + " filmstrip batches)" : ""));
            }

            // 4. The copies (copy_to): Vision Suite's own Copy and Paste of the trained cell
            if (copies.Count > 0) PasteCopies(main, k.Cell, copies, say);

            // 5. A blank cell next to the switch, as a person clicks an empty cell (a selected formula cell can open its editor)
            ClickBlankBeside(main, jobFile, box);

            // 6. One save, then the counts read back from the saved job (and each copy checked against the trained cell)
            var trained = done.Where(x => !x.Skipped).ToList();
            bool changed = trained.Count > 0 || copies.Count > 0;
            string savedCounts = null;
            List<string> copyLines = null;
            int copiesSame = 0;
            if (save && changed)
            {
                say("Saving " + jobName);
                VisionSuiteImport.SaveJobAs(main, jobFile, true, quiet);
                try
                {
                    var after = JobArchive.Load(jobFile);
                    string sn;
                    int? unl;
                    var counts = EdgeAiState.ClassCounts(MainSheet(after, out sn).Get(k.Cell).State as JsonObject, after.FileData, out unl);
                    if (counts != null)
                        savedCounts = string.Join(", ", counts.Select(kv => kv.Key + " " + kv.Value).ToArray()) + " labelled" + (unl.HasValue ? ", " + unl.Value + " unlabelled" : "");
                    if (copies.Count > 0) copyLines = CheckCopies(after, k.Cell, copies, out copiesSame);
                }
                catch (Exception ex) { Log.Write("edge_ai_train: could not read the saved classifier: " + ex.Message); }
            }

            sb.AppendLine();
            foreach (var d in done)
            {
                if (d.Skipped) { sb.AppendLine(d.Class + ": " + d.Note + "."); continue; }
                sb.AppendLine(d.Class + ": " + (collect ? d.Frames + " of " + d.Images + " image(s) collected" +
                                                          (d.Batches > 1 ? " in " + d.Batches + " filmstrip batches (it holds " + d.Holds + " of these images at a time)" : "") + ", " + d.Labelled + " labelled"
                                                        : d.Labelled + " unlabelled image(s) labelled") + " -> " + d.InClassifier + " labelled in the classifier" +
                              (d.Total > d.InClassifier ? " (" + d.Total + " images in its row)" : "") + (d.Note != null ? " (" + d.Note + ")" : "") + ".");
            }
            sb.AppendLine("Model Health: " + (health.HasValue ? health.Value.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " %" : "not read") + ".");
            if (!changed) sb.AppendLine("Nothing was collected, so the job was not saved.");
            else if (!save) sb.AppendLine("Not saved (save: false): the training" + (copies.Count > 0 ? " and the copies are" : " is") + " in Vision Suite only. Save it with import_to_vision_suite start_from='open' save_as=<the job file> overwrite=true.");
            else sb.AppendLine("Saved " + Cfg.Display(jobFile) + (savedCounts != null ? "; the saved classifier holds " + savedCounts : "") + ".");
            if (copyLines != null) foreach (var l in copyLines) sb.AppendLine(l);
            sb.AppendLine("Collect samples is unticked. " + (sw.ElapsedMilliseconds / 1000) + " s.");
            sb.AppendLine("Next: run the training images (vision_suite_run_images images='train') and compare the classes with the labels.");
            var result = new ToolResult().Text(sb.ToString().TrimEnd());
            result.Structured = Json.Obj("kind", "edge_ai_train", "cell", k.Cell, "saved", save && changed, "model_health", health.HasValue ? (object)Math.Round(health.Value, 1) : null,
                                         "classes", done.Select(d => (object)Json.Obj("class", d.Class, "label", d.Label, "images", d.Images, "collected", collect ? d.Frames : d.Labelled,
                                                                                         "labelled", d.Labelled, "not_collected", d.NotCollected, "filmstrip_batches", d.Batches,
                                                                                         "labelled_in_classifier", d.InClassifier, "skipped", d.Skipped)).ToList(),
                                         "copies", copies.Count == 0 ? null : (object)copies.Select(c => (object)c.Target).ToList(), "copies_checked_same", copyLines == null ? null : (object)copiesSame);
            // the picture: the trained classifier on the last image it saw
            try { using (var bmp = VisionSuiteUi.Capture("image")) result.Image(VisionSuiteUi.ToPng(bmp, 1600), "image/png"); }
            catch (Exception) { }
            Session.Note("trained", "Trained " + k.Cell + ": " + string.Join(", ", done.Select(d => d.Class + " " + d.InClassifier).ToArray()) +
                         (health.HasValue ? ", Model Health " + health.Value.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " %" : "") +
                         (copies.Count > 0 ? "; copied to " + string.Join(", ", copies.Select(c => c.Target).ToArray()) : ""));
            return result;
        }

        /// <summary>A blank cell next to the Collect Samples switch, clicked as a person clicks an empty cell (a selected
        /// formula cell can open its editor). Nothing happens when the job has no blank cell there.</summary>
        private static void ClickBlankBeside(AutomationElement main, string jobFile, Cell box)
        {
            if (box == null) return;
            try
            {
                var arch = JobArchive.Load(jobFile);
                string sn;
                var occupied = new HashSet<string>(MainSheet(arch, out sn).Cells.Where(c => c.Expression.Length > 0).Select(c => c.Address), StringComparer.OrdinalIgnoreCase);
                for (int col = box.Col + 1; col < CellAddr.MaxCols; col++)
                    if (!occupied.Contains(CellAddr.Format(col, box.Row))) { VisionSuiteUi.ClickBlankCell(main, CellAddr.Format(col, box.Row)); break; }
            }
            catch (Exception ex) { Log.Write("edge_ai_train: no blank cell clicked: " + ex.Message); }
        }

        // ------------------------------------------------------------------ copies of a trained classifier (copy_to)

        /// <summary>The copies in the plan's words: each target, what it replaces and the formula the paste gives it (and
        /// that formula, when it differs from the one the cell holds now: a reference fixed with $ points at the source's row).</summary>
        private static void CopyPlanLines(StringBuilder sb, EdgeAiTraining.Classifier k, List<EdgeAiTraining.CellCopy> copies, bool afterTraining)
        {
            sb.AppendLine((afterTraining ? "Then copied" : "Copied") + " to " + copies.Count + " cell(s) with Vision Suite's own Copy and Paste (the samples, labels and model go along; " +
                          "relative references move with the paste), then one save and a check of each copy in the saved job:");
            foreach (var c in copies)
            {
                bool differs = c.Replaces != null && !string.Equals(c.Replaces.Replace(" ", ""), c.Formula.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
                sb.AppendLine("  " + c.Target + (c.Replaces == null ? " (empty)" : " (replaces its classifier)") + ": " + Cell.Clip(c.Formula, 110) +
                              (differs ? "  - NOTE: the cell holds " + Cell.Clip(c.Replaces, 110) + " now; check the references the copy keeps" : ""));
            }
        }

        /// <summary>
        /// copy_to on its own: the classifier already holds labelled samples, so it is copied as it is (no filmstrip, no
        /// labels), the job saved once and each copy checked in the saved job.
        /// </summary>
        private ToolResult CopyClassifierOnly(JsonObject args, string jobFile, EdgeAiTraining.Classifier k, Cell box, List<EdgeAiTraining.CellCopy> copies, JobArchive archive)
        {
            string sheetName;
            var source = MainSheet(archive, out sheetName).Get(k.Cell);
            var sb = new StringBuilder();
            sb.AppendLine("Classifier " + k.Cell + (k.Name.Length > 0 ? " (" + k.Name + ")" : "") + " of " + Path.GetFileName(jobFile) + " holds " +
                          EdgeAiState.Counts(source.State as JsonObject, archive.FileData) + " in the saved job: it is copied as it is, without training.");
            CopyPlanLines(sb, k, copies, false);
            if (args.Bool("dry_run"))
                return new ToolResult().Text(sb.AppendLine("DRY RUN - Vision Suite was not touched. The classifier is selected and copied, pasted into each cell (each waits until Vision Suite " +
                                                           "has made the classifier), then one save.").ToString().TrimEnd());
            bool save = !args.Has("save") || args.Bool("save");
            string how;
            var editorDir = VisionSuiteBridge.ResolveEditorDir(Install, out how);
            var jobName = Path.GetFileNameWithoutExtension(jobFile);
            return Tasks.Run("edge_ai_train", say =>
            {
                var sw = Stopwatch.StartNew();
                var main = VisionSuiteUi.MainWindow();
                VisionSuiteImport.CloseHiddenDialogs(say);
                var open = VisionSuiteUi.Dialogs();
                if (open.Count > 0) throw new ToolException("Vision Suite has a window open ('" + open[0].Current.Name + "'): close it and try again.");
                // a ticked Collect samples would collect into the classifier on every run the pastes cause
                if (box != null && editorDir != null)
                {
                    string shown;
                    VisionSuiteUi.ReadCells(main, new[] { box.Address }).TryGetValue(box.Address, out shown);
                    var ticked = EdgeAiTraining.ShownTicked(shown);
                    if (ticked == true || (ticked == null && EdgeAiTraining.IsTicked(box) != false)) { say("Collect samples switched off (not saved)"); SwitchCollect(main, editorDir, box, false); }
                }
                PasteCopies(main, k.Cell, copies, say);
                ClickBlankBeside(main, jobFile, box);
                List<string> lines = null;
                int same = 0;
                if (save)
                {
                    say("Saving " + jobName);
                    VisionSuiteImport.SaveJobAs(main, jobFile, true, s => Log.Write("edge_ai_train: " + s));
                    lines = CheckCopies(JobArchive.Load(jobFile), k.Cell, copies, out same);
                }
                sb.AppendLine();
                if (!save) sb.AppendLine("Not saved (save: false): the copies are in Vision Suite only. Save the job with import_to_vision_suite start_from='open' save_as=<the job file> overwrite=true.");
                else
                {
                    sb.AppendLine("Saved " + Cfg.Display(jobFile) + ".");
                    foreach (var l in lines) sb.AppendLine(l);
                }
                sb.AppendLine((sw.ElapsedMilliseconds / 1000) + " s. Next: run the training images (vision_suite_run_images images='train') and compare each classifier's class with the labels.");
                var r = new ToolResult().Text(sb.ToString().TrimEnd());
                r.Structured = Json.Obj("kind", "edge_ai_train", "cell", k.Cell, "saved", save, "copies", copies.Select(c => (object)c.Target).ToList(),
                                        "copies_checked_same", lines == null ? null : (object)same);
                try { using (var bmp = VisionSuiteUi.Capture("sheet")) r.Image(VisionSuiteUi.ToPng(bmp, 1600), "image/png"); }
                catch (Exception) { }
                Session.Note("trained", "Copied " + k.Cell + " to " + string.Join(", ", copies.Select(c => c.Target).ToArray()) +
                                        (lines != null ? " (" + same + " of " + copies.Count + " match in the saved job)" : ""));
                return r;
            });
        }

        /// <summary>
        /// Copies the trained classifier cell into each target with Vision Suite's own Copy and Paste, as an engineer does:
        /// the formula bar's address box selects the cell, the toolbar's Copy takes it with its samples, labels and model (a
        /// trained cell's state is data files inside the job, which a JSON paste cannot carry), then each target is
        /// selected and pasted. Vision Suite makes the classifier while it pastes, with Paste disabled: the next paste waits
        /// until it is enabled again. A question Vision Suite asks stops the copies (answered with its safest button).
        /// </summary>
        private static void PasteCopies(AutomationElement main, string source, List<EdgeAiTraining.CellCopy> copies, Action<string> say)
        {
            say("Copying " + source + " (formula bar address box, toolbar Copy)");
            VisionSuiteUi.GoToCell(main, source);
            VisionSuiteUi.CopySelection(main, 30000);
            int n = 0;
            foreach (var c in copies)
            {
                n++;
                say("Pasting the classifier into " + c.Target + " (" + n + " of " + copies.Count + ")");
                var before = new HashSet<int>();
                foreach (var d in VisionSuiteUi.Dialogs()) { try { before.Add(d.Current.NativeWindowHandle); } catch (ElementNotAvailableException) { } }
                VisionSuiteUi.GoToCell(main, c.Target);
                VisionSuiteUi.PasteAtSelection(main, 120000);
                // Paste goes disabled while Vision Suite makes the classifier, then enabled again
                var sw = Stopwatch.StartNew();
                bool told = false;
                while (true)
                {
                    Thread.Sleep(sw.ElapsedMilliseconds < 3000 ? 300 : 1000);
                    var asked = VisionSuiteUi.Dialogs().FirstOrDefault(d =>
                    {
                        try { return !before.Contains(d.Current.NativeWindowHandle) && VisionSuiteUi.FindButton(d, "OK", "Cancel", "Yes", "No", "Close") != null; }
                        catch (ElementNotAvailableException) { return false; }
                    });
                    if (asked != null)
                    {
                        string text;
                        try { text = (asked.Current.Name ?? "") + ": " + VisionSuiteUi.DialogText(asked); } catch (ElementNotAvailableException) { text = "(a message)"; }
                        if (!VisionSuiteUi.PressButton(asked, "Cancel", "No", "OK", "Close")) VisionSuiteUi.Cancel(asked);
                        throw new ToolException("Vision Suite asked while pasting the classifier into " + c.Target + ": " + Cell.Clip(text, 200) +
                                                " - answered with its safest button and stopped. " + (n > 1 ? "The copies before it are in the open job, not saved. " : "") +
                                                "Nothing was saved.");
                    }
                    var lost = EdgeAiTraining.LostConnection();
                    if (lost != null) throw new ToolException(EdgeAiTraining.CrashHelp + " (Vision Suite: " + Cell.Clip(lost, 160) + ")");
                    bool ready;
                    try { ready = sw.ElapsedMilliseconds > 2000 && VisionSuiteUi.PasteReady(main) && !EdgeAiTraining.Busy(); } catch (Exception) { ready = false; }
                    if (ready) break;
                    if (!told && sw.ElapsedMilliseconds > 10000) { say("Vision Suite is making the classifier in " + c.Target); told = true; }
                    if (sw.ElapsedMilliseconds > 300000)
                        throw new ToolException("Vision Suite was still busy 5 minutes after pasting the classifier into " + c.Target + " (Paste stayed disabled). Nothing was saved.");
                }
                VisionSuiteUi.WaitForIdle(main, 20000);
            }
        }

        /// <summary>Each copy in the saved job, checked against the trained cell: one line per copy, and how many match.</summary>
        private static List<string> CheckCopies(JobArchive saved, string source, List<EdgeAiTraining.CellCopy> copies, out int same)
        {
            same = 0;
            string sn;
            var sh = MainSheet(saved, out sn);
            var src = sh.Get(source);
            var lines = new List<string>();
            if (src == null) { lines.Add("CHECK: " + source + " is not in the saved job, so the copies were not compared."); return lines; }
            var counts = EdgeAiState.Counts(src.State as JsonObject, saved.FileData);
            foreach (var c in copies)
            {
                var diff = EdgeAiTraining.CopyDifference(src, sh.Get(c.Target), c, saved.FileData);
                if (diff == null) same++;
                lines.Add((diff == null ? "  " : "  DIFFERS ") + c.Target + ": " + (diff == null ? "same as " + source + " (" + counts + ")" : diff) + ".");
            }
            lines.Insert(0, "Copies in the saved job: " + same + " of " + copies.Count + " match " + source + (same == copies.Count ? "." : " - see DIFFERS below; edge_ai_train cell=" + source + " copy_to=[...] copies again."));
            return lines;
        }

        // ------------------------------------------------------------------ prepare_delivery

        private ToolResult PrepareDelivery(JsonObject args)
        {
            string title;
            var jobFile = OpenEmulatorJob(args, out title);
            var archive = JobArchive.Load(jobFile);
            string sheetName;
            var sh = MainSheet(archive, out sheetName);
            string range;
            var others = new List<string>();
            if (args.Has("range"))
            {
                var bits = (args.Str("range") ?? "").Split(':');
                int c0, r0, c1, r1;
                if (bits.Length != 2 || !CellAddr.TryParse(bits[0], out c0, out r0) || !CellAddr.TryParse(bits[1], out c1, out r1) || c1 < c0 || r1 < r0)
                    throw new ToolException("range must look like 'B50:E52' (top-left:bottom-right).");
                range = CellAddr.Format(c0, r0) + ":" + CellAddr.Format(c1, r1);
            }
            else range = EdgeAiTraining.TestLogRange(sh, out others);
            if (range == null)
                return new ToolResult().Text("No TEST LOG rows in " + Path.GetFileName(jobFile) + " (cells named Output_Test* or a 'TEST LOG' heading): nothing to clear. Pass range= to clear other rows.");
            if (CellAddr.InRange("A0", range)) throw new ToolException("range must not include A0 (the image acquisition cell).");
            if (others.Count > 0)
                throw new ToolException("The TEST LOG rows " + range + " also hold " + string.Join(", ", others.ToArray()) + ", which are not part of the log: pass range= with only the log's rows.");
            var readers = EdgeAiTraining.ReadersOf(sh, range);
            if (readers.Count > 0)
                throw new ToolException("Other cells read the rows " + range + " (" + string.Join(", ", readers.Take(12).ToArray()) + "): they would show #ERR once it is cleared. Change them first.");
            var cleared = sh.Cells.Where(c => CellAddr.InRange(c.Address, range) && (c.Expression.Length > 0 || c.Name.Length > 0)).OrderBy(c => c.Row).ThenBy(c => c.Col).ToList();
            var sb = new StringBuilder();
            sb.AppendLine("Job: " + Cfg.Display(jobFile) + ". Rows " + range + " (" + cleared.Count + " cell(s)):");
            foreach (var c in cleared) sb.AppendLine("  " + c.Address + (c.Name.Length > 0 ? " " + c.Name : "") + ": " + Cell.Clip(c.Expression, 90));
            if (cleared.Count == 0) return new ToolResult().Text(sb.AppendLine("Already clear: nothing to do.").ToString().TrimEnd());
            if (args.Bool("dry_run")) return new ToolResult().Text(sb.AppendLine("DRY RUN - Vision Suite was not touched. The rows are cleared in the open job, then it is saved over its file.").ToString().TrimEnd());

            string how;
            var editorDir = VisionSuiteBridge.ResolveEditorDir(Install, out how);
            if (editorDir == null) throw new ToolException("No In-Sight spreadsheet editor is installed.");
            var addrs = cleared.Select(c => c.Address).ToList();
            return Tasks.Run("prepare_delivery", say =>
            {
                var main = VisionSuiteUi.MainWindow();
                var bits = range.Split(':');
                var plan = new VisionSuiteImport.Plan
                {
                    EditorDir = editorDir,
                    SaveAs = jobFile,
                    Overwrite = true,
                    BlockCells = new List<Cell>(),
                    OnStep = s => Log.Write("prepare_delivery: " + s)
                };
                // the block's cells are all empty: the paste clears the whole range, as a build clears the rest of its block
                plan.Chunks.Add(new KeyValuePair<string, JsonObject>(bits[0], VisionSuiteBridge.BuildCopyBuffer(new List<Cell>(), range)));
                say("Clearing the test log rows " + range + " and saving " + Path.GetFileNameWithoutExtension(jobFile));
                VisionSuiteImport.Run(plan, new StringBuilder());
                // the saved file is the proof
                var after = JobArchive.Load(jobFile);
                string sn;
                var left = MainSheet(after, out sn).Cells.Where(c => CellAddr.InRange(c.Address, range) && c.Expression.Length > 0).Select(c => c.Address).ToList();
                if (left.Count > 0) throw new ToolException("Saved, but the saved job still has " + string.Join(", ", left.ToArray()) + " in " + range + ": Vision Suite did not clear them.");
                try { JobPackage.NoteDelivery(jobFile, range, addrs); } catch (Exception ex) { Log.Write("prepare_delivery: design note: " + ex.Message); }
                sb.AppendLine("Cleared " + range + " and saved " + Cfg.Display(jobFile) + " (signed by Vision Suite); the saved file has nothing left in those rows.");
                sb.AppendLine("The design keeps the rows (a rebuild for more development logs again) and the application plan is where it was.");
                sb.AppendLine("Next: document_job writes the final report.");
                var r = new ToolResult().Text(sb.ToString().TrimEnd());
                try { using (var bmp = VisionSuiteUi.Capture("sheet")) r.Image(VisionSuiteUi.ToPng(bmp, 1600), "image/png"); }
                catch (Exception) { }
                Session.Note("built", "Ready for delivery: test log " + range + " cleared and saved");
                return r;
            });
        }
    }
}
