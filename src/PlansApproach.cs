using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace IsvsMcp
{
    /// <summary>
    /// Application plans (see Plans.cs): the researched approach. Before the design, Claude compares candidate Cognex
    /// tools from several families of the function catalog for each sub-problem of the job, with numbers measured on the
    /// images, and records the result (job_plan complete approach=[...]). The user agrees it in the dashboard (Agree,
    /// Tweak or Comment: the panel tool approach_feedback) or in the chat (job_plan approve with their words). The answer
    /// from the dashboard reaches Claude with its next tool call, and nothing is built before the approach is agreed: the
    /// one plan check the connector enforces (BuildHold). The step is the spine's "strategy" step from graph 1.1.0 on; a
    /// plan made with an older graph has no approach check and goes on as before.
    /// </summary>
    public static partial class Plans
    {
        /// <summary>The dashboard's Agree / Tweak / Comment buttons (a panel tool, never the model's).</summary>
        public const string FeedbackTool = "approach_feedback";
        const int MaxProblems = 8, MaxCandidates = 6;

        // ================================================================= tool families (the function catalog's sections)

        static Dictionary<string, string> _families, _canonical;

        /// <summary>Tool name -> family ("edge", "blob", "filter", "geometry", "PatMax", "histogram", "Edge AI" ...): the
        /// section of the function catalog card the tool is listed under, read once. Getters are left out: every family
        /// has them.</summary>
        static Dictionary<string, string> Families
        {
            get
            {
                lock (GraphGate)
                {
                    if (_families != null) return _families;
                    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var canon = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var card = Reference.FindCard("function-catalog");
                    string fam = null;
                    if (card != null)
                        foreach (var raw in card.Text.Replace("\r\n", "\n").Split('\n'))
                        {
                            if (raw.StartsWith("## ", StringComparison.Ordinal)) { fam = SectionFamily(raw.Substring(3)); continue; }
                            // names the help only mentions (In-Sight Explorer's) are no spreadsheet tools
                            if (fam == null || !raw.StartsWith("- ", StringComparison.Ordinal) || raw.IndexOf("In-Sight Explorer names", StringComparison.Ordinal) >= 0) continue;
                            var head = raw.Substring(2);
                            int dash = head.IndexOf(" - ", StringComparison.Ordinal);
                            if (dash > 0) head = head.Substring(0, dash);
                            head = Regex.Replace(Regex.Replace(head, @"\([^)]*\)", " "), @"\[[^\]]*\]", " ");
                            foreach (var part in head.Split('/', ','))
                            {
                                var name = part.Trim();
                                if (!Regex.IsMatch(name, "^[A-Z][A-Za-z0-9]+$") || name.StartsWith("Get", StringComparison.Ordinal) || map.ContainsKey(name)) continue;
                                map[name] = fam;
                                canon[name] = name;
                            }
                        }
                    _canonical = canon;
                    _families = map;
                    return map;
                }
            }
        }

        static string SectionFamily(string heading)
        {
            var h = heading.Trim().ToLowerInvariant();
            if (h.StartsWith("vision tools - edge ai") || h.StartsWith("advanced ai")) return "Edge AI";
            if (h.StartsWith("vision tools - edge") || h.StartsWith("vision tools - inspectedge")) return "edge";
            if (h.StartsWith("vision tools - blob")) return "blob";
            if (h.StartsWith("vision tools - histogram")) return "histogram";
            if (h.StartsWith("vision tools - image")) return "filter";
            if (h.StartsWith("vision tools - pattern")) return "PatMax";
            if (h.StartsWith("vision tools - bead")) return "bead";
            if (h.StartsWith("vision tools - colour")) return "colour";
            if (h.StartsWith("vision tools - id")) return "ID";
            if (h.StartsWith("vision tools - ocv")) return "OCR";
            if (h.StartsWith("geometry")) return "geometry";
            return null;
        }

        /// <summary>The family of a vision or geometry tool of the function catalog; null for anything else (a getter,
        /// logic, I/O).</summary>
        public static string FamilyOf(string tool)
        {
            string f;
            return tool != null && Families.TryGetValue(tool, out f) ? f : null;
        }

        /// <summary>The catalog tools a candidate names ("Filter + DetectBlobs", "FindLine on the top edge"), in order,
        /// each once, spelled as in the catalog.</summary>
        static List<string> ToolsIn(string text)
        {
            var list = new List<string>();
            var fams = Families;
            foreach (Match m in Regex.Matches(text ?? "", "[A-Za-z][A-Za-z0-9]{2,}"))
            {
                string name;
                if (fams.ContainsKey(m.Value) && _canonical.TryGetValue(m.Value, out name) && !list.Contains(name)) list.Add(name);
            }
            return list;
        }

        static string FamiliesText(IEnumerable<string> tools)
        {
            return string.Join(" + ", tools.Select(FamilyOf).Where(f => f != null).Distinct().ToArray());
        }

        // ================================================================= the step and its record

        /// <summary>The step whose checks include the researched approach (the spine's strategy step); null for a plan made
        /// with an older graph.</summary>
        static string ApproachNode(PlanDoc p)
        {
            return p.Order.FirstOrDefault(id => Objs(p.Def(id)["gates"]).Any(g => g.Str("kind") == "approach"));
        }

        static JsonObject ApproachGate(PlanDoc p, string id)
        {
            return Objs(p.Def(id)["gates"]).FirstOrDefault(g => g.Str("kind") == "approach");
        }

        /// <summary>The approval the step asks for ("strategy").</summary>
        static string ApprovalOf(PlanDoc p, string id)
        {
            var g = Objs(p.Def(id)["gates"]).FirstOrDefault(x => x.Str("kind") == "user");
            return g == null ? null : g.Str("approval");
        }

        /// <summary>
        /// The approach as Claude gives it: [{problem, candidates: [{tool, evidence}], choice, why}], or the same as JSON
        /// text (some clients send a list that way). A malformed record is refused; what it lacks in substance (too few
        /// candidates or families, no numbers) is the approach check's to say, so it is kept and shown.
        /// </summary>
        static List<JsonObject> ParseApproach(object raw)
        {
            var list = raw as List<object>;
            var text = raw as string;
            if (list == null && text != null && text.TrimStart().StartsWith("["))
                try { list = Json.Parse(text) as List<object>; } catch (Exception) { list = null; }
            const string Shape = "approach must be a list: [{\"problem\": \"...\", \"candidates\": [{\"tool\": \"FindLine\", \"evidence\": \"<numbers on the images>\"}, ...], \"choice\": \"FindLine\", \"why\": \"...\"}]";
            if (list == null || list.Count == 0) throw new ToolException(Shape + ".");
            if (list.Count > MaxProblems) throw new ToolException("approach has " + list.Count + " sub-problems: keep it to " + MaxProblems + " (merge the small ones).");
            var problems = new List<JsonObject>();
            int i = 0;
            foreach (var item in list)
            {
                i++;
                var o = item as JsonObject;
                if (o == null) throw new ToolException("approach item " + i + " is not an object. " + Shape + ".");
                var problem = (o.Str("problem") ?? "").Trim();
                if (problem.Length == 0) throw new ToolException("approach item " + i + " has no problem: name the sub-problem it solves.");
                var cands = o["candidates"] as List<object>;
                if (cands == null || cands.Count == 0) throw new ToolException("'" + Clip(problem, 60) + "' has no candidates. " + Shape + ".");
                var choice = (o.Str("choice") ?? "").Trim();
                if (choice.Length == 0) throw new ToolException("'" + Clip(problem, 60) + "' has no choice: the tool you recommend.");
                var cs = new List<object>();
                foreach (var c in cands.Take(MaxCandidates))
                {
                    var co = c as JsonObject;
                    string tool, evidence;
                    if (co != null) { tool = co.Str("tool") ?? co.Str("function") ?? ""; evidence = co.Str("evidence") ?? ""; }
                    else { tool = Json.AsString(c) ?? ""; evidence = ""; }
                    tool = tool.Trim();
                    if (tool.Length == 0) throw new ToolException("'" + Clip(problem, 60) + "' has a candidate without a tool.");
                    cs.Add(Json.Obj("tool", Clip(tool, 80), "tools", ToolsIn(tool).Cast<object>().ToList(), "evidence", Clip(evidence.Trim(), 300)));
                }
                problems.Add(Json.Obj("problem", Clip(problem, 160), "candidates", cs, "choice", Clip(choice, 80), "choice_tools", ToolsIn(choice).Cast<object>().ToList(),
                                      "why", Clip((o.Str("why") ?? "").Trim(), 300)));
            }
            return problems;
        }

        /// <summary>The candidate a sub-problem chose: the same text, or the same catalog tools.</summary>
        static JsonObject ChosenCandidate(JsonObject problem)
        {
            var choice = (problem.Str("choice") ?? "").Trim();
            var tools = Strs(problem["choice_tools"]);
            var cands = Objs(problem["candidates"]);
            return cands.FirstOrDefault(c => string.Equals((c.Str("tool") ?? "").Trim(), choice, StringComparison.OrdinalIgnoreCase)) ??
                   (tools.Count == 0 ? null : cands.FirstOrDefault(c => { var t = Strs(c["tools"]); return t.Count == tools.Count && t.All(tools.Contains); }));
        }

        /// <summary>What the approach still lacks against the check's parameters (empty when it passes).</summary>
        static List<string> ApproachIssues(JsonObject ap, JsonObject gate)
        {
            int minCand = Json.AsInt(gate == null ? null : gate["min_candidates"] ?? 2, 2), minFam = Json.AsInt(gate == null ? null : gate["min_families"] ?? 2, 2);
            var issues = new List<string>();
            var problems = Objs(ap["problems"]);
            if (problems.Count == 0) issues.Add("no sub-problem");
            foreach (var pr in problems)
            {
                var name = "'" + Clip(pr.Str("problem"), 40) + "'";
                var cands = Objs(pr["candidates"]);
                var unknown = cands.Where(c => Strs(c["tools"]).Count == 0).Select(c => "'" + Clip(c.Str("tool"), 30) + "'").ToList();
                if (unknown.Count > 0) issues.Add(name + ": " + string.Join(", ", unknown.ToArray()) + " names no tool of the function catalog (e.g. FindLine, DetectBlobs, Filter)");
                var fams = cands.SelectMany(c => Strs(c["tools"]).Select(FamilyOf)).Where(f => f != null).Distinct().ToList();
                if (cands.Count < minCand) issues.Add(name + ": " + cands.Count + " candidate(s), compare " + minCand + " or more");
                else if (fams.Count < minFam)
                    issues.Add(name + ": candidates from " + fams.Count + " family" + (fams.Count > 0 ? " (" + string.Join(", ", fams.ToArray()) + ")" : "") +
                               ", compare " + minFam + " or more (edge, blob, filter, geometry, PatMax, histogram, Edge AI)");
                var bare = cands.Where(c => string.IsNullOrWhiteSpace(c.Str("evidence"))).Select(c => Clip(c.Str("tool"), 30)).ToList();
                if (bare.Count > 0) issues.Add(name + ": no evidence for " + string.Join(", ", bare.ToArray()));
                var chosen = ChosenCandidate(pr);
                if (chosen == null) issues.Add(name + ": the choice '" + Clip(pr.Str("choice"), 30) + "' is not one of its candidates");
                else if (!Regex.IsMatch((pr.Str("why") ?? "") + " " + (chosen.Str("evidence") ?? ""), @"\d"))
                    issues.Add(name + ": no numbers for " + Clip(pr.Str("choice"), 30) + " (measure it on the images)");
                if (string.IsNullOrWhiteSpace(pr.Str("why"))) issues.Add(name + ": say why " + Clip(pr.Str("choice"), 30) + " wins");
            }
            return issues;
        }

        static Verdict GApproach(JsonObject g, Ctx c)
        {
            var ap = c.P.O.Obj("approach");
            if (ap == null) return Wait(g, "approach: not researched yet");
            var issues = ApproachIssues(ap, g);
            if (issues.Count > 0) return V(g, false, "approach: " + string.Join("; ", issues.Take(3).ToArray()) + (issues.Count > 3 ? " +" + (issues.Count - 3) + " more" : ""));
            var problems = Objs(ap["problems"]);
            var fams = problems.SelectMany(x => Objs(x["candidates"])).SelectMany(x => Strs(x["tools"]).Select(FamilyOf)).Where(f => f != null).Distinct().ToList();
            return V(g, true, "approach: " + problems.Count + " sub-problem(s), candidates from " + fams.Count + " families (" + string.Join(", ", fams.ToArray()) + "), each with evidence");
        }

        /// <summary>"1. Find the ring → FindCircle; 2. Coating complete → Filter + DetectBlobs".</summary>
        static string ApproachText(JsonObject ap, int limit)
        {
            int i = 0;
            return Clip(string.Join("; ", Objs(ap["problems"]).Select(x => (++i) + ". " + Clip(x.Str("problem"), 60) + " → " + x.Str("choice")).ToArray()), limit);
        }

        /// <summary>The tools of the approach the user agreed (each sub-problem's choice), or null when none was agreed:
        /// the design check then asks for them instead of the starter's tools of other families.</summary>
        static List<string> AgreedTools(PlanDoc p)
        {
            var id = ApproachNode(p);
            var ap = p.O.Obj("approach");
            if (id == null || ap == null || p.State(id).Str("state") != "done") return null;
            var tools = Objs(ap["problems"]).SelectMany(x => Strs(x["choice_tools"])).Distinct().ToList();
            return tools.Count == 0 ? null : tools;
        }

        /// <summary>The design check's tools with an agreed approach: the starter's tools of the families the approach
        /// still uses (or of no family), and every agreed tool.</summary>
        static JsonObject WithAgreedTools(JsonObject functions, List<string> agreed)
        {
            var fams = new HashSet<string>(agreed.Select(FamilyOf).Where(f => f != null));
            var o = new JsonObject();
            if (functions != null)
                foreach (var kv in functions)
                {
                    var f = FamilyOf(kv.Key);
                    if (f == null || fams.Contains(f)) o[kv.Key] = kv.Value;
                }
            foreach (var t in agreed) if (!o.Keys.Any(k => string.Equals(k, t, StringComparison.OrdinalIgnoreCase))) o[t] = 1;
            return o;
        }

        // ================================================================= job_plan complete approach=[...]

        /// <summary>Records the researched approach on its step (a new revision each time): an approval given before it
        /// is set aside, because the user agrees the approach they have seen. The plan moves on only when the approach
        /// passes its check and the user agreed it (or the approval is not asked for).</summary>
        static ToolResult RecordApproach(PlanDoc p, string project, JsonObject args)
        {
            var id = ApproachNode(p);
            if (id == null)
                throw new ToolException("This plan was made before the approach step (graph " + (p.O.Obj("graph") == null ? "?" : p.O.Obj("graph").Str("spine")) + "): explain the approach in the chat and " +
                                        "job_plan approve user_words=<their words>, or job_plan start upgrade=true to adopt the approach step.");
            var given = args.Str("node");
            if (!string.IsNullOrEmpty(given) && given != id) throw new ToolException("The approach belongs to the step '" + id + "', not '" + given + "'.");
            if (p.Node == "done" || p.Index(p.Node) > p.Index(id))
                throw new ToolException("The approach was agreed and the plan is at '" + StepTitle(p, p.Node) + "'. To change it: job_plan back node=" + id +
                                        ", then record the new approach for the user to agree.");
            var problems = ParseApproach(args["approach"]);
            var old = p.O.Obj("approach");
            int rev = (old == null ? 0 : Json.AsInt(old["rev"], 0)) + 1;
            var ap = Json.Obj("rev", rev, "n", 0, "at", Now(), "problems", problems.Cast<object>().ToList());
            var e = Record(p, "approach", id, "rev " + rev + ": " + ApproachText(ap, 200));
            ap["n"] = N(e);
            if (!string.IsNullOrWhiteSpace(args.Str("note"))) ap["note"] = Clip(args.Str("note").Trim(), 300);
            p.O["approach"] = ap;
            var lines = new List<string>();
            var name = ApprovalOf(p, id);
            var approved = p.O.Obj("approved");
            var earlier = name == null || approved == null ? null : approved.Obj(name);
            if (earlier != null && Json.AsInt(earlier["n"], 0) < N(e))
            {
                approved.Remove(name);
                lines.Add("The earlier approval (" + (earlier.Str("via") ?? "chat") + ") came before this approach, so it is set aside: the user agrees the approach they have seen.");
            }
            var gate = ApproachGate(p, id);
            var v = GApproach(gate, MakeCtx(p, id, null, project));
            var st = Advance(p, e, null, project);
            SavePlan(p);
            bool moved = st.From != st.To;
            if (moved) SessionNote(MoveRow(p, st));
            var choices = problems.SelectMany(x => Strs(x["choice_tools"])).ToList();
            if (v.Ok && choices.Count > 0 && choices.All(t => FamilyOf(t) == "PatMax" || FamilyOf(t) == "histogram"))
                lines.Add("Every choice is PatMax or histogram: the why should say what the edge, blob and filter candidates measured and why they lose.");
            string next;
            if (!v.Ok) next = "Fix it and record it again (job_plan complete approach=[...]).";
            else if (moved) next = "The approval is not asked for in this project, so the plan moved on to " + StepTitle(p, p.Node) + ".";
            else if (p.Node != id) next = "It waits for the user once the plan reaches '" + StepTitle(p, id) + "'.";
            else next = "Show it to the user in a few lines and wait: they agree it in the dashboard (Agree / Tweak / Comment) or in the chat (job_plan approve user_words=<their words>). Nothing is built before.";
            Session.Note("plan", v.Ok ? (moved ? "Approach recorded: " + problems.Count + " sub-problem(s)" : "Approach ready for you: " + problems.Count + " sub-problem(s), agree it above")
                                      : "Approach recorded, not complete yet");
            var message = "Recorded the approach (rev " + rev + "): " + ApproachText(ap, 400) + ". " + (v.Ok ? "✓ " : "✗ ") + v.Why + ". " +
                          (lines.Count > 0 ? string.Join(" ", lines.ToArray()) + " " : "") + next;
            return ActionResult(p, project, message, moved ? st : null);
        }

        // ================================================================= the dashboard's answer

        // answers from the dashboard that Claude has not seen yet (with its next tool call, once)
        static readonly List<string> PendingAnswers = new List<string>();

        // calls that are the panels' own, never Claude's: an answer waits for Claude's next call instead
        static readonly HashSet<string> NoAnswerTools = new HashSet<string>
        {
            FeedbackTool, "workspace_setup", "quick_start", "session_status", "stop_task", "image_preview", "browse_folders", "open_path"
        };

        /// <summary>
        /// The dashboard's Agree / Tweak / Comment on the approach the plan waits at. Agree records the approval with the
        /// user's words ("Agreed in the dashboard") and moves the plan on; Tweak and Comment record the user's text and the
        /// plan stays at the approach. Claude gets the answer with its next tool call. <paramref name="args"/>: answer
        /// (agree, tweak, comment), text, rev (the approach the user read: a newer one is never agreed unseen).
        /// </summary>
        public static ToolResult DashboardAnswer(JsonObject args)
        {
            var answer = (args.Str("answer") ?? "").Trim().ToLowerInvariant();
            if (answer != "agree" && answer != "tweak" && answer != "comment") throw new ToolException("answer must be agree, tweak or comment.");
            var text = Regex.Replace((args.Str("text") ?? "").Trim(), @"\s+", " ");
            if (answer != "agree" && text.Length == 0) throw new ToolException(answer == "tweak" ? "Say what should change first." : "Write the comment first.");
            text = Clip(text, 600);
            var cfg = Cfg;
            if (cfg == null) throw new ToolException("The plan tools are not ready.");
            if (!Session.ProjectConfirmed) throw new ToolException("No project is chosen in this session yet.");
            var folder = JobFolderOf(cfg);
            var project = ProjectOf(cfg, folder);
            string reply, row;
            bool moved = false;
            lock (Gate)
            {
                MemQueue.Clear();
                var p = LoadPlan(folder);
                if (p == null) throw new ToolException("This job has no plan, so there is no approach to answer.");
                var id = ApproachNode(p);
                var ap = p.O.Obj("approach");
                if (id == null || ap == null) throw new ToolException("Claude has not recorded an approach for this job yet.");
                if (p.Node != id) throw new ToolException(p.Node == "done" || p.Index(p.Node) > p.Index(id) ? "The approach was already agreed." : "The plan has not reached the approach yet.");
                int rev = Json.AsInt(ap["rev"], 0);
                if (args["rev"] != null && Json.AsInt(args["rev"], rev) != rev)
                    throw new ToolException("Claude changed the approach since you opened it: read the new one, then answer again.");
                var at = DateTime.Now.ToString("HH:mm:ss", Inv);
                var job = p.O.Str("job") ?? "this job";
                string notice;
                if (answer == "agree")
                {
                    var words = "Agreed in the dashboard" + (text.Length > 0 ? ": " + text : "");
                    var e = Record(p, "approve", id, words);
                    e["via"] = "dashboard";
                    var name = ApprovalOf(p, id) ?? "strategy";
                    var approved = p.O.Obj("approved") ?? new JsonObject();
                    approved[name] = Json.Obj("via", "dashboard", "words", Clip(words, 240), "at", Now(), "n", N(e));
                    p.O["approved"] = approved;
                    ap.Remove("changes");
                    var st = Advance(p, e, null, project);
                    SavePlan(p);
                    moved = st.From != st.To;
                    if (moved) SessionNote(NextRow(p, StepTitle(p, id) + ": agreed in the dashboard"));
                    var tools = Objs(ap["problems"]).Select(x => x.Str("choice")).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToArray();
                    notice = "DASHBOARD - the user agreed the approach of " + job + " at " + at + (text.Length > 0 ? ": \"" + text + "\"" : "") + ". " +
                             (moved ? "The plan moved on to " + StepTitle(p, p.Node) + ": design what was agreed (" + string.Join(", ", tools) + ")."
                                    : "The plan still waits at " + StepTitle(p, p.Node) + ": " + Clip(NextText(p), 160));
                    reply = moved ? "Agreed. Claude goes on with the design." : "Agreed. The plan still waits: " + Clip(NextText(p), 160);
                    row = "You agreed the approach";
                }
                else
                {
                    var e = Record(p, answer, id, text);
                    e["via"] = "dashboard";
                    var fb = p.O.Arr("approach_feedback") ?? new List<object>();
                    fb.Add(Json.Obj("kind", answer, "text", text, "at", Now(), "n", N(e), "rev", rev));
                    while (fb.Count > 12) fb.RemoveAt(0);
                    p.O["approach_feedback"] = fb;
                    if (answer == "tweak") ap["changes"] = text;
                    SavePlan(p);
                    if (answer == "tweak")
                    {
                        notice = "DASHBOARD - the user asked for a change to the approach of " + job + " at " + at + ": \"" + text + "\". Revise it, measure what changes on the images " +
                                 "and record it again (job_plan complete approach=[...]); nothing is built until the user agrees it.";
                        reply = "Sent. Claude revises the approach and shows it here again.";
                        row = "You asked for a change: " + Clip(text, 120);
                    }
                    else
                    {
                        notice = "DASHBOARD - the user commented on the approach of " + job + " at " + at + ": \"" + text + "\". Answer them in the chat; the approach still " +
                                 "waits for their Agree (or record a revised one: job_plan complete approach=[...]).";
                        reply = "Sent. The approach still waits for your Agree.";
                        row = "Your comment: " + Clip(text, 120);
                    }
                }
                PendingAnswers.Add(notice);
                while (PendingAnswers.Count > 6) PendingAnswers.RemoveAt(0);
            }
            // the note of this call's own row in the dashboard's feed
            Session.Note("plan", row);
            var r = new ToolResult().Text(reply);
            r.Structured = Json.Obj("answer", answer, "moved", moved);
            return r;
        }

        /// <summary>Puts the user's dashboard answers since Claude's last call into this result (once), before its Plan
        /// line. A panel's own call never takes them.</summary>
        static void DeliverAnswers(string tool, ToolResult r)
        {
            if (r == null || tool == null || NoAnswerTools.Contains(tool)) return;
            List<string> take;
            lock (Gate)
            {
                if (PendingAnswers.Count == 0) return;
                take = PendingAnswers.ToList();
                PendingAnswers.Clear();
            }
            r.Text(string.Join("\n", take.ToArray()));
        }

        // ================================================================= the build waits for the agreed approach

        /// <summary>
        /// Why a build of <paramref name="job"/> must wait, or null: the plan of this job folder has an approach step it
        /// has not passed (not agreed, not skipped). Dry runs and previews never wait; a plan made with an older graph,
        /// another station's job and a job without a plan are never held.
        /// </summary>
        public static string BuildHold(string job)
        {
            var cfg = Cfg;
            if (cfg == null || !Session.ProjectConfirmed) return null;
            var folder = JobFolderOf(cfg);
            if (folder == null) return null;
            lock (Gate)
            {
                var p = LoadPlan(folder);
                if (p == null || p.Node == "done") return null;
                var id = ApproachNode(p);
                if (id == null) return null;
                var state = p.State(id).Str("state");
                if (state == "done" || state == "skipped" || p.Index(p.Node) > p.Index(id)) return null;
                var mine = p.O.Str("job");
                if (!string.IsNullOrEmpty(job) && !string.IsNullOrEmpty(mine) && !string.Equals(job, mine, StringComparison.OrdinalIgnoreCase) &&
                    p.Ledger.OfType<JsonObject>().Any(x => IsImport(x) && string.Equals(x.Str("job") ?? mine, mine, StringComparison.OrdinalIgnoreCase)))
                    return null;   // another station's job: this plan only records it
                var ap = p.O.Obj("approach");
                string how;
                if (ap == null) how = "Research it first (job_plan status says how) and record it: job_plan complete approach=[...].";
                else if (!GApproach(ApproachGate(p, id), MakeCtx(p, id, null, null)).Ok) how = "Finish it (job_plan status shows what it lacks) and record it again.";
                else how = "The user agrees it in the dashboard (Agree / Tweak / Comment) or in the chat (job_plan approve user_words=<their words>).";
                return "Not built: the user has not agreed the approach yet" + (p.Node == id ? "" : " (the plan is at '" + StepTitle(p, p.Node) + "')") + ". " + how +
                       " A dry run (dry_run=true) and preview_sheet are fine meanwhile. Build without it only when the user says so: job_plan skip node=" + id + " note=<their words>.";
            }
        }

        // ================================================================= what the brief, the Plan line and the dashboard show

        /// <summary>The approach step's Next: research, fix, revise after a Tweak, or wait for the user.</summary>
        static string ApproachNext(PlanDoc p, string id)
        {
            var ap = p.O.Obj("approach");
            if (ap == null) return "research the approach: per sub-problem 2+ catalog tools from 2+ families, measured with analyze_image; then job_plan complete approach=[...].";
            if (ap.Str("changes") != null) return "the user asked for a change: \"" + Clip(ap.Str("changes"), 60) + "\": revise it, then job_plan complete approach=[...] again.";
            if (!GApproach(ApproachGate(p, id), MakeCtx(p, id, null, null)).Ok) return "fix the approach (see the check), then job_plan complete approach=[...] again.";
            return "wait for the user to agree the approach: Agree in the dashboard, or their words in the chat (job_plan approve user_words=...). No build before.";
        }

        /// <summary>The brief's lines about the approach: the one recorded and the user's answers while the plan is at it,
        /// the agreed one from the design to the evaluation.</summary>
        static List<string> ApproachBrief(PlanDoc p, string node)
        {
            var lines = new List<string>();
            var id = ApproachNode(p);
            var ap = p.O.Obj("approach");
            if (id == null || ap == null) return lines;
            if (node == id)
            {
                lines.Add("Approach (rev " + Json.AsInt(ap["rev"], 0) + "): " + ApproachText(ap, 320) + ".");
                int rev = Json.AsInt(ap["rev"], 0);
                foreach (var f in Objs(p.O["approach_feedback"]).Where(x => Json.AsInt(x["rev"], 0) >= rev).Reverse().Take(2).Reverse())
                    lines.Add("The user (dashboard, " + TimeOf(f.Str("at")) + ") " + (f.Str("kind") == "tweak" ? "asked for a change" : "commented") + ": \"" + Clip(f.Str("text"), 200) + "\"");
            }
            else if (p.State(id).Str("state") == "done" && p.Index(node) > p.Index(id) && p.Index(node) <= p.Index("refine"))
                lines.Add("Agreed approach: " + ApproachText(ap, 300) + ". Design with these tools.");
            return lines;
        }

        static string TimeOf(string at)
        {
            DateTime t;
            return at != null && DateTime.TryParse(at, Inv, DateTimeStyles.None, out t) ? t.ToString("HH:mm", Inv) : at ?? "";
        }

        /// <summary>The dashboard's approach card while the plan waits at the approach: the sub-problems, the candidates with
        /// their family and evidence (the chosen one first), the check and the user's answers to this revision.</summary>
        static JsonObject ApproachCard(PlanDoc p)
        {
            var id = ApproachNode(p);
            var ap = p.O.Obj("approach");
            if (id == null || ap == null || p.Node != id) return null;
            var v = GApproach(ApproachGate(p, id), MakeCtx(p, id, null, null));
            var name = ApprovalOf(p, id);
            int rev = Json.AsInt(ap["rev"], 0);
            var problems = Objs(ap["problems"]).Select(x =>
            {
                var chosen = ChosenCandidate(x);
                var cands = Objs(x["candidates"]).OrderBy(c => ReferenceEquals(c, chosen) ? 0 : 1)
                    .Select(c => (object)Json.Obj("tool", c.Str("tool"), "family", FamiliesText(Strs(c["tools"])), "evidence", c.Str("evidence"), "chosen", ReferenceEquals(c, chosen))).ToList();
                return (object)Json.Obj("problem", x.Str("problem"), "choice", x.Str("choice"), "why", x.Str("why"), "candidates", cands);
            }).ToList();
            var feedback = Objs(p.O["approach_feedback"]).Where(x => Json.AsInt(x["rev"], 0) >= rev)
                .Select(x => (object)Json.Obj("kind", x.Str("kind"), "text", x.Str("text"), "at", TimeOf(x.Str("at")))).ToList();
            return Json.Obj("rev", rev, "at", TimeOf(ap.Str("at")), "node", id, "title", StepTitle(p, id), "ready", v.Ok, "check", v.Why,
                            "asked", name != null && Strs(p.O["approvals"]).Contains(name), "note", ap.Str("note"), "changes", ap.Str("changes"),
                            "problems", problems, "feedback", feedback);
        }
    }
}
