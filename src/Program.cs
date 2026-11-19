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
                // a double-click opens a console window (Claude starts the program with pipes): install it
                if (args.Length == 0 && !Console.IsInputRedirected && !Console.IsOutputRedirected) return Installer.Setup();
                if (args.Length == 0 || args[0] == "--stdio") return RunServer();
                switch (args[0])
                {
                    case "--selftest": return SelfTest(args.Skip(1).ToArray());
                    case "--cellstate": return CellState(args);
                    case "--setup": return Installer.Setup();
                    case "--install": return Installer.Install(args.Skip(1).ToArray());
                    case "--uninstall": return Installer.Uninstall();
                    case "--register-claude-desktop": Installer.RegisterDesktop(Assembly.GetExecutingAssembly().Location, true); return 0;
                    case "--unregister-claude-desktop": Installer.RegisterDesktop(null, false); return 0;
                    case "--init-config": return InitConfig(args.Skip(1).ToArray());
                    case "--env":
                        {
                            var tb = CreateToolbox();
                            Console.WriteLine(Json.Write(Json.Obj("config", tb.Cfg.ConfigPath, "roots", tb.Cfg.Roots.Select(r => (object)r.Path).ToList(), "cognex", tb.Install.ToJson()), true));
                            return 0;
                        }
                    case "--call": return CallTool(args);
                    case "--plan-replay": return PlanReplay(args);
                    case "--doctor": return CallTool(new[] { "--call", "quick_start", "{}" });
                    case "--vs": return VsCommand(args);
                    case "--version": Console.WriteLine(Toolbox.ServerVersion); return 0;
                    default:
                        Console.Error.WriteLine(
                            "In-Sight Vision Suite connector for Claude " + Toolbox.ServerVersion + "\n" +
                            "  (no arguments)               run as an MCP server over stdio (what Claude starts); double-clicked: --setup\n" +
                            "  --setup                      ask, then install (what a double-click on the downloaded file does)\n" +
                            "  --install [--no-register] [--no-check] [--claude-code-cli]\n" +
                            "                               install for this Windows user (no admin) and add it to the Claude desktop app\n" +
                            "                               (its Code tab and chats); --claude-code-cli also adds Claude Code in a terminal\n" +
                            "  --uninstall                  remove it from Claude and delete the installed copy (your files stay)\n" +
                            "  --doctor                     check this PC: Vision Suite, In-Sight 26.2, emulator, folders\n" +
                            "  --register-claude-desktop    add this exe to the Claude desktop app (claude_desktop_config.json)\n" +
                            "  --unregister-claude-desktop  remove it again\n" +
                            "  --init-config [folder...]    write the config file (workspace folders)\n" +
                            "  --env                        show detected Cognex software and workspace folders\n" +
                            "  --call <tool> <json|@file>   run one tool from the command line (testing)\n" +
                            "  --plan-replay <file.jsonl>   replay scripted tool results through the application plan (no Vision Suite)\n" +
                            "  --cellstate <job> <cell>     a cell's saved state, read-only: base64, and as floats and ints at every offset\n" +
                            "  --selftest [paths]           decode/re-encode every job found (format regression test)\n" +
                            "  --selftest knowledge         check the built-in reference cards, data, resources and optics (no In-Sight needed)\n" +
                            "  --selftest dashboard         check the side-pane dashboard page and the Stop button on stand-in tasks (no In-Sight needed)\n" +
                            "  --selftest waits             check that long tasks and wait_for_task answer before the app gives up on a call (no In-Sight needed)\n" +
                            "  --selftest bench [demo]      check the bench (formulas, local measurements, recordings, stand-ins) and bench the demo\n" +
                            "                               design on its images (no In-Sight needed; demo from examples\\demo-ring-check)\n" +
                            "  --selftest plans [folder]    check the application graphs, router, plan replays and project memory (no In-Sight\n" +
                            "                               needed; test data from tests\\plans or the copy built into the exe)\n" +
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

        /// <summary>A cell's saved state, to work out a control's layout against the values the job shows beside it: the
        /// bytes as base64, then the float and the int at every 4-byte offset. Read-only.</summary>
        private static int CellState(string[] args)
        {
            if (args.Length < 3) { Console.Error.WriteLine("usage: --cellstate <job.jobx> <cell>"); return 2; }
            var a = JobArchive.Load(Path.GetFullPath(args[1]));
            foreach (var kv in a.Sheets)
            {
                var c = kv.Value.Get(args[2]);
                if (c == null) continue;
                Console.WriteLine(kv.Key + " " + c.Address + ": " + c.Expression);
                var st = c.State as JsonObject;
                if (st == null) { Console.WriteLine("state: " + Json.Write(c.State)); return 0; }
                Console.WriteLine("state: " + Json.Write(st));
                var b64 = st.Str("base64");
                if (b64 == null) return 0;
                var b = Convert.FromBase64String(b64);
                Console.WriteLine(b.Length + " bytes: " + BitConverter.ToString(b));
                for (int o = 0; o + 4 <= b.Length; o += 4)
                    Console.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture, "  @{0,3}: float {1,14:0.####}  int {2}", o, BitConverter.ToSingle(b, o), BitConverter.ToInt32(b, o)));
                return 0;
            }
            Console.Error.WriteLine("no cell " + args[2] + " in " + args[1]);
            return 1;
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
            Log.Write("ready: " + Toolbox.ServerVersion + ", " + server.Tools.Count + " tools, roots: " + string.Join("; ", tb.Cfg.Roots.Select(r => r.Path).ToArray()) +
                      ", In-Sight editor: " + (tb.Install.ActiveEditor == null ? "none" : tb.Install.ActiveEditor.Version));
            Reference.StartIndex(tb.Cfg, tb.Install);   // index the In-Sight manuals and the user's documents in the background (cached: quick after the first time)
            Housekeeping.AtServerStart();                // old program copies, test temp folders, unused playback folders (background)
            Dashboard.Start(server);                     // the live dashboard as a local page, for the Code tab's browser pane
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

        /// <summary>Replays a script of tool results through the application plan, in one process (see Plans.Replay).</summary>
        private static int PlanReplay(string[] args)
        {
            if (args.Length < 2) { Console.Error.WriteLine("--plan-replay <file.jsonl>"); return 2; }
            var tb = CreateToolbox();
            var server = new McpServer();
            tb.Register(server);
            Guides.Register(server, tb);
            Tasks.WaitForever();
            return Plans.Replay(args[1], server, tb) == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ self test

        /// <summary>Round-trips every .jobx/.cxdx: tar bytes, sheet decode/encode and JSON writer must reproduce the originals exactly.
        /// '--selftest knowledge' checks the knowledge built into the exe instead (no In-Sight or jobs needed).</summary>
        /// <summary>
        /// Rules learned in Vision Suite (pastes it refuses, how the layout writes outputs, how frames match files), so a
        /// later change cannot quietly undo them. No Vision Suite needed.
        /// </summary>
        private static int RulesSelfTest()
        {
            var fails = new List<string>();
            int n = 0;
            Action<bool, string> check = (ok, what) => { n++; if (!ok) fails.Add(what); };
            Func<string, bool> refused = f => Formula.PasteCompatibility(f).Any(i => i.Key == "error");
            check(refused("GetClock(Now($A$0),\"%Y%m%d\")"), "GetClock(Now(...)) is flagged (Vision Suite refuses the paste)");
            check(!refused("GetClock($D$38,\"%Y%m%d\")"), "GetClock(<cell>, format) passes");
            check(refused("If({TabFound}>0,ErrFree(GetScore($D$22,0)),0)"), "ErrFree(GetScore(...)) is flagged");
            check(!refused("If(ErrFree($T$4),1,0)"), "ErrFree(<cell>) passes");
            check(!refused("GetScore($D$22,0)"), "GetScore(<cell>, 0) passes");
            var segment = Formula.PasteCompatibility("EdgeAISegment($A$0,0,0,0,0,0,4096,3000,0,32,50,0)");
            check(segment.Any(i => i.Key == "error" && i.Value.Contains("The ROI Width cannot exceed 2448.") && i.Value.Contains("The ROI Height cannot exceed 2448.")),
                  "an EdgeAISegment region over 2448 px is flagged with Vision Suite's message");
            check(refused("If(1,EdgeAISegment($A$0,0,0,0,10,10,2000,2449,0,32,50,0),0)") && !refused("EdgeAISegment($A$0,0,0,0,0,0,2448,2048,0,32,50,0)"),
                  "EdgeAISegment: 2449 px high is flagged, 2448 x 2048 passes");
            check(!refused("EdgeAIClassify($A$0,0,0,0,0,0,4096,3000,0,$H$14,0,70,2)"), "EdgeAIClassify takes a 4096 x 3000 region");
            check(!refused("EdgeAISegment($A$0,0,0,0,GetX($D$12),GetY($D$12),GetWidth($D$12),GetHeight($D$12),GetAngle($D$12),32,50,0)"),
                  "an EdgeAISegment region read from a control is not judged");
            check(JobLayout.IsTextFormula("Choose({Code},\"NONE\",\"FORWARD\",\"BACKWARD\")"), "Choose between quoted strings is text");
            check(JobLayout.IsTextFormula("Concatenate(\"cap_\",{Output_Time})"), "Concatenate is text");
            check(!JobLayout.IsTextFormula("If({TabFound}>0,ErrFree({TabScoreRaw}),0)"), "If between numbers is a number");
            check(!JobLayout.IsTextFormula("{Code}=={Expected}+1"), "a comparison is a number");
            var at = VisionSuiteImport.PositionsOfFiles(new List<string> { "0036", "0041", "0096" },
                                                        new List<string> { @"C:\x\Image_0096_20260908185858.bmp", @"C:\x\Image_0041_20260908183000.bmp" });
            check(at != null && string.Join(",", at.ToArray()) == "#3,#2", "filmstrip frames match image files by their number, as positions");
            check(VisionSuiteImport.PositionsOfFiles(new List<string> { "0036" }, new List<string> { @"C:\x\Image_0096_20260908185858.bmp" }) == null, "an image with no frame gives no match");
            // two files numbered 0008 (and two 0010): both show "0008", so they are told apart by name order and position
            var twice = new List<string> { @"C:\p\Image_0006_20260101120100.bmp", @"C:\p\Image_0008_20260101120200.bmp", @"C:\p\Image_0008_20260101130200.bmp",
                                           @"C:\p\Image_0010_20260101120300.bmp", @"C:\p\Image_0010_20260101130300.bmp" };
            var strip = new List<string> { "0006", "0008", "0008", "0010", "0010" };
            at = VisionSuiteImport.PositionsOfFiles(strip, new List<string> { twice[2], twice[1], twice[4], twice[3], twice[0] });
            check(at != null && string.Join(",", at.ToArray()) == "#3,#2,#5,#4,#1", "repeated frame labels: each file gets its own frame by position (" + (at == null ? "no match" : string.Join(",", at.ToArray())) + ")");
            check(VisionSuiteImport.PositionsOfFiles(strip, new List<string> { twice[2] }) == null,
                  "one of two files numbered 0008 against two '0008' frames cannot be told apart: no match (the set's own folder is loaded)");
            at = VisionSuiteImport.PositionsOfFiles(new List<string> { "0004165809_x1251", "0004165809_x1251_m", "demo_01_good" },
                                                    new List<string> { @"C:\q\demo_01_good.png", @"C:\q\0004165809_x1251_m.png" });
            check(at != null && string.Join(",", at.ToArray()) == "#3,#2", "frames that show file names match by name");
            // a load is good only when the filmstrip shows the folder's images, not because it holds some frames
            var six = new List<string> { @"C:\s\Image_0002_1.bmp", @"C:\s\Image_0003_1.bmp", @"C:\s\Image_0004_1.bmp", @"C:\s\Image_0005_1.bmp", @"C:\s\Image_0006_1.bmp", @"C:\s\Image_0008_1.bmp" };
            check(VisionSuiteImport.FramesShowingFiles(new List<string> { "0012", "0013", "0014", "0017" }, six) == 0, "the old frames of another project are not a load of the set");
            check(VisionSuiteImport.FramesShowingFiles(new List<string> { "0002", "0003", "0004", "0005", "0006", "0008" }, six) == 6, "the set's six frames are the set");
            check(VisionSuiteImport.FramesShowingFiles(new List<string> { "0008", "0008" }, six) == 1, "a label counts no more often than the files carry it");
            check(!VisionSuiteImport.FrameIsFile("demo", @"C:\q\demo_01_good.png") && !VisionSuiteImport.FrameIsFile("8", @"C:\p\Image_0008_20260101120200.bmp") &&
                  VisionSuiteImport.FrameIsFile("Image_0008_20260101120200.bmp", @"C:\p\Image_0008_20260101120200.bmp"),
                  "a frame is a file's by its name or its whole counter only");
            // the real folder in the filmstrip, of which a run plays only some images (one set): matched to all of its files
            at = VisionSuiteImport.PositionsInFolder(strip, twice, new List<string> { twice[2], twice[3] });
            check(at != null && string.Join(",", at.ToArray()) == "#3,#4",
                  "the whole folder in the filmstrip: one of two files numbered 0008 gets its own frame (" + (at == null ? "no match" : string.Join(",", at.ToArray())) + ")");
            at = VisionSuiteImport.PositionsInFolder(new List<string> { "0006", "0008", "0008" }, twice, new List<string> { twice[1], twice[0] });
            check(at != null && string.Join(",", at.ToArray()) == "#2,#1", "Vision Suite took the first frames of the folder: the images among them are found");
            check(VisionSuiteImport.PositionsInFolder(new List<string> { "0006", "0008", "0008" }, twice, new List<string> { twice[1], twice[4] }) == null,
                  "an image beyond the frames Vision Suite took: no match (a folder of the images alone is loaded)");
            check(VisionSuiteImport.PositionsInFolder(new List<string> { "0012", "0013" }, twice, new List<string> { twice[1] }) == null,
                  "a filmstrip of another folder is not the images' folder");
            // an edit of the open job pastes its listed cells in rectangles, never one by one, and never over trained data
            Func<List<int[]>, string> rectText = rs => string.Join(" ", rs.Select(b => CellAddr.Format(b[0], b[1]) + ":" + CellAddr.Format(b[2], b[3])).ToArray());
            var edit = new List<string> { "C41", "D41", "F41", "C42", "E43", "Z81", "H29", "J29", "H30" };
            var rects = VisionSuiteImport.EditBlocks(edit, new[] { "A0" });
            check(rectText(rects) == "C41:F43 H29:J30 Z81:Z81", "edit cells close together share one paste each (" + rectText(rects) + ")");
            rects = VisionSuiteImport.EditBlocks(new List<string> { "D20", "F20", "D22", "F22" }, new[] { "E20", "A0" });
            check(rects.Count == 3 && rects.All(b => !(b[0] <= 4 && b[2] >= 4 && b[1] <= 20 && b[3] >= 20)),
                  "a cell holding trained data (E20) is never inside an edit's paste (" + rectText(rects) + ")");
            check(VisionSuiteImport.EditBlocks(Enumerable.Range(0, 466).Select(i => CellAddr.Format(2 + i % 24, 41 + i / 24)), new[] { "A0" }).Count == 1,
                  "466 changed cells in one area are one paste, not 466");
            // the folders Vision Suite is pointed at must be outside %LOCALAPPDATA%: under the Store build of Claude the
            // connector's writes there go to the app's private copy, which a Vision Suite started from the Start menu never sees
            var lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).TrimEnd('\\') + "\\";
            var tmp = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') + "\\";
            check(!Housekeeping.PlaybackRoot.StartsWith(lad, StringComparison.OrdinalIgnoreCase) || Housekeeping.PlaybackRoot.StartsWith(tmp, StringComparison.OrdinalIgnoreCase),
                  "playback folders live in %TEMP%, not in the connector's %LOCALAPPDATA% folder (" + Housekeeping.PlaybackRoot + ")");
            // outputs: a discrete line and a log on the camera, no master switch asked for
            var layout = (JsonObject)Json.Parse(@"{""title"":""T"",""settings"":[{""name"":""MinScore"",""value"":50}],
                ""steps"":[{""title"":""S"",""rows"":[{""name"":""Code"",""formula"":""1"",""decimals"":0}]}],
                ""results"":[{""name"":""Pass"",""pass"":true,""formula"":""{Code}==1""},{""name"":""Class"",""formula"":""Choose({Code},\""A\"",\""B\"")""}],
                ""outputs"":{""discrete"":[{""line"":0,""value"":""pass""}],""data"":{""storage"":""local"",""path"":""logs"",""file"":""cap-log"",""values"":[""{Result_Pass}"",""{Code}"",""{Result_Class}""]}}}");
            var lay = JobLayout.Expand(layout, 0, 0);
            var formulas = lay.Cells.OfType<JsonObject>().Select(c => c.Str("formula") ?? "").ToList();
            check(!lay.Names.ContainsKey("Setting_OutputsEnabled"), "no 'Send the outputs' switch unless the design asks for one");
            check(!lay.Names.ContainsKey("Setting_LogFolder"), "no log folder box for the camera's own storage");
            check(formulas.Any(f => f == "Now($A$0)") && formulas.Any(f => System.Text.RegularExpressions.Regex.IsMatch(f, @"^GetClock\(\$?[A-Z]+\$?\d+,""[^""]+""\)$")), "the time stamp is Now() in one cell and GetClock(<that cell>, format)");
            var line = formulas.FirstOrDefault(f => f.StartsWith("Stringf(", StringComparison.Ordinal)) ?? "";
            check(line.Contains("\\r\\n\","), "the log line is a Stringf ending in \\r\\n (WriteData adds no line break)");
            check(line.StartsWith("Stringf(\"%s,%.0f,%.0f,%s\\r\\n\",", StringComparison.Ordinal) &&
                  System.Text.RegularExpressions.Regex.IsMatch(line, @",Concatenate\(Stringf\(""%c"",34\),\$T\$\d+,Stringf\(""%c"",34\)\)\)$"),
                  "the log prints the code without decimals and text results in double quotes (Concatenate with %c of 34): " + line);
            // the Job Pass/Fail cell a build sets: the job's pass cell when it has none, what the design names, nothing to keep
            {
                var sheet = new Sheet(new JsonObject());
                var pass = sheet.GetOrCreate("T4"); pass.Expression = "$T$6==$I$5"; pass.Name = "Result_Pass";
                var other = sheet.GetOrCreate("T6"); other.Expression = "1"; other.Name = "Result_Count";
                var none = new Sheet(new JsonObject());
                var kept = new Sheet(Json.Obj("passFailCell", "T6"));
                List<string> failOn;
                Func<JsonObject, Sheet, bool, string> pick = (a, b, noSave) => { var c = Toolbox.JobStatusCell(a, null, sheet, b, noSave, out failOn); return c == null ? "-" : c.Address; };
                check(pick(new JsonObject(), none, false) == "T4", "a blank build sets the job's pass cell as its Job Pass/Fail cell");
                Toolbox.JobStatusCell(new JsonObject(), null, sheet, none, false, out failOn);
                check(string.Join(",", failOn.ToArray()) == "err,lt0,eq0", "a Job Pass/Fail cell fails on #ERR, < 0 and = 0 unless the design says otherwise");
                check(pick(new JsonObject(), kept, false) == "-", "an edit keeps the Job Pass/Fail cell the job has");
                check(pick(new JsonObject(), none, true) == "-", "an unsaved edit sets no Job Pass/Fail cell of its own accord");
                check(pick(Json.Obj("job_status", Json.Obj("leave", true)), none, false) == "-", "job_status {leave: true} leaves the setting");
                check(pick(Json.Obj("job_status", Json.Obj("cell", "$T$6")), kept, true) == "T6" && pick(Json.Obj("job_status", Json.Obj("cell", "Result_Count")), none, false) == "T6",
                      "job_status names the cell by address or by name, also on a job that has one and in an unsaved edit");
                var turnedDown = false;
                try { pick(Json.Obj("job_status", Json.Obj("cell", "Result_Nope")), none, false); } catch (ToolException) { turnedDown = true; }
                check(turnedDown, "job_status naming a cell the job lacks is turnedDown");
                turnedDown = false;
                try { pick(Json.Obj("job_status", Json.Obj("fail_on", new List<object> { "err", "never" })), none, false); } catch (ToolException) { turnedDown = true; }
                check(turnedDown, "job_status.fail_on takes only err, lt0, eq0 and gt0");
                check(!VisionSuiteImport.OnEmulator("GRAY-GLUE11.4.26@IS2802M-90a130"), "a camera's job tab is not the emulator's: no backup through Save Job As");
            }
            // forms Vision Suite 26.2 refuses on the paste (measured 2026-11-10) are errors in the dry run, not warnings
            {
                Func<string, List<Issue>> issuesOf = f => JobBuilder.BuildBlank(Json.Obj("cells", new List<object> { Json.Obj("cell", "B2", "formula", f) }), null, null).Issues
                                                                    .Where(i => i.Severity == "error").ToList();
                check(issuesOf("DetectBlobs($A$0,0,0,0,0,0,640,480,0,0,0,150,0,1,1,0,5,1000000,0)").Count == 1 &&
                      issuesOf("DetectBlobs($A$0,0,0,0,0,0,640,480,0,0,0,0,150,0,1,1,0,5,1000000,0)").Count == 0,
                      "DetectBlobs without its External Region argument (19 arguments) is refused by Vision Suite: an error");
                check(issuesOf("ExtractHistogram($A$0,0,0,0,0,0,100,100,0,0,0)").Count == 1 && issuesOf("ExtractHistogram($A$0,0,0,0,0,0,100,100,0,0,0,0)").Count == 0,
                      "ExtractHistogram needs all 12 arguments");
                check(issuesOf("GetPixelValue($A$0,0,$C$1)").Count == 1 && issuesOf("GetPixelValue($A$0,0,0,0,140,160)").Count == 0,
                      "GetPixelValue takes Image, Fixture X, Y, Theta, Point X, Y: the help's three-argument line is refused");
                check(issuesOf("Minimum($A$0,$B$1,0)").Count == 1 && issuesOf("ClockedMax($A$0,$B$1,0,-9999999)").Count == 0 && issuesOf("StoreData($A$0,$B$1,10,0,0)").Count == 1,
                      "the registers need their Preset, and StoreData takes four arguments");
                check(issuesOf("SortBlobs($B$1,10,4,$C$1,0)").Count == 1 && issuesOf("SortBlobs($B$1,10,4,320,240,0,0)").Count == 0, "SortBlobs takes its fixture as three arguments");
            }
            check(Toolbox.Unquoted("Concatenate(Stringf(\"%c\",34),$T$9,Stringf(\"%c\",34))") == "$T$9" && Toolbox.Unquoted("$T$9") == "$T$9",
                  "the run names a quoted text column after the cell inside the quotes");
            LogChecks(check, lay, line);
            check(formulas.Any(f => f.StartsWith("WriteData(", StringComparison.Ordinal) && f.EndsWith(",\"logs\",\"cap-log\",3,1)", StringComparison.Ordinal)), "WriteData writes to the fixed folder on the camera");
            check(formulas.Any(f => f == "If(ErrFree($T$4),1,0)" || System.Text.RegularExpressions.Regex.IsMatch(f, @"^If\(ErrFree\(\$T\$\d+\),1,0\)$")), "OUT0 = PASS is 1 only for a pass (an error keeps it 0)");
            // Quick Start: a project folder whose jobs all sit in job folders, chosen with no job folder remembered, once
            // threw "Illegal characters in path" from IsInside(job, "?") and the panel fell back to the last project
            bool insideOk;
            try { insideOk = !Setup.IsInside(@"C:\x\Cap-Claude-1013-1544\Cap.jobx", "?") && !Setup.IsInside(@"C:\x\a.jobx", "C:\\x\\<bad>|") && Setup.IsInside(@"C:\x\y\a.jobx", @"C:\x"); }
            catch (Exception) { insideOk = false; }
            check(insideOk, "IsInside never throws on a value that is not a path (it is simply not inside)");
            check(JobFolders.IsJobFolder(@"C:\Accounts\Feeder\Cap-Orientation-Claude-1013-1544") && !JobFolders.IsJobFolder(@"C:\Accounts\Feeder\Claude-Runs"),
                  "a <Name>-Claude-<MMdd-HHmm> folder is a job folder, Claude-Runs is not (a picked job folder resolves to its project)");
            ValidatorChecks(check);
            EnableAndTableCellChecks(check);
            CustomViewChecks(check);
            HousekeepingChecks(check);
            ImageSetChecks(check);
            foreach (var f in fails) Console.WriteLine("RULE FAIL " + f);
            Console.WriteLine("Rules: " + (n - fails.Count) + " of " + n + " checks pass.");
            return fails.Count == 0 ? 0 : 1;
        }

        /// <summary>
        /// How a run reads the job's CSV log (a text result with commas once shifted every column after it), when it stops
        /// because the emulator lost its tool licence, and how filmstrip frames match the image sets.
        /// </summary>
        private static void LogChecks(Action<bool, string> check, JobLayout.Result lay, string logLine)
        {
            // the layout's own log line: which of its columns are text (the time stamp is not: it holds no comma)
            Func<string, string> addr = a => { int col, row; return CellAddr.TryParse((a ?? "").Replace("$", "").Trim(), out col, out row) ? CellAddr.Format(col, row) : ""; };
            var formulaAt = lay.Cells.OfType<JsonObject>().GroupBy(c => addr(c.Str("cell"))).ToDictionary(g => g.Key, g => g.Last().Str("formula") ?? "", StringComparer.OrdinalIgnoreCase);
            var call = Formula.CallArguments(logLine).FirstOrDefault(k => k.Key == "Stringf");
            var format = call.Value == null ? null : call.Value[0].Trim().Trim('"');
            var exprs = call.Value == null ? new List<string>() : call.Value.Skip(1).Select(Toolbox.Unquoted).Select(a => { string f; return formulaAt.TryGetValue(addr(a), out f) ? f : a; }).ToList();
            var text = Toolbox.TextColumns(format, exprs);
            check(text != null && string.Join(",", text.Select(t => t ? "text" : "-").ToArray()) == "-,-,-,text",
                  "the log line's text columns: only the text result (not the time stamp): " + (text == null ? "(none)" : string.Join(",", text.Select(t => t ? "text" : "-").ToArray())));

            // what the emulator writes for it, read back by column name
            var log = new Toolbox.JobLog { File = "x.csv", Text = text };
            log.Columns.AddRange(new[] { "Output_Time", "Result_Pass", "Code", "Result_Class" });
            int unread; string rejoined;
            var fields = Toolbox.CsvFields("20261020_142301_123,1,2,\"x,y s0.9 | 12, 14\"");
            var v = Toolbox.LogValues(fields, log, out unread, out rejoined);
            check(fields.Count == 4 && v.Count == 3 && v["Result_Pass"] == "1" && v["Code"] == "2" && v["Result_Class"] == "x,y s0.9 | 12, 14" && unread == 0 && rejoined == null,
                  "a quoted text result keeps its commas and the columns stay in place: " + string.Join("; ", v.Select(kv => kv.Key + "=" + kv.Value).ToArray()));
            check(string.Join("|", Toolbox.CsvFields("a, \"say \"\"hi\"\"\",\"5\" mm\",,").ToArray()) == "a|say \"hi\"|5\" mm||",
                  "CSV: doubled quotes are one quote, a quote inside a text stays, empty fields stay: " + string.Join("|", Toolbox.CsvFields("a, \"say \"\"hi\"\"\",\"5\" mm\",,").ToArray()));
            // a job built before the quotes: the commas go back into its one text column, the columns after it read from the end
            var old = new Toolbox.JobLog { File = "x.csv", Text = new List<bool> { false, false, true, false, false } };
            old.Columns.AddRange(new[] { "Output_Time", "Result_Pass", "Result_PeakInfo", "Result_PickUp", "Speed_TotalMs" });
            v = Toolbox.LogValues(Toolbox.CsvFields("20261020_142301_123,1,412.5,388.0 s0.91 | 77.1,1,23.4"), old, out unread, out rejoined);
            check(v["Result_Pass"] == "1" && v["Result_PeakInfo"] == "412.5,388.0 s0.91 | 77.1" && v["Result_PickUp"] == "1" && v["Speed_TotalMs"] == "23.4" && rejoined == "Result_PeakInfo",
                  "an unquoted text result's commas are put back into it (old jobs): " + string.Join("; ", v.Select(kv => kv.Key + "=" + kv.Value).ToArray()));
            old.Text = new List<bool> { false, true, false, true, false };
            v = Toolbox.LogValues(Toolbox.CsvFields("20261020_142301_123,a,b,1,c,d,23.4"), old, out unread, out rejoined);
            check(unread == 3 && v.Count == 1 && v["Speed_TotalMs"] == "23.4", "commas in two unquoted text results: the columns between them are left out, not shifted");
            // a log that starts with a header line is read by it when the job's columns do not fit the line
            var hdr = new Toolbox.JobLog { File = "x.csv" };
            hdr.Columns.AddRange(new[] { "Result_Pass", "Speed_TotalMs" });
            hdr.Header = Toolbox.LogHeader(hdr, "Time,Pass,TotalMs");
            v = Toolbox.LogValues(Toolbox.CsvFields("20261020_142301_123,0,18.2"), hdr, out unread, out rejoined);
            check(hdr.Header != null && v.Count == 2 && v["Result_Pass"] == "0" && v["Speed_TotalMs"] == "18.2", "a header line names the columns (Pass = Result_Pass)");
            check(Toolbox.LogHeader(hdr, "20261020_142301_123,1,18.2") == null && Toolbox.LogHeader(hdr, "Lot,Shift") == null, "a data line, or names the job does not log, is no header");

            // the emulator's tool licence: the message in a cell or a logged value, or tools that did not run at all
            check(Toolbox.LicenceText(new[] { "12.5", "#ERR Licenses not found. (-2147483517)" }) != null && Toolbox.LicenceText(new[] { "#ERR Error in input arguments" }) == null,
                  "'Licenses not found' is the licence message; 'Error in input arguments' alone is not");
            check(Toolbox.LooksToolless(false, 2.1) && Toolbox.LooksToolless(null, 1.0) && !Toolbox.LooksToolless(true, 2.1) && !Toolbox.LooksToolless(false, 25) && !Toolbox.LooksToolless(false, double.NaN),
                  "an image without a PASS in under 3 ms looks as if its tools did not run");
            check(Math.Abs(Toolbox.StatusMs("Total: 2.1 ms") - 2.1) < 1e-9 && double.IsNaN(Toolbox.StatusMs(null)) && double.IsNaN(Toolbox.StatusMs("Total:")),
                  "the status bar's total time is read for a job without Speed_TotalMs");
            check(Toolbox.LicenceLost(null, true, 2, 2) != null && Toolbox.LicenceLost(null, true, 2, 1) == null && Toolbox.LicenceLost(null, false, 2, 2) == null &&
                  Toolbox.LicenceLost(null, true, 0, 0) == null && Toolbox.LicenceLost("Licenses not found.", false, 0, 0) != null,
                  "licence lost: its message, or every image tool in #ERR on an image too fast for its tools; never a guess without the tools read");
            var sh = new Sheet(new JsonObject());
            sh.GetOrCreate("A0").Expression = "AcquireImage(0,1,2,3)";
            sh.GetOrCreate("D5").Expression = "Filter($A$0,0,0,0,0,0,640,480,0,1)";
            sh.GetOrCreate("D5").Result = Json.Obj("$type", "Error", "message", "Licenses not found.", "status", JsonNumber.From(-2147483517L));
            sh.GetOrCreate("D8").Expression = "FindPatMaxRedLine(D5,0,0,0,10,10,100,100,0,D7,1,70)";
            sh.GetOrCreate("D9").Expression = "TrainPatMaxRedLine($A$0,0,0,0,10,10,50,50,0)";
            sh.GetOrCreate("E40").Expression = "WriteImage($A$0,$A$0,1,\"\",\"\",\"\",\"\",\"img\",2,-1,0,0)";
            var tools = Toolbox.ImageToolCells(sh);
            check(string.Join(",", tools.ToArray()) == "D5,D9", "the image tools are the cells that read A0 itself (not A0, not WriteImage): " + string.Join(",", tools.ToArray()));
            check(Toolbox.LicenceText(sh.Cells.Where(c => c.IsError).Select(c => c.ErrorMessage)) != null, "a saved copy's cell error carries the licence message");
            var msg = Toolbox.LicenceLostMessage("a cell shows 'Licenses not found.'", "image 1 of 4");
            check(msg.Contains("switch_emulator") && msg.Contains("nothing was recorded") && msg.Contains("test set"),
                  "the licence stop names the restart and that nothing was recorded, test set included");

            // frames that are the training set: by file name, and two recordings of one frame number when they are alike
            var sets = new JobFolders.ImageSets { Source = @"C:\x" };
            sets.Train.AddRange(new[] { @"C:\x\Top_0008_a.bmp", @"C:\x\Top_0008_b.bmp", @"C:\x\Top_0009.bmp" });
            sets.Test.Add(@"C:\x\Top_0010.bmp");
            foreach (var f in sets.Train.Concat(sets.Test)) sets.Labels[Path.GetFileName(f)] = "good";
            var film = new List<string> { "0008", "0008", "0009", "0010" };
            var m = Toolbox.MatchFrames(new List<string> { "#1", "#2", "#3" }, film, sets);
            check(m.CoversTrain && m.Files[2] != null && m.Files[2].EndsWith("Top_0009.bmp") && m.Files[0] == null && m.Sets[0] == "train" && m.Labels[1] == "good",
                  "frames #1-#3 are the training set (two recordings of 0008 alike, 0009 by its number)");
            check(!Toolbox.MatchFrames(new List<string> { "#1", "#3" }, film, sets).CoversTrain, "one of two 0008 frames does not cover both 0008 images");
            check(!Toolbox.MatchFrames(new List<string> { "#1", "#2", "#3", "#4" }, film, sets).CoversTrain, "a test frame in the run: not the training run");
            sets.Labels["Top_0008_b.bmp"] = "bad";
            m = Toolbox.MatchFrames(new List<string> { "#1", "#2", "#3" }, film, sets);
            check(!m.CoversTrain && m.Sets[0] == null, "two 0008 images with different labels cannot be told apart: not counted");
            m = Toolbox.MatchFrames(new List<string> { "Top_0008_a", "Top_0008_b", "Top_0009" }, new List<string> { "Top_0008_a", "Top_0008_b", "Top_0009" }, sets);
            check(m.CoversTrain && m.Files.All(f => f != null), "folder frames are labelled with their file names: matched one by one");
        }

        /// <summary>Validator rules: variadic syntax lines ("..." or "…") and the formula length Vision Suite refuses.</summary>
        private static void ValidatorChecks(Action<bool, string> check)
        {
            // LineFromNPoints(Image, Point X 0, ..., [Point X 3, Point Y 3, …, Show]) was capped at 12 arguments
            const string fitSyntax = "Image, Point X 0, Point Y 0, Point X 1, Point X 1, Point Y 1, Point X 2, Point Y 2, [Point X 3, Point Y 3, …, Show]";
            var parsed = Formula.ParseSignature("LineFromNPoints", fitSyntax);
            check(parsed != null && parsed.Max < 0, "a syntax line with '…' takes any number of arguments (LineFromNPoints)");
            var fits = new Sheet(new JsonObject());
            fits.GetOrCreate("A0").Expression = "AcquireImage()";
            fits.GetOrCreate("B2").Expression = "LineFromNPoints($A$0," + string.Join(",", Enumerable.Range(0, 16).Select(k => (100 + k).ToString()).ToArray()) + ",1)";
            fits.GetOrCreate("B3").Expression = "LineFromNPoints($A$0,10,20,30,40,1)";
            fits.GetOrCreate("B4").Expression = "CircleFromNPoints($A$0,10,20,30,40,50,60,1)";
            fits.GetOrCreate("B5").Expression = "Switch(B2,0,1,10,2,20,3,30,4,40)";
            var fitIssues = Formula.ValidateSheet(fits, null, null, null, n => n == "Switch" ? Formula.ParseSignature(n, "FindCase, Default, Case0, Value0, [Case1, Value1, ...]") :
                                                                                n.EndsWith("FromNPoints") ? Formula.ParseSignature(n, fitSyntax) : null);
            check(fitIssues.Count == 0, "LineFromNPoints with 2 or 8 point pairs, CircleFromNPoints with 3 and a long Switch pass" + (fitIssues.Count == 0 ? "" : ": " + string.Join("; ", fitIssues.Select(i => i.ToString()).ToArray())));
            // formula length: a 1683-character formula was refused, shorter forms of it pasted
            Func<int, string> ofLength = n => "1" + string.Concat(Enumerable.Repeat("+1", (n - 1) / 2).ToArray());
            Func<string, string, bool> has = (f, sev) => Formula.PasteCompatibility(f).Any(i => i.Key == sev && i.Value.Contains("characters long"));
            check(has(ofLength(1683), "error") && !has(ofLength(1201), "error") && has(ofLength(1201), "warning") && Formula.PasteCompatibility(ofLength(999)).Count == 0,
                  "formula length: 1683 characters is an error, 1201 a warning, 999 fine");
            check(Formula.LengthHint(ofLength(1201)).Contains("1201 characters") && Formula.LengthHint(ofLength(999)) == "" && Formula.LengthHint("'" + ofLength(1683)) == "",
                  "a refused cell over 1000 characters names its length as the likely cause (text cells and short formulas do not)");
        }

        /// <summary>Layout template: an 'enable' expression gets a helper cell, and {cell:Table/Head/N} follows the table
        /// when the layout grows.</summary>
        private static void EnableAndTableCellChecks(Action<bool, string> check)
        {
            Func<bool, JsonObject> design = grown => (JsonObject)Json.Parse(@"{""title"":""T"",""settings"":[{""name"":""Min"",""value"":5}],
                ""steps"":[{""title"":""S"",""rows"":[{""name"":""Ready"",""formula"":""1""" + (grown ? @",""timed"":true" : "") + @"},
                  {""name"":""Check"",""label"":""Check"",""formula"":""2"",""enable"":""{Ready}&&{Min}"",""note"":""runs when Ready and Min""}]}],
                ""results"":[{""name"":""Pass"",""pass"":true,""formula"":""{Ready}==1""},
                  {""name"":""Fit"",""formula"":""LineFromNPoints($A$0,{cell:Pts/X/0},{cell:Pts/Y/0},{cell:X/1},{cell:Pts/Y/1},1)""}],
                ""tables"":[{""name"":""Pts"",""rows"":3,""columns"":[{""head"":""Found?"",""formula"":""{i}<2""},{""head"":""Ok?"",""formula"":""1""},
                  {""head"":""X"",""formula"":""{i}*10"",""enable"":""{c:Found?}&&{c:Ok?}""},{""head"":""Y"",""formula"":""{i}+0.5"",""enable"":""{c:Found?}""},
                  {""head"":""Z"",""formula"":""{i}+100"",""enable"":true}]}]}");
            try
            {
                var lay = JobLayout.Expand(design(false), 0, 0);
                var cells = lay.Cells.OfType<JsonObject>().ToList();
                Func<string, JsonObject> at = a => cells.LastOrDefault(c => string.Equals(c.Str("cell"), a, StringComparison.OrdinalIgnoreCase));
                Func<string, JsonObject> withFormula = f => cells.FirstOrDefault(c => c.Str("formula") == f);
                // table column X (D): enable = a helper column right of the table (G, after Z in F) holding Found? && Ok?
                var x1 = withFormula("1*10");
                var help = x1 == null ? null : at(x1.Str("enable") ?? "");
                int row = x1 == null ? -1 : int.Parse(x1.Str("cell").Substring(1));
                check(x1 != null && x1.Str("enable") == "G" + row && help != null && help.Str("formula") == "B" + row + "&&C" + row,
                      "a table column's 'enable' expression gets a helper column right of the table: " + (x1 == null ? "X not found" : x1.Str("cell") + " enabled-if " + x1.Str("enable") + " = " + (help == null ? "?" : help.Str("formula"))));
                var y1 = withFormula("1+0.5");
                var z1 = withFormula("1+100");
                check(y1 != null && y1.Str("enable") == "B" + row && cells.Any(c => c.Str("cell") == "G" + (row - 2) && c.Str("text") == "Enable X") &&
                      z1 != null && z1["enable"] is bool && (bool)z1["enable"],
                      "a single-reference enable stays as it is, true stays true, and the helper column has a heading");
                // step row B (D): helper right after its formula (E), note moved to F
                var b = withFormula("2");
                int brow = b == null ? -1 : int.Parse(b.Str("cell").Substring(1));
                var bh = b == null ? null : at(b.Str("enable") ?? "");
                check(b != null && b.Str("enable") == "E" + brow && bh != null && bh.Str("formula") == lay.Names["Ready"] + "&&" + lay.Names["Min"] &&
                      cells.Any(c => c.Str("cell") == "F" + brow && c.Str("text") == "runs when Ready and Min") && lay.EnableHelpers.Contains("E" + brow),
                      "a step row's 'enable' expression gets a helper cell after its formula and the note moves right");
                // {cell:Pts/X/1} = row 1 of column X, absolute; it moves with the table when the SPEED panel grows
                Func<JobLayout.Result, string> fitOf = l => l.Cells.OfType<JsonObject>().First(c => c.Str("name") == "Result_Fit").Str("formula");
                Func<JobLayout.Result, string> xRow1 = l => { var c = l.Cells.OfType<JsonObject>().First(o => o.Str("formula") == "1*10").Str("cell"); return "$" + c[0] + "$" + c.Substring(1); };
                var grown = JobLayout.Expand(design(true), 0, 0);
                check(fitOf(lay).Contains("," + xRow1(lay) + ",") && fitOf(grown).Contains("," + xRow1(grown) + ",") && xRow1(lay) != xRow1(grown),
                      "{cell:Table/Head/N} is row N of the column, and follows the table when the layout grows: " + xRow1(lay) + " -> " + xRow1(grown));
                // the cells build: the enables are cell references the paste accepts, and no circular reference
                var built = JobBuilder.BuildBlank(Json.Obj("cells", lay.Cells), null, null);
                var errors = built.Issues.Where(i => i.Severity == "error").ToList();
                check(errors.Count == 0, "a layout with 'enable' expressions builds without errors" + (errors.Count == 0 ? "" : ": " + string.Join("; ", errors.Select(i => i.ToString()).ToArray())));
                string refusedRef = null;
                try { JobLayout.Expand((JsonObject)Json.Parse(@"{""results"":[{""name"":""R"",""formula"":""{cell:Pts/X/9}""}],""tables"":[{""name"":""Pts"",""rows"":3,""columns"":[{""head"":""X"",""formula"":""1""}]}]}"), 0, 0); }
                catch (ToolException ex) { refusedRef = ex.Message; }
                check(refusedRef != null && refusedRef.Contains("rows 0-2"), "{cell:} past the last row is refused with the table's rows: " + (refusedRef ?? "not refused"));
            }
            catch (Exception ex) { check(false, "layout enable and {cell:} checks: " + ex.Message); }
        }

        /// <summary>Layout template: the operator view (custom_view) places its range settings in its own table, gives each
        /// row an OK / OUT light, hands the build its range, and refuses rows that name no number setting.</summary>
        private static void CustomViewChecks(Action<bool, string> check)
        {
            Func<string, JsonObject> design = view => (JsonObject)Json.Parse(@"{""title"":""PANEL GAUGE  |  width"",
                ""settings"":[{""name"":""Scale"",""type"":""float"",""value"":1},{""name"":""WidthMin"",""type"":""float"",""value"":10,""max"":1000,""unit"":""mm""},
                  {""name"":""WidthMax"",""type"":""float"",""value"":20,""max"":1000,""unit"":""mm""},{""name"":""LogOn"",""type"":""checkbox"",""checked"":true}],
                ""steps"":[{""title"":""S"",""rows"":[{""name"":""W"",""formula"":""15""}]}],
                ""results"":[{""name"":""Pass"",""pass"":true,""formula"":""InRange({Width},{WidthMin},{WidthMax})""},{""name"":""Width"",""formula"":""{W}*{Scale}"",""decimals"":2}],
                ""outputs"":{""data"":{""storage"":""local"",""file"":""t"",""log"":false}},
                ""custom_view"":" + view + "}");
            try
            {
                var lay = JobLayout.Expand(design(@"{""name"":""Gauge"",""rows"":[{""label"":""Width"",""value"":""{Width}"",""min"":""WidthMin"",""max"":""Setting_WidthMax""}]}"), 0, 0);
                var cells = lay.Cells.OfType<JsonObject>().ToList();
                Func<string, JsonObject> named = n => cells.FirstOrDefault(c => c.Str("name") == n);
                var min = named("Setting_WidthMin");
                var max = named("Setting_WidthMax");
                var scale = named("Setting_Scale");
                check(min != null && max != null && scale != null && min.Str("cell").StartsWith("F") && max.Str("cell").StartsWith("G") && scale.Str("cell").StartsWith("I"),
                      "a custom_view's range settings are its own Lowest / Highest boxes (F, G); other settings stay in STEP 1 (I): " +
                      (min == null ? "-" : min.Str("cell")) + " " + (max == null ? "-" : max.Str("cell")) + " " + (scale == null ? "-" : scale.Str("cell")));
                int vr = min == null ? -1 : int.Parse(min.Str("cell").Substring(1));
                var light = cells.FirstOrDefault(c => c.Str("cell") == "I" + vr);
                check(light != null && light.Str("formula") == "Status(InRange(E" + vr + ",F" + vr + ",G" + vr + "),\"OK\",\"OUT\",\"\",65280,16711680,16776960)",
                      "each view row has an OK / OUT light on its value and range: " + (light == null ? "none" : light.Str("formula")));
                var cv = lay.CustomView;
                check(cv != null && cv.Str("name") == "Gauge" && cv.Str("range") == "B" + (vr - 2) + ":I" + (vr + 1) && cv.Bool("show_by_default") && cv.Bool("show_image"),
                      "the view's block (title, headings, rows, result) is the range the build sets: " + (cv == null ? "none" : Json.Write(cv)));
                check(cells.Any(c => c.Str("cell") == "B" + (vr - 2) && c.Str("text") == "PANEL GAUGE"), "the view's title is the layout title's first part");
                var log = named("Setting_LogData");
                check(log != null && log["state"] is JsonObject && ((JsonObject)log["state"]).Str("base64") == Convert.ToBase64String(ControlStates.CheckBox("Log", false)),
                      "outputs.data log: false builds the 'Log a line' box unticked");
                var notes = new List<string>();
                var expanded = JobLayout.ExpandDesign(Json.Obj("layout", design(@"{""rows"":[{""label"":""Width"",""value"":""Width"",""min"":""WidthMin""}]}")), 0, 0, notes);
                var carried = expanded.Obj("custom_view");
                check(carried != null && carried.Str("name") == "Operator view" && Toolbox.CustomViewOf(expanded).Str("range") == carried.Str("range"),
                      "the expanded design carries the view to the build (default name 'Operator view')");
                string refused = null;
                try { JobLayout.Expand(design(@"{""rows"":[{""label"":""Width"",""value"":""{Width}"",""min"":""LogOn""}]}"), 0, 0); }
                catch (ToolException ex) { refused = ex.Message; }
                check(refused != null && refused.Contains("range box is a number setting"), "a view row's range must be a number setting: " + (refused ?? "not refused"));
                refused = null;
                try { Toolbox.CustomViewOf(Json.Obj("custom_view", Json.Obj("range", "I17:B11"))); }
                catch (ToolException ex) { refused = ex.Message; }
                check(refused != null, "custom_view.range must run from its top-left to its bottom-right cell");
                var saved = (JsonObject)Json.Parse(@"{""JobSettings"":{""customViewList"":[{""name"":""Panel Gauge"",""left"":1,""top"":11,""right"":8,""bottom"":17,""showByDefault"":true}]}}");
                var views = VisionSuiteImport.SavedCustomViews(saved);
                check(views.Count == 1 && views[0] == "Panel Gauge B11:I17 (shown by default)", "a saved job's custom view reads back as its cell block: " + string.Join(", ", views.ToArray()));
            }
            catch (Exception ex) { check(false, "custom view checks: " + ex.Message); }
        }

        /// <summary>What the housekeeping removes and keeps, in a scratch folder (never this PC's own AppData or temp).</summary>
        private static void HousekeepingChecks(Action<bool, string> check)
        {
            var dir = Path.Combine(Path.GetTempPath(), "isvs-housekeeping-check-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Func<string, int, string> folder = (name, daysOld) =>
                {
                    var d = Path.Combine(dir, name);
                    Directory.CreateDirectory(d);
                    File.WriteAllText(Path.Combine(d, "x.txt"), "x");
                    Directory.SetCreationTime(d, DateTime.Now.AddDays(-daysOld));
                    Directory.SetLastWriteTime(d, DateTime.Now.AddDays(-daysOld));
                    return d;
                };
                // test temp folders: older than a day go, a running test's and anything else stay
                folder("isvs-plan-replay-old", 2); folder("isvs-plan-replay-new", 0); folder("other-old", 2);
                var cfg = Path.Combine(dir, "isvs-plan-selftest-config.json");
                File.WriteAllText(cfg, "{}");
                File.SetCreationTime(cfg, DateTime.Now.AddDays(-2)); File.SetLastWriteTime(cfg, DateTime.Now.AddDays(-2));
                int removed = Housekeeping.PruneTemp(dir);
                check(removed == 2 && !Directory.Exists(Path.Combine(dir, "isvs-plan-replay-old")) && !File.Exists(cfg) &&
                      Directory.Exists(Path.Combine(dir, "isvs-plan-replay-new")) && Directory.Exists(Path.Combine(dir, "other-old")),
                      "housekeeping: test temp folders older than a day go, newer ones and others stay");
                // playback folders: unused for 14 days go (the images are elsewhere), recent ones and the one in use stay
                var pb = Path.Combine(dir, "playback");
                folder(@"playback\Job-images", Housekeeping.PlaybackDays + 1); folder(@"playback\Job-train", 1); var inUse = folder(@"playback\Job-test", 30);
                removed = Housekeeping.PrunePlayback(Housekeeping.PlaybackDays, inUse, pb);
                check(removed == 1 && !Directory.Exists(Path.Combine(pb, "Job-images")) && Directory.Exists(Path.Combine(pb, "Job-train")) && Directory.Exists(inUse),
                      "housekeeping: playback folders unused for " + Housekeeping.PlaybackDays + " days go, recent ones and the one in use stay");
                // program copies an update left: one nothing uses goes, one still open (running) stays
                var copies = Path.Combine(dir, "program");
                Directory.CreateDirectory(copies);
                File.WriteAllText(Path.Combine(copies, "isvs-mcp.exe"), "x");
                File.WriteAllText(Path.Combine(copies, "isvs-mcp.exe.old-20261013-154002"), "x");
                var running = Path.Combine(copies, "isvs-mcp.exe.old-20261014-152317");
                File.WriteAllText(running, "x");
                using (new FileStream(running, FileMode.Open, FileAccess.Read, FileShare.Read)) removed = Housekeeping.PruneOldCopies(copies);
                check(removed == 1 && File.Exists(running) && File.Exists(Path.Combine(copies, "isvs-mcp.exe")),
                      "housekeeping: an old program copy nothing runs goes; a running one and the program stay");
            }
            catch (Exception ex) { check(false, "housekeeping checks: " + ex.Message); }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        /// <summary>The project, its job folders and image sets, in a scratch folder: a job chosen in a new project brings
        /// its job folder, images not like the camera's are found, images added later are named, a job's version is read
        /// without loading the job, and a design in Claude's scratchpad may be read.</summary>
        private static void ImageSetChecks(Action<bool, string> check)
        {
            // workspace_setup choose project_folder + job_file: the job's folder, when it is a job folder of that project
            check(JobFolders.FolderOfJob(@"C:\Acc\Feeder\Cap-Check-Claude-1020-1206\Cap-Check.jobx", @"C:\Acc\Feeder") == @"C:\Acc\Feeder\Cap-Check-Claude-1020-1206" &&
                  JobFolders.FolderOfJob(@"C:\Acc\Feeder\Cap-Check.jobx", @"C:\Acc\Feeder") == null &&
                  JobFolders.FolderOfJob(@"C:\Acc\Other\Cap-Check-Claude-1020-1206\Cap-Check.jobx", @"C:\Acc\Feeder") == null &&
                  JobFolders.FolderOfJob("?", @"C:\Acc\Feeder") == null,
                  "a job in a job folder of the chosen project brings that job folder; a customer job or another project's does not");
            var dir = Path.Combine(Path.GetTempPath(), "isvs-sets-check-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string scratch = null;
            bool madeScratchRoot = false;
            try
            {
                Directory.CreateDirectory(dir);
                // four mono camera images, a colour phone photo and a file that is no image
                Func<string, int, int, bool, string> image = (name, w, h, colour) =>
                {
                    var p = Path.Combine(dir, name);
                    using (var b = new System.Drawing.Bitmap(w, h, colour ? System.Drawing.Imaging.PixelFormat.Format24bppRgb : System.Drawing.Imaging.PixelFormat.Format8bppIndexed))
                    {
                        if (!colour)
                        {
                            var pal = b.Palette;
                            for (int i = 0; i < 256; i++) pal.Entries[i] = System.Drawing.Color.FromArgb(i, i, i);
                            b.Palette = pal;
                        }
                        b.Save(p, colour ? System.Drawing.Imaging.ImageFormat.Jpeg : System.Drawing.Imaging.ImageFormat.Bmp);
                    }
                    return p;
                };
                var mono = Enumerable.Range(1, 4).Select(i => image("cap_" + i + ".bmp", 40, 30, false)).ToList();
                var photo = image("IMG_0001.jpeg", 30, 40, true);
                var broken = Path.Combine(dir, "broken.png");
                File.WriteAllText(broken, "not an image");
                var files = Setup.ImageFiles(dir);
                JobFolders.ImageKind camera;
                var odd = JobFolders.OddImages(files, out camera);
                check(files.Count == 6 && camera != null && camera.Describe() == "40x30 mono" && odd.Count == 2 && odd.ContainsKey(photo) && odd[photo].StartsWith("30x40 colour, not like the camera images (40x30 mono)") &&
                      odd.ContainsKey(broken) && !odd.ContainsKey(mono[0]),
                      "image_sets create: a phone photo and an unreadable file are not like the camera images: " + string.Join("; ", odd.Select(kv => Path.GetFileName(kv.Key) + " = " + kv.Value).ToArray()));
                JobFolders.ImageKind none;
                check(JobFolders.OddImages(new List<string> { mono[0], mono[1], photo, photo }, out none).Count == 0 && none == null, "no kind holds more than half the images: nothing is odd");
                // images.json keeps what was left out, and names images added later (and gone ones)
                var job = Path.Combine(dir, "Cap-Check-Claude-1020-1206");
                var s = new JobFolders.ImageSets { Folder = job, Source = dir, Train = new List<string> { mono[0], mono[1] }, Test = new List<string> { mono[2] } };
                s.Excluded[s.Key(photo)] = odd[photo];
                s.Excluded[s.Key(broken)] = "left out by the user";
                JobFolders.Save(s);
                var back = JobFolders.Load(job);
                var fresh = back == null ? null : back.NotListed(Setup.ImageFiles(dir));
                check(back != null && back.Excluded.Count == 2 && back.Excluded.ContainsKey("IMG_0001.jpeg") && fresh != null && fresh.Count == 1 && fresh[0] == mono[3] && back.Gone().Count == 0,
                      "images.json keeps the left-out images; an image added later is named as new: " + (fresh == null ? "(no sets)" : string.Join(", ", fresh.Select(Path.GetFileName).ToArray())));
                File.Delete(mono[1]);
                check(back != null && back.Gone().Count == 1, "an image of the sets deleted since is named as gone");
                // the version that saved a job, read from Job.json alone
                var jobx = Path.Combine(dir, "v.jobx");
                File.WriteAllBytes(jobx, Tar.Write(new[] { new TarEntry("data/big", new byte[1300]), new TarEntry("Job.json", Encoding.UTF8.GetBytes("{\"Metadata\":{\"FirmwareVersion\":\"26.2.0\"}}")) }));
                var manifest = JobArchive.ReadManifest(jobx);
                check(manifest != null && manifest.Obj("Metadata").Str("FirmwareVersion") == "26.2.0" && Tar.ReadEntry(jobx, "Inspection.json") == null && JobArchive.ReadManifest(broken) == null,
                      "a job's firmware version is read from its Job.json without loading the rest");
                // a design in Claude's scratchpad is read; other files outside the workspace folders are not
                var root = Config.ScratchRoots().First();
                madeScratchRoot = !Directory.Exists(root);
                scratch = Path.Combine(root, "isvs-sets-check-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(scratch);
                var design = Path.Combine(scratch, "Cap-Check.design.json");
                File.WriteAllText(design, "{}");
                File.WriteAllText(Path.Combine(scratch, "notes.txt"), "x");
                var outside = Path.Combine(dir, "Cap-Check.design.json");
                File.WriteAllText(outside, "{}");
                check(Config.ScratchDesign(design) == Path.GetFullPath(design) && Config.ScratchDesign(Path.Combine(scratch, "notes.txt")) == null &&
                      Config.ScratchDesign(outside) == null && Config.ScratchDesign("Cap-Check.design.json") == null && Config.ScratchDesign(Path.Combine(scratch, "missing.json")) == null,
                      "spec_file: a .json design in Claude's scratchpad is readable; other files and places are not");
            }
            catch (Exception ex) { check(false, "image set checks: " + ex.GetType().Name + ": " + ex.Message); }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
                if (scratch != null) try { Directory.Delete(scratch, true); } catch (Exception) { }
                if (madeScratchRoot) try { Directory.Delete(Config.ScratchRoots().First()); } catch (Exception) { }
            }
        }

        private static int SelfTest(string[] paths)
        {
            // the bench needs no jobs and no Vision Suite: it runs on its own
            if (paths.Length >= 1 && string.Equals(paths[0], "bench", StringComparison.OrdinalIgnoreCase))
                return BenchSelfTest.Run(paths.Length > 1 ? paths[1] : null, ImageTools.LoadGray);
            var controlFails = ControlStates.SelfTest();
            foreach (var f in controlFails) Console.WriteLine("CONTROL STATE FAIL " + f);
            Console.WriteLine("Control states (checkbox, button, list, regions): " + (controlFails.Count == 0 ? "match Vision Suite byte for byte" : controlFails.Count + " failed"));
            if (controlFails.Count > 0) return 1;
            var trainFails = EdgeAiTraining.SelfTest();
            foreach (var f in trainFails) Console.WriteLine("EDGE AI TRAINING FAIL " + f);
            Console.WriteLine("Edge AI training (class rows, Collect Samples switch, classes from the labels, test log rows): " + (trainFails.Count == 0 ? "ok" : trainFails.Count + " failed"));
            if (trainFails.Count > 0) return 1;
            var pasteFails = VisionSuiteImport.PasteSelfTest();
            foreach (var f in pasteFails) Console.WriteLine("PASTE RULE FAIL " + f);
            Console.WriteLine("Paste and build rules (row bands, Edge AI tools on their own, the landed check, missing cells, save names and waits, licence errors): " +
                              (pasteFails.Count == 0 ? "ok" : pasteFails.Count + " failed"));
            if (pasteFails.Count > 0) return 1;
            if (paths.Length == 1 && string.Equals(paths[0], "knowledge", StringComparison.OrdinalIgnoreCase)) return KnowledgeSelfTest();
            if (paths.Length == 1 && string.Equals(paths[0], "rules", StringComparison.OrdinalIgnoreCase)) return RulesSelfTest();
            if (paths.Length >= 1 && string.Equals(paths[0], "plans", StringComparison.OrdinalIgnoreCase)) return PlansSelfTest(paths.Length > 1 ? paths[1] : null);
            if (paths.Length == 1 && string.Equals(paths[0], "dashboard", StringComparison.OrdinalIgnoreCase)) return DashboardSelfTest.Run(CreateToolbox());
            if (paths.Length == 1 && string.Equals(paths[0], "waits", StringComparison.OrdinalIgnoreCase)) return WaitSelfTest.Run(CreateToolbox());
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

        /// <summary>
        /// The knowledge built into the exe, checked without In-Sight or the user's files (CI runs it): every reference card
        /// loads with a unique id and title, every camera / lens / light data file parses with entries, every isvs:// resource
        /// resolves, the server instructions are short enough for hosts to show in full, and the optics calculator gives the
        /// hand-worked thin-lens answers (FOV = sensor x (WD - f) / f).
        /// </summary>
        private static int KnowledgeSelfTest()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            int checks = 0;
            var fails = new List<string>();
            Action<bool, string> check = (ok, what) =>
            {
                checks++;
                Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
                if (!ok) fails.Add(what);
            };
            Func<List<string>, string> listed = l => l.Count == 0 ? "" : " - " + string.Join(", ", l.Take(10).ToArray()) + (l.Count > 10 ? " ..." : "");
            Func<string, bool> isCamera = id => System.Text.RegularExpressions.Regex.IsMatch(id ?? "", @"^(is\d{4}|l38)$");
            var asm = Assembly.GetExecutingAssembly();
            var names = asm.GetManifestResourceNames();

            // reference cards (docs/reference/*.md)
            var cardFiles = names.Where(n => n.StartsWith("IsvsMcp.reference.", StringComparison.Ordinal) && n.EndsWith(".md", StringComparison.OrdinalIgnoreCase)).ToList();
            var cards = Reference.Cards;
            check(cardFiles.Count > 0 && cards.Count == cardFiles.Count, cards.Count + " of " + cardFiles.Count + " embedded reference cards load");
            check(cards.All(c => !string.IsNullOrWhiteSpace(c.Title) && c.Title != c.Id && c.Sections.Count > 0 && c.Text.Length >= 200),
                "every card has a title and text" + listed(cards.Where(c => string.IsNullOrWhiteSpace(c.Title) || c.Title == c.Id || c.Sections.Count == 0 || c.Text.Length < 200).Select(c => c.Id).ToList()));
            var dupIds = cards.GroupBy(c => c.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            check(dupIds.Count == 0, "card ids are unique" + listed(dupIds));
            var dupTitles = cards.GroupBy(c => (c.Title ?? "").Trim().ToLowerInvariant()).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            check(dupTitles.Count == 0, "card titles are unique" + listed(dupTitles));
            // notes measured in Vision Suite, shown by lookup_function under the function's help page
            Func<string, string, bool> noted = (fn, word) => Reference.FunctionNotes(fn).Any(s => s.Value.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);
            check(noted("FindLine", "arrow") && noted("findline", "clockwise") && noted("FindSegment", "arrow") && noted("InspectEdge", "Repeat Offset") && noted("FindCurve", "+Y") && noted("Caliper", "scoring methods") &&
                  noted("LineFromNPoints", "#ERR") && noted("CircleFromNPoints", "#ERR") && noted("EdgeAIClassify", "PredictedClass") && noted("GetClassLabel", "ranked") &&
                  Reference.FunctionNotes("Sum").Count == 0,
                  "function notes for lookup_function: edge region direction (every edge tool measured), #ERR points in fits, the Edge AI result table");

            // camera / lens / light data (docs/reference/data/*.json)
            var dataFiles = names.Where(n => n.StartsWith("IsvsMcp.refdata.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).ToList();
            check(dataFiles.Count > 0, dataFiles.Count + " reference data files embedded");
            foreach (var n in dataFiles)
            {
                var file = n.Substring("IsvsMcp.refdata.".Length);
                JsonObject o = null;
                string error = null;
                try
                {
                    using (var s = asm.GetManifestResourceStream(n))
                    using (var r = new StreamReader(s, Encoding.UTF8)) o = Json.Parse(r.ReadToEnd()) as JsonObject;
                }
                catch (Exception ex) { error = ex.Message; }
                if (o == null) { check(false, file + " parses" + (error != null ? ": " + error : " (not a JSON object)")); continue; }
                var counts = new[] { "models", "lenses", "lights", "fov_tables" }.Where(k => o.Arr(k) != null && o.Arr(k).Count > 0).Select(k => o.Arr(k).Count + " " + k.Replace('_', ' ')).ToList();
                int models = o.Arr("models") == null ? 0 : o.Arr("models").Count;
                check(counts.Count > 0 && (!isCamera(o.Str("id")) || models > 0), file + ": " + (counts.Count == 0 ? "no entries" : string.Join(", ", counts.ToArray())));
            }
            check(Reference.Cameras.Count > 0 && Reference.Lenses.Count > 0 && Reference.Lights.Count > 0 && Reference.FovTables.Count > 0,
                string.Format(inv, "data loads: {0} camera models, {1} lenses, {2} lights, {3} FOV tables", Reference.Cameras.Count, Reference.Lenses.Count, Reference.Lights.Count, Reference.FovTables.Count));
            var noModels = cards.Where(c => isCamera(c.Id) && !Reference.Cameras.Any(m => m.FamilyId == c.Id)).Select(c => c.Id).ToList();
            check(noModels.Count == 0, "every camera card has camera models in the data" + listed(noModels));

            // MCP resources: every isvs:// resource the server lists resolves (guides embedded, one per card)
            var tb = CreateToolbox();
            var server = new McpServer();
            tb.Register(server);
            Guides.Register(server, tb);
            Func<string, JsonObject, JsonObject> rpc = (method, p) =>
            {
                var resp = server.Handle(Json.Obj("jsonrpc", "2.0", "id", 1, "method", method, "params", p));
                if (resp == null || resp.Obj("result") == null) throw new Exception(resp != null && resp.Obj("error") != null ? resp.Obj("error").Str("message") : "no result");
                return resp.Obj("result");
            };
            var uris = rpc("resources/list", new JsonObject()).Arr("resources").OfType<JsonObject>().Select(r => r.Str("uri") ?? "").Where(u => u.StartsWith("isvs://")).ToList();
            var broken = new List<string>();
            foreach (var u in uris)
            {
                string text = null;
                try
                {
                    var c = rpc("resources/read", Json.Obj("uri", u)).Arr("contents").OfType<JsonObject>().FirstOrDefault();
                    if (c != null) text = c.Str("text");
                }
                catch (Exception) { }
                if (string.IsNullOrWhiteSpace(text) || text.StartsWith("(missing ") || text.Length < 200) broken.Add(u);
            }
            check(uris.Count > 0 && broken.Count == 0, uris.Count + " isvs:// resources resolve" + listed(broken));
            var notListed = cards.Select(c => "isvs://reference/" + c.Id).Where(u => !uris.Contains(u)).ToList();
            check(notListed.Count == 0, "every card is listed as a resource" + listed(notListed));
            var guides = uris.Where(u => u.StartsWith("isvs://guide/")).ToList();
            // embedded docs pages, or text kept in Guides.cs (the workflow guide)
            var notEmbedded = guides.Select(u => u.Substring("isvs://guide/".Length))
                .Where(id => !Guides.GuideInCode(id) && !names.Contains("IsvsMcp.docs." + id + ".md")).ToList();
            check(guides.Count > 0 && notEmbedded.Count == 0, guides.Count + " guides built into the exe" + listed(notEmbedded));

            // server instructions: hosts cut longer text, so the rules and safety notes would never reach the model
            var len = Guides.ServerInstructions.Length;
            check(len <= 1900, "server instructions: " + len.ToString("N0", inv) + " characters (limit 1,900)");

            // a camera named for a verification run: by its name or IP address as Vision Suite's Home page lists it
            {
                var devices = new[] { "IS3805M-01 (192.168.0.20)", "IS2802M-Line2 (192.168.0.21)", "Emulator 3805 (This PC)" };
                string why;
                check(Setup.PickDevice(devices, "192.168.0.20", out why) == devices[0] && Setup.PickDevice(devices, "is2802m line2", out why) == devices[1],
                      "a camera is picked from the device list by IP address or by name (case and spaces ignored)");
                check(Setup.PickDevice(devices, "IS", out why) == null && why != null && why.Contains("fits"), "an ambiguous camera name is refused with the devices it fits: " + why);
                check(Setup.PickDevice(devices, "IS9999", out why) == null && why.Contains("no device"), "an unknown camera is refused with the devices listed: " + why);
                check(Toolbox.DeviceOf("Cap-Check@IS3805M-01") == "IS3805M-01" && !VisionSuiteImport.OnEmulator("Cap-Check@IS3805M-01"),
                      "a job tab on a camera names the camera");
            }

            // optics calculator: golden values worked by hand from the sensor data with FOV = sensor x (WD - f) / f
            Func<JsonObject, string> optics = a =>
            {
                try
                {
                    var r = rpc("tools/call", Json.Obj("name", "optics_calculator", "arguments", a));
                    return string.Join("\n", r.Arr("content").OfType<JsonObject>().Select(c => c.Str("text") ?? "").ToArray());
                }
                catch (Exception ex) { return ex.Message; }
            };
            Func<string, string, int, double, double, bool> near = (text, pattern, group, expected, tol) =>
            {
                var m = System.Text.RegularExpressions.Regex.Match(text, pattern);
                double v;
                return m.Success && double.TryParse(m.Groups[group].Value, System.Globalization.NumberStyles.Float, inv, out v) && Math.Abs(v - expected) <= tol;
            };
            // IS3905M (8.45 x 7.07 mm sensor, 2448 px), 16 mm lens at 300 mm: 8.45 x 284 / 16 = 149.99 x 125.49 mm, 0.0613 mm/px
            var t1 = optics(Json.Obj("camera", "IS3905M", "focal_mm", 16, "working_distance_mm", 300));
            check(near(t1, @"field of view ([0-9.]+) x ([0-9.]+) mm, ([0-9.]+) mm/pixel", 1, 149.99, 0.06) &&
                  near(t1, @"field of view ([0-9.]+) x ([0-9.]+) mm, ([0-9.]+) mm/pixel", 2, 125.49, 0.06) &&
                  near(t1, @"field of view ([0-9.]+) x ([0-9.]+) mm, ([0-9.]+) mm/pixel", 3, 0.0613, 0.0006),
                "optics IS3905M 16 mm at 300 mm: 150 x 125.5 mm, 0.061 mm/pixel" + (t1.Contains("field of view") ? "" : " - " + t1.Split('\n')[0]));
            // IS2802M (5.376 mm wide, 1920 px), 100 mm field at 250 mm: f = 250 x 5.376 / 105.376 = 12.75 mm; a 12 mm lens sees
            // 5.376 x 238 / 12 = 106.6 mm; 100 / 1920 = 0.0521 mm/px
            var t2 = optics(Json.Obj("camera", "IS2802M", "fov_mm", Json.Arr(100), "working_distance_mm", 250));
            check(near(t2, @"Focal length for 100 mm at 250 mm: ([0-9.]+) mm", 1, 12.754, 0.06) &&
                  near(t2, @"12 mm \(FOV ([0-9.]+) mm\)", 1, 106.62, 0.6) &&
                  near(t2, @"Resolution at that field of view: ([0-9.]+) mm/pixel", 1, 0.05208, 0.00006),
                "optics IS2802M 100 mm at 250 mm: 12.8 mm focal length, 12 mm lens sees 107 mm, 0.0521 mm/pixel" + (t2.Contains("Focal length") ? "" : " - " + t2.Split('\n')[0]));
            // IS3801M (4.97 x 3.73 mm, 1440 px), 50 x 40 mm part + 20 % = 60 x 48 mm; the height limits: 48 x 4.97 / 3.73 = 63.96 mm
            // wide, 0.0444 mm/px; a 0.5 mm gauging tolerance = 11.3 px (10+ needed: OK)
            var t3 = optics(Json.Obj("camera", "IS3801M", "part_mm", Json.Arr(50, 40), "margin_pct", 20, "min_feature_mm", 0.5, "application", "gauging"));
            check(near(t3, @"-> ([0-9.]+) x ([0-9.]+) mm on this sensor", 1, 63.957, 0.06) &&
                  near(t3, @"-> ([0-9.]+) x ([0-9.]+) mm on this sensor", 2, 48.0, 0.06) &&
                  near(t3, @"Resolution at that field of view: ([0-9.]+) mm/pixel", 1, 0.044415, 0.00006) &&
                  near(t3, @"= ([0-9.]+) pixels \(gauging.*-> OK", 1, 11.258, 0.06),
                "optics IS3801M 50 x 40 mm part + 20 %: 64 x 48 mm, 0.0444 mm/pixel, 0.5 mm = 11.3 px OK" + (t3.Contains("Resolution") ? "" : " - " + t3.Split('\n')[0]));

            // Edge AI state: a synthetic classifier (samples a, b labelled NG / OK, c unlabelled, a class with no sample)
            // is summarised in one line, and every cell that holds trained data is kept out of a paste
            Func<int, byte[], byte[]> pb = (field, body) => new[] { (byte)((field << 3) | 2), (byte)body.Length }.Concat(body).ToArray();
            Func<string, byte[]> utf = s => Encoding.UTF8.GetBytes(s);
            Func<string, string, byte[]> entry = (id, label) => pb(1, pb(1, utf(id)).Concat(pb(2, pb(1, utf(id)).Concat(label == null ? new byte[0] : pb(2, utf(label))).ToArray())).ToArray());
            Func<byte[], JsonObject> inline = b => Json.Obj("$type", "Byte[]", "sz", JsonNumber.From(b.Length), "base64", Convert.ToBase64String(b));
            var dataset = entry("a", "NG").Concat(entry("b", "OK")).Concat(pb(10, pb(1, utf("NG")))).Concat(pb(10, pb(1, utf("OK")))).Concat(pb(10, pb(1, utf("MAYBE")))).ToArray();
            var edgeState = Json.Obj("0id", "a", "1id", "b", "2id", "c", "0width", JsonNumber.From(282), "0height", JsonNumber.From(211), "num_images", JsonNumber.From(3),
                "classification_dataset_bv", inline(dataset), "common_dataset_bv", inline(entry("c", null)),
                "training_artifact", Json.Obj("$type", "FileRef", "id", "data/0"), "tool_failing_classes", Json.Arr("NG"));
            var edgeCell = Cell.Create("A10", "EdgeAIClassify($A$0,0,0,0,10,10,100,100,0,H10,1,70,2)");
            edgeCell.State = edgeState;
            var summary = edgeCell.StateSummary();
            check(summary == "Edge AI state: 3 samples (2 labelled: NG 1, OK 1, MAYBE 0; 1 unlabelled), 282x211 px each, model data, fails on NG", "Edge AI state in one line: " + summary);
            Func<string, object, bool> holds = (expr, st) => { var c = Cell.Create("B2", expr); c.State = st; return JobBuilder.HoldsTrainedData(c); };
            check(holds("EdgeAIClassify($A$0,0,0,0,10,10,100,100,0,H10,1,70,2)", edgeState) &&
                  holds("EdgeAIClassify($A$0,0,0,0,10,10,100,100,0,H10,1,70,2)", Json.Obj("version", JsonNumber.From(1))) &&
                  holds("ViDiELSegment($A$0,0,0,0,10,10,100,100,0)", Json.Obj("images", Json.Arr())) &&
                  holds("TrainPatMaxPattern($A$0,0,0,0,10,10,50,50)", Json.Obj("$type", "FileRef", "id", "data/1")) &&
                  holds("Foo(A1)", Json.Obj("model", Json.Arr(Json.Obj("$type", "FileRef", "id", "data/2")))) &&
                  holds("Toolchain($A$0,0,0,0,0,0,2448,2048,0,D3,D4,0,0,1)", Json.Obj("id", "efbb21d1")) &&
                  !holds("EdgeAIClassify($A$0,0,0,0,10,10,100,100,0,H10,1,70,2)", new JsonObject()) &&
                  !holds("CheckBox(\"Collect Samples\")", Json.Obj("$type", "Byte[]", "sz", JsonNumber.From(3), "base64", "AAAA")),
                "trained or labelled data is recognised in cell states (nested files, Edge AI datasets, Edge AI tools with state)");

            // a test run first saves unsaved work only over the project's own job file; otherwise it stops
            string proj = @"C:\proj", own = @"C:\proj\Cap-Claude-1013\Cap.jobx", elsewhere = @"C:\other\Cap.jobx";
            Func<bool, string, string, string> act = (same, title, file) => Toolbox.UnsavedWorkAction(same, title, file, @"C:\proj\Cap-Claude-1013", proj);
            var acts = new[]
            {
                act(true, "Cap@IS3800", own), act(false, "Cap@IS3800", own), act(false, "Cap__check@IS3800", own), act(false, "Cap@IS3800", elsewhere),
                act(false, "[Unsaved Job]@IS3800", own), act(false, "Other@IS3800", own), act(false, "Cap_backup_20261013-0808@IS3800", own), act(false, "", own),
                act(false, "Cap__v2@IS3800", own), act(false, "Cap*@IS3800", own),
                // a job file only found by its name (not job_file, not the job Claude works on) is never saved over
                Toolbox.UnsavedWorkAction(false, "Cap@IS3800", own, null, null)
            };
            check(string.Join(",", acts) == "same,save,save,stop,other,other,other,other,other,save,stop", "unsaved work before a run: " + string.Join(", ", acts));
            // the open job is backed up next to its own file (another project's job in that project), also when an older
            // version's check copy renamed its tab; only a job with no file goes to the chosen job's folder
            const string fallback = @"C:\proj\Cap-Claude-1013\Claude-Backups", ringBackups = @"C:\proj\Other\Ring-Claude-1014\Claude-Backups";
            Func<string, string> findRing = n => n == "Ring" ? @"C:\proj\Other\Ring-Claude-1014\Ring.jobx" : null;
            Func<string, string> backupOf = t => VisionSuiteImport.BackupFolderFor(VisionSuiteImport.OpenJobFile(t, findRing), fallback) ?? "(none)";
            var folders = new[]
            {
                backupOf("Ring@PC"), backupOf("Ring_check_20261015-125447_check_20261015-125608*@PC"), backupOf("[Unsaved Job]@PC"), backupOf("Gone@PC"),
                VisionSuiteImport.BackupFolderFor(@"C:\proj\Cap-Claude-1013\Claude-Backups\Cap_backup_20261013-080800.jobx", fallback),
                VisionSuiteImport.BackupFolderFor(@"C:\proj\Cap-Claude-1013\Claude-Runs\Cap__check.jobx", null),
                VisionSuiteImport.BackupFolderFor(null, null) ?? "(none)"
            };
            check(string.Join("|", folders) == string.Join("|", new[] { ringBackups, ringBackups, fallback, fallback, fallback, fallback, "(none)" }),
                  "backup folder of the open job: " + string.Join(", ", folders));
            var jobNames = new[]
            {
                VisionSuiteImport.TabJobName("Ring_check_20261015-125447_check_20261015-125608*@PC"), VisionSuiteImport.TabJobName("[Unsaved Job]@PC"),
                VisionSuiteImport.BaseJobName("Ring_check_20261015-125447_backup_20261015-125611@PC"), VisionSuiteImport.BaseJobName("Cap*@IS3800"),
                VisionSuiteImport.BaseJobName("Cap__img_0012@IS3800"), VisionSuiteImport.BaseJobName("[Unsaved Job]@PC")
            };
            check(string.Join("|", jobNames) == "Ring|[Unsaved Job]|Ring|Cap|Cap|Unsaved Job", "job names from tabs and backups: " + string.Join(", ", jobNames));
            // what counts as unsaved work: a control value or Edge AI samples do, the last text of a FormatString does not
            Func<string, JsonObject> bin = b64 => Json.Obj("$type", "Byte[]", "sz", JsonNumber.From(1), "base64", b64);
            Func<string, string, int, int, string, string, JobArchive> job = (text, box, samples, seen, beadSettings, beadResult) =>
            {
                var sh = new Sheet(new JsonObject());
                sh.GetOrCreate("B2").Expression = "FormatString(\"%d\",A1)"; sh.Get("B2").State = bin(text);
                sh.GetOrCreate("B3").Expression = "CheckBox(\"Collect Samples\")"; sh.Get("B3").State = bin(box);
                sh.GetOrCreate("A10").Expression = "EdgeAIClassify($A$0,0,0,0,10,10,100,100,0,B3,1,70,2)"; sh.Get("A10").State = Json.Obj("num_images", JsonNumber.From(samples));
                sh.GetOrCreate("B4").Expression = "ComputeStats($A$0,B5,0)"; sh.Get("B4").State = Json.Obj("initialized", true, "samples", JsonNumber.From(seen));
                sh.GetOrCreate("B6").Expression = "InspectBead($A$0,B7,176,10)";
                sh.Get("B6").State = Json.Obj("parameters", Json.Obj("$type", "FileRef", "id", beadSettings), "results", Json.Obj("$type", "FileRef", "id", beadResult));
                var j = new JobArchive();
                j.Sheets["Inspection"] = sh;
                return j;
            };
            var j0 = job("AA==", "AA==", 46, 5, "data/p0", "data/r0");
            check(!VisionSuiteImport.SameCells(j0, job("AQ==", "AA==", 46, 5, "data/p0", "data/r0")) &&
                  VisionSuiteImport.SameCells(j0, job("AQ==", "AA==", 46, 6, "data/p0", "data/r1"), true) &&
                  !VisionSuiteImport.SameCells(j0, job("AA==", "AQ==", 46, 5, "data/p0", "data/r0"), true) &&
                  !VisionSuiteImport.SameCells(j0, job("AA==", "AA==", 47, 5, "data/p0", "data/r0"), true) &&
                  !VisionSuiteImport.SameCells(j0, job("AA==", "AA==", 46, 5, "data/p1", "data/r0"), true),
                "unsaved work = formulas, names, control values, settings and trained data, not the last output kept in a state");

            Console.WriteLine("knowledge selftest: " + (checks - fails.Count) + " ok, " + fails.Count + " failed");
            return fails.Count == 0 ? 0 : 1;
        }

        /// <summary>
        /// The application graphs and the plan engine, checked without In-Sight (CI runs it): schema and references, functions,
        /// every starter fragment compiled, the router's golden cases, the plan replays, project memory, a privacy scan,
        /// version discipline and the instructions length (Plans.SelfTest). Test data: tests\plans, or the given folder.
        /// </summary>
        private static int PlansSelfTest(string folder)
        {
            var tb = CreateToolbox();
            // never the user's config or job library: the checks neither depend on nor change this PC's files
            var config = Path.Combine(Path.GetTempPath(), "isvs-plan-selftest-config.json");
            tb.Cfg.ConfigPath = config;
            tb.Cfg.Roots.Clear();
            var server = new McpServer();
            tb.Register(server);
            Guides.Register(server, tb);
            Tasks.WaitForever();
            try { return Plans.SelfTest(folder, server, tb); }
            finally { Housekeeping.RemoveTemp(config); }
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
                case "dump":
                    {
                        // read-only: the controls of every open dialog, or of a named part of the main window (e.g. FilmstripPanel)
                        var main = VisionSuiteUi.MainWindow();
                        int depth = args.Length > 3 ? int.Parse(args[3]) : 8;
                        if (args.Length > 2 && args[2] != "dialogs")
                        {
                            var part = VisionSuiteUi.Locate(main, args[2], required: false);
                            if (part == null) { Console.WriteLine("not found: " + args[2]); break; }
                            foreach (var line in (args.Contains("--rich") ? VisionSuiteUi.DumpRich(part, depth) : VisionSuiteUi.Dump(part, depth))) Console.WriteLine(line);
                        }
                        else
                            foreach (var d in VisionSuiteUi.Dialogs())
                            {
                                Console.WriteLine("=== dialog: " + d.Current.Name + " (" + d.Current.ClassName + ")");
                                foreach (var line in VisionSuiteUi.Dump(d, depth)) Console.WriteLine(line);
                            }
                        break;
                    }
                case "split":
                    {
                        // the image/sheet view: --vs split (state only) or --vs split 1 (press Change Split once)
                        var main = VisionSuiteUi.MainWindow();
                        Console.WriteLine("before: " + VisionSuiteUi.ViewState(main));
                        for (int i = 0, n = args.Length > 2 ? int.Parse(args[2]) : 0; i < n; i++)
                        {
                            VisionSuiteUi.NextSplit(main);
                            Console.WriteLine("after press " + (i + 1) + ": " + VisionSuiteUi.ViewState(main));
                        }
                        break;
                    }
                case "mainpress":
                    {
                        // presses a control of the main window by automation id (e.g. the formula bar's AcceptChanges)
                        var main = VisionSuiteUi.MainWindow();
                        var e = VisionSuiteUi.Locate(main, args[2], required: false, nearOnly: true);
                        if (e == null) { Console.WriteLine("not found: " + args[2]); break; }
                        Console.WriteLine("enabled: " + e.Current.IsEnabled);
                        VisionSuiteUi.Press(e);
                        System.Threading.Thread.Sleep(800);
                        Console.WriteLine("pressed " + args[2]);
                        break;
                    }
                case "dragcells":
                    {
                        // a drag over a block of cells sent as mouse messages, then what the formula bar's cell box shows:
                        // --vs dragcells B18 J25
                        var main = VisionSuiteUi.MainWindow();
                        Console.WriteLine("selected: " + VisionSuiteUi.SelectRange(main, args[2] + ":" + args[3], args.Length > 4 && args[4] == "--picking"));
                        var box = VisionSuiteUi.Locate(main, "PART_EditableTextBox", required: false);
                        object bp;
                        Console.WriteLine("cell box: " + (box != null && box.TryGetCurrentPattern(System.Windows.Automation.ValuePattern.Pattern, out bp) ? ((System.Windows.Automation.ValuePattern)bp).Current.Value : "?"));
                        break;
                    }
                case "clickcell":
                    {
                        // one click on a grid cell sent as mouse messages (a CheckBox control cell toggles): --vs clickcell I7
                        var main = VisionSuiteUi.MainWindow();
                        var display = VisionSuiteUi.Display(main);
                        var cell = VisionSuiteUi.Cell(display, args[2]);
                        object vp;
                        Func<string> val = () => VisionSuiteUi.Cell(display, args[2]).TryGetCurrentPattern(System.Windows.Automation.ValuePattern.Pattern, out vp) ? ((System.Windows.Automation.ValuePattern)vp).Current.Value : "?";
                        Console.WriteLine("before: " + val());
                        VisionSuiteUi.ClickByMessage(display, cell.Current.BoundingRectangle, false);
                        System.Threading.Thread.Sleep(900);
                        Console.WriteLine("after: " + val());
                        break;
                    }
                case "readcells":
                    {
                        // the displayed values of some cells, without focus or files: --vs readcells T4,T5,T6
                        var rcTime = System.Diagnostics.Stopwatch.StartNew();
                        var vals = VisionSuiteUi.ReadCells(VisionSuiteUi.MainWindow(), args[2].Split(','));
                        foreach (var a in args[2].Split(','))
                        {
                            string v;
                            Console.WriteLine(a + " = " + (vals.TryGetValue(CellAddr.Normalize(a), out v) ? "'" + v + "'" : "(not in view)"));
                        }
                        Console.WriteLine("read in " + rcTime.ElapsedMilliseconds + " ms; foreground window is Vision Suite: " + VisionSuiteUi.IsForeground());
                        break;
                    }
                case "setcell":
                    {
                        // sets a grid cell's value through UI Automation (a control cell: number box, checkbox): --vs setcell I7 1
                        var main = VisionSuiteUi.MainWindow();
                        var cell = VisionSuiteUi.Cell(VisionSuiteUi.Display(main), args[2]);
                        object vp;
                        if (!cell.TryGetCurrentPattern(System.Windows.Automation.ValuePattern.Pattern, out vp)) { Console.WriteLine("no value pattern"); break; }
                        var v = (System.Windows.Automation.ValuePattern)vp;
                        Console.WriteLine("before: '" + v.Current.Value + "' read-only " + v.Current.IsReadOnly);
                        try { v.SetValue(args[3]); } catch (Exception ex) { Console.WriteLine("SetValue failed: " + ex.GetType().Name + " " + ex.Message); }
                        System.Threading.Thread.Sleep(700);
                        Console.WriteLine("after: '" + VisionSuiteUi.Cell(VisionSuiteUi.Display(main), args[2]).Current.HelpText + "' value '" +
                                          ((System.Windows.Automation.ValuePattern)VisionSuiteUi.Cell(VisionSuiteUi.Display(main), args[2]).GetCurrentPattern(System.Windows.Automation.ValuePattern.Pattern)).Current.Value + "'");
                        break;
                    }
                case "cell":
                    {
                        // read-only: what a grid cell exposes (patterns, text, where it is on the screen)
                        var main = VisionSuiteUi.MainWindow();
                        var cell = VisionSuiteUi.Cell(VisionSuiteUi.Display(main), args[2]);
                        foreach (var line in VisionSuiteUi.DumpRich(cell, 0)) Console.WriteLine(line);
                        Console.WriteLine("help: " + cell.Current.HelpText + "  rect: " + cell.Current.BoundingRectangle);
                        break;
                    }
                case "selectcell":
                    {
                        // selects a grid cell through UI Automation (no click): --vs selectcell T5
                        VisionSuiteUi.SelectCell(VisionSuiteUi.Display(VisionSuiteUi.MainWindow()), args[2]);
                        Console.WriteLine("selected " + args[2]);
                        break;
                    }
                case "openimage":
                    {
                        // loads an image file with File > Open Image: --vs openimage C:\images\part.png
                        Console.WriteLine(VisionSuiteImport.OpenImage(VisionSuiteUi.MainWindow(), Path.GetFullPath(args[2])));
                        break;
                    }
                case "jobstatus":
                    {
                        // sets the job's Pass/Fail cell in the open job (nothing saved): --vs jobstatus T4 [cell's name]
                        Console.WriteLine(VisionSuiteImport.SetJobStatus(VisionSuiteUi.MainWindow(), CellAddr.Normalize(args[2]), args.Length > 3 ? args[3] : null, null));
                        break;
                    }
                case "dlgbutton":
                    {
                        // presses a button of the first open window by its caption: --vs dlgbutton OK
                        var d = VisionSuiteUi.Dialogs().FirstOrDefault();
                        Console.WriteLine(d == null ? "no window" : VisionSuiteUi.PressButton(d, args[2]) ? "pressed " + args[2] : "not found: " + args[2]);
                        break;
                    }
                case "cvdefault":
                    {
                        // ticks the first listed custom view's default box: --vs cvdefault toggle|click
                        var d = VisionSuiteUi.Dialogs().FirstOrDefault();
                        if (d == null) { Console.WriteLine("no window"); break; }
                        var cb = d.FindFirst(System.Windows.Automation.TreeScope.Descendants, new System.Windows.Automation.AndCondition(
                            new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.CheckBox),
                            new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.NameProperty, "")));
                        if (cb == null) { Console.WriteLine("no box"); break; }
                        object tp;
                        cb.TryGetCurrentPattern(System.Windows.Automation.TogglePattern.Pattern, out tp);
                        var t = (System.Windows.Automation.TogglePattern)tp;
                        Console.WriteLine("before: " + t.Current.ToggleState);
                        if (args[2] == "toggle") t.Toggle();
                        else VisionSuiteUi.ClickByMessage(d, cb.Current.BoundingRectangle, false);
                        System.Threading.Thread.Sleep(700);
                        Console.WriteLine("after: " + t.Current.ToggleState);
                        break;
                    }
                case "togglestates":
                    {
                        // every check box of the open windows with its state (read-only): --vs togglestates
                        foreach (var d in VisionSuiteUi.Dialogs())
                            foreach (System.Windows.Automation.AutomationElement cb in d.FindAll(System.Windows.Automation.TreeScope.Descendants,
                                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.CheckBox)))
                            {
                                object tp;
                                var st = cb.TryGetCurrentPattern(System.Windows.Automation.TogglePattern.Pattern, out tp) ? ((System.Windows.Automation.TogglePattern)tp).Current.ToggleState.ToString() : "?";
                                var parent = System.Windows.Automation.TreeWalker.ControlViewWalker.GetParent(cb);
                                Console.WriteLine("'" + cb.Current.Name + "' in " + (parent == null ? "" : parent.Current.ClassName + " '" + parent.Current.Name + "'") + ": " + st +
                                                  " help='" + cb.Current.HelpText + "' tip='" + cb.Current.ItemStatus + "'");
                            }
                        break;
                    }
                case "customview":
                    {
                        // sets a Custom View of the open job (nothing saved): --vs customview B18:J25 "Operator view" [image 1|0] [graphics 1|0]
                        Console.WriteLine(VisionSuiteImport.SetCustomView(VisionSuiteUi.MainWindow(), args[2], args.Length > 3 ? args[3] : null,
                                                                          args.Length <= 4 || args[4] != "0", args.Length <= 5 || args[5] != "0"));
                        break;
                    }
                case "pastecell":
                    {
                        // pastes one cell into the open job (nothing saved): --vs pastecell B2 "1"
                        var main = VisionSuiteUi.MainWindow();
                        string how;
                        var editorDir = VisionSuiteBridge.ResolveEditorDir(CognexInstall.Detect(Config.Load().PreferredVersion), out how);
                        var c = Cell.Create(CellAddr.Normalize(args[2]), args[3]);
                        VisionSuiteBridge.PutOnClipboard(editorDir, VisionSuiteBridge.BuildCopyBuffer(new List<Cell> { c }, c.Address), "In-Sight cell " + c.Address);
                        VisionSuiteUi.SelectCell(VisionSuiteUi.Display(main), c.Address);
                        VisionSuiteUi.PasteAtSelection(main);
                        Console.WriteLine("pasted " + c.Address + " = " + args[3]);
                        break;
                    }
                case "sheet":
                    {
                        // opens a cell's property sheet (double-click) unless one is open, picks a tab, prints its controls
                        // and leaves it open: --vs sheet D18 [Train] [depth]
                        var main = VisionSuiteUi.MainWindow();
                        var w = VisionSuiteUi.OpenPropertySheet(main, args[2]);
                        if (args.Length > 3 && args[3] != "-")
                        {
                            var tab = w.FindFirst(System.Windows.Automation.TreeScope.Descendants, new System.Windows.Automation.AndCondition(
                                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.TabItem),
                                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.NameProperty, args[3])));
                            object tp;
                            if (tab != null && tab.TryGetCurrentPattern(System.Windows.Automation.SelectionItemPattern.Pattern, out tp)) { ((System.Windows.Automation.SelectionItemPattern)tp).Select(); System.Threading.Thread.Sleep(600); }
                            else Console.WriteLine("(no tab '" + args[3] + "')");
                        }
                        foreach (var line in VisionSuiteUi.DumpRich(w, args.Length > 4 ? int.Parse(args[4]) : 14)) Console.WriteLine(line);
                        break;
                    }
                case "dlgset":
                case "dlgpress":
                    {
                        // sets the value of / presses a control (automation id) in any open Vision Suite window. A press takes
                        // only a button: in a file dialog the items view numbers its entries 0, 1, 2 ..., so id "1" (Save) or
                        // "2" (Cancel) can be a folder, and pressing it opened the folder instead
                        System.Windows.Automation.AutomationElement target = null;
                        System.Windows.Automation.Condition cond = new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.AutomationIdProperty, args[2]);
                        if (cmd == "dlgpress")
                            cond = new System.Windows.Automation.AndCondition(cond, new System.Windows.Automation.OrCondition(
                                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.Button),
                                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ClassNameProperty, "Button")));
                        foreach (var d in VisionSuiteUi.Dialogs())
                        {
                            // the window's own controls first: a walk of a file dialog's whole tree crawls in OneDrive folders
                            target = d.FindFirst(System.Windows.Automation.TreeScope.Children, cond) ?? d.FindFirst(System.Windows.Automation.TreeScope.Descendants, cond);
                            if (target != null) break;
                        }
                        if (target == null) { Console.WriteLine("not found: " + args[2]); break; }
                        object pp;
                        if (cmd == "dlgset")
                        {
                            if (!target.TryGetCurrentPattern(System.Windows.Automation.ValuePattern.Pattern, out pp)) { Console.WriteLine("no value pattern"); break; }
                            ((System.Windows.Automation.ValuePattern)pp).SetValue(args[3]);
                            System.Threading.Thread.Sleep(300);
                            Console.WriteLine("set " + args[2] + " = '" + ((System.Windows.Automation.ValuePattern)pp).Current.Value + "'");
                        }
                        else
                        {
                            if (!target.Current.IsEnabled) { Console.WriteLine("disabled: " + args[2]); break; }
                            if (!target.TryGetCurrentPattern(System.Windows.Automation.InvokePattern.Pattern, out pp)) { Console.WriteLine("no invoke pattern"); break; }
                            ((System.Windows.Automation.InvokePattern)pp).Invoke();
                            System.Threading.Thread.Sleep(800);
                            Console.WriteLine("pressed " + args[2]);
                        }
                        break;
                    }
                case "sheetpress":
                    {
                        // presses a control of the open property sheet (automation id or name), then prints the sheet and any new
                        // window: --vs sheetpress ClassifyControl_AddClass [depth]
                        var w = VisionSuiteUi.OpenPropertySheetWindow();
                        if (w == null) { Console.WriteLine("no property sheet is open"); break; }
                        var before = VisionSuiteUi.Dialogs().Select(d => d.Current.NativeWindowHandle).ToList();
                        var target = w.FindFirst(System.Windows.Automation.TreeScope.Descendants, new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.AutomationIdProperty, args[2])) ??
                                     w.FindFirst(System.Windows.Automation.TreeScope.Descendants, new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.NameProperty, args[2]));
                        if (target == null) { Console.WriteLine("not found: " + args[2]); break; }
                        object pp;
                        if (target.TryGetCurrentPattern(System.Windows.Automation.InvokePattern.Pattern, out pp)) ((System.Windows.Automation.InvokePattern)pp).Invoke();
                        else if (target.TryGetCurrentPattern(System.Windows.Automation.SelectionItemPattern.Pattern, out pp)) ((System.Windows.Automation.SelectionItemPattern)pp).Select();
                        else if (target.TryGetCurrentPattern(System.Windows.Automation.TogglePattern.Pattern, out pp)) ((System.Windows.Automation.TogglePattern)pp).Toggle();
                        else if (target.TryGetCurrentPattern(System.Windows.Automation.ExpandCollapsePattern.Pattern, out pp)) ((System.Windows.Automation.ExpandCollapsePattern)pp).Expand();
                        else { Console.WriteLine("cannot press " + args[2]); break; }
                        System.Threading.Thread.Sleep(1200);
                        int depth = args.Length > 3 ? int.Parse(args[3]) : 22;
                        foreach (var d in VisionSuiteUi.Dialogs().Where(d => !before.Contains(d.Current.NativeWindowHandle)))
                        {
                            Console.WriteLine("=== new window: " + d.Current.Name);
                            foreach (var line in VisionSuiteUi.DumpRich(d, depth)) Console.WriteLine(line);
                        }
                        Console.WriteLine("=== property sheet");
                        foreach (var line in VisionSuiteUi.DumpRich(w, depth)) Console.WriteLine(line);
                        break;
                    }
                case "menuitem":
                    {
                        // invokes a menu item by its automation id: --vs menuitem View Menu_SnippetsPanel
                        VisionSuiteImport.InvokeMenuItem(VisionSuiteUi.MainWindow(), args[2], args[3]);
                        Console.WriteLine("invoked " + args[2] + " > " + args[3]);
                        break;
                    }
                case "panel":
                    {
                        // brings a docked panel to the front by its title: --vs panel Functions
                        var shown = VisionSuiteUi.ShowPanel(VisionSuiteUi.MainWindow(), args.Length > 2 ? args[2] : "Functions");
                        Console.WriteLine("showing: " + (args.Length > 2 ? args[2] : "Functions") + " " + shown.Current.BoundingRectangle);
                        break;
                    }
                case "acq":
                    {
                        // the Acquisition panel: --vs acq (shows its fields), --vs acq <exposure ms> <gain factor> (sets them)
                        var main = VisionSuiteUi.MainWindow();
                        if (args.Length > 2 && args[2] == "rects")
                        {
                            var dock = VisionSuiteUi.Locate(main, "DockingManager");
                            foreach (System.Windows.Automation.AutomationElement pane in dock.FindAll(System.Windows.Automation.TreeScope.Children, System.Windows.Automation.Condition.TrueCondition))
                            {
                                Console.WriteLine(pane.Current.AutomationId + " " + pane.Current.BoundingRectangle);
                                foreach (System.Windows.Automation.AutomationElement it in pane.FindAll(System.Windows.Automation.TreeScope.Children, System.Windows.Automation.Condition.TrueCondition))
                                    Console.WriteLine("   " + it.Current.Name + " | " + it.Current.ControlType.ProgrammaticName + " | " + it.Current.BoundingRectangle + (it.Current.IsOffscreen ? " offscreen" : ""));
                            }
                            break;
                        }
                        var panel = VisionSuiteUi.AcquisitionPanel(main);
                        if (args.Length > 3)
                            foreach (var line in VisionSuiteUi.SetAcquisition(panel, Json.AsDouble(args[2], double.NaN), Json.AsDouble(args[3], double.NaN))) Console.WriteLine(line);
                        foreach (var line in VisionSuiteUi.DumpRich(panel, args.Length > 4 ? int.Parse(args[4]) : 16).Where(l => l.Contains("Edit") || l.Contains("Text name=") || l.Contains("Spinner") || l.Contains("Value")))
                            Console.WriteLine(line);
                        break;
                    }
                case "filmstrip":
                    {
                        // presses Record/Playback buttons (First, Previous, Next, Last) and reports when the display first
                        // changed (the frame loaded) and when it settled (the job ran and drew its graphics)
                        var main = VisionSuiteUi.MainWindow();
                        Console.WriteLine("frames: " + VisionSuiteImport.FrameNames(main).Count);
                        var tl = Stopwatch.StartNew();
                        for (int k = 0; k < 3; k++) VisionSuiteImport.ImageFingerprint();
                        Console.WriteLine("one look at the display: " + (tl.ElapsedMilliseconds / 3) + " ms");
                        foreach (var b in args.Skip(2))
                        {
                            long f0 = VisionSuiteImport.ImageFingerprint();
                            var t1 = Stopwatch.StartNew();
                            VisionSuiteImport.PressFilmstrip(main, b);
                            long first = -1;
                            while (t1.ElapsedMilliseconds < 15000) { if (VisionSuiteImport.ImageFingerprint() != f0) { first = t1.ElapsedMilliseconds; break; } }
                            bool settled = first >= 0 && VisionSuiteImport.WaitForNewImage(f0, 15000);
                            Console.WriteLine(string.Format("{0,-9} first change {1,5} ms, settled {2,5} ms{3}", b, first, t1.ElapsedMilliseconds, settled ? "" : "  (did not settle)"));
                        }
                        break;
                    }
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
            if (cfg.Roots.Count == 0) Console.WriteLine("  (no workspace folders found - edit the config file and add \"roots\")");
            return 0;
        }
    }
}
