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
    /// <summary>Application plans (see Plans.cs): the gates checked on recorded evidence, the calibration build and the moves through the graph.</summary>
    public static partial class Plans
    {
        // ================================================================= gates

        sealed class Verdict
        {
            public string Kind, Why;
            public bool Ok, Pending;
            public object ToJson()
            {
                var o = Json.Obj("kind", Kind, "ok", Ok, "why", Why);
                if (Pending) o["pending"] = true;
                return o;
            }
        }

        /// <summary>What a gate sees: the plan, the node, the current tool's evidence (with per-image values for a run)
        /// and, read only when needed, the image labels and project memory.</summary>
        sealed class Ctx
        {
            public PlanDoc P;
            public string NodeId;
            public JsonObject Node, Ev;
            public int Since;
            public string Project;
            JobFolders.ImageSets _sets;
            bool _setsRead;
            JsonObject _mem;

            public JobFolders.ImageSets Sets { get { if (!_setsRead) { _sets = JobFolders.Load(P.Folder); _setsRead = true; } return _sets; } }
            public JsonObject Mem { get { if (_mem == null) _mem = Memory.Load(Memory.PathFor(Project)); return _mem; } }
            public IEnumerable<JsonObject> Entries { get { return P.Ledger.OfType<JsonObject>().Where(e => N(e) > Since); } }
            public List<JsonObject> Images { get { return Ev == null ? null : Objs(Ev["images"]); } }
        }

        static Ctx MakeCtx(PlanDoc p, string nodeId, JsonObject ev, string project)
        {
            int since = p.Index(nodeId) >= p.Index("design") ? Json.AsInt(p.O["since"], 0) : 0;
            // a step the plan went back to (job_plan back, a new baseline) counts only evidence from then on
            var all = p.O.Obj("nodes");
            var s = all == null || nodeId == null ? null : all.Obj(nodeId);
            if (s != null) since = Math.Max(since, Json.AsInt(s["after"], 0));
            return new Ctx { P = p, NodeId = nodeId, Node = p.Def(nodeId), Ev = ev, Since = since, Project = project };
        }

        static Verdict V(JsonObject g, bool ok, string why) { return new Verdict { Kind = g.Str("kind"), Ok = ok, Why = why }; }
        static Verdict Wait(JsonObject g, string why) { return new Verdict { Kind = g.Str("kind"), Ok = false, Pending = true, Why = why }; }

        static readonly Dictionary<string, Func<JsonObject, Ctx, Verdict>> Registry = new Dictionary<string, Func<JsonObject, Ctx, Verdict>>
        {
            { "evidence", GEvidence }, { "sets", GSets }, { "user", GUser }, { "design_has", GDesignHas }, { "timed", GTimed },
            { "dry_run", GDryRun }, { "verified", GVerified }, { "run", GRun }, { "labels_match", GLabelsMatch }, { "margin", GMargin },
            { "run_value", GRunValue }, { "speed", GSpeed }, { "test_once", GTestOnce }, { "documented", GDocumented },
            { "approach", GApproach }
        };

        /// <summary>The gate kinds the connector checks (phase 1).</summary>
        public static IEnumerable<string> GateKinds { get { return Registry.Keys; } }

        // which tool results a gate reads (an evidence gate names its own tools)
        static readonly Dictionary<string, string> GateTool = new Dictionary<string, string>
        {
            { "sets", "image_sets" }, { "design_has", "import_to_vision_suite" }, { "timed", "import_to_vision_suite" },
            { "dry_run", "import_to_vision_suite" }, { "verified", "import_to_vision_suite" }, { "run", "vision_suite_run_images" },
            { "labels_match", "vision_suite_run_images" }, { "margin", "vision_suite_run_images" }, { "run_value", "vision_suite_run_images" },
            { "speed", "vision_suite_run_images" }, { "test_once", "vision_suite_run_images" }, { "documented", "document_job" }
        };

        static bool Touches(JsonObject def, string tool)
        {
            if (tool == null || def == null) return false;
            foreach (var g in Objs(def["gates"]))
            {
                var k = g.Str("kind");
                if (k == null) continue;
                if (k == "evidence" ? Strs(g["tools"]).Contains(tool) : GateTool.ContainsKey(k) && GateTool[k] == tool) return true;
            }
            return false;
        }

        static List<Verdict> EvalGates(JsonObject def, Ctx c)
        {
            var list = new List<Verdict>();
            foreach (var g in Objs(def["gates"]))
            {
                Func<JsonObject, Ctx, Verdict> f;
                if (!Registry.TryGetValue(g.Str("kind") ?? "", out f)) { list.Add(V(g, true, "unknown check '" + g.Str("kind") + "' skipped")); continue; }
                try { list.Add(f(g, c)); }
                catch (Exception ex) { list.Add(V(g, false, "could not check: " + ex.Message)); }
            }
            return list;
        }

        // imports of another job (another station's design) are recorded but never count for this plan's steps
        static bool IsImport(JsonObject e) { return e.Str("tool") == "import_to_vision_suite" && !e.Bool("other_job"); }

        static JsonObject LastImport(Ctx c)
        {
            // an unsaved edit (a training switch) or a save of the open job is no design of its own
            return c.Entries.LastOrDefault(e => IsImport(e) && e.Str("kind") != "edit" && e.Str("kind") != "save");
        }

        static JsonObject CurrentDryRun(Ctx c)
        {
            var cur = LastImport(c);
            if (cur == null) return null;
            var d = cur.Str("design");
            return c.Entries.LastOrDefault(e => IsImport(e) && e.Str("kind") == "dry_run" && e.Str("design") == d);
        }

        static JsonObject LastRun(Ctx c, string set, int after)
        {
            return c.Entries.LastOrDefault(e => e.Str("tool") == "vision_suite_run_images" && e.Str("set") == set && N(e) > after);
        }

        static Verdict GEvidence(JsonObject g, Ctx c)
        {
            var tools = Strs(g["tools"]);
            int min = Json.AsInt(g["min"] ?? 1, 1);
            var list = c.Entries.Where(e => tools.Contains(e.Str("tool")) && !e.Bool("error"));
            var about = string.Join("/", tools.ToArray());
            if (g.Bool("same_design"))
            {
                var cur = LastImport(c);
                if (cur == null) return Wait(g, about + " of the design: no dry run yet");
                var d = cur.Str("design");
                list = list.Where(e => e.Str("design") == d);
                about += " of this design";
            }
            int n = list.Count();
            return n >= min ? V(g, true, about + " " + n) : Wait(g, about + " " + n + " (need " + min + ")");
        }

        static Verdict GSets(JsonObject g, Ctx c)
        {
            var s = c.Sets;
            if (s == null) return Wait(g, "no image sets yet (image_sets action='create')");
            var parts = new List<string>();
            bool ok = true;
            int minTrain = Json.AsInt(g["min_train"] ?? 0, 0);
            var all = s.Train.Concat(s.Test).ToList();
            parts.Add(s.Train.Count + " training, " + s.Test.Count + " test" + (s.Train.Count < minTrain ? " (need " + minTrain + " training)" : ""));
            if (s.Train.Count < minTrain) ok = false;
            // too few images in all to make a training set and keep one back
            bool small = all.Count < minTrain + 1;
            if (g.Bool("labelled"))
            {
                int lab = all.Count(f => s.LabelOf(f) != null);
                parts.Add("labelled " + lab + "/" + all.Count);
                if (all.Count == 0 || lab < all.Count) ok = false;
            }
            List<string> unmapped, assumed;
            LabelFit(c.P, s, out unmapped, out assumed);
            var classes = Strs(g["classes"]);
            if (classes.Count > 0)
            {
                // labels count by what they mean for the check: present is good, flipped is backward
                JsonObject alias;
                var map = LabelMap(c.P, out alias);
                Func<string, string> keyOf = f => { bool guess; var l = s.LabelOf(f); return l == null ? null : ExpectKey(map, alias, l, out guess); };
                int per = Json.AsInt(g["min_per_class"] ?? 1, 1);
                Func<string, int> count = k => s.Train.Count(f => keyOf(f) == k);
                bool enough = classes.All(k => count(k) >= per);
                parts.Add(string.Join(", ", classes.Select(k => k + " " + count(k)).ToArray()) + " in training" + (enough ? "" : " (need " + per + " each)"));
                if (!enough) ok = false;
                // too few of a class in all the images (once every label fits the check)
                if (unmapped.Count == 0 && all.All(f => s.LabelOf(f) != null) && classes.Any(k => all.Count(f => keyOf(f) == k) < per)) small = true;
            }
            if (unmapped.Count > 0)
            {
                ok = false;
                parts.Add("label " + Quoted(unmapped) + " fits no class of this check: relabel");
            }
            if (assumed.Count > 0) parts.Add(Quoted(assumed) + " counted as FAIL");
            if (!ok && small) parts.Add("only " + all.Count + " image(s): ask the user for more, or job_plan skip note=<why>");
            var why = string.Join("; ", parts.ToArray());
            return ok ? V(g, true, why) : Wait(g, why);
        }

        static Verdict GUser(JsonObject g, Ctx c)
        {
            var name = g.Str("approval") ?? "";
            if (!Strs(c.P.O["approvals"]).Contains(name)) return V(g, true, name.Replace('_', ' ') + ": not asked for");
            var all = c.P.O.Obj("approved");
            var a = all == null ? null : all.Obj(name);
            // the approval of a step that researches the approach is the user's agreement to that approach
            bool approach = c.Node != null && Objs(c.Node["gates"]).Any(x => x.Str("kind") == "approach");
            if (a != null && Json.AsInt(a["n"], 0) > c.Since) return V(g, true, approach ? "approach agreed (" + (a.Str("via") ?? "chat") + ")" : name.Replace('_', ' ') + " approved (" + (a.Str("via") ?? "chat") + ")");
            return Wait(g, approach ? "waiting for the user to agree the approach" : "waiting for the user to approve the " + name.Replace('_', ' '));
        }

        static Verdict GDesignHas(JsonObject g, Ctx c)
        {
            var dry = CurrentDryRun(c);
            if (dry == null) return Wait(g, "design: no dry run of the current design yet");
            var facts = dry.Obj("facts");
            if (facts == null) return Wait(g, "design: the dry run reported no design facts");
            var have = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var hf = facts.Obj("functions");
            if (hf != null) foreach (var kv in hf) have[kv.Key] = Json.AsInt(kv.Value, 0);
            var missing = new List<string>();
            var fn = g.Obj("functions");
            // the approach the user agreed decides the tools: the starter's tools of families it does not use give way
            var agreed = AgreedTools(c.P);
            if (agreed != null) fn = WithAgreedTools(fn, agreed);
            if (fn != null)
                foreach (var kv in fn)
                {
                    int need = Json.AsInt(kv.Value, 1), got;
                    if (!have.TryGetValue(kv.Key, out got)) got = 0;
                    if (got < need) missing.Add(kv.Key + " x" + need + (got > 0 ? " (has " + got + ")" : ""));
                }
            var results = Strs(facts["results"]);
            var settings = Strs(facts["settings"]);
            foreach (var x in Strs(g["results"])) if (!results.Contains(x, StringComparer.OrdinalIgnoreCase)) missing.Add(x);
            foreach (var x in Strs(g["settings"])) if (!settings.Contains(x, StringComparer.OrdinalIgnoreCase)) missing.Add(x);
            if (missing.Count > 0) return V(g, false, "design lacks " + string.Join(", ", missing.Take(6).ToArray()) + (missing.Count > 6 ? " +" + (missing.Count - 6) : ""));
            return V(g, true, fn == null && g["results"] == null ? "design facts recorded" : "functions, results and settings present" + (agreed != null ? " (the agreed tools)" : ""));
        }

        static Verdict GTimed(JsonObject g, Ctx c)
        {
            var dry = CurrentDryRun(c);
            var facts = dry == null ? null : dry.Obj("facts");
            if (facts == null || facts["timed"] == null) return Wait(g, "timing: no dry-run facts yet");
            bool ok = facts.Bool("timed");
            var untimed = Strs(facts["untimed"]);
            return ok ? V(g, true, "every vision step timed") : V(g, false, "not timed: " + (untimed.Count > 0 ? string.Join(", ", untimed.Take(4).ToArray()) : "no Speed_TotalMs"));
        }

        static Verdict GDryRun(JsonObject g, Ctx c)
        {
            var cur = LastImport(c);
            if (cur == null) return Wait(g, "no dry run yet");
            var dry = CurrentDryRun(c);
            if (dry == null) return V(g, false, "design " + (cur.Str("design") ?? "?") + " was built without a dry run of it");
            int max = Json.AsInt(g["errors"] ?? 0, 0), errs = Json.AsInt(dry["errors"], 0), warns = Json.AsInt(dry["warnings"], 0);
            return V(g, errs <= max, "dry run" + (dry.Str("design") != null ? " of " + dry.Str("design") : "") + ": " + errs + " error(s), " + warns + " warning(s)");
        }

        static JsonObject LastBuild(Ctx c, string design)
        {
            return c.Entries.LastOrDefault(e => IsImport(e) && e.Str("kind") == "build" && (design == null || e.Str("design") == design));
        }

        /// <summary>The job on disk is still an earlier build of this design (the design came back after an edit): the
        /// last build of this job that saved, when it is of <paramref name="design"/> and passed verify.</summary>
        static JsonObject KeptBuild(PlanDoc p, string design)
        {
            if (design == null) return null;
            var last = p.Ledger.OfType<JsonObject>().LastOrDefault(e => IsImport(e) && e.Str("kind") == "build" && !e.Bool("error") && e.Str("verify") != "failed");
            return last != null && last.Str("design") == design && last.Str("verify") == "passed" ? last : null;
        }

        static Verdict GVerified(JsonObject g, Ctx c)
        {
            var want = c.P.State("design").Str("design");
            var b = LastBuild(c, want);
            if (b == null)
            {
                if (KeptBuild(c.P, want) != null) return V(g, true, "the job built earlier is this design (" + want + ")");
                return Wait(g, "no live build of design " + (want ?? "?") + " yet");
            }
            if (b.Bool("error") && Json.AsInt(b["errors"], 0) > 0) return V(g, false, "the build was refused: " + Json.AsInt(b["errors"], 0) + " validation error(s)");
            if (b.Bool("error") && b.Str("verify") == "passed") return V(g, false, "verified, but the build did not finish cleanly (see its result)");
            var v = b.Bool("error") ? "failed" : b.Str("verify") ?? "unknown";
            if (v == "passed") return V(g, true, "built and verified" + (b.Str("design") != null ? " (" + b.Str("design") + ")" : ""));
            return V(g, false, v == "none" ? "built without verify" : v == "unknown" ? "the build reported no verify result" : "verify failed on the build");
        }

        static Verdict GRun(JsonObject g, Ctx c)
        {
            var set = g.Str("set") ?? "train";
            var build = c.P.State("build");
            var run = LastRun(c, set, Json.AsInt(build["n"], 0));
            if (run == null) return Wait(g, "no '" + set + "' run on the build yet");
            var built = build.Str("design");
            if (built != null && run.Str("design") != null && run.Str("design") != built)
                return V(g, false, "the " + set + " run was on design " + run.Str("design") + ", the build is " + built);
            int max = Json.AsInt(g["max_errors"] ?? 0, 0), errs = Json.AsInt(run["errors"], 0);
            if (run["result_errors"] != null)
            {
                // only a result with #ERR breaks the decision; #ERR in working cells (a getter on a part that is not there,
                // a window that follows it) is what field jobs show on a missing part, and ErrFree absorbs it
                int res = Json.AsInt(run["result_errors"], 0);
                return V(g, res <= max, Json.AsInt(run["n_images"], 0) + " " + set + " image(s), " + res + " with #ERR in a result" +
                                        (errs > res ? " (" + (errs - res) + " more with #ERR only in working cells, e.g. a part not found)" : ""));
            }
            return V(g, errs <= max, Json.AsInt(run["n_images"], 0) + " " + set + " image(s), " + errs + " with #ERR");
        }

        static double Val(JsonObject img, string cell)
        {
            var vals = img.Obj("values");
            if (vals == null || cell == null) return double.NaN;
            object v = vals[cell];
            if (v == null) foreach (var kv in vals) if (string.Equals(kv.Key, cell, StringComparison.OrdinalIgnoreCase)) { v = kv.Value; break; }
            return v == null ? double.NaN : Json.AsDouble(v, double.NaN);
        }

        static string ImgName(JsonObject img) { return Path.GetFileNameWithoutExtension(img.Str("name") ?? "?"); }

        static string LabelOf(Ctx c, JsonObject img)
        {
            var l = img.Str("label");
            if (string.IsNullOrEmpty(l) && c.Sets != null) l = c.Sets.LabelOf(img.Str("name"));
            return string.IsNullOrEmpty(l) ? null : l.Trim().ToLowerInvariant();
        }

        static List<string> SeparationCells(PlanDoc p)
        {
            var ev = p.Def("evaluate");
            var cal = ev == null ? null : ev.Obj("calibrate");
            return cal == null ? new List<string>() : Objs(cal["separation"]).Select(s => s.Str("cell")).Where(x => x != null).ToList();
        }

        /// <summary>Decisions against the labels: right, considered, unlabelled, the mismatches and the label words the
        /// check counted as FAIL without knowing them. A label that fits no class of the check is a mismatch, never
        /// skipped.</summary>
        static void LabelStats(JsonObject g, Ctx c, out int right, out int considered, out int unlabelled, out List<string> wrong, out List<string> assumed)
        {
            right = considered = unlabelled = 0;
            wrong = new List<string>();
            assumed = new List<string>();
            var result = g.Str("result") ?? "Result_Pass";
            var map = g.Obj("map") ?? DefaultLabelMap;
            var alias = g.Obj("alias");
            // the values shown with a mismatch: the calibration cells and any the gate names
            var seps = SeparationCells(c.P).Concat(Strs(g["show"])).Distinct().ToList();
            foreach (var img in c.Images ?? new List<JsonObject>())
            {
                var label = LabelOf(c, img);
                if (label == null) { unlabelled++; continue; }
                considered++;
                bool guess;
                var key = ExpectKey(map, alias, label, out guess);
                if (key == null) { wrong.Add(ImgName(img) + " '" + label + "' fits no class"); continue; }
                if (guess && !assumed.Contains(label)) assumed.Add(label);
                double want = Json.AsDouble(map[key]), got = Val(img, result);
                if (!double.IsNaN(got) && Math.Abs(got - want) < 1e-6) { right++; continue; }
                var as_ = map.Where(kv => !double.IsNaN(got) && Math.Abs(Json.AsDouble(kv.Value) - got) < 1e-6).Select(kv => kv.Key.ToUpperInvariant()).FirstOrDefault() ?? Fmt(got);
                var sep = seps.Select(s => Short(s) + " " + Fmt(Val(img, s))).Where(s => !s.EndsWith(" ?")).ToList();
                wrong.Add(ImgName(img) + " " + label + " → " + as_ + (sep.Count > 0 ? ", " + string.Join(" / ", sep.ToArray()) : ""));
            }
        }

        static Verdict GLabelsMatch(JsonObject g, Ctx c)
        {
            if (c.Images == null || c.Images.Count == 0) return Wait(g, "decisions: no per-image results in this run");
            int right, considered, unlabelled;
            List<string> wrong, assumed;
            LabelStats(g, c, out right, out considered, out unlabelled, out wrong, out assumed);
            double min = g.Num("min_rate", 1.0);
            var why = "decisions " + right + "/" + considered + (unlabelled > 0 ? " (" + unlabelled + " unlabelled)" : "") +
                      (wrong.Count > 0 ? " (" + string.Join(", ", wrong.Take(3).ToArray()) + (wrong.Count > 3 ? " +" + (wrong.Count - 3) : "") + ")" : "") +
                      (assumed.Count > 0 ? "; " + Quoted(assumed) + " counted as FAIL" : "");
            if (considered == 0) return V(g, false, "decisions: no labelled image in this run" + (unlabelled > 0 ? " (" + unlabelled + " unlabelled)" : ""));
            return V(g, right >= min * considered - 1e-9, why);
        }

        static Verdict GMargin(JsonObject g, Ctx c)
        {
            if (c.Images == null || c.Images.Count == 0) return Wait(g, "margin: no per-image results in this run");
            var result = g.Str("result") ?? "Result_Margin";
            var sign = g.Obj("sign") ?? Json.Obj("good", 1, "bad", -1, "none", -1);
            JsonObject alias;
            LabelMap(c.P, out alias);
            double min = g.Num("min", 0), comfort = g.Num("comfort", min);
            var ms = new List<KeyValuePair<string, double>>();
            int missing = 0;
            foreach (var img in c.Images)
            {
                var label = LabelOf(c, img);
                bool guess;
                var key = label == null ? null : ExpectKey(sign, alias, label, out guess);
                if (key == null) continue;
                var v = Val(img, result);
                if (double.IsNaN(v)) { missing++; continue; }
                ms.Add(new KeyValuePair<string, double>(ImgName(img), v * Json.AsDouble(sign[key], 1)));
            }
            if (ms.Count == 0) return V(g, false, "margin: " + result + " missing on every labelled image");
            var low = ms.OrderBy(x => x.Value).First();
            var fragile = ms.Where(x => x.Value >= min && x.Value < comfort).OrderBy(x => x.Value).ToList();
            var why = "margin lowest " + Fmt(low.Value) + " (" + low.Key + ")" +
                      (fragile.Count > 0 ? "; fragile < " + Fmt(comfort) + ": " + string.Join(", ", fragile.Take(3).Select(x => x.Key + " (" + Fmt(x.Value) + ")").ToArray()) : "") +
                      (missing > 0 ? "; " + missing + " without " + Short(result) : "");
            return V(g, low.Value >= min && missing == 0, why);
        }

        static Verdict GRunValue(JsonObject g, Ctx c)
        {
            if (c.Images == null || c.Images.Count == 0) return Wait(g, Short(g.Str("result")) + ": no per-image results in this run");
            var result = g.Str("result");
            double lo, hi;
            var range = g.Arr("range");
            if (range != null && range.Count >= 2) { lo = Json.AsDouble(range[0]); hi = Json.AsDouble(range[range.Count - 1]); }
            else lo = hi = g.Num("equals", 1);
            int ok = c.Images.Count(img => { var v = Val(img, result); return !double.IsNaN(v) && v >= lo - 1e-9 && v <= hi + 1e-9; });
            var bad = c.Images.Where(img => { var v = Val(img, result); return double.IsNaN(v) || v < lo - 1e-9 || v > hi + 1e-9; }).Select(ImgName).Take(3).ToList();
            var why = Short(result) + " " + (lo == hi ? Fmt(lo) : Fmt(lo) + "-" + Fmt(hi)) + " on " + ok + "/" + c.Images.Count +
                      (bad.Count > 0 ? " (not: " + string.Join(", ", bad.ToArray()) + ")" : "");
            // a value the user sets by hand (a model they train in Vision Suite): wait for it, never count a refine
            if (ok < c.Images.Count && g.Bool("wait")) return Wait(g, why + (g.Str("wait_note") != null ? ": " + g.Str("wait_note") : ""));
            return V(g, ok == c.Images.Count, why);
        }

        /// <summary>The speed budget: the user's processing budget, else the part cycle at the user's line rate, else the
        /// graph's default; and how it reads in the result.</summary>
        static double Budget(JsonObject mem, double fallback, out string from)
        {
            var budget = Memory.UserNumber(mem, "processing_budget_ms");
            if (budget != null) { from = "your budget, "; return budget.Value; }
            var ppm = Memory.UserNumber(mem, "line_rate_ppm");
            if (ppm != null && ppm.Value > 0) { from = "cycle at " + Fmt(ppm.Value) + " ppm, "; return Math.Round(60000 / ppm.Value); }
            from = "";
            return fallback;
        }

        /// <summary>What the speed check depends on in project memory, to notice when the user gives a budget.</summary>
        static string BudgetKey(JsonObject mem)
        {
            if (mem == null) return "";
            var b = Memory.UserNumber(mem, "processing_budget_ms");
            var r = Memory.UserNumber(mem, "line_rate_ppm");
            return (b == null ? "-" : Fmt(b.Value)) + "|" + (r == null ? "-" : Fmt(r.Value));
        }

        static Verdict GSpeed(JsonObject g, Ctx c)
        {
            string from;
            double budget = Budget(c.Mem, g.Num("default_budget_ms", 200), out from);
            double max = double.NaN;
            if (c.Ev != null && c.Ev["max_ms"] != null) max = Json.AsDouble(c.Ev["max_ms"], double.NaN);
            if (double.IsNaN(max) && c.Images != null && c.Images.Count > 0)
            {
                var times = c.Images.Select(i => i["ms"] != null ? Json.AsDouble(i["ms"], double.NaN) : Val(i, "Speed_TotalMs")).Where(x => !double.IsNaN(x)).ToList();
                if (times.Count > 0) max = times.Max();
            }
            if (double.IsNaN(max))
            {
                var run = LastRun(c, "train", 0);
                if (run != null && run["max_ms"] != null) max = Json.AsDouble(run["max_ms"], double.NaN);
            }
            if (double.IsNaN(max)) return Wait(g, "speed: no inspection time (Speed_TotalMs) reported");
            // times measured on the emulator on this PC are not the camera's: they are reported, never make or break the
            // job (the user's rule); a run on a camera is held to the budget
            bool camera = c.Ev != null && c.Ev["emulator"] != null && !c.Ev.Bool("emulator");
            if (!camera) return V(g, true, Fmt(max) + " ms on the emulator, budget " + Fmt(budget) + (from.Length > 0 ? " (" + from.TrimEnd(',', ' ') + ")" : "") +
                                          ": for information only; time it on the camera");
            return V(g, max <= budget, Fmt(max) + " ms " + (max <= budget ? "≤ " : "> ") + Fmt(budget) + " (" + from + "camera)");
        }

        static Verdict GTestOnce(JsonObject g, Ctx c)
        {
            var build = c.P.State("build");
            var run = LastRun(c, "test", Json.AsInt(build["n"], 0));
            if (run == null) return Wait(g, "the held-back test set has not run on this build");
            var last = Objs(c.P.O["test_runs"]).LastOrDefault(t => Json.AsInt(t["n"], 0) == N(run));
            int k = last == null ? 1 : Json.AsInt(last["run"], 1);
            return V(g, true, "test set ran on this build" + (k > 1 ? " (test run " + k + ": re-run flagged)" : ""));
        }

        static Verdict GDocumented(JsonObject g, Ctx c)
        {
            bool app = g.Bool("application");
            int entered = Json.AsInt(c.P.State("document")["entered"], 0);
            var d = c.Entries.LastOrDefault(e => e.Str("tool") == "document_job" && N(e) > entered && (!app || e.Bool("application")));
            if (d != null) return V(g, true, "report written" + (app ? " with the application pages" : ""));
            return Wait(g, app ? "document_job with the application block not run yet" : "document_job not run yet");
        }

        // ================================================================= calibration

        /// <summary>
        /// The first training run of a threshold type: for each separation cell, the range on its high_for labels and on
        /// the others and the gap between the worst of one and the best of the other; "midpoint" proposes the middle of
        /// the common gap, "half_gap" half its width. Reversed or overlapping ranges get no proposal.
        /// </summary>
        static string Calibrate(JsonObject cal, Ctx c, JsonObject plan)
        {
            var lines = new List<string>();
            double lowSide = double.NegativeInfinity, highSide = double.PositiveInfinity;
            bool usable = true;
            var imgs = c.Images ?? new List<JsonObject>();
            JsonObject alias;
            var map = LabelMap(c.P, out alias);
            foreach (var s in Objs(cal["separation"]))
            {
                var cell = s.Str("cell");
                var high = Strs(s["high_for"]).Select(x => x.ToLowerInvariant()).ToList();
                var hi = new List<double>();
                var lo = new List<double>();
                foreach (var img in imgs)
                {
                    var l = LabelOf(c, img);
                    bool guess;
                    var key = l == null ? null : ExpectKey(map, alias, l, out guess);
                    var v = Val(img, cell);
                    if (key == null || double.IsNaN(v)) continue;
                    (high.Contains(key) ? hi : lo).Add(v);
                }
                if (hi.Count == 0 || lo.Count == 0) { lines.Add(Short(cell) + ": needs labelled images on both sides"); usable = false; continue; }
                double gap = hi.Min() - lo.Max();
                lines.Add(Short(cell) + " " + string.Join("/", high.ToArray()) + " " + Fmt(hi.Min()) + "-" + Fmt(hi.Max()) + ", others " + Fmt(lo.Min()) + "-" + Fmt(lo.Max()) + ", gap " + Fmt(gap));
                if (gap <= 0)
                {
                    usable = false;
                    lines.Add(hi.Max() < lo.Min() ? "reversed: the " + string.Join("/", high.ToArray()) + " images read lower" : "the ranges overlap: no level separates them");
                }
                lowSide = Math.Max(lowSide, lo.Max());
                highSide = Math.Min(highSide, hi.Min());
            }
            var proposed = new JsonObject();
            var prop = cal.Obj("propose");
            if (usable && prop != null && highSide > lowSide && !double.IsInfinity(highSide) && !double.IsInfinity(lowSide))
            {
                double gap = highSide - lowSide;
                Func<double, double> round = x => gap >= 4 ? Math.Round(x) : Math.Round(x, 1);
                foreach (var kv in prop)
                {
                    var how = Json.AsString(kv.Value);
                    double v = how == "half_gap" ? (gap >= 4 ? Math.Floor(gap / 2) : Math.Round(gap / 2, 1)) : how == "midpoint" ? round(lowSide + gap / 2) : double.NaN;
                    if (!double.IsNaN(v)) proposed[kv.Key] = Math.Abs(v - Math.Round(v)) < 1e-9 ? JsonNumber.From((long)Math.Round(v)) : JsonNumber.From(v);
                }
            }
            plan["calibration"] = Json.Obj("at", Now(), "lines", lines.Cast<object>().ToList(), "proposed", proposed);
            var text = "Calibration run (not counted): " + string.Join("; ", lines.ToArray());
            if (proposed.Count > 0)
                text += ". Proposed: " + string.Join(", ", proposed.Select(kv => Short(kv.Key) + " " + Json.AsString(kv.Value) + " (" + Json.AsString(prop[kv.Key]).Replace('_', ' ') + ")").ToArray());
            return text;
        }

        // ================================================================= moving through the graph

        /// <summary>What one update did, for the Plan line.</summary>
        sealed class Step
        {
            public string From, To;
            public readonly List<string> Path = new List<string>();
            public readonly List<string> Notes = new List<string>();
            /// <summary>The evaluate step's verdicts, and those of the step the plan waits at when this evidence concerned it.</summary>
            public List<Verdict> Judged, Waiting;
            public bool Failed;
            public string Hint;
        }

        static string NextOf(PlanDoc p, string id, string outcome)
        {
            var edges = (p.Resolved.Arr("edges") ?? new List<object>()).OfType<List<object>>()
                .Select(e => e.Select(Json.AsString).ToList()).Where(e => e.Count >= 2 && e[0] == id).ToList();
            if (edges.Count == 0) return "done";
            var hit = edges.FirstOrDefault(e => e.Count > 2 && e[2] == outcome) ?? edges.FirstOrDefault(e => e.Count == 2) ?? edges[0];
            return hit[1];
        }

        static void Enter(PlanDoc p, string id, int n)
        {
            p.Node = id;
            if (id == "done") return;
            var s = p.State(id);
            var state = s.Str("state");
            // a step left out on purpose stays skipped; Advance moves past it
            if (state != "needs_user" && state != "skipped") s["state"] = "current";
            s["entered"] = n;
        }

        static void StoreGates(PlanDoc p, string id, List<Verdict> vs)
        {
            p.State(id)["gates"] = vs.Select(v => v.ToJson()).ToList();
        }

        static void Complete(PlanDoc p, string id, int n, List<Verdict> vs, Ctx c)
        {
            var s = p.State(id);
            s["state"] = "done";
            s["at"] = Now();
            if (vs != null) StoreGates(p, id, vs);
            if (id == "design" && c != null)
            {
                var cur = LastImport(c);
                s["design"] = cur == null ? null : cur.Str("design");
            }
            if (id == "build" && c != null)
            {
                var want = p.State("design").Str("design");
                var b = LastBuild(c, want) ?? KeptBuild(p, want);
                if (b != null) { s["design"] = b.Str("design"); s["n"] = N(b); }
            }
        }

        static void Move(PlanDoc p, string from, string to, int n, Step st)
        {
            Enter(p, to, n);
            if (st.Path.Count == 0) st.Path.Add(from);
            st.Path.Add(to);
        }

        static List<object> Flags(PlanDoc p)
        {
            var flags = p.O.Arr("flags");
            if (flags == null) { flags = new List<object>(); p.O["flags"] = flags; }
            return flags;
        }

        /// <summary>Back to a step: it and every later step start again (a later step skipped on purpose stays skipped).
        /// Only evidence from now on counts: for design and later through the watermark "since", for the steps after
        /// design also through their own "after". The approvals of the steps from here on are asked again.</summary>
        static void BackTo(PlanDoc p, string id, int since)
        {
            var order = p.Order;
            int from = order.IndexOf(id);
            if (from < 0) return;
            int iDesign = order.IndexOf("design");
            for (int i = from; i < order.Count; i++)
            {
                var s = p.State(order[i]);
                if (i > from && s.Str("state") == "skipped") continue;
                s["state"] = "todo";
                foreach (var k in new[] { "gates", "design", "n", "at", "note" }) s.Remove(k);
                if (i > iDesign) s["after"] = since; else s.Remove("after");
            }
            if (from <= iDesign) p.O["since"] = since;
            var ap = p.O.Obj("approved");
            if (ap != null)
                for (int i = from; i < order.Count; i++)
                    foreach (var g in Objs(p.Def(order[i])["gates"]).Where(x => x.Str("kind") == "user")) ap.Remove(g.Str("approval") ?? "");
            Enter(p, id, since);
        }

        static string Hint(JsonObject def, List<Verdict> vs)
        {
            var of = def.Obj("on_fail");
            var bad = vs.FirstOrDefault(v => !v.Ok && !v.Pending);
            if (bad == null) return null;
            var h = of == null ? null : of.Str(bad.Kind);
            return Clip(h ?? DefaultHint(bad.Kind), 220);
        }

        static string DefaultHint(string kind)
        {
            switch (kind)
            {
                case "dry_run": return "Dry-run the design you build (import_to_vision_suite dry_run=true, same design), then fix its errors.";
                case "design_has": return "The design lacks what the plan expects (the agreed tools, the starter's results and settings): add them.";
                case "timed": return "Mark every vision row \"timed\": true so the SPEED panel shows its time.";
                case "verified": return "Read the verify reason in the build result, fix the design and build again.";
                case "run": return "Look at the #ERR cells (read_job sections=errors) and fix them before evaluating.";
                case "labels_match": return "view_image the mismatches with the regions drawn.";
                case "margin": return "Improve the contrast or the region before tuning the threshold.";
                case "speed": return "Shrink the search regions and angle ranges.";
            }
            return null;
        }

        /// <summary>
        /// An import of another job than the plan's (its save_as names another .jobx, e.g. another station's design): it
        /// is recorded but never moves the plan. Until the plan has an import of its own, the first design's job becomes the
        /// plan's job (the plan follows the job it is built as).
        /// </summary>
        static bool OtherJob(PlanDoc p, JsonObject e, Step st)
        {
            var job = e.Str("job");
            var mine = p.O.Str("job");
            if (string.IsNullOrEmpty(job) || string.Equals(job, mine, StringComparison.OrdinalIgnoreCase)) return false;
            bool follows = p.Ledger.OfType<JsonObject>().Any(x => !ReferenceEquals(x, e) && IsImport(x) &&
                                                                  string.Equals(x.Str("job") ?? mine, mine, StringComparison.OrdinalIgnoreCase));
            if (follows) return true;
            p.O["job"] = job;
            st.Notes.Add("the plan follows " + job + " from now on (the job this design builds)");
            return false;
        }

        /// <summary>
        /// Moves the plan along after new evidence: a new design after the design step sends it back there; every
        /// auto step whose gates pass is completed, and the plan stops at a user or judge step or a failing gate. The
        /// evaluate step is judged on a training run's per-image results; a failure goes to refine (the loop, capped),
        /// the calibration run of a threshold type goes back to design without counting, and the test run always goes
        /// on to the user. Held-back test images seen in any run are counted and flagged.
        /// </summary>
        static Step Advance(PlanDoc p, JsonObject entry, JsonObject ev, string project)
        {
            var st = new Step { From = p.Node };
            int n = entry == null ? p.MaxN : N(entry);
            var tool = entry == null ? null : entry.Str("tool");
            var set = entry == null ? null : entry.Str("set");
            bool run = tool == "vision_suite_run_images";
            bool trainRun = run && set == "train";

            if (tool == "import_to_vision_suite" && OtherJob(p, entry, st))
            {
                entry["other_job"] = true;
                st.Notes.Add((entry.Str("kind") == "dry_run" ? "dry run" : "build") + " of " + entry.Str("job") + " recorded: this plan follows " +
                             p.O.Str("job") + " (save_as='" + p.O.Str("job") + ".jobx') and stays at " + (p.Node ?? "").Replace('_', ' '));
                st.To = p.Node;
                return st;
            }

            if (run)
            {
                if (set == "test") RecordTest(p, entry, ev, project, st);
                else if (Json.AsInt(entry["test_images"], 0) > 0) FlagExposure(p, entry, st);
                // frames or files that are the whole training set: the training run, as images='train'
                if (trainRun && entry.Str("covers") == "train") st.Notes.Add("this run holds every training image (by file name): it counts as the training run");
            }
            if (tool == "document_job" && ev != null && ev["reviews"] != null) RecordReviews(p, ev, st);
            if (tool == "image_sets") NewBaseline(p, entry, st, n);
            var calib = p.O.Obj("calibration");
            if (calib != null && tool == "import_to_vision_suite" && entry.Str("kind") == "dry_run") calib["pending"] = false;

            int iDesign = p.Index("design");
            bool pastDesign = p.Node == "done" || p.Index(p.Node) > iDesign;
            if (tool == "import_to_vision_suite" && pastDesign && p.State("design").Str("state") == "done" &&
                entry.Str("kind") != "edit" && entry.Str("kind") != "save" && entry.Str("design") != null &&
                entry.Str("design") != p.State("design").Str("design"))
            {
                if (p.Node == "refine") { p.State("refine")["state"] = "done"; p.State("refine")["at"] = Now(); }
                st.Path.Add(p.Node);
                BackTo(p, "design", n - 1);
                st.Path.Add("design");
                st.Notes.Add("new design " + (entry.Str("design") ?? "") + ": back to the design step");
            }

            // refine: a training run of the built design is judged again only when the labels or the budget changed
            if (p.Node == "refine" && trainRun && ev != null && !RejudgeAtRefine(p, entry, project, st))
            {
                st.To = p.Node;
                return st;
            }

            for (int guard = 0; guard < 24; guard++)
            {
                var id = p.Node;
                if (string.IsNullOrEmpty(id) || id == "done") break;
                var def = p.Def(id);
                if (def == null) break;
                // a step left out with job_plan skip: straight on
                if (p.State(id).Str("state") == "skipped") { Move(p, id, NextOf(p, id, "pass"), n, st); continue; }
                var kind = def.Str("kind");
                var c = MakeCtx(p, id, ev, project);
                bool touched = Touches(def, tool);
                if (kind == "judge")
                {
                    // study and refine wait for job_plan complete (refine also ends with a new design, above)
                    if (touched)
                    {
                        var vs = EvalGates(def, c);
                        StoreGates(p, id, vs);
                        st.Waiting = vs;
                    }
                    break;
                }
                if (kind == "user")
                {
                    var vs = EvalGates(def, c);
                    StoreGates(p, id, vs);
                    if (vs.All(v => v.Ok)) { Complete(p, id, n, vs, c); Move(p, id, NextOf(p, id, "pass"), n, st); continue; }
                    p.State(id)["state"] = "waiting";
                    break;
                }
                if (id == "evaluate")
                {
                    if (!trainRun || ev == null) break;
                    var vs = EvalGates(def, c);
                    StoreGates(p, id, vs);
                    if (vs.Any(v => v.Pending))
                    {
                        // a run without per-image results, or a value the user still sets by hand: wait, do not count a loop
                        st.Waiting = vs;
                        p.State(id)["state"] = "waiting";
                        break;
                    }
                    st.Judged = vs;
                    // what the verdict rests on besides the design, so refine knows when to judge the same design again
                    p.State(id)["labels_key"] = LabelsKey(c.Sets);
                    p.State(id)["budget_key"] = BudgetKey(c.Mem);
                    bool ok = vs.All(v => v.Ok);
                    var loop = p.Loop;
                    var cal = def.Obj("calibrate");
                    if (cal != null && !loop.Bool("calibration_done"))
                    {
                        loop["calibration_done"] = true;
                        st.Notes.Insert(0, Calibrate(cal, c, p.O));
                        if (!ok)
                        {
                            Move(p, id, "design", n, st);
                            BackTo(p, "design", n);
                            p.State("evaluate")["state"] = "calibrated";
                            p.O.Obj("calibration")["pending"] = true;
                            break;
                        }
                    }
                    if (ok)
                    {
                        Complete(p, id, n, vs, c);
                        RememberThreshold(p, entry, vs, project);
                        Move(p, id, NextOf(p, id, "pass"), n, st);
                        continue;
                    }
                    int count = Json.AsInt(loop["count"], 0) + 1, cap = Json.AsInt(loop["cap"], 5);
                    loop["count"] = count;
                    p.State(id)["state"] = "failed";
                    st.Failed = true;
                    st.Hint = Hint(def, vs);
                    RememberAttempt(p, entry, vs, project, count);
                    var next = NextOf(p, id, "fail");
                    Move(p, id, next, n, st);
                    // the Next text says it: stop and ask the user
                    if (count >= cap) p.State(next)["state"] = "needs_user";
                    break;
                }
                {
                    var vs = EvalGates(def, c);
                    StoreGates(p, id, vs);
                    if (vs.All(v => v.Ok)) { Complete(p, id, n, vs, c); Move(p, id, NextOf(p, id, "pass"), n, st); continue; }
                    p.State(id)["state"] = "waiting";
                    if (touched) st.Waiting = vs;
                    if (touched && vs.Any(v => !v.Ok && !v.Pending)) { st.Failed = true; st.Hint = Hint(def, vs); }
                    break;
                }
            }
            st.To = p.Node;
            return st;
        }

        /// <summary>A short fingerprint of the training images and their labels: refine judges the same design again when
        /// it changes.</summary>
        static string LabelsKey(JobFolders.ImageSets sets)
        {
            if (sets == null) return "";
            return Sha1(string.Join("|", sets.Train.Select(f => Path.GetFileName(f) + "=" + (sets.LabelOf(f) ?? "")).ToArray()), 8);
        }

        /// <summary>At refine, a training run is judged again when it ran on the built design and the training labels or
        /// the speed budget changed since the failed evaluate (back to train_run; the loop count stays). Otherwise the
        /// line says why it is not.</summary>
        static bool RejudgeAtRefine(PlanDoc p, JsonObject entry, string project, Step st)
        {
            var built = p.State("build").Str("design");
            var ran = entry.Str("design");
            if (built != null && ran != null && ran != built)
            {
                st.Notes.Add("this run was on design " + ran + ", the plan's build is " + built + ": not judged");
                return false;
            }
            var ev = p.State("evaluate");
            var why = new List<string>();
            if (ev.Str("labels_key") != null && LabelsKey(JobFolders.Load(p.Folder)) != ev.Str("labels_key")) why.Add("the training labels changed");
            if (ev.Str("budget_key") != null && BudgetKey(project == null ? null : Memory.Load(Memory.PathFor(project))) != ev.Str("budget_key")) why.Add("the speed budget changed");
            if (why.Count == 0)
            {
                st.Notes.Add("design " + (built ?? "?") + " is unchanged since the failed evaluate, so this run is not judged: change the design, or job_plan back node=train_run to judge it again");
                return false;
            }
            st.Notes.Add(string.Join(" and ", why.ToArray()) + " since the failed evaluate: judged again");
            st.Path.Add("refine");
            BackTo(p, "train_run", N(entry) - 1);
            st.Path.Add("train_run");
            return true;
        }

        // ================================================================= the held-back test set

        /// <summary>Names of the held-back test images a run included (kept on its ledger entry).</summary>
        static void AddSeen(PlanDoc p, JsonObject entry)
        {
            var seen = Strs(p.O["test_seen"]);
            foreach (var x in Strs(entry["test_seen"])) if (!seen.Contains(x, StringComparer.OrdinalIgnoreCase)) seen.Add(x);
            p.O["test_seen"] = seen.Take(500).Cast<object>().ToList();
        }

        /// <summary>A run that included held-back test images without being the test run ('all', mixed or named files):
        /// flagged; the test run then counts as a re-run.</summary>
        static void FlagExposure(PlanDoc p, JsonObject entry, Step st)
        {
            int k = Json.AsInt(p.O["test_exposures"], 0) + 1;
            p.O["test_exposures"] = k;
            AddSeen(p, entry);
            int t = Json.AsInt(entry["test_images"], 0);
            var where = p.Node == "done" ? "after the report" : "at " + (p.Node ?? "").Replace('_', ' ');
            Flags(p).Add(t + " test image(s) in a '" + (entry.Str("set") ?? "files") + "' run " + where + " (n " + N(entry) + ")");
            st.Notes.Add(t + " held-back test image(s) in this run (" + where + "): flagged, do not tune on them; the test run will count as a re-run");
        }

        /// <summary>A test run: its result against the labels, flags for a re-run (counted over every run that showed
        /// the test images since the baseline, before the plan too) or a run before the training set passed, and an
        /// outcome in project memory. It never sends the plan to refine.</summary>
        static void RecordTest(PlanDoc p, JsonObject entry, JsonObject ev, string project, Step st)
        {
            var runs = p.O.Arr("test_runs");
            if (runs == null) { runs = new List<object>(); p.O["test_runs"] = runs; }
            var flags = Flags(p);
            int k = Json.AsInt(p.O["test_exposures"], 0) + 1;
            p.O["test_exposures"] = k;
            AddSeen(p, entry);
            var baseline = p.O.Obj("baseline");
            var t = Json.Obj("n", N(entry), "at", Now(), "design", entry.Str("design"), "images", entry["n_images"], "pass", entry["pass"], "fail", entry["fail"], "run", k);
            if (baseline != null) t["baseline"] = baseline["k"];
            var c = MakeCtx(p, "test_run", ev, project);
            var lm = Objs(p.Def("evaluate")["gates"]).FirstOrDefault(g => g.Str("kind") == "labels_match");
            string score;
            var details = new List<string>();
            double rate = double.NaN;
            if (c.Images != null && c.Images.Count > 0)
            {
                int right, considered, unlabelled;
                List<string> wrong, assumed;
                LabelStats(lm ?? Json.Obj("kind", "labels_match"), c, out right, out considered, out unlabelled, out wrong, out assumed);
                if (considered > 0) rate = (double)right / considered;
                score = "test " + right + "/" + considered + (considered > 0 ? " (" + Pct(rate) + ")" : "") + (unlabelled > 0 ? ", " + unlabelled + " unlabelled" : "");
                if (wrong.Count > 0) details.Add("wrong: " + string.Join(", ", wrong.Take(3).ToArray()));
                var mg = Objs(p.Def("evaluate")["gates"]).FirstOrDefault(g => g.Str("kind") == "margin");
                if (mg != null) details.Add(GMargin(mg, c).Why);
                t["right"] = right;
                t["labelled"] = considered;
            }
            else score = "test " + Json.AsInt(entry["pass"], 0) + " PASS, " + Json.AsInt(entry["fail"], 0) + " FAIL of " + Json.AsInt(entry["n_images"], 0) + " (no per-image results to compare with the labels)";
            if (!double.IsNaN(rate)) t["rate"] = Math.Round(rate, 4);
            var accept = p.Def("test_run") == null ? 1.0 : p.Def("test_run").Num("accept_rate", 1.0);
            // what the user must know comes first: the score, a re-run, a run too early, a result below the accept rate
            var marks = new List<string>();
            if (k > 1)
            {
                marks.Add("test re-run " + k + " (flagged in the plan and the report)");
                flags.Add("test re-run " + k + " (n " + N(entry) + ")");
            }
            if (p.Index(p.Node) < p.Index("test_run") && p.Node != "done")
            {
                marks.Add("run before the training set passed (at " + p.Node + "): flagged, do not tune on it");
                flags.Add("test run at " + p.Node + " (n " + N(entry) + ")");
            }
            if (!double.IsNaN(rate) && rate < accept - 1e-9) marks.Add("below " + Pct(accept) + ": this goes to the user, never back into refine");
            runs.Add(t);
            st.Notes.Add(score + (marks.Count > 0 ? "; " + string.Join("; ", marks.ToArray()) : ""));
            st.Notes.AddRange(details);
            var result = score + (details.Count > 0 ? "; " + string.Join("; ", details.ToArray()) : "");
            MemAuto(project, "outcome", "test", double.IsNaN(rate) ? null : (object)Math.Round(rate, 4), Clip(result, 200),
                        Json.Obj("job", p.O.Str("job"), "set", "test", "design", entry.Str("design"), "evidence", p.O.Str("plan_id") + "#" + N(entry)));
        }

        /// <summary>
        /// A person's reviewed verdicts on held-back test images (document_job reviewed=...): an image whose reviewed OK/NG
        /// differs from the job's own result was decided wrong, whatever its label says (a returned pick that is the wrong
        /// part), so the latest test run counts it wrong: right and rate drop, and a rate under the accept rate goes to the
        /// user as any test result does. The run's own count stays in right_job; each call counts from it again, and a
        /// review that agrees with the job changes nothing. Each review carries the image's result values, so "counted
        /// right" is judged on the check's own result cell (Result_Code for an orientation).
        /// </summary>
        static void RecordReviews(PlanDoc p, JsonObject ev, Step st)
        {
            var t = Objs(p.O["test_runs"]).LastOrDefault(x => x["set_aside"] == null);
            var reviews = Objs(ev["reviews"]);
            if (t == null || reviews.Count == 0) return;
            var lm = Objs(p.Def("evaluate") == null ? null : p.Def("evaluate")["gates"]).FirstOrDefault(g => g.Str("kind") == "labels_match");
            var result = (lm == null ? null : lm.Str("result")) ?? "Result_Pass";
            JsonObject alias;
            var map = LabelMap(p, out alias);
            var sets = JobFolders.Load(p.Folder);
            int lost = 0;
            var changed = new List<string>();
            foreach (var r in reviews)
            {
                if (r["pass"] == null) continue;
                bool job = r.Bool("pass"), ok = r.Str("reviewed") == "ok";
                if (job == ok) continue;
                changed.Add(Path.GetFileNameWithoutExtension(r.Str("name") ?? "?") + " " + (job ? "OK" : "NG") + " → reviewed " + (ok ? "OK" : "NG"));
                // counted right by its label before: now wrong
                bool guess;
                var l = sets == null ? null : sets.LabelOf(r.Str("name"));
                var key = l == null ? null : ExpectKey(map, alias, l, out guess);
                var got = Val(r, result);
                if (key != null && !double.IsNaN(got) && Math.Abs(Json.AsDouble(map[key]) - got) < 1e-6) lost++;
            }
            t["reviewed"] = reviews.Count;
            t["reviewed_changed"] = changed.Count;
            if (changed.Count == 0) { st.Notes.Add("reviewed " + reviews.Count + " test image(s): all as the job decided"); return; }
            var note = "reviewed " + reviews.Count + " test image(s), " + changed.Count + " decided wrong (" + string.Join(", ", changed.Take(3).ToArray()) +
                       (changed.Count > 3 ? " +" + (changed.Count - 3) : "") + ")";
            if (t["right"] != null && t["labelled"] != null)
            {
                if (t["right_job"] == null) t["right_job"] = t["right"];
                int labelled = Json.AsInt(t["labelled"], 0), right = Math.Max(0, Json.AsInt(t["right_job"], 0) - lost);
                t["right"] = right;
                if (labelled > 0)
                {
                    double rate = (double)right / labelled;
                    t["rate"] = Math.Round(rate, 4);
                    var accept = p.Def("test_run") == null ? 1.0 : p.Def("test_run").Num("accept_rate", 1.0);
                    note += ": test after review " + right + "/" + labelled + " (" + Pct(rate) + ")" + (rate < accept - 1e-9 ? "; below " + Pct(accept) + ": this goes to the user, never back into refine" : "");
                }
            }
            st.Notes.Add(note);
        }

        /// <summary>Test images moved into the training set after the test set showed them: a new baseline. The earlier
        /// test runs are set aside, the training set runs again, and the next test run counts as the first of the new
        /// baseline.</summary>
        static void NewBaseline(PlanDoc p, JsonObject entry, Step st, int n)
        {
            var seen = Strs(p.O["test_seen"]);
            if (seen.Count == 0) return;
            var sets = JobFolders.Load(p.Folder);
            if (sets == null) return;
            var train = new HashSet<string>(sets.Train.Select(f => Path.GetFileName(f)), StringComparer.OrdinalIgnoreCase);
            var moved = seen.Where(train.Contains).ToList();
            if (moved.Count == 0) return;
            var old = p.O.Obj("baseline");
            int k = (old == null ? 1 : Json.AsInt(old["k"], 1)) + 1;
            p.O["baseline"] = Json.Obj("k", k, "n", n, "at", Now(), "count", moved.Count, "moved", moved.Take(12).Cast<object>().ToList());
            foreach (var t in Objs(p.O["test_runs"]).Where(x => x["set_aside"] == null)) t["set_aside"] = "baseline " + k;
            p.O["test_seen"] = seen.Where(x => !train.Contains(x)).Cast<object>().ToList();
            p.O["test_exposures"] = 0;
            Flags(p).Add("new baseline " + k + ": " + moved.Count + " test image(s) moved into training (n " + n + "); earlier test runs set aside");
            var what = moved.Count + " test image(s) moved into training (" + string.Join(", ", moved.Take(3).Select(Path.GetFileNameWithoutExtension).ToArray()) +
                       (moved.Count > 3 ? " +" + (moved.Count - 3) : "") + "): new baseline " + k + ", earlier test runs set aside";
            if (p.Node == "done" || p.Index(p.Node) > p.Index("train_run"))
            {
                st.Path.Add(p.Node);
                BackTo(p, "train_run", n);
                st.Path.Add("train_run");
                what += "; run the training set again, then the test set once";
            }
            st.Notes.Add(what);
        }

        static void RememberAttempt(PlanDoc p, JsonObject entry, List<Verdict> vs, string project, int count)
        {
            var text = "Refine " + count + ": " + string.Join("; ", vs.Where(v => !v.Ok).Select(v => v.Why).ToArray());
            MemAuto(project, "attempt", "evaluate", null, Clip(text, Memory.TextLimit),
                        Json.Obj("job", p.O.Str("job"), "design", entry.Str("design"), "evidence", p.O.Str("plan_id") + "#" + N(entry)));
        }

        /// <summary>When evaluate passes: the numeric Setting_* values of the passing design (from its design file) with
        /// the run's numbers.</summary>
        static void RememberThreshold(PlanDoc p, JsonObject entry, List<Verdict> vs, string project)
        {
            var values = DesignSettings(p);
            var text = (values.Count > 0 ? string.Join(", ", values.Select(kv => Short(kv.Key) + " " + Json.AsString(kv.Value)).Take(8).ToArray()) + " passed train: " : "Passed train: ") +
                       string.Join("; ", vs.Select(v => v.Why).ToArray());
            MemAuto(project, "threshold", "thresholds", values.Count > 0 ? values : null, Clip(text, Memory.TextLimit),
                        Json.Obj("job", p.O.Str("job"), "design", entry.Str("design"), "evidence", p.O.Str("plan_id") + "#" + N(entry)));
        }

        static JsonObject DesignSettings(PlanDoc p)
        {
            var o = new JsonObject();
            var names = new List<string>();
            // the job the user builds in this job folder (it may be named differently from the plan's job)
            if (Cfg != null && !string.IsNullOrEmpty(Cfg.DefaultJob) && Cfg.DefaultJob.EndsWith(".jobx", StringComparison.OrdinalIgnoreCase) && Setup.IsInside(Cfg.DefaultJob, p.Folder))
                names.Add(Cfg.DefaultJob);
            names.Add(Path.Combine(p.Folder, (p.O.Str("job") ?? "Job") + ".jobx"));
            foreach (var job in names)
            {
                var path = JobPackage.DesignPath(job);
                if (!File.Exists(path)) continue;
                try
                {
                    var d = Json.Parse(Files.ReadText(path)) as JsonObject;
                    var layout = d == null ? null : d.Obj("layout");
                    if (layout == null) continue;
                    foreach (var s in Objs(layout["settings"]))
                    {
                        var type = (s.Str("type") ?? "number").ToLowerInvariant();
                        if ((type == "number" || type == "int" || type == "float") && s["value"] != null && s.Str("name") != null) o["Setting_" + s.Str("name")] = s["value"];
                    }
                    return o;
                }
                catch (Exception) { }
            }
            return o;
        }

        /// <summary>The camera-check text for a function that behaves differently Offline and in the emulator.</summary>
        public static string OnlineCheckText(string fn)
        {
            return fn + " behaves differently Offline and in the emulator: check it on the camera, Online.";
        }

        static void CameraChecks(JsonObject e, string project, string job)
        {
            var facts = e.Obj("facts");
            if (facts == null) return;
            foreach (var fn in Strs(facts["online_only"]))
                MemAuto(project, "camera_check", "online:" + fn, null, OnlineCheckText(fn), Json.Obj("job", job));
        }
    }
}
