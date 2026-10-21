using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace IsvsMcp
{
    /// <summary>
    /// --selftest plans: the application graphs and the plan engine, checked without In-Sight (CI runs it after the
    /// knowledge self-test). Schema and references, functions against the catalogue, every starter fragment compiled at
    /// two image sizes, the router's golden cases, the plan replays, project memory, a privacy scan of the embedded
    /// content, version discipline and the length of the server instructions. The test data is tests/plans in the repo,
    /// or the copy built into the exe when it runs anywhere else.
    /// </summary>
    public static partial class Plans
    {
        sealed class Checker
        {
            public int Count;
            public readonly List<string> Fails = new List<string>();

            public void Check(bool ok, string what)
            {
                Count++;
                Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
                if (!ok) Fails.Add(what);
            }

            public void Note(string what) { Console.WriteLine("note  " + what); }
        }

        static string Listed(IEnumerable<string> items)
        {
            var l = items.Where(x => !string.IsNullOrEmpty(x)).ToList();
            return l.Count == 0 ? "" : " - " + string.Join(", ", l.Take(8).ToArray()) + (l.Count > 8 ? " +" + (l.Count - 8) + " more" : "");
        }

        /// <summary>The scenarios the replays must prove (design section 11.5); each is a "case" tag on a replay expectation.</summary>
        static readonly string[][] ReplayCases =
        {
            new[] { "happy_path", "the happy path, study to document" },
            new[] { "calibration_not_counted", "the calibration run is not counted as a refine" },
            new[] { "label_mismatch_refine", "a label mismatch goes to refine" },
            new[] { "loop_cap_needs_user", "the loop cap goes to the user (needs_user)" },
            new[] { "test_failure_to_accept", "a failed test goes to accept, never to refine" },
            new[] { "test_rerun_flagged", "a test re-run is flagged" },
            new[] { "build_without_dry_run", "a build without a dry run of its design leaves design not done" },
            new[] { "none_negative_margin_passes", "an image labelled none with a negative margin passes" },
            new[] { "long_task_observed_once", "a long task's result is recorded once, with one Plan line" },
            // what the 1.2 reviews found and the fixes keep
            new[] { "test_exposure_flagged", "any run that shows the test images (all, named files, before the plan) is flagged; the test run after it is a re-run" },
            new[] { "new_baseline", "test images moved into training start a new baseline: the next test run is not a re-run" },
            new[] { "unknown_label_fails", "a label the check does not know counts as FAIL and is named, never skipped" },
            new[] { "label_words_fit", "label words the router rewards (present/missing, ok/flipped) pass the measure step" },
            new[] { "skip_future_holds", "a later step left out with job_plan skip stays left out" },
            new[] { "back_asks_again", "going back to a step asks its approval again" },
            new[] { "done_new_design", "a new design after the report reopens the design step" },
            new[] { "other_job_recorded", "a dry run of another job is recorded and never moves the plan; the built design counts again" },
            new[] { "unsaved_edit_holds", "an unsaved edit (a training switch) and a save without pasting never move the plan" },
            new[] { "refine_rejudge", "at refine, a training run is judged again only when the labels or the budget changed" },
            new[] { "variant_checks", "each orientation and presence variant has checks it can pass" },
            new[] { "unconfirmed_project_untouched", "a project not chosen in this session gets no evidence and no memory" },
            new[] { "jobs_keep_their_decisions", "a second job in the project keeps its own folder, plan and decisions" },
            new[] { "loop_cap_line", "the Plan line at the loop cap still names the failing checks" },
            new[] { "long_task_keeps_its_job", "a long task's result goes to the job it started on, even when the user picks another job meanwhile" },
            new[] { "frames_cover_train", "a run of filmstrip frames (or files) that holds every training image counts as the training run; part of the set does not" },
            new[] { "licence_lost_not_recorded", "a run the emulator's lost tool licence stopped is never recorded, so the next test run is the first, not a re-run" },
            // the researched approach (1.2.8)
            new[] { "approach_research_checked", "the approach compares catalog tools from several families with numbers; a thin one is named and waits" },
            new[] { "approach_build_waits", "no build before the user agreed the approach; a dry run is fine, and the build goes ahead once it is agreed" },
            new[] { "approach_dashboard_answer", "Agree, Tweak and Comment from the dashboard reach Claude once, with its next call; the plan stays until Agree" },
            new[] { "approach_decides_design", "the agreed tools replace the starter's tools of other families in the design check" },
            new[] { "approach_legacy_plan", "a plan made before the approach step goes on as before, and upgrade adopts the step" }
        };

        const string TestDataPrefix = "IsvsMcp.plantests.";

        public static int SelfTest(string folder, McpServer server, Toolbox tb)
        {
            Tb = tb;
            try { Console.OutputEncoding = new UTF8Encoding(false); } catch (Exception) { }
            var c = new Checker();
            var total = Stopwatch.StartNew();
            // temp folders a stopped run left (each check removes its own)
            Housekeeping.PruneTemp();
            string extracted;
            var dir = TestFolder(folder, out extracted);
            Console.WriteLine("Test data: " + (extracted != null ? "the copy built into the exe" : dir));
            try
            {
                SchemaChecks(c);
                var used = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                var arity = new List<string>();
                FragmentChecks(c, tb, used, arity);
                FunctionChecks(c, tb, used, arity);
                RoutingChecks(c, dir);
                ReplayChecks(c, dir, server, tb);
                MemoryChecks(c, dir);
                PrivacyChecks(c, dir);
                VersionChecks(c, dir);
                var len = Guides.ServerInstructions.Length;
                c.Check(len <= Guides.InstructionsLimit, "server instructions: " + len.ToString("N0", Inv) + " characters (limit " + Guides.InstructionsLimit.ToString("N0", Inv) + ")");
            }
            finally
            {
                if (extracted != null) try { Directory.Delete(extracted, true); } catch (Exception) { }
            }
            Console.WriteLine("plans selftest: " + (c.Count - c.Fails.Count) + " ok, " + c.Fails.Count + " failed (" + total.Elapsed.TotalSeconds.ToString("0.0", Inv) + " s)");
            return c.Fails.Count == 0 ? 0 : 1;
        }

        /// <summary>The given folder; tests\plans of the repo (current folder, or beside bin\); else the copy built into the
        /// exe, written to a temp folder that the caller deletes.</summary>
        static string TestFolder(string given, out string extracted)
        {
            extracted = null;
            if (!string.IsNullOrEmpty(given))
            {
                if (!File.Exists(Path.Combine(given, "routing.json"))) throw new ToolException("No routing.json in " + given + ": give the tests\\plans folder of the repo.");
                return Path.GetFullPath(given);
            }
            var asm = Assembly.GetExecutingAssembly();
            foreach (var d in new[] { Path.Combine(Environment.CurrentDirectory, "tests", "plans"), Path.Combine(Path.GetDirectoryName(asm.Location), "..", "tests", "plans") })
                if (File.Exists(Path.Combine(d, "routing.json"))) return Path.GetFullPath(d);
            var temp = Path.Combine(Path.GetTempPath(), "isvs-plan-tests-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            foreach (var n in asm.GetManifestResourceNames().Where(x => x.StartsWith(TestDataPrefix, StringComparison.Ordinal)))
            {
                var rel = n.Substring(TestDataPrefix.Length);
                if (rel.StartsWith("replay.", StringComparison.Ordinal)) rel = Path.Combine("replay", rel.Substring("replay.".Length));
                var path = Path.Combine(temp, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var s = asm.GetManifestResourceStream(n))
                using (var f = File.Create(path)) s.CopyTo(f);
            }
            if (!File.Exists(Path.Combine(temp, "routing.json"))) throw new ToolException("No plan test data: run it in the repo, or give the tests\\plans folder.");
            extracted = temp;
            return temp;
        }

        static bool HelpInstalled(Toolbox tb)
        {
            try { return tb.Install.HelpTopicsDir != null && Directory.Exists(tb.Install.HelpTopicsDir) && tb.Help.FunctionNames.Count > 0; }
            catch (Exception) { return false; }
        }

        // ================================================================= 1. schema and references

        static void SchemaChecks(Checker c)
        {
            var g = G;
            c.Check(g.Problems.Count == 0 && g.Spine != null && g.Index != null,
                g.Hashes.Count + " graph files parse: spine, route index, " + g.Types.Count + " overlay(s), " + g.Blocks.Count + " block(s), in " +
                g.LoadMs.ToString("0.0", Inv) + " ms" + Listed(g.Problems));
            if (g.Spine == null || g.Index == null) return;

            // the spine: ids, kinds, edges, the loop
            var nodes = Objs(g.Spine["nodes"]);
            var ids = nodes.Select(n => n.Str("id")).ToList();
            var dup = ids.GroupBy(x => x).Where(x => x.Count() > 1).Select(x => x.Key);
            var badKind = nodes.Where(n => !new[] { "auto", "user", "judge" }.Contains(n.Str("kind"))).Select(n => n.Str("id") + " kind " + n.Str("kind"));
            c.Check(ids.Count > 0 && !dup.Any() && !badKind.Any(), "spine: " + ids.Count + " steps, ids unique, kinds auto/user/judge" + Listed(dup.Concat(badKind)));
            var edges = (g.Spine.Arr("edges") ?? new List<object>()).OfType<List<object>>().Select(e => e.Select(Json.AsString).ToList()).ToList();
            var edgeProblems = edges.Where(e => e.Count < 2 || !ids.Contains(e[0]) || !ids.Contains(e[1])).Select(e => string.Join(" -> ", e.ToArray())).ToList();
            edgeProblems.AddRange(ids.Skip(1).Where(id => !edges.Any(e => e.Count >= 2 && e[1] == id)).Select(id => id + " is never reached"));
            edgeProblems.AddRange(ids.Take(ids.Count - 1).Where(id => !edges.Any(e => e.Count >= 2 && e[0] == id)).Select(id => id + " has no way on"));
            c.Check(edges.Count > 0 && edgeProblems.Count == 0, "spine: " + edges.Count + " edges resolve; every step is reached and left" + Listed(edgeProblems));

            // every node patch: spine nodes, overlays, their variants, blocks
            var patches = new List<KeyValuePair<string, JsonObject>>();
            foreach (var n in nodes) patches.Add(new KeyValuePair<string, JsonObject>("spine/" + n.Str("id"), n));
            var unknownNodes = new List<string>();
            Action<string, JsonObject> addPatches = (where, map) =>
            {
                if (map == null) return;
                foreach (var kv in map)
                {
                    if (!ids.Contains(kv.Key)) unknownNodes.Add(where + "/" + kv.Key);
                    var node = kv.Value as JsonObject;
                    if (node != null) patches.Add(new KeyValuePair<string, JsonObject>(where + "/" + kv.Key, node));
                }
            };
            foreach (var ov in g.Types.Values)
            {
                addPatches(ov.Str("id"), ov.Obj("nodes"));
                foreach (var v in Objs(ov["variants"])) addPatches(ov.Str("id") + "." + v.Str("id"), v.Obj("nodes"));
            }
            foreach (var b in g.Blocks.Values) addPatches("block " + b.Str("id"), b.Obj("nodes"));
            c.Check(unknownNodes.Count == 0, "overlays, variants and blocks change only spine steps" + Listed(unknownNodes));
            var gates = patches.SelectMany(p => Objs(p.Value["gates"]).Select(x => new KeyValuePair<string, string>(p.Key, x.Str("kind") ?? "(no kind)"))).ToList();
            var unregistered = gates.Where(x => !Registry.ContainsKey(x.Value)).Select(x => x.Key + " " + x.Value);
            c.Check(gates.Count > 0 && !unregistered.Any(), gates.Count + " gates in " + gates.Select(x => x.Value).Distinct().Count() + " kinds, every kind registered" + Listed(unregistered));
            var loops = patches.Where(p => p.Value.Obj("loop") != null).ToList();
            var badLoops = loops.Where(p => Json.AsInt(p.Value.Obj("loop")["cap"], 0) <= 0 || !ids.Contains(p.Value.Obj("loop").Str("to") ?? "")).Select(p => p.Key);
            c.Check(loops.Count > 0 && !badLoops.Any(), loops.Count + " loop(s), each with a cap and a target step" + Listed(badLoops));

            // the route index
            var types = TypeEntries;
            var typeIds = types.Select(t => t.Str("id")).ToList();
            var typeProblems = typeIds.GroupBy(x => x).Where(x => x.Count() > 1).Select(x => "duplicate " + x.Key).ToList();
            foreach (var t in types)
            {
                var id = t.Str("id");
                var r = RouteOf(t);
                if (string.IsNullOrEmpty(t.Str("title"))) typeProblems.Add(id + " has no title");
                if (r.Obj("keywords") == null || r.Obj("keywords").Count == 0) typeProblems.Add(id + " has no keywords");
                if (string.IsNullOrEmpty(AskOf(t))) typeProblems.Add(id + " has no question");
                foreach (var k in Strs(r["combines_with"])) if (!typeIds.Contains(k)) typeProblems.Add(id + " combines with unknown " + k);
                var ov = OverlayOf(id);
                if ((t.Str("depth") == "overlay") != (ov != null)) typeProblems.Add(id + ": depth " + t.Str("depth") + (ov == null ? " but no overlay" : " but an overlay exists"));
                if (ov != null)
                {
                    if (t.Str("graph") != null && t.Str("graph") != ov.Str("id")) typeProblems.Add(id + ": graph " + t.Str("graph") + " is not the overlay id");
                    var own = (JsonObject)Clone(ov.Obj("route") ?? new JsonObject());
                    var ask = own.Str("ask");
                    own.Remove("ask");
                    if (t.Obj("route") != null && Json.Write(Canonical(own)) != Json.Write(Canonical(t.Obj("route")))) typeProblems.Add(id + ": the overlay route differs from the index entry");
                    if (t.Str("ask") != null && ask != null && t.Str("ask") != ask) typeProblems.Add(id + ": the overlay question differs from the index entry");
                }
            }
            foreach (var ov in g.Types.Values) if (!typeIds.Contains(ov.Str("id"))) typeProblems.Add("overlay " + ov.Str("id") + " is not in the route index");
            c.Check(types.Count > 0 && typeProblems.Count == 0, "route index: " + types.Count + " types, ids unique, keywords and a question each, overlay routes match" + Listed(typeProblems));

            // playbook and card references
            var refProblems = new List<string>();
            foreach (var t in types)
            {
                var ov = OverlayOf(t.Str("id"));
                foreach (var pb in new[] { t.Str("playbook"), ov == null ? null : ov.Str("playbook") }.Where(x => x != null).Distinct())
                    if (PlaybookSection(pb) == null) refProblems.Add(t.Str("id") + ": playbook '### " + pb + "' not found");
                if (t.Str("playbook") == null && (ov == null || ov.Str("playbook") == null)) refProblems.Add(t.Str("id") + " names no playbook section");
                foreach (var card in Strs(t["cards"]))
                {
                    var found = Reference.FindCard(card);
                    if (found == null || found.Id != card) refProblems.Add(t.Str("id") + ": card " + card + " not found");
                }
            }
            c.Check(refProblems.Count == 0, "every type's playbook section and cards resolve" + Listed(refProblems));

            // overlays: variants, fragments, suggested blocks
            var ovProblems = new List<string>();
            foreach (var ov in g.Types.Values)
            {
                var id = ov.Str("id");
                var vs = Objs(ov["variants"]);
                var frags = ov.Obj("fragments") ?? new JsonObject();
                if (vs.Count == 0) ovProblems.Add(id + " has no variants");
                if (vs.Count(v => v.Bool("default")) != 1) ovProblems.Add(id + " needs exactly one default variant");
                foreach (var dv in vs.GroupBy(v => v.Str("id")).Where(x => x.Count() > 1)) ovProblems.Add(id + ": variant " + dv.Key + " twice");
                var usedFrags = new HashSet<string>();
                foreach (var v in vs)
                {
                    var f = v.Str("fragment");
                    if (f != null) { usedFrags.Add(f); if (frags.Obj(f) == null) ovProblems.Add(id + "." + v.Str("id") + ": fragment " + f + " not found"); }
                    if (f == null && string.IsNullOrEmpty(v.Str("build_note"))) ovProblems.Add(id + "." + v.Str("id") + " has neither a fragment nor a build note");
                }
                var design = ov.Obj("nodes") == null ? null : ov.Obj("nodes").Obj("design");
                if (design != null && design.Str("fragment") != null)
                {
                    usedFrags.Add(design.Str("fragment"));
                    if (frags.Obj(design.Str("fragment")) == null) ovProblems.Add(id + ": design fragment " + design.Str("fragment") + " not found");
                }
                foreach (var kv in frags) if (!usedFrags.Contains(kv.Key)) ovProblems.Add(id + ": fragment " + kv.Key + " is not used by any variant");
                var bl = ov.Obj("blocks");
                if (bl != null)
                    foreach (var b in Strs(bl["suggest"]).Concat(Strs(bl["optional"])))
                        if (BlockEntry(b) == null) ovProblems.Add(id + ": block " + b + " is not in the route index");
                if (string.IsNullOrEmpty(ov.Str("summary"))) ovProblems.Add(id + " has no summary");
            }
            c.Check(ovProblems.Count == 0, "overlays: one default variant each, every fragment and suggested block resolves" + Listed(ovProblems));

            // event blocks: unique ids and names, card sections, block files
            var blocks = BlockEntries;
            var blockProblems = new List<string>();
            foreach (var d in blocks.GroupBy(b => b.Str("id")).Where(x => x.Count() > 1)) blockProblems.Add("id " + d.Key + " twice");
            foreach (var d in blocks.GroupBy(b => b.Str("name")).Where(x => x.Count() > 1)) blockProblems.Add("name " + d.Key + " twice");
            foreach (var b in blocks)
            {
                var card = b.Str("card") ?? "";
                var hash = card.IndexOf('#');
                var cardId = hash < 0 ? card : card.Substring(0, hash);
                var section = hash < 0 ? null : card.Substring(hash + 1);
                var found = Reference.FindCard(cardId);
                if (found == null || found.Id != cardId) blockProblems.Add(b.Str("id") + ": card " + cardId + " not found");
                else if (section != null && !found.Sections.Any(s => s.Key == section)) blockProblems.Add(b.Str("id") + ": no '## " + section + "' in " + cardId);
                if (b.Obj("triggers") == null || b.Obj("triggers").Count == 0) blockProblems.Add(b.Str("id") + " has no triggers");
                var frag = b.Str("fragment");
                JsonObject bg;
                if (frag != null)
                {
                    if (!g.Blocks.TryGetValue(frag, out bg) || bg.Obj("fragment") == null) blockProblems.Add(b.Str("id") + ": block file for " + frag + " not found");
                    else if (bg.Str("pattern") != null && bg.Str("pattern") != b.Str("id")) blockProblems.Add(frag + " is pattern " + bg.Str("pattern") + ", the index says " + b.Str("id"));
                }
            }
            foreach (var bg in g.Blocks.Values)
                if (!blocks.Any(b => b.Str("fragment") == bg.Str("id"))) blockProblems.Add("block file " + bg.Str("id") + " is not in the route index");
            c.Check(blocks.Count > 0 && blockProblems.Count == 0, "event blocks: " + blocks.Count + " blocks, ids and names unique, every card section and block file resolves" + Listed(blockProblems));
        }

        // ================================================================= 2-3. fragments and functions

        /// <summary>Every fragment variant, alone and with each block, through JobLayout and the blank-job validator at
        /// 2448x2048 and 1920x1200: 0 errors and 0 warnings, unique names, and the variant's own design and timing checks
        /// pass.</summary>
        static void FragmentChecks(Checker c, Toolbox tb, SortedSet<string> used, List<string> arity)
        {
            bool help = HelpInstalled(tb);
            Func<string, bool> isKnown = null;
            Func<string, Formula.Signature> documented = null;
            if (help) { isKnown = tb.IsKnownFunction; documented = tb.DocumentedSignature; }
            var blockNames = BlockEntries.Where(b => b.Str("fragment") != null && G.Blocks.ContainsKey(b.Str("fragment"))).Select(b => b.Str("name")).ToList();
            var sizes = new[] { new[] { 2448, 2048 }, new[] { 1920, 1200 } };
            var approvals = Strs(G.Spine == null ? null : G.Spine["approvals_default"]);
            int runs = 0;
            foreach (var ov in G.Types.Values.OrderBy(x => x.Str("id"), StringComparer.Ordinal))
                foreach (var v in Objs(ov["variants"]).Where(x => x.Str("fragment") != null))
                    foreach (var set in new[] { new List<string>() }.Concat(blockNames.Select(b => new List<string> { b })))
                    {
                        var label = ov.Str("id") + "/" + v.Str("id") + (set.Count > 0 ? " + " + set[0] : "");
                        var parts = new List<string>();
                        var problems = new List<string>();
                        foreach (var size in sizes)
                        {
                            var at = size[0] + "x" + size[1];
                            try
                            {
                                runs++;
                                var resolved = Resolve(ov.Str("id"), v.Str("id"), null, set, approvals, new List<string>());
                                var layout = StarterLayout(resolved, size[0], size[1]);
                                if (layout == null) { problems.Add(at + ": no starter design"); continue; }
                                layout["title"] = "PLAN SELF-TEST";
                                // {Name} references must be unambiguous: one name, one cell
                                var names = Objs(layout["settings"]).Concat(Objs(layout["results"])).Concat(Objs(layout["tables"]))
                                    .Concat(Objs(layout["steps"]).SelectMany(s => Objs(s["rows"]))).Select(x => x.Str("name")).Where(x => x != null).ToList();
                                foreach (var d in names.GroupBy(x => x, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1)) problems.Add(at + ": name " + d.Key + " is used twice");
                                var lay = JobLayout.Expand(layout, size[0], size[1]);
                                // ErrFree takes a cell, never a formula: Vision Suite refuses ErrFree(GetScore(...)) at paste time
                                foreach (var bad in lay.Cells.OfType<JsonObject>().SelectMany(x => ErrFreeOnFormulas(x.Str("formula") ?? "")).Distinct().Take(3))
                                    problems.Add(at + ": " + bad + " (ErrFree takes a cell: put the formula in its own cell)");
                                var res = JobBuilder.BuildBlank(Json.Obj("cells", lay.Cells, "then", lay.Then), isKnown, null, documented, "IS3905M");
                                var errors = res.Issues.Where(i => i.Severity == "error").ToList();
                                int warnings = res.Issues.Count(i => i.Severity == "warning");
                                // a starter is shown to the user as it is: no warnings either
                                foreach (var e in res.Issues.Take(3)) problems.Add(at + ": " + e);
                                arity.AddRange(res.Issues.Where(i => i.Message.IndexOf("argument(s)", StringComparison.Ordinal) >= 0).Select(i => label + " " + at + ": " + i));
                                var facts = DesignFacts(res.Sheet, layout);
                                foreach (var kv in facts.Obj("functions")) used.Add(kv.Key);
                                // the variant's own design gates
                                var design = Objs(resolved["nodes"]).FirstOrDefault(n => n.Str("id") == "design");
                                foreach (var gate in Objs(design == null ? null : design["gates"]).Where(x => x.Str("kind") == "design_has"))
                                {
                                    var have = facts.Obj("functions");
                                    if (gate.Obj("functions") != null)
                                        foreach (var kv in gate.Obj("functions"))
                                            if (Json.AsInt(have[kv.Key], 0) < Json.AsInt(kv.Value, 1)) problems.Add(at + ": lacks " + kv.Key + " x" + Json.AsInt(kv.Value, 1));
                                    foreach (var x in Strs(gate["results"]).Concat(Strs(gate["settings"])))
                                        if (!Strs(facts["results"]).Concat(Strs(facts["settings"])).Contains(x, StringComparer.OrdinalIgnoreCase)) problems.Add(at + ": lacks " + x);
                                }
                                if (!facts.Bool("timed")) problems.Add(at + ": not timed (" + string.Join(", ", Strs(facts["untimed"]).ToArray()) + ")");
                                parts.Add(at + " " + lay.Cells.Count + " cells, " + errors.Count + " error(s), " + warnings + " warning(s)");
                            }
                            catch (Exception ex) { problems.Add(at + ": " + ex.Message); }
                        }
                        c.Check(problems.Count == 0 && parts.Count == sizes.Length, "fragment " + label + ": " + string.Join("; ", parts.ToArray()) + Listed(problems));
                    }
            if (runs == 0) c.Check(false, "no fragment variants to compile");
            if (!help) c.Note("the In-Sight 26.2 help is not installed here: names and argument counts were checked against the catalogue and the validator's own table only");
        }

        static readonly Regex ErrFreeArgRx = new Regex(@"^(\$?[A-Za-z]{1,2}\$?\d+(\s*:\s*\$?[A-Za-z]{1,2}\$?\d+)?|[A-Za-z_][A-Za-z0-9_.]*)$", RegexOptions.CultureInvariant);

        /// <summary>The ErrFree calls of a formula whose argument is not a cell, a range or a cell name.</summary>
        static IEnumerable<string> ErrFreeOnFormulas(string formula)
        {
            int i = 0;
            while ((i = formula.IndexOf("ErrFree(", i, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                int start = i + 8, depth = 1, j = start;
                for (; j < formula.Length && depth > 0; j++)
                {
                    if (formula[j] == '(') depth++;
                    else if (formula[j] == ')') depth--;
                }
                var arg = formula.Substring(start, Math.Max(0, j - 1 - start)).Trim();
                if (!ErrFreeArgRx.IsMatch(arg)) yield return "ErrFree(" + arg + ")";
                i = start;
            }
        }

        /// <summary>Function names the catalogue lists: the head of each "- Name ... - what it does" line, and every
        /// Name( written in it.</summary>
        static HashSet<string> CatalogFunctions()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            var card = Reference.FindCard("function-catalog");
            if (card == null) return set;
            var ident = new Regex(@"[A-Za-z][A-Za-z0-9_]*", RegexOptions.CultureInvariant);
            foreach (var raw in card.Text.Replace("\r\n", "\n").Split('\n'))
            {
                var line = raw.TrimStart();
                if (!line.StartsWith("- ")) continue;
                var cut = line.IndexOf(" - ", 2, StringComparison.Ordinal);
                var head = Regex.Replace(cut > 0 ? line.Substring(2, cut - 2) : line.Substring(2), @"\([^()]*\)|\[[^\]]*\]|`", " ");
                foreach (Match m in ident.Matches(head)) set.Add(m.Value);
            }
            foreach (Match m in CallRx.Matches(card.Text)) set.Add(m.Groups[1].Value);
            return set;
        }

        static void FunctionChecks(Checker c, Toolbox tb, SortedSet<string> used, List<string> arity)
        {
            // the functions the graphs name besides the compiled fragments: proven functions, Online-only lists, design gates
            foreach (var ov in G.Types.Values)
            {
                foreach (var f in Objs(ov["functions"])) if (f.Str("name") != null) used.Add(f.Str("name"));
                foreach (var p in new[] { ov.Obj("nodes") }.Concat(Objs(ov["variants"]).Select(v => v.Obj("nodes"))).Where(x => x != null))
                    foreach (var kv in p)
                    {
                        var node = kv.Value as JsonObject;
                        if (node == null) continue;
                        foreach (var gate in Objs(node["gates"]).Where(x => x.Obj("functions") != null))
                            foreach (var fn in gate.Obj("functions")) used.Add(fn.Key);
                    }
            }
            foreach (var b in BlockEntries) foreach (var f in Strs(b["online_only"])) used.Add(f);
            var catalog = CatalogFunctions();
            var missing = used.Where(f => !catalog.Contains(f)).ToList();
            c.Check(catalog.Count > 0 && used.Count > 0 && missing.Count == 0, used.Count + " functions the graphs use are in function-catalog.md" + Listed(missing));
            if (HelpInstalled(tb))
                c.Check(arity.Count == 0, "argument counts match the installed In-Sight 26.2 help" + Listed(arity));
            else
                c.Check(arity.Count == 0, "argument counts match the validator's own table (the 26.2 help is not installed here)" + Listed(arity));
        }

        // ================================================================= 4. router golden cases

        static void RoutingChecks(Checker c, string dir)
        {
            var file = Path.Combine(dir, "routing.json");
            var doc = Json.Parse(File.ReadAllText(file, Encoding.UTF8)) as JsonObject;
            var cases = Objs(doc == null ? null : doc["cases"]);
            int pass = 0, ambiguous = 0, flagged = 0;
            var misses = new List<string>();
            foreach (var k in cases)
            {
                var inp = new RouteInput
                {
                    Request = k.Str("request") ?? "",
                    Labels = Strs(k["labels"]),
                    Model = k.Str("model"),
                    MultiBlobImages = Json.AsInt(k["multi_blob_images"], 0),
                    MemoryType = k.Str("memory_type")
                };
                var r = Route(inp, null);
                var status = r.Str("status");
                var got = status == "ambiguous" ? "ambiguous" : status == "composite" ? "composite:" + r.Str("primary") + "+" + r.Str("secondary") : r.Str("primary");
                var want = k.Str("expect") ?? "";
                var cands = Objs(r["candidates"]);
                var scores = string.Join(", ", cands.Take(3).Select(x => x.Str("type") + " " + Json.AsInt(x["score"])).ToArray());
                var why = new List<string>();
                if (got != want) why.Add("got " + got + " (" + scores + ")");
                if (want == "ambiguous")
                {
                    ambiguous++;
                    if (status == "ambiguous" && !string.IsNullOrEmpty(r.Str("ask"))) flagged++;
                    else why.Add("not flagged with a question");
                }
                var top = cands.Take(2).Select(x => x.Str("type")).ToList();
                foreach (var t in Strs(k["between"])) if (!top.Contains(t)) why.Add(t + " is not among the top two (" + scores + ")");
                if (k["score"] != null)
                {
                    var first = cands.FirstOrDefault();
                    if (first == null || Json.AsInt(first["score"]) != Json.AsInt(k["score"])) why.Add("score " + (first == null ? "none" : Json.AsInt(first["score"]).ToString(Inv)) + ", expected " + Json.AsInt(k["score"]));
                }
                if (k.Str("warning") != null && !Strs(r["warnings"]).Any(w => w.IndexOf(k.Str("warning"), StringComparison.OrdinalIgnoreCase) >= 0))
                    why.Add("no warning about '" + k.Str("warning") + "'");
                var blocks = Objs(r["blocks"]).Select(b => b.Str("id")).ToList();
                foreach (var b in Strs(k["blocks"])) if (!blocks.Contains(b)) why.Add("block " + b + " not suggested (" + string.Join(", ", blocks.ToArray()) + ")");
                if (why.Count == 0) pass++;
                else misses.Add("'" + Clip(inp.Request, 70) + "' expected " + want + ": " + string.Join("; ", why.ToArray()));
            }
            double rate = cases.Count == 0 ? 0 : (double)pass / cases.Count;
            c.Check(cases.Count >= 24 && rate >= 0.95, "router: " + pass + "/" + cases.Count + " golden cases pass (" + Pct(rate) + "; at least 24 cases and 95 %)");
            foreach (var m in misses) Console.WriteLine("      miss " + m);
            c.Check(ambiguous > 0 && flagged == ambiguous, "router: " + flagged + "/" + ambiguous + " ambiguous cases flagged with a question for the user");
        }

        // ================================================================= 5. plan replays

        static void ReplayChecks(Checker c, string dir, McpServer server, Toolbox tb)
        {
            var folder = Path.Combine(dir, "replay");
            var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.jsonl").OrderBy(f => f, StringComparer.Ordinal).ToList() : new List<string>();
            c.Check(files.Count > 0, files.Count + " replay scripts in " + (Directory.Exists(folder) ? "replay" : "(no replay folder)"));
            var cases = new Dictionary<string, bool>();
            var where = new Dictionary<string, string>();
            foreach (var f in files)
            {
                var known = new HashSet<string>(cases.Keys);
                var sw = Stopwatch.StartNew();
                var captured = new StringWriter();
                var oldOut = Console.Out;
                var oldErr = Console.Error;
                int fails;
                Console.SetOut(captured);
                Console.SetError(TextWriter.Null);
                try { fails = Replay(f, server, tb, cases); }
                catch (Exception ex) { fails = 1; captured.WriteLine("    FAIL " + ex.GetType().Name + ": " + ex.Message); }
                finally { Console.SetOut(oldOut); Console.SetError(oldErr); }
                foreach (var k in cases.Keys.Where(k => !known.Contains(k))) where[k] = Path.GetFileName(f);
                var lines = captured.ToString().Replace("\r\n", "\n").Split('\n');
                int steps = lines.Count(l => l.StartsWith("[", StringComparison.Ordinal));
                int met = lines.Count(l => l.StartsWith("    ok", StringComparison.Ordinal));
                c.Check(fails == 0, "replay " + Path.GetFileName(f) + ": " + steps + " steps, " + (fails == 0 ? met + " expectations met" : fails + " failed") +
                                    " (" + sw.ElapsedMilliseconds + " ms)");
                if (fails == 0) continue;
                string step = null;
                foreach (var l in lines)
                {
                    if (l.StartsWith("[", StringComparison.Ordinal)) step = l;
                    else if (l.StartsWith("    FAIL", StringComparison.Ordinal))
                    {
                        if (step != null) Console.WriteLine("      " + step);
                        step = null;
                        Console.WriteLine("      " + l.Trim());
                    }
                }
            }
            foreach (var rc in ReplayCases)
            {
                bool ok;
                bool tagged = cases.TryGetValue(rc[0], out ok);
                c.Check(tagged && ok, "replay case: " + rc[1] + (tagged ? " (" + where[rc[0]] + ")" : " - no expectation is tagged \"case\": \"" + rc[0] + "\""));
            }
        }

        // ================================================================= 6. project memory

        static readonly Regex AgoRx = new Regex(@"^-(\d+)([dhm])$", RegexOptions.CultureInvariant);

        /// <summary>"-40d", "-3h", "-15m" before now, or the text as it is.</summary>
        static string MemoryTime(string s, DateTime now)
        {
            var m = AgoRx.Match(s ?? "");
            if (!m.Success) return s;
            int n = int.Parse(m.Groups[1].Value, Inv);
            var t = m.Groups[2].Value == "d" ? now.AddDays(-n) : m.Groups[2].Value == "h" ? now.AddHours(-n) : now.AddMinutes(-n);
            return t.ToString("yyyy-MM-ddTHH:mm", Inv);
        }

        static void MemoryChecks(Checker c, string dir)
        {
            var file = Path.Combine(dir, "memory.json");
            var doc = Json.Parse(File.ReadAllText(file, Encoding.UTF8)) as JsonObject;
            var cases = Objs(doc == null ? null : doc["cases"]);
            var temp = Path.Combine(Path.GetTempPath(), "isvs-plan-memory-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var oldErr = Console.Error;
            Console.SetError(TextWriter.Null);   // the .bad rename is logged; not wanted here
            try
            {
                int i = 0;
                foreach (var k in cases)
                {
                    i++;
                    var problems = new List<string>();
                    try { problems = MemoryCase(k, Path.Combine(temp, "p" + i)); }
                    catch (Exception ex) { problems.Add(ex.GetType().Name + ": " + ex.Message); }
                    Console.SetError(oldErr);
                    c.Check(problems.Count == 0, "memory: " + (k.Str("name") ?? "case " + i) + Listed(problems));
                    Console.SetError(TextWriter.Null);
                }
            }
            finally
            {
                Console.SetError(oldErr);
                try { Directory.Delete(temp, true); } catch (Exception) { }
            }
            if (cases.Count == 0) c.Check(false, "memory.json has no cases");
        }

        /// <summary>
        /// One memory case: {memory: [entries] | raw: "text", generate: [{kind, n, ..., ago}], do: [{remember, job} | {forget} |
        /// {answer} | {auto: [specs]} | {prune: true} | {read: true}], expect: {error, notice, count, active, kinds, status,
        /// fields, bad_file, digest_max, digest_contains, max_bytes, has, lacks}}. Returns what did not hold.
        /// </summary>
        static List<string> MemoryCase(JsonObject k, string project)
        {
            Directory.CreateDirectory(project);
            var path = Memory.PathFor(project);
            var now = DateTime.Now;
            if (k.Str("raw") != null) File.WriteAllText(path, k.Str("raw"), new UTF8Encoding(false));
            else
            {
                var entries = new List<object>();
                foreach (var e in Objs(Clone(k["memory"])))
                {
                    if (e.Str("at") != null) e["at"] = MemoryTime(e.Str("at"), now);
                    entries.Add(e);
                }
                int next = entries.Count;
                foreach (var gen in Objs(k["generate"]))
                {
                    int n = Json.AsInt(gen["n"], 1);
                    var start = MemoryTime(gen.Str("ago") ?? "-1d", now);
                    var t0 = DateTime.ParseExact(start, "yyyy-MM-ddTHH:mm", Inv);
                    for (int j = 1; j <= n; j++)
                    {
                        var e = new JsonObject();
                        e["id"] = "m-" + (++next).ToString("0000", Inv);
                        foreach (var kv in gen)
                        {
                            if (kv.Key == "n" || kv.Key == "ago") continue;
                            var s = kv.Value as string;
                            e[kv.Key] = s != null ? s.Replace("{i}", j.ToString(Inv)) : Clone(kv.Value);
                        }
                        if (e.Str("source") == null) e["source"] = "server";
                        e["at"] = t0.AddMinutes(j).ToString("yyyy-MM-ddTHH:mm", Inv);
                        entries.Add(e);
                    }
                }
                if (entries.Count > 0) Files.WriteAtomic(path, Json.Write(Json.Obj("version", 1, "rev", 1, "entries", entries), true));
            }
            string error = null, notice = null;
            foreach (var op in Objs(k["do"]))
            {
                string n = null;
                try
                {
                    if (op.Obj("remember") != null) Memory.Remember(path, op.Obj("remember"), op.Str("job"), out n);
                    else if (op.Str("forget") != null) Memory.Forget(path, op.Str("forget"), out n);
                    else if (op.Obj("answer") != null) Memory.Answer(path, op.Obj("answer").Str("id"), op.Obj("answer").Str("text"), op.Obj("answer").Str("user_words"), out n);
                    else if (op.Arr("auto") != null)
                        Memory.AutoAll(project, Objs(op["auto"]).Select(s => Memory.Spec(s.Str("kind"), s.Str("key"), s["value"], s.Str("text"), s)).ToList());
                    else if (op.Bool("prune"))
                    {
                        var d = Memory.Load(path);
                        Memory.Prune(d, now);
                        Files.WriteAtomic(path, Json.Write(d, true));
                    }
                    else if (op.Bool("read")) Memory.Load(path);
                }
                catch (ToolException ex) { error = ex.Message; }
                if (n != null) notice = n;
            }
            var final = Memory.Load(path);
            var all = Memory.Entries(final);
            var x = k.Obj("expect") ?? new JsonObject();
            var problems = new List<string>();
            if (x.Str("error") != null && (error == null || error.IndexOf(x.Str("error"), StringComparison.Ordinal) < 0)) problems.Add("error " + (error ?? "none") + ", expected '" + x.Str("error") + "'");
            if (x.Str("error") == null && error != null) problems.Add("unexpected error: " + error);
            if (x.Str("notice") != null && (notice == null || notice.IndexOf(x.Str("notice"), StringComparison.Ordinal) < 0)) problems.Add("notice " + (notice ?? "none") + ", expected '" + x.Str("notice") + "'");
            if (x["count"] != null && all.Count != Json.AsInt(x["count"])) problems.Add(all.Count + " entries, expected " + Json.AsInt(x["count"]));
            if (x["active"] != null && all.Count(Memory.IsActive) != Json.AsInt(x["active"])) problems.Add(all.Count(Memory.IsActive) + " active, expected " + Json.AsInt(x["active"]));
            if (x.Obj("kinds") != null)
                foreach (var kv in x.Obj("kinds"))
                {
                    int got = all.Count(e => e.Str("kind") == kv.Key);
                    if (got != Json.AsInt(kv.Value)) problems.Add(got + " " + kv.Key + ", expected " + Json.AsInt(kv.Value));
                }
            Func<string, JsonObject> byId = id => all.FirstOrDefault(e => e.Str("id") == id);
            if (x.Obj("status") != null)
                foreach (var kv in x.Obj("status"))
                {
                    var e = byId(kv.Key);
                    var s = e == null ? "(gone)" : Memory.Status(e);
                    if (s != Json.AsString(kv.Value)) problems.Add(kv.Key + " is " + s + ", expected " + Json.AsString(kv.Value));
                }
            if (x.Obj("fields") != null)
                foreach (var kv in x.Obj("fields"))
                {
                    var e = byId(kv.Key);
                    var want = kv.Value as JsonObject;
                    if (want == null) continue;
                    foreach (var f in want)
                        if (e == null || Json.Write(e[f.Key]) != Json.Write(f.Value)) problems.Add(kv.Key + "." + f.Key + " is " + (e == null ? "(gone)" : Json.Write(e[f.Key])));
                }
            if (x.Bool("bad_file") && !Directory.GetFiles(project, Memory.FileName + "*.bad").Any()) problems.Add("no .bad file");
            var digest = Memory.Digest(final);
            if (x["digest_max"] != null && digest.Length > Json.AsInt(x["digest_max"])) problems.Add("digest has " + digest.Length + " characters");
            foreach (var s in Strs(x["digest_contains"])) if (digest.IndexOf(s, StringComparison.Ordinal) < 0) problems.Add("digest lacks '" + s + "'");
            if (x["max_bytes"] != null)
            {
                var size = Encoding.UTF8.GetByteCount(Json.Write(Json.Obj("entries", all.Cast<object>().ToList()), true));
                if (size > Json.AsInt(x["max_bytes"])) problems.Add("entries take " + size + " bytes");
            }
            foreach (var id in Strs(x["has"])) if (byId(id) == null) problems.Add(id + " was pruned");
            foreach (var id in Strs(x["lacks"])) if (byId(id) != null) problems.Add(id + " was kept");
            return problems;
        }

        // ================================================================= 7. privacy

        static readonly string[][] PrivacyPatterns =
        {
            new[] { "path", @"\b[A-Za-z]:\\[^\s""\\]|\\\\[A-Za-z0-9_.-]+\\|/(?:Users|home)/[A-Za-z]" },
            new[] { "e-mail address", @"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}" },
            new[] { "IP address", @"(?<![\d.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?![\d.])" },
            new[] { "job id", @"(?i)\bjob[ _#-]?\d{2,}\b" },
            // the test data names its own made-up jobs, so this one applies to the embedded content only
            new[] { "job file name", @"(?i)\b[A-Za-z0-9][A-Za-z0-9_-]*\.(?:jobx|cxdx|cxd)\b", "embedded" },
            new[] { "web address", @"(?i)\b(?:https?|s?ftp)://(?!(?:www\.|support\.)?cognex\.com)" },
            new[] { "company name", @"\b[A-Z][A-Za-z0-9&-]+(?: [A-Z][A-Za-z0-9&-]+)* (?:Inc|GmbH|Ltd|LLC|Corp|Corporation|AG|S\.A\.|S\.p\.A\.)(?![A-Za-z])" }
        };

        /// <summary>
        /// The embedded graphs, the events card, the graphs guide and the plan test data: no paths, e-mail or IP addresses,
        /// job ids, web addresses outside cognex.com or company names, and no job file names in the embedded content
        /// (the test data names its own made-up jobs). A help or firmware revision
        /// ("revision 26.2.0.88") is not an IP address. ISVS_MCP_PRIVACY_TERMS may name a local text file (kept out of the
        /// repo) with customer, site and part names, one per line, that must not appear either.
        /// </summary>
        static void PrivacyChecks(Checker c, string dir)
        {
            var texts = new List<KeyValuePair<string, string>>();
            foreach (var kv in Reference.EmbeddedFiles("graphs", ".json")) texts.Add(new KeyValuePair<string, string>("graphs/" + kv.Key, kv.Value));
            foreach (var kv in Reference.EmbeddedFiles("reference", ".md").Where(x => x.Key == "events-registers.md")) texts.Add(new KeyValuePair<string, string>("reference/" + kv.Key, kv.Value));
            texts.Add(new KeyValuePair<string, string>("application-graphs.md", Guides.Embedded("application-graphs.md")));
            foreach (var f in Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories).Where(f => new[] { ".json", ".jsonl", ".txt", ".md" }.Contains(Path.GetExtension(f).ToLowerInvariant())))
                texts.Add(new KeyValuePair<string, string>("tests/plans/" + f.Substring(dir.Length).TrimStart('\\', '/').Replace('\\', '/'), File.ReadAllText(f, Encoding.UTF8)));
            var terms = new List<string>();
            var termsFile = Environment.GetEnvironmentVariable("ISVS_MCP_PRIVACY_TERMS");
            if (!string.IsNullOrEmpty(termsFile) && File.Exists(termsFile))
                terms = File.ReadAllLines(termsFile, Encoding.UTF8).Select(t => t.Trim()).Where(t => t.Length >= 3 && !t.StartsWith("#")).ToList();
            var hits = new List<string>();
            foreach (var t in texts)
            {
                bool testData = t.Key.StartsWith("tests/", StringComparison.Ordinal);
                foreach (var p in PrivacyPatterns.Where(x => !(testData && x.Length > 2 && x[2] == "embedded")))
                    foreach (Match m in Regex.Matches(t.Value, p[1], RegexOptions.CultureInvariant))
                    {
                        if (p[0] == "IP address")
                        {
                            var before = t.Value.Substring(Math.Max(0, m.Index - 10), Math.Min(10, m.Index)).ToLowerInvariant();
                            if (before.Contains("revision ") || before.Contains("version ") || before.Contains("firmware ")) continue;
                        }
                        hits.Add(t.Key + ": " + p[0] + " '" + Clip(m.Value, 40) + "'");
                    }
                foreach (var term in terms)
                    if (t.Value.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) hits.Add(t.Key + ": a name from the private list");
            }
            c.Check(texts.Count > 0 && hits.Count == 0, "privacy: " + texts.Count + " embedded and test files hold no paths, addresses, job ids, job files or company names" +
                                                        (terms.Count > 0 ? " (and none of " + terms.Count + " private names)" : "") + Listed(hits));
        }

        // ================================================================= 8. version discipline

        static readonly Regex SemverRx = new Regex(@"^\d+\.\d+\.\d+$", RegexOptions.CultureInvariant);

        /// <summary>tests/plans/graph-hashes.txt: "file version hash" per embedded graph. Content that changed while the
        /// version stayed the same fails; so does a new version or file the list does not record yet.</summary>
        static void VersionChecks(Checker c, string dir)
        {
            var file = Path.Combine(dir, "graph-hashes.txt");
            var recorded = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(file))
                foreach (var raw in File.ReadAllLines(file, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 3) recorded[parts[0]] = new[] { parts[1], parts[2] };
                }
            var problems = new List<string>();
            var lines = new List<string>();
            foreach (var kv in Reference.EmbeddedFiles("graphs", ".json").OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                string version = null;
                try { var o = Json.Parse(kv.Value) as JsonObject; version = o == null ? null : o.Str("version"); }
                catch (Exception) { }
                var hash = Sha1(kv.Value.Replace("\r\n", "\n"), 8);
                lines.Add(kv.Key + " " + (version ?? "?") + " " + hash);
                string[] rec;
                if (version == null || !SemverRx.IsMatch(version)) problems.Add(kv.Key + " has no version like 1.0.0");
                else if (!recorded.TryGetValue(kv.Key, out rec)) problems.Add(kv.Key + " is not in graph-hashes.txt");
                else if (rec[0] == version && rec[1] != hash) problems.Add(kv.Key + " changed without a version bump (still " + version + ")");
                else if (rec[0] != version) problems.Add(kv.Key + " is " + version + ", graph-hashes.txt records " + rec[0] + ": record the new hash");
            }
            foreach (var name in recorded.Keys) if (!lines.Any(l => l.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase))) problems.Add("graph-hashes.txt lists " + name + ", which is not built in");
            c.Check(File.Exists(file) && lines.Count > 0 && problems.Count == 0, "graph versions: " + lines.Count + " graphs match graph-hashes.txt" + Listed(problems));
            if (problems.Count > 0)
            {
                Console.WriteLine("      After a version bump, the lines for graph-hashes.txt are:");
                foreach (var l in lines) Console.WriteLine("      " + l);
            }
        }
    }
}
