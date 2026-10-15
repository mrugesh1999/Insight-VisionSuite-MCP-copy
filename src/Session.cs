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
            /// <summary>running, done, failed, or info (a milestone outside any tool call).</summary>
            public string Tool, Label, Detail, State = "running", Note;
            public double Seconds;
            /// <summary>The background task that ends this row (Tasks.Run), instead of the tool call returning.</summary>
            public string LongTool;
            /// <summary>The picture the step returned to Claude (an image, a contact sheet, a Vision Suite screenshot):
            /// base64 and type, kept in memory for the newest rows only, so the dashboard can show it again.</summary>
            public string ImageData, ImageMime;

            public object ToJson(LongTask current)
            {
                var o = Json.Obj("id", Id, "at", At.ToString("HH:mm:ss"), "label", Label, "state", State);
                if (!string.IsNullOrEmpty(Detail)) o["detail"] = Detail;
                if (!string.IsNullOrEmpty(Note)) o["note"] = Note;
                if (ImageData != null) o["image"] = true;
                if (State == "running")
                {
                    o["seconds"] = (int)(DateTime.Now - At).TotalSeconds;
                    if (current != null && LongTool != null && current.Tool == LongTool && current.Step != "starting") o["step"] = current.Step;
                }
                else if (State != "info") o["seconds"] = Math.Round(Seconds, Seconds < 10 ? 1 : 0);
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
            while (Items.Count > 60) Items.RemoveAt(0);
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
                case "session_status": case "wait_for_task": case "browse_folders": case "image_preview": case "job_report_view": case "quick_start":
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
            Describe(tool, args, out label, out detail);
            lock (Gate)
            {
                var it = new Item { Id = ++_nextItem, Tool = tool, Label = label, Detail = detail };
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
                var line = msg.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";
                if (line.StartsWith("STOPPED:")) line = line.Substring(8).Trim();
                it.Note = Clip(line, 140);
            }
            else if (it.State == "running") it.State = "done";
        }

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

        private static string Clip(string s, int n) { return s == null || s.Length <= n ? s : s.Substring(0, n - 1) + "…"; }

        /// <summary>The live part: the Vision Suite operation running now, if any.</summary>
        public static JsonObject Activity()
        {
            var t = Tasks.Current;
            if (t == null) return null;
            return Json.Obj("tool", t.Tool, "label", Label(t.Tool), "step", t.Step, "seconds", (int)t.Seconds);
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

        /// <summary>What a tool call is doing, in the user's words, and the one thing it is about (an image, a query).</summary>
        private static void Describe(string tool, JsonObject a, out string label, out string detail)
        {
            a = a ?? new JsonObject();
            detail = First(a, "image", "path", "file", "job_file", "job", "query", "function", "name", "model", "emulator_model", "project_folder", "image_folder", "design_file");
            switch (tool)
            {
                case "view_image": label = "Looking at an image"; break;
                case "analyze_image": label = "Measuring " + (a.Str("mode") ?? "the image").Replace('_', ' '); break;
                case "contact_sheet": label = "Contact sheet of the images"; detail = First(a, "images", "set", "folder"); break;
                case "image_sets": label = "Training and test sets"; detail = a.Str("action"); break;
                case "camera_reference": label = "Camera reference"; break;
                case "search_reference": label = "Searching the reference library"; break;
                case "read_reference": label = "Reading a reference card"; detail = First(a, "id", "card", "file", "path"); break;
                case "optics_calculator": label = "Working out lens and working distance"; break;
                case "lookup_function": case "read_help": case "search_help": case "list_functions": label = "In-Sight help"; break;
                case "search_jobs": label = "Searching earlier jobs"; break;
                case "read_job": case "get_cells": label = "Reading the job"; break;
                case "validate_job": label = "Checking the job"; break;
                case "compare_jobs": label = "Comparing jobs"; break;
                case "list_files": case "list_accounts": label = "Listing project files"; break;
                case "get_environment": label = "Checking the In-Sight software"; detail = null; break;
                case "preview_sheet": label = "Drawing the sheet preview"; break;
                case "import_to_vision_suite":
                    label = a.Bool("dry_run") ? "Checking the design" : "Building the job in Vision Suite";
                    detail = First(a, "save_as", "design_file", "job_file"); break;
                case "vision_suite_run_images": label = "Running the job on images"; detail = First(a, "images", "image_folder"); break;
                case "vision_suite_snapshot": label = "Looking at Vision Suite"; break;
                case "vision_suite_filmstrip": label = "Loading the Record/Playback filmstrip"; detail = First(a, "images", "folder"); break;
                case "vision_suite_status": label = "Checking Vision Suite"; detail = null; break;
                case "document_job": label = "Writing the job report"; break;
                case "open_path": label = "Opening on the PC"; break;
                case "choose_path": label = "Waiting for the folder picker"; detail = null; break;
                case "report_issue": label = "Logging a connector problem"; detail = null; break;
                case "workspace_setup":
                    var action = a.Str("action") ?? "";
                    label = action == "choose" ? "Saving the setup" : action == "start" ? "Setup confirmed" : Label("workspace_setup " + action);
                    if (action == "choose") detail = First(a, "emulator_model", "project_folder", "job_file", "image_folder");
                    break;
                default: label = char.ToUpper(tool[0]) + tool.Substring(1).Replace('_', ' '); break;
            }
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
