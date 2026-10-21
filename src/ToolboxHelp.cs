using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    /// <summary>In-Sight function reference tools backed by the locally installed help and the user's job library.</summary>
    public sealed partial class Toolbox
    {
        private void RegisterHelpTools(McpServer server)
        {
            server.Tools.Add(new ToolDef
            {
                Name = "lookup_function",
                Title = "Look up spreadsheet function",
                Description = "Reference for one In-Sight spreadsheet function (2D or 3D): the official help page from the locally installed In-Sight documentation (syntax, parameters, results, getters) with its docs.cognex.com link, notes measured in Vision Suite where the help is unclear (e.g. FindLine's region direction), plus real examples of how it is used in the user's own jobs (argument counts, typical values). Use before writing any formula you are not certain about.",
                InputSchema = S.Object(S.Props(
                    "name", S.Str("Function name, e.g. 'ExtractHistogram', 'FindPatMaxRedLine', 'HistThresh', 'PlotCircle'."),
                    "max_chars", S.Int("Maximum help text characters (default 9000).", 500, 60000),
                    "examples", S.Int("Number of examples from the user's jobs (default 8).", 0, 40)), "name"),
                Handler = LookupFunction
            });
            server.Tools.Add(new ToolDef
            {
                Name = "search_help",
                Title = "Search In-Sight help",
                Description = "Full-text search over the installed In-Sight Vision Suite spreadsheet help, 2D and 3D (functions, vision tools, communications, how-tos). Returns ranked topics with snippets and docs.cognex.com links; read one with read_help.",
                InputSchema = S.Object(S.Props(
                    "query", S.Str("Words or phrase, e.g. 'histogram contrast region', 'write image ftp', 'composite region subtract'."),
                    "limit", S.Int("Maximum results (default 10).", 1, 50)), "query"),
                Handler = SearchHelp
            });
            server.Tools.Add(new ToolDef
            {
                Name = "read_help",
                Title = "Read help topic",
                Description = "Returns the plain text of one In-Sight help topic (2D or 3D help) by title (e.g. 'ExtractHistogram', 'Math', 'Vision Data Access Functions') or by path from search_help, with its docs.cognex.com link. Long topics can be paged with offset.",
                InputSchema = S.Object(S.Props(
                    "topic", S.Str("Topic title or relative path."),
                    "offset", S.Int("Character offset for paging (default 0).", 0),
                    "max_chars", S.Int("Maximum characters (default 12000).", 500, 100000)), "topic"),
                Handler = ReadHelp
            });
            server.Tools.Add(new ToolDef
            {
                Name = "list_functions",
                Title = "List known functions",
                Description = "Lists spreadsheet function names known from the installed help and from the user's jobs, optionally filtered by a prefix/substring, with how often each is used in the user's jobs.",
                InputSchema = S.Object(S.Props(
                    "filter", S.Str("Optional substring, e.g. 'Hist', 'Plot', 'Edit', 'Find'."),
                    "used_only", S.Bool("Only functions that appear in the user's jobs (default false).")))
                ,
                Handler = ListFunctions
            });
        }

        private void RequireHelp()
        {
            if (Help.Topics.Count == 0)
                throw new ToolException("No In-Sight help found on this PC (looked for '...\\In-Sight Vision Suite Editors\\In-Sight\\<version>\\Docs\\Help_InSight'). Install In-Sight Vision Suite to enable function help.");
        }

        private ToolResult LookupFunction(JsonObject args)
        {
            var name = (args.Str("name") ?? "").Trim();
            if (name.EndsWith("()")) name = name.Substring(0, name.Length - 2);
            if (name.Length == 0) throw new ToolException("name is required");
            int maxChars = Json.AsInt(args["max_chars"] ?? 9000, 9000);
            int nEx = Json.AsInt(args["examples"] ?? 8, 8);
            var sb = new StringBuilder();

            if (Help.Topics.Count > 0)
            {
                var topic = Help.Find(name);
                if (topic != null && topic.Spreadsheet)
                {
                    sb.AppendLine("# " + topic.Title + "   (help: " + topic.RelPath + ", In-Sight " + (Install.ActiveEditor == null ? "?" : Install.ActiveEditor.Version) + ", " + topic.HelpLabel + " help)");
                    if (topic.Url != null) sb.AppendLine("Online: " + topic.Url);
                    if (topic.Tag == "2D" && !topic.In3D && Help.Find("3D/" + topic.RelPath) != null)
                        sb.AppendLine("The 3D help has its own version of this page: read_help topic='3D/" + topic.RelPath + "'.");
                    sb.AppendLine(topic.Text.Length <= maxChars ? topic.Text
                        : topic.Text.Substring(0, maxChars) + "\n… (truncated; read_help topic='" + topic.RelPath + "' offset=" + maxChars + " for more)");
                }
                else
                {
                    var group = Help.TopicsMentioningFunction(name, 3);
                    if (group.Count > 0)
                    {
                        sb.AppendLine("# " + name + " — documented within group topic(s):");
                        int budget = maxChars;
                        foreach (var t in group)
                        {
                            var ex = HelpIndex.ExcerptAround(t.Text, name, Math.Min(budget, 3500));
                            if (ex == null) continue;
                            sb.AppendLine("## " + t.Title + "  (" + t.RelPath + ", " + t.HelpLabel + ")" + (t.Url != null ? "  " + t.Url : ""));
                            sb.AppendLine(ex);
                            budget -= ex.Length;
                            if (budget < 500) break;
                        }
                    }
                    else
                    {
                        var hits = Help.Search(name, 5);
                        sb.AppendLine("No help topic named '" + name + "'." + (hits.Count > 0 ? " Closest topics:" : ""));
                        foreach (var h in hits) sb.AppendLine("- " + h.Topic.Title + " (" + h.Topic.RelPath + "): " + h.Snippet);
                    }
                }
            }
            else sb.AppendLine("(In-Sight help is not installed on this PC.)");

            // what testing in Vision Suite found where the help is unclear or wrong (reference card function-notes)
            var notes = Reference.FunctionNotes(name);
            if (notes.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("## Measured in Vision Suite (isvs://reference/function-notes)");
                foreach (var n in notes)
                {
                    sb.AppendLine("### " + n.Key);
                    sb.AppendLine(n.Value);
                }
            }

            var st = Library.Stat(name);
            sb.AppendLine();
            if (st == null) sb.AppendLine("Not used in any of the " + Library.FileCount + " jobs/snippets in the workspace.");
            else
            {
                sb.AppendLine("## In your jobs: " + st.Uses + " use(s) in " + st.Jobs.Count + " file(s); argument count " +
                    (st.MinArgs == st.MaxArgs ? st.MinArgs.ToString() : st.MinArgs + "–" + st.MaxArgs));
                foreach (var ex in st.Examples.Take(nEx))
                    sb.AppendLine("- " + Cfg.Display(ex.JobPath) + " " + ex.Address + ": " + Cell.Clip(ex.Expression, 220));
            }
            return new ToolResult().Text(sb.ToString().TrimEnd());
        }

        private ToolResult SearchHelp(JsonObject args)
        {
            RequireHelp();
            var hits = Help.Search(args.Str("query"), Json.AsInt(args["limit"] ?? 10, 10));
            if (hits.Count == 0) return new ToolResult().Text("No help topics matched.");
            var sb = new StringBuilder();
            foreach (var h in hits)
                sb.AppendLine("- " + h.Topic.Title + "  [" + h.Topic.RelPath + "]  (" + h.Topic.HelpLabel + ")\n  " + h.Snippet +
                    (h.Topic.Url != null ? "\n  " + h.Topic.Url : ""));
            return new ToolResult().Text(sb.ToString().TrimEnd());
        }

        private ToolResult ReadHelp(JsonObject args)
        {
            RequireHelp();
            var t = Help.Find(args.Str("topic"));
            if (t == null)
            {
                var hits = Help.Search(args.Str("topic"), 5);
                throw new ToolException("Topic not found. Did you mean: " + string.Join("; ", hits.Select(h => h.Topic.Title + " [" + h.Topic.RelPath + "]").ToArray()));
            }
            int offset = Json.AsInt(args["offset"] ?? 0, 0), max = Json.AsInt(args["max_chars"] ?? 12000, 12000);
            var text = t.Text;
            if (offset >= text.Length) return new ToolResult().Text("(offset beyond end; topic length " + text.Length + ")");
            var chunk = text.Substring(offset, Math.Min(max, text.Length - offset));
            var more = offset + chunk.Length < text.Length ? "\n\n… " + (text.Length - offset - chunk.Length) + " more characters (offset=" + (offset + chunk.Length) + ")" : "";
            return new ToolResult().Text("# " + t.Title + "  [" + t.RelPath + "]  (" + t.HelpLabel + ")" + (t.Url != null ? "\nOnline: " + t.Url : "") + "\n\n" + chunk + more);
        }

        private ToolResult ListFunctions(JsonObject args)
        {
            var filter = args.Str("filter") ?? "";
            bool usedOnly = args.Bool("used_only");
            var stats = Library.Stats;
            var names = new HashSet<string>(Help.FunctionNames, StringComparer.OrdinalIgnoreCase);
            foreach (var k in stats.Keys) names.Add(k);
            var list = names
                .Where(n => filter.Length == 0 || n.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(n => { FunctionStat s; stats.TryGetValue(n, out s); return new { n, uses = s == null ? 0 : s.Uses, doc = Help.FunctionNames.Contains(n) }; })
                .Where(x => !usedOnly || x.uses > 0)
                .OrderByDescending(x => x.uses).ThenBy(x => x.n, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var sb = new StringBuilder();
            sb.AppendLine(list.Count + " function(s)" + (filter.Length > 0 ? " matching '" + filter + "'" : "") + "  (uses = occurrences in your jobs; * = documented in the local In-Sight help)");
            foreach (var x in list.Take(600))
                sb.AppendLine(x.n + (x.doc ? "*" : "") + (x.uses > 0 ? "  " + x.uses : ""));
            return new ToolResult().Text(sb.ToString().TrimEnd());
        }
    }
}
