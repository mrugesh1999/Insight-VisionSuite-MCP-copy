using System;
using System.Collections.Generic;
using System.Linq;

namespace IsvsMcp
{
    /// <summary>
    /// What has happened since the connector started, kept in memory so the in-chat panels stay in step with the
    /// conversation: the Quick Start panel polls it (session_status) and shows the setup recap and what Claude is
    /// doing now. Nothing here is saved; the remembered choices live in the config file.
    /// </summary>
    public static class Session
    {
        public sealed class Event
        {
            public DateTime At = DateTime.Now;
            public string Kind, Text;
            public object ToJson() { return Json.Obj("at", At.ToString("HH:mm:ss"), "kind", Kind, "text", Text); }
        }

        private static readonly object Gate = new object();
        private static readonly List<Event> Events = new List<Event>();
        private static int _rev = 1, _panel;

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
        /// <summary>The latest test run: job, counts and times, for the recap.</summary>
        public static JsonObject LastRun;

        public static void Touch() { lock (Gate) _rev++; }

        public static int NewPanel()
        {
            lock (Gate) { _rev++; return ++_panel; }
        }

        public static void Note(string kind, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            lock (Gate)
            {
                Events.Add(new Event { Kind = kind, Text = text });
                while (Events.Count > 40) Events.RemoveAt(0);
                _rev++;
            }
        }

        public static List<object> Recent(int n)
        {
            lock (Gate) return Events.Skip(Math.Max(0, Events.Count - n)).Select(e => e.ToJson()).ToList();
        }

        /// <summary>A plain description of a long Vision Suite operation, for the panel's activity line.</summary>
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

        /// <summary>Building or testing means the setup is done, whoever started it.</summary>
        public static void TaskStarted(string tool)
        {
            if (tool == "import_to_vision_suite" || tool == "vision_suite_run_images") Started = true;
            Note("task", Label(tool));
        }

        public static void TaskFinished(string tool, ToolResult r, double seconds)
        {
            var label = Label(tool);
            if (r != null && r.IsError)
            {
                var msg = r.Content.OfType<JsonObject>().Where(c => c.Str("type") == "text").Select(c => c.Str("text")).FirstOrDefault() ?? "";
                var line = msg.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";
                Note("error", label + " stopped: " + Clip(line, 160));
            }
            else Note("done", label + " finished (" + (int)seconds + " s)");
        }

        private static string Clip(string s, int n) { return s == null || s.Length <= n ? s : s.Substring(0, n - 1) + "…"; }

        /// <summary>The live part: the operation running now, if any.</summary>
        public static JsonObject Activity()
        {
            var t = Tasks.Current;
            if (t == null) return null;
            return Json.Obj("tool", t.Tool, "label", Label(t.Tool), "step", t.Step, "seconds", (int)t.Seconds);
        }
    }
}
