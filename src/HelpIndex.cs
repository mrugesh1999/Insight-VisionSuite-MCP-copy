using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace IsvsMcp
{
    public sealed class HelpTopic
    {
        public string Title;
        public string RelPath;     // forward slashes: "Spreadsheet/VisionTools/Filter.htm" (2D Topics), "Global_Topics/IS/map.htm", "3D/..." for the 3D help
        public string Tag;         // "2D" or "3D": the help the page comes from
        public bool In3D;          // a 2D page the 3D help has with the same text
        public bool Spreadsheet;   // a spreadsheet function page (Spreadsheet\ or Global_Topics\IS\)
        public string Url;         // the same page on docs.cognex.com, or null
        public string Text;        // plain text
        public string TextLower;
        public string TitleLower;

        /// <summary>"2D", "3D" or "2D+3D" (shown with the topic).</summary>
        public string HelpLabel { get { return In3D ? "2D+3D" : Tag; } }
    }

    /// <summary>Full-text index over the installed In-Sight spreadsheet help (HTML topics), 2D and 3D.</summary>
    public sealed class HelpIndex
    {
        public readonly List<HelpTopic> Topics = new List<HelpTopic>();
        public readonly HashSet<string> FunctionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public string RootDir;

        private static readonly Regex ScriptRx = new Regex(@"(?is)<(script|style|head)\b.*?</\1>");
        private static readonly Regex PopupRx = new Regex(@"<span class=""MCTextPopupBody[^""]*""><span class=""MCTextPopupArrow"">[^<]*</span>[^<]*</span>");
        private static readonly Regex SourceSpaceRx = new Regex(@"\s+");
        private static readonly Regex PreRx = new Regex(@"(?is)<pre\b.*?</pre>");
        private static readonly Regex PreBreakRx = new Regex(@"(?i)\r\n?|\n|<br\s*/?>|<span class=""codeSnippetLineNumbers""[^>]*>[^<]*</span>");
        private const char PreBreak = '\u0001';  // a line break in a code sample, kept through the steps below
        private static readonly Regex CellRx = new Regex(@"(?is)<t([dh])\b[^>]*>(.*?)</t\1>");
        private static readonly Regex InCellBreakRx = new Regex(@"(?i)<br\s*/?>|</p>|</div>|</h[1-6]>|</pre>|</dt>|</dd>|<li[^>]*>");
        private static readonly Regex BlockEndRx = new Regex(@"(?i)<br\s*/?>|</p>|</div>|</h[1-6]>|</li>|</tr>|</table>|</pre>|</dt>|</dd>");
        private static readonly Regex CellEndRx = new Regex(@"(?i)</t[dh]>");
        private static readonly Regex HeadingRx = new Regex(@"(?i)<h([1-6])[^>]*>");
        private static readonly Regex LiRx = new Regex(@"(?i)<li[^>]*>");
        private static readonly Regex TagRx = new Regex(@"<[^>]+>");
        private static readonly Regex TitleRx = new Regex(@"(?is)<title>(.*?)</title>");
        private static readonly Regex SpacesRx = new Regex(@"[ \t ]+");
        private static readonly Regex BlankLinesRx = new Regex(@"\n\s*\n(\s*\n)+");
        // An argument list that names parameters: "(Blobs, [Index])", "(Text)", "(Format-string, ...";
        // not a note such as "(default = 0)", "(degrees)" or "(PCM)" after a parameter name.
        private const string ParamList = @"\(\s*\[?(?:[A-Z][a-z][A-Za-z0-9]*\]?\s*[,)]|[A-Z][A-Za-z0-9-]*\]?\s*,)";
        // "Name(" anywhere, or "Name (Params" at the start of a line (a table cell, as in "GetMaxX (Blobs, [Index])")
        // or after "Syntax:"; not an option code such as "Rising(0)" or "Above(0)" (3D parameter lists)
        private const string SpacedStart = @"(?:^|(?<=Syntax:\s?))";
        private static readonly Regex FuncInTextRx = new Regex(@"\b([A-Z][A-Za-z0-9]{1,40})\((?![0-9]+\))|" + SpacedStart + "([A-Z][A-Za-z0-9]{1,40}) (?=" + ParamList + ")", RegexOptions.Multiline);
        // first cell of a row in a Vision Data Access table, e.g. "GetAcqStepsPerSecond | Returns ..."
        private static readonly Regex VdaCellRx = new Regex(@"^((?:Get|Set|Is)[A-Z][A-Za-z0-9]{2,40}) \|", RegexOptions.Multiline);
        private static readonly Regex IdentTitleRx = new Regex(@"^[A-Za-z][A-Za-z0-9]+$");

        public static HelpIndex Build(string topicsDir)
        {
            var idx = new HelpIndex { RootDir = topicsDir };
            var files = new List<KeyValuePair<HelpSource, string>>();
            foreach (var src in CognexInstall.HelpSources(topicsDir))
            {
                try
                {
                    foreach (var f in Directory.EnumerateFiles(src.Dir, "*.htm", SearchOption.AllDirectories))
                        files.Add(new KeyValuePair<HelpSource, string>(src, f));
                }
                catch (Exception) { }
            }

            // Reading and converting the pages is nearly all of the time, so it runs in parallel; the order stays fixed.
            var read = new HelpTopic[files.Count];
            Parallel.For(0, files.Count, i => read[i] = ReadTopic(files[i].Key, files[i].Value));

            var pages2D = new Dictionary<string, HelpTopic>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in read)
            {
                if (t == null) continue;
                if (t.Tag == "2D") pages2D[t.RelPath] = t;
                else
                {
                    // most 3D pages are copies of 2D pages: keep one, marked as being in both
                    HelpTopic same;
                    if (pages2D.TryGetValue(t.RelPath.Substring(3), out same) && same.Text == t.Text) { same.In3D = true; continue; }
                }
                idx.Topics.Add(t);
                if (!t.Spreadsheet) continue;
                if (IdentTitleRx.IsMatch(t.Title)) idx.FunctionNames.Add(t.Title);
                foreach (Match m in FuncInTextRx.Matches(t.Text)) idx.FunctionNames.Add(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
                if (Path.GetFileName(t.RelPath).IndexOf("VDA", StringComparison.OrdinalIgnoreCase) >= 0)
                    foreach (Match m in VdaCellRx.Matches(t.Text)) idx.FunctionNames.Add(m.Groups[1].Value);
            }
            return idx;
        }

        private static HelpTopic ReadTopic(HelpSource src, string file)
        {
            var rel = file.Substring(src.Dir.Length).TrimStart('\\', '/').Replace('\\', '/');
            if (src.Global && rel.StartsWith("BoilerPlate/", StringComparison.OrdinalIgnoreCase)) return null; // legal notices
            string html, title, text;
            try
            {
                html = File.ReadAllText(file, Encoding.UTF8);
                var tm = TitleRx.Match(html);
                title = tm.Success ? WebUtility.HtmlDecode(tm.Groups[1].Value).Trim() : Path.GetFileNameWithoutExtension(file);
                title = Regex.Replace(title, @"\s+", " ");
                text = HtmlToText(html);
            }
            catch (Exception) { return null; }  // one unreadable page must not stop the whole index (Parallel.For would rethrow)
            return new HelpTopic
            {
                Title = title, RelPath = src.RelPrefix + rel, Tag = src.Tag,
                Spreadsheet = rel.StartsWith(src.Global ? "IS/" : "Spreadsheet/", StringComparison.OrdinalIgnoreCase),
                Url = src.UrlBase == null ? null : src.UrlBase + rel.Replace(" ", "%20"),
                Text = text, TextLower = text.ToLowerInvariant(), TitleLower = title.ToLowerInvariant()
            };
        }

        public static string HtmlToText(string html)
        {
            // MadCap pages: keep the topic body, not the toolbar, search box, breadcrumbs and footer around it
            int main = html.IndexOf("id=\"mc-main-content\"", StringComparison.Ordinal);
            if (main > 0)
            {
                int start = Math.Max(0, html.LastIndexOf('<', main));
                int foot = html.IndexOf("<hr class=\"footer\"", main, StringComparison.Ordinal);
                html = html.Substring(start, (foot > 0 ? foot : html.Length) - start);
            }
            var s = ScriptRx.Replace(html, " ");
            s = PopupRx.Replace(s, "");                // glossary pop-ups
            if (s.IndexOf("<pre", StringComparison.OrdinalIgnoreCase) >= 0)  // code samples keep their lines (a "//" comment must not swallow the next line)
                s = PreRx.Replace(s, m => PreBreakRx.Replace(m.Value, b => b.Value.StartsWith("<s", StringComparison.OrdinalIgnoreCase) ? "" : PreBreak.ToString()));
            s = SourceSpaceRx.Replace(s, " ");         // line breaks in the HTML source are not line breaks
            s = CellRx.Replace(s, m => InCellBreakRx.Replace(m.Groups[2].Value, b => b.Value.StartsWith("<l", StringComparison.OrdinalIgnoreCase) ? " - " : " ") + " | ");  // one table row per line
            s = HeadingRx.Replace(s, m => "\n\n" + new string('#', int.Parse(m.Groups[1].Value)) + " ");
            s = LiRx.Replace(s, "\n- ");
            s = CellEndRx.Replace(s, " | ");
            s = BlockEndRx.Replace(s, "\n");
            s = TagRx.Replace(s, "");
            s = WebUtility.HtmlDecode(s);
            s = SpacesRx.Replace(s, " ").Replace(PreBreak, '\n');
            s = string.Join("\n", s.Split('\n').Select(l => TrimCellEnd(l.Trim())));
            s = BlankLinesRx.Replace(s, "\n\n");
            return s.Trim();
        }

        private static string TrimCellEnd(string line)
        {
            if (line == "|") return "";
            return line.EndsWith(" |") ? line.Substring(0, line.Length - 2).TrimEnd() : line;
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
            var squashed = string.Concat(terms);  // "tcp server" also finds the title "TCPServer"
            var pairs = new List<string>();       // "line scan", "scan encoder"
            for (int j = 0; j + 1 < terms.Count; j++) pairs.Add(terms[j] + " " + terms[j + 1]);

            // a rare word ("encoder") weighs more than a common one ("line")
            var counts = new int[Topics.Count, terms.Count];
            var weight = new double[terms.Count];
            for (int j = 0; j < terms.Count; j++)
            {
                int df = 0;
                for (int i = 0; i < Topics.Count; i++)
                    if ((counts[i, j] = CountOccurrences(Topics[i].TextLower, terms[j], 40)) > 0) df++;
                weight[j] = Math.Max(0.5, Math.Log((Topics.Count + 1.0) / (df + 1.0)));
            }

            var hits = new List<Hit>();
            for (int i = 0; i < Topics.Count; i++)
            {
                var t = Topics[i];
                double score = 0;
                if (t.TitleLower == ql || t.TitleLower == squashed) score += 200;
                else if (t.TitleLower.Contains(ql)) score += 60;
                if (t.Spreadsheet) score += 5;
                int phrase = CountOccurrences(t.TextLower, ql, 50);
                score += phrase * 8;
                if (terms.Count > 2) foreach (var p in pairs) score += Math.Log(1 + CountOccurrences(t.TextLower, p, 20)) * 6;
                int matched = 0;
                for (int j = 0; j < terms.Count; j++)
                {
                    int c = counts[i, j];
                    if (c > 0) matched++;
                    score += Math.Log(1 + c) * 2 * weight[j];
                    if (t.TitleLower.Contains(terms[j])) score += 6 * weight[j];
                }
                if (terms.Count > 1 && matched < terms.Count) score *= 0.5 + 0.5 * matched / terms.Count;
                if (score < 6) continue;
                hits.Add(new Hit { Topic = t, Score = score, Snippet = MakeSnippet(t.Text, t.TextLower, ql, terms) });
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return hits.OrderByDescending(h => h.Score).Where(h => seen.Add(TwinKey(h.Topic))).Take(limit).ToList();
        }

        // The 2D and 3D versions of a page share this key; only the better one is listed.
        private static string TwinKey(HelpTopic t)
        {
            return t.Tag == "3D" ? t.RelPath.Substring(3) : t.RelPath;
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
            if (exact.Count == 0)
                exact = Topics.Where(t => string.Equals(Path.GetFileNameWithoutExtension(t.RelPath), bare, StringComparison.OrdinalIgnoreCase)).ToList();
            return exact.OrderByDescending(t => Rank(t)).ThenBy(t => t.Tag == "2D" ? 0 : 1).ThenByDescending(t => t.Text.Length).FirstOrDefault();
        }

        // Of pages that share a name, the spreadsheet function page wins (vision tools first) over a Native Mode
        // command or another page; then the 2D help, then the longest page.
        private static int Rank(HelpTopic t)
        {
            if (!t.Spreadsheet) return 0;
            return t.RelPath.IndexOf("VisionTools/", StringComparison.OrdinalIgnoreCase) >= 0 ? 2 : 1;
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

        /// <summary>The function's syntax, e.g. "SetJobTimeOut(Image,Milliseconds)" (null when the help shows none):
        /// the curated count from real jobs when there is one (Formula.CuratedSignature, the same on every PC), else
        /// the line in its own help page (a "has the following syntax:" line first), else the widest one in the group
        /// pages that list it. Example calls (cell references, numbers, ranges, arithmetic) and prose are skipped.</summary>
        public Formula.Signature SignatureOf(string name)
        {
            var curated = Formula.CuratedSignature(name);
            if (curated != null) return curated;
            Formula.Signature s;
            lock (_signatures) if (_signatures.TryGetValue(name, out s)) return s;
            s = null;
            var rx = new Regex(CallPattern(name) + @"([^()]*)\)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
            var own = Find(name);
            if (own != null && string.Equals(own.Title, name, StringComparison.OrdinalIgnoreCase))
                s = SignaturesIn(own, name, rx).OrderBy(x => x.Value ? 0 : 1).Select(x => x.Key).FirstOrDefault();
            if (s == null)
            {
                // Group and VDA functions: one getter can be listed for several structures (GetArea of Blobs, Hist,
                // Image, ProfileArea3D...), so the widest of the listed syntaxes is kept.
                foreach (var c in TopicsMentioningFunction(name, 8).SelectMany(t => SignaturesIn(t, name, rx)).Select(x => x.Key))
                {
                    if (s == null) { s = c; continue; }
                    bool wider = c.Max < 0 || (s.Max >= 0 && c.Max > s.Max);
                    s = new Formula.Signature
                    {
                        Text = wider ? c.Text : s.Text,
                        Required = Math.Min(s.Required, c.Required),
                        Max = s.Max < 0 || c.Max < 0 ? -1 : Math.Max(s.Max, c.Max)
                    };
                }
            }
            lock (_signatures) _signatures[name] = s;
            return s;
        }

        // "The X function has the following syntax:" or "Syntax:" just before a syntax line
        private static readonly Regex SyntaxIntroRx = new Regex(@"(?i)(following syntax|syntax)\s*:\s*$");

        /// <summary>The parsed syntax lines for a function in a page, each with whether a "syntax:" introduction
        /// precedes it. Example calls (cell references, numbers, quotes, ranges, arithmetic) and prose are skipped.</summary>
        private static IEnumerable<KeyValuePair<Formula.Signature, bool>> SignaturesIn(HelpTopic t, string name, Regex rx)
        {
            foreach (Match m in rx.Matches(t.Text))
            {
                var p = m.Groups[1].Value;
                if (p.Trim().Length == 0 || p.Contains("\"") || !Regex.IsMatch(p, "[A-Za-z]")) continue;
                if (Regex.IsMatch(p, @"(^|,)\s*\$?[A-Za-z]{1,2}\$?[0-9]+\s*(?=,|$)") || Regex.IsMatch(p, @"(^|,)\s*-?[0-9]")) continue; // an example call
                var s = Formula.ParseSignature(name, p);
                if (s == null) continue;
                int lineStart = m.Index == 0 ? 0 : t.Text.LastIndexOf('\n', m.Index - 1) + 1;
                int prevStart = lineStart < 2 ? 0 : t.Text.LastIndexOf('\n', lineStart - 2) + 1;
                bool intro = SyntaxIntroRx.IsMatch(t.Text.Substring(prevStart, m.Index - prevStart));
                yield return new KeyValuePair<Formula.Signature, bool>(s, intro);
            }
        }

        /// <summary>For functions documented inside group pages (Math, Text, Logic, VDA...), find the topics
        /// that define "Name(" most prominently: a table row or syntax line that starts with it comes first.
        /// Whole names only, so "Max" does not match "GetMax(" and "Sum" does not match "CheckSum(".</summary>
        public List<HelpTopic> TopicsMentioningFunction(string name, int limit)
        {
            var lower = name.ToLowerInvariant();
            var call = CallRx(name);
            var def = DefinitionRx(name);
            var title = new Regex(@"(?<![a-z0-9_])" + Regex.Escape(lower) + @"(?![a-z0-9_])");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return Topics
                .Where(t => t.Spreadsheet && MayCall(t.TextLower, lower))
                .Select(t => new { t, c = Math.Min(100, call.Matches(t.Text).Count), d = def.IsMatch(t.Text) })
                .Where(x => x.c > 0 || x.d)
                .OrderByDescending(x => (x.d ? 100 : 0) + x.c + (title.IsMatch(x.t.TitleLower) ? 50 : 0))
                .ThenBy(x => x.t.Tag == "2D" ? 0 : 1)
                .Where(x => seen.Add(TwinKey(x.t)))
                .Take(limit)
                .Select(x => x.t)
                .ToList();
        }

        // A quick text test before the regexes: "name(", "name (" or a VDA row "name |" somewhere in the page.
        // Short names such as If or Or are in nearly every page, and the regexes are slow on all of them.
        private static bool MayCall(string lowerText, string lowerName)
        {
            for (int i = lowerText.IndexOf(lowerName, StringComparison.Ordinal); i >= 0; i = lowerText.IndexOf(lowerName, i + 1, StringComparison.Ordinal))
            {
                int j = i + lowerName.Length;
                if (j < lowerText.Length && lowerText[j] == ' ') j++;
                if (j < lowerText.Length && (lowerText[j] == '(' || lowerText[j] == '|')) return true;
            }
            return false;
        }

        /// <summary>The part of a help page about one function: from the row or syntax line that starts with
        /// "Name(" when there is one, else from its first call (null when the page has neither).</summary>
        public static string ExcerptAround(string text, string name, int radius)
        {
            var m = DefinitionRx(name).Match(text);
            if (!m.Success) m = CallRx(name).Match(text);
            if (!m.Success) return null;
            int i = m.Index;
            int s = i == 0 ? 0 : text.LastIndexOf('\n', i - 1) + 1;
            if (i - s > radius / 3) s = i - radius / 3;
            int e = Math.Min(text.Length, i + radius);
            return (s > 0 && text[s - 1] != '\n' ? "…" : "") + text.Substring(s, e - s) + (e < text.Length ? "…" : "");
        }

        // "Name(" as a whole word, or "Name (Params" at the start of a line or after "Syntax:"; the pattern ends after the "("
        private static string CallPattern(string name)
        {
            var n = Regex.Escape(name);
            return @"(?:(?<![A-Za-z0-9_])" + n + @"|" + SpacedStart + n + @" (?=(?-i:" + ParamList + @")))\(";
        }

        private static Regex CallRx(string name)
        {
            return new Regex(CallPattern(name), RegexOptions.IgnoreCase | RegexOptions.Multiline);
        }

        // a table row or syntax line that starts with "Name(Params)" (not an example such as "Sum(C3:C6)"),
        // or a VDA row "GetName | ..." (not a parameter row such as "Max | ...")
        private static Regex DefinitionRx(string name)
        {
            var n = Regex.Escape(name);
            var rx = @"^(?:" + CallPattern(name) + @")(?-i:(?!\s*[a-z]))(?!\s*\$?[A-Za-z]{1,2}\$?[0-9])[^()]*\)\s*(\||$)";
            if (Regex.IsMatch(name, "^(Get|Set|Is)[A-Z]")) rx += @"|^" + n + @"\s*\|";
            return new Regex(rx, RegexOptions.IgnoreCase | RegexOptions.Multiline);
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
