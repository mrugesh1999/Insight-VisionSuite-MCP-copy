using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IsvsMcp
{
    /// <summary>
    /// What has happened since the connector started, kept in memory so the in-chat panels stay in step with the
    /// conversation: the Quick Start panel polls it (session_status) and, once the workspace is ready, becomes a live
    /// dashboard of what Claude is doing. Every tool call is a row in that stream; a long Vision Suite operation keeps
    /// its row running until its background task ends, and the result it reports (for example "11 PASS, 1 FAIL")
    /// becomes that row's note. Nothing here is saved; the remembered choices live in the config file.
    /// </summary>
    public static class Session
    {
        /// <summary>One row of the activity stream.</summary>
        public sealed class Item
        {
            public int Id;
            public DateTime At = DateTime.Now;
            /// <summary>running, done, failed, stopped (the user pressed Stop), info (a milestone outside any tool call), or
            /// next (the plan step that comes next; it turns into info once another milestone follows).</summary>
            public string Tool, Label, Detail, State = "running", Note;
            /// <summary>The stage of the application plan the call belongs to ("Build with verify"): the dashboard heads
            /// each stage's rows with it.</summary>
            public string Stage;
            /// <summary>What Claude wrote with a picture (the tool's note), shown with it in the dashboard.</summary>
            public string Says;
            public double Seconds;
            /// <summary>The background task that ends this row (Tasks.Run), instead of the tool call returning.</summary>
            public string LongTool;
            /// <summary>The picture the step returned to Claude (an image, a contact sheet, a Vision Suite screenshot):
            /// base64 and type, kept in memory for the newest rows only, so the dashboard can show it again.</summary>
            public string ImageData, ImageMime;

            public object ToJson(LongTask current)
            {
                var o = Json.Obj("id", Id, "at", At.ToString("HH:mm:ss"), "label", Label, "state", State);
                if (!string.IsNullOrEmpty(Stage)) o["stage"] = Stage;
                if (!string.IsNullOrEmpty(Detail)) o["detail"] = Detail;
                if (!string.IsNullOrEmpty(Note)) o["note"] = Note;
                if (!string.IsNullOrEmpty(Says)) o["says"] = Says;
                if (ImageData != null) o["image"] = true;
                if (State == "running")
                {
                    o["seconds"] = (int)(DateTime.Now - At).TotalSeconds;
                    if (current != null && LongTool != null && current.Tool == LongTool && current.Step != "starting") o["step"] = current.Step;
                }
                else if (State != "info" && State != "next") o["seconds"] = Math.Round(Seconds, Seconds < 10 ? 1 : 0);
                return o;
            }
        }

        private static readonly object Gate = new object();
        private static readonly List<Item> Items = new List<Item>();
        private static int _rev = 1, _panel, _nextItem;

        /// <summary>The row of the tool call running on this thread (and in its background task), for notes.</summary>
        [ThreadStatic] public static int CurrentItem;

        /// <summary>Changes whenever anything the panels show changes.</summary>
        public static int Rev { get { lock (Gate) return _rev; } }
        /// <summary>The newest Quick Start panel; older panels shrink to one line.</summary>
        public static int LatestPanel { get { lock (Gate) return _panel; } }
        /// <summary>The user finished Quick Start (Start button), or Claude started building or testing.</summary>
        public static bool Started;
        /// <summary>False after a fresh Quick Start until the user (or Claude, from the user's words) picks the
        /// project folder: the remembered folder from an earlier conversation is only a suggestion.</summary>
        public static bool ProjectConfirmed = true;
        /// <summary>Same for the camera model.</summary>
        public static bool ModelConfirmed = true;
        /// <summary>The structured result of the latest workspace check.</summary>
        public static JsonObject LastCheck;
        /// <summary>The latest test run: job, counts and times, for the dashboard.</summary>
        public static JsonObject LastRun;
        /// <summary>The job whose report and package document_job wrote last (the dashboard's deliverables).</summary>
        public static string LastPackage;
        /// <summary>How many rows the dashboard's feed keeps (the whole session, in practice).</summary>
        public const int MaxRows = 400;
        /// <summary>How many rows keep their picture (0.1 to 1 MB each, in memory only).</summary>
        public const int KeptImages = 12;

        public static void Touch() { lock (Gate) _rev++; }

        public static int NewPanel()
        {
            lock (Gate) { _rev++; return ++_panel; }
        }

        private static void Add(Item it)
        {
            Items.Add(it);
            // the dashboard is a feed of the whole session (pictures are kept for the newest rows only)
            while (Items.Count > MaxRows) Items.RemoveAt(0);
            _rev++;
        }

        /// <summary>A milestone ("Built Ring-Check.jobx (412 cells)"). Inside a tool call it becomes that row's note;
        /// otherwise it is a row of its own.</summary>
        public static void Note(string kind, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            lock (Gate)
            {
                var it = CurrentItem == 0 ? null : Items.FirstOrDefault(x => x.Id == CurrentItem);
                if (it != null)
                {
                    it.Note = text;
                    if (kind == "error") it.State = "failed";
                    _rev++;
                    return;
                }
                Add(new Item { Id = ++_nextItem, Tool = kind, Label = text, State = kind == "error" ? "failed" : "info" });
            }
        }

        /// <summary>A plan milestone as a row of its own, under the stage it leads to: "Next: Run the training images"
        /// with "Build with verify: checks passed" as its note. The newest one is the step that comes next.</summary>
        public static void Milestone(string label, string note, string stage)
        {
            if (string.IsNullOrEmpty(label)) return;
            lock (Gate)
            {
                foreach (var old in Items.Where(x => x.State == "next")) old.State = "info";
                Add(new Item { Id = ++_nextItem, Tool = "plan", Label = label, Note = note, Stage = stage, State = "next" });
            }
        }

        /// <summary>The newest rows, oldest first.</summary>
        public static List<object> Recent(int n)
        {
            var current = Tasks.Current;
            lock (Gate) return Items.Skip(Math.Max(0, Items.Count - n)).Select(e => e.ToJson(current)).ToList();
        }

        /// <summary>The picture a row returned, for the dashboard; null when it had none or it is no longer kept.</summary>
        public static KeyValuePair<string, string>? Image(int id, out string label)
        {
            lock (Gate)
            {
                var it = Items.FirstOrDefault(x => x.Id == id);
                label = it == null ? null : it.Label + (string.IsNullOrEmpty(it.Detail) ? "" : ": " + it.Detail);
                if (it == null || it.ImageData == null) return null;
                return new KeyValuePair<string, string>(it.ImageData, it.ImageMime);
            }
        }

        /// <summary>Seconds since the first row of this session (the dashboard's "in 3m 12s").</summary>
        public static int Elapsed()
        {
            lock (Gate) return Items.Count == 0 ? 0 : (int)(DateTime.Now - Items[0].At).TotalSeconds;
        }

        // ---------------------------------------------------------------- tool calls

        /// <summary>Calls that are not Claude's work: the panels polling and browsing, and waiting on a task whose own
        /// row is already running.</summary>
        private static bool Quiet(string tool, JsonObject args)
        {
            switch (tool)
            {
                case "session_status": case "wait_for_task": case "browse_folders": case "image_preview": case "quick_start": case "stop_task":
                    return true;
                case "workspace_setup":
                    var a = args == null ? null : args.Str("action");
                    return a == null || a == "status";
            }
            return false;
        }

        /// <summary>McpServer calls this when a tool starts; the row streams into the dashboard.</summary>
        public static int ToolStarted(string tool, JsonObject args)
        {
            if (Quiet(tool, args)) return 0;
            string label, detail;
            var app = App.Now(args);
            Describe(tool, args, app, out label, out detail);
            var says = args == null ? null : args.Str("note");
            lock (Gate)
            {
                var it = new Item { Id = ++_nextItem, Tool = tool, Label = label, Detail = detail, Stage = app.Stage, Says = string.IsNullOrWhiteSpace(says) ? null : Clip(says.Trim(), 900) };
                Add(it);
                return it.Id;
            }
        }

        /// <summary>The tool call returned. A long operation still running in the background keeps its row running.</summary>
        public static void ToolFinished(int id, ToolResult r, double seconds)
        {
            if (id == 0) return;
            lock (Gate)
            {
                var it = Items.FirstOrDefault(x => x.Id == id);
                if (it == null || it.LongTool != null) return;
                Finish(it, r, seconds);
                _rev++;
            }
        }

        private static void Finish(Item it, ToolResult r, double seconds)
        {
            it.Seconds = seconds;
            var img = r == null ? null : r.Content.OfType<JsonObject>().LastOrDefault(c => c.Str("type") == "image" && c.Str("data") != null);
            if (img != null)
            {
                it.ImageData = img.Str("data");
                it.ImageMime = img.Str("mimeType") ?? "image/jpeg";
                foreach (var old in Items.Where(x => x.ImageData != null).Reverse().Skip(KeptImages)) old.ImageData = old.ImageMime = null;
            }
            if (r != null && r.IsError)
            {
                it.State = "failed";
                var msg = r.Content.OfType<JsonObject>().Where(c => c.Str("type") == "text").Select(c => c.Str("text")).FirstOrDefault() ?? "";
                it.Note = Plain(msg);
            }
            else if (it.State == "running") it.State = "done";
        }

        /// <summary>What went wrong, in the user's words: the STOPPED reason (or the last line) of an error, without plan
        /// lines and without the sentences meant for Claude ("Call wait_for_task ...", "Tell the user ...").</summary>
        public static string Plain(string msg)
        {
            var lines = (msg ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("Plan:")).ToList();
            var line = lines.LastOrDefault(l => l.StartsWith("STOPPED:")) ?? lines.LastOrDefault() ?? "";
            if (line.StartsWith("STOPPED:")) line = line.Substring(8).Trim();
            // a program error ("vision_suite_filmstrip failed: ArgumentException: Illegal characters in path.") in words
            var crash = CrashRx.Match(line);
            if (crash.Success) line = "The connector could not do this (" + crash.Groups[1].Value.TrimEnd('.') + "). Claude looks into it.";
            var kept = SentenceRx.Split(line).Where(x => x.Length > 0 && !ToClaudeRx.IsMatch(x)).ToArray();
            return Clip(kept.Length > 0 ? string.Join(" ", kept) : line, 160);
        }

        private static readonly System.Text.RegularExpressions.Regex CrashRx = new System.Text.RegularExpressions.Regex(@"^[a-z_ ]+ failed: [A-Za-z.]*Exception: (.+)$");

        /// <summary>"Collect samples switched on" for a CheckBox setting cell, "Lowest confidence set to 60" for a number;
        /// null when the cell is not one setting.</summary>
        private static string SettingChange(JsonObject cell)
        {
            var name = cell.Str("name");
            if (name == null || !name.StartsWith("Setting_")) return null;
            var words = System.Text.RegularExpressions.Regex.Replace(name.Substring(8), "(?<=[a-z0-9])(?=[A-Z])", " ").ToLowerInvariant();
            if (words.Length == 0) return null;
            words = char.ToUpperInvariant(words[0]) + words.Substring(1);
            var formula = cell.Str("formula") ?? "";
            var state = cell.Obj("state");
            if (formula.StartsWith("CheckBox(") && state != null && state.Str("base64") != null)
            {
                byte[] b;
                try { b = Convert.FromBase64String(state.Str("base64")); } catch (FormatException) { return words + " changed"; }
                return words + (b.Length > 0 && b[0] != 0 ? " switched on" : " switched off");
            }
            if (state != null && state["value"] != null) return words + " set to " + Convert.ToString(state["value"], System.Globalization.CultureInfo.InvariantCulture);
            return words + " changed";
        }

        /// <summary>A list written as JSON text ("[\"a.bmp\",\"b.bmp\"]"), as some clients send a list argument; null otherwise.</summary>
        public static List<object> JsonList(string s)
        {
            if (string.IsNullOrEmpty(s) || !s.TrimStart().StartsWith("[")) return null;
            try { return Json.Parse(s) as List<object>; } catch (Exception) { return null; }
        }

        private static readonly System.Text.RegularExpressions.Regex SentenceRx = new System.Text.RegularExpressions.Regex(@"(?<=[.!?;])\s+(?=[A-Z(])");
        private static readonly System.Text.RegularExpressions.Regex ToClaudeRx = new System.Text.RegularExpressions.Regex(
            @"^\(?(Call|Then call|Use|Pass|Run|Retry|Ask the user|Tell the user|Do not|Don't|Never|If the user|Stop here|See read_guide)\b|\b(wait_for_task|task_id|job_plan|read_guide|vision_suite_status)\b");

        /// <summary>Tasks.Run calls this on the tool call's thread: the current row now ends with the task.</summary>
        public static void TaskStarted(string tool)
        {
            if (tool == "import_to_vision_suite" || tool == "vision_suite_run_images") Started = true;
            lock (Gate)
            {
                var it = CurrentItem == 0 ? null : Items.FirstOrDefault(x => x.Id == CurrentItem);
                if (it != null) it.LongTool = tool;
                _rev++;
            }
        }

        public static void TaskFinished(string tool, ToolResult r, double seconds)
        {
            lock (Gate)
            {
                var it = Items.LastOrDefault(x => x.LongTool == tool && x.State == "running");
                if (it != null) Finish(it, r, seconds);
                _rev++;
            }
        }

        // ---------------------------------------------------------------- the dashboard's Stop button

        private static string _stopAt, _stopLabel;
        private static int _stopId;
        private static bool _stopReleased, _stopStuck, _stopClosed;

        /// <summary>The user pressed Stop (Tasks.StopFromUser), or closed Vision Suite under a running operation
        /// (<paramref name="closed"/>): the operation's row ends now. With nothing running, a row of its own says that
        /// Claude's next step stops.</summary>
        public static void Stopped(string tool, DateTime at, bool idle, bool closed = false)
        {
            lock (Gate)
            {
                var it = tool == null ? null : Items.LastOrDefault(x => x.LongTool == tool && x.State == "running");
                if (it != null)
                {
                    it.State = "stopped";
                    it.Seconds = (at - it.At).TotalSeconds;
                    it.Note = (closed ? "Vision Suite was closed at " : "Stopped by you at ") + at.ToString("HH:mm:ss");
                }
                else
                {
                    it = new Item { Id = ++_nextItem, At = at, Tool = "stop", Label = "You pressed Stop", State = "stopped",
                                    Note = idle ? "Nothing was running in Vision Suite. Claude stops at its next step and reports back." : null };
                    Add(it);
                }
                _stopAt = at.ToString("HH:mm:ss");
                _stopLabel = it.Label;
                _stopId = it.Id;
                _stopReleased = idle;
                _stopStuck = false;
                _stopClosed = closed;
                _rev++;
            }
        }

        /// <summary>The stopped operation let go of Vision Suite (stuck: it is still inside one Vision Suite call).</summary>
        public static void Released(string tool, bool stuck)
        {
            lock (Gate)
            {
                _stopReleased = !stuck;
                _stopStuck = stuck;
                _rev++;
            }
        }

        /// <summary>The operation the latest Stop ended has let go of Vision Suite.</summary>
        public static bool StopReleased { get { lock (Gate) return _stopAt != null && _stopReleased; } }

        /// <summary>The latest Stop while it is the newest thing in the stream (null otherwise): the dashboards show it
        /// until Claude's next step starts.</summary>
        public static JsonObject LastStop()
        {
            lock (Gate)
            {
                if (_stopAt == null || Items.Any(x => x.Id > _stopId && x.State != "info" && x.State != "next")) return null;
                var o = Json.Obj("at", _stopAt, "label", _stopLabel, "id", _stopId, "released", _stopReleased);
                if (_stopStuck) o["stuck"] = true;
                if (_stopClosed) o["closed"] = true;
                return o;
            }
        }

        /// <summary>Seconds since the last step ended (0 while one runs, -1 before any): the dashboards keep Stop at hand
        /// between Claude's steps for a short while.</summary>
        public static int SinceLastStep()
        {
            lock (Gate)
            {
                var work = Items.Where(x => x.State != "info" && x.State != "next").ToList();
                if (work.Count == 0) return -1;
                if (work.Any(x => x.State == "running")) return 0;
                var last = work.Max(x => x.At.AddSeconds(x.Seconds));
                return (int)Math.Max(0, (DateTime.Now - last).TotalSeconds);
            }
        }

        private static string Clip(string s, int n) { return s == null || s.Length <= n ? s : s.Substring(0, n - 1) + "…"; }

        /// <summary>The live part: the Vision Suite operation running now, if any.</summary>
        public static JsonObject Activity()
        {
            var t = Tasks.Current;
            if (t == null) return null;
            // the running row's own words ("Building Cap-EdgeAI in Vision Suite"), not the operation's generic name
            string label;
            lock (Gate) { var it = Items.LastOrDefault(x => x.LongTool == t.Tool && x.State == "running"); label = it == null ? null : it.Label; }
            return Json.Obj("tool", t.Tool, "label", label ?? Label(t.Tool), "step", t.Step, "seconds", (int)t.Seconds);
        }

        /// <summary>True while any row is still running (the dashboard then refreshes faster).</summary>
        public static bool Busy()
        {
            lock (Gate) return Items.Any(x => x.State == "running");
        }

        /// <summary>A plain description of a long Vision Suite operation.</summary>
        public static string Label(string tool)
        {
            if (tool == null) return null;
            if (tool.EndsWith(" ready")) return "Preparing the workspace";
            if (tool.EndsWith("start_vision_suite")) return "Starting Vision Suite";
            if (tool.EndsWith("start_emulator") || tool.EndsWith("switch_emulator")) return "Starting the emulator";
            if (tool.EndsWith(" connect")) return "Connecting the spreadsheet editor";
            if (tool.EndsWith("open_job")) return "Opening the job";
            if (tool.EndsWith("load_image")) return "Loading a test image";
            switch (tool)
            {
                case "import_to_vision_suite": return "Building the job in Vision Suite";
                case "vision_suite_run_images": return "Running the job on test images";
                case "document_job": return "Writing the job report";
                case "choose_path": return "Waiting for the folder picker";
            }
            return tool.Replace('_', ' ');
        }

        /// <summary>The application a tool call works on, for its row: the job's name and the plan step it belongs to.</summary>
        private sealed class App
        {
            public string Job, Stage, Folder;

            public static App Now(JsonObject args)
            {
                var app = new App();
                JsonObject plan = null;
                try { plan = Plans.Summary(); } catch (Exception) { }
                if (plan != null)
                {
                    app.Job = plan.Str("job");
                    // the stage by name only: the feed is open-ended, its rows are not counted against the plan
                    var title = plan.Str("node_title");
                    if (plan.Str("node") == "done") app.Stage = "Plan complete";
                    else if (!string.IsNullOrEmpty(title)) app.Stage = title;
                }
                try { var t = Plans.Target(); if (t != null) app.Folder = t.Folder; } catch (Exception) { }
                // the job the call names wins over the plan's (a build saved under another name)
                var named = args == null ? null : JobName(args.Str("save_as") ?? args.Str("spec_file") ?? args.Str("job_file") ?? args.Str("job") ?? args.Str("base_job"));
                if (named != null) app.Job = named;
                return app;
            }

            /// <summary>"Cap-EdgeAI" from ...\Cap-EdgeAI.jobx or ...\Cap-EdgeAI.design.json.</summary>
            public static string JobName(string path)
            {
                if (string.IsNullOrWhiteSpace(path)) return null;
                string n;
                try { n = Path.GetFileNameWithoutExtension(path.Trim()); } catch (ArgumentException) { return null; }
                if (n.EndsWith(".design", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 7);
                return n.Length == 0 ? null : n;
            }

            /// <summary>"the 18 training images", "the 36 held-back test images", "all 54 images" or "3 images".</summary>
            public string Images(JsonObject a)
            {
                var list = a.Arr("images") ?? JsonList(a.Str("images"));
                var one = list != null && list.Count == 1 ? Convert.ToString(list[0]) : a.Str("images");
                JobFolders.ImageSets sets = null;
                try { sets = JobFolders.Load(Folder); } catch (Exception) { }
                switch ((one ?? "").ToLowerInvariant())
                {
                    case "train": return sets == null ? "the training images" : "the " + sets.Train.Count + " training images";
                    case "test": return sets == null ? "the held-back test images" : "the " + sets.Test.Count + " held-back test images";
                    case "all": return sets == null ? "all the images" : "all " + (sets.Train.Count + sets.Test.Count) + " images";
                }
                if (list != null && list.Count > 1) return list.Count + " images";
                return one == null ? "the filmstrip images" : Short(one);
            }

            public string Of(string what) { return Job == null ? "the " + what : Job + (what == "job" ? "" : " " + what); }
        }

        /// <summary>What a tool call is doing for the application, in the user's words ("Building Cap-EdgeAI in Vision
        /// Suite", "Running Cap-EdgeAI on the 18 training images"), and the one thing it is about (an image, a query).</summary>
        private static void Describe(string tool, JsonObject a, App app, out string label, out string detail)
        {
            a = a ?? new JsonObject();
            detail = First(a, "image", "path", "file", "job_file", "job", "query", "function", "name", "model", "emulator_model", "project_folder", "image_folder", "design_file");
            switch (tool)
            {
                // a picture's row carries Claude's own title for it, when there is one
                case "view_image": label = Titled(a, "Looking at an image"); break;
                case "analyze_image": label = "Measuring " + (a.Str("mode") ?? "the image").Replace('_', ' '); break;
                case "contact_sheet": label = Titled(a, "Contact sheet of the images"); detail = First(a, "images", "set", "folder"); break;
                case "job_plan":
                    switch (a.Str("action") ?? "status")
                    {
                        case "start": label = "Choosing the application plan" + (app.Job == null ? "" : " for " + app.Job); break;
                        case "approve": label = "You approved this step"; break;
                        case "complete": label = "Step done"; break;
                        case "skip": label = "Step skipped"; break;
                        case "back": label = "Going back a step"; break;
                        default: label = "Checking where the plan stands"; break;
                    }
                    detail = First(a, "node");
                    if (detail != null) detail = detail.Replace('_', ' ');
                    break;
                case "job_memory":
                    var mem = a.Str("action") ?? "read";
                    label = mem == "remember" ? "Remembering for this project" : mem == "forget" ? "Forgetting a project note" : mem == "answer" ? "Noting your answer" : "Reading the project memory";
                    detail = null; break;
                case "image_sets":
                    switch (a.Str("action") ?? "show")
                    {
                        case "create": label = "Splitting the images into training and test sets"; break;
                        case "label": label = "Labelling the images"; break;
                        case "move": label = "Moving images between the training and test sets"; break;
                        case "filmstrip": label = "Loading " + app.Images(a) + " into the filmstrip"; break;
                        default: label = "Checking the training and test sets"; break;
                    }
                    detail = null; break;
                case "camera_reference": label = "Camera reference"; break;
                case "search_reference": label = "Searching the reference library"; break;
                case "read_reference": label = "Reading a reference card"; detail = First(a, "id", "card", "file", "path"); break;
                case "optics_calculator": label = "Working out lens and working distance"; break;
                case "lookup_function": case "read_help": case "search_help": case "list_functions": label = "In-Sight help"; break;
                case "search_jobs": label = "Searching earlier jobs"; break;
                case "read_job": label = "Reading " + (First(a, "path") ?? "the job"); detail = a.Str("range"); break;
                case "get_cells": label = "Reading cells of " + (First(a, "path") ?? "the job"); detail = First(a, "cells", "range"); break;
                case "validate_job": label = "Checking " + (First(a, "path") ?? "the job") + " for errors"; detail = null; break;
                case "compare_jobs": label = "Comparing jobs"; break;
                case "list_files": case "list_accounts": label = "Listing project files"; break;
                case "get_environment": label = "Checking the In-Sight software"; detail = null; break;
                case "preview_sheet": label = "Drawing the " + app.Of("sheet") + " preview"; detail = null; break;
                case "import_to_vision_suite":
                    var from = a.Str("start_from");
                    var cells = a.Arr("cells");
                    if (a.Bool("dry_run")) { label = "Checking the " + app.Of("design") + " (dry run)"; detail = null; }
                    else if (from == "open" && (cells == null || cells.Count == 0) && !a.Has("layout") && !a.Has("spec_file"))
                    { label = "Saving " + app.Of("job"); detail = null; }
                    else if (from == "open")
                    {
                        var unsaved = a.Has("save") && !a.Bool("save") ? " (not saved)" : "";
                        // one setting switched: say which and how ("Collect samples switched on"), never the cell name
                        var only = cells != null && cells.Count == 1 ? cells[0] as JsonObject : null;
                        var said = only == null ? null : SettingChange(only);
                        label = said != null ? said + unsaved : "Changing " + app.Of("job") + " in Vision Suite" + unsaved;
                        detail = null;
                    }
                    else { label = "Building " + app.Of("job") + " in Vision Suite"; detail = from == "blank" ? "from a blank job" : First(a, "base_job"); }
                    break;
                case "vision_suite_run_images":
                    var set = app.Images(a);
                    label = "Running " + app.Of("job") + (set.Contains("held-back") ? " once on " : " on ") + set; detail = null; break;
                case "vision_suite_snapshot": label = Titled(a, "Looking at Vision Suite"); detail = First(a, "image", "frame"); break;
                case "vision_suite_filmstrip": label = "Loading " + app.Images(a) + " into the filmstrip"; detail = First(a, "folder"); break;
                case "edge_ai_train":
                    label = a.Bool("dry_run") ? "Checking how the " + app.Of("classifier") + " will be trained (dry run)"
                          : a.Has("collect") && !a.Bool("collect") ? "Labelling the images the " + app.Of("classifier") + " collected"
                          : "Training the " + app.Of("classifier") + " on the labelled training images";
                    detail = First(a, "cell"); break;
                case "prepare_delivery":
                    label = a.Bool("dry_run") ? "Checking what goes before delivery (dry run)" : "Preparing " + app.Of("job") + " for delivery";
                    detail = First(a, "range"); break;
                case "vision_suite_status": label = a.Str("screenshot") != null && a.Str("screenshot") != "none" ? "Looking at Vision Suite" : "Checking Vision Suite"; detail = null; break;
                case "document_job": label = "Writing the " + app.Of("report") + (a.Bool("clean_up") ? " and clearing what the runs left" : ""); detail = null; break;
                case "open_path": label = "Opening on the PC"; break;
                case "choose_path": label = "Waiting for the folder picker"; detail = null; break;
                case "report_issue": label = "Logging a connector problem"; detail = null; break;
                case "workspace_setup":
                    var action = a.Str("action") ?? "";
                    var model = a.Str("emulator_model");
                    switch (action)
                    {
                        case "choose": label = "Saving the setup"; detail = First(a, "emulator_model", "project_folder", "job_file", "image_folder"); break;
                        case "start": label = "Setup confirmed"; break;
                        case "switch_emulator": label = "Switching the emulator" + (model == null ? "" : " to the " + model); detail = null; break;
                        case "start_emulator": label = "Starting the " + (model ?? "camera") + " emulator"; detail = null; break;
                        case "ready": label = "Preparing Vision Suite" + (app.Job == null ? "" : " for " + app.Job); detail = model; break;
                        case "open_job": label = "Opening " + (First(a, "job_file") ?? app.Of("job")) + " in Vision Suite"; detail = null; break;
                        default: label = Label("workspace_setup " + action); break;
                    }
                    break;
                default: label = char.ToUpper(tool[0]) + tool.Substring(1).Replace('_', ' '); break;
            }
        }

        private static string Titled(JsonObject a, string fallback)
        {
            var t = a.Str("title");
            return string.IsNullOrWhiteSpace(t) ? fallback : Clip(t.Trim().Replace('\n', ' '), 90);
        }

        /// <summary>The first argument that is set, made short: a file or folder name, a word, or "12 images".</summary>
        private static string First(JsonObject a, params string[] keys)
        {
            foreach (var k in keys)
            {
                var v = a[k];
                if (v == null) continue;
                var list = v as List<object>;
                if (list != null) { if (list.Count > 0) return list.Count == 1 ? Short(Convert.ToString(list[0])) : list.Count + " images"; continue; }
                var s = Convert.ToString(v);
                if (string.IsNullOrWhiteSpace(s)) continue;
                return Short(s);
            }
            return null;
        }

        private static string Short(string s)
        {
            s = s.Trim();
            if (s.IndexOfAny(new[] { '\\', '/' }) >= 0)
            {
                try { var n = Path.GetFileName(s.TrimEnd('\\', '/')); if (!string.IsNullOrEmpty(n)) s = n; } catch (ArgumentException) { }
            }
            return Clip(s.Replace('\n', ' '), 60);
        }
    }
}
