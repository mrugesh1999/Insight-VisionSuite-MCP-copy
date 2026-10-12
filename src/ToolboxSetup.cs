using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    /// <summary>Quick start (checks + getting Vision Suite and the emulator ready), pickers, opening files, task waiting.</summary>
    public sealed partial class Toolbox
    {
        public const string QuickStartUi = "ui://insight-vision-suite/quick-start.html";
        public const string JobReportUi = "ui://insight-vision-suite/job-report.html";

        /// <summary>Tool _meta that shows an in-chat panel (MCP Apps) with the tool's result.</summary>
        public static JsonObject UiMeta(string uri) { return Json.Obj("ui", Json.Obj("resourceUri", uri), "ui/resourceUri", uri); }

        private void RegisterSetupTools(McpServer server)
        {
            server.Tools.Add(new ToolDef
            {
                Name = "quick_start",
                Title = "Quick start",
                ReadOnly = false,
                Meta = UiMeta(QuickStartUi),
                Description =
                    "START HERE in every new conversation. Checks this PC and gets it ready: In-Sight Vision Suite installed and running, the In-Sight 26.2 " +
                    "spreadsheet editor and emulator installed, an emulator running for the chosen camera model (3800, 3900, 6900 Controller, 8900 or L38 - the " +
                    "2800 and Advantage cannot run spreadsheets), the spreadsheet editor connected and Offline, and the PROJECT FOLDER: the one folder holding the " +
                    "customer's job(s) and test images (found automatically inside it; job_file / image_folder pick others). In Claude Desktop it shows an " +
                    "interactive Quick Start panel inside the chat. action='check' (default) only looks. action='ready' does every missing step: starts Vision " +
                    "Suite, starts the emulator, connects the spreadsheet, opens the job (after backing up the open one) and loads the first test image. Single " +
                    "steps: start_vision_suite, start_emulator, connect, open_job, load_image. Choices are remembered for next time. Long steps may return a " +
                    "task id: then call wait_for_task. If the user has no project folder yet, use choose_path (purpose 'project').",
                InputSchema = S.Object(S.Props(
                    "action", S.Enum("What to do (default check).", "check", "ready", "start_vision_suite", "start_emulator", "connect", "open_job", "load_image", "remember", "stop_leftover_emulators"),
                    "emulator_model", S.Str("Camera model to emulate, e.g. IS3812M (the customer's camera). Default: the remembered/last used model."),
                    "emulator_version", S.Str("In-Sight version (default 26.2.0)."),
                    "project_folder", S.Str("The customer's project folder (job files + test images). Added to the workspace folders if needed."),
                    "job_file", S.Str("A different .jobx than the newest one found in the project folder, or 'new' to build a new job from scratch (the default when the folder has no job)."),
                    "image_folder", S.Str("A different image folder (or one image) than the one found in the project folder."),
                    "remember", S.Bool("Remember these choices for next time (default true)."))),
                Handler = QuickStart
            });
            server.Tools.Add(new ToolDef
            {
                Name = "choose_path",
                Title = "Choose a file or folder",
                ReadOnly = false,
                Description = "Opens the normal Windows file or folder picker on the user's screen (in front of Claude) and returns what they chose. " +
                              "Use it instead of asking the user to type a path: kind='folder' for the project folder (or an image folder), 'job' for a .jobx, 'image' for one image. " +
                              "With purpose set, the choice is remembered as the default for quick_start and added to the workspace folders. Tell the user to look for the dialog.",
                InputSchema = S.Object(S.Props(
                    "kind", S.Enum("What to pick (default folder).", "folder", "job", "image", "file"),
                    "purpose", S.Enum("Remember the choice as (optional): 'project' = the project folder quick_start uses.", "project", "images", "job"),
                    "title", S.Str("Dialog title, e.g. 'Choose the folder with the test images'."),
                    "start_in", S.Str("Folder the dialog opens in (default: the remembered or first workspace folder)."))),
                Handler = ChoosePath
            });
            server.Tools.Add(new ToolDef
            {
                Name = "browse_folders",
                Title = "Browse folders",
                Description = "Lists the sub-folders of a folder on this PC with how many jobs (.jobx) and images each holds - the in-chat way to find the " +
                              "project folder. Without a path it lists the usual starting places (Documents, OneDrive, Desktop, workspace folders, drives).",
                InputSchema = S.Object(S.Props("path", S.Str("Folder to list (default: the starting places)."))),
                Handler = BrowseFolders
            });
            server.Tools.Add(new ToolDef
            {
                Name = "open_path",
                Title = "Open file or folder",
                ReadOnly = false,
                Description = "Opens a file from the workspace on the user's PC with its normal app (job report .html in the browser, images, .json, .zip, .pdf) " +
                              "or a folder in File Explorer; reveal=true shows the file selected in its folder. Use it when the user wants to see or download a " +
                              "job package, report, design file or screenshot. Programs and scripts are never opened.",
                InputSchema = S.Object(S.Props(
                    "path", S.Str("File or folder (absolute or workspace-relative)."),
                    "reveal", S.Bool("Show the file selected in File Explorer instead of opening it (default false).")), "path"),
                Handler = OpenPath
            });
            server.Tools.Add(new ToolDef
            {
                Name = "wait_for_task",
                Title = "Wait for Vision Suite task",
                Description = "Waits for a long Vision Suite operation (import, image runs, starting the emulator) that returned a task id, and returns its result " +
                              "or how far it got. Call it again while it is still working.",
                InputSchema = S.Object(S.Props(
                    "task_id", S.Str("The id returned by the long tool (default: the latest)."),
                    "wait_seconds", S.Int("How long to wait in this call (default 40).", 1, 600))),
                Handler = a => Tasks.Wait(a.Str("task_id"), Math.Min(Json.AsInt(a["wait_seconds"] ?? 40, 40) * 1000, Tasks.WaitMs))
            });
            server.Resources.Add(new ResourceDef
            {
                Uri = JobReportUi,
                Name = "Job report panel",
                Description = "In-chat job report (MCP Apps): results and speed per test image, screenshots, sheet picture, settings; buttons to open the files.",
                MimeType = "text/html;profile=mcp-app",
                Meta = Json.Obj("ui", Json.Obj("prefersBorder", true)),
                Read = () => Guides.Embedded("job-report.html")
            });
            server.Resources.Add(new ResourceDef
            {
                Uri = QuickStartUi,
                Name = "Quick Start panel",
                Description = "Interactive setup panel shown in the chat (MCP Apps): checks, start Vision Suite and the emulator, choose job/images.",
                MimeType = "text/html;profile=mcp-app",
                Meta = Json.Obj("ui", Json.Obj("prefersBorder", true)),
                Read = () => Guides.Embedded("quick-start.html")
            });
        }

        // ================================================================= quick start

        private sealed class Choices
        {
            public string Version, Model, Project, Job, Images;
            public bool NewJob;          // build a new job from scratch (no job in the project yet, or the user chose it)
            public bool NewJobChosen;    // the user picked "new job" (remembered); otherwise it only applies while the folder has no job
            public Setup.Project Scan;
        }

        private const string NewJobChoice = "new";

        /// <summary>The camera model and the project folder (with its job and image folder, found automatically).
        /// Paths the user gives join the workspace folders: that is how the user grants access.</summary>
        private Choices CurrentChoices(JsonObject args, List<string> notes)
        {
            var c = new Choices
            {
                Version = args.Str("emulator_version") ?? Cfg.PreferredVersion,
                Model = args.Str("emulator_model") ?? Cfg.DefaultModel ?? Setup.LastUsedModel() ?? "IS3812M",
                Project = args.Str("project_folder") ?? args.Str("account_folder") ?? Cfg.DefaultProject,
                Job = args.Str("job_file"),
                Images = args.Str("image_folder")
            };
            bool changed = false;
            Func<string, string> take = p =>
            {
                if (string.IsNullOrWhiteSpace(p)) return null;
                p = Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'));
                if (Path.IsPathRooted(p) && (File.Exists(p) || Directory.Exists(p)))
                {
                    var folder = File.Exists(p) ? Path.GetDirectoryName(p) : p;
                    if (Cfg.AddRoot(folder)) { changed = true; notes.Add("Added workspace folder: " + folder); }
                    return Path.GetFullPath(p).TrimEnd('\\');
                }
                try { return Cfg.Resolve(p); } catch (ToolException) { return p; }
            };
            c.Project = take(c.Project);
            if (string.Equals(c.Job, NewJobChoice, StringComparison.OrdinalIgnoreCase) || (args.Has("job_file") && string.IsNullOrWhiteSpace(args.Str("job_file")))) { c.Job = null; c.NewJob = c.NewJobChosen = true; }
            else c.Job = take(c.Job);
            c.Images = take(c.Images);
            bool projectChanged = (args.Has("project_folder") || args.Has("account_folder")) && !string.Equals(c.Project, Cfg.DefaultProject, StringComparison.OrdinalIgnoreCase);
            if (c.Project != null && Directory.Exists(c.Project))
            {
                c.Scan = Setup.ScanProject(c.Project);
                // the job / images remembered for this project, unless the project just changed
                if (c.Job == null && !c.NewJob && !projectChanged && Cfg.DefaultJob == NewJobChoice && !args.Has("job_file")) c.NewJob = c.NewJobChosen = true;
                if (c.Job == null && !c.NewJob && !projectChanged && Setup.IsInside(Cfg.DefaultJob, c.Project) && File.Exists(Cfg.DefaultJob)) c.Job = Cfg.DefaultJob;
                if (c.Images == null && !projectChanged && Setup.IsInside(Cfg.DefaultImages, c.Project) && Directory.Exists(Cfg.DefaultImages)) c.Images = Cfg.DefaultImages;
                if (c.Job == null && !c.NewJob) c.Job = c.Scan.Jobs.FirstOrDefault();
                if (c.Job == null) c.NewJob = true;   // no job in the folder yet: Claude builds one from scratch
                if (c.Images == null && c.Scan.ImageFolders.Count > 0) c.Images = c.Scan.ImageFolders[0].Key;
            }
            else
            {
                if (c.Job == null && !c.NewJob && Cfg.DefaultJob != null && File.Exists(Cfg.DefaultJob)) c.Job = Cfg.DefaultJob;
                if (c.Job == null) c.NewJob = true;
                if (c.Images == null && Cfg.DefaultImages != null && Directory.Exists(Cfg.DefaultImages)) c.Images = Cfg.DefaultImages;
            }
            bool remember = !args.Has("remember") || args.Bool("remember");
            if (remember)
            {
                bool dirty = changed;
                if (args.Has("emulator_model") && c.Model != Cfg.DefaultModel) { Cfg.DefaultModel = c.Model; dirty = true; }
                if (c.Project != Cfg.DefaultProject) { Cfg.DefaultProject = c.Project; dirty = true; }
                var jobChoice = c.NewJobChosen ? NewJobChoice : c.Job;
                if (jobChoice != Cfg.DefaultJob) { Cfg.DefaultJob = jobChoice; dirty = true; }
                if (c.Images != Cfg.DefaultImages) { Cfg.DefaultImages = c.Images; dirty = true; }
                if (dirty) { try { Cfg.Save(); } catch (Exception ex) { notes.Add("Could not save the choices: " + ex.Message); } }
            }
            return c;
        }

        private ToolResult QuickStart(JsonObject args)
        {
            var action = args.Str("action") ?? "check";
            var notes = new List<string>();
            var ch = CurrentChoices(args, notes);
            switch (action)
            {
                case "check":
                case "remember":
                    return CheckResult(ch, notes, action == "remember" ? "Saved your choices." : null);
                case "stop_leftover_emulators":
                    {
                        int n = 0;
                        foreach (var e in Setup.RunningEmulators().Where(x => !x.FromVisionSuite && x.Root != null && x.Root.IndexOf("ISVS-MCP", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            try { Process.GetProcessById(e.Pid).Kill(); n++; } catch (Exception) { }
                        }
                        return CheckResult(ch, notes, "Stopped " + n + " leftover emulator process(es) started by an older version of this connector.");
                    }
            }
            return Tasks.Run("quick_start " + action, say =>
            {
                var log = new List<string>();
                Action<string> step = s => { log.Add(s); say(s); };
                try { RunSetupAction(action, ch, step); }
                catch (ToolException ex) { log.Add("STOPPED: " + ex.Message); var r = CheckResult(ch, notes, string.Join("\n", log.ToArray())); r.IsError = true; return r; }
                return CheckResult(ch, notes, string.Join("\n", log.ToArray()));
            });
        }

        private void RunSetupAction(string action, Choices ch, Action<string> step)
        {
            bool all = action == "ready";
            if (all)
            {
                if (Install.VisionSuiteExe == null) throw new ToolException("In-Sight Vision Suite is not installed.");
                if (!Install.Editors.Any(e => Setup.VersionMatches(e.Version, ch.Version))) throw new ToolException("The In-Sight " + ch.Version + " spreadsheet editor is not installed.");
            }
            if (all || action == "start_vision_suite" || action == "start_emulator" || action == "connect")
                step(Setup.StartVisionSuite(Install, step));
            if (all || action == "start_emulator")
            {
                var running = Setup.RunningEmulators().Where(e => e.FromVisionSuite).ToList();
                if (!(all && running.Count > 0)) step(Setup.StartEmulator(Install, ch.Version, ch.Model, step));
                else step("An emulator is already running: " + running[0].Describe() + ".");
            }
            if (all || action == "connect")
            {
                string fw;
                step(Setup.ConnectSpreadsheet(step, out fw));
                if (fw != null) step("Device firmware: " + fw + (Setup.VersionMatches(fw.Split(' ')[0], ch.Version) ? "" : "  (NOT " + ch.Version + ")"));
            }
            if ((all && !ch.NewJob && !string.IsNullOrEmpty(ch.Job)) || action == "open_job")
            {
                if (ch.NewJob || string.IsNullOrEmpty(ch.Job)) throw new ToolException("The job is set to 'new job from scratch' - there is nothing to open; Claude builds it with import_to_vision_suite start_from='blank'.");
                var job = Cfg.Resolve(ch.Job);
                var main = VisionSuiteUi.MainWindow();
                var title = VisionSuiteImport.CurrentJobTitle(main) ?? "";
                if (title.StartsWith(Path.GetFileNameWithoutExtension(job) + "@", StringComparison.OrdinalIgnoreCase)) step("The job is already open: " + title);
                else
                {
                    var status = VisionSuiteUi.Status();
                    if (!string.Equals(status.Str("runMode"), "Offline", StringComparison.OrdinalIgnoreCase)) throw new ToolException("Vision Suite is Online; put it Offline before opening a job.");
                    if (title.Length > 0)
                    {
                        var name = title.Split('@')[0].Trim('[', ']', ' ');
                        foreach (var bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');
                        var backup = Path.Combine(Path.GetDirectoryName(job), "Claude-Backups", (name.Length == 0 ? "job" : name) + "_backup_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".jobx");
                        Directory.CreateDirectory(Path.GetDirectoryName(backup));
                        VisionSuiteImport.SaveJobAs(main, backup, false, step);
                        step("Backed up the job that was open (" + title + ") to " + Cfg.Display(backup));
                    }
                    VisionSuiteImport.OpenJob(main, job, true, step);
                    step("Opened " + Cfg.Display(job));
                }
            }
            if ((all && !string.IsNullOrEmpty(ch.Images)) || action == "load_image")
            {
                if (string.IsNullOrEmpty(ch.Images)) throw new ToolException("Choose the test images first (image_folder).");
                var set = Setup.Images(Cfg.Resolve(ch.Images));
                if (set.Files.Count == 0) throw new ToolException("No images in " + ch.Images + ".");
                step(VisionSuiteImport.OpenImage(VisionSuiteUi.MainWindow(), set.Files[0]));
            }
        }

        private sealed class Check
        {
            public string Id, Label, State, Detail, Fix, Action;
            public object ToJson() { return Json.Obj("id", Id, "label", Label, "state", State, "detail", Detail, "fix", Fix, "action", Action); }
        }

        /// <summary>Looks at everything without changing anything (fast: process list, a few UI reads, file headers).</summary>
        private ToolResult CheckResult(Choices ch, List<string> notes, string message)
        {
            var checks = new List<Check>();
            Action<string, string, string, string, string, string> add = (id, label, state, detail, fix, act) =>
                checks.Add(new Check { Id = id, Label = label, State = state, Detail = detail, Fix = fix, Action = act });
            var mm = string.Join(".", (ch.Version ?? "26.2").Split('.').Take(2).ToArray());

            add("vision_suite", "In-Sight Vision Suite installed", Install.VisionSuiteExe != null ? "ok" : "fail",
                Install.VisionSuiteExe != null ? "version " + Install.VisionSuiteVersion : "not found",
                "Install In-Sight Vision Suite (3.1 or later) from cognex.com > Support > Software & Firmware.", null);
            var editor = Install.Editors.FirstOrDefault(e => Setup.VersionMatches(e.Version, ch.Version));
            add("editor", "In-Sight " + mm + " spreadsheet editor installed", editor != null ? "ok" : "fail",
                editor != null ? editor.Version : "installed: " + (Install.Editors.Count == 0 ? "none" : string.Join(", ", Install.Editors.Select(e => e.Version).ToArray())),
                "Install the In-Sight " + mm + " package for Vision Suite (spreadsheet editor + emulator).", null);
            var emuInstalled = Install.Emulators.FirstOrDefault(e => Setup.VersionMatches(e.Version, ch.Version));
            add("emulator_installed", "In-Sight " + mm + " emulator installed", emuInstalled != null ? "ok" : "fail",
                emuInstalled != null ? emuInstalled.Version : "installed: " + (Install.Emulators.Count == 0 ? "none" : string.Join(", ", Install.Emulators.Select(e => e.Version).ToArray())),
                "Install the In-Sight " + mm + " emulator for Vision Suite.", null);

            var main = Setup.MainWindowOrNull();
            add("vision_suite_running", "Vision Suite running", main != null ? "ok" : "todo",
                main != null ? "" : (Setup.VisionSuiteProcessRunning() ? "starting up" : "not running"), "Start it (button), or open In-Sight Vision Suite yourself.", main != null ? null : "start_vision_suite");

            var emus = Setup.RunningEmulators();
            var vsEmus = emus.Where(e => e.FromVisionSuite).ToList();
            var mine = vsEmus.FirstOrDefault();
            if (mine == null)
                add("emulator", "Emulator running (" + ch.Model + ", " + mm + ")", "todo", "no emulator is running", "Start it (button) or in Vision Suite: Home > gear > Emulator > Start.", "start_emulator");
            else
            {
                bool versionOk = Setup.VersionMatches(mine.Version, ch.Version);
                bool modelOk = Setup.ModelKey(mine.Model) == Setup.ModelKey(ch.Model);
                add("emulator", "Emulator running (" + ch.Model + ", " + mm + ")", versionOk && modelOk ? "ok" : "warn", mine.Describe(),
                    versionOk ? (modelOk ? null : "It emulates " + mine.Model + ", not " + ch.Model + ". To switch: save your job, then Vision Suite Home > gear > Emulator > Stop, then Start emulator here.")
                              : "It runs In-Sight " + mine.Version + ". Jobs here are built for " + mm + ": stop it (Home > gear > Emulator > Stop) and start the " + mm + " emulator.", null);
            }
            var strays = emus.Where(e => !e.FromVisionSuite && e.Root != null && e.Root.IndexOf("ISVS-MCP", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (strays.Count > 0)
                add("leftovers", "No leftover emulator processes", "warn", strays.Count + " left by an older version of this connector", "Stop them (button).", "stop_leftover_emulators");

            string job = null, runMode = null;
            JsonObject status = null;
            if (main != null)
            {
                status = VisionSuiteUi.Status();
                job = Setup.ConnectedJob(main);
                bool open = status.Str("spreadsheetEditor") == "open" && job != null;
                add("spreadsheet", "Spreadsheet editor connected", open ? "ok" : "todo", open ? job : "not connected",
                    "Connect (button) or in Vision Suite: Home > select the emulator > Spreadsheet Connect.", open ? null : (vsEmus.Count > 0 ? "connect" : null));
                if (open)
                {
                    string how;
                    var dir = VisionSuiteBridge.ResolveEditorDir(Install, out how);
                    var inUse = dir == null ? "?" : Path.GetFileName(dir).Replace("In-Sight ", "");
                    add("editor_in_use", "Editor in use is " + mm, Setup.VersionMatches(inUse, ch.Version) ? "ok" : "warn", "In-Sight " + inUse,
                        "Connect to a device or emulator running In-Sight " + mm + ".", null);
                    runMode = status.Str("runMode");
                    add("offline", "Offline (editing allowed)", string.Equals(runMode, "Offline", StringComparison.OrdinalIgnoreCase) ? "ok" : "warn", runMode ?? "?",
                        "Put the sensor Offline in Vision Suite before building or changing a job.", null);
                }
                var dialogs = new List<string>();
                foreach (var d in VisionSuiteUi.Dialogs()) { try { dialogs.Add(d.Current.Name); } catch (Exception) { } }
                dialogs = dialogs.Where(n => n != "Emulator Configuration").ToList();
                add("dialogs", "No Vision Suite message waiting", dialogs.Count == 0 ? "ok" : "warn", dialogs.Count == 0 ? "" : string.Join(", ", dialogs.ToArray()),
                    "Answer or close the message in Vision Suite.", null);
            }

            if (Cfg.Roots.Count == 0)
                add("workspace", "Workspace folders", "fail", "none", "Choose your project folder - the connector only reads and writes inside the folders you choose.", "choose_project");

            string jobFull = null;
            if (string.IsNullOrEmpty(ch.Project))
                add("project", "Project folder", "todo", "not chosen", "Choose the folder that holds this customer's job and test images.", "choose_project");
            else if (!Directory.Exists(ch.Project))
                add("project", "Project folder", "fail", ch.Project + " not found", "Choose the project folder again.", "choose_project");
            else
            {
                var sc = ch.Scan ?? Setup.ScanProject(ch.Project);
                add("project", "Project folder", "ok", Cfg.Display(ch.Project) + ": " + sc.Jobs.Count + " job(s), " + sc.ImageFolders.Sum(kv => kv.Value) + " image(s) in " +
                    sc.ImageFolders.Count + " folder(s)", null, null);
            }
            if (!string.IsNullOrEmpty(ch.Job)) { try { jobFull = Cfg.Resolve(ch.Job); } catch (ToolException) { } }
            if (ch.NewJob || string.IsNullOrEmpty(ch.Job))
                add("job", "Job", "ok", "New job - Claude builds it from scratch (a blank job: only A0 = AcquireImage) and saves it in the project folder", null, null);
            else if (jobFull == null)
                add("job", "Job", "fail", ch.Job + " not found", "Choose the job again.", "choose_job");
            else
            {
                bool isOpen = job != null && job.StartsWith(Path.GetFileNameWithoutExtension(jobFull) + "@", StringComparison.OrdinalIgnoreCase);
                add("job", "Job", isOpen ? "ok" : "todo", Cfg.Display(jobFull) + (isOpen ? " (open in Vision Suite)" : " (not open yet)"),
                    "Open it in Vision Suite (button).", isOpen ? null : (job != null ? "open_job" : null));
            }

            Setup.ImageSet set = null;
            if (string.IsNullOrEmpty(ch.Images))
                add("images", "Test images", "todo", "no images in the project folder yet", "Put the customer's images in the project folder (any sub-folder).", null);
            else
            {
                try { set = Setup.Images(Cfg.Resolve(ch.Images)); } catch (ToolException) { }
                if (set == null || set.Files.Count == 0) add("images", "Test images", "fail", ch.Images + ": no images found", "Choose a folder with .bmp/.png/.jpg images.", "choose_images");
                else
                {
                    var size = set.Width > 0 ? set.Width + "x" + set.Height : "?";
                    var sensor = mine != null ? mine.Sensor : null;
                    bool match = sensor == null || sensor == size;
                    add("images", "Test images", match ? "ok" : "warn", Cfg.Display(set.Folder) + ": " + set.Files.Count + " image(s), " + size +
                        (sensor == null ? "" : match ? " (matches the " + mine.Model + " sensor)" : " - the emulator sensor is " + sensor),
                        match ? null : "Pick the camera model whose sensor matches the images (" + size + ").", null);
                }
            }

            bool ready = checks.Where(c => c.Id != "job" && c.Id != "images").All(c => c.State == "ok" || (c.State == "warn" && c.Id == "leftovers"));
            var sb = new StringBuilder();
            sb.AppendLine("QUICK START - In-Sight Vision Suite connector " + ServerVersion);
            if (!string.IsNullOrEmpty(message)) sb.AppendLine(message).AppendLine();
            foreach (var n in notes) sb.AppendLine(n);
            foreach (var c in checks)
                sb.AppendLine((c.State == "ok" ? "[OK]   " : c.State == "warn" ? "[WARN] " : c.State == "fail" ? "[FAIL] " : "[TODO] ") + c.Label +
                              (string.IsNullOrEmpty(c.Detail) ? "" : ": " + c.Detail) + (c.State != "ok" && !string.IsNullOrEmpty(c.Fix) ? "  -> " + c.Fix : ""));
            sb.AppendLine();
            sb.AppendLine(ready ? "READY: Vision Suite, the " + mm + " emulator and the spreadsheet editor are set up." :
                                  "NOT READY YET. quick_start action='ready' does every missing step automatically (tell the user not to touch Vision Suite meanwhile).");
            sb.AppendLine("Choices (remembered): camera model " + ch.Model + ", In-Sight " + ch.Version + ", project folder " + (ch.Project ?? "-") +
                          ", job " + (ch.NewJob ? "NEW (build from scratch, start_from='blank', save it in the project folder)" : ch.Job ?? "-") + ", images " + (ch.Images ?? "-") + ".");

            var result = new ToolResult().Text(sb.ToString().TrimEnd());
            var o = new JsonObject();
            o["ready"] = ready;
            o["message"] = message;
            o["checks"] = checks.Select(c => c.ToJson()).ToList();
            o["choices"] = Json.Obj("emulatorModel", ch.Model, "emulatorVersion", ch.Version, "projectFolder", ch.Project, "jobFile", ch.NewJob ? null : (jobFull ?? ch.Job),
                                    "newJob", ch.NewJob, "imageFolder", set != null ? set.Folder : ch.Images);
            if (ch.Scan != null)
            {
                o["jobs"] = ch.Scan.Jobs.Select(j => (object)Json.Obj("path", j, "label", RelativeTo(j, ch.Project))).ToList();
                o["imageFolders"] = ch.Scan.ImageFolders.Select(kv => (object)Json.Obj("path", kv.Key, "label", RelativeTo(kv.Key, ch.Project), "count", kv.Value)).ToList();
            }
            o["models"] = Setup.EmulatorModels(Install, ch.Version).Cast<object>().ToList();
            o["connectedJob"] = job;
            o["server"] = Json.Obj("version", ServerVersion, "client", McpServer.ClientName);
            result.Structured = o;
            return result;
        }

        private static string RelativeTo(string path, string folder)
        {
            if (string.IsNullOrEmpty(folder)) return path;
            var f = Path.GetFullPath(folder).TrimEnd('\\');
            var p = Path.GetFullPath(path);
            if (string.Equals(p, f, StringComparison.OrdinalIgnoreCase)) return "(project folder)";
            return p.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase) ? p.Substring(f.Length + 1) : p;
        }

        // ================================================================= pickers and opening files

        private ToolResult ChoosePath(JsonObject args)
        {
            var kind = args.Str("kind") ?? "folder";
            var purpose = args.Str("purpose");
            var start = args.Str("start_in");
            if (string.IsNullOrEmpty(start))
                start = purpose == "images" ? (Cfg.DefaultImages ?? Cfg.DefaultProject) : purpose == "job" ? (Cfg.DefaultJob != null ? Path.GetDirectoryName(Cfg.DefaultJob) : Cfg.DefaultProject)
                      : Cfg.DefaultProject != null ? Path.GetDirectoryName(Cfg.DefaultProject) : null;
            if (string.IsNullOrEmpty(start) && Cfg.Roots.Count > 0) start = Cfg.Roots[0].Path;
            if (!string.IsNullOrEmpty(start) && !Path.IsPathRooted(start)) { try { start = Cfg.Resolve(start); } catch (ToolException) { start = null; } }
            var title = args.Str("title") ?? (kind == "job" ? "Choose the In-Sight job (.jobx)" : kind == "image" ? "Choose an image" :
                        purpose == "images" ? "Choose the folder with the test images" : purpose == "project" ? "Choose the project folder (the customer's job and images)" : "Choose a folder");
            var filter = kind == "job" ? "In-Sight jobs (*.jobx)|*.jobx" : kind == "image" ? "Images (*.bmp;*.png;*.jpg;*.jpeg;*.tif;*.tiff)|*.bmp;*.png;*.jpg;*.jpeg;*.tif;*.tiff" : "All files (*.*)|*.*";
            return Tasks.Run("choose_path", say =>
            {
                say("Waiting for the user to choose in the Windows dialog");
                var path = Pickers.Pick(kind == "folder", title, start, filter);
                if (path == null) return new ToolResult().Text("The user cancelled the dialog (nothing chosen).");
                var notes = new List<string>();
                if (purpose != null)
                {
                    var key = purpose == "images" ? "image_folder" : purpose == "job" ? "job_file" : "project_folder";
                    CurrentChoices(Json.Obj(key, path), notes);
                }
                else if (Cfg.AddRoot(File.Exists(path) ? Path.GetDirectoryName(path) : path)) { Cfg.Save(); notes.Add("Added to the workspace folders."); }
                var r = new ToolResult().Text("Chosen: " + path + (notes.Count > 0 ? "\n" + string.Join("\n", notes.ToArray()) : ""));
                r.Structured = Json.Obj("path", path, "purpose", purpose);
                return r;
            }, exclusive: false);
        }

        private ToolResult BrowseFolders(JsonObject args)
        {
            var path = args.Str("path");
            var o = new JsonObject();
            var list = new List<object>();
            var sb = new StringBuilder();
            if (string.IsNullOrWhiteSpace(path))
            {
                var places = new List<KeyValuePair<string, string>>();
                Action<string, string> place = (label, p) =>
                {
                    if (!string.IsNullOrEmpty(p) && Directory.Exists(p) && !places.Any(x => string.Equals(x.Value.TrimEnd('\\'), p.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                        places.Add(new KeyValuePair<string, string>(label, p));
                };
                if (!string.IsNullOrEmpty(Cfg.DefaultProject)) place("Current project", Cfg.DefaultProject);
                foreach (var r in Cfg.Roots) place(r.Name, r.Path);
                var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                try { foreach (var d in Directory.GetDirectories(profile, "OneDrive*")) place(Path.GetFileName(d) + " / Documents", Path.Combine(d, "Documents")); } catch (Exception) { }
                place("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
                place("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Network)))
                    place(drive.Name.TrimEnd('\\') + " drive", drive.RootDirectory.FullName);
                foreach (var pl in places) list.Add(Json.Obj("name", pl.Key, "path", pl.Value));
                o["path"] = null;
                o["folders"] = list;
                sb.AppendLine("Starting places:");
                foreach (var pl in places) sb.AppendLine("  " + pl.Key + ": " + pl.Value);
            }
            else
            {
                path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
                if (!Path.IsPathRooted(path)) { try { path = Cfg.Resolve(path); } catch (ToolException) { } }
                if (!Directory.Exists(path)) throw new ToolException("Folder not found: " + path);
                path = Path.GetFullPath(path);
                string[] subs;
                try { subs = Directory.GetDirectories(path); } catch (Exception ex) { throw new ToolException("Cannot open " + path + ": " + ex.Message); }
                foreach (var d in subs.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        var attr = File.GetAttributes(d);
                        if ((attr & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    }
                    catch (Exception) { continue; }
                    int jobs = 0, images = 0;
                    try
                    {
                        foreach (var f in Directory.EnumerateFiles(d).Take(5000))
                        {
                            if (f.EndsWith(".jobx", StringComparison.OrdinalIgnoreCase)) jobs++;
                            else if (ImageTools.IsImage(f)) images++;
                        }
                    }
                    catch (Exception) { }
                    list.Add(Json.Obj("name", Path.GetFileName(d), "path", d, "jobs", jobs, "images", images));
                }
                var here = Setup.ScanProject(path);
                var parent = Directory.GetParent(path);
                o["path"] = path;
                o["parent"] = parent == null ? null : parent.FullName;
                o["folders"] = list;
                o["here"] = Json.Obj("jobs", here.Jobs.Count, "images", here.ImageFolders.Sum(kv => kv.Value), "imageFolders", here.ImageFolders.Count);
                sb.AppendLine(path + "  (inside, a few levels deep: " + here.Jobs.Count + " job(s), " + here.ImageFolders.Sum(kv => kv.Value) + " image(s))");
                foreach (var x in list.OfType<JsonObject>().Take(200))
                    sb.AppendLine("  " + x.Str("name") + (Json.AsInt(x["jobs"]) + Json.AsInt(x["images"]) > 0 ? "   [" + Json.AsInt(x["jobs"]) + " jobs, " + Json.AsInt(x["images"]) + " images]" : ""));
            }
            var r2 = new ToolResult().Text(sb.ToString().TrimEnd());
            r2.Structured = o;
            return r2;
        }

        private static readonly HashSet<string> OpenableExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".html", ".htm", ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".json", ".txt", ".md", ".csv", ".pdf", ".zip"
        };

        private ToolResult OpenPath(JsonObject args)
        {
            var path = Cfg.Resolve(args.Str("path"));
            if (args.Bool("reveal"))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
                return new ToolResult().Text("Showing " + Cfg.Display(path) + " in File Explorer.");
            }
            if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
                return new ToolResult().Text("Opened the folder " + Cfg.Display(path) + " in File Explorer.");
            }
            if (!OpenableExtensions.Contains(Path.GetExtension(path)))
                throw new ToolException("Only documents, images, .json, .zip and folders are opened this way (not " + Path.GetExtension(path) +
                                        "). For a .jobx use quick_start action='open_job'; or use reveal=true to show it in File Explorer.");
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return new ToolResult().Text("Opened " + Cfg.Display(path) + " with its default app on the user's PC.").FileLink(path, null);
        }
    }
}
