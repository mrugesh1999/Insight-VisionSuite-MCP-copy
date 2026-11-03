using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    /// <summary>The application plan (job_plan) and project memory (job_memory) tools.</summary>
    public sealed partial class Toolbox
    {
        /// <summary>Tools hosts should load even when they defer the rest (hosts that do not know the key ignore it).</summary>
        static readonly string[] AlwaysLoad = { "quick_start", "job_plan", "bench_design", "import_to_vision_suite", "vision_suite_run_images" };

        private void RegisterPlanTools(McpServer server)
        {
            Plans.Tb = this;
            // compile the plan code once in the background, so the first Plan: line is as quick as the rest
            System.Threading.ThreadPool.QueueUserWorkItem(state => Plans.Warm());
            server.Tools.Add(new ToolDef
            {
                Name = "job_plan",
                Title = "Application plan",
                ReadOnly = false,
                Description =
                    "Use this after studying and labelling the images, to start or resume the application plan for this job. It routes the user's request, " +
                    "the image labels and the camera to an In-Sight application graph:\n" +
                    "- types: orientation, presence, counting, gauging, surface defects, Edge AI, colour, ID, OCR, LED, label, assembly, robot pick, 3D;\n" +
                    "- add-on blocks for counters, PLC/robot events, timers, reject tracking, logging and outputs.\n\n" +
                    "It returns the steps, the proven Cognex functions, a starter design and the checks the connector verifies from real results. Steps " +
                    "checked by real results advance by themselves: each result ends with a 'Plan:' line. Before the design, research the approach: per " +
                    "sub-problem compare tools of the function catalog from several families (edge, blob, filter, geometry, PatMax, histogram, Edge AI) on " +
                    "the images, then record it (complete approach=[...]); the user agrees it in the dashboard or the chat, and nothing is built before. " +
                    "Use it also to see the current step, record an approval the user gave in chat (quote their words), or complete or skip a judgement " +
                    "step. If the type is unclear, it returns a question for the user.",
                InputSchema = S.Object(S.Props(
                    "action", S.Enum("What to do (default status).", "status", "start", "approve", "complete", "skip", "back", "block"),
                    "request", S.Str("start: the user's goal, the PASS/FAIL rule and the line rate, in their words."),
                    "type", S.Str("start: the graph id when it is clear (orientation, presence, counting, gauging, surface_defects, edge_ai, colour, id_codes, ocr, led, label, assembly, robot_pick, 3d); skips the routing."),
                    "variant", S.Str("start: a variant of the type, e.g. two_views, many_parts (the brief lists them)."),
                    "blocks", S.StrArray("start / block: add-on blocks by name or P id, e.g. [\"counters_reset\", \"P11\"]."),
                    "job_name", S.Str("start: names the new job folder when the job has none yet."),
                    "route_only", S.Bool("start: only score the request against the types; nothing is written."),
                    "restart", S.Bool("start: archive the plan to plan-<rev>.json and start again (the evidence is kept)."),
                    "upgrade", S.Bool("start: adopt newer graph versions built into the connector; the position stays."),
                    "node", S.Str("The step to approve, complete, skip or go back to (default: the current step)."),
                    "note", S.Str("complete / skip: what was done or why the step is left out (kept in the plan and the report)."),
                    "approach", S.Array(S.Object(S.Props(
                            "problem", S.Str("The sub-problem, e.g. 'Find the top edge of the stack'."),
                            "candidates", S.Array(S.Object(S.Props(
                                    "tool", S.Str("A tool of the function catalog, or a chain of them, e.g. 'FindLine', 'Filter + DetectBlobs'."),
                                    "evidence", S.Str("What it measured on the images, with numbers (analyze_image), or why it does not fit.")), "tool", "evidence"),
                                "2 or more candidates from 2 or more families (edge, blob, filter, geometry, PatMax, histogram, Edge AI)."),
                            "choice", S.Str("The candidate you recommend (its tool text)."),
                            "why", S.Str("Why it wins, with numbers.")), "problem", "candidates", "choice", "why"),
                        "complete (the approach step): the researched approach, one entry per sub-problem. The user agrees it in the dashboard (Agree / Tweak / Comment) or in the chat."),
                    "user_words", S.Str("approve: the user's own words, quoted. Required."),
                    "detail", S.Enum("Brief size (default short; full for start).", "short", "full"))),
                Handler = JobPlan
            });
            server.Tools.Add(new ToolDef
            {
                Name = Plans.FeedbackTool,
                Title = "Answer on the approach (panel)",
                ReadOnly = false,
                Meta = AppOnly(),
                Description = "The dashboard's Agree / Tweak / Comment buttons on the researched approach: the user's answer, recorded in the plan; Claude's next call carries it. " +
                              "Not for the model: only the user answers here (in the chat, use job_plan approve with their words).",
                InputSchema = S.Object(S.Props(
                    "answer", S.Enum("The button the user pressed.", "agree", "tweak", "comment"),
                    "text", S.Str("What the user wrote (Tweak: what should change; Comment: their remark or question)."),
                    "rev", S.Int("The revision of the approach the user read (a newer one is never agreed unseen).")), "answer"),
                Handler = a => Plans.DashboardAnswer(a)
            });
            server.Tools.Add(new ToolDef
            {
                Name = "job_memory",
                Title = "Project memory",
                ReadOnly = false,
                Description =
                    "Use this at the start of work on a project (read) and whenever the user states a requirement or preference, you make a decision that sets a " +
                    "value (with why), or a question stays open (remember). Project memory stays in the customer's project folder (Claude-Memory.json). " +
                    "Requirements and preferences need the user's own words (user_words); a new entry with the same key replaces the old one and the result " +
                    "names the change. Attempts, thresholds that passed, test outcomes and camera checks are recorded by the connector itself.",
                InputSchema = S.Object(S.Props(
                    "action", S.Enum("What to do (default read).", "read", "remember", "forget", "answer"),
                    "kind", S.Enum("remember: what it is.", "requirement", "preference", "decision", "question", "camera_check"),
                    "key", S.Str("remember: a short key, e.g. processing_budget_ms, line_rate_ppm, application_type, approvals."),
                    "value", Json.Obj("description", "remember: the value (number, text or list)."),
                    "unit", S.Str("remember: the unit of the value, e.g. ms, ppm, mm."),
                    "text", S.Str("remember: the fact in one sentence (at most 500 characters). answer: the answer."),
                    "why", S.Str("remember: why (decisions; at most 500 characters)."),
                    "param", S.Str("remember: the setting a decision sets, e.g. Setting_MinScore (feeds the report's Why column)."),
                    "user_words", S.Str("remember: the user's own words, quoted (required for requirement and preference)."),
                    "id", S.Str("forget / answer: the entry id, e.g. m-0009."),
                    "query", S.Str("read: only entries containing this text."),
                    "full", S.Bool("read: every entry as JSON instead of the digest."),
                    "scope", S.Enum("project (default) or pc (preferences for every project on this PC).", "project", "pc"))),
                Handler = JobMemory
            });
        }

        /// <summary>Adds "anthropic/alwaysLoad" to the tools every session needs, keeping their panel metadata.</summary>
        private static void MarkAlwaysLoad(McpServer server)
        {
            foreach (var t in server.Tools.Where(x => AlwaysLoad.Contains(x.Name)))
            {
                if (t.Meta == null) t.Meta = new JsonObject();
                t.Meta["anthropic/alwaysLoad"] = true;
            }
        }

        private ToolResult JobPlan(JsonObject args)
        {
            switch (args.Str("action") ?? "status")
            {
                case "start": return Plans.Start(args);
                case "approve": return Plans.Approve(args);
                case "complete": return Plans.CompleteStep(args);
                case "skip": return Plans.Skip(args);
                case "back": return Plans.Back(args);
                case "block": return Plans.AddBlocks(args);
                case "status": return Plans.Status(args);
            }
            throw new ToolException("Unknown action '" + args.Str("action") + "': status, start, approve, complete, skip, back or block.");
        }

        private ToolResult JobMemory(JsonObject args)
        {
            bool pc = args.Str("scope") == "pc";
            string path;
            if (pc) path = Memory.PcPath;
            else
            {
                var project = Cfg.DefaultProject;
                if (string.IsNullOrEmpty(project) || !Directory.Exists(project))
                    throw new ToolException("Choose the project folder first (the Quick Start panel, or workspace_setup action='choose'): project memory lives there.");
                path = Memory.PathFor(project);
            }
            var job = pc ? null : Plans.CurrentJob();
            string notice;
            switch (args.Str("action") ?? "read")
            {
                case "remember":
                    {
                        var e = Memory.Remember(path, args, job, out notice);
                        var r = new ToolResult().Text("Remembered " + e.Str("id") + " (" + e.Str("kind") + "): " + Memory.Describe(e, 160) + (notice != null ? "\nChanged: " + notice : ""));
                        r.Structured = Json.Obj("entry", e, "changed", notice);
                        Session.Note("memory", "Remembered: " + Memory.Describe(e, 80));
                        return r;
                    }
                case "forget":
                    {
                        if (string.IsNullOrEmpty(args.Str("id"))) throw new ToolException("forget needs id (job_memory read full=true lists them).");
                        var e = Memory.Forget(path, args.Str("id"), out notice);
                        var r = new ToolResult().Text(notice);
                        r.Structured = Json.Obj("entry", e);
                        return r;
                    }
                case "answer":
                    {
                        if (string.IsNullOrEmpty(args.Str("id"))) throw new ToolException("answer needs id: the open question or camera check.");
                        var e = Memory.Answer(path, args.Str("id"), args.Str("text"), args.Str("user_words"), out notice);
                        var r = new ToolResult().Text(notice + " " + Memory.Describe(e, 120));
                        r.Structured = Json.Obj("entry", e);
                        return r;
                    }
                case "read":
                    {
                        var doc = Memory.Load(path);
                        var all = Memory.Entries(doc);
                        var q = args.Str("query");
                        var hits = string.IsNullOrEmpty(q) ? all : all.Where(e => Json.Write(e).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                        string text;
                        if (args.Bool("full") || !string.IsNullOrEmpty(q))
                        {
                            var shown = args.Bool("full") ? hits : hits.Where(Memory.IsActive).ToList();
                            var sb = new StringBuilder();
                            sb.AppendLine((pc ? "PC memory" : "Project memory") + ": " + shown.Count + " entr" + (shown.Count == 1 ? "y" : "ies") + (q != null ? " matching '" + q + "'" : "") + ".");
                            foreach (var e in shown) sb.AppendLine(Json.Write(e));
                            text = sb.ToString().TrimEnd();
                        }
                        else text = Memory.Digest(doc) + (all.Count > 0 ? "\n(job_memory read full=true for every entry; " + Path.GetFileName(path) + " in the " + (pc ? "connector's data folder" : "project folder") + ")" : "");
                        var r = new ToolResult().Text(text);
                        r.Structured = Memory.Summary(doc);
                        return r;
                    }
            }
            throw new ToolException("Unknown action '" + args.Str("action") + "': read, remember, forget or answer.");
        }
    }
}
