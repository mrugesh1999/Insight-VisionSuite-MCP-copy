using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace IsvsMcp
{
    /// <summary>Shared state and the job/workspace reading tools.</summary>
    public sealed partial class Toolbox
    {
        public readonly Config Cfg;
        public readonly CognexInstall Install;
        public readonly JobLibrary Library;
        private HelpIndex _help;
        public const string ServerVersion = "1.3.0";

        /// <summary>The program file this process runs, as it was at startup. The Claude desktop app keeps a connector running
        /// until it restarts, so an update installed meanwhile only takes effect after a restart.</summary>
        private readonly FileStamp _startedFrom;

        public Toolbox(Config cfg, CognexInstall install)
        {
            _startedFrom = FileStamp.Of(System.Reflection.Assembly.GetExecutingAssembly().Location);
            Cfg = cfg;
            Install = install;
            Library = new JobLibrary(cfg);
            // what survived when the user closes Vision Suite under a running task
            Tasks.CurrentJobFile = () => Cfg.DefaultJob;
        }

        // a reinstall or a downgrade needs the restart too, so not "newer"
        public const string RestartLine = "A different connector version is installed: quit the Claude desktop app from the tray and open it again";

        /// <summary>Path, size and time of a file; null when it does not exist.</summary>
        private sealed class FileStamp
        {
            public string Path;
            public long Size;
            public DateTime Modified;

            public static FileStamp Of(string path)
            {
                try
                {
                    var fi = new FileInfo(path);
                    return fi.Exists ? new FileStamp { Path = fi.FullName, Size = fi.Length, Modified = fi.LastWriteTimeUtc } : null;
                }
                catch (Exception) { return null; }
            }

            public bool SameAs(FileStamp o) { return o != null && o.Size == Size && o.Modified == Modified; }

            public string Local { get { return Modified.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); } }

            public JsonObject ToJson()
            {
                return Json.Obj("path", Path, "size", Size, "modified", Modified.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>The running connector against the one installed now: {running, installed, restartNeeded}, and the restart
        /// line for the user (null when nothing changed). Only file stats, no process start.</summary>
        private JsonObject ConnectorVersions(out string restartNote)
        {
            var running = _startedFrom;
            var now = running == null ? null : FileStamp.Of(running.Path);
            // the file Claude started was replaced (the installer renames a running exe and copies the new one in its place)
            bool replaced = running != null && now != null && !running.SameAs(now);
            bool isInstalled = running != null && string.Equals(running.Path, Path.GetFullPath(Installer.TargetExe), StringComparison.OrdinalIgnoreCase);
            var installed = replaced || isInstalled ? now : FileStamp.Of(Installer.TargetExe);
            // Claude runs another copy (e.g. a build folder) and a newer one was installed since
            bool newer = !replaced && !isInstalled && running != null && installed != null && !running.SameAs(installed) && installed.Modified > running.Modified;
            bool restart = replaced || newer;
            restartNote = !restart ? null : replaced
                ? RestartLine + " (this chat runs the copy from " + running.Local + ", the installed one is from " + installed.Local + ")."
                // another copy: a restart only helps when Claude is set up to start the installed one
                : RestartLine + " (this chat runs " + running.Path + " from " + running.Local + ", the installed " + installed.Path + " is from " +
                  installed.Local + "). If this stays after the restart, Claude starts the other copy: run \"" + installed.Path + "\" --install.";
            var r = new JsonObject();
            var rj = running == null ? new JsonObject() : running.ToJson();
            rj["version"] = ServerVersion;
            r["running"] = rj;
            r["installed"] = installed == null ? null : installed.ToJson();
            r["restartNeeded"] = restart;
            return r;
        }

        public HelpIndex Help
        {
            get
            {
                if (_help == null) _help = HelpIndex.Build(Install.HelpTopicsDir);
                return _help;
            }
        }

        /// <summary>Signature of an In-Sight function from the local help (for argument-count checks).</summary>
        public Formula.Signature DocumentedSignature(string name)
        {
            try { return Help.SignatureOf(name); } catch (Exception) { return null; }
        }

        /// <summary>Spreadsheet functions verified in Vision Suite whose help pages are not titled by the function name
        /// (so the help index misses them) - known even on a PC with no saved jobs to learn from.</summary>
        private static readonly HashSet<string> VerifiedFunctions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Choose", "FormatString", "If", "Sum", "Max", "Min", "Round", "ErrFree", "CountError",
            // AutoFocus getters, named only in the AutoFocus page's text
            "GetAutoFocusDistance", "GetAutoFocusPosition"
        };

        /// <summary>A function the help, the verified list, the pre-26.1 Edge AI names or the user's own jobs know.</summary>
        public bool IsKnownFunction(string name)
        {
            if (VerifiedFunctions.Contains(name) || Formula.LegacyNames.ContainsKey(name) || Help.FunctionNames.Contains(name)) return true;
            return Library.Stat(name) != null;
        }

        public void Register(McpServer server)
        {
            RegisterSetupTools(server);
            server.Tools.Add(new ToolDef
            {
                Name = "get_environment",
                Title = "Environment",
                Description = "Shows the detected Cognex In-Sight installation (Vision Suite, spreadsheet editor/firmware versions, emulators, local help), the workspace folders this connector can read/write, whether a different connector version is installed than the one running, and important notes (e.g. job signing). quick_start gives the same plus what is running and what to do next.",
                InputSchema = S.Object(S.Props()),
                Handler = GetEnvironment
            });
            server.Tools.Add(new ToolDef
            {
                Name = "list_accounts",
                Title = "List accounts / projects",
                Description = "Lists the account (customer/project) folders inside the workspace roots with counts of jobs (.jobx), snippets (.cxdx/.cxd) and images, plus the most recent change. Use it to find a customer's projects.",
                InputSchema = S.Object(S.Props("root", S.Str("Optional workspace root name to restrict to (see get_environment)."))),
                Handler = ListAccounts
            });
            server.Tools.Add(new ToolDef
            {
                Name = "list_files",
                Title = "List project files",
                Description = "Lists jobs, snippets and images under a folder (e.g. 'Accounts/Acme' or an absolute path inside a workspace root). Large image sets are summarised per folder.",
                InputSchema = S.Object(S.Props(
                    "path", S.Str("Folder (absolute, or relative to a workspace root, e.g. 'Acme/UV-Inspect-Job-Files')."),
                    "kind", S.Enum("Filter by file kind (default all).", "all", "jobs", "snippets", "images"),
                    "recursive", S.Bool("Include sub-folders (default true)."),
                    "limit", S.Int("Maximum files listed individually (default 200).", 1, 5000)), "path"),
                Handler = ListFiles
            });
            server.Tools.Add(new ToolDef
            {
                Name = "read_job",
                Title = "Read job / snippet",
                Description = "Decodes an In-Sight .jobx job or .cxdx snippet: camera/firmware metadata, acquisition settings, sheet settings, every cell (formula, name, cached value or error, enable condition, control state) and model data files. Repeated per-part rows are collapsed into one template row unless expand_repeats is true.",
                InputSchema = S.Object(S.Props(
                    "path", S.Str("Path to the .jobx or .cxdx file."),
                    "sections", S.StrArray("Any of: overview, acquisition, settings, cells, errors, data. Default: overview, cells, errors."),
                    "range", S.Str("Only cells in this range, e.g. 'A0:G20' or 'A0:Z9,H30'."),
                    "expand_repeats", S.Bool("Show every row instead of collapsing repeated row patterns (default false)."),
                    "show_styles", S.Bool("Include cell/graphics styles (default false)."),
                    "max_cells", S.Int("Maximum cell lines to print (default 600).", 1, 10000)), "path"),
                Handler = ReadJob
            });
            server.Tools.Add(new ToolDef
            {
                Name = "get_cells",
                Title = "Get raw cells",
                Description = "Returns the complete stored record for specific cells (all 12 fields: expression, enable, cached result, name, control/region state, styles, tag) as JSON. Use when you need exact details such as region state bytes or EditInt min/max/value.",
                InputSchema = S.Object(S.Props(
                    "path", S.Str("Path to the .jobx or .cxdx file."),
                    "cells", S.Str("Cell list/range, e.g. 'A0,H9:J9'."),
                    "sheet", S.Str("Sheet name (default: the first/'Inspection').")), "path", "cells"),
                Handler = GetCells
            });
            server.Tools.Add(new ToolDef
            {
                Name = "search_jobs",
                Title = "Search past jobs",
                Description = "Searches the user's own jobs and snippets in the workspace for formulas or cell names containing text (or matching a regex). Great for finding how a function or technique was used before (e.g. 'ExtractHistogram', 'WriteImageFTP', 'Job.Pass'). Jobs this connector made (Claude-* folders, *-Claude-<date> job folders, __check/__run copies) are left out.",
                InputSchema = S.Object(S.Props(
                    "query", S.Str("Text (case-insensitive) or regular expression."),
                    "regex", S.Bool("Treat query as a regular expression (default false)."),
                    "path", S.Str("Optional folder to restrict the search to."),
                    "limit", S.Int("Maximum matches (default 60).", 1, 1000)), "query"),
                Handler = SearchJobs
            });
            server.Tools.Add(new ToolDef
            {
                Name = "compare_jobs",
                Title = "Compare jobs",
                Description = "Diffs two jobs: metadata, acquisition settings, sheet settings and every added/removed/changed cell.",
                InputSchema = S.Object(S.Props(
                    "a", S.Str("First (older) job path."),
                    "b", S.Str("Second (newer) job path."),
                    "limit", S.Int("Maximum cell differences listed (default 300).", 1, 5000)), "a", "b"),
                Handler = CompareJobs
            });
            server.Tools.Add(new ToolDef
            {
                Name = "validate_job",
                Title = "Validate job",
                Description = "Static checks on an existing job's spreadsheet: syntax, references to empty cells, circular references, unknown functions, argument counts, " +
                              "communications settings (discrete lines for the job's camera, PLC buffers, WriteImage/WriteData codes) and the Job Pass/Fail cell " +
                              "(not set, empty, text or not the pass cell). Also lists cells whose cached result is an error.",
                InputSchema = S.Object(S.Props("path", S.Str("Path to the .jobx file.")), "path"),
                Handler = ValidateJob
            });
            RegisterHelpTools(server);
            RegisterReferenceTools(server);
            RegisterImageTools(server);
            RegisterWriteTools(server);
            RegisterBenchTools(server);
            RegisterPlanTools(server);
            MarkAlwaysLoad(server);
        }

        // ================================================================= environment

        private ToolResult GetEnvironment(JsonObject args)
        {
            var o = new JsonObject();
            string restart;
            var versions = ConnectorVersions(out restart);
            o["server"] = Json.Obj("name", "insight-vision-suite", "version", ServerVersion, "exe", System.Reflection.Assembly.GetExecutingAssembly().Location,
                                   "running", versions["running"], "installed", versions["installed"], "restartNeeded", versions["restartNeeded"]);
            o["config"] = Json.Obj("path", Cfg.ConfigPath, "exists", File.Exists(Cfg.ConfigPath), "preferredVersion", Cfg.PreferredVersion, "projectFolder", Cfg.DefaultProject);
            o["workspaceRoots"] = Cfg.Roots.Select(r => (object)Json.Obj("name", r.Name, "path", r.Path)).ToList();
            o["cognex"] = Install.ToJson();
            o["helpTopicsIndexed"] = Help.Topics.Count;
            o["knownFunctionNamesFromHelp"] = Help.FunctionNames.Count;
            var notes = new List<object>
            {
                "Spreadsheet cells are A0..Z399; A0 is normally AcquireImage(). Expressions are stored without a leading '='; text cells start with an apostrophe.",
                "Jobs are built inside Vision Suite (import_to_vision_suite), which saves and signs them. A .jobx edited by any other program fails its signature check and will not open; this connector never writes or signs .jobx files itself.",
                "Use search_jobs / lookup_function to learn from the user's own past jobs and the installed In-Sight help before writing formulas."
            };
            if (restart != null) notes.Insert(0, restart);
            if (Install.ActiveEditor == null) notes.Add("No In-Sight Vision Suite spreadsheet editor found: function help is unavailable, everything else works.");
            if (Cfg.Roots.Count == 0) notes.Add("No workspace folders configured. Use choose_path (purpose account) or quick_start account_folder, or edit " + Cfg.ConfigPath + ".");
            o["notes"] = notes;
            return new ToolResult().Text(Json.Write(o, true));
        }

        // ================================================================= accounts & files

        private static bool IsCloudOnly(string path)
        {
            try
            {
                var attrs = File.GetAttributes(path);
                return (attrs & FileAttributes.Offline) != 0 || ((int)attrs & 0x00400000) != 0; // RECALL_ON_DATA_ACCESS
            }
            catch (Exception) { return false; }
        }

        private static string Kind(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".jobx" || ext == ".job") return "job";
            if (ext == ".cxdx" || ext == ".cxd") return "snippet";
            if (ImageTools.IsImage(path)) return "image";
            return null;
        }

        private ToolResult ListAccounts(JsonObject args)
        {
            var rootFilter = args.Str("root");
            var sb = new StringBuilder();
            foreach (var root in Cfg.Roots)
            {
                if (rootFilter != null && !string.Equals(root.Name, rootFilter, StringComparison.OrdinalIgnoreCase)) continue;
                sb.AppendLine("## " + root.Name + "  (" + root.Path + ")");
                string[] dirs;
                try { dirs = Directory.GetDirectories(root.Path); } catch (Exception ex) { sb.AppendLine("  cannot read: " + ex.Message); continue; }
                foreach (var d in dirs.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    int jobs = 0, snippets = 0, images = 0;
                    DateTime last = DateTime.MinValue;
                    foreach (var f in JobLibrary.SafeEnumerate(d))
                    {
                        var k = Kind(f);
                        if (k == null) continue;
                        if (k == "job") jobs++; else if (k == "snippet") snippets++; else images++;
                        try { var t = File.GetLastWriteTime(f); if (t > last) last = t; } catch (Exception) { }
                    }
                    sb.Append("- ").Append(Path.GetFileName(d)).Append(": ")
                      .Append(jobs).Append(" job(s), ").Append(snippets).Append(" snippet(s), ").Append(images).Append(" image(s)");
                    if (last > DateTime.MinValue) sb.Append(", last change ").Append(last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    sb.AppendLine();
                }
                sb.AppendLine();
            }
            if (sb.Length == 0) sb.Append("No workspace roots matched. Configured roots: " + string.Join(", ", Cfg.Roots.Select(r => r.Name).ToArray()));
            return new ToolResult().Text(sb.ToString().TrimEnd());
        }

        private ToolResult ListFiles(JsonObject args)
        {
            var dir = Cfg.Resolve(args.Str("path"));
            if (!Directory.Exists(dir)) throw new ToolException("Not a folder: " + Cfg.Display(dir));
            var kind = (args.Str("kind") ?? "all").ToLowerInvariant();
            bool recursive = !args.Has("recursive") || args.Bool("recursive");
            int limit = Json.AsInt(args["limit"] ?? 200, 200);
            IEnumerable<string> files = recursive ? JobLibrary.SafeEnumerate(dir) : SafeFiles(dir);
            var rows = new List<Tuple<string, string, FileInfo>>();
            foreach (var f in files)
            {
                var k = Kind(f);
                if (k == null) continue;
                if (kind != "all" && kind.TrimEnd('s') != k) continue;
                rows.Add(Tuple.Create(k, f, new FileInfo(f)));
            }
            var sb = new StringBuilder();
            sb.AppendLine("Folder: " + Cfg.Display(dir));
            sb.AppendLine(rows.Count(r => r.Item1 == "job") + " job(s), " + rows.Count(r => r.Item1 == "snippet") + " snippet(s), " + rows.Count(r => r.Item1 == "image") + " image(s)");
            sb.AppendLine();
            var nonImages = rows.Where(r => r.Item1 != "image").OrderBy(r => r.Item2, StringComparer.OrdinalIgnoreCase).ToList();
            var images = rows.Where(r => r.Item1 == "image").OrderBy(r => r.Item2, StringComparer.OrdinalIgnoreCase).ToList();
            int shown = 0;
            foreach (var r in nonImages)
            {
                if (shown++ >= limit) break;
                sb.AppendLine(FileLine(r.Item1, r.Item2, r.Item3));
            }
            var byFolder = images.GroupBy(r => Path.GetDirectoryName(r.Item2)).ToList();
            foreach (var g in byFolder)
            {
                var list = g.ToList();
                if (list.Count > 12 || shown >= limit)
                {
                    sb.AppendLine("image set: " + Cfg.Display(g.Key) + "  (" + list.Count + " images, " +
                        string.Join("/", list.Select(x => Path.GetExtension(x.Item2).ToLowerInvariant()).Distinct().ToArray()) +
                        ", e.g. " + Path.GetFileName(list[0].Item2) + " … " + Path.GetFileName(list[list.Count - 1].Item2) + ")");
                    continue;
                }
                foreach (var r in list)
                {
                    if (shown++ >= limit) break;
                    sb.AppendLine(FileLine(r.Item1, r.Item2, r.Item3));
                }
            }
            if (shown > limit) sb.AppendLine("… more files not shown (raise limit or narrow the path)");
            return new ToolResult().Text(sb.ToString().TrimEnd());
        }

        private static IEnumerable<string> SafeFiles(string dir)
        {
            try { return Directory.GetFiles(dir); } catch (Exception) { return new string[0]; }
        }

        private string FileLine(string kind, string path, FileInfo fi)
        {
            string size = fi.Length >= 1 << 20 ? (fi.Length / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB" : (fi.Length / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " KB";
            return string.Format(CultureInfo.InvariantCulture, "{0,-8} {1,9}  {2:yyyy-MM-dd HH:mm}  {3}{4}", kind, size, fi.LastWriteTime, Cfg.Display(path), IsCloudOnly(path) ? "  (OneDrive: online-only)" : "");
        }

        // ================================================================= read job

        private JobArchive LoadArchive(string pathArg)
        {
            var p = Cfg.Resolve(pathArg);
            var ext = Path.GetExtension(p).ToLowerInvariant();
            if (ext == ".job" || ext == ".cxd")
                throw new ToolException(Path.GetFileName(p) + " is a legacy In-Sight Explorer file (binary format). Only In-Sight Vision Suite .jobx jobs and .cxdx snippets can be decoded.");
            if (ext != ".jobx" && ext != ".cxdx") throw new ToolException("Expected a .jobx or .cxdx file: " + Cfg.Display(p));
            try { return JobArchive.Load(p); }
            catch (ToolException) { throw; }
            catch (Exception ex) { throw new ToolException("Could not decode " + Cfg.Display(p) + ": " + ex.Message); }
        }

        private static Sheet PickSheet(JobArchive a, string name)
        {
            if (a.Sheets.Count == 0) throw new ToolException("This file has no spreadsheet (EasyBuilder-only jobs store their tools differently).");
            if (!string.IsNullOrEmpty(name))
            {
                Sheet s;
                if (a.Sheets.TryGetValue(name, out s)) return s;
                throw new ToolException("No sheet '" + name + "'. Sheets: " + string.Join(", ", a.Sheets.Keys.ToArray()));
            }
            Sheet ins;
            return a.Sheets.TryGetValue("Inspection", out ins) ? ins : a.Sheets.Values.First();
        }

        private ToolResult ReadJob(JsonObject args)
        {
            var a = LoadArchive(args.Str("path"));
            var sections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var secArr = args.Arr("sections");
            if (secArr != null) foreach (var s in secArr) sections.Add(Json.AsString(s));
            if (sections.Count == 0) { sections.Add("overview"); sections.Add("cells"); sections.Add("errors"); }
            var range = args.Str("range");
            bool expand = args.Bool("expand_repeats");
            bool styles = args.Bool("show_styles");
            int maxCells = Json.AsInt(args["max_cells"] ?? 600, 600);
            var sb = new StringBuilder();

            if (sections.Contains("overview"))
            {
                sb.AppendLine((a.IsSnippet ? "Snippet: " : "Job: ") + Cfg.Display(a.SourcePath));
                if (a.Manifest != null)
                {
                    var md = a.Manifest.Obj("Metadata") ?? new JsonObject();
                    sb.AppendLine(string.Format("Camera {0} · firmware {1} · job version {2} · {3} job · signature: {4}",
                        md.Str("CameraType", "?"), md.Str("FirmwareVersion", "?"), a.Manifest.Str("JobVersion", "?"), md.Str("JobType", "?"),
                        a.HasSignature ? "present (Cognex-signed)" : "NONE (unsigned)"));
                    var acq = a.Manifest.Obj("AcqSettings");
                    if (acq != null) sb.AppendLine("Acquisition: " + AcqSummary(acq));
                }
                else
                {
                    sb.AppendLine("Snippet range: " + (a.Range ?? "?") + " · signature: " + (a.HasSignature ? "present" : "none"));
                }
                foreach (var kv in a.Sheets) sb.AppendLine("Sheet \"" + kv.Key + "\": " + kv.Value.Summary());
                var data = a.Entries.Where(e => e.Name.StartsWith("data/")).ToList();
                if (data.Count > 0) sb.AppendLine("Model/data files: " + data.Count + " (" + (data.Sum(d => (long)d.Data.Length) / 1024) + " KB)");
                sb.AppendLine();
            }

            if (sections.Contains("acquisition") && a.Manifest != null && a.Manifest.Obj("AcqSettings") != null)
            {
                sb.AppendLine("## Acquisition settings (editable keys; ranges/options from the camera)");
                var acq = a.Manifest.Obj("AcqSettings");
                foreach (var kv in acq)
                {
                    if (kv.Key.EndsWith("Range") || kv.Key.EndsWith("Values") || kv.Key == "$type") continue;
                    var line = kv.Key + " = " + Json.Write(kv.Value);
                    var rng = acq.Arr(kv.Key + "Range");
                    if (rng != null) line += "   range " + Json.Write(rng);
                    var vals = acq.Obj(kv.Key + "Values");
                    if (vals != null) line += "   options " + string.Join(", ", vals.Select(x => x.Key + "=" + Json.AsString(x.Value)).ToArray());
                    sb.AppendLine(line);
                }
                sb.AppendLine();
            }

            if (sections.Contains("settings") && a.Manifest != null)
            {
                sb.AppendLine("## Job settings");
                sb.AppendLine(Json.Write(a.Manifest.Obj("JobSettings"), true));
                foreach (var kv in a.Sheets)
                {
                    sb.AppendLine("## Sheet \"" + kv.Key + "\" settings");
                    foreach (var p in kv.Value.Root)
                        if (p.Key != "cells") sb.AppendLine(p.Key + " = " + Json.Write(p.Value));
                }
                sb.AppendLine();
            }

            foreach (var kv in a.Sheets)
            {
                var cells = kv.Value.Cells.Where(c => CellAddr.InRange(c.Address, range)).ToList();
                if (sections.Contains("cells"))
                {
                    sb.AppendLine("## Cells — sheet \"" + kv.Key + "\"" + (range != null ? " (" + range + ")" : "") + "   format: ADDR [name] [enable] expression → cached value  {state}");
                    AppendCells(sb, cells, expand, styles, maxCells, a.FileData);
                    sb.AppendLine();
                }
                if (sections.Contains("errors"))
                {
                    var errs = cells.Where(c => c.IsError).ToList();
                    if (errs.Count > 0)
                    {
                        sb.AppendLine("## Cells whose last saved result is an error (" + errs.Count + ")");
                        foreach (var g in errs.GroupBy(c => c.ErrorMessage).OrderByDescending(g => g.Count()))
                        {
                            var list = g.ToList();
                            sb.AppendLine("- \"" + g.Key + "\" in " + list.Count + " cell(s): " + string.Join(", ", list.Take(12).Select(c => c.Address).ToArray()) + (list.Count > 12 ? ", …" : ""));
                            sb.AppendLine("    e.g. " + list[0].Address + ": " + Cell.Clip(list[0].Expression, 140));
                        }
                        sb.AppendLine("(Cached results reflect the last image the job ran on before saving; errors may be image-dependent.)");
                        sb.AppendLine();
                    }
                }
            }

            if (sections.Contains("data"))
            {
                sb.AppendLine("## Archive entries");
                var users = new Dictionary<string, string>();
                foreach (var kv in a.Sheets)
                    foreach (var c in kv.Value.Cells)
                    {
                        var ids = new HashSet<string>();
                        JobBuilder.CollectFileRefs(c.State, ids);
                        foreach (var id in ids) users[id] = kv.Key + "!" + c.Address + " " + Cell.Clip(c.Expression, 50);
                    }
                foreach (var e in a.Entries)
                {
                    string u;
                    users.TryGetValue(e.Name, out u);
                    sb.AppendLine("- " + e.Name + "  " + e.Data.Length + " bytes" + (u != null ? "  ← " + u : ""));
                }
            }
            return new ToolResult().Text(sb.ToString().TrimEnd());
        }

        private static string AcqSummary(JsonObject acq)
        {
            var parts = new List<string>();
            parts.Add(acq.Str("numCols", "?") + "x" + acq.Str("numRows", "?"));
            parts.Add("exposure " + acq.Str("exposure", "?") + " ms");
            parts.Add("gain " + acq.Str("gain", "?"));
            var hdr = acq.Obj("hdrModeValues");
            if (hdr != null) parts.Add("HDR " + (hdr.Str(acq.Str("hdrMode", "0")) ?? acq.Str("hdrMode")));
            var trig = acq.Obj("enabledTriggerSourcesValues");
            if (trig != null)
            {
                int mask = (int)acq.Num("enabledTriggerSources");
                var on = trig.Where(kv => { int bit; return int.TryParse(kv.Key, out bit) && (mask & bit) != 0; }).Select(kv => Json.AsString(kv.Value)).ToArray();
                parts.Add("triggers: " + string.Join(", ", on));
            }
            if (acq.Num("delay") != 0) parts.Add("delay " + acq.Str("delay"));
            return string.Join(" · ", parts.ToArray());
        }

        // Rows are "the same pattern" when every cell matches after relative references are
        // expressed as row offsets and integer constants are wildcarded.
        private static string RowSignature(List<Cell> rowCells)
        {
            var sb = new StringBuilder();
            foreach (var c in rowCells.OrderBy(x => x.Col))
            {
                sb.Append(c.Col).Append('=').Append(NormalizeRelative(c.Expression, c.Row)).Append('|')
                  .Append(c.Enable is string ? NormalizeRelative((string)c.Enable, c.Row) : Json.AsString(c.Enable)).Append(';');
            }
            return sb.ToString();
        }

        private static readonly Regex RelRefRx = new Regex(@"(?<![A-Za-z0-9_\.])(\$?)([A-Z]{1,2})(\$?)(\d{1,3})(?![A-Za-z0-9_\(])");
        private static readonly Regex IntOnlyRx = new Regex(@"^-?\d+$");

        private static string NormalizeRelative(string expr, int row)
        {
            if (string.IsNullOrEmpty(expr)) return "";
            if (IntOnlyRx.IsMatch(expr.Trim())) return "#int";
            if (expr.StartsWith("'")) return expr;
            var parts = expr.Split('"');
            for (int k = 0; k < parts.Length; k += 2)
            {
                parts[k] = RelRefRx.Replace(parts[k], m =>
                {
                    if (m.Groups[3].Value == "$") return m.Value;
                    int r = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
                    return m.Groups[1].Value + m.Groups[2].Value + "[r" + (r - row).ToString("+0;-0;+0", CultureInfo.InvariantCulture) + "]";
                });
            }
            return string.Join("\"", parts);
        }

        private static void AppendCells(StringBuilder sb, List<Cell> cells, bool expand, bool styles, int maxCells, Func<string, byte[]> file)
        {
            var rows = cells.GroupBy(c => c.Row).OrderBy(g => g.Key).Select(g => g.OrderBy(c => c.Col).ToList()).ToList();
            int printed = 0, i = 0;
            while (i < rows.Count)
            {
                int j = i + 1;
                if (!expand)
                {
                    var sig = RowSignature(rows[i]);
                    while (j < rows.Count && rows[j][0].Row == rows[j - 1][0].Row + 1 && RowSignature(rows[j]) == sig && rows[i].Count > 1) j++;
                }
                foreach (var c in rows[i])
                {
                    if (printed >= maxCells) { sb.AppendLine("… output truncated at " + maxCells + " cells (use range or max_cells)"); return; }
                    sb.AppendLine(CellLine(c, styles, file));
                    printed++;
                }
                if (j - i > 1)
                {
                    var ints = rows[i].Where(c => IntOnlyRx.IsMatch(c.Expression.Trim())).Select(c => c.Address.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')).ToList();
                    var counters = ints.Count == 0 ? "" : "; column " + string.Join(",", ints.ToArray()) + " holds a counter (" +
                        string.Join(",", Enumerable.Range(i, Math.Min(4, j - i)).Select(r => rows[r].First(c => IntOnlyRx.IsMatch(c.Expression.Trim())).Expression).ToArray()) + ",…)";
                    int errs = 0;
                    for (int r = i + 1; r < j; r++) errs += rows[r].Count(c => c.IsError);
                    sb.AppendLine("   ↳ rows " + rows[i + 1][0].Row + "–" + rows[j - 1][0].Row + " repeat row " + rows[i][0].Row +
                        "'s pattern with relative references shifted (" + (j - i - 1) + " more rows" + counters + ")" +
                        (errs > 0 ? "; " + errs + " of their cells have cached errors" : ""));
                }
                i = j;
            }
        }

        private static string CellLine(Cell c, bool styles, Func<string, byte[]> file)
        {
            var sb = new StringBuilder();
            sb.Append(c.Address.PadRight(5));
            if (c.Name.Length > 0) sb.Append(" [").Append(c.Name).Append(']');
            var en = c.EnableText;
            if (en.Length > 0) sb.Append(" [").Append(en).Append(']');
            sb.Append(' ').Append(c.Expression.Length == 0 ? "(format only)" : c.Expression);
            var res = c.ResultSummary();
            if (res.Length > 0 && !c.IsText) sb.Append("  → ").Append(res);
            var st = c.StateSummary(file);
            if (st.Length > 0) sb.Append("  {").Append(st).Append('}');
            if (styles)
            {
                if (c.Style.Length > 0) sb.Append("  style: ").Append(c.Style);
                if (c.GraphicsStyle.Length > 0) sb.Append("  graphics: ").Append(c.GraphicsStyle);
            }
            return sb.ToString();
        }

        private ToolResult GetCells(JsonObject args)
        {
            var a = LoadArchive(args.Str("path"));
            var sheet = PickSheet(a, args.Str("sheet"));
            var list = new List<object>();
            foreach (var addr in CellAddr.Expand(args.Str("cells") ?? ""))
            {
                var c = sheet.Get(addr);
                if (c == null) { list.Add(Json.Obj("cell", addr, "empty", true)); continue; }
                var o = new JsonObject();
                o["cell"] = c.Address;
                o["expression"] = c.Expression;
                o["enable"] = c.Enable;
                o["name"] = c.Name;
                o["cachedResult"] = c.Result;
                o["state"] = c.State;
                o["cellStyle"] = c.Style;
                o["graphicsStyle"] = c.GraphicsStyle;
                o["tag"] = c.Tag;
                o["reserved"] = c.Raw.Skip(9).ToList();
                o["functions"] = Formula.Calls(c.Expression).Select(x => (object)(x.Name + "/" + x.ArgCount)).ToList();
                o["references"] = Formula.CellRefs(c.Expression).Distinct().Cast<object>().ToList();
                list.Add(o);
            }
            return new ToolResult().Text(Json.Write(list, true));
        }

        // ================================================================= search / compare / validate

        private ToolResult SearchJobs(JsonObject args)
        {
            var q = args.Str("query");
            if (string.IsNullOrEmpty(q)) throw new ToolException("query is required");
            string scope = args.Str("path") == null ? null : Cfg.Resolve(args.Str("path"));
            int limit = Json.AsInt(args["limit"] ?? 60, 60);
            IEnumerable<LibraryCell> hits;
            try { hits = Library.Search(q, scope, args.Bool("regex")).ToList(); }
            catch (ArgumentException ex) { throw new ToolException("Invalid regular expression: " + ex.Message); }
            var all = hits.ToList();
            var sb = new StringBuilder();
            int made = Library.SkippedCount;
            sb.AppendLine(all.Count + " match(es) in " + all.Select(h => h.JobPath).Distinct().Count() + " file(s) (searched the user's " + Library.FileCount + " jobs/snippets" +
                          (made > 0 ? "; " + made + " made by this connector are left out, as they are not proven use" : "") + ")");
            foreach (var g in all.Take(limit).GroupBy(h => h.JobPath))
            {
                sb.AppendLine("## " + Cfg.Display(g.Key));
                foreach (var h in g) sb.AppendLine("  " + h.Address.PadRight(5) + (h.Name.Length > 0 ? " [" + h.Name + "]" : "") + " " + Cell.Clip(h.Expression, 200));
            }
            if (all.Count > limit) sb.AppendLine("… " + (all.Count - limit) + " more (raise limit or narrow path)");
            return new ToolResult().Text(sb.ToString().TrimEnd());
        }

        private ToolResult CompareJobs(JsonObject args)
        {
            var a = LoadArchive(args.Str("a"));
            var b = LoadArchive(args.Str("b"));
            int limit = Json.AsInt(args["limit"] ?? 300, 300);
            var sb = new StringBuilder();
            sb.AppendLine("A: " + Cfg.Display(a.SourcePath));
            sb.AppendLine("B: " + Cfg.Display(b.SourcePath));
            if (a.Manifest != null && b.Manifest != null)
            {
                DiffObject(sb, "metadata", a.Manifest.Obj("Metadata"), b.Manifest.Obj("Metadata"));
                DiffObject(sb, "acquisition", a.Manifest.Obj("AcqSettings"), b.Manifest.Obj("AcqSettings"));
            }
            foreach (var name in a.Sheets.Keys.Union(b.Sheets.Keys))
            {
                Sheet sa, sbb;
                a.Sheets.TryGetValue(name, out sa);
                b.Sheets.TryGetValue(name, out sbb);
                if (sa == null || sbb == null) { sb.AppendLine("sheet " + name + " only in " + (sa == null ? "B" : "A")); continue; }
                var ra = new JsonObject(); foreach (var kv in sa.Root) if (kv.Key != "cells") ra[kv.Key] = kv.Value;
                var rb = new JsonObject(); foreach (var kv in sbb.Root) if (kv.Key != "cells") rb[kv.Key] = kv.Value;
                DiffObject(sb, "sheet " + name, ra, rb);
                var ca = sa.Cells.ToDictionary(c => c.Address, StringComparer.OrdinalIgnoreCase);
                var cb = sbb.Cells.ToDictionary(c => c.Address, StringComparer.OrdinalIgnoreCase);
                var lines = new List<string>();
                foreach (var addr in ca.Keys.Union(cb.Keys, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(x => { int c, r; CellAddr.TryParse(x, out c, out r); return r * 100 + c; }))
                {
                    Cell x, y;
                    ca.TryGetValue(addr, out x);
                    cb.TryGetValue(addr, out y);
                    if (x == null) lines.Add("+ " + addr + " " + y.Expression);
                    else if (y == null) lines.Add("- " + addr + " " + x.Expression);
                    else
                    {
                        var d = new List<string>();
                        if (x.Expression != y.Expression) d.Add(x.Expression + "  ⇒  " + y.Expression);
                        if (x.Name != y.Name) d.Add("name " + x.Name + " ⇒ " + y.Name);
                        if (Json.AsString(x.Enable) != Json.AsString(y.Enable)) d.Add("enable " + Json.AsString(x.Enable) + " ⇒ " + Json.AsString(y.Enable));
                        if (Json.Write(x.State) != Json.Write(y.State)) d.Add("state changed (" + x.StateSummary(a.FileData) + " ⇒ " + y.StateSummary(b.FileData) + ")");
                        if (x.Style != y.Style || x.GraphicsStyle != y.GraphicsStyle) d.Add("style changed");
                        if (d.Count > 0) lines.Add("~ " + addr + " " + string.Join("; ", d.ToArray()));
                    }
                }
                sb.AppendLine("## sheet " + name + ": " + lines.Count + " cell difference(s)");
                foreach (var l in lines.Take(limit)) sb.AppendLine(l);
                if (lines.Count > limit) sb.AppendLine("… " + (lines.Count - limit) + " more");
            }
            return new ToolResult().Text(sb.ToString().TrimEnd());
        }

        private static void DiffObject(StringBuilder sb, string label, JsonObject x, JsonObject y)
        {
            if (x == null && y == null) return;
            x = x ?? new JsonObject(); y = y ?? new JsonObject();
            var diffs = new List<string>();
            foreach (var k in x.Keys.Union(y.Keys))
            {
                var vx = Json.Write(x[k]); var vy = Json.Write(y[k]);
                if (vx != vy) diffs.Add(k + ": " + Cell.Clip(vx, 80) + " ⇒ " + Cell.Clip(vy, 80));
            }
            if (diffs.Count == 0) return;
            sb.AppendLine("## " + label + " differences");
            foreach (var d in diffs) sb.AppendLine("  " + d);
        }

        private ToolResult ValidateJob(JsonObject args)
        {
            var a = LoadArchive(args.Str("path"));
            var sb = new StringBuilder();
            // the job's camera (per-camera discrete I/O checks) and the result queue's watch cell
            var meta = a.Manifest == null ? null : a.Manifest.Obj("Metadata");
            var model = meta == null ? null : meta.Str("CameraType");
            var js = a.Manifest == null ? null : a.Manifest.Obj("JobSettings");
            // a disabled result queue watches nothing, so its stale watch cell is not worth a warning
            var rq = js == null || !js.Bool("sysResultQueueEnabled", true) ? null : js.Obj("sysResultQueueSettings");
            if (a.Sheets.Count == 0) return new ToolResult().Text("This file has no spreadsheet (EasyBuilder-only jobs store their tools differently): nothing to validate.");
            var main = PickSheet(a, null);
            if (Formula.CameraFamily(model) != null) sb.AppendLine("Camera " + model + ": discrete I/O lines are checked against the In-Sight " + Formula.CameraFamily(model) + " help.");
            foreach (var kv in a.Sheets)
            {
                var issues = Formula.ValidateSheet(kv.Value, IsKnownFunction, Library.ObservedArity, null, DocumentedSignature, model);
                if (!a.IsSnippet && kv.Value == main)
                {
                    bool watched = rq != null && string.Equals(rq.Str("watchCellSheet") ?? kv.Key, kv.Key, StringComparison.OrdinalIgnoreCase);
                    issues.AddRange(Formula.PassFailIssues(kv.Value, watched ? rq.Str("watchCell") : null));
                }
                sb.AppendLine("## Sheet \"" + kv.Key + "\": " + issues.Count(i => i.Severity == "error") + " error(s), " + issues.Count(i => i.Severity == "warning") + " warning(s)");
                foreach (var i in issues.OrderBy(i => i.Severity).Take(300)) sb.AppendLine(i.ToString());
                var cached = kv.Value.Cells.Where(c => c.IsError).ToList();
                if (cached.Count > 0)
                    sb.AppendLine("Cached runtime errors from the last saved run: " + cached.Count + " cell(s), e.g. " +
                        string.Join("; ", cached.Take(5).Select(c => c.Address + " " + c.ErrorMessage).ToArray()));
            }
            return new ToolResult().Text(sb.ToString().TrimEnd());
        }
    }
}
