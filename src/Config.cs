using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    public sealed class WorkspaceRoot
    {
        public string Name;
        public string Path;
    }

    /// <summary>
    /// Per-user settings. Stored in %APPDATA%\ISVS-MCP\config.json (override with ISVS_MCP_CONFIG).
    /// ISVS_MCP_ROOTS (semicolon-separated folders) adds workspace roots without editing the file.
    /// </summary>
    public sealed class Config
    {
        public List<WorkspaceRoot> Roots = new List<WorkspaceRoot>();
        public string PreferredVersion = "26.2.0";
        public string ConfigPath;
        /// <summary>Quick-start choices remembered between conversations (camera model, job, images, account folder).</summary>
        public string DefaultModel, DefaultJob, DefaultImages, DefaultProject;
        /// <summary>The folder Claude made for the job it is building (&lt;project&gt;\&lt;Name&gt;-Claude-&lt;MMdd-HHmm&gt;), if any.</summary>
        public string JobFolder;
        /// <summary>Project folders and camera models used before, newest first: offered as one-click suggestions,
        /// never chosen automatically.</summary>
        public List<string> RecentProjects = new List<string>(), RecentModels = new List<string>();
        /// <summary>Folders of manuals, datasheets and catalogues for the reference library (default: "Helpful Resources" in Documents).</summary>
        public List<string> ReferenceFolders = new List<string>();

        public static void PushRecent(List<string> list, string value, int max)
        {
            if (string.IsNullOrEmpty(value)) return;
            list.RemoveAll(x => string.Equals(x, value, StringComparison.OrdinalIgnoreCase));
            list.Insert(0, value);
            while (list.Count > max) list.RemoveAt(list.Count - 1);
        }

        public static string DefaultConfigPath
        {
            get
            {
                var env = Environment.GetEnvironmentVariable("ISVS_MCP_CONFIG");
                if (!string.IsNullOrEmpty(env)) return env;
                return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ISVS-MCP", "config.json");
            }
        }

        public static Config Load()
        {
            var cfg = new Config { ConfigPath = DefaultConfigPath };
            if (File.Exists(cfg.ConfigPath))
            {
                try
                {
                    var o = Json.Parse(File.ReadAllBytes(cfg.ConfigPath)) as JsonObject;
                    if (o != null)
                    {
                        var roots = o.Arr("roots");
                        if (roots != null)
                        {
                            foreach (var r in roots)
                            {
                                var ro = r as JsonObject;
                                var path = ro != null ? ro.Str("path") : Json.AsString(r);
                                if (string.IsNullOrWhiteSpace(path)) continue;
                                path = Environment.ExpandEnvironmentVariables(path);
                                cfg.Roots.Add(new WorkspaceRoot
                                {
                                    Path = path,
                                    Name = ro != null && ro.Str("name") != null ? ro.Str("name") : System.IO.Path.GetFileName(path.TrimEnd('\\', '/'))
                                });
                            }
                        }
                        cfg.PreferredVersion = o.Str("preferredVersion", cfg.PreferredVersion);
                        var d = o.Obj("defaults");
                        if (d != null)
                        {
                            cfg.DefaultModel = d.Str("emulatorModel");
                            cfg.DefaultJob = d.Str("jobFile");
                            cfg.DefaultImages = d.Str("imageFolder");
                            cfg.DefaultProject = d.Str("projectFolder") ?? d.Str("accountFolder");
                            cfg.JobFolder = d.Str("jobFolder");
                        }
                        foreach (var x in o.Arr("recentProjects") ?? new List<object>()) PushRecentEnd(cfg.RecentProjects, Json.AsString(x));
                        foreach (var x in o.Arr("recentModels") ?? new List<object>()) PushRecentEnd(cfg.RecentModels, Json.AsString(x));
                        foreach (var x in o.Arr("referenceFolders") ?? new List<object>()) PushRecentEnd(cfg.ReferenceFolders, Environment.ExpandEnvironmentVariables(Json.AsString(x) ?? ""));
                    }
                }
                catch (Exception ex)
                {
                    Log.Write("Could not read config " + cfg.ConfigPath + ": " + ex.Message);
                }
            }

            var extra = Environment.GetEnvironmentVariable("ISVS_MCP_ROOTS");
            if (!string.IsNullOrEmpty(extra))
            {
                foreach (var p in extra.Split(';').Select(s => s.Trim()).Where(s => s.Length > 0))
                    cfg.Roots.Add(new WorkspaceRoot { Path = Environment.ExpandEnvironmentVariables(p), Name = System.IO.Path.GetFileName(p.TrimEnd('\\', '/')) });
            }

            if (cfg.Roots.Count == 0) cfg.Roots.AddRange(DetectDefaultRoots());
            cfg.Roots = cfg.Roots
                .Where(r => Directory.Exists(r.Path))
                .GroupBy(r => System.IO.Path.GetFullPath(r.Path).TrimEnd('\\'), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();
            return cfg;
        }

        private static void PushRecentEnd(List<string> list, string value)
        {
            if (!string.IsNullOrWhiteSpace(value) && !list.Contains(value, StringComparer.OrdinalIgnoreCase)) list.Add(value);
        }

        /// <summary>Looks for an "Accounts" folder in Documents (OneDrive or local) plus the
        /// In-Sight Vision Suite documents folder (snippets, backups).</summary>
        public static List<WorkspaceRoot> DetectDefaultRoots()
        {
            var found = new List<WorkspaceRoot>();
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var docsCandidates = new List<string>();
            try
            {
                foreach (var d in Directory.GetDirectories(profile, "OneDrive*"))
                    docsCandidates.Add(System.IO.Path.Combine(d, "Documents"));
            }
            catch (Exception) { }
            docsCandidates.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            docsCandidates.Add(System.IO.Path.Combine(profile, "Documents"));

            foreach (var docs in docsCandidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(docs)) continue;
                var accounts = System.IO.Path.Combine(docs, "Accounts");
                if (Directory.Exists(accounts)) found.Add(new WorkspaceRoot { Name = "Accounts", Path = accounts });
                var isvs = System.IO.Path.Combine(docs, "In-Sight Vision Suite");
                if (Directory.Exists(isvs)) found.Add(new WorkspaceRoot { Name = "In-Sight Vision Suite", Path = isvs });
            }
            if (found.Count == 0)
            {
                var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (Directory.Exists(docs)) found.Add(new WorkspaceRoot { Name = "Documents", Path = docs });
            }
            return found;
        }

        public void Save()
        {
            var o = new JsonObject();
            o["roots"] = Roots.Select(r => (object)Json.Obj("name", r.Name, "path", r.Path)).ToList();
            o["preferredVersion"] = PreferredVersion;
            var d = new JsonObject();
            if (!string.IsNullOrEmpty(DefaultModel)) d["emulatorModel"] = DefaultModel;
            if (!string.IsNullOrEmpty(DefaultJob)) d["jobFile"] = DefaultJob;
            if (!string.IsNullOrEmpty(DefaultImages)) d["imageFolder"] = DefaultImages;
            if (!string.IsNullOrEmpty(DefaultProject)) d["projectFolder"] = DefaultProject;
            if (!string.IsNullOrEmpty(JobFolder)) d["jobFolder"] = JobFolder;
            if (d.Count > 0) o["defaults"] = d;
            if (RecentProjects.Count > 0) o["recentProjects"] = RecentProjects.Cast<object>().ToList();
            if (RecentModels.Count > 0) o["recentModels"] = RecentModels.Cast<object>().ToList();
            if (ReferenceFolders.Count > 0) o["referenceFolders"] = ReferenceFolders.Cast<object>().ToList();
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ConfigPath));
            File.WriteAllText(ConfigPath, Json.Write(o, true), new UTF8Encoding(false));
        }

        /// <summary>Adds a folder the user picked as a workspace root (unless a root already contains it).
        /// Returns true when the list changed.</summary>
        public bool AddRoot(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return false;
            var full = System.IO.Path.GetFullPath(folder).TrimEnd('\\');
            if (IsInsideRoots(full)) return false;
            var name = System.IO.Path.GetFileName(full);
            if (Roots.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))) name = name + "-" + (Roots.Count + 1);
            Roots.Add(new WorkspaceRoot { Name = name, Path = full });
            return true;
        }

        // ------------------------------------------------------------ path policy

        /// <summary>Resolves a user-supplied path (absolute, root-relative, or "RootName/sub/path")
        /// and enforces that it lies inside a configured workspace root.</summary>
        public string Resolve(string input, bool mustExist = true)
        {
            if (string.IsNullOrWhiteSpace(input)) throw new ToolException("A path is required.");
            input = Environment.ExpandEnvironmentVariables(input.Trim().Trim('"'));
            var candidates = new List<string>();
            if (System.IO.Path.IsPathRooted(input)) candidates.Add(input);
            else
            {
                var norm = input.Replace('/', '\\');
                // "Accounts/Acme/x.jobx" names the root "Accounts": try that reading first, so a new file is not
                // placed in <Accounts>\Accounts\Acme\ just because it does not exist yet.
                foreach (var r in Roots)
                {
                    var prefix = r.Name + "\\";
                    if (norm.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        candidates.Add(System.IO.Path.Combine(r.Path, norm.Substring(prefix.Length)));
                }
                foreach (var r in Roots) candidates.Add(System.IO.Path.Combine(r.Path, norm));
            }
            var inside = new List<string>();
            foreach (var c in candidates)
            {
                string full;
                try { full = System.IO.Path.GetFullPath(c); }
                catch (Exception) { continue; }
                if (!IsInsideRoots(full)) continue;
                if (File.Exists(full) || Directory.Exists(full)) return full;
                inside.Add(full);
            }
            if (!mustExist && inside.Count > 0)
                // a file to be created: prefer a reading whose folder already exists
                return inside.FirstOrDefault(p => Directory.Exists(System.IO.Path.GetDirectoryName(p))) ?? inside[0];
            if (candidates.Count > 0 && System.IO.Path.IsPathRooted(input) && !IsInsideRoots(System.IO.Path.GetFullPath(input)))
                throw new ToolException("'" + input + "' is outside the configured workspace folders. Allowed roots: " +
                    string.Join("; ", Roots.Select(r => r.Path).ToArray()) + ". Add folders in " + ConfigPath + ".");
            throw new ToolException("Not found: '" + input + "'. Paths can be absolute or relative to a workspace root (" +
                string.Join("; ", Roots.Select(r => r.Name).ToArray()) + ").");
        }

        /// <summary>Claude's scratchpad (%TEMP%\claude, under the short or the long name of the temp folder).</summary>
        public static IEnumerable<string> ScratchRoots()
        {
            yield return System.IO.Path.Combine(System.IO.Path.GetTempPath(), "claude");
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(local)) yield return System.IO.Path.Combine(local, "Temp", "claude");
        }

        /// <summary>
        /// A JSON design file (spec_file) Claude wrote in its scratchpad, as a full path; null when <paramref name="input"/>
        /// is not one, and the workspace folders decide as for any other path (<see cref="Resolve"/>). Reading a design
        /// there is harmless: the connector only reads it, and everything it writes stays inside the workspace folders.
        /// </summary>
        public static string ScratchDesign(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return null;
            try
            {
                var p = Environment.ExpandEnvironmentVariables(input.Trim().Trim('"'));
                if (!System.IO.Path.IsPathRooted(p)) return null;
                var full = System.IO.Path.GetFullPath(p);
                if (!full.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) return null;
                foreach (var root in ScratchRoots())
                    if (full.StartsWith(System.IO.Path.GetFullPath(root).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return full;
            }
            catch (Exception) { }
            return null;
        }

        public bool IsInsideRoots(string fullPath)
        {
            foreach (var r in Roots)
            {
                var root = System.IO.Path.GetFullPath(r.Path).TrimEnd('\\') + "\\";
                if ((fullPath.TrimEnd('\\') + "\\").StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public string Display(string fullPath)
        {
            foreach (var r in Roots)
            {
                var root = System.IO.Path.GetFullPath(r.Path).TrimEnd('\\');
                if (fullPath.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
                    return r.Name + "/" + fullPath.Substring(root.Length + 1).Replace('\\', '/');
            }
            return fullPath;
        }
    }
}
