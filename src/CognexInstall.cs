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
            o["emulators"] = Emulators.Select(e => (object)e.Version).ToList();
            if (LegacyExplorers.Count > 0) o["legacyInSightExplorer"] = LegacyExplorers.Cast<object>().ToList();
            return o;
        }
    }
}
