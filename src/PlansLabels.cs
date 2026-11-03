using System;
using System.Collections.Generic;
using System.Linq;

namespace IsvsMcp
{
    /// <summary>
    /// Application plans (see Plans.cs): the one table of words that name an image class. image_sets stores labels with
    /// it, the router compares labels with each type's label pairs through it, and the gates use it to know what decision
    /// each label expects. A label the table does not know (a defect type, an Edge AI class name) counts as a FAIL class
    /// in a pass/fail check and is named in the result, never skipped.
    /// </summary>
    public static partial class Plans
    {
        // the classes the checks speak, then the words that mean them. A word marked * is stored as its class by
        // image_sets (generic words only); the others are kept as the user said them, because they also tell the router
        // the type (present/missing: presence, up/down: orientation).
        static readonly string[][] ClassWords =
        {
            new[] { "good", "*ok", "*pass", "passed", "accept", "accepted", "present", "full", "complete", "correct", "read", "readable",
                    "lit", "on", "straight", "pick", "pickable", "right colour", "right color", "good print" },
            new[] { "bad", "*ng", "*nok", "*fail", "failed", "reject", "rejected", "missing", "absent", "short", "incomplete", "defect",
                    "defective", "scratch", "scratches", "dent", "dents", "chip", "crack", "stain", "burr", "nick", "gap", "gaps", "void",
                    "flash", "short shot", "non-fill", "contamination", "no_read", "noread", "no read", "unreadable", "off", "unlit",
                    "dark", "skewed", "wrinkled", "misplaced", "no_pick", "not_pickable", "wrong colour", "wrong color", "bad print",
                    "undersize", "oversize" },
            new[] { "none", "*empty", "no part", "no_part", "nopart", "blank" },
            new[] { "forward", "*fwd", "up", "normal", "front" },
            new[] { "backward", "*bwd", "back", "down", "flipped", "reversed", "upside down", "upside_down" }
        };

        // words that a file or folder name may carry for a label proposal (whole words; short words such as on, up or
        // dark are left out, they turn up in names for other reasons)
        static readonly string[] ProposalWords =
        {
            "ok", "good", "pass", "ng", "nok", "bad", "fail", "fwd", "forward", "bwd", "backward", "none", "empty",
            "present", "missing", "absent", "flipped", "reversed", "defect", "scratch", "dent", "gap", "gaps"
        };

        static Dictionary<string, string> _classOf, _storedAs;

        static void LoadWords()
        {
            lock (ClassWords)
            {
                if (_classOf != null) return;
                var classOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var stored = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var g in ClassWords)
                    foreach (var w in g)
                    {
                        var word = w.TrimStart('*');
                        classOf[word] = g[0];
                        if (w.StartsWith("*", StringComparison.Ordinal)) stored[word] = g[0];
                    }
                _storedAs = stored;
                _classOf = classOf;
            }
        }

        /// <summary>The class a label is stored as: ok, pass, ng, nok, fail, fwd, bwd and empty become good, bad,
        /// forward, backward and none; every other label stays as given (lower case).</summary>
        public static string StoredLabel(string label)
        {
            LoadWords();
            var l = (label ?? "").Trim().ToLowerInvariant();
            string c;
            return _storedAs.TryGetValue(l, out c) ? c : l;
        }

        /// <summary>The checks' class of a label (good, bad, none, forward, backward), or null for a word the table does
        /// not know.</summary>
        public static string ClassOfLabel(string label)
        {
            LoadWords();
            string c;
            return _classOf.TryGetValue((label ?? "").Trim(), out c) ? c : null;
        }

        /// <summary>The class a file or folder name proposes (stored form), or null.</summary>
        public static string ProposedLabel(string word)
        {
            return ProposalWords.Contains((word ?? "").ToLowerInvariant()) ? StoredLabel(word) : null;
        }

        /// <summary>
        /// The key of a gate's map (labels_match map or margin sign) that a label counts as: the label itself, its class,
        /// or the class's alias (orientation counts ok/good as forward, the expected way). In a pass/fail check (a map with
        /// good and bad) a word the table does not know is a FAIL class (<paramref name="assumed"/>) and an empty station
        /// fails too. Null when the label fits no key (forward on a presence check): the gates name it.
        /// </summary>
        static string ExpectKey(JsonObject map, JsonObject alias, string label, out bool assumed)
        {
            assumed = false;
            if (map == null || string.IsNullOrEmpty(label)) return null;
            var l = label.Trim().ToLowerInvariant();
            if (map[l] != null) return l;
            var cls = ClassOfLabel(l);
            if (cls != null && map[cls] != null) return cls;
            var al = cls == null || alias == null ? null : alias.Str(cls);
            if (al != null && map[al] != null) return al;
            if (map["good"] != null && map["bad"] != null && (cls == null || cls == "none"))
            {
                assumed = cls == null;
                return "bad";
            }
            return null;
        }

        static readonly JsonObject DefaultLabelMap = Json.Obj("good", 1, "bad", 0, "none", 0);

        /// <summary>
        /// For the bench: the result cell a label is judged on and the value it must have there - the current plan's
        /// evaluate step (its labels_match map and result), else Result_Pass with good 1, bad and none 0, as the gates
        /// judge a Vision Suite run. False when there is no label or it fits no class of the check.
        /// </summary>
        public static bool ExpectedDecision(string label, out string resultCell, out double want)
        {
            resultCell = "Result_Pass";
            want = double.NaN;
            if (string.IsNullOrWhiteSpace(label)) return false;
            JsonObject map = DefaultLabelMap, alias = null;
            try
            {
                string project;
                var p = Cfg == null ? null : Current(out project);
                var ev = p == null ? null : p.Def("evaluate");
                var g = ev == null ? null : Objs(ev["gates"]).FirstOrDefault(x => x.Str("kind") == "labels_match");
                if (g != null)
                {
                    map = g.Obj("map") ?? DefaultLabelMap;
                    alias = g.Obj("alias");
                    resultCell = g.Str("result") ?? "Result_Pass";
                }
            }
            catch (Exception) { }
            bool assumed;
            var key = ExpectKey(map, alias, label, out assumed);
            if (key == null) return false;
            want = Json.AsDouble(map[key]);
            return true;
        }

        /// <summary>The evaluate step's labels_match map and alias: what each label must decide.</summary>
        static JsonObject LabelMap(PlanDoc p, out JsonObject alias)
        {
            alias = null;
            var ev = p == null ? null : p.Def("evaluate");
            var g = ev == null ? null : Objs(ev["gates"]).FirstOrDefault(x => x.Str("kind") == "labels_match");
            if (g == null) return DefaultLabelMap;
            alias = g.Obj("alias");
            return g.Obj("map") ?? DefaultLabelMap;
        }

        /// <summary>The labelled classes of the job's images that the checks cannot use (unmapped) and those they count
        /// as FAIL without knowing the word (assumed).</summary>
        static void LabelFit(PlanDoc p, JobFolders.ImageSets sets, out List<string> unmapped, out List<string> assumed)
        {
            unmapped = new List<string>();
            assumed = new List<string>();
            if (sets == null) return;
            JsonObject alias;
            var map = LabelMap(p, out alias);
            foreach (var label in sets.All.Select(f => sets.LabelOf(f)).Where(x => x != null).Select(x => x.ToLowerInvariant()).Distinct())
            {
                bool guess;
                var key = ExpectKey(map, alias, label, out guess);
                if (key == null) unmapped.Add(label);
                else if (guess) assumed.Add(label);
            }
        }

        /// <summary>One line on labels the checks cannot use or only guess at, or null when every label fits.</summary>
        static string LabelNote(PlanDoc p, JobFolders.ImageSets sets)
        {
            List<string> unmapped, assumed;
            LabelFit(p, sets, out unmapped, out assumed);
            if (unmapped.Count == 0 && assumed.Count == 0) return null;
            JsonObject alias;
            var keys = string.Join(", ", LabelMap(p, out alias).Keys.ToArray());
            var parts = new List<string>();
            if (unmapped.Count > 0)
                parts.Add("label " + Quoted(unmapped) + " fits no class of this check (" + keys + "): relabel those images (image_sets action='label')");
            if (assumed.Count > 0)
                parts.Add("label " + Quoted(assumed) + " is not a known class: the checks count it as FAIL (relabel it if it should pass)");
            return "Labels: " + string.Join("; ", parts.ToArray()) + ".";
        }

        static string Quoted(List<string> words)
        {
            return string.Join(", ", words.Take(4).Select(w => "'" + w + "'").ToArray()) + (words.Count > 4 ? " +" + (words.Count - 4) : "");
        }
    }
}
