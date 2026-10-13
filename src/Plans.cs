using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace IsvsMcp
{
    /// <summary>
    /// Application plans: the In-Sight application graphs built into the exe (docs/reference/graphs), the router that
    /// picks one for the user's request, and the plan of one job (&lt;job folder&gt;\plan.json). The plan is a fixed
    /// graph of steps with one bounded loop (evaluate, refine, design). After every tool call AfterTool records what the
    /// tool did (evidence from the connector's own code, never Claude's words), checks the current step's gates, moves on
    /// while they pass and appends one "Plan:" line to the tool's result. In 1.2 the gates are advisory: nothing is
    /// refused. No threads, no network: an update is a small file read and write.
    /// </summary>
    public static partial class Plans
    {
        static readonly object Gate = new object();
        static readonly object GraphGate = new object();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>The toolbox whose config names the project and job folders; set when the plan tools are registered.</summary>
        public static Toolbox Tb;
        /// <summary>How long the last AfterTool took, in ms (the budget is 10 ms), and where the time went.</summary>
        public static double LastAfterToolMs;
        public static string LastAfterToolSplit = "";
        public const string PlanFileName = "plan.json";
        public const int BriefLimit = 2200;
        const int LedgerCap = 300, BufferCap = 200, LineLimit = 400;

        static Config Cfg { get { return Tb == null ? null : Tb.Cfg; } }

        // ================================================================= small helpers

        static string Fmt(double v)
        {
            if (double.IsNaN(v)) return "?";
            return Math.Abs(v - Math.Round(v)) < 0.05 ? Math.Round(v).ToString("0", Inv) : v.ToString("0.0", Inv);
        }

        static string Signed(int v) { return v >= 0 ? "+" + v : v.ToString(Inv); }
        static string Pct(double r) { return (r * 100).ToString(r >= 0.999 && r < 1 ? "0.0" : "0.#", Inv) + " %"; }
        static int N(JsonObject e) { return Json.AsInt(e["n"], 0); }
        static string Now() { return DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", Inv); }
        static string Clip(string s, int n) { return s == null || s.Length <= n ? s : s.Substring(0, Math.Max(0, n - 1)) + "…"; }
        static string Short(string cell)
        {
            if (cell == null) return "";
            foreach (var p in new[] { "Result_", "Setting_", "Speed_" }) if (cell.StartsWith(p, StringComparison.Ordinal)) return cell.Substring(p.Length);
            return cell;
        }

        static string Sha1(string text, int hex)
        {
            using (var sha = SHA1.Create())
            {
                var sb = new StringBuilder();
                foreach (var b in sha.ComputeHash(Encoding.UTF8.GetBytes(text))) sb.Append(b.ToString("x2", Inv));
                return sb.ToString().Substring(0, hex);
            }
        }

        static object Clone(object v) { return v == null ? null : Json.Parse(Json.Write(v)); }
        static List<JsonObject> Objs(object v) { var l = v as List<object>; return l == null ? new List<JsonObject>() : l.OfType<JsonObject>().ToList(); }
        static List<string> Strs(object v)
        {
            var l = v as List<object>;
            return l == null ? new List<string>() : l.Select(Json.AsString).Where(x => !string.IsNullOrEmpty(x)).ToList();
        }

        // ================================================================= graphs (parsed once)

        sealed class GraphSet
        {
            public JsonObject Spine, Index;
            public readonly Dictionary<string, JsonObject> Types = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, JsonObject> Blocks = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> Hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Problems = new List<string>();
            public double LoadMs;
        }

        static GraphSet _graphs;

        static GraphSet G
        {
            get
            {
                lock (GraphGate)
                {
                    if (_graphs != null) return _graphs;
                    var sw = Stopwatch.StartNew();
                    var g = new GraphSet();
                    foreach (var kv in Reference.EmbeddedFiles("graphs", ".json"))
                    {
                        JsonObject o = null;
                        try { o = Json.Parse(kv.Value) as JsonObject; }
                        catch (Exception ex) { g.Problems.Add(kv.Key + ": " + ex.Message); }
                        if (o == null) continue;
                        g.Hashes[kv.Key] = Sha1(kv.Value.Replace("\r\n", "\n"), 8);
                        var id = o.Str("id") ?? Path.GetFileNameWithoutExtension(kv.Key);
                        switch (o.Str("kind") ?? "")
                        {
                            case "index": g.Index = o; break;
                            case "type": g.Types[id] = o; break;
                            case "block": g.Blocks[id] = o; break;
                            default:
                                if (id == "spine") g.Spine = o;
                                else g.Problems.Add(kv.Key + ": unknown kind");
                                break;
                        }
                    }
                    if (g.Spine == null) g.Problems.Add("spine.json is missing");
                    if (g.Index == null) g.Problems.Add("types.json is missing");
                    g.LoadMs = sw.Elapsed.TotalMilliseconds;
                    _graphs = g;
                    return g;
                }
            }
        }

        public static JsonObject SpineGraph { get { return G.Spine; } }
        public static JsonObject IndexGraph { get { return G.Index; } }
        public static Dictionary<string, JsonObject> Overlays { get { return G.Types; } }
        public static Dictionary<string, JsonObject> BlockGraphs { get { return G.Blocks; } }
        /// <summary>Content hash per embedded graph file (first 8 hex of SHA-1), for version discipline.</summary>
        public static Dictionary<string, string> GraphHashes { get { return G.Hashes; } }
        public static List<string> GraphProblems { get { return G.Problems; } }
        public static double GraphLoadMs { get { return G.LoadMs; } }

        static List<JsonObject> TypeEntries { get { return G.Index == null ? new List<JsonObject>() : Objs(G.Index["types"]); } }
        static List<JsonObject> BlockEntries { get { return G.Index == null ? new List<JsonObject>() : Objs(G.Index["blocks"]); } }

        public static JsonObject TypeEntry(string id)
        {
            return TypeEntries.FirstOrDefault(t => string.Equals(t.Str("id"), id, StringComparison.OrdinalIgnoreCase));
        }

        static JsonObject OverlayOf(string id)
        {
            JsonObject o;
            return id != null && G.Types.TryGetValue(id, out o) ? o : null;
        }

        static JsonObject RouteOf(JsonObject entry)
        {
            var ov = OverlayOf(entry.Str("id"));
            return (ov != null ? ov.Obj("route") : null) ?? entry.Obj("route") ?? new JsonObject();
        }

        static string AskOf(JsonObject entry) { return RouteOf(entry).Str("ask") ?? entry.Str("ask"); }

        /// <summary>An event block of the route index, by P id ("P06") or name ("counters_reset").</summary>
        public static JsonObject BlockEntry(string idOrName)
        {
            return BlockEntries.FirstOrDefault(b => string.Equals(b.Str("id"), idOrName, StringComparison.OrdinalIgnoreCase) ||
                                                    string.Equals(b.Str("name"), idOrName, StringComparison.OrdinalIgnoreCase));
        }

        // ================================================================= router

        static readonly Dictionary<string, Regex> PhraseCache = new Dictionary<string, Regex>();
        static readonly Regex UnitNumberRx = new Regex(@"\d(?:[.,]\d+)?\s*(?:mm|µm|um|microns?|deg|degrees?|°|inch(?:es)?|in\.|"")(?![a-z])", RegexOptions.CultureInvariant);
        static readonly Regex PlusMinusRx = new Regex(@"±|\+/-|\+-|plus or minus|plus/minus", RegexOptions.CultureInvariant);
        static readonly Regex AllNRx = new Regex(@"\ball (?:the )?\d+\b|\b\d+ of the\b|\beach of the \d+\b", RegexOptions.CultureInvariant);

        /// <summary>The phrase on word boundaries in lower-cased text.</summary>
        static bool Has(string text, string phrase)
        {
            Regex rx;
            lock (PhraseCache)
            {
                if (!PhraseCache.TryGetValue(phrase, out rx))
                {
                    rx = new Regex("(?<![a-z0-9])" + Regex.Escape(phrase.ToLowerInvariant()) + "(?![a-z0-9])", RegexOptions.CultureInvariant);
                    PhraseCache[phrase] = rx;
                }
            }
            return rx.IsMatch(text);
        }

        /// <summary>What the router weighs besides the request.</summary>
        public sealed class RouteInput
        {
            public string Request = "";
            public List<string> Labels = new List<string>();
            public string Model;
            public int MultiBlobImages;
            public string MemoryType;
        }

        /// <summary>
        /// Deterministic routing: score = keywords (capped at 12) + labels + signals + project memory per type. Confident:
        /// top score 5 or more and 3 ahead. Composite: two types at 5 or more that list each other. Otherwise ambiguous,
        /// with the questions of the top two types. A type given by Claude skips the scoring (eligibility only).
        /// </summary>
        public static JsonObject Route(RouteInput inp, string forced)
        {
            var text = Regex.Replace((inp.Request ?? "").ToLowerInvariant(), @"\s+", " ").Trim();
            var defaults = G.Index == null ? null : G.Index.Obj("defaults");
            var neutral = new HashSet<string>(Strs(defaults == null ? null : defaults["neutral_labels"]), StringComparer.OrdinalIgnoreCase);
            var classes = inp.Labels.Select(l => (l ?? "").Trim().ToLowerInvariant()).Where(l => l.Length > 0 && !neutral.Contains(l)).Distinct().ToList();
            bool l38 = !string.IsNullOrEmpty(inp.Model) && Setup.ModelKey(inp.Model).StartsWith("L38");
            var cam = string.IsNullOrEmpty(inp.Model) || l38 ? null : Reference.Camera(inp.Model);
            bool? colour = l38 ? false : cam == null ? (bool?)null : cam.Color;
            var signals = new Dictionary<string, bool>
            {
                { "unit_number", UnitNumberRx.IsMatch(text) },
                { "plus_minus", PlusMinusRx.IsMatch(inp.Request ?? "") },
                { "all_n", AllNRx.IsMatch(text) },
                { "multi_blob", inp.MultiBlobImages >= 3 },
                { "many_classes", classes.Count >= 3 },
                { "l38_camera", l38 }
            };
            var defaultWeights = defaults == null ? null : defaults.Obj("signals");
            var warnings = new List<string>();
            var cands = new List<JsonObject>();
            var raw = new Dictionary<string, int>();
            foreach (var t in TypeEntries)
            {
                var id = t.Str("id");
                var r = RouteOf(t);
                var why = new List<object>();
                int k = 0;
                foreach (var src in new[] { r.Obj("keywords"), r.Obj("negative") })
                    if (src != null)
                        foreach (var kv in src)
                            if (Has(text, kv.Key)) { int w = Json.AsInt(kv.Value); k += w; why.Add("'" + kv.Key + "' " + Signed(w)); }
                k = Math.Min(k, 12);
                int l = 0;
                if (classes.Count > 0)
                {
                    var pairs = (r.Arr("label_classes") ?? new List<object>()).OfType<List<object>>()
                        .Select(p => p.Select(x => (Json.AsString(x) ?? "").ToLowerInvariant()).ToList()).ToList();
                    if (pairs.Any(p => p.Count == classes.Count && p.All(classes.Contains))) { l = 4; why.Add("labels " + string.Join("/", classes.ToArray()) + " +4"); }
                    else
                    {
                        var hit = classes.FirstOrDefault(c => pairs.Any(p => p.Contains(c)));
                        if (hit != null) { l = 2; why.Add("label '" + hit + "' +2"); }
                    }
                }
                var weights = new Dictionary<string, int>();
                if (defaultWeights != null) foreach (var kv in defaultWeights) weights[kv.Key] = Json.AsInt(kv.Value);
                var own = r.Obj("signals");
                if (own != null) foreach (var kv in own) weights[kv.Key] = Json.AsInt(kv.Value);
                int s = 0;
                foreach (var kv in weights)
                {
                    bool on;
                    if (signals.TryGetValue(kv.Key, out on) && on) { s += kv.Value; why.Add(kv.Key.Replace('_', ' ') + " " + Signed(kv.Value)); }
                }
                int m = inp.MemoryType != null && string.Equals(inp.MemoryType, id, StringComparison.OrdinalIgnoreCase) ? 3 : 0;
                if (m > 0) why.Add("project memory +3");
                var cand = Json.Obj("type", id, "title", t.Str("title"), "score", 0, "why", why);
                var req = t.Obj("requires");
                if (req != null && req.Bool("colour_camera") && colour == false)
                {
                    s -= 10;
                    why.Add("mono camera -10");
                    cand["eligible"] = false;
                    if (k + l > 0 || string.Equals(forced, id, StringComparison.OrdinalIgnoreCase))
                        warnings.Add(t.Str("title") + " needs a colour camera; " + inp.Model + " is mono (pick the colour model of the family).");
                }
                cand["score"] = k + l + s + m;
                raw[id] = k + l + m;
                cands.Add(cand);
            }
            var ranked = cands.OrderByDescending(c => Json.AsInt(c["score"])).ToList();
            string status, primary = null, secondary = null;
            if (!string.IsNullOrEmpty(forced))
            {
                var t = TypeEntry(forced);
                if (t == null) throw new ToolException("Unknown type '" + forced + "'. Types: " + string.Join(", ", TypeEntries.Select(x => x.Str("id")).ToArray()) + ".");
                primary = t.Str("id");
                status = "chosen";
                var c = ranked.First(x => x.Str("type") == primary);
                ranked.Remove(c);
                ranked.Insert(0, c);
            }
            else
            {
                var top = ranked.Count > 0 ? ranked[0] : null;
                var second = ranked.Count > 1 ? ranked[1] : null;
                int ts = top == null ? 0 : Json.AsInt(top["score"]), ss = second == null ? int.MinValue / 2 : Json.AsInt(second["score"]);
                if (second != null && ts >= 5 && ss >= 5 && Combines(top.Str("type"), second.Str("type")))
                {
                    status = "composite"; primary = top.Str("type"); secondary = second.Str("type");
                }
                else if (top != null && ts >= 5 && ts - ss >= 3) { status = "confident"; primary = top.Str("type"); }
                else status = "ambiguous";
            }
            var res = new JsonObject();
            res["status"] = status;
            res["primary"] = primary;
            if (secondary != null) res["secondary"] = secondary;
            // the top four, plus any type the request names that lost points (a colour check on a mono camera)
            res["candidates"] = ranked.Take(4).Concat(ranked.Skip(4).Where(c => raw[c.Str("type")] > 0)).Cast<object>().ToList();
            if (status == "ambiguous")
            {
                // the questions of the two strongest types the request touches (an ineligible one counts by its words)
                var asks = cands.Where(c => raw[c.Str("type")] > 0).OrderByDescending(c => raw[c.Str("type")]).ThenByDescending(c => Json.AsInt(c["score"]))
                                .Take(2).Select(c => AskOf(TypeEntry(c.Str("type")))).Where(a => a != null).ToList();
                res["ask"] = asks.Count > 0 ? string.Join(" Or: ", asks.ToArray())
                    : "What must the job decide: whether a part or feature is there, which way it faces, how many there are, a size, a defect, a code or text?";
            }
            if (warnings.Count > 0) res["warnings"] = warnings.Cast<object>().ToList();
            res["blocks"] = SuggestBlocks(text);
            return res;
        }

        static bool Combines(string a, string b)
        {
            var ra = TypeEntry(a) == null ? null : RouteOf(TypeEntry(a));
            var rb = TypeEntry(b) == null ? null : RouteOf(TypeEntry(b));
            return ra != null && rb != null && Strs(ra["combines_with"]).Contains(b) && Strs(rb["combines_with"]).Contains(a);
        }

        /// <summary>Event blocks whose triggers score 3 or more: suggested, never added silently.</summary>
        static List<object> SuggestBlocks(string text)
        {
            var list = new List<object>();
            foreach (var b in BlockEntries)
            {
                var tr = b.Obj("triggers");
                if (tr == null) continue;
                int score = 0;
                var hits = new List<string>();
                foreach (var kv in tr) if (Has(text, kv.Key)) { score += Json.AsInt(kv.Value); hits.Add(kv.Key); }
                if (score >= 3)
                    list.Add(Json.Obj("id", b.Str("id"), "name", b.Str("name"), "title", b.Str("title"), "seen", b.Str("seen"), "score", score,
                                      "why", hits.Cast<object>().ToList(), "fragment", b.Str("fragment") != null));
            }
            return list.OfType<JsonObject>().OrderByDescending(x => Json.AsInt(x["score"])).Cast<object>().ToList();
        }

        // ================================================================= resolving a plan's graph

        /// <summary>
        /// spine + type overlay + variant + second type (composite) + blocks (alphabetical) + approvals. The overlay
        /// appends to a node's "do", adds gates or replaces the parameters of a gate of the same kind, and sets the
        /// other fields. The result is frozen in plan.json.
        /// </summary>
        static JsonObject Resolve(string typeId, string variantId, string secondary, List<string> blocks, List<string> approvals, List<string> notes)
        {
            var g = G;
            var entry = TypeEntry(typeId);
            if (entry == null || g.Spine == null) throw new ToolException("Unknown type '" + typeId + "'.");
            var ov = OverlayOf(typeId);
            var nodes = Objs(Clone(g.Spine["nodes"]));
            var map = nodes.ToDictionary(n => n.Str("id"), StringComparer.Ordinal);
            var res = new JsonObject();
            res["type"] = entry.Str("id");
            res["title"] = (ov ?? entry).Str("title");
            res["depth"] = ov != null ? "overlay" : "index";
            if (ov != null && ov.Str("summary") != null) res["summary"] = ov.Str("summary");
            if (ov != null && ov.Str("evidence") != null) res["evidence"] = ov.Str("evidence");
            res["playbook"] = (ov != null ? ov.Str("playbook") : null) ?? entry.Str("playbook");
            if (entry.Str("note") != null) res["note"] = entry.Str("note");
            if (entry.Arr("cards") != null) res["cards"] = Clone(entry["cards"]);
            if (entry["families"] != null) res["families"] = entry["families"];
            JsonObject variant = null;
            if (ov != null)
            {
                MergeNodes(map, ov.Obj("nodes"));
                var vs = Objs(ov["variants"]);
                variant = string.IsNullOrEmpty(variantId) ? vs.FirstOrDefault(v => v.Bool("default")) ?? vs.FirstOrDefault()
                                                          : vs.FirstOrDefault(v => string.Equals(v.Str("id"), variantId, StringComparison.OrdinalIgnoreCase));
                if (variant == null && !string.IsNullOrEmpty(variantId))
                    throw new ToolException("Type '" + typeId + "' has no variant '" + variantId + "'. Variants: " + string.Join(", ", vs.Select(v => v.Str("id")).ToArray()) + ".");
                if (variant != null) MergeNodes(map, variant.Obj("nodes"));
                res["variants"] = vs.Select(v => (object)Json.Obj("id", v.Str("id"), "when", v.Str("when"), "default", v.Bool("default"), "requires", Clone(v["requires"]))).ToList();
                if (ov["functions"] != null) res["functions"] = Clone(ov["functions"]);
                if (ov["pitfalls"] != null) res["pitfalls"] = Clone(ov["pitfalls"]);
                if (ov.Obj("blocks") != null) res["suggest_blocks"] = Clone(ov["blocks"]);
            }
            else if (!string.IsNullOrEmpty(variantId)) notes.Add("'" + typeId + "' has no variants yet (route index only): variant ignored.");
            if (variant != null)
            {
                var vi = Json.Obj("id", variant.Str("id"), "when", variant.Str("when"));
                if (variant.Str("build_note") != null) vi["build_note"] = variant.Str("build_note");
                if (variant["requires"] != null) vi["requires"] = Clone(variant["requires"]);
                if (variant.Obj("patch") != null) vi["patch"] = Clone(variant["patch"]);
                res["variant"] = vi;
                if (variant.Has("fragment")) map["design"]["fragment"] = variant["fragment"];
            }
            if (!string.IsNullOrEmpty(secondary))
            {
                var e2 = TypeEntry(secondary);
                var ov2 = OverlayOf(secondary);
                res["secondary"] = Json.Obj("type", secondary, "title", e2 == null ? secondary : e2.Str("title"), "playbook", ov2 != null ? ov2.Str("playbook") : e2 == null ? null : e2.Str("playbook"));
                if (ov2 != null)
                {
                    var label = "(" + (ov2.Str("title") ?? secondary) + ") ";
                    MergeSecondary(map, ov2.Obj("nodes"), label);
                    var v2 = Objs(ov2["variants"]).FirstOrDefault(v => v.Bool("default"));
                    if (v2 != null) MergeSecondary(map, v2.Obj("nodes"), label);
                }
            }
            var bl = new List<object>();
            foreach (var name in blocks.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal))
            {
                var be = BlockEntry(name);
                if (be == null) throw new ToolException("Unknown block '" + name + "'. Blocks: " + string.Join(", ", BlockEntries.Select(x => x.Str("id") + " " + x.Str("name")).ToArray()) + ".");
                JsonObject bg = null;
                if (be.Str("fragment") != null) g.Blocks.TryGetValue(be.Str("fragment"), out bg);
                var b = Json.Obj("id", be.Str("id"), "name", be.Str("name"), "title", be.Str("title"), "card", be.Str("card"), "seen", be.Str("seen"));
                b["online_only"] = Clone(be["online_only"]) ?? new List<object>();
                b["camera_checks"] = bg != null && bg["camera_checks"] != null ? Clone(bg["camera_checks"]) : new List<object>();
                b["fragment"] = bg != null && bg.Obj("fragment") != null;
                if (bg != null)
                {
                    b["version"] = bg.Str("version");
                    MergeNodes(map, bg.Obj("nodes"));
                }
                bl.Add(b);
            }
            res["blocks"] = bl;
            res["approvals"] = approvals.Cast<object>().ToList();
            res["nodes"] = nodes.Cast<object>().ToList();
            res["edges"] = Clone(g.Spine["edges"]);
            res["rules"] = Clone(g.Spine["rules"]);
            res["versions"] = Json.Obj("spine", g.Spine.Str("version"), "type", ov != null ? ov.Str("version") : G.Index.Str("version"));
            return res;
        }

        static void MergeNodes(Dictionary<string, JsonObject> map, JsonObject patch)
        {
            if (patch == null) return;
            foreach (var kv in patch)
            {
                JsonObject node;
                var p = kv.Value as JsonObject;
                if (p == null || !map.TryGetValue(kv.Key, out node)) continue;
                foreach (var f in p)
                {
                    if (f.Key == "do")
                    {
                        var list = node.Arr("do") ?? new List<object>();
                        list.AddRange(Strs(f.Value).Cast<object>());
                        node["do"] = list;
                    }
                    else if (f.Key == "gates")
                    {
                        var gates = node.Arr("gates") ?? new List<object>();
                        foreach (var g in Objs(f.Value))
                        {
                            var same = gates.OfType<JsonObject>().FirstOrDefault(x => x.Str("kind") == g.Str("kind"));
                            if (same == null) gates.Add(Clone(g));
                            else foreach (var gk in g) same[gk.Key] = Clone(gk.Value);
                        }
                        node["gates"] = gates;
                    }
                    else if (f.Key == "on_fail")
                    {
                        var of = node.Obj("on_fail") ?? new JsonObject();
                        var src = f.Value as JsonObject;
                        if (src != null) foreach (var x in src) of[x.Key] = x.Value;
                        node["on_fail"] = of;
                    }
                    else node[f.Key] = Clone(f.Value);
                }
            }
        }

        /// <summary>The second type of a composite plan adds its steps (marked with its title) and its design
        /// requirements; its evaluate gates stay out, because the first type's labels decide.</summary>
        static void MergeSecondary(Dictionary<string, JsonObject> map, JsonObject patch, string label)
        {
            if (patch == null) return;
            foreach (var kv in patch)
            {
                JsonObject node;
                var p = kv.Value as JsonObject;
                if (p == null || !map.TryGetValue(kv.Key, out node)) continue;
                var adds = Strs(p["do"]);
                if (adds.Count > 0)
                {
                    var list = node.Arr("do") ?? new List<object>();
                    list.AddRange(adds.Select(x => (object)(label + x)));
                    node["do"] = list;
                }
                if (kv.Key != "design") continue;
                foreach (var g in Objs(p["gates"]).Where(x => x.Str("kind") == "design_has"))
                {
                    var gates = node.Arr("gates") ?? new List<object>();
                    var same = gates.OfType<JsonObject>().FirstOrDefault(x => x.Str("kind") == "design_has");
                    if (same == null) { gates.Add(Clone(g)); node["gates"] = gates; continue; }
                    var fn = same.Obj("functions") ?? new JsonObject();
                    var add = g.Obj("functions");
                    if (add != null) foreach (var f in add) fn[f.Key] = Math.Max(Json.AsInt(fn[f.Key], 0), Json.AsInt(f.Value, 1));
                    same["functions"] = fn;
                    foreach (var key in new[] { "results", "settings" })
                    {
                        var have = Strs(same[key]);
                        foreach (var x in Strs(g[key])) if (!have.Contains(x)) have.Add(x);
                        same[key] = have.Cast<object>().ToList();
                    }
                }
            }
        }

        // ================================================================= starter design

        /// <summary>The variant's fragment with its patch, the blocks' rows and every {"img":"w"|"h","f":x} size resolved
        /// to pixels for a w x h image; null when the variant has no fragment (Edge AI, index-only types).</summary>
        static JsonObject StarterLayout(JsonObject resolved, int w, int h)
        {
            var ov = OverlayOf(resolved.Str("type"));
            var design = Objs(resolved["nodes"]).FirstOrDefault(n => n.Str("id") == "design");
            var fragName = design == null ? null : design.Str("fragment");
            if (ov == null || fragName == null || ov.Obj("fragments") == null) return null;
            var frag = ov.Obj("fragments").Obj(fragName);
            if (frag == null) return null;
            var layout = (JsonObject)Clone(frag);
            var variant = resolved.Obj("variant");
            ApplyPatch(layout, variant == null ? null : variant.Obj("patch"));
            foreach (var b in Objs(resolved["blocks"]))
            {
                JsonObject bg;
                var be = BlockEntry(b.Str("name"));
                if (be == null || be.Str("fragment") == null || !G.Blocks.TryGetValue(be.Str("fragment"), out bg) || bg.Obj("fragment") == null) continue;
                foreach (var key in new[] { "settings", "steps", "results", "tables" })
                {
                    var add = bg.Obj("fragment").Arr(key);
                    if (add == null) continue;
                    var list = layout.Arr(key) ?? new List<object>();
                    list.AddRange(Objs(Clone(add)).Cast<object>());
                    layout[key] = list;
                }
            }
            return (JsonObject)ResolveSizes(layout, w, h);
        }

        /// <summary>A variant patch: {"settings": {"TrainBack": {"build_trigger": false}}} changes the named item.</summary>
        static void ApplyPatch(JsonObject layout, JsonObject patch)
        {
            if (patch == null) return;
            foreach (var kv in patch)
            {
                var byName = kv.Value as JsonObject;
                IEnumerable<JsonObject> items;
                if (kv.Key == "rows") items = Objs(layout["steps"]).SelectMany(s => Objs(s["rows"]));
                else if (kv.Key == "settings" || kv.Key == "results" || kv.Key == "tables" || kv.Key == "steps") items = Objs(layout[kv.Key]);
                else { layout[kv.Key] = Clone(kv.Value); continue; }
                if (byName == null) continue;
                foreach (var item in items.ToList())
                {
                    var change = byName.Obj(item.Str("name") ?? "");
                    if (change != null) foreach (var c in change) item[c.Key] = Clone(c.Value);
                }
            }
        }

        static object ResolveSizes(object v, int w, int h)
        {
            var o = v as JsonObject;
            if (o != null)
            {
                if (o.Count == 2 && o.Has("img") && o.Has("f"))
                    return JsonNumber.From((long)Math.Round((o.Str("img") == "h" ? h : w) * o.Num("f")));
                var copy = new JsonObject();
                foreach (var kv in o) copy[kv.Key] = ResolveSizes(kv.Value, w, h);
                return copy;
            }
            var l = v as List<object>;
            if (l != null) return l.Select(x => ResolveSizes(x, w, h)).ToList();
            return v;
        }

        static readonly string[] GoodClasses = { "good", "forward", "present", "ok", "pass", "full", "complete" };

        /// <summary>Writes Claude-Designs/&lt;Job&gt;.design.json (or &lt;Job&gt;.starter.design.json when a design that
        /// the plan did not write is already there). Returns the path relative to the job folder, or null.</summary>
        static string WriteStarter(PlanDoc p, List<string> notes)
        {
            var resolved = p.Resolved;
            var job = p.O.Str("job") ?? "Job";
            var sets = JobFolders.Load(p.Folder);
            int w = sets == null ? 0 : sets.Width, h = sets == null ? 0 : sets.Height;
            string sizeFrom = "the images (images.json)";
            if (w <= 0 || h <= 0)
            {
                var cam = Cfg == null || string.IsNullOrEmpty(Cfg.DefaultModel) ? null : Reference.Camera(Cfg.DefaultModel);
                if (cam != null && cam.Width > 0) { w = cam.Width; h = cam.Height; sizeFrom = "the camera " + Cfg.DefaultModel; }
                else { w = 2448; h = 2048; sizeFrom = "a default 2448x2048 (no image size known yet)"; }
            }
            var layout = StarterLayout(resolved, w, h);
            if (layout == null) return null;
            var lay = new JsonObject();
            lay["title"] = job.ToUpperInvariant();
            foreach (var kv in layout) lay[kv.Key] = kv.Value;
            var d = new JsonObject();
            d["about_this_file"] = "Starter design from the application plan (" + resolved.Str("type") + (resolved.Obj("variant") != null ? "/" + resolved.Obj("variant").Str("id") : "") +
                                   "), sized for " + w + "x" + h + " from " + sizeFrom + ". Move the regions to the measured positions, then " +
                                   "import_to_vision_suite spec_file=<this file> dry_run=true and preview_sheet spec_file=<this file>.";
            if (resolved.Str("summary") != null) d["about"] = resolved.Str("summary");
            d["start_from"] = "blank";
            d["save_as"] = job + ".jobx";
            if (sets != null)
            {
                var img = sets.Train.FirstOrDefault(f => GoodClasses.Contains((sets.LabelOf(f) ?? "").ToLowerInvariant())) ?? sets.Train.FirstOrDefault();
                if (img != null) d["image"] = img;
            }
            var build = Objs(resolved["nodes"]).FirstOrDefault(n => n.Str("id") == "build");
            if (build != null && build.Obj("verify") != null) d["verify"] = Clone(build["verify"]);
            d["layout"] = lay;
            var text = Json.Write(d, true);
            var path = JobPackage.DesignPath(Path.Combine(p.Folder, job + ".jobx"));
            if (File.Exists(path))
            {
                // overwrite only the starter this plan wrote and nobody changed since
                string old = null;
                try { old = File.ReadAllText(path, Encoding.UTF8); } catch (Exception) { }
                if (old == null || Sha1(old, 10) != p.O.Str("starter_hash"))
                {
                    path = Path.Combine(Path.GetDirectoryName(path), job + ".starter.design.json");
                    string alt = null;
                    try { if (File.Exists(path)) alt = File.ReadAllText(path, Encoding.UTF8); } catch (Exception) { }
                    if (alt != null && Sha1(alt, 10) != p.O.Str("starter_hash"))
                    {
                        notes.Add("The starter design was changed since the plan wrote it, so it stays as it is: add the new rows yourself (job_plan status detail=full).");
                        return "Claude-Designs/" + Path.GetFileName(path);
                    }
                    notes.Add("A design of " + job + " already exists, so the starter went to " + Path.GetFileName(path) + ".");
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Files.WriteAtomic(path, text);
            p.O["starter_hash"] = Sha1(text, 10);
            p.O["starter_size"] = Json.Arr(w, h);
            return "Claude-Designs/" + Path.GetFileName(path);
        }

        // ================================================================= plan.json

        sealed class PlanDoc
        {
            public string Folder, Path;
            public JsonObject O;
            public int LoadedRev, LoadedMaxN;
            /// <summary>The file's text as loaded: when it is still the same, nobody else wrote meanwhile.</summary>
            public string LoadedText;
            public JsonObject Resolved { get { return O.Obj("resolved"); } }
            public string Node { get { return O.Str("node"); } set { O["node"] = value; } }

            public List<object> Ledger
            {
                get
                {
                    var l = O.Arr("ledger");
                    if (l == null) { l = new List<object>(); O["ledger"] = l; }
                    return l;
                }
            }

            public int MaxN { get { return Ledger.OfType<JsonObject>().Select(N).DefaultIfEmpty(0).Max(); } }

            public JsonObject State(string id)
            {
                var all = O.Obj("nodes");
                if (all == null) { all = new JsonObject(); O["nodes"] = all; }
                var s = all.Obj(id);
                if (s == null) { s = Json.Obj("state", "todo"); all[id] = s; }
                return s;
            }

            public JsonObject Loop
            {
                get
                {
                    var l = O.Obj("loop");
                    if (l == null) { l = Json.Obj("count", 0, "cap", 5, "calibration_done", false); O["loop"] = l; }
                    return l;
                }
            }

            public List<string> Order { get { return Objs(Resolved["nodes"]).Select(n => n.Str("id")).ToList(); } }
            public JsonObject Def(string id) { return Objs(Resolved["nodes"]).FirstOrDefault(n => n.Str("id") == id); }
            public int Index(string id) { return Order.IndexOf(id); }
        }

        static PlanDoc LoadPlan(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return null;
            var path = Path.Combine(folder, PlanFileName);
            if (!File.Exists(path)) return null;
            JsonObject o = null;
            string text = null;
            try { text = Files.ReadText(path); o = text == null ? null : Json.Parse(text) as JsonObject; }
            catch (Exception ex) { Log.Write("plan.json in " + folder + " does not parse (" + ex.Message + "): renamed .bad"); }
            if (o == null || o.Obj("resolved") == null)
            {
                try { File.Move(path, path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bad"); } catch (Exception) { }
                return null;
            }
            var p = new PlanDoc { Folder = folder, Path = path, O = o, LoadedRev = Json.AsInt(o["rev"], 0), LoadedText = text };
            p.LoadedMaxN = p.MaxN;
            return p;
        }

        /// <summary>Atomic write. A writer that is behind (another chat wrote meanwhile) keeps the other writer's ledger
        /// entries and renumbers its own after them; on the position, the last writer wins.</summary>
        static void SavePlan(PlanDoc p)
        {
            var diskText = File.Exists(p.Path) ? Files.ReadText(p.Path) : null;
            if (diskText != null && !ReferenceEquals(diskText, p.LoadedText))
            {
                try
                {
                    var disk = Json.Parse(diskText) as JsonObject;
                    int diskRev = disk == null ? 0 : Json.AsInt(disk["rev"], 0);
                    if (disk != null && diskRev != p.LoadedRev && disk.Str("plan_id") == p.O.Str("plan_id"))
                    {
                        var theirs = Objs(disk["ledger"]).Where(e => N(e) > p.LoadedMaxN).ToList();
                        if (theirs.Count > 0)
                        {
                            var mine = p.Ledger.OfType<JsonObject>().Where(e => N(e) > p.LoadedMaxN).ToList();
                            var merged = p.Ledger.OfType<JsonObject>().Where(e => N(e) <= p.LoadedMaxN).Concat(theirs).ToList();
                            int next = merged.Select(N).DefaultIfEmpty(0).Max();
                            foreach (var e in mine) { e["n"] = ++next; merged.Add(e); }
                            p.O["ledger"] = merged.Cast<object>().ToList();
                        }
                        p.O["rev"] = diskRev;
                    }
                }
                catch (Exception) { }
            }
            // keep the file small: the newest entries, and design facts only on the last dry runs
            var ledger = p.Ledger;
            while (ledger.Count > LedgerCap) ledger.RemoveAt(0);
            int keepFacts = 3;
            for (int i = ledger.Count - 1; i >= 0; i--)
            {
                var e = ledger[i] as JsonObject;
                if (e == null || e.Obj("facts") == null) continue;
                if (keepFacts-- <= 0) e.Remove("facts");
            }
            p.O["rev"] = Json.AsInt(p.O["rev"], 0) + 1;
            p.O["updated"] = Now();
            var text = Json.Write(p.O, true);
            Files.WriteAtomic(p.Path, text);
            p.LoadedText = text;
            p.LoadedRev = Json.AsInt(p.O["rev"], 0);
            p.LoadedMaxN = p.MaxN;
            FlushMemory();
        }

        // automatic memory entries of one update, written together (one read and one write of the memory file)
        static readonly List<KeyValuePair<string, JsonObject>> MemQueue = new List<KeyValuePair<string, JsonObject>>();

        static void MemAuto(string project, string kind, string key, object value, string text, JsonObject extra)
        {
            if (!string.IsNullOrEmpty(project)) MemQueue.Add(new KeyValuePair<string, JsonObject>(project, Memory.Spec(kind, key, value, text, extra)));
        }

        static void FlushMemory()
        {
            if (MemQueue.Count == 0) return;
            var batch = MemQueue.ToList();
            MemQueue.Clear();
            foreach (var g in batch.GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)) Memory.AutoAll(g.Key, g.Select(x => x.Value).ToList());
        }

        // the pre-plan buffer: evidence from before job_plan start, per project folder (in memory only)
        static readonly Dictionary<string, List<JsonObject>> Buffer = new Dictionary<string, List<JsonObject>>(StringComparer.OrdinalIgnoreCase);

        static string BufferKey(string project) { return (project ?? "").TrimEnd('\\'); }

        static void ToBuffer(string project, JsonObject e)
        {
            List<JsonObject> list;
            if (!Buffer.TryGetValue(BufferKey(project), out list)) { list = new List<JsonObject>(); Buffer[BufferKey(project)] = list; }
            list.Add(e);
            while (list.Count > BufferCap) list.RemoveAt(0);
        }

        static string JobFolderOf(Config cfg)
        {
            if (cfg == null || string.IsNullOrEmpty(cfg.JobFolder) || !Directory.Exists(cfg.JobFolder)) return null;
            // a job folder of another project is not this project's job
            if (!string.IsNullOrEmpty(cfg.DefaultProject) && Directory.Exists(cfg.DefaultProject) && !Setup.IsInside(cfg.JobFolder, cfg.DefaultProject)) return null;
            return cfg.JobFolder;
        }

        static string ProjectOf(Config cfg, string jobFolder)
        {
            if (cfg != null && !string.IsNullOrEmpty(cfg.DefaultProject) && Directory.Exists(cfg.DefaultProject)) return cfg.DefaultProject;
            return jobFolder == null ? null : Path.GetDirectoryName(jobFolder.TrimEnd('\\'));
        }

        // ================================================================= evidence

        static readonly HashSet<string> Observed = new HashSet<string>
        {
            "contact_sheet", "view_image", "analyze_image", "image_sets", "preview_sheet", "import_to_vision_suite",
            "vision_suite_run_images", "document_job", "vision_suite_snapshot"
        };

        static readonly Regex CountRx = new Regex(@"(\d+) (?:bright |dark )?(?:blob\(s\)|ring\(s\))", RegexOptions.CultureInvariant);

        static string NameOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try { return Path.GetFileName(path.TrimEnd('\\', '/')); } catch (ArgumentException) { return path; }
        }

        /// <summary>One ledger entry for a tool result: the tool's Evidence when it gives one (per-image values are used
        /// now and never kept), otherwise what the call itself shows ({tool, mode, image}). Failed calls without
        /// evidence are not recorded.</summary>
        static JsonObject Entry(string tool, JsonObject args, ToolResult r)
        {
            args = args ?? new JsonObject();
            var ev = r.Evidence;
            if (r.IsError && ev == null) return null;
            var e = new JsonObject();
            e["n"] = 0;
            e["at"] = DateTime.Now.ToString("HH:mm:ss", Inv);
            e["tool"] = tool;
            switch (tool)
            {
                case "contact_sheet":
                    if (r.Structured != null && r.Structured["total"] != null) e["images"] = r.Structured["total"];
                    break;
                case "view_image":
                case "vision_suite_snapshot":
                    var img = NameOf(args.Str("path") ?? args.Str("image"));
                    if (img != null) e["image"] = img;
                    break;
                case "analyze_image":
                    e["mode"] = args.Str("mode");
                    if (args.Str("path") != null) e["image"] = NameOf(args.Str("path"));
                    if (args.Str("mode") == "blobs" || args.Str("mode") == "rings")
                    {
                        var first = r.Content.OfType<JsonObject>().Select(c => c.Str("text")).FirstOrDefault(t => t != null) ?? "";
                        var m = CountRx.Match(first);
                        if (m.Success) e["count"] = int.Parse(m.Groups[1].Value, Inv);
                    }
                    break;
                case "image_sets":
                    e["action"] = args.Str("action") ?? "show";
                    break;
                case "import_to_vision_suite":
                    e["kind"] = args.Bool("dry_run") ? "dry_run" : "build";
                    if (ev == null && !args.Bool("dry_run")) e["verify"] = args.Obj("verify") != null ? "passed" : "unknown";
                    break;
                case "vision_suite_run_images":
                    var sets = Strs(args["images"]);
                    if (sets.Count == 1 && (sets[0] == "train" || sets[0] == "test" || sets[0] == "all")) e["set"] = sets[0];
                    break;
                case "document_job":
                    e["application"] = args.Obj("application") != null;
                    break;
            }
            if (ev != null)
                foreach (var kv in ev)
                {
                    if (kv.Key == "images") continue;
                    e[kv.Key == "n" ? "n_images" : kv.Key] = Clone(kv.Value);
                }
            if (r.IsError) e["error"] = true;
            return e;
        }

        // ================================================================= after every tool

        /// <summary>
        /// Called after every tool (for a long Vision Suite task, by the task's thread before its result is handed out):
        /// records the evidence, moves the plan and appends one Plan: line. Before a plan exists the evidence waits in
        /// the pre-plan buffer of the project. Never throws to the caller's tool (McpServer and Tasks catch).
        /// </summary>
        public static void AfterTool(string tool, JsonObject args, ToolResult r)
        {
            if (r == null || r.PlanObserved || tool == null || !Observed.Contains(tool)) return;
            var cfg = Cfg;
            if (cfg == null) return;
            var sw = Stopwatch.StartNew();
            string line = null, moved = null;
            lock (Gate)
            {
                MemQueue.Clear();
                var e = Entry(tool, args, r);
                if (e == null) return;
                var folder = JobFolderOf(cfg);
                var p = LoadPlan(folder);
                if (p == null)
                {
                    ToBuffer(cfg.DefaultProject, e);
                    // Online-only functions get their camera checks in project memory with or without a plan
                    if (tool == "import_to_vision_suite" && Session.ProjectConfirmed)
                    {
                        var saveAs = args == null ? null : args.Str("save_as");
                        CameraChecks(e, ProjectOf(cfg, folder), folder != null ? JobName(cfg, folder, null) : NameOf(Path.GetFileNameWithoutExtension(saveAs ?? "")));
                        FlushMemory();
                    }
                    LastAfterToolMs = sw.Elapsed.TotalMilliseconds;
                    LastAfterToolSplit = "buffered";
                    return;
                }
                double tLoad = sw.Elapsed.TotalMilliseconds;
                e["n"] = p.MaxN + 1;
                p.Ledger.Add(e);
                var project = ProjectOf(cfg, folder);
                if (tool == "import_to_vision_suite") CameraChecks(e, project, p.O.Str("job"));
                var st = Advance(p, e, r.Evidence, project);
                double tAdvance = sw.Elapsed.TotalMilliseconds;
                SavePlan(p);
                LastAfterToolSplit = "load " + tLoad.ToString("0.0", Inv) + ", gates " + (tAdvance - tLoad).ToString("0.0", Inv) +
                                     ", save " + (sw.Elapsed.TotalMilliseconds - tAdvance).ToString("0.0", Inv);
                line = PlanLine(p, st);
                if (st.From != st.To) moved = MoveNote(p, st);
            }
            if (line != null) r.Text(line);
            if (moved != null) SessionNote(moved);
            LastAfterToolMs = sw.Elapsed.TotalMilliseconds;
        }

        /// <summary>The dashboard row for a move: "Plan: design checks passed → build", "Plan: evaluate failed → refine 1/5".</summary>
        static string MoveNote(PlanDoc p, Step st)
        {
            var to = p.Node == "done" ? "complete" : p.Node.Replace('_', ' ');
            if (p.Node == "refine") to += " " + Json.AsInt(p.Loop["count"], 0) + "/" + Json.AsInt(p.Loop["cap"], 5) + (p.State("refine").Str("state") == "needs_user" ? ", needs you" : "");
            var from = (st.From ?? "").Replace('_', ' ');
            if (st.Failed && st.Judged != null) return "Plan: evaluate failed → " + to;
            if (p.Node == "design" && p.State("evaluate").Str("state") == "calibrated") return "Plan: calibration run measured → design";
            if (p.Index(p.Node) >= 0 && (p.Index(st.From) < 0 || p.Index(p.Node) < p.Index(st.From))) return "Plan: back to " + to;
            return "Plan: " + from + (p.Def(st.From) != null && p.Def(st.From).Str("kind") == "user" ? " approved" : " checks passed") + " → " + to;
        }

        static void SessionNote(string text)
        {
            // a row of its own in the dashboard, not the note of the tool's row
            var keep = Session.CurrentItem;
            Session.CurrentItem = 0;
            try { Session.Note("plan", text); }
            finally { Session.CurrentItem = keep; }
        }

        // ================================================================= design hash and facts (dry run and build)

        /// <summary>
        /// SHA-1 (first 10 hex characters) over the canonical JSON of the cells a build pastes (address, expression,
        /// enable, name and control state, keys sorted), in address order: the dry run and the build of the same design
        /// give the same hash.
        /// </summary>
        public static string DesignHash(IEnumerable<Cell> cells)
        {
            var rows = cells.Where(c => c != null).OrderBy(c => c.Row).ThenBy(c => c.Col)
                .Select(c => (object)Json.Arr(c.Address, c.Expression, Canonical(c.Enable), c.Name, Canonical(c.State))).ToList();
            return Sha1(Json.Write(rows), 10);
        }

        static object Canonical(object v)
        {
            var o = v as JsonObject;
            if (o != null)
            {
                var c = new JsonObject();
                foreach (var k in o.Keys.OrderBy(x => x, StringComparer.Ordinal)) c[k] = Canonical(o[k]);
                return c;
            }
            var l = v as List<object>;
            return l != null ? l.Select(Canonical).ToList() : v;
        }

        /// <summary>Functions that run only when the camera is Online: a design with them gets camera checks.</summary>
        public static readonly string[] OnlineOnly = { "Timer", "Trigger", "WriteDiscrete", "SetEvent", "GetOnline" };
        static readonly Regex VisionFnRx = new Regex(@"^(Find|Extract|Detect|EdgeAI|ViDi|OCR|ReadID|Read1D|Read2D|Caliper|Inspect)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex CallRx = new Regex(@"([A-Za-z_][A-Za-z0-9_]*)\s*\(", RegexOptions.CultureInvariant);

        /// <summary>
        /// What a design contains, for the design gates: {functions: {name: cells}, results[], settings[], timed,
        /// untimed[], online_only[]}. Timing comes from the layout when there is one (every step with a vision tool has a
        /// timed row, or is timed itself), otherwise from the GetJobTimeOutElapsed cells of the sheet.
        /// </summary>
        public static JsonObject DesignFacts(Sheet sheet, JsonObject layout)
        {
            var fns = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in sheet.Cells)
                foreach (var f in Formula.FunctionNames(c.Expression)) { int n; fns.TryGetValue(f, out n); fns[f] = n + 1; }
            var names = sheet.Cells.Select(c => c.Name).Where(x => x.Length > 0).ToList();
            var untimed = new List<string>();
            if (layout != null)
            {
                foreach (var s in Objs(layout["steps"]))
                {
                    var rows = Objs(s["rows"]);
                    bool vision = rows.Any(r => IsVision(r));
                    if (vision && !s.Bool("timed") && !rows.Any(r => r.Bool("timed")))
                        untimed.AddRange(rows.Where(r => IsVision(r)).Select(r => r.Str("name") ?? r.Str("label") ?? "?"));
                }
                // a table of vision tools is timed itself, or read by a timed table or row (its time is inside theirs)
                var timedText = string.Join(" ", Objs(layout["tables"]).Where(t => t.Bool("timed")).SelectMany(t => Objs(t["columns"]))
                    .Concat(Objs(layout["steps"]).SelectMany(st => Objs(st["rows"]).Where(r => r.Bool("timed") || st.Bool("timed"))))
                    .Select(x => (x.Str("formula") ?? "") + " " + string.Join(" ", Strs(x["formulas"]).ToArray())).ToArray());
                foreach (var t in Objs(layout["tables"]))
                {
                    var name = t.Str("name") ?? "table";
                    bool readByTimed = new[] { "{c:", "{first:", "{last:" }.Any(k => timedText.IndexOf(k + name + "/", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!t.Bool("timed") && !readByTimed && Objs(t["columns"]).Any(col => IsVision(col))) untimed.Add(name);
                }
            }
            else
            {
                var waited = new HashSet<string>(sheet.Cells.Where(c => c.Expression.IndexOf("GetJobTimeOutElapsed", StringComparison.OrdinalIgnoreCase) >= 0)
                                                     .SelectMany(c => Formula.CellRefs(c.Expression)), StringComparer.OrdinalIgnoreCase);
                untimed.AddRange(sheet.Cells.Where(c => Formula.FunctionNames(c.Expression).Any(f => VisionFnRx.IsMatch(f)) && !waited.Contains(c.Address))
                                           .Select(c => c.Name.Length > 0 ? c.Name : c.Address));
            }
            var o = new JsonObject();
            var fo = new JsonObject();
            foreach (var kv in fns) fo[kv.Key] = kv.Value;
            o["functions"] = fo;
            o["results"] = names.Where(x => x.StartsWith("Result_", StringComparison.OrdinalIgnoreCase)).Cast<object>().ToList();
            o["settings"] = names.Where(x => x.StartsWith("Setting_", StringComparison.OrdinalIgnoreCase)).Cast<object>().ToList();
            bool total = names.Contains("Speed_TotalMs", StringComparer.OrdinalIgnoreCase);
            o["timed"] = total && untimed.Count == 0;
            o["untimed"] = (total ? untimed : new List<string> { "no Speed_TotalMs" }.Concat(untimed).ToList()).Cast<object>().ToList();
            o["online_only"] = fns.Keys.Where(f => OnlineOnly.Contains(f, StringComparer.OrdinalIgnoreCase)).Cast<object>().ToList();
            return o;
        }

        static bool IsVision(JsonObject row)
        {
            var text = (row.Str("formula") ?? "") + " " + string.Join(" ", Strs(row["formulas"]).ToArray());
            return CallRx.Matches(text).Cast<Match>().Any(m => VisionFnRx.IsMatch(m.Groups[1].Value));
        }
    }
}
