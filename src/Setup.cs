using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

namespace IsvsMcp
{
    /// <summary>
    /// Gets a PC ready to build jobs: checks the Cognex installation (Vision Suite, In-Sight 26.2 editor and
    /// emulator), starts Vision Suite, starts an emulator for a chosen camera model, connects the spreadsheet
    /// editor and opens the user's job — all through the same windows and buttons a user would use.
    /// </summary>
    public static class Setup
    {
        // ------------------------------------------------------------------ what is running

        public sealed class Emulator
        {
            public int Pid, ParentPid;
            public string Version, Model, Sensor, Root, Kind;
            public bool FromVisionSuite;
            public string Describe() { return Model + " (In-Sight " + Version + (Sensor != null ? ", " + Sensor + " sensor" : "") + ")"; }
        }

        /// <summary>In-Sight emulator processes (InSightSheets.exe) with their version, camera model and sensor size,
        /// read from their command lines. Emulators started by Vision Suite have its ProcHost as parent.</summary>
        public static List<Emulator> RunningEmulators()
        {
            var list = new List<Emulator>();
            var hosts = new HashSet<int>(Process.GetProcessesByName("Cognex.Explorer.ProcHost").Select(p => p.Id));
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT ProcessId, ParentProcessId, ExecutablePath, CommandLine FROM Win32_Process WHERE Name='InSightSheets.exe' OR Name='InSightSheets3D.exe'"))
                    foreach (ManagementObject mo in q.Get())
                    {
                        var cmd = mo["CommandLine"] as string ?? "";
                        var exe = mo["ExecutablePath"] as string ?? "";
                        var e = new Emulator { Pid = Convert.ToInt32(mo["ProcessId"]), ParentPid = Convert.ToInt32(mo["ParentProcessId"]) };
                        var m = Regex.Match(exe + " " + cmd, @"In-Sight (?:ViDi )?Emulator ([0-9][0-9.]*)", RegexOptions.IgnoreCase);
                        e.Version = m.Success ? m.Groups[1].Value : "?";
                        e.Model = Arg(cmd, "--cameraModel") ?? "?";
                        e.Sensor = Arg(cmd, "--sensorSize");
                        e.Root = Arg(cmd, "--controllerRoot");
                        e.Kind = exe.EndsWith("InSightSheets3D.exe", StringComparison.OrdinalIgnoreCase) ? "3D" : "2D";
                        e.FromVisionSuite = hosts.Contains(e.ParentPid);
                        list.Add(e);
                    }
            }
            catch (Exception ex) { Log.Write("Could not list emulator processes: " + ex.Message); }
            return list;
        }

        private static string Arg(string cmd, string name)
        {
            var m = Regex.Match(cmd, Regex.Escape(name) + "\\s+(?:\"([^\"]*)\"|(\\S+))");
            if (!m.Success) return null;
            return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        }

        public static bool VisionSuiteProcessRunning()
        {
            // (asked every second while a task runs: let go of the process objects)
            var ps = Process.GetProcessesByName("Cognex.Explorer");
            foreach (var p in ps) p.Dispose();
            return ps.Length > 0;
        }

        public static AutomationElement MainWindowOrNull()
        {
            try { return VisionSuiteUi.MainWindow(); } catch (ToolException) { return null; }
        }

        /// <summary>Same model name, ignoring "IS"/"In-Sight" prefixes, spaces, dashes and case.</summary>
        public static string ModelKey(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var k = Regex.Replace(s.ToUpperInvariant(), @"IN-?SIGHT|EMULATOR|[\s\-_()]", "");
            if (k.StartsWith("IS")) k = k.Substring(2);
            return k;
        }

        /// <summary>
        /// Spreadsheet jobs run on the In-Sight 2802, 3800, 3900, 6900 Controller, 8900 and L38. The other 2800
        /// models and Advantage cameras are EasyBuilder-only, so their emulators cannot host a spreadsheet job.
        /// </summary>
        public static bool RunsSpreadsheet(string model)
        {
            var k = ModelKey(model);
            return k.StartsWith("2802") || k.StartsWith("38") || k.StartsWith("39") || k.StartsWith("69") || k.StartsWith("89") || k.StartsWith("L38");
        }

        public const string SpreadsheetSeries = "2802, 3800, 3900, 6900 Controller, 8900 or L38";

        /// <summary>The USB licence key (WIBU CodeMeter) that the PC emulator needs to run Edge AI tools, or null.
        /// Without it EdgeAIClassify, EdgeAISegment, EdgeAIAnomalyDetect and EdgeAIRead cells show errors in the emulator.</summary>
        public static string EdgeAiKey()
        {
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT Name, DeviceID FROM Win32_PnPEntity WHERE DeviceID LIKE 'USB\\\\VID_064F%'"))
                    foreach (ManagementObject mo in q.Get())
                        return "CodeMeter USB key" + (Process.GetProcessesByName("CodeMeter").Length > 0 ? ", CodeMeter running" : ", CodeMeter service NOT running");
            }
            catch (Exception ex) { Log.Write("Could not look for the licence key: " + ex.Message); }
            return null;
        }

        public static bool VersionMatches(string version, string wanted)
        {
            if (string.IsNullOrEmpty(version) || string.IsNullOrEmpty(wanted)) return false;
            var a = version.Split('.'); var b = wanted.Split('.');
            return a.Length >= 2 && b.Length >= 2 && a[0] == b[0] && a[1] == b[1];
        }

        // ------------------------------------------------------------------ camera models

        private static List<string> _models;

        /// <summary>Camera models the installed emulator can emulate, read from its own plug-in (the CameraModel
        /// constants of Cognex.InSight.Liger.Emulator.dll), so the list always matches the installed version.</summary>
        public static List<string> EmulatorModels(CognexInstall install, string version)
        {
            if (_models != null) return _models;
            var models = new List<string>();
            var emu = install.Emulators.FirstOrDefault(e => VersionMatches(e.Version, version)) ?? install.Emulators.FirstOrDefault();
            if (emu != null)
            {
                var dll = Path.Combine(emu.Path, "Cognex.InSight.Liger.Emulator.dll");
                try
                {
                    if (File.Exists(dll))
                    {
                        var asm = System.Reflection.Assembly.ReflectionOnlyLoadFrom(dll);
                        var t = asm.GetType("Cognex.Platform.CameraModel", false);
                        if (t != null)
                            foreach (var f in t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                                if (f.IsLiteral && f.FieldType == typeof(string)) models.Add((string)f.GetRawConstantValue());
                    }
                }
                catch (Exception ex) { Log.Write("Could not read emulator camera models: " + ex.Message); }
            }
            if (models.Count == 0)
                models.AddRange(new[] { "IS2800M", "IS2801M", "IS2802M", "IS2801C", "IS2802C", "IS3801M", "IS3803M", "IS3805M", "IS3808M", "IS3812M", "IS3816M",
                                        "IS3801C", "IS3803C", "IS3805C", "IS3808C", "IS3812C", "IS3816C", "IS3901M", "IS3905M", "IS3916M", "IS3925M",
                                        "IS3901C", "IS3905C", "IS3916C", "IS3925C", "IS8900M", "IS8902M", "IS8905M", "IS8912M", "IS8900C", "IS8902C", "IS8905C", "IS8912C" });
            _models = models.Distinct().Where(RunsSpreadsheet).ToList();
            return _models;
        }

        /// <summary>The camera model Vision Suite last used for its emulator (Shell\AutoStartingEmulator.json), if any.</summary>
        public static string LastUsedModel()
        {
            try
            {
                var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cognex", "In-Sight Vision Suite", "Shell", "AutoStartingEmulator.json");
                if (!File.Exists(p)) return null;
                var o = Json.Parse(File.ReadAllText(p)) as JsonObject;
                return o == null ? null : o.Str("AutoStartConfig");
            }
            catch (Exception) { return null; }
        }

        // ------------------------------------------------------------------ images

        public sealed class ImageSet
        {
            public string Folder;
            public List<string> Files = new List<string>();
            public int Width, Height;
        }

        /// <summary>
        /// Every image in a folder and its sub-folders (a few levels deep, the connector's own Claude-* folders skipped),
        /// in path order: a project's images are all the images in its folder, wherever the customer sorted them
        /// (good/bad, per day, per camera).
        /// </summary>
        public static List<string> ImageFiles(string folder)
        {
            var list = new List<string>();
            int seen = 0;
            Action<string, int> walk = null;
            walk = (dir, depth) =>
            {
                string[] files;
                try { files = Directory.GetFiles(dir); } catch (Exception) { return; }
                foreach (var f in files) { if (++seen > 30000) return; if (ImageTools.IsImage(f)) list.Add(f); }
                if (depth >= 4) return;
                string[] subs;
                try { subs = Directory.GetDirectories(dir); } catch (Exception) { return; }
                foreach (var d in subs.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    if (!SkipFolders.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)) walk(d, depth + 1);
            };
            if (Directory.Exists(folder)) walk(folder, 0);
            return list.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static ImageSet Images(string path)
        {
            var s = new ImageSet();
            if (File.Exists(path)) { s.Folder = Path.GetDirectoryName(path); s.Files.Add(path); }
            else if (Directory.Exists(path))
            {
                s.Folder = path;
                s.Files = ImageFiles(path);
            }
            if (s.Files.Count > 0)
            {
                try
                {
                    using (var fs = new FileStream(s.Files[0], FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var img = Image.FromStream(fs, false, false)) { s.Width = img.Width; s.Height = img.Height; }
                }
                catch (Exception) { }
            }
            return s;
        }

        // ------------------------------------------------------------------ a project folder

        public sealed class Project
        {
            public string Folder;
            public List<string> Jobs = new List<string>();                                       // newest first
            public List<KeyValuePair<string, int>> ImageFolders = new List<KeyValuePair<string, int>>();  // most images first
        }

        static readonly string[] SkipFolders = { "Claude-Runs", "Claude-Backups", "Claude-Docs", "Claude-Designs", "Claude-Generated", ".git" };

        /// <summary>Finds the jobs (.jobx) and the folders holding images inside a project folder (a few levels deep,
        /// skipping the connector's own Claude-* folders).</summary>
        public static Project ScanProject(string folder)
        {
            var p = new Project { Folder = folder };
            var jobs = new List<string>();
            var imgs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int seen = 0;
            Action<string, int> walk = null;
            walk = (dir, depth) =>
            {
                string[] files;
                try { files = Directory.GetFiles(dir); } catch (Exception) { return; }
                foreach (var f in files)
                {
                    if (++seen > 30000) return;
                    if (f.EndsWith(".jobx", StringComparison.OrdinalIgnoreCase)) jobs.Add(f);
                    else if (ImageTools.IsImage(f)) imgs[dir] = (imgs.ContainsKey(dir) ? imgs[dir] : 0) + 1;
                }
                if (depth >= 4) return;
                string[] subs;
                try { subs = Directory.GetDirectories(dir); } catch (Exception) { return; }
                foreach (var d in subs)
                    if (!SkipFolders.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)) walk(d, depth + 1);
            };
            if (Directory.Exists(folder)) walk(folder, 0);
            p.Jobs = jobs.OrderByDescending(f => { try { return File.GetLastWriteTimeUtc(f); } catch (Exception) { return DateTime.MinValue; } }).Take(25).ToList();
            p.ImageFolders = imgs.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key.Length).Take(25).ToList();
            return p;
        }

        /// <summary>True when <paramref name="path"/> lies inside <paramref name="folder"/>. Never throws: a value that is
        /// not a path (a placeholder, illegal characters, too long) is simply not inside.</summary>
        public static bool IsInside(string path, string folder)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(folder)) return false;
            try
            {
                var f = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
                return Path.GetFullPath(path).StartsWith(f, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                if (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException || ex is System.Security.SecurityException) return false;
                throw;
            }
        }

        // ------------------------------------------------------------------ starting things

        /// <summary>Starts In-Sight Vision Suite (if it is not running) and waits for its main window.</summary>
        public static string StartVisionSuite(CognexInstall install, Action<string> say)
        {
            if (MainWindowOrNull() != null) return "Vision Suite was already running.";
            if (install.VisionSuiteExe == null) throw new ToolException("In-Sight Vision Suite is not installed on this PC. Install it (with the In-Sight 26.2 editor and emulator) from cognex.com, then try again.");
            var sw = Stopwatch.StartNew();
            if (!VisionSuiteProcessRunning())
            {
                say("Starting In-Sight Vision Suite");
                Process.Start(new ProcessStartInfo(install.VisionSuiteExe) { WorkingDirectory = Path.GetDirectoryName(install.VisionSuiteExe), UseShellExecute = true });
            }
            else say("Vision Suite is starting. Waiting for its window.");
            AutomationElement main = null;
            while (sw.ElapsedMilliseconds < 180000 && (main = MainWindowOrNull()) == null) Thread.Sleep(1000);
            if (main == null) throw new ToolException("Vision Suite did not show its main window within 3 minutes. Check for a message on screen (license, update) and try again.");
            // give the home page a moment to list devices
            VisionSuiteImport.WaitFor(15000, () => HeaderTab(main, "HomeViewModel") != null);
            Thread.Sleep(2000);
            return "Started Vision Suite (" + (sw.ElapsedMilliseconds / 1000) + " s).";
        }

        private static AutomationElement HeaderTab(AutomationElement main, string viewModel)
        {
            var strip = main.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "PART_HeaderTab"));
            if (strip == null) return null;
            foreach (AutomationElement t in strip.FindAll(TreeScope.Children, Condition.TrueCondition))
                if ((t.Current.Name ?? "").EndsWith(viewModel, StringComparison.Ordinal)) return t;
            return null;
        }

        private static List<AutomationElement> DocumentTabs(AutomationElement main)
        {
            var strip = main.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "PART_HeaderTab"));
            if (strip == null) return new List<AutomationElement>();
            return strip.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.NameProperty, "Cognex.Explorer.ViewModels.DocumentViewModel")).Cast<AutomationElement>().ToList();
        }

        private static void SelectTab(AutomationElement tab)
        {
            object p;
            if (tab != null && tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) ((SelectionItemPattern)p).Select();
            Thread.Sleep(600);
        }

        private static AutomationElement SelectedTab(AutomationElement main)
        {
            var strip = main.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "PART_HeaderTab"));
            if (strip == null) return null;
            foreach (AutomationElement t in strip.FindAll(TreeScope.Children, Condition.TrueCondition))
            {
                object p;
                if (t.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p) && ((SelectionItemPattern)p).Current.IsSelected) return t;
            }
            return null;
        }

        private static AutomationElement HomeView(AutomationElement main)
        {
            SelectTab(HeaderTab(main, "HomeViewModel"));
            AutomationElement hv = null;
            VisionSuiteImport.WaitFor(10000, () => (hv = main.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "HomeViewUserControl"))) != null);
            if (hv == null) throw new ToolException("Vision Suite's Home page did not appear.");
            return hv;
        }

        private static AutomationElement Child(AutomationElement parent, string id, int timeoutMs = 8000, TreeScope scope = TreeScope.Children)
        {
            AutomationElement e = null;
            VisionSuiteImport.WaitFor(timeoutMs, () => (e = parent.FindFirst(scope, new PropertyCondition(AutomationElement.AutomationIdProperty, id))) != null);
            return e;
        }

        private static void Click(AutomationElement e, string what)
        {
            if (e == null) throw new ToolException("Vision Suite control not found: " + what + ".");
            object p;
            if (!e.TryGetCurrentPattern(InvokePattern.Pattern, out p)) throw new ToolException("Vision Suite control cannot be clicked: " + what + ".");
            ((InvokePattern)p).Invoke();
        }

        /// <summary>Text of a combo box item (WPF items are often named after their view-model type; the visible
        /// text is in a child TextBlock).</summary>
        private static string ItemText(AutomationElement item)
        {
            var texts = item.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))
                .Cast<AutomationElement>().Select(t => t.Current.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
            if (texts.Count > 0) return string.Join(" ", texts.ToArray());
            return item.Current.Name ?? "";
        }

        /// <summary>Opens a combo box, picks the first item whose text matches, closes it. Returns the picked text, or
        /// null (and the available texts in <paramref name="options"/>).</summary>
        private static string PickComboItem(AutomationElement combo, Func<string, bool> match, out List<string> options)
        {
            options = new List<string>();
            if (combo == null) return null;
            object ecp;
            if (!combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out ecp)) return null;
            var ec = (ExpandCollapsePattern)ecp;
            ec.Expand();
            Thread.Sleep(500);
            string picked = null;
            try
            {
                foreach (AutomationElement it in combo.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)))
                {
                    var text = ItemText(it);
                    options.Add(text);
                    if (picked != null || !match(text)) continue;
                    object sp;
                    if (it.TryGetCurrentPattern(SelectionItemPattern.Pattern, out sp)) { ((SelectionItemPattern)sp).Select(); picked = text; }
                }
            }
            finally { try { ec.Collapse(); } catch (Exception) { } }
            Thread.Sleep(400);
            return picked;
        }

        private static AutomationElement OpenEmulatorWindow(AutomationElement main, Action<string> say)
        {
            var existing = main.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "EmulatorSettings_Window"));
            if (existing != null) return existing;
            var hv = HomeView(main);
            VisionSuiteUi.BringToFront(main);
            Click(Child(hv, "SettingsMenu"), "Home > Settings (gear) button");
            AutomationElement item = null;
            VisionSuiteImport.WaitFor(6000, () =>
            {
                foreach (AutomationElement pop in main.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "Popup")))
                {
                    item = pop.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "EmulatorMenuItem"));
                    if (item != null) return true;
                }
                return false;
            });
            Click(item, "Settings > Emulator menu item");
            say("Opened Vision Suite's Emulator window");
            var win = Child(main, "EmulatorSettings_Window", 15000);
            if (win == null) throw new ToolException("Vision Suite's Emulator Configuration window did not open.");
            return win;
        }

        private static void CloseWindow(AutomationElement win)
        {
            try
            {
                var close = win.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "CloseButton"));
                if (close != null) { Click(close, "Close"); return; }
                object p;
                if (win.TryGetCurrentPattern(WindowPattern.Pattern, out p)) ((WindowPattern)p).Close();
            }
            catch (ElementNotAvailableException) { }
        }

        /// <summary>
        /// Starts an In-Sight emulator from Vision Suite's own Emulator window (Home > gear > Emulator): picks the
        /// emulator version (26.2 by default), the camera series and model, presses Start and waits for it to run.
        /// Refuses to replace an emulator that is already running (that would close an open job).
        /// </summary>
        public static string StartEmulator(CognexInstall install, string version, string model, Action<string> say)
        {
            if (string.IsNullOrEmpty(model)) throw new ToolException("Choose the camera model to emulate (e.g. IS3812M).");
            if (!RunsSpreadsheet(model))
                throw new ToolException(model + " cannot run spreadsheet jobs (only the IS2802 of the 2800 series has the spreadsheet; Advantage is EasyBuilder-only). Choose a " + SpreadsheetSeries + " model, e.g. IS3812M.");
            if (!install.Emulators.Any(e => VersionMatches(e.Version, version)))
                throw new ToolException("The In-Sight " + version + " emulator is not installed (installed: " + string.Join(", ", install.Emulators.Select(e => e.Version).ToArray()) +
                                        "). Install In-Sight " + version + " for Vision Suite from cognex.com.");
            var running = RunningEmulators().Where(e => e.FromVisionSuite).ToList();
            var same = running.FirstOrDefault(e => ModelKey(e.Model) == ModelKey(model) && VersionMatches(e.Version, version));
            if (same != null) return "The emulator was already running: " + same.Describe() + ".";
            if (running.Count > 0)
                throw new ToolException("Vision Suite is already running an emulator: " + running[0].Describe() + ". To switch to " + model + " " + version +
                                        ", save your job, then in Vision Suite open Home > gear (Settings) > Emulator > Stop, and run this again.");

            var main = VisionSuiteUi.MainWindow();
            var before = SelectedTab(main);
            var win = OpenEmulatorWindow(main, say);
            try
            {
                Func<List<AutomationElement>> combos = () => win.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox)).Cast<AutomationElement>().ToList();
                List<string> opts;
                // 1. version (the Series box only appears once an In-Sight version is chosen)
                var versionBox = combos().FirstOrDefault(c => c.Current.AutomationId == "EmulatorSelectorCombobox");
                var majorMinor = string.Join(".", version.Split('.').Take(2).ToArray());
                var v = PickComboItem(versionBox, t => t.Contains("ver: " + majorMinor) && t.IndexOf("ViDi", StringComparison.OrdinalIgnoreCase) < 0, out opts);
                if (v == null) throw new ToolException("Emulator version " + version + " is not offered by Vision Suite (offered: " + string.Join(" | ", opts.ToArray()) + ").");
                say("Emulator version: " + v);
                Thread.Sleep(800);
                // 2. series: In-Sight 2800 / 3800 / 3900 / 6900 Controller / 8900 / L38 / Advantage
                var key = ModelKey(model);
                var digits = Regex.Match(key, @"\d{2}").Value;
                var seriesKey = key.StartsWith("L") ? "L38" : key.StartsWith("ADV") ? "ADV" : digits.Length == 2 ? digits + "00" : key;
                var seriesBox = combos().FirstOrDefault(c => string.IsNullOrEmpty(c.Current.AutomationId));
                if (seriesBox != null)
                {
                    var s = PickComboItem(seriesBox, t => ModelKey(t).Contains(seriesKey), out opts);
                    if (s == null) throw new ToolException("No camera series for " + model + " (offered: " + string.Join(" | ", opts.ToArray()) + ").");
                    say("Series: " + s);
                    Thread.Sleep(800);
                }
                // 3. model
                var modelBox = combos().FirstOrDefault(c => c.Current.AutomationId == "SelectEmulator_ComboBox");
                var tail = Regex.Match(key, @"\d.*$").Value;
                var mPicked = PickComboItem(modelBox, t => ModelKey(t) == key, out opts) ??
                              (tail.Length >= 3 ? PickComboItem(modelBox, t => ModelKey(t).EndsWith(tail), out opts) : null);
                if (mPicked == null) throw new ToolException("Camera model " + model + " is not offered for In-Sight " + version + " (offered: " + string.Join(" | ", opts.ToArray()) + ").");
                say("Camera model: " + mPicked);
                // greyed out while an emulator still runs, or without an offline programming key (its tooltip says which)
                AutomationElement start = null;
                if (!VisionSuiteImport.WaitFor(10000, () => (start = Child(win, "StartStop_Button", 1000, TreeScope.Descendants)) != null && start.Current.IsEnabled))
                {
                    string why = null;
                    try { why = start == null ? null : start.Current.HelpText; } catch (ElementNotAvailableException) { }
                    throw new ToolException("The emulator Start button " + (start == null ? "is not there" : "is greyed out") + " in Vision Suite's Emulator window" +
                                            (string.IsNullOrEmpty(why) ? "." : " (Vision Suite: \"" + why + "\")."));
                }
                Click(start, "Start");
                say("Starting the " + model + " emulator (" + version + ")");
                var sw = Stopwatch.StartNew();
                Emulator up = null;
                while (sw.ElapsedMilliseconds < 150000)
                {
                    Thread.Sleep(1500);
                    up = RunningEmulators().FirstOrDefault(e => ModelKey(e.Model) == key);
                    if (up != null) break;
                    var msg = VisionSuiteUi.Dialogs().FirstOrDefault(d => { try { return d.Current.AutomationId != "EmulatorSettings_Window"; } catch (ElementNotAvailableException) { return false; } });
                    if (msg != null)
                    {
                        string text;
                        try { text = msg.Current.Name + ": " + VisionSuiteUi.DialogText(msg); } catch (ElementNotAvailableException) { continue; }
                        throw new ToolException("Vision Suite showed a message while starting the emulator: " + text);
                    }
                }
                if (up == null) throw new ToolException("The emulator did not start within 2.5 minutes.");
                // let it register on the network so the Home page lists it
                Thread.Sleep(4000);
                return "Started the emulator: " + up.Describe() + " in " + (sw.ElapsedMilliseconds / 1000) + " s.";
            }
            finally
            {
                CloseWindow(win);
                if (before != null) { try { SelectTab(before); } catch (ElementNotAvailableException) { } }
            }
        }

        /// <summary>
        /// The running emulator's Stop in Vision Suite's Emulator window: the button beside "Currently Running Emulator"
        /// (no AutomationId; its command is enabled whenever an emulator runs, whatever is connected to it).
        /// StartStop_Button is the Start button of the configuration group under it, greyed out while any emulator runs.
        /// </summary>
        private static AutomationElement StopButton(AutomationElement win)
        {
            foreach (AutomationElement b in win.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))
            {
                var c = b.Current;
                if (c.AutomationId != "StartStop_Button" && string.Equals((c.Name ?? "").Trim(), "Stop", StringComparison.OrdinalIgnoreCase)) return b;
            }
            return null;
        }

        /// <summary>
        /// Stops the emulator Vision Suite is running (Home > gear > Emulator > Stop) and waits for its process to
        /// end. The caller backs up and closes the job connected to it first (CloseEmulatorJobTab).
        /// </summary>
        public static string StopEmulator(Action<string> say)
        {
            var running = RunningEmulators().Where(e => e.FromVisionSuite).ToList();
            if (running.Count == 0) return "No emulator was running.";
            var main = VisionSuiteUi.MainWindow();
            var before = SelectedTab(main);
            var win = OpenEmulatorWindow(main, say);
            try
            {
                AutomationElement button = null;
                if (!VisionSuiteImport.WaitFor(10000, () => (button = StopButton(win)) != null && button.Current.IsEnabled))
                    throw new ToolException("Vision Suite's Emulator window " + (button == null ? "shows no Stop button" : "has Stop greyed out") + " for the running " +
                                            running[0].Describe() + " emulator. Stop it in Vision Suite (Home > gear > Emulator > Stop), then run workspace_setup " +
                                            "action='switch_emulator' again. If Stop stays greyed out, close Vision Suite and run workspace_setup action='ready'.");
                var dialogsBefore = VisionSuiteUi.Dialogs().Select(d => d.Current.NativeWindowHandle).ToList();
                Click(button, "Stop");
                say("Stopping the " + running[0].Model + " emulator");
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 90000)
                {
                    Thread.Sleep(1000);
                    if (!RunningEmulators().Any(e => e.FromVisionSuite)) break;
                    var msg = VisionSuiteUi.Dialogs().FirstOrDefault(d =>
                    {
                        try { return d.Current.AutomationId != "EmulatorSettings_Window" && !dialogsBefore.Contains(d.Current.NativeWindowHandle); }
                        catch (ElementNotAvailableException) { return false; }
                    });
                    if (msg != null)
                    {
                        string text;
                        try { text = msg.Current.Name + ": " + VisionSuiteUi.DialogText(msg); } catch (ElementNotAvailableException) { continue; }
                        throw new ToolException("Vision Suite asked something while stopping the emulator: " + text + " - answer it in Vision Suite, then try again.");
                    }
                }
                if (RunningEmulators().Any(e => e.FromVisionSuite)) throw new ToolException("The emulator did not stop within 90 s.");
                Thread.Sleep(2000);
                return "Stopped the " + running[0].Describe() + " emulator (" + (sw.ElapsedMilliseconds / 1000) + " s).";
            }
            finally
            {
                CloseWindow(win);
                if (before != null) { try { SelectTab(before); } catch (ElementNotAvailableException) { } }
            }
        }

        private static string TabCaption(AutomationElement tab)
        {
            try
            {
                var caption = tab.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "Caption"));
                return caption == null ? "" : caption.Current.Name ?? "";
            }
            catch (ElementNotAvailableException) { return ""; }
        }

        /// <summary>
        /// Closes the job tab connected to the emulator on this PC (the x on the tab), once the caller has checked and
        /// backed up that job (<paramref name="checkedTitle"/>, its tab's caption now): the spreadsheet then connects to
        /// the next emulator instead of keeping a tab of the stopped one. Vision Suite asking whether to save the job is
        /// answered No; any other question, or another job tab on the emulator, stops here. A tab connected to a camera
        /// stays. Returns what happened, or null when no job tab is open on the emulator.
        /// </summary>
        public static string CloseEmulatorJobTab(string checkedTitle, Action<string> say)
        {
            return CloseJobTab(VisionSuiteImport.OnEmulator, checkedTitle, "the emulator", true, say);
        }

        /// <summary>
        /// Closes a job tab connected to a camera, for a switch to the emulator (the 'device' check's advice): the job stays
        /// on the camera. No backup is made, so a question about saving it stays the user's: it is left open and named. Null
        /// when no job tab is open on a camera.
        /// </summary>
        public static string CloseCameraJobTab(Action<string> say)
        {
            var main = VisionSuiteUi.MainWindow();
            var title = DocumentTabs(main).Select(TabCaption).FirstOrDefault(t => !VisionSuiteImport.OnEmulator(t));
            return title == null ? null : CloseJobTab(t => !VisionSuiteImport.OnEmulator(t), title, "a camera", false, say);
        }

        private static string CloseJobTab(Func<string, bool> mine, string checkedTitle, string where, bool answerNo, Action<string> say)
        {
            var main = VisionSuiteUi.MainWindow();
            Func<List<AutomationElement>> onEmulator = () => DocumentTabs(main).Where(t => mine(TabCaption(t))).ToList();
            var tabs = onEmulator();
            if (tabs.Count == 0) return null;
            var names = tabs.Select(TabCaption).ToList();
            if (tabs.Count > 1 || names[0] != checkedTitle)
                throw new ToolException("Vision Suite has " + (tabs.Count > 1 ? tabs.Count + " job tabs" : "a job tab") + " open on " + where + " (" + string.Join(", ", names.ToArray()) +
                                        ") besides the job just checked. Save and close the ones you need in Vision Suite, then run workspace_setup action='switch_emulator' again.");
            var close = tabs[0].FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            var before = VisionSuiteUi.Dialogs().Select(d => d.Current.NativeWindowHandle).ToList();
            Click(close, "the x on the job tab " + names[0]);
            var kept = answerNo ? "its work is in its file or a backup" : "the job stays on the camera";
            say("Closing the job tab " + names[0] + " (" + kept + ")");
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 30000)
            {
                Thread.Sleep(500);
                if (onEmulator().Count == 0) return "Closed the job tab " + names[0] + " (" + kept + ").";
                foreach (var d in VisionSuiteUi.Dialogs())
                {
                    try
                    {
                        int h = d.Current.NativeWindowHandle;
                        if (before.Contains(h)) continue;
                        if (VisionSuiteUi.FindButton(d, "OK", "Cancel", "Yes", "No", "Close") == null) continue;   // progress
                        var text = VisionSuiteUi.DialogText(d);
                        if (answerNo && text.IndexOf("save", StringComparison.OrdinalIgnoreCase) >= 0 && VisionSuiteUi.PressButton(d, "No"))
                        {
                            before.Add(h);
                            say("Vision Suite: \"" + text.Trim() + "\" -> No (the job's work is in its file or a backup)");
                            continue;
                        }
                        throw new ToolException("Vision Suite asked something while closing the job tab " + names[0] + ": " + (d.Current.Name + ": " + text).Trim() +
                                                " - answer it in Vision Suite, then run workspace_setup action='switch_emulator' again.");
                    }
                    catch (ElementNotAvailableException) { }
                }
            }
            throw new ToolException("The job tab " + names[0] + " did not close within 30 s. Close it in Vision Suite (" + kept + "), then run " +
                                    "workspace_setup action='switch_emulator' again.");
        }

        /// <summary>The device the spreadsheet editor is connected to ("job@device" tab), or null.</summary>
        public static string ConnectedJob(AutomationElement main)
        {
            try { return VisionSuiteImport.CurrentJobTitle(main); } catch (Exception) { return null; }
        }

        /// <summary>
        /// Connects Vision Suite's spreadsheet editor to the running emulator (Home > device "(This PC)" >
        /// Spreadsheet Connect), unless a spreadsheet is already open. Returns what happened and the device's firmware.
        /// </summary>
        public static string ConnectSpreadsheet(Action<string> say, out string firmware)
        {
            return ConnectSpreadsheet(say, out firmware, null);
        }

        /// <summary>A device of Vision Suite's Home page list matches what the user named: its name, IP address or a part of
        /// either, on letters and digits only (case, spaces, dashes and dots ignored).</summary>
        public static bool DeviceMatches(string itemText, string wanted)
        {
            if (string.IsNullOrWhiteSpace(itemText) || string.IsNullOrWhiteSpace(wanted)) return false;
            Func<string, string> squash = x => new string(x.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            if (squash(wanted).Length == 0) return false;
            return squash(itemText).Contains(squash(wanted));
        }

        /// <summary>The one device of a list the user named; null with why when none or several match.</summary>
        public static string PickDevice(IList<string> items, string wanted, out string why)
        {
            why = null;
            var hits = items.Where(i => DeviceMatches(i, wanted)).Distinct().ToList();
            if (hits.Count == 1) return hits[0];
            var exact = hits.Where(h => string.Equals(h.Trim(), wanted.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (exact.Count == 1) return exact[0];
            why = hits.Count == 0 ? "no device named '" + wanted + "' is listed (" + (items.Count == 0 ? "the list is empty" : "listed: " + string.Join(", ", items.Take(8).ToArray())) + ")"
                                  : "'" + wanted + "' fits " + hits.Count + " devices (" + string.Join(", ", hits.Take(6).ToArray()) + "): name it fully or give its IP address";
            return null;
        }

        /// <summary>
        /// Connects Vision Suite's spreadsheet editor to <paramref name="device"/> (a camera's name or IP address as the Home
        /// page lists it), or to the running emulator when it is null. A job tab already open on another device is left
        /// alone: the user closes it first (the job stays where it is).
        /// </summary>
        public static string ConnectSpreadsheet(Action<string> say, out string firmware, string device)
        {
            firmware = null;
            var main = VisionSuiteUi.MainWindow();
            VisionSuiteUi.ShowEditorTab(main);
            var docs = DocumentTabs(main);
            if (docs.Count > 0 && VisionSuiteUi.Locate(main, "Root", required: false) != null)
            {
                SelectTab(docs[0]);
                var job = ConnectedJob(main) ?? "";
                if (device != null && !DeviceMatches(job.Substring(job.IndexOf('@') + 1), device))
                    throw new ToolException("The spreadsheet editor is connected to " + job + ". Close that job tab in Vision Suite (the job stays where it is), then connect to " + device + " again.");
                if (device == null && job.Contains("@") && !VisionSuiteImport.OnEmulator(job))
                    return "The spreadsheet editor is connected to the camera: " + job + ". For the emulator, close that job tab in Vision Suite, then connect again.";
                return "The spreadsheet editor was already open: " + job + ".";
            }
            var hv = HomeView(main);
            VisionSuiteUi.BringToFront(main);
            var sw = Stopwatch.StartNew();
            bool refreshed = false;
            say(device == null ? "Waiting for the emulator to appear in Vision Suite's device list" : "Looking for " + device + " in Vision Suite's device list");
            AutomationElement found = null;
            string pickWhy = null;
            while (sw.ElapsedMilliseconds < (device == null ? 90000 : 45000))
            {
                try
                {
                    hv = main.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "HomeViewUserControl")) ?? HomeView(main);
                    var list = hv.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "ExplorerMain_DeviceList"));
                    var items = new List<AutomationElement>();
                    if (list != null)
                        foreach (AutomationElement g in list.FindAll(TreeScope.Children, Condition.TrueCondition))
                        {
                            bool emulators = (g.Current.Name ?? "").IndexOf("Emulator", StringComparison.OrdinalIgnoreCase) >= 0;
                            if (device == null && !emulators) continue;
                            foreach (AutomationElement it in g.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)))
                            {
                                if (device == null) { if (found == null || ItemText(it).IndexOf("This PC", StringComparison.OrdinalIgnoreCase) >= 0) found = it; }
                                else items.Add(it);
                            }
                        }
                    if (device != null && items.Count > 0)
                    {
                        var texts = items.Select(ItemText).ToList();
                        var pick = PickDevice(texts, device, out pickWhy);
                        if (pick != null) found = items[texts.IndexOf(pick)];
                    }
                }
                catch (ElementNotAvailableException) { found = null; }
                if (found != null) break;
                if (!refreshed && sw.ElapsedMilliseconds > 15000)
                {
                    var r = hv == null ? null : hv.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "RefreshMenu"));
                    if (r != null) { Click(r, "Refresh"); refreshed = true; say("Refreshing Vision Suite's device list"); }
                }
                Thread.Sleep(1500);
            }
            if (found == null)
                throw new ToolException(device == null ? "No emulator is listed on Vision Suite's Home page. Start the emulator first."
                                                       : "Vision Suite's Home page: " + (pickWhy ?? "no device named '" + device + "' is listed") + ". Check that the camera is on the network and Vision Suite lists it (Refresh).");
            var name = ItemText(found);
            object sp;
            if (found.TryGetCurrentPattern(SelectionItemPattern.Pattern, out sp)) ((SelectionItemPattern)sp).Select();
            AutomationElement info = null;
            VisionSuiteImport.WaitFor(8000, () => (info = hv.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "TargetConfigurationView"))) != null);
            if (info != null)
            {
                var fw = info.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>()
                    .Select(t => t.Current.Name ?? "").FirstOrDefault(t => t.StartsWith("Firmware Version", StringComparison.OrdinalIgnoreCase));
                if (fw != null) firmware = fw.Substring(fw.IndexOf(':') + 1).Trim();
            }
            var connect = Child(info ?? hv, "ConnectSpreadsheet", 8000, TreeScope.Descendants);
            Click(connect, "Spreadsheet Connect");
            say("Connecting the spreadsheet editor to " + name);
            var before = VisionSuiteUi.Dialogs().Select(d => d.Current.NativeWindowHandle).ToList();
            sw.Restart();
            while (sw.ElapsedMilliseconds < 150000)
            {
                Thread.Sleep(1500);
                var d = VisionSuiteUi.Dialogs().FirstOrDefault(x => { try { return !before.Contains(x.Current.NativeWindowHandle); } catch (ElementNotAvailableException) { return false; } });
                if (d != null)
                {
                    try
                    {
                        if (VisionSuiteUi.FindButton(d, "OK", "Cancel", "Yes", "No", "Close") != null)
                            throw new ToolException("Vision Suite asked something while connecting: " + d.Current.Name + ": " + VisionSuiteUi.DialogText(d) + " - answer it in Vision Suite, then run the check again.");
                    }
                    catch (ElementNotAvailableException) { }
                }
                VisionSuiteUi.ForgetElements();
                if (DocumentTabs(main).Count > 0 && VisionSuiteUi.Locate(main, "Root", required: false) != null)
                {
                    VisionSuiteImport.WaitFor(30000, () => VisionSuiteUi.Locate(main, "SpreadsheetEditor_StatusBar", required: false) != null);
                    Thread.Sleep(3000);
                    VisionSuiteUi.ShowEditorTab(main);
                    return "Connected the spreadsheet editor to " + name + " (" + (sw.ElapsedMilliseconds / 1000) + " s): " + ConnectedJob(main) + ".";
                }
            }
            throw new ToolException("The spreadsheet editor did not open within 2.5 minutes.");
        }
    }
}
