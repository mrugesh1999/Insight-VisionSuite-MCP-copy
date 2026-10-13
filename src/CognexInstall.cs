using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace IsvsMcp
{
    public sealed class VersionedDir
    {
        public string Version;
        public string Path;
        public Version Parsed
        {
            get
            {
                System.Version v;
                return System.Version.TryParse(Version, out v) ? v : new System.Version(0, 0);
            }
        }
    }

    /// <summary>One folder of installed help pages that the help index reads.</summary>
    public sealed class HelpSource
    {
        public string Tag;        // "2D" or "3D"
        public string Dir;        // folder searched for *.htm
        public string RelPrefix;  // added to the page paths, e.g. "Global_Topics/" or "3D/"
        public bool Global;       // Content\Global_Topics (shared pages; IS\ holds spreadsheet functions)
        public string UrlBase;    // the same folder on docs.cognex.com, or null
    }

    /// <summary>Discovers the local Cognex In-Sight installation (nothing is hard-coded to one PC).</summary>
    public sealed class CognexInstall
    {
        public string InSightRoot;              // ...\Cognex\In-Sight
        public string VisionSuiteExe;
        public string VisionSuiteVersion;
        public List<VersionedDir> Editors = new List<VersionedDir>();
        public List<VersionedDir> Emulators = new List<VersionedDir>();
        public List<string> LegacyExplorers = new List<string>();
        public VersionedDir ActiveEditor;
        public string HelpTopicsDir;

        public static CognexInstall Detect(string preferredVersion)
        {
            var ci = new CognexInstall();
            var pf = new List<string>();
            foreach (var env in new[] { "ProgramW6432", "ProgramFiles", "ProgramFiles(x86)" })
            {
                var v = Environment.GetEnvironmentVariable(env);
                if (!string.IsNullOrEmpty(v) && !pf.Contains(v, StringComparer.OrdinalIgnoreCase)) pf.Add(v);
            }
            foreach (var p in pf)
            {
                var root = Path.Combine(p, "Cognex", "In-Sight");
                if (!Directory.Exists(root)) continue;

                var vs = Path.Combine(root, "In-Sight Vision Suite", "Cognex.Explorer.exe");
                if (ci.VisionSuiteExe == null && File.Exists(vs))
                {
                    ci.InSightRoot = root;
                    ci.VisionSuiteExe = vs;
                    try { ci.VisionSuiteVersion = FileVersionInfo.GetVersionInfo(vs).ProductVersion; } catch (Exception) { }
                }
                var editors = Path.Combine(root, "In-Sight Vision Suite Editors", "In-Sight");
                if (Directory.Exists(editors))
                {
                    foreach (var d in Directory.GetDirectories(editors, "In-Sight *"))
                        ci.Editors.Add(new VersionedDir { Version = Path.GetFileName(d).Substring("In-Sight ".Length), Path = d });
                }
                var emus = Path.Combine(root, "Emulators");
                if (Directory.Exists(emus))
                {
                    foreach (var d in Directory.GetDirectories(emus, "In-Sight Emulator *"))
                        ci.Emulators.Add(new VersionedDir { Version = Path.GetFileName(d).Substring("In-Sight Emulator ".Length), Path = d });
                }
                foreach (var d in SafeDirs(root, "In-Sight Explorer*")) ci.LegacyExplorers.Add(d);
            }
            ci.Editors = ci.Editors.OrderByDescending(e => e.Parsed).ToList();
            ci.Emulators = ci.Emulators.OrderByDescending(e => e.Parsed).ToList();

            ci.ActiveEditor = ci.Editors.FirstOrDefault(e => e.Version == preferredVersion && HasHelp(e.Path))
                              ?? ci.Editors.FirstOrDefault(e => HasHelp(e.Path))
                              ?? ci.Editors.FirstOrDefault();
            if (ci.ActiveEditor != null && HasHelp(ci.ActiveEditor.Path))
                ci.HelpTopicsDir = Path.Combine(ci.ActiveEditor.Path, "Docs", "Help_InSight", "Content", "Topics");
            return ci;
        }

        private static bool HasHelp(string editorDir)
        {
            return Directory.Exists(Path.Combine(editorDir, "Docs", "Help_InSight", "Content", "Topics"));
        }

        /// <summary>The help folders to index for an editor, found from its 2D topics folder
        /// (...\In-Sight 26.2.0\Docs\Help_InSight\Content\Topics): the 2D help and the 3D help next to it
        /// (Help_InSight3D), each with Topics and Global_Topics. 2D comes first.</summary>
        public static List<HelpSource> HelpSources(string topicsDir)
        {
            var list = new List<HelpSource>();
            if (string.IsNullOrEmpty(topicsDir) || !Directory.Exists(topicsDir)) return list;
            var content = Path.GetDirectoryName(topicsDir.TrimEnd('\\', '/'));
            var docs = Path.GetDirectoryName(Path.GetDirectoryName(content));
            var online = OnlineHelpBase(Path.GetFileName(Path.GetDirectoryName(docs)));
            AddHelp(list, "2D", content, "", online == null ? null : online + "InSight_Sheet/Content/");
            AddHelp(list, "3D", Path.Combine(docs, "Help_InSight3D", "Content"), "3D/", online == null ? null : online + "InSight_Sheet3D/Content/");
            return list;
        }

        private static void AddHelp(List<HelpSource> list, string tag, string content, string prefix, string url)
        {
            foreach (var sub in new[] { "Topics", "Global_Topics" })
            {
                var dir = Path.Combine(content, sub);
                if (!Directory.Exists(dir)) continue;
                bool global = sub == "Global_Topics";
                list.Add(new HelpSource
                {
                    Tag = tag, Dir = dir, Global = global,
                    RelPrefix = prefix + (global ? "Global_Topics/" : ""),
                    // the 3D help's Global_Topics are not confirmed online (they repeat the 2D ones): no link
                    UrlBase = url == null || (global && tag == "3D") ? null : url + sub + "/"
                });
            }
        }

        /// <summary>The online help of an editor version on docs.cognex.com: 'In-Sight 26.2.0' gives
        /// https://docs.cognex.com/isvs_2620/web/EN/ (null for versions before 25.2, published elsewhere).</summary>
        public static string OnlineHelpBase(string editorFolder)
        {
            var name = editorFolder ?? "";
            if (name.StartsWith("In-Sight ", StringComparison.OrdinalIgnoreCase)) name = name.Substring("In-Sight ".Length);
            System.Version v;
            if (!System.Version.TryParse(name, out v) || v < new System.Version(25, 2)) return null;
            int patch = Math.Max(0, v.Build);
            if (v.Minor > 9 || patch > 9) return null;
            return "https://docs.cognex.com/isvs_" + v.Major + v.Minor + patch + "/web/EN/";
        }

        private static IEnumerable<string> SafeDirs(string dir, string pattern)
        {
            try { return Directory.GetDirectories(dir, pattern); }
            catch (Exception) { return new string[0]; }
        }

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["inSightRoot"] = InSightRoot;
            o["visionSuite"] = VisionSuiteExe == null ? null : (object)Json.Obj("exe", VisionSuiteExe, "version", VisionSuiteVersion);
            o["spreadsheetEditors"] = Editors.Select(e => (object)e.Version).ToList();
            o["activeEditor"] = ActiveEditor == null ? null : ActiveEditor.Version;
            o["helpTopics"] = HelpTopicsDir;
            if (HelpTopicsDir != null)
            {
                o["helpSets"] = HelpSources(HelpTopicsDir).Select(h => (object)(h.Tag + " " + h.Dir)).ToList();
                o["onlineHelp"] = OnlineHelpBase("In-Sight " + ActiveEditor.Version);
            }
            o["emulators"] = Emulators.Select(e => (object)e.Version).ToList();
            if (LegacyExplorers.Count > 0) o["legacyInSightExplorer"] = LegacyExplorers.Cast<object>().ToList();
            return o;
        }
    }
}
