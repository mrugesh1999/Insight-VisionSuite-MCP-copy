using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    /// <summary>Quick start (the in-chat setup panel), workspace setup, pickers, opening files, task waiting.</summary>
    public sealed partial class Toolbox
    {
        public const string QuickStartUi = "ui://insight-vision-suite/quick-start.html";

        /// <summary>Tool _meta that shows an in-chat panel (MCP Apps) with the tool's result.</summary>
        public static JsonObject UiMeta(string uri) { return Json.Obj("ui", Json.Obj("resourceUri", uri), "ui/resourceUri", uri); }

        /// <summary>Tool _meta for tools that only the in-chat panels call (hidden from the model).</summary>
        public static JsonObject AppOnly() { return Json.Obj("ui", Json.Obj("visibility", Json.Arr("app"))); }

        private void RegisterSetupTools(McpServer server)
        {
            server.Tools.Add(new ToolDef
            {
                Name = "quick_start",
                Title = "Quick start",
                ReadOnly = false,
                Meta = UiMeta(QuickStartUi),
                Description =
                    "START HERE, for a fresh session or a new project only. In the Claude desktop app it opens the Quick Start panel in the chat, where the user checks this PC (In-Sight " +
                    "Vision Suite and the In-Sight 26.2 editor and emulator), picks the camera model, the project folder, new or existing job and the test " +
                    "images, and prepares Vision Suite with one button. While the panel is open the user answers there: do NOT ask for the camera, folder, job, " +
                    "images or setup in the chat, do not open choose_path and do not call workspace_setup yourself - reply with one short sentence pointing to " +
                    "the panel and end your turn; the panel sends a message when the user is done. Pass project_folder / emulator_model only when the user " +
                    "already named them. When setup is done the panel turns into a live dashboard of your work. Changes within the same project go through " +
                    "workspace_setup, never a new quick_start; when the user starts a NEW project, recommend Quick Start (or a fresh session) and call it when " +
                    "they agree. Hosts without panels get the checks as text: then use workspace_setup. The check also shows the Edge AI USB licence key " +
                    "(the PC emulator needs it for EdgeAI* tools) and says when a different connector version is installed than the one running: then tell the user to " +
                    "restart the Claude desktop app. Spreadsheet cameras: " + Setup.SpreadsheetSeries + ". Once set up: study and label the images " +
                    "(image_sets), solve it locally, then job_plan start with the user's goal; each result's Plan: line names the next step (the full " +
                    "method: read_guide 'workflow').",
                InputSchema = S.Object(S.Props(
                    "emulator_model", S.Str("Camera model the user named, e.g. IS3905M. Leave out otherwise: the user picks it in the panel."),
                    "project_folder", S.Str("Project folder the user named (job + test images). Leave out otherwise: the user picks it in the panel."),
                    "job_file", S.Str("A .jobx in the project to work on, or 'new' for a new job built from scratch."),
                    "image_folder", S.Str("Folder (or one image) with the test images, if the user named it."))),
                Handler = QuickStartPanel
            });
            server.Tools.Add(new ToolDef
            {
                Name = "workspace_setup",
                Title = "Workspace setup",
                ReadOnly = false,
                Description =
                    "The Quick Start steps without the panel, and the current state. action 'status' (default): what is installed and running, and the chosen " +
                    "camera model, project folder, job and test images. 'choose': set any of them (remembered). 'ready': start Vision Suite, start the In-Sight " +
                    "26.2 emulator for the camera model, connect the spreadsheet editor (Offline), open the job (the open one is backed up first) and load the first " +
                    "test image. 'switch_emulator': back up the open job (next to its own file) and close its tab, stop the running emulator, start the chosen model " +
                    "and connect (also a restart of the same model, e.g. after 'Licenses not found'; ready with switch_emulator=true only switches another model). " +
                    "Single steps: start_vision_suite, start_emulator, connect, open_job, load_image, stop_leftover_emulators. 'start': record that setup is " +
                    "finished. Use it when the user asks in the chat or no panel is shown; while the Quick Start panel is open the user does this there. " +
                    "Spreadsheet cameras: " + Setup.SpreadsheetSeries + ". Long steps return a task id: call wait_for_task.",
                InputSchema = S.Object(S.Props(
                    "action", S.Enum("What to do (default status).", "status", "choose", "ready", "switch_emulator", "start_vision_suite", "start_emulator", "connect", "open_job", "load_image", "stop_leftover_emulators", "start"),
                    "emulator_model", S.Str("Camera model to emulate, e.g. IS3905M (the customer's camera; match the image size)."),
                    "emulator_version", S.Str("In-Sight version (default 26.2.0)."),
                    "project_folder", S.Str("The customer's project folder (job files + test images). Added to the workspace folders if needed."),
                    "job_file", S.Str("A different .jobx than the newest one in the project folder, or 'new' to build a new job from scratch (in its own new folder)."),
                    "image_folder", S.Str("A different image folder (or one image) than the one found in the project folder."),
                    "switch_emulator", S.Bool("ready: if an emulator for another camera model is running, back up the open job, stop it and start the chosen model (default false)."),
                    "device", S.Str("connect: a camera to connect the spreadsheet editor to instead of the emulator, by its name or IP address as Vision Suite's Home page lists it. For verification runs on the camera (vision_suite_run_images); builds stay on the emulator unless on_camera=true."),
                    "remember", S.Bool("Remember these choices for next time (default true)."))),
                Handler = WorkspaceSetup
            });
            server.Tools.Add(new ToolDef
            {
                Name = "session_status",
                Title = "Session status (panel)",
                Meta = AppOnly(),
                Description = "Live state for the in-chat Quick Start panel and its dashboard: choices, what is running, and the stream of Claude's steps in this session. Not for the model: use workspace_setup.",
                InputSchema = S.Object(S.Props("since", S.Int("The revision the panel already shows (the answer is short when nothing changed)."))),
                Handler = SessionStatus
            });
            server.Tools.Add(new ToolDef
            {
                Name = "stop_task",
                Title = "Stop (panel)",
                ReadOnly = false,
                Meta = AppOnly(),
                Description = "The dashboard's Stop button: ends the Vision Suite operation running now at once, and Claude's next call stops. Not for the model.",
                InputSchema = S.Object(S.Props()),
                Handler = a => Tasks.StopFromUser()
            });
            server.Tools.Add(new ToolDef
            {
                Name = "choose_path",
                Title = "Choose a file or folder",
                ReadOnly = false,
                Description = "Opens the normal Windows file or folder picker on the user's screen (in front of Claude) and returns what they chose. " +
                              "Use it only when the user asks for a picker or no Quick Start panel is shown: kind='folder' for the project folder (or an image folder), 'job' for a .jobx, 'image' for one image. " +
                              "With purpose set, the choice is remembered as the default and added to the workspace folders. Tell the user to look for the dialog.",
                InputSchema = S.Object(S.Props(
                    "kind", S.Enum("What to pick (default folder).", "folder", "job", "image", "file"),
                    "purpose", S.Enum("Remember the choice as (optional): 'project' = the project folder.", "project", "images", "job"),
                    "title", S.Str("Dialog title, e.g. 'Choose the folder with the test images'."),
                    "start_in", S.Str("Folder the dialog opens in (default: the remembered or first workspace folder)."))),
                Handler = ChoosePath
            });
            server.Tools.Add(new ToolDef
            {
                Name = "browse_folders",
                Title = "Browse folders",
                Description = "Lists the sub-folders of a folder on this PC with how many jobs (.jobx) and images each holds - the in-chat way to find the " +
                              "project folder. Without a path it lists the usual starting places (recent projects, workspace folders such as Accounts, Documents, OneDrive, Desktop, drives).",
                InputSchema = S.Object(S.Props("path", S.Str("Folder to list (default: the starting places)."))),
                Handler = BrowseFolders
            });
            server.Tools.Add(new ToolDef
            {
                Name = "open_path",
                Title = "Open file or folder",
                ReadOnly = false,
                Description = "Opens a file from the workspace on the user's PC with its normal app (job report .pdf/.html, images, .json, .zip) " +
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
                    "wait_seconds", S.Int("How long to wait in this call (default 40; never so long that the app gives up on the call).", 1, 600))),
                // answered on a thread of its own (McpServer.OwnThread), so it never queues behind another call
                Handler = a => Tasks.Wait(a.Str("task_id"), Tasks.WaitLeftMs(Math.Max(1, Json.AsInt(a["wait_seconds"] ?? 40, 40)) * 1000L))
            });
            // the one in-chat panel: Quick Start, then the live dashboard (the same page is the side pane's dashboard, see Dashboard)
            server.Resources.Add(new ResourceDef
            {
                Uri = QuickStartUi, Name = "Quick Start panel",
                Description = "Interactive setup panel shown in the chat (MCP Apps): check the PC, choose camera and project, prepare Vision Suite, then the live dashboard of Claude's work with a Stop button.",
                MimeType = "text/html;profile=mcp-app",
                Meta = Json.Obj("ui", Json.Obj("prefersBorder", true)),
                Read = () => Guides.Embedded("quick-start.html")
            });
        }

        // ================================================================= choices

        private sealed class Choices
        {
            public string Version, Model, Project, Job, Images;
            public bool NewJob;          // build a new job from scratch (no job in the project yet, or the user chose it)
            public bool NewJobChosen;    // the user picked "new job" (remembered); otherwise it only applies while the folder has no job
            public Setup.Project Scan;
            public JobFolders.ImageSets Sets;
        }

        private const string NewJobChoice = "new";

        /// <summary>The camera model and the project folder (with its job and image folder, found automatically).
        /// Paths the user gives join the workspace folders: that is how the user grants access.</summary>
        private Choices CurrentChoices(JsonObject args, List<string> notes)
        {
            if (args.Has("project_folder") || args.Has("account_folder")) Session.ProjectConfirmed = true;
            if (args.Has("emulator_model")) Session.ModelConfirmed = true;
            var c = new Choices
            {
                Version = args.Str("emulator_version") ?? Cfg.PreferredVersion,
                Model = args.Str("emulator_model") ?? Cfg.DefaultModel ?? Setup.LastUsedModel() ?? "IS3812M",
                Project = args.Str("project_folder") ?? args.Str("account_folder") ?? Cfg.DefaultProject,
                Job = args.Str("job_file"),
                Images = args.Str("image_folder")
            };
            c.Model = c.Model.Trim().ToUpperInvariant();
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
            // a job folder (<Name>-Claude-<MMdd-HHmm>) or one of the connector's own Claude-* folders picked as the project:
            // the project is the customer folder around it, and a job folder's job is the one to work on
            string pickedJobFolder = null;
            if ((args.Has("project_folder") || args.Has("account_folder")) && c.Project != null && Directory.Exists(c.Project))
            {
                var p = c.Project.TrimEnd('\\');
                for (int up = 0; up < 4; up++)
                {
                    var name = Path.GetFileName(p);
                    var parent = Path.GetDirectoryName(p);
                    if (string.IsNullOrEmpty(parent)) break;
                    if (JobFolders.IsJobFolder(p)) { pickedJobFolder = p; p = parent; break; }
                    if (name.StartsWith("Claude-", StringComparison.OrdinalIgnoreCase)) { p = parent; continue; }
                    break;
                }
                if (!string.Equals(p, c.Project, StringComparison.OrdinalIgnoreCase))
                {
                    notes.Add(Cfg.Display(c.Project) + (pickedJobFolder != null ? " is a job folder" : " is one of the connector's folders") +
                              ": the project folder is " + Cfg.Display(p) + (pickedJobFolder != null ? ", with the job in " + Path.GetFileName(pickedJobFolder) + "." : "."));
                    c.Project = p;
                }
            }
            if (string.Equals(c.Job, NewJobChoice, StringComparison.OrdinalIgnoreCase) || (args.Has("job_file") && string.IsNullOrWhiteSpace(args.Str("job_file")))) { c.Job = null; c.NewJob = c.NewJobChosen = true; }
            else c.Job = take(c.Job);
            c.Images = take(c.Images);
            bool projectChanged = (args.Has("project_folder") || args.Has("account_folder")) && !string.Equals(c.Project, Cfg.DefaultProject, StringComparison.OrdinalIgnoreCase);
            if (projectChanged) Cfg.JobFolder = null;
            if (pickedJobFolder != null)
            {
                // the job folder the user pointed at: its own job (the newest, not a working copy), or a new job built there
                Cfg.JobFolder = pickedJobFolder;
                if (!args.Has("job_file"))
                {
                    c.Job = Directory.GetFiles(pickedJobFolder, "*.jobx").Where(f => !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileNameWithoutExtension(f), "__(check|run2?)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                                     .OrderByDescending(f => { try { return File.GetLastWriteTimeUtc(f); } catch (Exception) { return DateTime.MinValue; } }).FirstOrDefault();
                    c.NewJob = c.NewJobChosen = c.Job == null;
                }
            }
            else if (projectChanged)
            {
                // another project: a job the user named that lies in one of its job folders brings that folder (its
                // labels, plan and builds); any other job starts without one, until Claude makes it
                if (!c.NewJob && c.Job != null && File.Exists(c.Job)) Cfg.JobFolder = JobFolders.FolderOfJob(c.Job, c.Project);
            }
            else if (args.Has("job_file"))
            {
                // another job: the last job's folder (its labels, plan and builds) stays with that job
                if (c.NewJobChosen && Cfg.DefaultJob != NewJobChoice) Cfg.JobFolder = null;
                else if (!c.NewJob && c.Job != null && File.Exists(c.Job) && JobFolders.IsJobFolder(Path.GetDirectoryName(c.Job)) &&
                         !string.Equals(Path.GetDirectoryName(c.Job), Cfg.JobFolder, StringComparison.OrdinalIgnoreCase))
                    Cfg.JobFolder = Path.GetDirectoryName(c.Job);
            }
            if (c.Project != null && Directory.Exists(c.Project))
            {
                c.Scan = Setup.ScanProject(c.Project);
                // the job / images remembered for this project, unless the project just changed
                if (c.Job == null && !c.NewJob && !projectChanged && Cfg.DefaultJob == NewJobChoice && !args.Has("job_file")) c.NewJob = c.NewJobChosen = true;
                if (c.Job == null && !c.NewJob && !projectChanged && Setup.IsInside(Cfg.DefaultJob, c.Project) && File.Exists(Cfg.DefaultJob) &&
                    Cfg.DefaultJob.IndexOf("\\Claude-Runs\\", StringComparison.OrdinalIgnoreCase) < 0 && Cfg.DefaultJob.IndexOf("\\Claude-Backups\\", StringComparison.OrdinalIgnoreCase) < 0) c.Job = Cfg.DefaultJob;
                if (c.Images == null && !projectChanged && Setup.IsInside(Cfg.DefaultImages, c.Project) && Directory.Exists(Cfg.DefaultImages)) c.Images = Cfg.DefaultImages;
                if (c.Job == null && !c.NewJob) c.Job = c.Scan.Jobs.FirstOrDefault(j => !JobFolders.IsJobFolder(Path.GetDirectoryName(j)) || (Cfg.JobFolder != null && Setup.IsInside(j, Cfg.JobFolder)));
                if (c.Job == null) c.NewJob = true;   // no job in the folder yet: Claude builds one from scratch
                // the project's images are all the images in its folder and sub-folders (Claude splits them 80/20 into training and test)
                if (c.Images == null && c.Scan.ImageFolders.Count > 0) c.Images = c.Project;
            }
            else
            {
                if (c.Job == null && !c.NewJob && Cfg.DefaultJob != null && File.Exists(Cfg.DefaultJob)) c.Job = Cfg.DefaultJob;
                if (c.Job == null) c.NewJob = true;
                if (c.Images == null && Cfg.DefaultImages != null && Directory.Exists(Cfg.DefaultImages)) c.Images = Cfg.DefaultImages;
            }
            if (Cfg.JobFolder != null && c.Project != null && Setup.IsInside(Cfg.JobFolder, c.Project)) c.Sets = JobFolders.Load(Cfg.JobFolder);
            bool remember = !args.Has("remember") || args.Bool("remember");
            if (remember)
            {
                bool dirty = changed;
                if (args.Has("emulator_model") && c.Model != Cfg.DefaultModel) { Cfg.DefaultModel = c.Model; dirty = true; }
                if (args.Has("emulator_model")) { Config.PushRecent(Cfg.RecentModels, c.Model, 6); dirty = true; }
                if (c.Project != Cfg.DefaultProject) { Cfg.DefaultProject = c.Project; dirty = true; }
                if (Session.ProjectConfirmed && c.Project != null && (args.Has("project_folder") || args.Has("account_folder"))) { Config.PushRecent(Cfg.RecentProjects, c.Project, 6); dirty = true; }
                var jobChoice = c.NewJobChosen ? NewJobChoice : c.Job;
                if (jobChoice != Cfg.DefaultJob) { Cfg.DefaultJob = jobChoice; dirty = true; }
                if (c.Images != Cfg.DefaultImages) { Cfg.DefaultImages = c.Images; dirty = true; }
                if (dirty) { try { Cfg.Save(); } catch (Exception ex) { notes.Add("Could not save the choices: " + ex.Message); } }
            }
            if (projectChanged || args.Has("emulator_model") || args.Has("job_file") || args.Has("image_folder")) Session.Touch();
            return c;
        }

        // ================================================================= quick start panel, workspace setup

        private ToolResult QuickStartPanel(JsonObject args)
        {
            var notes = new List<string>();
            // a fresh start: last time's project and camera are only suggestions until the user picks them
            if (!args.Has("project_folder") && !args.Has("account_folder")) Session.ProjectConfirmed = false;
            if (!args.Has("emulator_model")) Session.ModelConfirmed = false;
            Session.Started = false;
            var ch = CurrentChoices(args, notes);
            var r = CheckResult(ch, notes, null, true);
            r.Structured["panelId"] = Session.NewPanel();
            Session.Note("panel", "Quick Start opened");
            return r;
        }

        private ToolResult WorkspaceSetup(JsonObject args)
        {
            var action = args.Str("action") ?? "status";
            var notes = new List<string>();
            Choices ch;
            try { ch = CurrentChoices(args, notes); }
            catch (Exception ex)
            {
                // a choice that cannot be used still answers with the setup as it stands, so the panel never shows stale
                // choices (it used to fall back to the last project after a bare error)
                if (ex is ToolException || (action != "choose" && action != "remember")) throw;
                Log.Write("workspace_setup " + action + " " + Json.Write(args) + ": " + ex);
                var keep = CurrentChoices(new JsonObject(), new List<string>());
                var bad = CheckResult(keep, notes, "STOPPED: could not use that choice (" + ex.GetType().Name + ": " + ex.Message + "). The setup is unchanged.", false);
                bad.IsError = true;
                return bad;
            }
            switch (action)
            {
                case "status":
                case "check":
                    return CheckResult(ch, notes, null, false);
                case "choose":
                case "remember":
                    return CheckResult(ch, notes, "Saved the choices.", false);
                case "start":
                    {
                        Session.Started = true;
                        Session.ProjectConfirmed = Session.ProjectConfirmed || ch.Project != null;
                        Session.Note("start", "Setup finished: " + ch.Model + (ch.Project != null ? ", " + Cfg.Display(ch.Project) : ""));
                        return CheckResult(ch, notes, "Quick Start finished.", false);
                    }
                case "stop_leftover_emulators":
                    {
                        int n = 0;
                        foreach (var e in Setup.RunningEmulators().Where(x => !x.FromVisionSuite && x.Root != null && x.Root.IndexOf("ISVS-MCP", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            try { Process.GetProcessById(e.Pid).Kill(); n++; } catch (Exception) { }
                        }
                        return CheckResult(ch, notes, "Stopped " + n + " leftover emulator process(es) started by an older version of this connector.", false);
                    }
            }
            bool switchEmu = action == "switch_emulator" || args.Bool("switch_emulator");
            return Tasks.Run("workspace_setup " + action, say =>
            {
                var log = new List<string>();
                Action<string> step = s => { log.Add(s); say(s); };
                try { RunSetupAction(action, ch, step, switchEmu, string.IsNullOrWhiteSpace(args.Str("device")) ? null : args.Str("device").Trim()); }
                catch (ToolException ex) { log.Add("STOPPED: " + ex.Message); var r = CheckResult(ch, notes, string.Join("\n", log.ToArray()), false); r.IsError = true; return r; }
                var done = CheckResult(ch, notes, string.Join("\n", log.ToArray()), false);
                if (action == "ready" && done.Structured.Bool("ready")) Session.Note("ready", "Workspace ready: " + ch.Model + " emulator (In-Sight " + ch.Version + ")");
                return done;
            });
        }

        /// <summary>Backs up the job open in Vision Suite before anything replaces it, in Claude-Backups next to its own file
        /// (its own project, whichever job Claude works on); a job never saved to a file goes to the chosen job's or
        /// project's Claude-Backups. Returns the open job's tab caption after the check (null when no job is open).</summary>
        private string BackupOpenJob(Choices ch, Action<string> step)
        {
            var main = Setup.MainWindowOrNull();
            if (main == null) return null;
            var title = VisionSuiteImport.CurrentJobTitle(main) ?? "";
            if (title.Length == 0) return null;
            // a job on a camera has no Save Job As to a file here (the camera's own Save Job window opens): it stays on the camera
            if (!VisionSuiteImport.OnEmulator(title))
            {
                step("The open job " + title + " is on a camera and stays there: no backup on this PC.");
                return title;
            }
            VisionSuiteUi.ShowEditorTab(main);
            var status = VisionSuiteUi.Status();
            var notOffline = VisionSuiteUi.NotOfflineReason(status);
            if (notOffline != null) throw new ToolException(notOffline);
            var home = Cfg.JobFolder != null && Directory.Exists(Cfg.JobFolder) ? Cfg.JobFolder
                     : ch.Project != null && Directory.Exists(ch.Project) ? ch.Project : Cfg.Roots.Select(r => r.Path).FirstOrDefault();
            VisionSuiteImport.BackupIfChanged(main, home == null ? null : Path.Combine(home, "Claude-Backups"), FindJobFile, step);
            return VisionSuiteImport.CurrentJobTitle(main);
        }

        private void RunSetupAction(string action, Choices ch, Action<string> step, bool switchEmulator, string device = null)
        {
            bool all = action == "ready";
            if (all)
            {
                if (Install.VisionSuiteExe == null) throw new ToolException("In-Sight Vision Suite is not installed.");
                if (!Install.Editors.Any(e => Setup.VersionMatches(e.Version, ch.Version))) throw new ToolException("The In-Sight " + ch.Version + " spreadsheet editor is not installed.");
            }
            if (all || action == "start_vision_suite" || action == "start_emulator" || action == "switch_emulator" || action == "connect")
                step(Setup.StartVisionSuite(Install, step));
            if (all || action == "start_emulator" || action == "switch_emulator")
            {
                // the user asked for the emulator: a job tab on a camera would keep the editor there
                if (action == "switch_emulator")
                {
                    var left = Setup.CloseCameraJobTab(step);
                    if (left != null) step(left);
                }
                var running = Setup.RunningEmulators().Where(e => e.FromVisionSuite).ToList();
                // action 'switch_emulator' always gives a fresh emulator, also of the same model: one that has lost its tool
                // licence ('Licenses not found') works again only once it is restarted
                var other = running.FirstOrDefault(e => Setup.ModelKey(e.Model) != Setup.ModelKey(ch.Model) || !Setup.VersionMatches(e.Version, ch.Version)) ??
                            (action == "switch_emulator" ? running.FirstOrDefault() : null);
                if (other != null)
                {
                    if (!switchEmulator)
                        throw new ToolException("An " + other.Describe() + " emulator is running, but the camera chosen is " + ch.Model + " (In-Sight " + ch.Version + "). " +
                                                "Switch it (the open job is backed up first): workspace_setup action='switch_emulator' - or choose " + other.Model + " as the camera.");
                    var checkedTitle = BackupOpenJob(ch, step);
                    // a tab left on the stopped emulator would pass for the spreadsheet being connected
                    var closed = Setup.CloseEmulatorJobTab(checkedTitle, step);
                    if (closed != null) step(closed);
                    step(Setup.StopEmulator(step));
                }
                running = Setup.RunningEmulators().Where(e => e.FromVisionSuite).ToList();
                if (running.Count == 0) step(Setup.StartEmulator(Install, ch.Version, ch.Model, step));
                else step("The emulator is running: " + running[0].Describe() + ".");
            }
            if (all || action == "connect" || action == "switch_emulator")
            {
                string fw;
                step(Setup.ConnectSpreadsheet(step, out fw, action == "connect" ? device : null));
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
                    if (title.Length > 0 && !VisionSuiteImport.OnEmulator(title))
                        throw new ToolException("Vision Suite is connected to a camera (" + title + "): opening a job there replaces the job the camera has open. Open it on the emulator " +
                                                "(workspace_setup action='switch_emulator'), or load it onto the camera by hand.");
                    BackupOpenJob(ch, step);
                    VisionSuiteImport.OpenJob(main, job, true, step);
                    step("Opened " + Cfg.Display(job));
                }
            }
            if ((all && !string.IsNullOrEmpty(ch.Images)) || action == "load_image")
            {
                if (string.IsNullOrEmpty(ch.Images)) throw new ToolException("Choose the test images first (image_folder).");
                var first = ch.Sets != null && ch.Sets.Train.Count > 0 ? ch.Sets.Train[0] : null;
                if (first == null)
                {
                    var set = Setup.Images(Cfg.Resolve(ch.Images));
                    if (set.Files.Count == 0) throw new ToolException("No images in " + ch.Images + ".");
                    first = set.Files[0];
                }
                step(VisionSuiteImport.OpenImage(VisionSuiteUi.MainWindow(), first));
            }
        }

        // ================================================================= the check

        private sealed class Check
        {
            public string Id, Label, State, Detail, Fix, Action;
            public object ToJson() { return Json.Obj("id", Id, "label", Label, "state", State, "detail", Detail, "fix", Fix, "action", Action); }
        }

        /// <summary>Looks at everything without changing anything (fast: process list, a few UI reads, file headers).
        /// <paramref name="panel"/>: the result opens the Quick Start panel, so the text tells Claude to let the user work there.</summary>
        private ToolResult CheckResult(Choices ch, List<string> notes, string message, bool panel)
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
            var newest = Install.Editors.Select(e => e.Version).OrderByDescending(v => v, new VersionOrder()).FirstOrDefault();

            var main = Setup.MainWindowOrNull();
            bool vsStarting = main == null && Setup.VisionSuiteProcessRunning();
            add("vision_suite_running", "Vision Suite running", main != null ? "ok" : "todo",
                main != null ? "" : (vsStarting ? "starting up" : "not running"), "Start it (button), or open In-Sight Vision Suite yourself.", main != null ? null : "start_vision_suite");

            var emus = Setup.RunningEmulators();
            var vsEmus = emus.Where(e => e.FromVisionSuite).ToList();
            var mine = vsEmus.FirstOrDefault();
            bool modelOk = false, versionOk = false;
            if (mine == null)
                add("emulator", "Emulator running (" + ch.Model + ", " + mm + ")", "todo", "no emulator is running", "Start it (button) or in Vision Suite: Home > gear > Emulator > Start.", "start_emulator");
            else
            {
                versionOk = Setup.VersionMatches(mine.Version, ch.Version);
                modelOk = Setup.ModelKey(mine.Model) == Setup.ModelKey(ch.Model);
                add("emulator", "Emulator running (" + ch.Model + ", " + mm + ")", versionOk && modelOk ? "ok" : "warn", mine.Describe(),
                    versionOk ? (modelOk ? null : "It emulates " + mine.Model + ", not " + ch.Model + ". Switch emulator (the open job is backed up first).")
                              : "It runs In-Sight " + mine.Version + ". Jobs here are built for " + mm + ": switch to the " + mm + " emulator.",
                    versionOk && modelOk ? null : "switch_emulator");
            }
            var strays = emus.Where(e => !e.FromVisionSuite && e.Root != null && e.Root.IndexOf("ISVS-MCP", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (strays.Count > 0)
                add("leftovers", "No leftover emulator processes", "warn", strays.Count + " left by an older version of this connector", "Stop them (button).", "stop_leftover_emulators");

            string job = null, runMode = null, inUse = null;
            bool editorOpen = false;
            var dialogs = new List<string>();
            if (main != null)
            {
                var status = VisionSuiteUi.Status();
                job = Setup.ConnectedJob(main);
                editorOpen = status.Str("spreadsheetEditor") == "open" && job != null;
                add("spreadsheet", "Spreadsheet editor connected", editorOpen ? "ok" : "todo", editorOpen ? job : "not connected",
                    "Connect (button) or in Vision Suite: Home > select the emulator > Spreadsheet Connect.", editorOpen ? null : (vsEmus.Count > 0 ? "connect" : null));
                if (editorOpen)
                {
                    string how;
                    var dir = VisionSuiteBridge.ResolveEditorDir(Install, out how);
                    inUse = dir == null ? "?" : Path.GetFileName(dir).Replace("In-Sight ", "");
                    add("editor_in_use", "Editor in use is " + mm, Setup.VersionMatches(inUse, ch.Version) ? "ok" : "warn", "In-Sight " + inUse,
                        "Connect to a device or emulator running In-Sight " + mm + ".", null);
                    runMode = status.Str("runMode");
                    add("offline", "Offline (editing allowed)", string.Equals(runMode, "Offline", StringComparison.OrdinalIgnoreCase) ? "ok" : "warn", runMode ?? status.Str("view") ?? "?",
                        "Put the sensor Offline in Vision Suite before building or changing a job.", null);
                    // the user switched Vision Suite to the real camera (to record images, say): builds, runs and training
                    // go to the emulator on this PC
                    var device = job.Substring(job.IndexOf('@') + 1).Trim();
                    if (job.Contains("@") && device.Length > 0 && !VisionSuiteImport.OnEmulator(job))
                        add("device", "Connected to the emulator", "warn", "connected to " + device + ", a camera, not the emulator on this PC",
                            "Verification runs work on the camera (vision_suite_run_images: the camera's own acquisition and inspection times). Builds, recordings and Edge AI " +
                            "training go to the " + ch.Model + " emulator: close the camera's job tab in Vision Suite (the job stays on the camera), then workspace_setup " +
                            "action='connect'. Images recorded on the camera: add them to the image sets (image_sets action='move').", null);
                }
                foreach (var d in VisionSuiteUi.Dialogs()) { try { dialogs.Add(d.Current.Name); } catch (Exception) { } }
                dialogs = dialogs.Where(n => n != "Emulator Configuration").ToList();
                add("dialogs", "No Vision Suite message waiting", dialogs.Count == 0 ? "ok" : "warn", dialogs.Count == 0 ? "" : string.Join(", ", dialogs.ToArray()),
                    "Answer or close the message in Vision Suite.", null);
            }

            if (Cfg.Roots.Count == 0)
                add("workspace", "Workspace folders", "fail", "none", "Choose your project folder - the connector only reads and writes inside the folders you choose.", "choose_project");

            bool projectChosen = Session.ProjectConfirmed && !string.IsNullOrEmpty(ch.Project);
            string jobFull = null;
            if (!projectChosen)
                add("project", "Project folder", "todo", "not chosen yet" + (string.IsNullOrEmpty(ch.Project) ? "" : " (last time: " + Cfg.Display(ch.Project) + ")"),
                    "Choose the folder that holds this customer's job and test images.", "choose_project");
            else if (!Directory.Exists(ch.Project))
                add("project", "Project folder", "fail", ch.Project + " not found", "Choose the project folder again.", "choose_project");
            else
            {
                var sc = ch.Scan ?? Setup.ScanProject(ch.Project);
                add("project", "Project folder", "ok", Cfg.Display(ch.Project) + ": " + sc.Jobs.Count + " job(s), " + sc.ImageFolders.Sum(kv => kv.Value) + " image(s) in " +
                    sc.ImageFolders.Count + " folder(s)", null, null);
            }
            if (!string.IsNullOrEmpty(ch.Job)) { try { jobFull = Cfg.Resolve(ch.Job); } catch (ToolException) { } }
            if (!projectChosen) { }
            else if (ch.NewJob || string.IsNullOrEmpty(ch.Job))
                add("job", "Job", "ok", "New job - Claude builds it from scratch (a blank job: only A0 = AcquireImage) in its own new folder " +
                    Path.GetFileName(ch.Project) + "\\<Name>" + JobFolders.Marker + "<MMdd-HHmm>", null, null);
            else if (jobFull == null)
                add("job", "Job", "fail", ch.Job + " not found", "Choose the job again.", "choose_job");
            else
            {
                bool isOpen = job != null && job.StartsWith(Path.GetFileNameWithoutExtension(jobFull) + "@", StringComparison.OrdinalIgnoreCase);
                add("job", "Job", isOpen ? "ok" : "todo", Cfg.Display(jobFull) + (isOpen ? " (open in Vision Suite)" : " (not open yet)"),
                    "Open it in Vision Suite (button).", isOpen ? null : (job != null ? "open_job" : null));
                // a job saved by a newer In-Sight than the connected device runs (a camera on older firmware) may not load
                // there: only a warning, the job's own file says which version saved it
                if (editorOpen && inUse != null && inUse != "?")
                {
                    var manifest = JobArchive.ReadManifest(jobFull);
                    var md = manifest == null ? null : manifest.Obj("Metadata");
                    var saved = md == null ? null : md.Str("FirmwareVersion");
                    if (!string.IsNullOrEmpty(saved) && new VersionOrder().Compare(MajorMinor(saved), MajorMinor(inUse)) > 0)
                        add("job_version", "Job version fits the connected device", "warn",
                            Path.GetFileName(jobFull) + " was saved by In-Sight " + saved + "; the connected device runs In-Sight " + inUse,
                            "A device on an older In-Sight may not load this job: build and test it on the " + mm + " emulator, and update the camera's firmware to " + MajorMinor(saved) +
                            " before the job goes on it: by hand in Vision Suite, Home > select the camera > Utilities > Firmware Update, tick Backup, press Update and wait for the restart.", null);
                }
            }

            Setup.ImageSet set = null;
            List<string> matching = new List<string>();
            if (!projectChosen) { }
            else if (string.IsNullOrEmpty(ch.Images))
                add("images", "Images", "todo", "no images in the project folder yet",
                    "Fine to start: ask the user in the chat where the customer's images are (workspace_setup action='choose' image_folder=<folder>), or they add them to the project folder (any sub-folder).", null);
            else
            {
                try { set = Setup.Images(Cfg.Resolve(ch.Images)); } catch (ToolException) { }
                if (set == null || set.Files.Count == 0) add("images", "Images", "fail", ch.Images + ": no images found", "Choose a folder with .bmp/.png/.jpg images.", "choose_images");
                else
                {
                    var size = set.Width > 0 ? set.Width + "x" + set.Height : "?";
                    var info = Reference.Camera(ch.Model);
                    var sensor = mine != null && modelOk ? mine.Sensor : info != null && info.Width > 0 ? info.Width + "x" + info.Height : null;
                    bool match = sensor == null || set.Width == 0 || sensor == size;
                    if (set.Width > 0) matching = Setup.EmulatorModels(Install, ch.Version).Where(m => { var i = Reference.Camera(m); return i != null && i.Width == set.Width && i.Height == set.Height; }).ToList();
                    add("images", "Images", match ? "ok" : "warn", Cfg.Display(set.Folder) + ": " + set.Files.Count + " image(s)" + (Directory.Exists(ch.Images) ? " in the folder and its sub-folders" : "") + ", " + size +
                        (sensor == null ? "" : match ? " (matches the " + ch.Model + " sensor)" : " - the " + ch.Model + " sensor is " + sensor),
                        match ? null : "Pick the camera model whose sensor matches the images (" + size + ")" + (matching.Count > 0 ? ": " + string.Join(", ", matching.Take(6).ToArray()) : "") + ".", null);
                }
            }
            // images added to the project after the sets were made (recorded on the camera, say) are in neither set
            if (projectChosen && ch.Sets != null && !string.IsNullOrEmpty(ch.Sets.Source) && Directory.Exists(ch.Sets.Source))
            {
                var fresh = ch.Sets.NotListed(Setup.ImageFiles(ch.Sets.Source));
                var gone = ch.Sets.Gone();
                if (fresh.Count > 0 || gone.Count > 0)
                    add("new_images", "Image sets up to date", "warn",
                        (fresh.Count > 0 ? fresh.Count + " image(s) in " + Cfg.Display(ch.Sets.Source) + " are in neither set (added after the sets were made): " + NameList(fresh) : "") +
                        (fresh.Count > 0 && gone.Count > 0 ? "; " : "") + (gone.Count > 0 ? gone.Count + " image(s) of the sets are gone from the folder: " + NameList(gone) : ""),
                        "Look at the new images (contact_sheet) and add them with image_sets action='move' train=[...] / test=[...], or exclude=[...] to leave them out.", null);
            }
            var key = Setup.EdgeAiKey();
            string restart;
            var versions = ConnectorVersions(out restart);

            // the job, images and project have checks of their own below; a camera connected instead of the emulator, a job
            // saved by a newer In-Sight and new images are warnings to act on, not steps of the setup
            var advisory = new[] { "job", "images", "project", "device", "job_version", "new_images" };
            bool ready = checks.Where(c => !advisory.Contains(c.Id)).All(c => c.State == "ok" || (c.State == "warn" && c.Id == "leftovers")) &&
                         (!projectChosen || checks.Where(c => c.Id == "project").All(c => c.State == "ok"));
            bool installed = checks.Where(c => c.Id == "vision_suite" || c.Id == "editor" || c.Id == "emulator_installed").All(c => c.State == "ok");

            // ---------------- text for Claude
            var sb = new StringBuilder();
            if (panel && McpServer.ClientShowsApps)
            {
                sb.AppendLine("QUICK START panel is open in the chat (In-Sight Vision Suite connector " + ServerVersion + ").");
                if (restart != null) sb.AppendLine("IMPORTANT, tell the user in your reply: " + restart);
                sb.AppendLine("The user now checks the PC, picks the camera model, project folder, job and test images in the panel and presses Prepare; the panel then sends you a message with the choices.");
                sb.AppendLine("Do NOT ask for any of these in the chat, do not open choose_path, do not call workspace_setup or quick_start yourself, and do not upload or copy the project images anywhere.");
                sb.AppendLine("Reply with one short sentence pointing to the panel (e.g. \"Pick your camera and project folder in the panel above - I'll take it from there.\") and end your turn.");
                if (Dashboard.Url != null) sb.AppendLine(DashboardLine());
                sb.AppendLine();
                sb.AppendLine("This PC: " + (installed ? "Vision Suite " + Install.VisionSuiteVersion + " with In-Sight " + mm + " editor and emulator installed" : "something is missing (the panel shows what)") +
                              (newest != null ? "; newest In-Sight installed: " + newest : "") + ".");
                sb.AppendLine("Running: Vision Suite " + (main != null ? "yes" : "no") + ", emulator " + (mine != null ? mine.Describe() : "none") + (editorOpen ? ", spreadsheet editor connected to " + job : "") + ".");
                if (!Session.ProjectConfirmed && !string.IsNullOrEmpty(Cfg.DefaultProject))
                {
                    sb.AppendLine("Last used (only a suggestion, NOT chosen): project " + Cfg.Display(Cfg.DefaultProject) + ", camera " + (Cfg.DefaultModel ?? "-") + ".");
                    // where that project stood, so a resumed session can say so (nothing is recorded until the user picks it)
                    foreach (var l in PlanAndMemoryLines(Cfg.DefaultProject, true)) sb.AppendLine("Last used project: " + l);
                }
                if (key == null) sb.AppendLine("Edge AI licence key (USB): not found - Edge AI tools would show errors in the emulator.");
                if (projectChosen) foreach (var l in PlanAndMemoryLines(ch.Project, false)) sb.AppendLine(l);
            }
            else
            {
                sb.AppendLine("QUICK START - In-Sight Vision Suite connector " + ServerVersion);
                if (restart != null) sb.AppendLine("[WARN] " + restart);
                if (!string.IsNullOrEmpty(message)) sb.AppendLine(message).AppendLine();
                foreach (var n in notes) sb.AppendLine(n);
                foreach (var c in checks)
                    sb.AppendLine((c.State == "ok" ? "[OK]   " : c.State == "warn" ? "[WARN] " : c.State == "fail" ? "[FAIL] " : "[TODO] ") + c.Label +
                                  (string.IsNullOrEmpty(c.Detail) ? "" : ": " + c.Detail) + (c.State != "ok" && !string.IsNullOrEmpty(c.Fix) ? "  -> " + c.Fix : ""));
                sb.AppendLine("[INFO] Edge AI licence key (USB): " + (key ?? "not found - EdgeAI* tools show errors in the emulator without it"));
                sb.AppendLine();
                sb.AppendLine(ready ? "READY: Vision Suite, the " + mm + " emulator and the spreadsheet editor are set up." :
                                      "NOT READY YET. workspace_setup action='ready' does every missing step (tell the user not to touch Vision Suite meanwhile).");
                sb.AppendLine("Choices: camera model " + ch.Model + (Session.ModelConfirmed ? "" : " (remembered, not confirmed)") + ", In-Sight " + ch.Version +
                              ", project folder " + (projectChosen ? ch.Project : "NOT CHOSEN (ask the user, then workspace_setup action='choose' project_folder=...)") +
                              ", job " + (ch.NewJob ? "NEW (build from scratch, start_from='blank'; it gets its own folder in the project)" : ch.Job ?? "-") + ", images " + (ch.Images ?? "-") + ".");
                if (ch.Sets != null)
                {
                    int labelled = ch.Sets.All.Count(f => ch.Sets.LabelOf(f) != null);
                    sb.AppendLine("Image sets (" + Cfg.Display(JobFolders.ManifestPath(ch.Sets.Folder)) + "): " + ch.Sets.Train.Count + " training, " + ch.Sets.Test.Count + " test" +
                                  (labelled > 0 ? ", " + labelled + " labelled" + (ch.Sets.Classes.Count > 0 ? " (" + string.Join(", ", ch.Sets.Classes.ToArray()) + ")" : "") : ", not labelled yet") + ".");
                }
                if (matching.Count > 0 && set != null && !matching.Contains(ch.Model)) sb.AppendLine("Camera models whose sensor matches the images: " + string.Join(", ", matching.ToArray()) + ".");
                if (projectChosen) foreach (var l in PlanAndMemoryLines(ch.Project, false)) sb.AppendLine(l);
                else if (!string.IsNullOrEmpty(Cfg.DefaultProject)) foreach (var l in PlanAndMemoryLines(Cfg.DefaultProject, true)) sb.AppendLine("Last used project: " + l);
                if (Dashboard.Url != null) sb.AppendLine(DashboardLine());
            }

            // ---------------- structure for the panel
            var result = new ToolResult().Text(sb.ToString().TrimEnd());
            var o = new JsonObject();
            o["ready"] = ready;
            o["installed"] = installed;
            o["message"] = message;
            o["checks"] = checks.Select(c => c.ToJson()).ToList();
            o["install"] = Json.Obj(
                "visionSuite", Json.Obj("ok", Install.VisionSuiteExe != null, "version", Install.VisionSuiteVersion),
                "editor", Json.Obj("ok", editor != null, "version", editor != null ? editor.Version : null, "installed", Install.Editors.Select(e => (object)e.Version).ToList()),
                "emulator", Json.Obj("ok", emuInstalled != null, "version", emuInstalled != null ? emuInstalled.Version : null),
                "newest", newest, "wanted", ch.Version);
            o["running"] = Json.Obj(
                "visionSuite", main != null ? "running" : vsStarting ? "starting" : "stopped",
                "emulator", mine == null ? null : Json.Obj("model", mine.Model, "version", mine.Version, "sensor", mine.Sensor, "matches", modelOk && versionOk),
                "spreadsheet", Json.Obj("connected", editorOpen, "job", job, "runMode", runMode, "editorVersion", inUse),
                "dialogs", dialogs.Cast<object>().ToList());
            o["edgeAiKey"] = Json.Obj("present", key != null, "detail", key);
            o["choices"] = Json.Obj("emulatorModel", Session.ModelConfirmed ? ch.Model : null, "emulatorVersion", ch.Version,
                                    "projectFolder", projectChosen ? ch.Project : null, "projectLabel", projectChosen ? Cfg.Display(ch.Project) : null,
                                    "jobFile", ch.NewJob || !projectChosen ? null : (jobFull ?? ch.Job), "newJob", ch.NewJob, "jobFolder", projectChosen ? Cfg.JobFolder : null,
                                    "imageFolder", projectChosen ? (set != null ? set.Folder : ch.Images) : null);
            // last time's project and camera are offered first, as one-click suggestions
            var recentProjects = new List<string>();
            if (!string.IsNullOrEmpty(Cfg.DefaultProject)) recentProjects.Add(Cfg.DefaultProject);
            recentProjects.AddRange(Cfg.RecentProjects);
            var recentModels = new List<string>();
            if (!string.IsNullOrEmpty(Cfg.DefaultModel)) recentModels.Add(Cfg.DefaultModel);
            recentModels.AddRange(Cfg.RecentModels);
            o["suggested"] = Json.Obj("emulatorModel", ch.Model, "projectFolder", Cfg.DefaultProject,
                                      "recentProjects", recentProjects.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).Take(5)
                                                                      .Select(p => (object)Json.Obj("path", p, "label", Path.GetFileName(p), "display", Cfg.Display(p))).ToList(),
                                      "recentModels", recentModels.Distinct(StringComparer.OrdinalIgnoreCase).Take(5).Cast<object>().ToList(),
                                      "matchingModels", matching.Cast<object>().ToList());
            if (projectChosen && ch.Scan != null)
            {
                o["jobs"] = ch.Scan.Jobs.Select(j => (object)Json.Obj("path", j, "label", RelativeTo(j, ch.Project))).ToList();
                o["imageFolders"] = ch.Scan.ImageFolders.Select(kv => (object)Json.Obj("path", kv.Key, "label", RelativeTo(kv.Key, ch.Project), "count", kv.Value)).ToList();
                o["images"] = set == null ? null : Json.Obj("count", set.Files.Count, "width", set.Width, "height", set.Height, "folder", set.Folder);
            }
            if (ch.Sets != null) o["imageSets"] = Json.Obj("train", ch.Sets.Train.Count, "test", ch.Sets.Test.Count, "manifest", JobFolders.ManifestPath(ch.Sets.Folder));
            var models = Setup.EmulatorModels(Install, ch.Version);
            o["models"] = models.Cast<object>().ToList();
            var infos = new JsonObject();
            foreach (var m in models)
            {
                var i = Reference.Camera(m);
                if (i != null) infos[m] = Json.Obj("width", i.Width, "height", i.Height, "mp", i.Megapixels, "family", i.Family, "color", i.Color);
            }
            o["modelInfo"] = infos;
            o["connectedJob"] = job;
            o["session"] = SessionJson(false);
            o["server"] = Json.Obj("version", ServerVersion, "client", McpServer.ClientName, "running", versions["running"], "installed", versions["installed"],
                                   "restartNeeded", versions["restartNeeded"], "restartMessage", restart);
            Session.LastCheck = Json.Obj("ready", ready, "installed", installed, "running", o["running"], "at", DateTime.Now.ToString("s"));
            result.Structured = o;
            return result;
        }

        /// <summary>"Plan: ..." and "Project memory: ..." for the check: a resumed session sees where the job stands
        /// (<paramref name="onlyIfAny"/>: nothing when the project has neither).</summary>
        private List<string> PlanAndMemoryLines(string project, bool onlyIfAny)
        {
            var lines = new List<string>();
            try
            {
                var plan = Plans.StatusLine();
                if (plan != null || !onlyIfAny) lines.Add(plan ?? "Plan: none yet (study and label the images, then job_plan action='start').");
                if (Directory.Exists(project) && (!onlyIfAny || File.Exists(Memory.PathFor(project)))) lines.Add(Memory.Headline(project));
            }
            catch (Exception ex) { Log.Write("Plan and memory lines: " + ex.Message); }
            return lines;
        }

        /// <summary>"26.2" of "26.2.0.1305" (a job and a device match on these two parts).</summary>
        private static string MajorMinor(string version)
        {
            return string.Join(".", (version ?? "").Trim().Split(' ')[0].Split('.').Take(2).ToArray());
        }

        /// <summary>"a.bmp, b.bmp, c.bmp ... (+12)": a few file names of a long list.</summary>
        private static string NameList(List<string> files)
        {
            return string.Join(", ", files.Take(8).Select(Path.GetFileName).ToArray()) + (files.Count > 8 ? " ... (+" + (files.Count - 8) + ")" : "");
        }

        /// <summary>Orders "26.2.0" > "25.3.1" > "6.4.0".</summary>
        private sealed class VersionOrder : IComparer<string>
        {
            public int Compare(string a, string b)
            {
                var x = (a ?? "").Split('.'); var y = (b ?? "").Split('.');
                for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
                {
                    int p = 0, q = 0;
                    if (i < x.Length) int.TryParse(x[i], out p);
                    if (i < y.Length) int.TryParse(y[i], out q);
                    if (p != q) return p.CompareTo(q);
                }
                return 0;
            }
        }

        // ================================================================= session (panel polling)

        private JsonObject SessionJson(bool full)
        {
            var o = new JsonObject();
            o["rev"] = Session.Rev;
            o["latestPanel"] = Session.LatestPanel;
            o["started"] = Session.Started;
            o["activity"] = Session.Activity();
            o["items"] = Session.Recent(full ? 40 : 12);
            o["busy"] = Session.Busy();
            o["elapsed"] = Session.Elapsed();
            o["sinceStep"] = Session.SinceLastStep();
            o["stop"] = Session.LastStop();
            o["dashboardUrl"] = Dashboard.Url;
            o["lastRun"] = Session.LastRun;
            // the application plan and project memory of the chosen project (both cached until their file changes)
            if (Session.ProjectConfirmed)
            {
                try { o["plan"] = Plans.Summary(); o["planLine"] = Plans.StatusLine(); } catch (Exception ex) { Log.Write("Plan summary: " + ex.Message); }
                try
                {
                    var mem = Memory.Summary(Cfg.DefaultProject);
                    o["memory"] = mem;
                    // the panel's hand-off and context tell Claude where the project stands
                    if (mem != null) o["memoryLine"] = "Project memory: " + Json.AsInt(mem["count"], 0) + " entries" + (Json.AsInt(mem["open"], 0) > 0 ? ", " + Json.AsInt(mem["open"], 0) + " open" : "") + " (job_memory read).";
                }
                catch (Exception ex) { Log.Write("Memory summary: " + ex.Message); }
            }
            if (full)
            {
                o["projectConfirmed"] = Session.ProjectConfirmed;
                o["modelConfirmed"] = Session.ModelConfirmed;
                o["choices"] = Json.Obj("emulatorModel", Cfg.DefaultModel, "emulatorVersion", Cfg.PreferredVersion,
                                        "projectFolder", Session.ProjectConfirmed ? Cfg.DefaultProject : null,
                                        "projectLabel", Session.ProjectConfirmed && Cfg.DefaultProject != null ? Cfg.Display(Cfg.DefaultProject) : null,
                                        "job", Cfg.DefaultJob, "jobFolder", Cfg.JobFolder, "imageFolder", Cfg.DefaultImages);
                // the side pane's setup popover has no Quick Start check to read the sensor from
                var cam = Session.ModelConfirmed && Cfg.DefaultModel != null ? Reference.Camera(Cfg.DefaultModel) : null;
                if (cam != null) o["modelInfo"] = Json.Obj(Cfg.DefaultModel, Json.Obj("width", cam.Width, "height", cam.Height, "mp", cam.Megapixels, "color", cam.Color));
                var sets = JobFolders.Load(Cfg.JobFolder);
                if (sets != null) o["imageSets"] = Json.Obj("train", sets.Train.Count, "test", sets.Test.Count);
                o["lastCheck"] = Session.LastCheck;
                o["visionSuiteRunning"] = Setup.VisionSuiteProcessRunning();
            }
            var d = Deliverables();
            if (d != null) o["deliverables"] = d;
            return o;
        }

        /// <summary>The finished job's files for the dashboard (report, package, job, folder), once document_job has
        /// written them: of the job it documented last, else of the chosen job. Null before there is a report.</summary>
        private JsonObject Deliverables()
        {
            if (!Session.ProjectConfirmed) return null;
            var job = Session.LastPackage != null && Setup.IsInside(Session.LastPackage, Cfg.DefaultProject) ? Session.LastPackage
                    : Cfg.DefaultJob != null && Cfg.DefaultJob != NewJobChoice ? Cfg.DefaultJob : null;
            try
            {
                if (job == null || !File.Exists(job)) return null;
                var p = JobPackage.Paths(job);
                string pdf = p.Str("pdf"), html = p.Str("html"), zip = p.Str("zip");
                if (!File.Exists(zip) && pdf == null && !File.Exists(html)) return null;
                var o = Json.Obj("name", Path.GetFileNameWithoutExtension(job), "job", job, "folder", p.Str("folder"), "jobFolder", Path.GetDirectoryName(job));
                if (pdf != null) o["pdf"] = pdf;
                if (File.Exists(html)) o["html"] = html;
                if (File.Exists(zip)) { o["zip"] = zip; o["zipKb"] = (int)(new FileInfo(zip).Length / 1024); o["at"] = File.GetLastWriteTime(zip).ToString("MMM d, HH:mm"); }
                return o;
            }
            catch (Exception ex) { Log.Write("Deliverables: " + ex.Message); return null; }
        }

        /// <summary>Where the live dashboard is, for Claude: the side pane of the Claude desktop app's Code tab shows it.</summary>
        private static string DashboardLine()
        {
            return "LIVE DASHBOARD: " + Dashboard.Url + " - if you have a built-in browser pane (Claude desktop app, Code tab) and it is not open there yet, open it now " +
                   "(preview_start with this url), once per session. It is the one place for this session's work: every step, the picture each step returned " +
                   "with your title and note, and the user's Stop button. Do not open other panels or pages per step.";
        }

        private ToolResult SessionStatus(JsonObject args)
        {
            int since = Json.AsInt(args["since"] ?? -1, -1);
            var r = new ToolResult();
            if (since == Session.Rev && Session.Activity() == null)
            {
                r.Text("No change.");
                r.Structured = Json.Obj("rev", Session.Rev, "unchanged", true, "latestPanel", Session.LatestPanel);
                return r;
            }
            var o = SessionJson(true);
            r.Text("Session revision " + o["rev"] + (o["activity"] != null ? ", working: " + ((JsonObject)o["activity"]).Str("label") : ", idle") + ".");
            r.Structured = o;
            return r;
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
                start = purpose == "images" ? (Cfg.DefaultImages ?? Cfg.DefaultProject) : purpose == "job" ? (Cfg.DefaultJob != null && Cfg.DefaultJob != NewJobChoice ? Path.GetDirectoryName(Cfg.DefaultJob) : Cfg.DefaultProject)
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
                foreach (var r in Cfg.Roots) place(r.Name, r.Path);
                foreach (var p in Cfg.RecentProjects.Take(4)) place("Recent: " + Path.GetFileName(p), p);
                var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                try { foreach (var d in Directory.GetDirectories(profile, "OneDrive*")) place(Path.GetFileName(d) + " / Documents", Path.Combine(d, "Documents")); } catch (Exception) { }
                place("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
                place("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
                foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Network)))
                    place(drive.Name.TrimEnd('\\') + " drive", drive.RootDirectory.FullName);
                foreach (var pl in places) list.Add(Json.Obj("name", pl.Key, "path", pl.Value));
                o["path"] = null;
                o["folders"] = list;
                o["home"] = Cfg.Roots.Select(r => r.Path).FirstOrDefault();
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
                    var nm = Path.GetFileName(d);
                    if (nm.StartsWith("Claude-", StringComparison.OrdinalIgnoreCase) || nm.StartsWith(".")) continue;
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
                    list.Add(Json.Obj("name", nm, "path", d, "jobs", jobs, "images", images, "claude", JobFolders.IsJobFolder(d)));
                }
                var here = Setup.ScanProject(path);
                var parent = Directory.GetParent(path);
                o["path"] = path;
                o["display"] = Cfg.IsInsideRoots(path) ? Cfg.Display(path) : path;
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
                                        "). For a .jobx use workspace_setup action='open_job'; or use reveal=true to show it in File Explorer.");
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            return new ToolResult().Text("Opened " + Cfg.Display(path) + " with its default app on the user's PC.").FileLink(path, null);
        }
    }
}
