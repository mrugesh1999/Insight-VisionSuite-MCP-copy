using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace IsvsMcp
{
    public sealed class LibraryCell
    {
        public string JobPath;
        public string Sheet;
        public string Address;
        public string Expression;
        public string Name;
    }

    public sealed class FunctionStat
    {
        public string Name;
        public int Uses;
        public int MinArgs = int.MaxValue;
        public int MaxArgs;
        public readonly HashSet<string> Jobs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<LibraryCell> Examples = new List<LibraryCell>();
    }

    /// <summary>Index of the user's own jobs/snippets under the workspace roots: what functions they use, how many
    /// arguments, and example formulas - the "proven use" lookup_function, search_jobs and the argument checks rely
    /// on. What the connector made is left out (see IsConnectorOutput), so its own forms never prove themselves.
    /// Built lazily and refreshed when files change.</summary>
    public sealed class JobLibrary
    {
        private sealed class Entry
        {
            public long Size;
            public DateTime Mtime;
            public List<LibraryCell> Cells;
            public string Error;
            public JsonObject Meta;
            public bool Generated;   // carries the layout template's cell names: built by the connector
        }

        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, FunctionStat> _stats;
        private DateTime _lastScan = DateTime.MinValue;
        private int _skipped;
        private readonly Config _cfg;

        public JobLibrary(Config cfg) { _cfg = cfg; }

        public static bool IsJobFile(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".jobx" || ext == ".cxdx";
        }

        // the connector's folders (Claude-Runs, Claude-Backups, Claude-Docs, Claude-Designs, Claude-Generated), a new
        // job's folder <Name>-Claude-<MMdd-HHmm>[-n], and the check and run copies Job__check / Job__run / Job__run2
        private static readonly Regex ConnectorPathRx = new Regex(
            @"[\\/](Claude-(Runs|Backups|Docs|Designs|Generated)|[^\\/]*-Claude-[0-9]{4}-[0-9]{4}(-[0-9]+)?)[\\/]|__(check|run2?)\.(jobx|cxdx)$",
            RegexOptions.IgnoreCase);
        // the layout template's names (Setting_*, Result_*, Speed_*): a job with several was built by the connector
        private static readonly Regex LayoutNameRx = new Regex("^(Setting|Result|Speed)_", RegexOptions.IgnoreCase);

        /// <summary>True for files the connector made: anything in its Claude-Runs/Backups/Docs/Designs/Generated folders
        /// or a &lt;Name&gt;-Claude-&lt;MMdd-HHmm&gt; job folder, and __check / __run copies.</summary>
        public static bool IsConnectorOutput(string path)
        {
            return !string.IsNullOrEmpty(path) && ConnectorPathRx.IsMatch(path);
        }

        /// <summary>Jobs the connector made that were left out of the library (folders, copies and layout-template jobs).</summary>
        public int SkippedCount { get { Refresh(); return _skipped + _entries.Values.Count(e => e.Generated); } }

        public void Refresh(bool force = false)
        {
            if (!force && (DateTime.UtcNow - _lastScan).TotalSeconds < 60 && _stats != null) return;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int skipped = 0;
            foreach (var root in _cfg.Roots)
            {
                foreach (var file in SafeEnumerate(root.Path))
                {
                    if (!IsJobFile(file)) continue;
                    if (IsConnectorOutput(file)) { skipped++; continue; }
                    seen.Add(file);
                    FileInfo fi;
                    try { fi = new FileInfo(file); } catch (Exception) { continue; }
                    Entry e;
                    if (_entries.TryGetValue(file, out e) && e.Size == fi.Length && e.Mtime == fi.LastWriteTimeUtc) continue;
                    e = new Entry { Size = fi.Length, Mtime = fi.LastWriteTimeUtc, Cells = new List<LibraryCell>() };
                    try
                    {
                        var a = JobArchive.Load(file);
                        foreach (var kv in a.Sheets)
                            foreach (var c in kv.Value.Cells)
                                if (c.Expression.Length > 0)
                                    e.Cells.Add(new LibraryCell { JobPath = file, Sheet = kv.Key, Address = c.Address, Expression = c.Expression, Name = c.Name });
                        if (a.Manifest != null) e.Meta = a.Manifest.Obj("Metadata");
                        e.Generated = e.Cells.Count(c => c.Name.Length > 0 && LayoutNameRx.IsMatch(c.Name)) >= 3;
                    }
                    catch (Exception ex) { e.Error = ex.Message; }
                    _entries[file] = e;
                }
            }
            foreach (var gone in _entries.Keys.Where(k => !seen.Contains(k)).ToList()) _entries.Remove(gone);
            _skipped = skipped;
            _stats = null;
            _lastScan = DateTime.UtcNow;
        }

        /// <summary>The user's own jobs: readable and not built by the connector.</summary>
        private IEnumerable<KeyValuePair<string, Entry>> Own { get { return _entries.Where(kv => kv.Value.Cells != null && !kv.Value.Generated); } }

        public static IEnumerable<string> SafeEnumerate(string dir)
        {
            var stack = new Stack<string>();
            stack.Push(dir);
            while (stack.Count > 0)
            {
                var d = stack.Pop();
                string[] files = null, subdirs = null;
                try { files = Directory.GetFiles(d); } catch (Exception) { }
                try { subdirs = Directory.GetDirectories(d); } catch (Exception) { }
                if (files != null) foreach (var f in files) yield return f;
                if (subdirs != null)
                    foreach (var s in subdirs)
                    {
                        var name = Path.GetFileName(s);
                        if (name.StartsWith(".") || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)) continue;
                        stack.Push(s);
                    }
            }
        }

        /// <summary>The user's own jobs and snippets in the library (connector output left out).</summary>
        public int FileCount { get { Refresh(); return _entries.Count(kv => !kv.Value.Generated); } }

        public IEnumerable<string> UnreadableFiles
        {
            get { Refresh(); return _entries.Where(kv => kv.Value.Error != null).Select(kv => kv.Key + ": " + kv.Value.Error); }
        }

        public Dictionary<string, FunctionStat> Stats
        {
            get
            {
                Refresh();
                if (_stats != null) return _stats;
                var stats = new Dictionary<string, FunctionStat>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in Own.Select(kv => kv.Value))
                {
                    foreach (var c in e.Cells)
                    {
                        foreach (var call in Formula.Calls(c.Expression))
                        {
                            FunctionStat st;
                            if (!stats.TryGetValue(call.Name, out st)) { st = new FunctionStat { Name = call.Name }; stats[call.Name] = st; }
                            st.Uses++;
                            st.MinArgs = Math.Min(st.MinArgs, call.ArgCount);
                            st.MaxArgs = Math.Max(st.MaxArgs, call.ArgCount);
                            st.Jobs.Add(c.JobPath);
                            if (st.Examples.Count < 40 && !st.Examples.Any(x => x.Expression == c.Expression)) st.Examples.Add(c);
                        }
                    }
                }
                _stats = stats;
                return stats;
            }
        }

        public FunctionStat Stat(string name)
        {
            FunctionStat st;
            return Stats.TryGetValue(name, out st) ? st : null;
        }

        /// <summary>Observed [min,max] argument counts, or null when the function is unseen or
        /// used with too few samples to be meaningful.</summary>
        public int[] ObservedArity(string name)
        {
            var st = Stat(name);
            if (st == null || st.Jobs.Count < 2) return null;
            return new[] { st.MinArgs, st.MaxArgs };
        }

        public IEnumerable<LibraryCell> Search(string query, string scopeDir, bool regex)
        {
            Refresh();
            Regex rx = null;
            if (regex) rx = new Regex(query, RegexOptions.IgnoreCase);
            foreach (var kv in Own.OrderBy(k => k.Key).ToList())
            {
                if (scopeDir != null && !kv.Key.StartsWith(scopeDir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var c in kv.Value.Cells)
                {
                    bool hit = rx != null
                        ? rx.IsMatch(c.Expression) || (c.Name.Length > 0 && rx.IsMatch(c.Name))
                        : c.Expression.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                          (c.Name.Length > 0 && c.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (hit) yield return c;
                }
            }
        }

        public JsonObject MetaFor(string path)
        {
            Entry e;
            return _entries.TryGetValue(path, out e) ? e.Meta : null;
        }
    }
}
