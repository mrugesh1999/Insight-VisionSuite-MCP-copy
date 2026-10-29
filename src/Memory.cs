using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    /// <summary>
    /// Project memory: Claude-Memory.json in the customer's project folder. It keeps what the user said (requirements and
    /// preferences, with their own words), Claude's decisions and why, open questions, and what the connector recorded by
    /// itself (attempts, thresholds that passed, test outcomes, camera checks). Plain JSON the user can read, edit or
    /// delete; it never leaves the project folder. Every write prunes deterministically, so the file stays small.
    /// </summary>
    public static class Memory
    {
        public const string FileName = "Claude-Memory.json";
        // a note holds a camera check with its frames and readings (240 refused those, 2026-10-29); the digest clips
        public const int TextLimit = 500, DigestLimit = 700;
        const int MaxEntries = 300, MaxBytes = 64 * 1024, KeepInactive = 50, InactiveDays = 30, KeepAttempts = 20, KeepOutcomes = 2;
        static readonly object Gate = new object();

        /// <summary>Kinds Claude writes with job_memory; the connector also writes attempt, threshold and outcome.</summary>
        public static readonly string[] ClaudeKinds = { "requirement", "preference", "decision", "question", "camera_check" };
        /// <summary>Kinds that come from the user: they need the user's own words.</summary>
        public static readonly string[] UserKinds = { "requirement", "preference" };

        public static string PathFor(string project)
        {
            return string.IsNullOrEmpty(project) ? null : Path.Combine(project, FileName);
        }

        /// <summary>Preferences that hold on every project of this PC.</summary>
        public static string PcPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ISVS-MCP", "pc-memory.json"); }
        }

        static JsonObject Fresh(bool pc)
        {
            var o = new JsonObject();
            o["about_this_file"] = pc
                ? "What Claude remembers on this PC for every project: your preferences only. Edit or delete entries freely."
                : "What Claude remembers about this project: your requirements, decisions and why, what passed, open items. It stays in this folder. Edit or delete entries freely.";
            o["version"] = 1;
            o["rev"] = 0;
            o["entries"] = new List<object>();
            return o;
        }

        /// <summary>The memory file, or an empty one. A file that does not parse is renamed .bad and a fresh one starts.</summary>
        public static JsonObject Load(string path)
        {
            var text = string.IsNullOrEmpty(path) ? null : Files.ReadText(path);
            if (text == null) return Fresh(path == PcPath);
            try
            {
                var o = Json.Parse(text) as JsonObject;
                if (o == null) throw new JsonException("not a JSON object");
                if (o.Arr("entries") == null) o["entries"] = new List<object>();
                return o;
            }
            catch (Exception ex)
            {
                Log.Write("Memory file " + path + " is damaged (" + ex.Message + "): renamed .bad, starting a fresh one");
                try
                {
                    var bad = path + ".bad";
                    if (File.Exists(bad)) bad = path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".bad";
                    File.Move(path, bad);
                }
                catch (Exception) { }
                return Fresh(path == PcPath);
            }
        }

        static void Save(string path, JsonObject doc)
        {
            Prune(doc, DateTime.Now);
            doc["rev"] = Json.AsInt(doc["rev"], 0) + 1;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Files.WriteAtomic(path, Json.Write(doc, true));
        }

        public static List<JsonObject> Entries(JsonObject doc)
        {
            return (doc.Arr("entries") ?? new List<object>()).OfType<JsonObject>().ToList();
        }

        /// <summary>active, open (questions and camera checks), superseded, forgotten, answered or done.</summary>
        public static string Status(JsonObject e)
        {
            var s = e.Str("status");
            if (!string.IsNullOrEmpty(s)) return s;
            var k = e.Str("kind");
            return k == "question" || k == "camera_check" ? "open" : "active";
        }

        public static bool IsActive(JsonObject e)
        {
            var s = Status(e);
            return s == "active" || s == "open";
        }

        static string Now() { return DateTime.Now.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture); }

        static DateTime At(JsonObject e)
        {
            DateTime d;
            return DateTime.TryParse(e.Str("at") ?? "", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : DateTime.MinValue;
        }

        static string NextId(List<JsonObject> entries)
        {
            int max = 0;
            foreach (var e in entries)
            {
                var id = e.Str("id") ?? "";
                int n;
                if (id.StartsWith("m-") && int.TryParse(id.Substring(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n > max) max = n;
            }
            return "m-" + (max + 1).ToString("0000", CultureInfo.InvariantCulture);
        }

        // requirement and preference are both the user's facts: one supersedes the other by key
        static string Family(string kind) { return kind == "requirement" || kind == "preference" ? "user" : kind; }

        /// <summary>A value as the user reads it: 600, "orientation/two_features", "strategy, test_result".</summary>
        public static string Show(object v)
        {
            if (v == null) return "";
            var list = v as List<object>;
            if (list != null) return string.Join(", ", list.Select(Show).ToArray());
            var o = v as JsonObject;
            if (o != null) return string.Join(", ", o.Select(kv => Short(kv.Key) + " " + Show(kv.Value)).ToArray());
            return Json.AsString(v);
        }

        static string Short(string name)
        {
            foreach (var p in new[] { "Setting_", "Result_" }) if (name.StartsWith(p, StringComparison.Ordinal)) return name.Substring(p.Length);
            return name;
        }

        static string Clip(string s, int n) { return s == null || s.Length <= n ? s : s.Substring(0, Math.Max(0, n - 1)) + "…"; }

        // ---------------------------------------------------------------- writing

        /// <summary>
        /// Adds an entry Claude asked for (job_memory remember). An active entry of the same kind family and key is
        /// superseded and the change is named in <paramref name="notice"/> ("processing_budget_ms 100 → 80 ms").
        /// Requirements and preferences need the user's own words.
        /// </summary>
        public static JsonObject Remember(string path, JsonObject f, string job, out string notice)
        {
            notice = null;
            var kind = f.Str("kind");
            if (string.IsNullOrEmpty(kind)) throw new ToolException("remember needs kind: " + string.Join(", ", ClaudeKinds) + ".");
            if (!ClaudeKinds.Contains(kind)) throw new ToolException("kind '" + kind + "' is not one Claude writes. Use " + string.Join(", ", ClaudeKinds) + " (attempts, thresholds and outcomes are recorded by the connector).");
            bool user = UserKinds.Contains(kind);
            var words = (f.Str("user_words") ?? "").Trim();
            if (user && words.Length == 0)
                throw new ToolException("A " + kind + " comes from the user: pass user_words with the user's own words, quoted. Remember only what the user said.");
            foreach (var k in new[] { "text", "why", "user_words" })
                if ((f.Str(k) ?? "").Length > TextLimit) throw new ToolException(k + " is longer than " + TextLimit + " characters: say it shorter.");
            if (string.IsNullOrEmpty(f.Str("text")) && !f.Has("value")) throw new ToolException("remember needs text or a value.");
            if (path == PcPath && kind != "preference") throw new ToolException("scope 'pc' holds preferences only; project facts stay in the project folder.");
            var e = new JsonObject();
            e["id"] = null;
            e["kind"] = kind;
            foreach (var k in new[] { "key", "param", "value", "unit", "text", "why" }) if (f[k] != null && Json.AsString(f[k]) != "") e[k] = f[k];
            if (e.Str("key") == null && e.Str("param") != null) e["key"] = e.Str("param");
            e["source"] = user ? "user" : "claude";
            if (words.Length > 0) e["user_words"] = words;
            if (!string.IsNullOrEmpty(job)) e["job"] = job;
            if (kind == "question" || kind == "camera_check") e["status"] = "open";
            e["at"] = Now();
            lock (Gate)
            {
                var doc = Load(path);
                var entries = Entries(doc);
                if (kind == "camera_check" && e.Str("key") != null)
                {
                    var same = entries.FirstOrDefault(x => x.Str("kind") == "camera_check" && Status(x) == "open" && x.Str("key") == e.Str("key"));
                    if (same != null) { notice = "Already open: " + same.Str("id") + "."; return same; }
                }
                e["id"] = NextId(entries);
                notice = Supersede(entries, e);
                doc.Arr("entries").Add(e);
                Save(path, doc);
            }
            return e;
        }

        /// <summary>Marks active entries of the same family and key superseded; returns the change, or null.</summary>
        static string Supersede(List<JsonObject> entries, JsonObject e)
        {
            var key = e.Str("key");
            var kind = e.Str("kind");
            if (string.IsNullOrEmpty(key) || kind == "attempt" || kind == "outcome" || kind == "question") return null;
            var notes = new List<string>();
            foreach (var old in entries.Where(x => IsActive(x) && Family(x.Str("kind")) == Family(kind) && x.Str("key") == key && SameJob(kind, x, e)))
            {
                old["status"] = "superseded";
                old["superseded_by"] = e.Str("id");
                old["superseded_at"] = Now();
                var was = Show(old["value"]);
                var now = Show(e["value"]);
                notes.Add(was.Length > 0 && now.Length > 0 && was != now
                    ? key + " " + was + " → " + now + (e.Str("unit") != null ? " " + e.Str("unit") : "")
                    : key + " replaced (" + old.Str("id") + " → " + e.Str("id") + ")");
            }
            return notes.Count == 0 ? null : string.Join("; ", notes.ToArray());
        }

        /// <summary>A job's own facts (its thresholds and decisions, such as its application type or a setting) never
        /// replace another job's in the same project; the user's requirements and preferences hold for the project.</summary>
        static bool SameJob(string kind, JsonObject old, JsonObject e)
        {
            if (kind == "threshold") return old.Str("job") == e.Str("job");
            if (kind != "decision") return true;
            var a = old.Str("job");
            var b = e.Str("job");
            return a == null || b == null || string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        static bool ForJob(JsonObject e, string job)
        {
            return job == null || e.Str("job") == null || string.Equals(e.Str("job"), job, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>An entry the connector writes by itself (application type, attempt, threshold, outcome, camera
        /// check). Never throws: memory must not break a tool.</summary>
        public static JsonObject Auto(string project, string kind, string key, object value, string text, JsonObject extra)
        {
            var list = AutoAll(project, new List<JsonObject> { Spec(kind, key, value, text, extra) });
            return list.Count > 0 ? list[0] : null;
        }

        /// <summary>An automatic entry before it is written: {kind, key, value, text, ...extra}.</summary>
        public static JsonObject Spec(string kind, string key, object value, string text, JsonObject extra)
        {
            var e = Json.Obj("kind", kind);
            if (key != null) e["key"] = key;
            if (value != null) e["value"] = value;
            if (text != null) e["text"] = Clip(text, TextLimit);
            if (extra != null) foreach (var kv in extra) if (kv.Value != null && kv.Key != "kind") e[kv.Key] = kv.Value;
            return e;
        }

        /// <summary>Several automatic entries in one read and one write (an update of the plan can make a few).</summary>
        public static List<JsonObject> AutoAll(string project, List<JsonObject> specs)
        {
            var added = new List<JsonObject>();
            var path = PathFor(project);
            if (path == null || specs == null || specs.Count == 0 || !Directory.Exists(project)) return added;
            try
            {
                lock (Gate)
                {
                    var doc = Load(path);
                    var entries = Entries(doc);
                    bool changed = false;
                    foreach (var s in specs)
                    {
                        var kind = s.Str("kind");
                        var key = s.Str("key");
                        if (kind == "camera_check" && key != null)
                        {
                            var same = entries.FirstOrDefault(x => x.Str("kind") == "camera_check" && Status(x) == "open" && x.Str("key") == key);
                            if (same != null) { added.Add(same); continue; }
                        }
                        changed = true;
                        var e = new JsonObject();
                        e["id"] = NextId(entries);
                        foreach (var kv in s) e[kv.Key] = kv.Value;
                        e["source"] = "server";
                        if (kind == "camera_check" || kind == "question") e["status"] = "open";
                        e["at"] = Now();
                        Supersede(entries, e);
                        doc.Arr("entries").Add(e);
                        entries.Add(e);
                        added.Add(e);
                    }
                    // a camera check that is already open writes nothing
                    if (changed) Save(path, doc);
                }
            }
            catch (Exception ex) { Log.Write("Could not write project memory: " + ex.Message); }
            return added;
        }

        public static JsonObject Forget(string path, string id, out string notice)
        {
            lock (Gate)
            {
                var doc = Load(path);
                var e = Entries(doc).FirstOrDefault(x => string.Equals(x.Str("id"), id, StringComparison.OrdinalIgnoreCase));
                if (e == null) throw new ToolException("No memory entry '" + id + "' (job_memory read full=true lists them).");
                e["status"] = "forgotten";
                e["forgotten_at"] = Now();
                Save(path, doc);
                notice = "Forgot " + e.Str("id") + " (" + Describe(e, 80) + ").";
                return e;
            }
        }

        /// <summary>Closes an open question (with its answer) or camera check (with what was found).</summary>
        public static JsonObject Answer(string path, string id, string text, string userWords, out string notice)
        {
            if (string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(userWords)) throw new ToolException("answer needs text (the answer) or user_words.");
            if ((text ?? "").Length > TextLimit || (userWords ?? "").Length > TextLimit) throw new ToolException("The answer is longer than " + TextLimit + " characters: say it shorter.");
            lock (Gate)
            {
                var doc = Load(path);
                var e = Entries(doc).FirstOrDefault(x => string.Equals(x.Str("id"), id, StringComparison.OrdinalIgnoreCase));
                if (e == null) throw new ToolException("No memory entry '" + id + "'.");
                var kind = e.Str("kind");
                if (kind != "question" && kind != "camera_check") throw new ToolException(id + " is a " + kind + ", not a question or camera check: remember a new entry with the same key instead.");
                e["status"] = kind == "question" ? "answered" : "done";
                if (!string.IsNullOrWhiteSpace(text)) e["answer"] = text.Trim();
                if (!string.IsNullOrWhiteSpace(userWords)) e["answer_words"] = userWords.Trim();
                e["answered_at"] = Now();
                Save(path, doc);
                notice = (kind == "question" ? "Answered " : "Closed ") + e.Str("id") + ".";
                return e;
            }
        }

        // ---------------------------------------------------------------- pruning

        /// <summary>
        /// Deterministic pruning on every write: the latest 2 outcomes per job and set and 20 attempts per job; superseded,
        /// forgotten and closed entries go after 30 days or beyond 50; then a hard cap of 300 entries or 64 KB. Active
        /// requirements, preferences, decisions and open questions are never pruned.
        /// </summary>
        public static int Prune(JsonObject doc, DateTime now)
        {
            var all = Entries(doc);
            var drop = new HashSet<JsonObject>();
            foreach (var g in all.Where(e => e.Str("kind") == "outcome").GroupBy(e => (e.Str("job") ?? "") + "|" + (e.Str("set") ?? "")))
                foreach (var e in g.OrderByDescending(At).ThenByDescending(e => e.Str("id")).Skip(KeepOutcomes)) drop.Add(e);
            foreach (var g in all.Where(e => e.Str("kind") == "attempt").GroupBy(e => e.Str("job") ?? ""))
                foreach (var e in g.OrderByDescending(At).ThenByDescending(e => e.Str("id")).Skip(KeepAttempts)) drop.Add(e);
            var inactive = all.Where(e => !IsActive(e)).OrderByDescending(At).ThenByDescending(e => e.Str("id")).ToList();
            for (int i = 0; i < inactive.Count; i++)
                if (i >= KeepInactive || (now - At(inactive[i])).TotalDays > InactiveDays) drop.Add(inactive[i]);
            var keep = all.Where(e => !drop.Contains(e)).ToList();
            // hard cap: oldest first, in this order of kinds
            Func<JsonObject, int> rank = e =>
            {
                if (!IsActive(e)) return 0;
                switch (e.Str("kind"))
                {
                    case "outcome": return 1;
                    case "attempt": return 2;
                    case "threshold": return 3;
                    case "camera_check": return 4;
                    default: return 9;   // requirements, preferences, decisions, open questions: never
                }
            };
            while (keep.Count > MaxEntries || Json.Write(Json.Obj("entries", keep.Cast<object>().ToList()), true).Length > MaxBytes)
            {
                var victim = keep.Where(e => rank(e) < 9).OrderBy(rank).ThenBy(At).FirstOrDefault();
                if (victim == null) break;
                keep.Remove(victim);
            }
            int removed = all.Count - keep.Count;
            if (removed > 0) doc["entries"] = keep.Cast<object>().ToList();
            return removed;
        }

        // ---------------------------------------------------------------- reading

        /// <summary>One entry in a few words: "processing_budget_ms 100 ms", "Setting_MinScore 40 (why ...)", or its text.</summary>
        public static string Describe(JsonObject e, int max)
        {
            var key = e.Str("key");
            var v = Show(e["value"]);
            string s;
            if (key != null && v.Length > 0) s = key + " " + v + (e.Str("unit") != null ? " " + e.Str("unit") : "");
            else s = e.Str("text") ?? key ?? "";
            if (e.Str("why") != null && s.Length < max - 20) s += " (" + e.Str("why") + ")";
            return Clip(s, max);
        }

        /// <summary>
        /// At most 700 characters: active requirements and preferences, the latest decision per parameter, the latest
        /// outcome per job, then the counts of open questions and camera checks.
        /// </summary>
        public static string Digest(JsonObject doc)
        {
            var active = Entries(doc).Where(IsActive).ToList();
            if (active.Count == 0) return "Project memory: empty.";
            var head = "Project memory (" + active.Count + " active): ";
            var user = active.Where(e => e.Str("kind") == "requirement" || e.Str("kind") == "preference").Select(e => Describe(e, 70)).ToList();
            var decisions = active.Where(e => e.Str("kind") == "decision").GroupBy(e => (e.Str("job") ?? "") + "|" + (e.Str("param") ?? e.Str("key") ?? e.Str("id")))
                                  .Select(g => g.OrderByDescending(At).First()).Select(e => Describe(e, 70)).ToList();
            var outcomes = active.Where(e => e.Str("kind") == "outcome").GroupBy(e => e.Str("job") ?? "")
                                 .Select(g => g.OrderByDescending(At).First()).Select(e => (e.Str("job") != null ? e.Str("job") + ": " : "") + Clip(e.Str("text") ?? "", 80)).ToList();
            int q = active.Count(e => e.Str("kind") == "question"), c = active.Count(e => e.Str("kind") == "camera_check");
            // the open counts always fit; the other parts share what is left, in this order
            var open = q + c > 0 ? " Open: " + q + " question(s), " + c + " camera check(s)." : "";
            int room = DigestLimit - head.Length - open.Length;
            var parts = new List<string>();
            foreach (var part in new[] { Part("User: ", user), Part("Decisions: ", decisions), Part("Outcome: ", outcomes) })
            {
                if (part == null || room < 20) continue;
                var s = Clip(part, Math.Min(part.Length, room - (parts.Count > 0 ? 1 : 0)));
                parts.Add(s);
                room -= s.Length + (parts.Count > 1 ? 1 : 0);
            }
            return head + string.Join(" ", parts.ToArray()) + open;
        }

        static string Part(string label, List<string> items)
        {
            return items.Count == 0 ? null : label + string.Join("; ", items.ToArray()) + ".";
        }

        /// <summary>"Project memory: 9 entries, 1 open question (job_memory read)" for the quick_start check.</summary>
        public static string Headline(string project)
        {
            var path = PathFor(project);
            if (path == null || !File.Exists(path)) return "Project memory: none yet (job_memory remember).";
            var active = Entries(Load(path)).Where(IsActive).ToList();
            int q = active.Count(e => e.Str("kind") == "question"), c = active.Count(e => e.Str("kind") == "camera_check");
            return "Project memory: " + active.Count + " entries" + (q > 0 ? ", " + q + " open question(s)" : "") + (c > 0 ? ", " + c + " camera check(s)" : "") + " (job_memory read).";
        }

        /// <summary>{count, open, recent[2]} of a memory file: active entries, open questions and camera checks, and the
        /// two newest active entries in a few words. job_memory read and the dashboard share it.</summary>
        public static JsonObject Summary(JsonObject doc)
        {
            var active = Entries(doc).Where(IsActive).ToList();
            return Json.Obj("count", active.Count, "open", active.Count(e => Status(e) == "open"),
                            "recent", active.Skip(Math.Max(0, active.Count - 2)).Select(e => (object)Describe(e, 80)).ToList());
        }

        // the dashboard polls: the summary is rebuilt only when the file changed on disk
        static string _summaryKey;
        static JsonObject _summary;

        /// <summary>The project's memory summary for the Quick Start dashboard; null when the project has no memory file.</summary>
        public static JsonObject Summary(string project)
        {
            var path = PathFor(project);
            if (path == null) return null;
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
                if (key != _summaryKey || _summary == null) { _summary = Summary(Load(path)); _summaryKey = key; }
                return (JsonObject)Json.Parse(Json.Write(_summary));
            }
        }

        /// <summary>A number the user gave, e.g. processing_budget_ms; null when there is none.</summary>
        public static double? UserNumber(JsonObject doc, string key)
        {
            var e = Entries(doc).Where(x => IsActive(x) && Family(x.Str("kind")) == "user" && x.Str("key") == key).OrderByDescending(At).FirstOrDefault();
            if (e == null) return null;
            double d = Json.AsDouble(e["value"], double.NaN);
            return double.IsNaN(d) ? (double?)null : d;
        }

        /// <summary>The application type of the project's latest plan ("orientation"), for routing a resumed project.</summary>
        public static string ApplicationType(JsonObject doc)
        {
            return ApplicationType(doc, null);
        }

        /// <summary>The application type of this job's latest plan (another job in the project may have another type).</summary>
        public static string ApplicationType(JsonObject doc, string job)
        {
            var e = Entries(doc).Where(x => IsActive(x) && x.Str("kind") == "decision" && x.Str("key") == "application_type" && ForJob(x, job)).OrderByDescending(At).FirstOrDefault();
            var v = e == null ? null : Show(e["value"]);
            return string.IsNullOrEmpty(v) ? null : v.Split('/')[0].Trim();
        }

        /// <summary>The approvals the user wants to give (preference "approvals"), or null.</summary>
        public static List<string> Approvals(JsonObject doc)
        {
            var e = Entries(doc).Where(x => IsActive(x) && Family(x.Str("kind")) == "user" && x.Str("key") == "approvals").OrderByDescending(At).FirstOrDefault();
            if (e == null) return null;
            var list = e["value"] as List<object>;
            if (list != null) return list.Select(Json.AsString).Where(x => !string.IsNullOrEmpty(x)).ToList();
            var s = Json.AsString(e["value"]) ?? "";
            return s.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        }

        /// <summary>The entries a plan step needs in its brief (design: requirements, thresholds and the last attempts;
        /// evaluate: the budget; document: the user's requirements, questions and camera checks).</summary>
        public static List<string> ForNode(JsonObject doc, string node, string job)
        {
            var active = Entries(doc).Where(IsActive).ToList();
            var list = new List<JsonObject>();
            switch (node)
            {
                case "design":
                case "refine":
                    list.AddRange(active.Where(e => e.Str("kind") == "requirement"));
                    list.AddRange(active.Where(e => e.Str("kind") == "threshold" && (job == null || e.Str("job") == job)).OrderByDescending(At).Take(1));
                    list.AddRange(active.Where(e => e.Str("kind") == "attempt" && (job == null || e.Str("job") == job)).OrderByDescending(At).Take(2));
                    list.AddRange(active.Where(e => e.Str("kind") == "decision" && e.Str("param") != null && ForJob(e, job)));
                    break;
                case "evaluate":
                case "train_run":
                    list.AddRange(active.Where(e => e.Str("key") == "processing_budget_ms" || e.Str("key") == "line_rate_ppm"));
                    break;
                case "document":
                case "accept":
                    list.AddRange(active.Where(e => e.Str("source") == "user"));
                    list.AddRange(active.Where(e => e.Str("kind") == "question" || e.Str("kind") == "camera_check"));
                    break;
                case "strategy":
                    list.AddRange(active.Where(e => e.Str("source") == "user"));
                    list.AddRange(active.Where(e => e.Str("kind") == "question"));
                    break;
            }
            return list.Distinct().Select(e => e.Str("id") + " " + Describe(e, 90)).ToList();
        }
    }

    /// <summary>Small file helpers shared by the plan and memory files.</summary>
    public static class Files
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string from, string to, int flags);
        private const int ReplaceExisting = 1;

        /// <summary>UTF-8 without BOM, written to a temp file first and renamed over the old one, so a reader never sees
        /// half a file. The rename (MoveFileEx) takes about 0.3 ms; File.Replace, the fallback, about 10 ms.</summary>
        public static void WriteAtomic(string path, string text)
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (!MoveFileEx(tmp, path, ReplaceExisting))
            {
                try
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                }
                catch (IOException)
                {
                    // some synced folders refuse both: copy over instead
                    File.Copy(tmp, path, true);
                    try { File.Delete(tmp); } catch (Exception) { }
                }
            }
            Remember(path, text);
        }

        // the text of the plan and memory files as last read or written, with the file's time and size: reading our own
        // write again would wait for the virus scanner (about 30 ms on a changed file), so it is taken from here
        sealed class Known
        {
            public long Ticks, Length;
            public string Text;
            public bool Same(FileInfo fi) { return fi.LastWriteTimeUtc.Ticks == Ticks && fi.Length == Length; }
        }

        static readonly Dictionary<string, Known> Recent = new Dictionary<string, Known>(StringComparer.OrdinalIgnoreCase);

        static void Remember(string path, string text)
        {
            try
            {
                var fi = new FileInfo(path);
                lock (Recent) Recent[fi.FullName] = new Known { Ticks = fi.LastWriteTimeUtc.Ticks, Length = fi.Length, Text = text };
            }
            catch (Exception) { }
        }

        /// <summary>A UTF-8 text file (BOM removed), or null when it does not exist. Unchanged since the connector last
        /// read or wrote it: the remembered text, without opening the file.</summary>
        public static string ReadText(string path)
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) return null;
            Known hit;
            lock (Recent) if (Recent.TryGetValue(fi.FullName, out hit) && hit.Same(fi)) return hit.Text;
            long ticks = fi.LastWriteTimeUtc.Ticks, length = fi.Length;
            var text = Encoding.UTF8.GetString(File.ReadAllBytes(path));
            if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);
            fi.Refresh();
            if (fi.LastWriteTimeUtc.Ticks == ticks && fi.Length == length)
                lock (Recent) Recent[fi.FullName] = new Known { Ticks = ticks, Length = length, Text = text };
            return text;
        }
    }
}
