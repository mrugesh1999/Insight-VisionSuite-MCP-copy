using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace IsvsMcp
{
    public static class Program
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetProcessDPIAware();

        public static int Main(string[] args)
        {
            // physical pixels everywhere: screenshots, UI Automation rectangles and dialogs agree on high-DPI screens
            try { SetProcessDPIAware(); } catch (Exception) { }
            try
            {
                if (args.Length == 0 || args[0] == "--stdio") return RunServer();
                switch (args[0])
                {
                    case "--selftest": return SelfTest(args.Skip(1).ToArray());
                    case "--register-claude-desktop": return RegisterDesktop(true);
                    case "--unregister-claude-desktop": return RegisterDesktop(false);
                    case "--init-config": return InitConfig(args.Skip(1).ToArray());
                    case "--env":
                        {
                            var tb = CreateToolbox();
                            Console.WriteLine(Json.Write(Json.Obj("config", tb.Cfg.ConfigPath, "roots", tb.Cfg.Roots.Select(r => (object)r.Path).ToList(), "cognex", tb.Install.ToJson()), true));
                            return 0;
                        }
                    case "--call": return CallTool(args);
                    case "--doctor": return CallTool(new[] { "--call", "quick_start", "{}" });
                    case "--vs": return VsCommand(args);
                    case "--version": Console.WriteLine(Toolbox.ServerVersion); return 0;
                    default:
                        Console.Error.WriteLine(
                            "In-Sight Vision Suite connector for Claude " + Toolbox.ServerVersion + "\n" +
                            "  (no arguments)               run as an MCP server over stdio (what Claude starts)\n" +
                            "  --doctor                     check this PC: Vision Suite, In-Sight 26.2, emulator, folders\n" +
                            "  --register-claude-desktop    add this exe to Claude Desktop (claude_desktop_config.json)\n" +
                            "  --unregister-claude-desktop  remove it again\n" +
                            "  --init-config [folder...]    write the config file (workspace folders)\n" +
                            "  --env                        show detected Cognex software and workspace folders\n" +
                            "  --call <tool> <json|@file>   run one tool from the command line (testing)\n" +
                            "  --selftest [paths]           decode/re-encode every job found (format regression test)\n" +
                            "  --vs <command>               Vision Suite automation diagnostics (status, capture, menu, title, open, newjob, saveas, dialog, profile)\n" +
                            "  --version");
                        return 2;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Fatal: " + ex);
                return 1;
            }
        }

        public static Toolbox CreateToolbox()
        {
            var cfg = Config.Load();
            var install = CognexInstall.Detect(cfg.PreferredVersion);
            return new Toolbox(cfg, install);
        }

        private static int RunServer()
        {
            var tb = CreateToolbox();
            var server = new McpServer { Version = Toolbox.ServerVersion, Instructions = Guides.ServerInstructions };
            tb.Register(server);
            Guides.Register(server, tb);
            Log.Write("ready: " + server.Tools.Count + " tools, roots: " + string.Join("; ", tb.Cfg.Roots.Select(r => r.Path).ToArray()) +
                      ", In-Sight editor: " + (tb.Install.ActiveEditor == null ? "none" : tb.Install.ActiveEditor.Version));
            server.Run();
            return 0;
        }

        private static int CallTool(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("--call <tool> [json-arguments]"); return 2; }
            var tb = CreateToolbox();
            var server = new McpServer();
            tb.Register(server);
            Guides.Register(server, tb);
            Tasks.WaitForever();   // the command line waits for long Vision Suite work to finish
            var argText = args.Length > 2 ? args[2] : "{}";
            if (argText.StartsWith("@")) argText = File.ReadAllText(argText.Substring(1), Encoding.UTF8);
            var req = Json.Obj("jsonrpc", "2.0", "id", 1, "method", "tools/call", "params",
                Json.Obj("name", args[1], "arguments", Json.Parse(argText)));
            var resp = server.Handle(req);
            var result = resp.Obj("result");
            if (result == null) { Console.WriteLine(Json.Write(resp, true)); return 1; }
            int n = 0;
            foreach (var c in result.Arr("content").OfType<JsonObject>())
            {
                if (c.Str("type") == "text") { Console.WriteLine(c.Str("text")); continue; }
                var saveDir = Environment.GetEnvironmentVariable("ISVS_MCP_SAVE_IMAGES");
                string saved = "";
                if (!string.IsNullOrEmpty(saveDir) && c.Str("data") != null)
                {
                    Directory.CreateDirectory(saveDir);
                    var file = Path.Combine(saveDir, "call-" + args[1] + "-" + (++n) + (c.Str("mimeType") == "image/png" ? ".png" : ".jpg"));
                    File.WriteAllBytes(file, Convert.FromBase64String(c.Str("data")));
                    saved = " saved to " + file;
                }
                Console.WriteLine("[" + c.Str("type") + " " + c.Str("mimeType") + ", " + (c.Str("data") ?? "").Length + " base64 chars]" + saved);
            }
            return result.Bool("isError") ? 1 : 0;
        }

        // ------------------------------------------------------------------ self test

        /// <summary>Round-trips every .jobx/.cxdx: tar bytes, sheet decode/encode and JSON writer must reproduce the originals exactly.</summary>
        private static int SelfTest(string[] paths)
        {
            var files = new List<string>();
            if (paths.Length == 0) foreach (var r in Config.Load().Roots) files.AddRange(JobLibrary.SafeEnumerate(r.Path).Where(JobLibrary.IsJobFile));
            else foreach (var p in paths) files.AddRange(Directory.Exists(p) ? JobLibrary.SafeEnumerate(p).Where(JobLibrary.IsJobFile) : new[] { p });
            int ok = 0, fail = 0, foreignTar = 0, unreadable = 0;
            foreach (var f in files)
            {
                try
                {
                    var bytes = File.ReadAllBytes(f);
                    List<TarEntry> entries;
                    try { entries = Tar.Read(bytes); }
                    catch (InvalidDataException ex)
                    {
                        unreadable++;
                        Console.WriteLine("UNREADABLE " + f + ": " + ex.Message + " (file is damaged/incomplete)");
                        continue;
                    }
                    var re = Tar.Write(entries);
                    if (!re.SequenceEqual(bytes))
                    {
                        // Not written by In-Sight (e.g. re-packed with GNU tar). Content must still survive a round trip.
                        var again = Tar.Read(re);
                        bool same = again.Count == entries.Count && again.Zip(entries, (x, y) => x.Name == y.Name && x.Data.SequenceEqual(y.Data)).All(v => v);
                        if (!same) throw new Exception("tar content round-trip differs");
                        foreignTar++;
                        Console.WriteLine("NOTE " + f + ": tar headers were written by another tool (content round-trips exactly)");
                    }
                    var a = JobArchive.FromBytes(bytes);
                    foreach (var kv in a.Sheets)
                    {
                        var entry = a.Find(a.SheetEntryNames[kv.Key]);
                        var enc = a.EncodeSheet(kv.Value);
                        if (!enc.SequenceEqual(entry.Data)) throw new Exception("sheet '" + kv.Key + "' JSON round-trip differs");
                        Formula.ValidateSheet(kv.Value, null, null);
                    }
                    if (a.Manifest != null)
                    {
                        var jj = a.Find("Job.json").Data;
                        if (!Encoding.UTF8.GetBytes(Json.Write(a.Manifest)).SequenceEqual(jj)) throw new Exception("Job.json round-trip differs");
                    }
                    ok++;
                }
                catch (Exception ex)
                {
                    fail++;
                    Console.WriteLine("FAIL " + f + ": " + ex.Message);
                }
            }
            Console.WriteLine("selftest: " + ok + " ok (" + foreignTar + " of them re-packed by another tool), " + unreadable + " damaged, " + fail + " failed, " + files.Count + " files");
            return fail == 0 ? 0 : 1;
        }

        /// <summary>Developer commands for exercising Vision Suite automation step by step.</summary>
        private static int VsCommand(string[] args)
        {
            var cmd = args.Length > 1 ? args[1] : "status";
            var sw = Stopwatch.StartNew();
            switch (cmd)
            {
                case "status":
                    Console.WriteLine(Json.Write(VisionSuiteUi.Status(), true));
                    break;
                case "capture":
                    {
                        var part = args.Length > 2 ? args[2] : "image";
                        var file = args.Length > 3 ? args[3] : Path.Combine(Path.GetTempPath(), "isvs-capture-" + part + ".png");
                        using (var bmp = VisionSuiteUi.Capture(part)) bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                        Console.WriteLine("saved " + file);
                        break;
                    }
                case "menu":
                    foreach (var m in VisionSuiteUi.MenuItems(args.Length > 2 ? args[2] : "File")) Console.WriteLine("  " + m);
                    break;
                case "profile":
                    {
                        var t = Stopwatch.StartNew();
                        Action<string> lap = s => { Console.WriteLine(string.Format("{0,6} ms  {1}", t.ElapsedMilliseconds, s)); t.Restart(); };
                        var main = VisionSuiteUi.MainWindow(); lap("MainWindow");
                        var h = main.Current.NativeWindowHandle; lap("main.Current (1 call)");
                        var root = VisionSuiteUi.EditorRoot(main); lap("EditorRoot");
                        var kids = root.FindAll(System.Windows.Automation.TreeScope.Children, System.Windows.Automation.Condition.TrueCondition); lap("Root children: " + kids.Count);
                        var sb2 = VisionSuiteUi.Locate(main, "SpreadsheetEditor_StatusBar"); lap("Locate status bar");
                        var st = VisionSuiteUi.Status(); lap("Status() " + st.Str("runMode"));
                        var disp = VisionSuiteUi.Locate(main, "SpreadsheetEditorDisplay", byClass: true); lap("Locate SpreadsheetEditorDisplay");
                        var paste = VisionSuiteUi.Locate(main, "SpreadsheetEditor_PasteToolBarButton"); lap("Locate paste button");
                        var grid = VisionSuiteUi.Locate(main, "CvsInSightDisplay"); lap("Locate CvsInSightDisplay");
                        var lv = VisionSuiteUi.Locate(main, "ListViewEx"); lap("Locate ListViewEx");
                        var title2 = VisionSuiteImport.CurrentJobTitle(main); lap("CurrentJobTitle");
                        break;
                    }
                case "title":
                    Console.WriteLine(VisionSuiteImport.CurrentJobTitle(VisionSuiteUi.MainWindow()));
                    foreach (var d in VisionSuiteUi.Dialogs()) Console.WriteLine("dialog: " + d.Current.Name + " | " + VisionSuiteUi.DialogText(d));
                    break;
                case "open":
                    VisionSuiteImport.OpenJob(VisionSuiteUi.MainWindow(), Path.GetFullPath(args[2]), args.Length > 3 && args[3] == "--may-clear", Console.WriteLine);
                    Console.WriteLine("open: " + VisionSuiteImport.CurrentJobTitle(VisionSuiteUi.MainWindow()));
                    break;
                case "newjob":
                    VisionSuiteImport.NewJob(VisionSuiteUi.MainWindow(), args.Length > 2 && args[2] == "--may-clear", Console.WriteLine);
                    Console.WriteLine("open: " + VisionSuiteImport.CurrentJobTitle(VisionSuiteUi.MainWindow()));
                    break;
                case "saveas":
                    VisionSuiteImport.SaveJobAs(VisionSuiteUi.MainWindow(), Path.GetFullPath(args[2]), args.Length > 3 && args[3] == "--overwrite", Console.WriteLine);
                    Console.WriteLine("saved; open: " + VisionSuiteImport.CurrentJobTitle(VisionSuiteUi.MainWindow()));
                    break;
                case "dialog":
                    {
                        // Open a dialog via a button id, dump its controls, then cancel it.
                        var before = VisionSuiteUi.Dialogs().Select(d => d.Current.NativeWindowHandle).ToList();
                        VisionSuiteUi.BringToFront(VisionSuiteUi.MainWindow());
                        VisionSuiteUi.Invoke(VisionSuiteUi.MainWindow(), args[2]);
                        var dlg = VisionSuiteUi.WaitForDialog(8000, d => !before.Contains(d.Current.NativeWindowHandle));
                        if (dlg == null) { Console.WriteLine("no dialog appeared"); break; }
                        foreach (var line in VisionSuiteUi.Dump(dlg, args.Length > 3 ? int.Parse(args[3]) : 7)) Console.WriteLine(line);
                        VisionSuiteUi.Cancel(dlg);
                        Console.WriteLine("(cancelled)");
                        break;
                    }
                default:
                    Console.Error.WriteLine("--vs status | capture [image|sheet|display|window] [file] | menu <name> | title | open <job> [--may-clear] | newjob [--may-clear] | saveas <file> [--overwrite] | dialog <buttonId> [depth] | profile");
                    return 2;
            }
            Console.WriteLine("(" + sw.ElapsedMilliseconds + " ms)");
            return 0;
        }

        // ------------------------------------------------------------------ config & registration

        private static int InitConfig(string[] roots)
        {
            var cfg = Config.Load();
            if (roots.Length > 0)
            {
                cfg.Roots = roots.Where(Directory.Exists).Select(r => new WorkspaceRoot { Path = Path.GetFullPath(r), Name = Path.GetFileName(r.TrimEnd('\\', '/')) }).ToList();
            }
            if (File.Exists(cfg.ConfigPath) && roots.Length == 0)
            {
                Console.WriteLine("Config already exists: " + cfg.ConfigPath);
            }
            else
            {
                cfg.Save();
                Console.WriteLine("Wrote " + cfg.ConfigPath);
            }
            foreach (var r in cfg.Roots) Console.WriteLine("  root: " + r.Name + " = " + r.Path);
            if (cfg.Roots.Count == 0) Console.WriteLine("  (no workspace folders found â€” edit the config file and add \"roots\")");
            return 0;
        }

        public static List<string> ClaudeDesktopConfigPaths()
        {
            var list = new List<string>();
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var std = Path.Combine(appData, "Claude", "claude_desktop_config.json");
            list.Add(std);
            try
            {
                var pk = Path.Combine(local, "Packages");
                if (Directory.Exists(pk))
                    foreach (var d in Directory.GetDirectories(pk, "*Claude*"))
                    {
                        var p = Path.Combine(d, "LocalCache", "Roaming", "Claude", "claude_desktop_config.json");
                        if (File.Exists(p) || Directory.Exists(Path.GetDirectoryName(p))) list.Add(p);
                    }
            }
            catch (Exception) { }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static int RegisterDesktop(bool add)
        {
            var exe = Assembly.GetExecutingAssembly().Location;
            int touched = 0;
            foreach (var path in ClaudeDesktopConfigPaths())
            {
                bool exists = File.Exists(path);
                if (!exists && !Directory.Exists(Path.GetDirectoryName(path)) && touched > 0) continue;
                JsonObject root = new JsonObject();
                if (exists)
                {
                    var text = File.ReadAllText(path, Encoding.UTF8);
                    if (text.Trim().Length > 0)
                    {
                        root = Json.Parse(text) as JsonObject;
                        if (root == null) { Console.WriteLine("Skipping (not a JSON object): " + path); continue; }
                    }
                    var backup = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    File.Copy(path, backup);
                    Console.WriteLine("Backup: " + backup);
                }
                var servers = root.Obj("mcpServers");
                if (servers == null) { servers = new JsonObject(); root["mcpServers"] = servers; }
                if (add)
                {
                    servers["insight-vision-suite"] = Json.Obj("command", exe, "args", new List<object>());
                    Console.WriteLine("Registered 'insight-vision-suite' -> " + exe + " in " + path);
                }
                else
                {
                    servers.Remove("insight-vision-suite");
                    Console.WriteLine("Removed 'insight-vision-suite' from " + path);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, Json.Write(root, true), new UTF8Encoding(false));
                touched++;
            }
            if (touched > 0) Console.WriteLine("Restart Claude Desktop (quit from the system tray) to load the change.");
            return 0;
        }
    }
}
