using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace IsvsMcp
{
    public sealed class HelpTopic
    {
        public string Title;
        public string RelPath;   // relative to Topics dir, forward slashes
        public string Text;      // plain text
        public string TextLower;
        public string TitleLower;
    }

    /// <summary>Full-text index over the installed In-Sight spreadsheet help (HTML topics).</summary>
    public sealed class HelpIndex
    {
        public readonly List<HelpTopic> Topics = new List<HelpTopic>();
        public readonly HashSet<string> FunctionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public string RootDir;

        private static readonly Regex ScriptRx = new Regex(@"(?is)<(script|style|head)\b.*?</\1>");
        private static readonly Regex BlockEndRx = new Regex(@"(?i)<br\s*/?>|</p>|</div>|</h[1-6]>|</li>|</tr>|</table>|</pre>|</dt>|</dd>");
        private static readonly Regex CellEndRx = new Regex(@"(?i)</t[dh]>");
        private static readonly Regex HeadingRx = new Regex(@"(?i)<h([1-6])[^>]*>");
        private static readonly Regex LiRx = new Regex(@"(?i)<li[^>]*>");
        private static readonly Regex TagRx = new Regex(@"<[^>]+>");
        private static readonly Regex TitleRx = new Regex(@"(?is)<title>(.*?)</title>");
        private static readonly Regex SpacesRx = new Regex(@"[ \t ]+");
        private static readonly Regex BlankLinesRx = new Regex(@"\n\s*\n(\s*\n)+");
        private static readonly Regex FuncInTextRx = new Regex(@"\b([A-Z][A-Za-z0-9]{1,40})\(");
        private static readonly Regex IdentTitleRx = new Regex(@"^[A-Za-z][A-Za-z0-9]+$");

        public static HelpIndex Build(string topicsDir)
        {
            var idx = new HelpIndex { RootDir = topicsDir };
            if (string.IsNullOrEmpty(topicsDir) || !Directory.Exists(topicsDir)) return idx;
            foreach (var file in Directory.EnumerateFiles(topicsDir, "*.htm", SearchOption.AllDirectories))
            {
                string html;
                try { html = File.ReadAllText(file, Encoding.UTF8); }
                catch (Exception) { continue; }
                var tm = TitleRx.Match(html);
                var title = tm.Success ? WebUtility.HtmlDecode(tm.Groups[1].Value).Trim() : Path.GetFileNameWithoutExtension(file);
                title = Regex.Replace(title, @"\s+", " ");
                var text = HtmlToText(html);
                var rel = file.Substring(topicsDir.Length).TrimStart('\\', '/').Replace('\\', '/');
                idx.Topics.Add(new HelpTopic { Title = title, RelPath = rel, Text = text, TextLower = text.ToLowerInvariant(), TitleLower = title.ToLowerInvariant() });

                bool spreadsheet = rel.StartsWith("Spreadsheet/", StringComparison.OrdinalIgnoreCase);
                if (spreadsheet && IdentTitleRx.IsMatch(title)) idx.FunctionNames.Add(title);
                if (spreadsheet)
                    foreach (Match m in FuncInTextRx.Matches(text)) idx.FunctionNames.Add(m.Groups[1].Value);
            }
            return idx;
        }

        public static string HtmlToText(string html)
        {
            var s = ScriptRx.Replace(html, " ");
            s = HeadingRx.Replace(s, m => "\n" + new string('#', int.Parse(m.Groups[1].Value)) + " ");
            s = LiRx.Replace(s, "\n- ");
            s = CellEndRx.Replace(s, " | ");
            s = BlockEndRx.Replace(s, "\n");
            s = TagRx.Replace(s, "");
            s = WebUtility.HtmlDecode(s);
            s = SpacesRx.Replace(s, " ");
            s = string.Join("\n", s.Split('\n').Select(l => l.Trim()));
            s = BlankLinesRx.Replace(s, "\n\n");
            return s.Trim();
        }

        public sealed class Hit
        {
            public HelpTopic Topic;
            public double Score;
            public string Snippet;
        }

        public List<Hit> Search(string query, int limit)
        {
            var q = (query ?? "").Trim();
            if (q.Length == 0) return new List<Hit>();
            var ql = q.ToLowerInvariant();
            var terms = Regex.Split(ql, @"[^a-z0-9_]+").Where(t => t.Length > 1).Distinct().ToList();
            var hits = new List<Hit>();
            foreach (var t in Topics)
            {
                double score = 0;
                if (t.TitleLower == ql) score += 200;
                else if (t.TitleLower.Contains(ql)) score += 60;
                if (t.RelPath.StartsWith("Spreadsheet/", StringComparison.OrdinalIgnoreCase)) score += 5;
                int phrase = CountOccurrences(t.TextLower, ql, 50);
                score += phrase * 8;
                int matched = 0;
                foreach (var term in terms)
                {
                    int c = CountOccurrences(t.TextLower, term, 40);
                    if (c > 0) matched++;
                    score += Math.Log(1 + c) * 4;
                    if (t.TitleLower.Contains(term)) score += 15;
                }
                if (terms.Count > 1 && matched < terms.Count) score *= 0.5 + 0.5 * matched / terms.Count;
                if (score < 6) continue;
                hits.Add(new Hit { Topic = t, Score = score, Snippet = MakeSnippet(t.Text, t.TextLower, ql, terms) });
            }
            return hits.OrderByDescending(h => h.Score).Take(limit).ToList();
        }

        public HelpTopic Find(string titleOrPath)
        {
            if (string.IsNullOrWhiteSpace(titleOrPath)) return null;
            var key = titleOrPath.Trim();
            var keyPath = key.Replace('\\', '/');
            var byPath = Topics.FirstOrDefault(t => string.Equals(t.RelPath, keyPath, StringComparison.OrdinalIgnoreCase));
            if (byPath != null) return byPath;
            var bare = key.EndsWith("()") ? key.Substring(0, key.Length - 2) : key;
            var exact = Topics.Where(t => string.Equals(t.Title, bare, StringComparison.OrdinalIgnoreCase)).ToList();
            if (exact.Count > 0)
                return exact.OrderByDescending(t => t.RelPath.StartsWith("Spreadsheet/VisionTools/", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                            .ThenByDescending(t => t.Text.Length).First();
            var byFile = Topics.FirstOrDefault(t => string.Equals(Path.GetFileNameWithoutExtension(t.RelPath), bare, StringComparison.OrdinalIgnoreCase));
            return byFile;
        }

        /// <summary>The one-sentence description under a function's heading in its help page (e.g. "Plots a text
        /// string on the image."), or "" when there is none.</summary>
        public string SummaryOf(string name)
        {
            var t = Find(name);
            if (t == null) return "";
            var lines = t.Text.Split('\n').Select(l => l.Trim()).ToList();
            int start = lines.FindIndex(l => l.StartsWith("#") && string.Equals(l.TrimStart('#', ' '), name, StringComparison.OrdinalIgnoreCase));
            for (int i = Math.Max(0, start + 1); i < lines.Count && i < start + 12; i++)
            {
                var l = lines[i];
                if (l.Length < 15 || l.StartsWith("#") || l.StartsWith("Note", StringComparison.OrdinalIgnoreCase) || l.StartsWith("-") || l.Contains("|")) continue;
                var dot = l.IndexOf(". ", StringComparison.Ordinal);
                return dot > 20 ? l.Substring(0, dot + 1) : l;
            }
            return "";
        }

        private readonly Dictionary<string, Formula.Signature> _signatures = new Dictionary<string, Formula.Signature>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The function's syntax as printed in its help page, e.g. "SetJobTimeOut(Image,Milliseconds)"
        /// (null when the help shows none). Example calls with cell references or numbers are skipped.</summary>
        public Formula.Signature SignatureOf(string name)
        {
            Formula.Signature s;
            lock (_signatures) if (_signatures.TryGetValue(name, out s)) return s;
            s = null;
            var rx = new Regex(@"(?<![A-Za-z0-9_])" + Regex.Escape(name) + @"\s*\(([^()]*)\)", RegexOptions.IgnoreCase);
            var topics = new List<HelpTopic>();
            var own = Find(name);
            if (own != null && string.Equals(own.Title, name, StringComparison.OrdinalIgnoreCase)) topics.Add(own);
            topics.AddRange(TopicsMentioningFunction(name, 4));
            foreach (var t in topics)
            {
                foreach (Match m in rx.Matches(t.Text))
                {
                    var p = m.Groups[1].Value;
                    if (p.Trim().Length == 0 || p.Contains("\"") || !Regex.IsMatch(p, "[A-Za-z]")) continue;
                    if (Regex.IsMatch(p, @"(^|,)\s*\$?[A-Za-z]{1,2}\$?[0-9]+\s*(?=,|$)") || Regex.IsMatch(p, @"(^|,)\s*-?[0-9]")) continue; // an example call
                    s = Formula.ParseSignature(name, p);
                    if (s != null) break;
                }
                if (s != null) break;
            }
            lock (_signatures) _signatures[name] = s;
            return s;
        }

        /// <summary>For functions documented inside group pages (Math, Text, Logic, Get...), find
        /// the topics that define "Name(" most prominently.</summary>
        public List<HelpTopic> TopicsMentioningFunction(string name, int limit)
        {
            var needle = name.ToLowerInvariant() + "(";
            return Topics
                .Where(t => t.RelPath.StartsWith("Spreadsheet/", StringComparison.OrdinalIgnoreCase))
                .Select(t => new { t, c = CountOccurrences(t.TextLower, needle, 100) })
                .Where(x => x.c > 0)
                .OrderByDescending(x => x.c + (x.t.TitleLower.Contains(name.ToLowerInvariant()) ? 50 : 0))
                .Take(limit)
                .Select(x => x.t)
                .ToList();
        }

        public static string ExcerptAround(string text, string needle, int radius)
        {
            int i = text.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            int s = Math.Max(0, i - radius / 3);
            int e = Math.Min(text.Length, i + radius);
            return (s > 0 ? "…" : "") + text.Substring(s, e - s) + (e < text.Length ? "…" : "");
        }

        private static int CountOccurrences(string hay, string needle, int cap)
        {
            if (string.IsNullOrEmpty(needle)) return 0;
            int n = 0, i = 0;
            while (n < cap && (i = hay.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static string MakeSnippet(string text, string lower, string phrase, List<string> terms)
        {
            int i = lower.IndexOf(phrase, StringComparison.Ordinal);
            if (i < 0) foreach (var t in terms) { i = lower.IndexOf(t, StringComparison.Ordinal); if (i >= 0) break; }
            if (i < 0) i = 0;
            int s = Math.Max(0, i - 80), e = Math.Min(text.Length, i + 220);
            return (s > 0 ? "…" : "") + text.Substring(s, e - s).Replace("\n", " ") + (e < text.Length ? "…" : "");
        }
    }
}
