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
    /// <summary>Application plans (see Plans.cs): the Plan line, the brief, the job_plan actions, the warm-up and the replay used by the tests.</summary>
    public static partial class Plans
    {
        // ================================================================= Plan line and brief

        static string NextText(PlanDoc p)
        {
            var starter = p.O.Str("starter_design");
            // the step that researches the approach (a plan made with an older graph has none: its strategy text below)
            var approach = ApproachNode(p);
            if (approach != null && p.Node == approach) return ApproachNext(p, approach);
            switch (p.Node)
            {
                case "study": return "contact_sheet and view_image the images, then job_plan complete note=<what decides PASS or FAIL>.";
                case "measure":
                    return FewImages(p) ?? RelabelNext(p) ?? "analyze_image on 3 or more images; label every image (image_sets) with 5 or more training images.";
                case "strategy": return "explain the strategy; when the user agrees, job_plan approve user_words=<their words>.";
                case "design": return DesignNext(p, starter);
                case "build": return "import_to_vision_suite start_from='blank' with verify, the design of the dry run.";
                case "train_run": return "vision_suite_run_images images='train'.";
                case "evaluate": return "vision_suite_run_images images='train' (judged against the labels).";
                case "refine":
                    return p.State("refine").Str("state") == "needs_user"
                        ? "loop cap " + Json.AsInt(p.Loop["cap"], 5) + " reached: stop and ask the user: a new strategy (job_plan back node=strategy), relabel the images, or raise the cap (job_plan approve node=refine)."
                        : "edit, dry_run, bench_design on the training images (predicts on this PC), then preview and import. Test set stays closed.";
                case "test_run": return "vision_suite_run_images images='test', once.";
                case "accept":
                    return TestBelow(p)
                        ? "show the user the result: job_plan approve node=accept user_words=<their words>; or back node=strategy; or move failing images into training (new baseline)."
                        : "show the user the test result; job_plan approve node=accept user_words=<their words>.";
                case "document": return "document_job with the application block.";
                case "done": return "the plan is complete.";
            }
            return "job_plan for the brief.";
        }

        /// <summary>The design step's Next: the first thing still missing (the calibration values, a dry run, its errors,
        /// what the design lacks, the timing, a preview of this design, the user's approval).</summary>
        static string DesignNext(PlanDoc p, string starter)
        {
            var cal = p.O.Obj("calibration");
            if (cal != null && cal.Bool("pending"))
            {
                var proposed = cal.Obj("proposed");
                if (proposed != null && proposed.Count > 0)
                    return "set the proposed values, record each (job_memory kind=decision param=... why=...), then dry_run, bench_design (sweep= to check the margin), preview_sheet and build.";
                return "no level separates the labels yet (see the calibration): change the regions, the light or the labels, then dry_run, preview_sheet and build.";
            }
            var edit = "edit " + (starter ?? "the design");
            foreach (var g in Objs(p.State("design")["gates"]).Where(x => !x.Bool("ok")))
            {
                bool pending = g.Bool("pending");
                switch (g.Str("kind"))
                {
                    case "dry_run": return pending ? edit + ", then import_to_vision_suite dry_run=true." : "fix the dry run's errors, then import_to_vision_suite dry_run=true again.";
                    case "design_has": if (!pending) return "add what the design lacks (see the check), then import_to_vision_suite dry_run=true again."; break;
                    case "timed": if (!pending) return "mark every vision row \"timed\": true, then import_to_vision_suite dry_run=true again."; break;
                    case "evidence":
                        var d = CurrentDesign(p);
                        return "preview_sheet of the same design" + (d != null ? " (" + d + ")" : "") + " once bench_design decides the training images as labelled, then import_to_vision_suite start_from='blank' with verify.";
                    case "user": return "show the user the preview; job_plan approve node=design user_words=<their words>.";
                }
            }
            return edit + ", import_to_vision_suite dry_run=true, then preview_sheet of the same design.";
        }

        /// <summary>The design hash of the latest import of this plan's job since the design step started.</summary>
        static string CurrentDesign(PlanDoc p)
        {
            int since = Json.AsInt(p.O["since"], 0);
            var e = p.Ledger.OfType<JsonObject>().LastOrDefault(x => N(x) > since && IsImport(x));
            return e == null ? null : e.Str("design");
        }

        /// <summary>The latest test run of this baseline is below the accept rate.</summary>
        static bool TestBelow(PlanDoc p)
        {
            var t = Objs(p.O["test_runs"]).LastOrDefault(x => x["set_aside"] == null);
            if (t == null || t["rate"] == null) return false;
            var def = p.Def("test_run");
            return Json.AsDouble(t["rate"], 1) < (def == null ? 1.0 : def.Num("accept_rate", 1.0)) - 1e-9;
        }

        /// <summary>The measure step's Next when the images cannot make the training set and a test set: ask for more, or
        /// skip with a reason. Null when there are enough (or not every image is labelled yet).</summary>
        static string FewImages(PlanDoc p)
        {
            var def = p.Def("measure");
            var g = def == null ? null : Objs(def["gates"]).FirstOrDefault(x => x.Str("kind") == "sets");
            var sets = g == null ? null : JobFolders.Load(p.Folder);
            if (sets == null) return null;
            var all = sets.All;
            int minTrain = Json.AsInt(g["min_train"] ?? 0, 0), per = Json.AsInt(g["min_per_class"] ?? 1, 1);
            JsonObject alias;
            var map = LabelMap(p, out alias);
            Func<string, int> total = k => all.Count(f => { bool guess; var l = sets.LabelOf(f); return l != null && ExpectKey(map, alias, l, out guess) == k; });
            // the class counts tell only once every image has a label the check can use
            List<string> unmapped, assumed;
            LabelFit(p, sets, out unmapped, out assumed);
            bool labelled = all.All(f => sets.LabelOf(f) != null) && unmapped.Count == 0;
            bool few = all.Count < minTrain + 1 || (labelled && Strs(g["classes"]).Any(k => total(k) < per));
            return few ? "only " + all.Count + " image(s) for a training and a test set: ask the user for more images, or job_plan skip note=<why>." : null;
        }

        /// <summary>The measure step's Next when some labels fit no class of the check: relabel them first.</summary>
        static string RelabelNext(PlanDoc p)
        {
            List<string> unmapped, assumed;
            LabelFit(p, JobFolders.Load(p.Folder), out unmapped, out assumed);
            if (unmapped.Count == 0) return null;
            JsonObject alias;
            return "relabel the images labelled " + Quoted(unmapped) + " with the user (image_sets action='label'): this check knows " +
                   string.Join(", ", LabelMap(p, out alias).Keys.ToArray()) + ".";
        }

        static string WherePath(PlanDoc p, Step st)
        {
            var path = st.Path.Count > 0 ? string.Join(" → ", st.Path.ToArray()) : p.Node;
            var loop = p.Loop;
            int count = Json.AsInt(loop["count"], 0);
            if (p.Node == "refine" || (count > 0 && p.Index(p.Node) >= p.Index("design") && p.Index(p.Node) <= p.Index("evaluate")))
                path += " " + count + "/" + Json.AsInt(loop["cap"], 5);
            return path;
        }

        /// <summary>One line when the plan moves on; at most 4 lines and 400 characters when a gate fails.</summary>
        static string PlanLine(PlanDoc p, Step st, bool withNext = true)
        {
            // notes first (calibration, test result), then the evaluate verdicts, then the step the plan waits at
            var parts = new List<string>(st.Notes);
            if (st.Judged != null) parts.AddRange(Shown(st.Judged));
            if (st.Waiting != null) parts.AddRange(Shown(st.Waiting));
            if (st.Path.Count == 0 && parts.Count == 0) return null;
            var head = "Plan (" + p.Resolved.Str("type") + ", " + WherePath(p, st) + ")";
            if (!withNext) return Fit(head, parts, LineLimit);
            var next = "Next: " + Clip(NextText(p), 160);
            if (st.Failed)
            {
                var hint = st.Hint == null ? null : "Hint: " + Clip(st.Hint, 150);
                // the first failed check always shows (up to 120 characters): the hint gives way first
                var first = parts.FirstOrDefault(x => x.StartsWith("✗ ", StringComparison.Ordinal)) ?? (parts.Count > 0 ? parts[0] : "");
                int need = head.Length + 2 + Math.Min(first.Length, 120) + 1;
                if (hint != null && LineLimit - next.Length - 1 - hint.Length - 1 < need)
                {
                    int left = LineLimit - next.Length - 1 - need - 1;
                    hint = left >= 60 ? Clip(hint, left) : null;
                }
                int room = LineLimit - next.Length - 1 - (hint == null ? 0 : hint.Length + 1);
                return Fit(head, parts, room) + "\n" + (hint != null ? hint + "\n" : "") + next;
            }
            return Fit(head, parts, LineLimit - next.Length - 1) + " " + next;
        }

        /// <summary>Failures first (marked), then what is still missing, then what passed; an approval that is not
        /// asked for is left out.</summary>
        static IEnumerable<string> Shown(List<Verdict> vs)
        {
            return vs.Where(v => !v.Ok && !v.Pending).Select(v => "✗ " + v.Why)
                     .Concat(vs.Where(v => !v.Ok && v.Pending).Select(v => v.Why))
                     .Concat(vs.Where(v => v.Ok && !(v.Kind == "user" && v.Why.EndsWith("not asked for"))).Select(v => v.Why));
        }

        /// <summary>The head and as many parts as fit in <paramref name="room"/> characters, ending with a full stop.</summary>
        static string Fit(string head, List<string> parts, int room)
        {
            var sb = new StringBuilder(head);
            for (int i = 0; i < parts.Count; i++)
            {
                var add = (i == 0 ? ": " : "; ") + parts[i];
                if (sb.Length + add.Length + 1 > room)
                {
                    int left = room - sb.Length - 1;
                    if (left > 24) sb.Append(Clip(add, left));
                    break;
                }
                sb.Append(add);
            }
            var s = sb.ToString().TrimEnd(' ', ';', '.');
            return s + (s.EndsWith("…") ? "" : ".");
        }

        static string Mark(string state)
        {
            switch (state)
            {
                case "done": return "✓";
                case "skipped": return " (skipped)";
                case "failed": return " ✗";
                case "needs_user": return " (needs you)";
                case "calibrated": return " (calibrated)";
            }
            return "";
        }

        /// <summary>The playbook recipe for a type: the "### heading" section of the spreadsheet-playbook card (matched
        /// from its start), up to the next ### or ## heading.</summary>
        public static string PlaybookSection(string heading)
        {
            if (string.IsNullOrEmpty(heading)) return null;
            var card = Reference.FindCard("spreadsheet-playbook");
            if (card == null) return null;
            var lines = card.Text.Replace("\r\n", "\n").Split('\n');
            int start = Array.FindIndex(lines, l => l.StartsWith("### ") && l.Substring(4).StartsWith(heading, StringComparison.OrdinalIgnoreCase));
            if (start < 0) return null;
            var sb = new StringBuilder();
            for (int i = start + 1; i < lines.Length && !lines[i].StartsWith("## ") && !lines[i].StartsWith("### "); i++) sb.AppendLine(lines[i]);
            return sb.ToString().Trim();
        }

        /// <summary>
        /// The brief for job_plan (at most 2,200 characters): where the plan is, the user's goal, what to do now and the
        /// checks, then (in full) the type's summary, the chosen blocks, proven functions, pitfalls, variants (until the
        /// strategy is agreed), blocks that fit and the playbook recipe, as room allows.
        /// </summary>
        static string Brief(PlanDoc p, bool full, string project, List<string> lead)
        {
            var r = p.Resolved;
            var order = p.Order;
            var node = p.Node;
            var def = p.Def(node);
            var loop = p.Loop;
            var variant = r.Obj("variant");
            var must = new List<string>();
            var extra = new List<string>();
            int idx = node == "done" ? order.Count : order.IndexOf(node) + 1;
            must.Add("Plan: " + r.Str("title") + " (" + r.Str("type") + (variant != null ? "/" + variant.Str("id") : "") +
                     (r.Obj("secondary") != null ? " + " + r.Obj("secondary").Str("type") : "") + "), step " + idx + "/" + order.Count + ": " +
                     (def != null ? def.Str("title") : "complete") + (def != null ? " [" + p.State(node).Str("state") + "]" : "") + ".");
            if (p.O.Str("request") != null) must.Add("Goal: " + Clip(p.O.Str("request"), 240));
            if (lead != null) must.AddRange(lead);
            must.Add("Steps: " + string.Join(", ", order.Select(id => id == node ? "[" + id + "]" : id + Mark(p.State(id).Str("state")) +
                                                                (id == "refine" ? " " + Json.AsInt(loop["count"], 0) + "/" + Json.AsInt(loop["cap"], 5) : "")).ToArray()) + ".");
            if (def != null)
            {
                var now = new StringBuilder("Now - " + def.Str("title") + ":");
                foreach (var d in Strs(def["do"])) now.Append("\n- ").Append(d);
                // with an approach to research, the type's way is one candidate to compare, not the answer
                if (def.Str("say") != null) now.Append(node == ApproachNode(p) ? "\n- The starter design's way (one candidate to compare): " : "\n- Strategy to explain: ").Append(def.Str("say"));
                if (node == "build" && def.Obj("verify") != null) now.Append("\n- verify: ").Append(Json.Write(def["verify"]));
                if (node == "build" && variant != null && variant.Str("build_note") != null) now.Append("\n- ").Append(variant.Str("build_note"));
                if (node == "test_run") now.Append("\n- Accept rate ").Append(Pct(def.Num("accept_rate", 1.0))).Append("; a lower rate goes to the user, never into refine.");
                if (node == "document") foreach (var h in Strs(def["findings_hint"])) now.Append("\n- Finding: ").Append(h);
                if (node == "refine")
                {
                    var ev = p.State("evaluate");
                    foreach (var gv in Objs(ev["gates"]).Where(x => !x.Bool("ok"))) now.Append("\n- ✗ ").Append(gv.Str("why"));
                    var of = p.Def("evaluate") == null ? null : p.Def("evaluate").Obj("on_fail");
                    if (of != null) foreach (var gv in Objs(ev["gates"]).Where(x => !x.Bool("ok"))) if (of.Str(gv.Str("kind")) != null) now.Append("\n- Hint: ").Append(of.Str(gv.Str("kind")));
                }
                var gates = Objs(p.State(node)["gates"]);
                if (gates.Count > 0 && node != "refine")
                    now.Append("\nChecks: ").Append(string.Join("; ", gates.Select(x => (x.Bool("ok") ? "✓ " : x.Bool("pending") ? "(waiting) " : "✗ ") + x.Str("why")).ToArray()));
                must.Add(now.ToString());
            }
            must.AddRange(ApproachBrief(p, node));
            var cal = p.O.Obj("calibration");
            if (cal != null && cal.Bool("pending") && node == "design")
            {
                var proposed = cal.Obj("proposed");
                must.Add("Calibration: " + string.Join("; ", Strs(cal["lines"]).ToArray()) + ". " +
                         (proposed != null && proposed.Count > 0 ? "Proposed: " + string.Join(", ", proposed.Select(kv => kv.Key + " " + Json.AsString(kv.Value)).ToArray()) + "."
                                                                 : "Nothing proposed: no level separates the labelled images yet."));
            }
            if (p.Index(node) >= 0 && p.Index(node) <= p.Index("build"))
            {
                // the plan follows one job: the build's save_as names it
                var save = "build it as save_as='" + p.O.Str("job") + ".jobx' (the job this plan follows)";
                must.Add(p.O.Str("starter_design") != null
                    ? "Starter design: " + p.O.Str("starter_design") + " (spec_file for import_to_vision_suite dry_run=true and preview_sheet); " + save + "."
                    : "Design: " + save + ".");
            }
            if (p.Index(node) >= 0 && p.Index(node) <= p.Index("evaluate"))
            {
                var labels = LabelNote(p, JobFolders.Load(p.Folder));
                if (labels != null) must.Add(labels);
            }
            var flags = Strs(p.O["flags"]);
            if (flags.Count > 0) must.Add("Flags: " + string.Join("; ", flags.ToArray()) + ".");
            must.Add("Next: " + NextText(p));

            if (project != null)
            {
                var mem = Memory.ForNode(Memory.Load(Memory.PathFor(project)), node, p.O.Str("job"));
                if (mem.Count > 0) extra.Add("Memory: " + string.Join("; ", mem.Take(6).ToArray()) + ".");
            }
            if (full)
            {
                if (r.Str("summary") != null) extra.Add("How: " + r.Str("summary") + (r.Str("evidence") != null ? " (" + r.Str("evidence") + ")" : ""));
                if (r.Str("note") != null) extra.Add("Note: " + r.Str("note"));
                var chosen = Objs(r["blocks"]);
                if (chosen.Count > 0) extra.Add("Add-on blocks: " + string.Join("; ", chosen.Select(b => b.Str("id") + " " + b.Str("name") + (b.Bool("fragment") ? " (rows in the starter design)" : " (recipe: camera_reference topic='events-registers' section='" + b.Str("id") + "')")).ToArray()));
                var fns = Objs(r["functions"]);
                if (fns.Count > 0) extra.Add("Functions: " + string.Join("; ", fns.Select(f => f.Str("name") + ": " + f.Str("note") + (f.Str("seen") != null ? " (" + f.Str("seen") + ")" : "")).ToArray()));
                var pit = Objs(r["pitfalls"]);
                if (pit.Count > 0) extra.Add("Pitfalls: " + string.Join(" ", pit.Select(x => x.Str("id") + " " + x.Str("text")).ToArray()));
                // the variants matter until the strategy is agreed; after that the chosen one is in the head line
                var vars = Objs(r["variants"]);
                if (vars.Count > 1 && p.Index(node) >= 0 && p.Index(node) <= p.Index("strategy"))
                    extra.Add("Variants (job_plan start restart=true variant=...): " + string.Join("; ", vars.Select(v => v.Str("id") + (variant != null && v.Str("id") == variant.Str("id") ? " (chosen)" : "") +
                                                                                       (v.Obj("requires") != null && v.Obj("requires").Bool("edge_ai_key") ? " (needs the Edge AI key)" : "") + ": " + v.Str("when")).ToArray()));
                // blocks the request's words call for, then the ones the type suggests; never added without job_plan block
                var sug = Objs(p.O.Obj("route") == null ? null : p.O.Obj("route")["blocks"]).Select(b => BlockEntry(b.Str("id")))
                    .Concat(Strs(r.Obj("suggest_blocks") == null ? null : r.Obj("suggest_blocks")["suggest"]).Select(BlockEntry))
                    .Where(b => b != null && !chosen.Any(x => x.Str("id") == b.Str("id"))).GroupBy(b => b.Str("id")).Select(g => g.First()).Take(3).ToList();
                if (sug.Count > 0) extra.Add("Add-ons that fit (job_plan block blocks=[...]): " + string.Join("; ", sug.Select(b => b.Str("id") + " " + b.Str("name") + " (" + b.Str("seen") + ") -> camera_reference topic='events-registers' section='" + b.Str("id") + "'").ToArray()) + ".");
                var play = PlaybookSection(r.Str("playbook"));
                if (play != null) extra.Add("Playbook - " + r.Str("playbook") + ":\n" + play);
                var sec = r.Obj("secondary");
                if (sec != null && PlaybookSection(sec.Str("playbook")) != null) extra.Add("Playbook - " + sec.Str("playbook") + ":\n" + PlaybookSection(sec.Str("playbook")));
            }
            var sb = new StringBuilder(string.Join("\n", must.ToArray()));
            foreach (var x in extra)
            {
                // in order of importance: what fits goes in; a long item is cut only when there is real room left
                int room = BriefLimit - sb.Length - 1;
                if (x.Length <= room) sb.Append('\n').Append(x);
                else if (room >= 200) sb.Append('\n').Append(Clip(x, room));
            }
            return Clip(sb.ToString(), BriefLimit);
        }

        static JsonObject PlanJson(PlanDoc p)
        {
            var order = p.Order;
            var loop = p.Loop;
            var r = p.Resolved;
            return Json.Obj("plan_id", p.O.Str("plan_id"), "type", r.Str("type"), "title", r.Str("title"),
                            "variant", r.Obj("variant") == null ? null : r.Obj("variant").Str("id"), "node", p.Node,
                            "index", p.Node == "done" ? order.Count : order.IndexOf(p.Node) + 1, "count", order.Count,
                            "loop", Json.Arr(Json.AsInt(loop["count"], 0), Json.AsInt(loop["cap"], 5)),
                            "nodes", order.Select(id => (object)Json.Obj("id", id, "title", p.Def(id).Str("title"), "kind", p.Def(id).Str("kind"), "state", p.State(id).Str("state"))).ToList());
        }

        /// <summary>"Plan: Orientation and polarity 8/11, evaluate failed, refine 1/5 (job_plan for the brief)" for the
        /// quick_start check and workspace_setup status; null without a plan.</summary>
        public static string StatusLine()
        {
            var s = Summary();
            if (s == null) return null;
            var loop = s.Arr("loop") ?? new List<object>();
            int n = loop.Count > 0 ? Json.AsInt(loop[0], 0) : 0, cap = loop.Count > 1 ? Json.AsInt(loop[1], 5) : 5;
            var node = s.Str("node") ?? "";
            string where;
            if (node == "done") where = "complete";
            else if (node == "refine")
                where = (Objs(s["gates"]).Any(g => !g.Bool("ok")) ? "evaluate failed, " : "") + "refine " + n + "/" + cap + (s.Str("state") == "needs_user" ? " (needs you)" : "");
            else
                where = node.Replace('_', ' ') + StateWords(s.Str("state")) + (n > 0 ? ", refine " + n + "/" + cap : "");
            return "Plan: " + s.Str("title") + " " + Json.AsInt(s["index"], 0) + "/" + Json.AsInt(s["count"], 0) + ", " + where + " (job_plan for the brief)";
        }

        static string StateWords(string state)
        {
            switch (state)
            {
                case "failed": return " failed";
                case "waiting": return " waiting";
                case "needs_user": return " (needs you)";
                case "calibrated": return " calibrated";
            }
            return "";
        }

        // the dashboard polls: the summary is rebuilt only when plan.json changed on disk
        static string _summaryKey;
        static JsonObject _summary;

        /// <summary>The plan for the Quick Start dashboard: {type, title, variant, node, index, count, state, loop, gates,
        /// waiting}. At refine the gates are those of the failed evaluate step. Null without a plan.</summary>
        public static JsonObject Summary()
        {
            var folder = JobFolderOf(Cfg);
            if (folder == null) return null;
            var path = Path.Combine(folder, PlanFileName);
            string key;
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) return null;
                key = path + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length;
            }
            catch (Exception) { return null; }
            lock (Gate)
            {
                if (key == _summaryKey && _summary != null) return (JsonObject)Clone(_summary);
                var p = LoadPlan(folder);
                if (p == null) return null;
                var o = PlanJson(p);
                o.Remove("nodes");
                o.Remove("plan_id");
                o["state"] = p.Node == "done" ? "done" : p.State(p.Node).Str("state");
                // the dashboard heads Claude's rows with the step they belong to, and names the job in them
                var def = p.Node == "done" ? null : p.Def(p.Node);
                o["node_title"] = def == null ? null : def.Str("title");
                o["job"] = p.O.Str("job");
                var from = p.Node == "done" ? "document" : p.Node == "refine" ? "evaluate" : p.Node;
                o["gates"] = Objs(p.State(from)["gates"]).Select(g => (object)Json.Obj("label", g.Str("kind"), "ok", g.Bool("ok"), "why", g.Str("why"))).ToList();
                o["waiting"] = NextText(p);
                // the researched approach while the plan waits at it: the dashboard asks the user to agree it
                var card = ApproachCard(p);
                if (card != null) o["approach"] = card;
                _summaryKey = key;
                _summary = o;
                return (JsonObject)Clone(o);
            }
        }

        /// <summary>True when the job folder has a plan (plan.json), without reading it.</summary>
        public static bool HasPlan()
        {
            var folder = JobFolderOf(Cfg);
            return folder != null && File.Exists(Path.Combine(folder, PlanFileName));
        }

        // ================================================================= job_plan actions

        static string JobName(Config cfg, string folder, string given)
        {
            if (!string.IsNullOrWhiteSpace(given))
            {
                var n = given.Trim();
                if (n.EndsWith(".jobx", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 5);
                foreach (var ch in Path.GetInvalidFileNameChars()) n = n.Replace(ch, '-');
                return n;
            }
            if (folder == null) return null;
            if (cfg != null && !string.IsNullOrEmpty(cfg.DefaultJob) && cfg.DefaultJob.EndsWith(".jobx", StringComparison.OrdinalIgnoreCase) && Setup.IsInside(cfg.DefaultJob, folder))
                return Path.GetFileNameWithoutExtension(cfg.DefaultJob);
            var name = Path.GetFileName(folder.TrimEnd('\\'));
            int i = name.IndexOf(JobFolders.Marker, StringComparison.OrdinalIgnoreCase);
            return i > 0 ? name.Substring(0, i) : name;
        }

        /// <summary>The job the plan is about (its name, without .jobx), or the job folder's name; null without a job folder.</summary>
        public static string CurrentJob()
        {
            var folder = JobFolderOf(Cfg);
            if (folder == null) return null;
            lock (Gate)
            {
                var p = LoadPlan(folder);
                return p != null ? p.O.Str("job") : JobName(Cfg, folder, null);
            }
        }

        static RouteInput Input(Config cfg, string request, string folder, PlanDoc p, string project, string job)
        {
            var inp = new RouteInput { Request = request ?? "", Model = cfg == null ? null : cfg.DefaultModel };
            var sets = folder == null ? null : JobFolders.Load(folder);
            if (sets != null) inp.Labels = sets.Classes.Count > 0 ? sets.Classes.ToList() : sets.Labels.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var ledger = p != null ? p.Ledger.OfType<JsonObject>().ToList() : new List<JsonObject>();
            List<JsonObject> buf;
            if (Buffer.TryGetValue(BufferKey(project), out buf)) ledger.AddRange(buf);
            inp.MultiBlobImages = ledger.Where(e => e.Str("tool") == "analyze_image" && Json.AsInt(e["count"], 0) >= 3).Select(e => e.Str("image") ?? "").Distinct().Count();
            // the application type this job had before (another job in the same project may have another)
            if (project != null) inp.MemoryType = Memory.ApplicationType(Memory.Load(Memory.PathFor(project)), job);
            return inp;
        }

        static JsonObject Reply(string status, JsonObject route, PlanDoc p, string brief)
        {
            var o = new JsonObject();
            o["status"] = status;
            if (route != null)
            {
                o["candidates"] = Objs(route["candidates"]).Select(c => (object)Json.Obj("type", c.Str("type"), "score", c["score"], "why", c["why"])).ToList();
                o["ask"] = route.Str("ask");
                if (route["warnings"] != null) o["warnings"] = route["warnings"];
                o["blocks"] = route["blocks"];
            }
            if (p != null) { o["plan"] = PlanJson(p); o["starter_design"] = p.O.Str("starter_design"); }
            o["brief"] = brief;
            return o;
        }

        static string RouteText(JsonObject route)
        {
            var cands = Objs(route["candidates"]).Take(3).Select(c => c.Str("type") + " " + Json.AsString(c["score"]) +
                (Strs(c["why"]).Count > 0 ? " (" + string.Join(", ", Strs(c["why"]).Take(4).ToArray()) + ")" : "")).ToArray();
            var s = "Route: " + route.Str("status") + " - " + string.Join("; ", cands) + ".";
            foreach (var w in Strs(route["warnings"])) s += " Warning: " + w;
            return s;
        }

        /// <summary>job_plan start: routes the request (or takes the type), creates the job folder when job_name is
        /// given, freezes the resolved graph in plan.json, adopts the pre-plan evidence and writes the starter design.</summary>
        public static ToolResult Start(JsonObject args)
        {
            var cfg = Cfg;
            if (cfg == null) throw new ToolException("The plan tools are not ready.");
            var request = args.Str("request");
            if (request != null && request.Trim().Length == 0) request = null;
            var type = args.Str("type");
            var blocks = Strs(args["blocks"]);
            var folder = JobFolderOf(cfg);
            var project = ProjectOf(cfg, folder);
            lock (Gate)
            {
                MemQueue.Clear();
                var existing = LoadPlan(folder);
                var given = args.Str("job_name");
                var job = !string.IsNullOrWhiteSpace(given) ? JobName(cfg, folder, given) : existing != null ? existing.O.Str("job") : JobName(cfg, folder, null);
                var inp = Input(cfg, request, folder, existing, project, job);
                if (args.Bool("route_only"))
                {
                    var rt = Route(inp, type);
                    var text = RouteText(rt) + (rt.Str("ask") != null ? "\nAsk the user: " + rt.Str("ask") : "") +
                               (Objs(rt["blocks"]).Count > 0 ? "\nAdd-ons that fit: " + string.Join("; ", Objs(rt["blocks"]).Select(b => b.Str("id") + " " + b.Str("name")).ToArray()) : "") +
                               "\nNothing was written (route_only).";
                    var res0 = new ToolResult().Text(text);
                    res0.Structured = Reply(rt.Str("status") == "ambiguous" ? "ambiguous" : "routed", rt, null, null);
                    return res0;
                }
                if (existing != null && !args.Bool("restart") && !args.Bool("upgrade"))
                {
                    if (!string.IsNullOrWhiteSpace(given) && !string.Equals(job, existing.O.Str("job"), StringComparison.OrdinalIgnoreCase))
                    {
                        // another job's name: this folder's plan belongs to its own job, so nothing is resumed or mixed
                        var text = "This job folder holds the plan of " + existing.O.Str("job") + " (" + existing.O.Str("plan_id") + ", step " + existing.Node + "), not of " + job + ". " +
                                   "For a new job: image_sets action='create' name='" + job + "' (its own job folder, with the images labelled again), or workspace_setup " +
                                   "action='choose' job_file='new'; then job_plan start. To give this plan another job name: job_plan start restart=true job_name='" + job + "'.";
                        var rx = new ToolResult().Text(text);
                        rx.Structured = Reply("other_job", null, existing, text);
                        return rx;
                    }
                    var note = new List<string> { "A plan exists for this job (" + existing.O.Str("plan_id") + "): resumed. restart=true starts again and keeps the evidence; upgrade=true adopts newer graphs." };
                    var b = Brief(existing, true, project, note);
                    var rr = new ToolResult().Text(b);
                    rr.Structured = Reply("resumed", null, existing, b);
                    return rr;
                }
                if (existing != null && args.Bool("upgrade") && !args.Bool("restart")) return Upgrade(existing, project);
                if (string.IsNullOrEmpty(cfg.DefaultProject) || !Directory.Exists(cfg.DefaultProject) || !Session.ProjectConfirmed)
                    throw new ToolException("Choose the project folder first (the Quick Start panel, or workspace_setup action='choose').");
                var route = Route(inp, type);
                if (route.Str("status") == "ambiguous")
                {
                    var text = RouteText(route) + "\nNo plan yet: the request fits more than one application. Ask the user: " + route.Str("ask") +
                               "\nThen job_plan start with their answer in request, or the type= the question names.";
                    var res1 = new ToolResult().Text(text);
                    res1.Structured = Reply("ambiguous", route, null, null);
                    return res1;
                }
                if (folder == null)
                {
                    if (string.IsNullOrWhiteSpace(given))
                        throw new ToolException("This job has no folder yet: give job_name (it names the new job folder), or create the image sets first (image_sets action='create' name=...).");
                    folder = JobFolders.Create(cfg.DefaultProject, given);
                    cfg.JobFolder = folder;
                    cfg.DefaultJob = "new";
                    try { cfg.Save(); } catch (Exception) { }
                    SessionNote("New job folder " + cfg.Display(folder));
                }
                var notes = new List<string>();
                var memDoc = Memory.Load(Memory.PathFor(project));
                var approvals = Memory.Approvals(memDoc) ?? Strs(G.Spine["approvals_default"]);
                // a variant the measurements point to (many parts per image: many_parts), unless Claude names one
                var variantId = args.Str("variant");
                if (string.IsNullOrEmpty(variantId))
                {
                    var ov = OverlayOf(route.Str("primary"));
                    var sig = Signals(inp);
                    var pick = ov == null ? null : Objs(ov["variants"]).FirstOrDefault(v => v.Str("prefer_when") != null && sig.ContainsKey(v.Str("prefer_when")) && sig[v.Str("prefer_when")]);
                    if (pick != null)
                    {
                        variantId = pick.Str("id");
                        notes.Add("Variant " + variantId + " (" + pick.Str("prefer_when").Replace('_', ' ') + "): " + pick.Str("when"));
                    }
                }
                var resolved = Resolve(route.Str("primary"), variantId, route.Str("secondary"), blocks, approvals, notes);
                var carried = new List<JsonObject>();
                if (existing != null)
                {
                    // restart: the old plan is archived (only now that the new graph resolved), its evidence carries over
                    var archive = Path.Combine(folder, "plan-" + Json.AsInt(existing.O["rev"], 0) + ".json");
                    try { if (File.Exists(archive)) File.Delete(archive); File.Move(existing.Path, archive); } catch (Exception ex) { Log.Write("Could not archive the plan: " + ex.Message); }
                    carried.AddRange(existing.Ledger.OfType<JsonObject>());
                }
                var p = new PlanDoc { Folder = folder, Path = Path.Combine(folder, PlanFileName) };
                p.O = new JsonObject();
                p.O["about_this_file"] = "Claude's plan for this job: the application graph, where it is and the evidence the connector recorded from its own tools. Delete it to restart the plan.";
                p.O["plan_id"] = "pl-" + Guid.NewGuid().ToString("N").Substring(0, 6);
                p.O["rev"] = 0;
                p.O["created"] = Now();
                var variant = resolved.Obj("variant");
                p.O["graph"] = Json.Obj("type", resolved.Str("type"), "variant", variant == null ? null : variant.Str("id"), "secondary", route.Str("secondary"),
                                        "version", Json.AsString(resolved.Obj("versions")["type"]), "spine", Json.AsString(resolved.Obj("versions")["spine"]),
                                        "blocks", Objs(resolved["blocks"]).Select(b => (object)b.Str("name")).ToList(), "hash", Sha1(Json.Write(resolved), 8));
                p.O["resolved"] = resolved;
                p.O["route"] = Json.Obj("status", route.Str("status"), "candidates", route["candidates"], "blocks", route["blocks"]);
                p.O["job"] = JobName(cfg, folder, given);
                if (request == null && existing != null) request = existing.O.Str("request");
                if (request != null) p.O["request"] = Clip(request, 400);
                p.O["approvals"] = approvals.Cast<object>().ToList();
                p.O["approved"] = new JsonObject();
                p.O["node"] = "study";
                p.O["since"] = 0;
                p.O["loop"] = Json.Obj("count", 0, "cap", Json.AsInt(Objs(resolved["nodes"]).First(n => n.Str("id") == "refine").Obj("loop")["cap"], 5), "calibration_done", false);
                p.O["nodes"] = new JsonObject();
                p.O["ledger"] = new List<object>();
                p.O["test_runs"] = new List<object>();
                p.O["overrides"] = new List<object>();
                p.O["flags"] = new List<object>();
                // adopt the evidence gathered before the plan (and the old plan's, on restart, renumbered)
                List<JsonObject> buf;
                var early = new List<JsonObject>();
                if (Buffer.TryGetValue(BufferKey(project), out buf)) { early.AddRange(buf); Buffer.Remove(BufferKey(project)); }
                var renumbered = new Dictionary<int, int>();
                int k = 0;
                foreach (var e in carried) { var x = (JsonObject)Clone(e); renumbered[N(e)] = ++k; x["n"] = k; p.Ledger.Add(x); }
                var adopted = new List<JsonObject>();
                foreach (var e in early) { var x = (JsonObject)Clone(e); x["n"] = ++k; p.Ledger.Add(x); adopted.Add(x); }
                if (existing != null)
                {
                    // a restart keeps the study and measure evidence; the design and later steps start from here
                    p.O["since"] = k;
                    if (existing.O.Str("starter_hash") != null) p.O["starter_hash"] = existing.O.Str("starter_hash");
                    // what the held-back test set went through stays with the job
                    foreach (var key in new[] { "flags", "test_runs", "test_seen", "test_exposures" })
                        if (existing.O[key] != null) p.O[key] = Clone(existing.O[key]);
                    // the researched approach stays too, for the user to agree again (or Claude to record anew)
                    var ap = existing.O.Obj("approach");
                    if (ap != null)
                    {
                        var na = (JsonObject)Clone(ap);
                        int an;
                        na["n"] = renumbered.TryGetValue(Json.AsInt(ap["n"], 0), out an) ? an : 0;
                        p.O["approach"] = na;
                        if (existing.O["approach_feedback"] != null) p.O["approach_feedback"] = Clone(existing.O["approach_feedback"]);
                    }
                    var bl = existing.O.Obj("baseline");
                    if (bl != null)
                    {
                        var nb = (JsonObject)Clone(bl);
                        int nn;
                        nb["n"] = renumbered.TryGetValue(Json.AsInt(bl["n"], 0), out nn) ? nn : 0;
                        p.O["baseline"] = nb;
                    }
                }
                // test images run before the plan count too: the test run will be a re-run
                var seenEarly = adopted.Where(x => x.Str("tool") == "vision_suite_run_images" && (x.Str("set") == "test" || Json.AsInt(x["test_images"], 0) > 0)).ToList();
                if (seenEarly.Count > 0)
                {
                    p.O["test_exposures"] = Json.AsInt(p.O["test_exposures"], 0) + seenEarly.Count;
                    foreach (var x in seenEarly) AddSeen(p, x);
                    Flags(p).Add(seenEarly.Count + " run(s) with held-back test images before the plan (n " + string.Join(", ", seenEarly.Select(x => N(x).ToString(Inv)).ToArray()) + ")");
                    notes.Add("The held-back test images already ran before the plan: the test run will be flagged as a re-run.");
                }
                // builds made before the plan: the plan follows their job when they all build one
                var imported = p.Ledger.OfType<JsonObject>().Where(x => x.Str("tool") == "import_to_vision_suite" && x.Str("job") != null).Select(x => x.Str("job")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (existing == null && string.IsNullOrWhiteSpace(given) && imported.Count == 1 && !string.Equals(imported[0], p.O.Str("job"), StringComparison.OrdinalIgnoreCase))
                {
                    p.O["job"] = imported[0];
                    notes.Add("The plan follows " + imported[0] + ", the job dry-run or built before the plan.");
                }
                foreach (var x in p.Ledger.OfType<JsonObject>().Where(x => x.Str("tool") == "import_to_vision_suite" && x.Str("job") != null && !string.Equals(x.Str("job"), p.O.Str("job"), StringComparison.OrdinalIgnoreCase)))
                    x["other_job"] = true;
                foreach (var e in p.Ledger.OfType<JsonObject>().Where(x => x.Str("tool") == "import_to_vision_suite")) CameraChecks(e, project, e.Str("job") ?? p.O.Str("job"));
                Enter(p, "study", 0);
                p.Ledger.Add(Json.Obj("n", ++k, "at", DateTime.Now.ToString("HH:mm:ss", Inv), "tool", "job_plan", "action", "start"));
                // study is a judgement step, but evidence from before the plan completes it
                var sdef = p.Def("study");
                var svs = EvalGates(sdef, MakeCtx(p, "study", null, project));
                var lead = new List<string> { RouteText(route) };
                if (svs.All(v => v.Ok))
                {
                    Complete(p, "study", k, svs, null);
                    p.State("study")["note"] = request != null ? "done before the plan; the goal: " + Clip(request, 200) : "done before the plan (evidence adopted)";
                    Enter(p, NextOf(p, "study", "pass"), k);
                }
                else StoreGates(p, "study", svs);
                Advance(p, null, null, project);
                var starter = WriteStarter(p, notes);
                if (starter != null) p.O["starter_design"] = starter;
                else notes.Add(resolved.Str("depth") == "index"
                    ? "No starter fragment for this type yet: build the layout from the playbook recipe below (layout template, read_guide design-files)."
                    : "This variant has no starter fragment (the user trains it in Vision Suite): see the variant's build note.");
                if (variant != null && variant.Obj("requires") != null && variant.Obj("requires").Bool("edge_ai_key") && Setup.EdgeAiKey() == null)
                    notes.Add("Variant " + variant.Str("id") + " needs the Edge AI licence key, which is not plugged in.");
                SavePlan(p);
                MemAuto(project, "decision", "application_type", resolved.Str("type") + (variant != null ? "/" + variant.Str("id") : ""),
                            "Plan: " + resolved.Str("title") + (variant != null ? ", variant " + variant.Str("id") : "") + (route.Str("secondary") != null ? " with " + route.Str("secondary") : "") + ".",
                            Json.Obj("job", p.O.Str("job"), "evidence", p.O.Str("plan_id")));
                foreach (var b in Objs(resolved["blocks"]))
                {
                    int i = 0;
                    foreach (var check in Strs(b["camera_checks"])) MemAuto(project, "camera_check", "block:" + b.Str("name") + ":" + (++i), null, check, Json.Obj("job", p.O.Str("job")));
                    foreach (var fn in Strs(b["online_only"])) MemAuto(project, "camera_check", "online:" + fn, null, OnlineCheckText(fn), Json.Obj("job", p.O.Str("job")));
                }
                FlushMemory();
                lead.AddRange(notes);
                var brief = Brief(p, !args.Has("detail") || args.Str("detail") == "full", project, lead);
                SessionNote("Plan: " + resolved.Str("title") + " (" + p.Node + ")");
                var res = new ToolResult().Text(brief);
                res.Structured = Reply("planned", route, p, brief);
                return res;
            }
        }

        static ToolResult Upgrade(PlanDoc p, string project)
        {
            var g = p.O.Obj("graph");
            var notes = new List<string>();
            var resolved = Resolve(g.Str("type"), g.Str("variant"), g.Str("secondary"), Strs(g["blocks"]), Strs(p.O["approvals"]), notes);
            var before = g.Str("hash");
            var hash = Sha1(Json.Write(resolved), 8);
            p.O["resolved"] = resolved;
            g["version"] = Json.AsString(resolved.Obj("versions")["type"]);
            g["spine"] = Json.AsString(resolved.Obj("versions")["spine"]);
            g["hash"] = hash;
            if (p.Def(p.Node) == null && p.Node != "done") Enter(p, "design", p.MaxN);
            SavePlan(p);
            notes.Insert(0, before == hash ? "The plan already uses the newest graphs (" + hash + ")." : "Upgraded the plan's graphs: " + before + " → " + hash + "; the position and the evidence stay.");
            var brief = Brief(p, false, project, notes);
            var r = new ToolResult().Text(brief);
            r.Structured = Reply("resumed", null, p, brief);
            return r;
        }

        static PlanDoc Current(out string project)
        {
            var cfg = Cfg;
            var folder = JobFolderOf(cfg);
            project = ProjectOf(cfg, folder);
            var p = LoadPlan(folder);
            if (p == null) throw new ToolException("No plan for this job yet: job_plan action='start' request=<the user's goal> (after studying and labelling the images).");
            return p;
        }

        static JsonObject Record(PlanDoc p, string action, string node, string note)
        {
            var e = Json.Obj("n", p.MaxN + 1, "at", DateTime.Now.ToString("HH:mm:ss", Inv), "tool", "job_plan", "action", action);
            if (node != null) e["node"] = node;
            if (!string.IsNullOrEmpty(note)) e["note"] = Clip(note, 240);
            p.Ledger.Add(e);
            return e;
        }

        static ToolResult ActionResult(PlanDoc p, string project, string message, Step st)
        {
            var lines = new List<string> { message };
            var line = st == null ? null : PlanLine(p, st, false);   // the brief below says what is next
            if (line != null) lines.Add(line);
            var brief = Brief(p, false, project, lines);
            var r = new ToolResult().Text(brief);
            r.Structured = Reply("resumed", null, p, brief);
            return r;
        }

        /// <summary>job_plan status: the brief of the current step.</summary>
        public static ToolResult Status(JsonObject args)
        {
            string project;
            PlanDoc p;
            lock (Gate)
            {
                try { p = Current(out project); }
                catch (ToolException ex)
                {
                    var r0 = new ToolResult().Text(ex.Message);
                    r0.Structured = Json.Obj("status", "none");
                    return r0;
                }
                var brief = Brief(p, args.Str("detail") == "full", project, null);
                var r = new ToolResult().Text(brief);
                r.Structured = Reply("resumed", null, p, brief);
                return r;
            }
        }

        /// <summary>The approvals the plan still waits for, with their step: "test result (accept)".</summary>
        static List<string> OpenApprovals(PlanDoc p)
        {
            var asked = Strs(p.O["approvals"]);
            var given = p.O.Obj("approved") ?? new JsonObject();
            var list = new List<string>();
            foreach (var id in p.Order.Where(x => p.State(x).Str("state") != "done"))
                foreach (var g in Objs(p.Def(id)["gates"]).Where(x => x.Str("kind") == "user"))
                {
                    var name = g.Str("approval") ?? "";
                    if (asked.Contains(name) && given.Obj(name) == null) list.Add(name.Replace('_', ' ') + " (" + id + ")");
                }
            return list;
        }

        /// <summary>job_plan approve: an approval the user gave in the chat, with their words.</summary>
        public static ToolResult Approve(JsonObject args)
        {
            var words = (args.Str("user_words") ?? "").Trim();
            if (words.Length == 0) throw new ToolException("approve needs user_words: the user's own words, quoted. Only the user approves.");
            string project;
            lock (Gate)
            {
                var p = Current(out project);
                var given = args.Str("node");
                var node = given ?? p.Node;
                var def = p.Def(node);
                if (def == null) throw new ToolException("No step '" + node + "'. Steps: " + string.Join(", ", p.Order.ToArray()) + ".");
                string message;
                if (node == "refine")
                {
                    var loop = p.Loop;
                    if (string.IsNullOrEmpty(given))
                    {
                        // the user's words may approve something else (the test result): the cap rises only when asked by name
                        var open = OpenApprovals(p);
                        throw new ToolException("The plan is at refine (loop " + Json.AsInt(loop["count"], 0) + "/" + Json.AsInt(loop["cap"], 5) + "): there is nothing to approve here." +
                                                (open.Count > 0 ? " Approvals still to come: " + string.Join(", ", open.ToArray()) + "." : "") +
                                                " To raise the refine cap: job_plan approve node='refine' user_words=<their words>.");
                    }
                    var er = Record(p, "approve", node, words);
                    loop["cap"] = Json.AsInt(loop["cap"], 5) + 5;
                    p.State("refine")["state"] = p.Node == "refine" ? "current" : "todo";
                    message = "The user raised the refine cap to " + Json.AsInt(loop["cap"], 0) + ": \"" + Clip(words, 120) + "\".";
                    var str = Advance(p, er, null, project);
                    SavePlan(p);
                    if (str.From != str.To) SessionNote(MoveRow(p, str));
                    return ActionResult(p, project, message, str);
                }
                var gate = Objs(def["gates"]).FirstOrDefault(g => g.Str("kind") == "user");
                if (gate == null) throw new ToolException("Step '" + node + "' needs no approval" + (def.Str("kind") == "judge" ? ": job_plan complete note=... finishes it." : ": it moves on when its checks pass."));
                // the user agrees an approach they have seen: one that is recorded and complete
                var ag = Objs(def["gates"]).FirstOrDefault(g => g.Str("kind") == "approach");
                if (ag != null)
                {
                    var av = GApproach(ag, MakeCtx(p, node, null, project));
                    if (!av.Ok)
                        throw new ToolException("There is no complete approach for the user to agree yet (" + av.Why + "). Research it and record it first: job_plan complete approach=[...]; " +
                                                "then show it to the user, who agrees it in the dashboard or in the chat.");
                }
                var e = Record(p, "approve", node, words);
                var name = gate.Str("approval");
                var approved = p.O.Obj("approved") ?? new JsonObject();
                approved[name] = Json.Obj("via", "chat", "words", Clip(words, 240), "at", Now(), "n", N(e));
                p.O["approved"] = approved;
                message = ag != null ? "Recorded the user's agreement to the approach (rev " + Json.AsInt(p.O.Obj("approach")["rev"], 0) + ", chat): \"" + Clip(words, 120) + "\"."
                                     : "Recorded the user's approval of the " + name.Replace('_', ' ') + " (chat): \"" + Clip(words, 120) + "\".";
                var st = Advance(p, e, null, project);
                SavePlan(p);
                if (st.From != st.To) SessionNote(MoveRow(p, st));
                return ActionResult(p, project, message, st);
            }
        }

        /// <summary>job_plan complete: finishes a judgement step (study, refine) with a note.</summary>
        public static ToolResult CompleteStep(JsonObject args)
        {
            string project;
            lock (Gate)
            {
                var p = Current(out project);
                // the researched approach is recorded on its step, which then waits for the user's agreement
                if (args["approach"] != null) return RecordApproach(p, project, args);
                var node = args.Str("node") ?? p.Node;
                var def = p.Def(node);
                if (def == null) throw new ToolException("No step '" + node + "'.");
                var kind = def.Str("kind");
                if (kind == "auto")
                {
                    var vs = EvalGates(def, MakeCtx(p, node, null, project));
                    return ActionResult(p, project, "'" + node + "' moves on by itself when its checks pass (it cannot be completed by hand): " +
                                              string.Join("; ", vs.Select(v => (v.Ok ? "✓ " : "✗ ") + v.Why).ToArray()) + ". To leave it out: job_plan skip note=<why>.", null);
                }
                if (kind == "user" && node == ApproachNode(p))
                    throw new ToolException("'" + node + "' takes the researched approach: job_plan complete approach=[{problem, candidates:[{tool, evidence}], choice, why}]; then the user agrees it in the dashboard or in the chat (job_plan approve user_words=<their words>).");
                if (kind == "user") throw new ToolException("'" + node + "' needs the user's approval: job_plan approve user_words=<their words>.");
                if (node != p.Node) throw new ToolException("'" + node + "' is not the current step (" + p.Node + ").");
                var note = args.Str("note");
                if (string.IsNullOrWhiteSpace(note)) throw new ToolException("complete needs note: what was decided or done (kept in the plan and the report).");
                var e = Record(p, "complete", node, note);
                var c = MakeCtx(p, node, null, project);
                var gates = EvalGates(def, c);
                Complete(p, node, N(e), gates, c);
                p.State(node)["note"] = Clip(note, 240);
                var open = gates.Where(v => !v.Ok).ToList();
                var st = new Step { From = node };
                if (node == "refine")
                {
                    // Claude changed the design: back to design, only new evidence counts
                    BackTo(p, "design", N(e));
                    st.Path.Add("refine");
                    st.Path.Add("design");
                }
                else Move(p, node, NextOf(p, node, "pass"), N(e), st);
                var st2 = Advance(p, null, null, project);
                st.Path.AddRange(st2.Path.Skip(1));
                st.To = p.Node;
                st.Waiting = st2.Waiting;
                SavePlan(p);
                SessionNote(NextRow(p, StepTitle(p, node) + ": done"));
                return ActionResult(p, project, "Completed '" + node + "'" + (open.Count > 0 ? " with open checks: " + string.Join("; ", open.Select(v => v.Why).ToArray()) : "") + ".", st);
            }
        }

        /// <summary>job_plan skip: leaves a step out (recorded as "skipped: reason"), the current one or a later one; the
        /// plan then moves past it when it gets there.</summary>
        public static ToolResult Skip(JsonObject args)
        {
            var note = args.Str("note");
            if (string.IsNullOrWhiteSpace(note)) throw new ToolException("skip needs note: why the step is left out (shown as 'skipped: reason' in the plan and the report).");
            string project;
            lock (Gate)
            {
                var p = Current(out project);
                var node = args.Str("node") ?? p.Node;
                if (p.Def(node) == null) throw new ToolException("No step '" + node + "'.");
                if (node == "refine") throw new ToolException("refine is the loop back to the design and cannot be skipped: change the design, or job_plan complete note=<what changed>.");
                var e = Record(p, "skip", node, note);
                var s = p.State(node);
                s["state"] = "skipped";
                s["note"] = "skipped: " + Clip(note, 200);
                s["at"] = Now();
                var st = new Step { From = p.Node };
                if (node == p.Node) Move(p, node, NextOf(p, node, "pass"), N(e), st);
                var st2 = Advance(p, null, null, project);
                if (st.Path.Count > 0) st.Path.AddRange(st2.Path.Skip(1)); else st.Path.AddRange(st2.Path);
                st.To = p.Node;
                st.Waiting = st2.Waiting;
                SavePlan(p);
                if (st.From != st.To) SessionNote(NextRow(p, StepTitle(p, node) + ": skipped"));
                return ActionResult(p, project, "Skipped '" + node + "': " + Clip(note, 160) + (node != p.Node && p.Index(node) > p.Index(p.Node) ? " (the plan moves past it when it gets there)" : ""), st);
            }
        }

        /// <summary>job_plan back: returns to an earlier step (default: the one before); it and later steps start again,
        /// with evidence from now on and their approvals asked again.</summary>
        public static ToolResult Back(JsonObject args)
        {
            string project;
            lock (Gate)
            {
                var p = Current(out project);
                var order = p.Order;
                var node = args.Str("node") ?? (p.Node == "done" ? order.Last() : order[Math.Max(0, order.IndexOf(p.Node) - 1)]);
                if (!order.Contains(node)) throw new ToolException("No step '" + node + "'. Steps: " + string.Join(", ", order.ToArray()) + ".");
                var e = Record(p, "back", node, args.Str("note"));
                var from = p.Node;
                BackTo(p, node, N(e));
                var st = new Step { From = from };
                st.Path.Add(from);
                st.Path.Add(node);
                st.To = node;
                SavePlan(p);
                SessionNote(BackRow(p, node));
                return ActionResult(p, project, "Back to '" + node + "': it and every later step start again" +
                                                (p.Index(node) <= p.Index("design") ? "; only evidence from now on counts for the design and later steps" : "; only evidence from now on counts, and their approvals are asked again") + ".", st);
            }
        }

        /// <summary>job_plan block: adds event blocks to the plan; the starter design gets their rows while it is unchanged.</summary>
        public static ToolResult AddBlocks(JsonObject args)
        {
            var add = Strs(args["blocks"]);
            if (add.Count == 0) throw new ToolException("block needs blocks, e.g. [\"counters_reset\"] or [\"P06\"].");
            string project;
            lock (Gate)
            {
                var p = Current(out project);
                var g = p.O.Obj("graph");
                var names = Strs(g["blocks"]);
                foreach (var b in add)
                {
                    var be = BlockEntry(b);
                    if (be == null) throw new ToolException("Unknown block '" + b + "'. Blocks: " + string.Join(", ", BlockEntries.Select(x => x.Str("id") + " " + x.Str("name")).ToArray()) + ".");
                    if (!names.Contains(be.Str("name"))) names.Add(be.Str("name"));
                }
                var notes = new List<string>();
                var resolved = Resolve(g.Str("type"), g.Str("variant"), g.Str("secondary"), names, Strs(p.O["approvals"]), notes);
                // keep the position and the gates' states; the nodes' definitions come from the new resolve
                p.O["resolved"] = resolved;
                g["blocks"] = names.Cast<object>().ToList();
                g["hash"] = Sha1(Json.Write(resolved), 8);
                Record(p, "block", null, string.Join(", ", add.ToArray()));
                string starter = p.O.Str("starter_design");
                if (Objs(resolved["blocks"]).Any(b => b.Bool("fragment") && add.Any(a => string.Equals(a, b.Str("name"), StringComparison.OrdinalIgnoreCase) || string.Equals(a, b.Str("id"), StringComparison.OrdinalIgnoreCase))))
                {
                    starter = WriteStarter(p, notes) ?? starter;
                    if (starter != null) p.O["starter_design"] = starter;
                }
                SavePlan(p);
                var lines = new List<string>();
                foreach (var b in Objs(resolved["blocks"]).Where(x => add.Any(a => string.Equals(a, x.Str("name"), StringComparison.OrdinalIgnoreCase) || string.Equals(a, x.Str("id"), StringComparison.OrdinalIgnoreCase))))
                {
                    int i = 0;
                    foreach (var check in Strs(b["camera_checks"])) MemAuto(project, "camera_check", "block:" + b.Str("name") + ":" + (++i), null, check, Json.Obj("job", p.O.Str("job")));
                    foreach (var fn in Strs(b["online_only"])) MemAuto(project, "camera_check", "online:" + fn, null, OnlineCheckText(fn), Json.Obj("job", p.O.Str("job")));
                    lines.Add(b.Str("id") + " " + b.Str("title") + ": " + (b.Bool("fragment") ? "rows added to " + (starter ?? "the starter design") : "recipe in camera_reference topic='events-registers' section='" + b.Str("id") + "'"));
                }
                FlushMemory();
                lines.AddRange(notes);
                return ActionResult(p, project, "Added: " + string.Join("; ", lines.ToArray()), null);
            }
        }

        // ================================================================= warm-up

        /// <summary>
        /// Runs the plan code once on made-up data in memory (no files, no plan touched), so the first real update in a
        /// session does not pay for compiling it (about 60 ms once per process). Started in the background when the tools
        /// are registered; AfterTool itself never starts a thread.
        /// </summary>
        public static void Warm()
        {
            try
            {
                var resolved = Resolve("orientation", null, null, new List<string>(), new List<string> { "strategy", "test_result" }, new List<string>());
                var p = new PlanDoc { O = Json.Obj("plan_id", "warm-up", "resolved", resolved, "approvals", Json.Arr("strategy"), "node", "evaluate") };
                var images = new List<object>();
                for (int i = 0; i < 4; i++)
                {
                    bool fwd = i % 2 == 0;
                    images.Add(Json.Obj("name", "w" + i + ".png", "label", fwd ? "forward" : "backward", "ms", 20,
                        "values", Json.Obj("Result_Pass", fwd ? 1 : 0, "Result_Code", fwd ? 1 : 2, "Result_Margin", 5 + i, "Result_FwdScore", fwd ? 60 : 5,
                                           "Result_BackScore", fwd ? 5 : 60, "Result_ModelsTrained", 1, "Speed_TotalMs", 20)));
                }
                var ev = Json.Obj("set", "train", "design", "w", "n", 4, "pass", 2, "fail", 2, "errors", 0, "max_ms", 20, "images", images);
                p.Ledger.Add(Json.Obj("n", 1, "tool", "vision_suite_run_images", "set", "train", "design", "w"));
                var def = p.Def("evaluate");
                var c = MakeCtx(p, "evaluate", ev, null);
                var vs = EvalGates(def, c);
                Calibrate(def.Obj("calibrate"), c, p.O);
                var st = new Step { From = "train_run", To = "refine", Judged = vs, Failed = true, Hint = Hint(def, vs) };
                st.Path.Add("train_run");
                st.Path.Add("refine");
                PlanLine(p, st);
                Route(new RouteInput { Request = "warm-up: forward caps, slot width 4.2 mm" }, null);
                // the tool families of the function catalog, read once for the approach check
                FamilyOf("FindLine");
                Json.Parse(Json.Write(p.O, true));
            }
            catch (Exception ex) { Log.Write("Plan warm-up: " + ex.Message); }
        }

        // ================================================================= replay (tests without Vision Suite)

        /// <summary>
        /// Replays a script of plan steps, one JSON object per line, without Vision Suite: {"setup": {project, job_folder,
        /// model, images_json, memory}} prepares folders under a fresh temp folder ({temp} in any string); {"call": tool,
        /// "args": {...}} calls a real tool; {"tool": name, "args": {...}, "evidence": {...}, "text": "...", "error": false}
        /// feeds a synthetic tool result to AfterTool; {"long_task": tool, "args", "evidence", "work_ms", "wait_ms"} runs it as
        /// a long Vision Suite task collected with wait_for_task ("switch_job_folder" picks another job meanwhile); "hold_plan"
        /// on a tool line holds plan.json without read sharing during the update; {"build_gate": job} asks whether a build
        /// of that job may start; {"legacy_plan": true} turns the plan into one made before the approach step. "expect":
        /// {node, state, loop, line, contains, lacks, flag, plan_lines, ledger_added, no_plan, ledger_lacks, memory_has,
        /// memory_lacks, bad_files, file_has, summary_has, summary_lacks, ...} checks the
        /// plan afterwards; "case" names the scenario it proves. Returns the number of failed expectations; prints AfterTool
        /// times.
        /// </summary>
        public static int Replay(string file, McpServer server, Toolbox tb)
        {
            return Replay(file, server, tb, null);
        }

        /// <summary>Replay, with each "case" tag's result (true when all its expectations were met). Its temp folder is
        /// removed afterwards, whatever the result (ISVS_MCP_KEEP_TEMP=1 keeps it), and ones a stopped run left go too.</summary>
        public static int Replay(string file, McpServer server, Toolbox tb, Dictionary<string, bool> cases)
        {
            Housekeeping.PruneTemp();
            var temp = Path.Combine(Path.GetTempPath(), "isvs-plan-replay-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(temp);
            try { return Replay(file, server, tb, cases, temp); }
            finally { Housekeeping.RemoveTemp(temp); }
        }

        static int Replay(string file, McpServer server, Toolbox tb, Dictionary<string, bool> cases, string temp)
        {
            Tb = tb;
            try { Console.OutputEncoding = new UTF8Encoding(false); } catch (Exception) { }
            tb.Cfg.ConfigPath = Path.Combine(temp, "config.json");   // never the user's own config
            int fails = 0, step = 0;
            var times = new List<double>();
            foreach (var raw in File.ReadAllLines(file, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("//")) continue;
                line = line.Replace("{temp}", temp.Replace('\\', '/')).Replace("{today}", DateTime.Now.ToString("yyyy-MM-dd", Inv));
                var o = Json.Parse(line) as JsonObject;
                if (o == null) continue;
                step++;
                if (o.Has("comment")) { Console.WriteLine("# " + o.Str("comment")); continue; }
                var setup = o.Obj("setup");
                if (setup != null)
                {
                    if (setup.Str("project") != null)
                    {
                        var pf = Path.GetFullPath(setup.Str("project"));
                        Directory.CreateDirectory(pf);
                        tb.Cfg.DefaultProject = pf;
                        tb.Cfg.AddRoot(pf);
                        Session.ProjectConfirmed = true;
                    }
                    if (setup.Has("job_folder"))
                    {
                        var jf = setup.Str("job_folder") == null ? null : Path.GetFullPath(setup.Str("job_folder"));
                        if (jf != null) Directory.CreateDirectory(jf);
                        tb.Cfg.JobFolder = jf;
                    }
                    if (setup.Str("model") != null) tb.Cfg.DefaultModel = setup.Str("model");
                    if (setup.Str("project") != null) { tb.Cfg.DefaultJob = null; tb.Cfg.DefaultImages = null; }
                    if (setup.Obj("images_json") != null && tb.Cfg.JobFolder != null)
                        Files.WriteAtomic(Path.Combine(tb.Cfg.JobFolder, "images.json"), Json.Write(setup.Obj("images_json"), true));
                    if (setup.Arr("memory") != null && tb.Cfg.DefaultProject != null)
                        Files.WriteAtomic(Memory.PathFor(tb.Cfg.DefaultProject), Json.Write(Json.Obj("version", 1, "rev", 1, "entries", setup["memory"]), true));
                    if (setup.Str("memory_raw") != null && tb.Cfg.DefaultProject != null)
                        File.WriteAllText(Memory.PathFor(tb.Cfg.DefaultProject), setup.Str("memory_raw"));
                    // a fresh Quick Start that only suggests last time's project
                    if (setup.Has("confirmed")) Session.ProjectConfirmed = setup.Bool("confirmed");
                    if (setup.Has("default_job")) tb.Cfg.DefaultJob = setup.Str("default_job") == null ? null : Path.GetFullPath(setup.Str("default_job"));
                    Console.WriteLine("[" + step + "] setup " + string.Join(", ", setup.Keys.ToArray()));
                    continue;
                }
                if (o.Has("external_write"))
                {
                    // another chat writes the plan: one ledger entry and a new rev, straight to the file
                    var ppath = Path.Combine(tb.Cfg.JobFolder, PlanFileName);
                    var other = Json.Parse(File.ReadAllText(ppath, Encoding.UTF8)) as JsonObject;
                    var led = other.Arr("ledger");
                    led.Add(Json.Obj("n", led.OfType<JsonObject>().Select(N).DefaultIfEmpty(0).Max() + 1, "at", "other chat", "tool", "view_image", "image", o.Str("external_write")));
                    other["rev"] = Json.AsInt(other["rev"], 0) + 1;
                    System.Threading.Thread.Sleep(20);
                    File.WriteAllText(ppath, Json.Write(other, true), new UTF8Encoding(false));
                    Console.WriteLine("[" + step + "] another chat wrote plan.json (rev " + Json.AsInt(other["rev"], 0) + ")");
                    continue;
                }
                if (o.Bool("legacy_plan"))
                {
                    // the plan as graph 1.0.0 froze it, before the approach step: its strategy step only asks for the approval
                    var lp = LoadPlan(JobFolderOf(tb.Cfg));
                    foreach (var n in Objs(lp.Resolved["nodes"]).Where(x => Objs(x["gates"]).Any(g => g.Str("kind") == "approach")))
                    {
                        n["gates"] = Objs(n["gates"]).Where(g => g.Str("kind") != "approach").Cast<object>().ToList();
                        n.Remove("do");
                        n["title"] = "Agree the strategy";
                    }
                    if (lp.Resolved.Obj("versions") != null) lp.Resolved.Obj("versions")["spine"] = "1.0.0";
                    if (lp.O.Obj("graph") != null) { lp.O.Obj("graph")["spine"] = "1.0.0"; lp.O.Obj("graph")["hash"] = Sha1(Json.Write(lp.Resolved), 8); }
                    SavePlan(lp);
                    Console.WriteLine("[" + step + "] the plan is now one made before the approach step (spine 1.0.0)");
                    continue;
                }
                string text;
                var expect = o.Obj("expect");
                var problems = new List<string>();
                int ledgerBefore = 0;
                if (expect != null && expect["ledger_added"] != null)
                {
                    var before = LoadPlan(JobFolderOf(tb.Cfg));
                    ledgerBefore = before == null ? 0 : before.Ledger.Count;
                }
                if (o.Has("long_task"))
                {
                    text = ReplayLongTask(o, server, step, problems);
                    Console.WriteLine("[" + step + "] long task " + o.Str("long_task") + " " + Json.Write(o.Obj("args") ?? new JsonObject()) + ", collected with wait_for_task");
                }
                else if (o.Has("build_gate"))
                {
                    // what import_to_vision_suite asks before a real build (without building anything)
                    text = BuildHold(o.Str("build_gate")) ?? "(build allowed)";
                    Console.WriteLine("[" + step + "] may " + o.Str("build_gate") + " be built?");
                }
                else if (o.Has("call"))
                {
                    var resp = server.Handle(Json.Obj("jsonrpc", "2.0", "id", step, "method", "tools/call", "params", Json.Obj("name", o.Str("call"), "arguments", o.Obj("args") ?? new JsonObject())));
                    var res = resp.Obj("result");
                    text = res == null ? Json.Write(resp) : string.Join("\n", res.Arr("content").OfType<JsonObject>().Select(c => c.Str("text") ?? "").ToArray());
                    if (res != null && res.Bool("isError")) text = "ERROR " + text;
                    // every job_plan brief: at most 2,200 characters
                    var brief = res == null || res.Obj("structuredContent") == null ? null : res.Obj("structuredContent").Str("brief");
                    if (o.Str("call") == "job_plan" && brief != null && brief.Length > BriefLimit)
                    {
                        fails++;
                        Console.WriteLine("    FAIL the brief has " + brief.Length + " characters");
                    }
                    Console.WriteLine("[" + step + "] " + o.Str("call") + " " + Json.Write(o.Obj("args") ?? new JsonObject()));
                }
                else
                {
                    var r = new ToolResult();
                    r.Text(o.Str("text") ?? (o.Str("tool") + " result"));
                    r.Evidence = o.Obj("evidence");
                    if (r.Evidence != null && r.Evidence.Str("facts") == "starter") StarterEvidence(tb, r.Evidence);
                    r.IsError = o.Bool("error");
                    if (o.Bool("hold_plan"))
                    {
                        // plan.json changed by someone else and held for a moment without read sharing (a sync client)
                        var hp = Path.Combine(tb.Cfg.JobFolder, PlanFileName);
                        File.WriteAllText(hp, File.ReadAllText(hp, Encoding.UTF8) + " ", new UTF8Encoding(false));
                        using (new FileStream(hp, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete))
                            AfterTool(o.Str("tool"), o.Obj("args") ?? new JsonObject(), r);
                    }
                    else AfterTool(o.Str("tool"), o.Obj("args") ?? new JsonObject(), r);
                    times.Add(LastAfterToolMs);
                    var last = r.Content.Count > 1 ? (r.Content.Last() as JsonObject).Str("text") : null;
                    text = last ?? "(no Plan line)";
                    Console.WriteLine("[" + step + "] " + o.Str("tool") + " (" + LastAfterToolMs.ToString("0.0", Inv) + " ms: " + LastAfterToolSplit + ")");
                    // every Plan line: at most 400 characters and 4 lines
                    if (last != null && (last.Length > LineLimit || last.Split('\n').Length > 4))
                    {
                        fails++;
                        Console.WriteLine("    FAIL the Plan line has " + last.Length + " characters on " + last.Split('\n').Length + " lines");
                    }
                }
                foreach (var l in text.Split('\n').Take(o.Has("tool") ? 6 : 60)) Console.WriteLine("    " + l);
                if (expect == null)
                {
                    foreach (var pr in problems) Console.WriteLine("    FAIL " + pr);
                    fails += problems.Count;
                    continue;
                }
                var p = LoadPlan(JobFolderOf(tb.Cfg));
                if (expect.Str("node") != null && (p == null || p.Node != expect.Str("node"))) problems.Add("node " + (p == null ? "(no plan)" : p.Node) + ", expected " + expect.Str("node"));
                if (expect.Bool("no_plan") && p != null) problems.Add("the job folder has a plan (" + p.Node + ")");
                if (expect.Str("state") != null && p != null)
                {
                    var which = expect.Str("state_of") ?? p.Node;
                    var s = p.State(which).Str("state");
                    if (s != expect.Str("state")) problems.Add(which + " is " + s + ", expected " + expect.Str("state"));
                }
                if (expect["loop"] != null && p != null && Json.AsInt(p.Loop["count"], 0) != Json.AsInt(expect["loop"])) problems.Add("loop " + Json.AsInt(p.Loop["count"], 0) + ", expected " + Json.AsInt(expect["loop"]));
                if (expect.Str("line") != null && !text.StartsWith(expect.Str("line"), StringComparison.Ordinal)) problems.Add("line does not start with '" + expect.Str("line") + "'");
                foreach (var cnt in Strs(expect["contains"] is string ? Json.Arr(expect["contains"]) : expect["contains"]))
                    if (text.IndexOf(cnt, StringComparison.Ordinal) < 0) problems.Add("text lacks '" + cnt + "'");
                foreach (var cnt in Strs(expect["lacks"] is string ? Json.Arr(expect["lacks"]) : expect["lacks"]))
                    if (text.IndexOf(cnt, StringComparison.Ordinal) >= 0) problems.Add("text has '" + cnt + "'");
                if (expect.Str("flag") != null && (p == null || !Strs(p.O["flags"]).Any(f => f.IndexOf(expect.Str("flag"), StringComparison.Ordinal) >= 0))) problems.Add("no flag '" + expect.Str("flag") + "'");
                if (expect["max_line"] != null && text.Length > Json.AsInt(expect["max_line"])) problems.Add("text has " + text.Length + " characters");
                if (expect["max_first_line"] != null && text.Split('\n')[0].Length > Json.AsInt(expect["max_first_line"])) problems.Add("first line has " + text.Split('\n')[0].Length + " characters");
                if (expect.Str("exists") != null && !File.Exists(Path.Combine(tb.Cfg.DefaultProject ?? "", expect.Str("exists")))) problems.Add("no file " + expect.Str("exists"));
                if (expect.Str("ledger_has") != null && (p == null || Json.Write(p.O["ledger"]).IndexOf(expect.Str("ledger_has"), StringComparison.Ordinal) < 0))
                    problems.Add("the ledger lacks '" + expect.Str("ledger_has") + "'");
                if (expect["ledger_unique"] != null && p != null && p.Ledger.OfType<JsonObject>().Select(N).Distinct().Count() != p.Ledger.Count)
                    problems.Add("ledger numbers repeat");
                if (expect.Str("ledger_lacks") != null && p != null && Json.Write(p.O["ledger"]).IndexOf(expect.Str("ledger_lacks"), StringComparison.Ordinal) >= 0)
                    problems.Add("the ledger has '" + expect.Str("ledger_lacks") + "'");
                var memText = tb.Cfg.DefaultProject != null && File.Exists(Memory.PathFor(tb.Cfg.DefaultProject)) ? File.ReadAllText(Memory.PathFor(tb.Cfg.DefaultProject), Encoding.UTF8) : "";
                foreach (var m in Strs(expect["memory_has"])) if (memText.IndexOf(m, StringComparison.Ordinal) < 0) problems.Add("project memory lacks '" + m + "'");
                foreach (var m in Strs(expect["memory_lacks"])) if (memText.IndexOf(m, StringComparison.Ordinal) >= 0) problems.Add("project memory has '" + m + "'");
                var fileHas = expect.Obj("file_has");
                if (fileHas != null)
                    foreach (var kv in fileHas)
                    {
                        var fp = Path.Combine(tb.Cfg.DefaultProject ?? "", kv.Key);
                        var ft = File.Exists(fp) ? File.ReadAllText(fp, Encoding.UTF8) : null;
                        if (ft == null) problems.Add("no file " + kv.Key);
                        else foreach (var want in Strs(kv.Value is string ? Json.Arr(kv.Value) : kv.Value)) if (ft.IndexOf(want, StringComparison.Ordinal) < 0) problems.Add(kv.Key + " lacks '" + want + "'");
                    }
                if (expect["bad_files"] != null && tb.Cfg.JobFolder != null && Directory.GetFiles(tb.Cfg.JobFolder, PlanFileName + ".*.bad").Length != Json.AsInt(expect["bad_files"]))
                    problems.Add(Directory.GetFiles(tb.Cfg.JobFolder, PlanFileName + ".*.bad").Length + " plan.json .bad file(s), expected " + Json.AsInt(expect["bad_files"]));
                if (expect["ledger_added"] != null && (p == null ? 0 : p.Ledger.Count) - ledgerBefore != Json.AsInt(expect["ledger_added"]))
                    problems.Add("the ledger grew by " + ((p == null ? 0 : p.Ledger.Count) - ledgerBefore) + ", expected " + Json.AsInt(expect["ledger_added"]));
                if (expect["plan_lines"] != null && PlanLines(text) != Json.AsInt(expect["plan_lines"]))
                    problems.Add(PlanLines(text) + " Plan line(s), expected " + Json.AsInt(expect["plan_lines"]));
                // what the dashboard reads (session_status plan): the approach card
                if (expect["summary_has"] != null || expect["summary_lacks"] != null)
                {
                    var sum = Json.Write(Summary());
                    foreach (var s in Strs(expect["summary_has"] is string ? Json.Arr(expect["summary_has"]) : expect["summary_has"]))
                        if (sum.IndexOf(s, StringComparison.Ordinal) < 0) problems.Add("the dashboard summary lacks '" + s + "'");
                    foreach (var s in Strs(expect["summary_lacks"] is string ? Json.Arr(expect["summary_lacks"]) : expect["summary_lacks"]))
                        if (sum.IndexOf(s, StringComparison.Ordinal) >= 0) problems.Add("the dashboard summary has '" + s + "'");
                }
                var planWants = expect.Obj("plan");
                if (planWants != null)
                    foreach (var kv in planWants)
                        if (p == null || Json.Write(p.O[kv.Key]) != Json.Write(kv.Value)) problems.Add("plan " + kv.Key + " is " + (p == null ? "(no plan)" : Json.Write(p.O[kv.Key])) + ", expected " + Json.Write(kv.Value));
                // one step may prove several scenarios: "case" is a tag or a list of tags
                var tags = Strs(expect["case"] is string ? Json.Arr(expect["case"]) : expect["case"]);
                if (cases != null)
                    foreach (var tag in tags)
                    {
                        bool met;
                        cases[tag] = (cases.TryGetValue(tag, out met) ? met : true) && problems.Count == 0;
                    }
                if (problems.Count == 0) Console.WriteLine("    ok" + (tags.Count > 0 ? " (" + string.Join(", ", tags.ToArray()) + ")" : ""));
                else { fails += problems.Count; foreach (var pr in problems) Console.WriteLine("    FAIL " + pr); }
            }
            if (times.Count > 0)
                Console.WriteLine("AfterTool: " + times.Count + " calls, max " + times.Max().ToString("0.0", Inv) + " ms, average " + times.Average().ToString("0.0", Inv) +
                                  " ms; graphs parsed once in " + GraphLoadMs.ToString("0.0", Inv) + " ms");
            Console.WriteLine("replay: " + (fails == 0 ? "all expectations met" : fails + " failed") + (Housekeeping.KeepTemp ? " (kept " + temp + ")" : ""));
            return fails;
        }

        /// <summary>Lines of a result that are Plan lines.</summary>
        static int PlanLines(string text)
        {
            return (text ?? "").Split('\n').Count(l => l.StartsWith("Plan (", StringComparison.Ordinal) || l.StartsWith("Plan:", StringComparison.Ordinal));
        }

        static string CallText(McpServer server, int id, string tool, JsonObject args)
        {
            var resp = server.Handle(Json.Obj("jsonrpc", "2.0", "id", id, "method", "tools/call", "params", Json.Obj("name", tool, "arguments", args)));
            var res = resp.Obj("result");
            if (res == null) return Json.Write(resp);
            var text = string.Join("\n", res.Arr("content").OfType<JsonObject>().Select(c => c.Str("text") ?? "").ToArray());
            return res.Bool("isError") ? "ERROR " + text : text;
        }

        const string ReplayTaskTool = "replay_long_task";
        static JsonObject _replayTask;

        /// <summary>
        /// Replay: a tool result that outlives the tool call, as a long build or run does. The call hands back a task id
        /// (no Plan line, nothing recorded); the task's thread records the result once, and wait_for_task returns it with
        /// its one Plan line. The test-only tool is added to this replay's server, never to the real one.
        /// </summary>
        static string ReplayLongTask(JsonObject o, McpServer server, int step, List<string> problems)
        {
            _replayTask = o;
            if (!server.Tools.Any(t => t.Name == ReplayTaskTool))
                server.Tools.Add(new ToolDef
                {
                    Name = ReplayTaskTool,
                    Title = "Replay a long task",
                    Description = "Plan replay only: a made-up tool result delivered as a long task.",
                    InputSchema = S.Object(S.Props()),
                    Handler = a =>
                    {
                        var spec = _replayTask;
                        return Tasks.Run(spec.Str("long_task"), report =>
                        {
                            report("replaying");
                            System.Threading.Thread.Sleep(Json.AsInt(spec["work_ms"] ?? 600, 600));
                            var r = new ToolResult().Text(spec.Str("text") ?? spec.Str("long_task") + " result");
                            r.Evidence = (JsonObject)Clone(spec.Obj("evidence"));
                            return r;
                        });
                    }
                });
            string first;
            Tasks.WaitAtMost(Json.AsInt(o["wait_ms"] ?? 100, 100));
            try { first = CallText(server, step, ReplayTaskTool, o.Obj("args") ?? new JsonObject()); }
            finally { Tasks.WaitForever(); }
            if (o.Has("switch_job_folder"))
            {
                // the user picks another job while the task runs: its result still belongs to the job it started on
                var jf = o.Str("switch_job_folder") == null ? null : Path.GetFullPath(o.Str("switch_job_folder"));
                if (jf != null) Directory.CreateDirectory(jf);
                Tb.Cfg.JobFolder = jf;
            }
            if (first.IndexOf("Still working", StringComparison.Ordinal) < 0) problems.Add("the call did not hand back a task id (raise work_ms)");
            if (PlanLines(first) > 0) problems.Add("the task id reply has a Plan line");
            return CallText(server, step, "wait_for_task", new JsonObject());
        }

        /// <summary>Replay: "facts": "starter" takes the facts, hash and validation counts of the plan's starter design,
        /// compiled as a dry run would (JobLayout, then the blank-job validator). "drop" removes names from the facts, to
        /// test a design that lacks them; a given "design" keeps its value.</summary>
        static void StarterEvidence(Toolbox tb, JsonObject ev)
        {
            var p = LoadPlan(JobFolderOf(tb.Cfg));
            if (p == null || p.O.Str("starter_design") == null) { ev.Remove("facts"); return; }
            var text = File.ReadAllText(Path.Combine(p.Folder, p.O.Str("starter_design").Replace('/', '\\')), Encoding.UTF8);
            var size = p.O.Arr("starter_size");
            var model = tb.Cfg.DefaultModel;
            // a script dry-runs the same starter many times: compile each one once (a large design takes about a second)
            var key = Sha1(text + "|" + Json.Write(size) + "|" + model, 16);
            JsonObject done;
            lock (StarterCompiled)
                if (!StarterCompiled.TryGetValue(key, out done))
                {
                    var layout = (Json.Parse(text) as JsonObject).Obj("layout");
                    var lay = JobLayout.Expand(layout, Json.AsInt(size[0]), Json.AsInt(size[1]));
                    var res = JobBuilder.BuildBlank(Json.Obj("cells", lay.Cells, "then", lay.Then), tb.IsKnownFunction, null, tb.DocumentedSignature, model);
                    done = Json.Obj("facts", DesignFacts(res.Sheet, layout), "design", DesignHash(res.Sheet.Cells.Where(c => c.Address != "A0")),
                                    "errors", res.Issues.Count(i => i.Severity == "error"), "warnings", res.Issues.Count(i => i.Severity == "warning"),
                                    "shown", res.Issues.Where(x => x.Severity == "error").Take(5).Select(i => (object)i.ToString()).ToList());
                    StarterCompiled[key] = done;
                }
            var facts = (JsonObject)Clone(done["facts"]);
            foreach (var name in Strs(ev["drop"]))
            {
                foreach (var k in new[] { "results", "settings" }) facts[k] = Strs(facts[k]).Where(x => x != name).Cast<object>().ToList();
                facts.Obj("functions").Remove(name);
            }
            ev.Remove("drop");
            ev["facts"] = facts;
            if (ev["design"] == null) ev["design"] = done["design"];
            if (ev["errors"] == null) ev["errors"] = done["errors"];
            if (ev["warnings"] == null) ev["warnings"] = done["warnings"];
            foreach (var s in Strs(done["shown"])) Console.WriteLine("    starter dry run: " + s);
        }

        static readonly Dictionary<string, JsonObject> StarterCompiled = new Dictionary<string, JsonObject>();
    }
}
