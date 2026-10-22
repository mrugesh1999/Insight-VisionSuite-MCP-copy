using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace IsvsMcp
{
    /// <summary>
    /// '--selftest waits': a long Vision Suite task against a client that gives up on a call 60 s after sending it and
    /// then restarts the connector, losing the running task (Claude's desktop app, its Code tab included). Stand-in tasks
    /// that never touch Vision Suite go through the connector's real request loop (McpServer.Run) with a reader and
    /// writer of the test's own, at the real times scaled down: 3 s per call for the real 40 s, a client that gives up at
    /// 4.5 s for the real 60 s. Two wait_for_task calls sent together, a wait sent behind a slow call, a call queued too
    /// long, cancellations, and the task's result collected at the end; then the dashboard's Stop and a closed Vision
    /// Suite (a stand-in) reaching Claude through a wait on its own thread, once.
    /// </summary>
    public static class WaitSelfTest
    {
        // the real 40 s per call, 45 s queued before a call is not started and 60 s before the client gives up, scaled down
        const int Budget = 3000, GiveUpMs = 4500, SlowMs = 3900;

        private static int _n;
        private static readonly List<string> Fails = new List<string>();
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static Feed _feed;
        private static Sink _sink;
        private static readonly Dictionary<string, long> Sent = new Dictionary<string, long>();
        private static readonly List<Reply> Replies = new List<Reply>();
        private static int _quickRuns;
        private static volatile bool _vsOpen = true;

        private static void Check(bool ok, string what)
        {
            _n++;
            Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
            if (!ok) Fails.Add(what);
        }

        public static int Run(Toolbox tb)
        {
            Environment.SetEnvironmentVariable("ISVS_MCP_TOOL_WAIT_SECONDS", null);
            var server = new McpServer();
            tb.Register(server);
            // stand-ins: a build that does 0.3 s of its own work, then reports a step every 100 ms for 18 s; a slow call that
            // keeps the queue busy; a quick call that counts its runs
            server.Tools.Add(new ToolDef { Name = "selftest_build", Title = "Build", InputSchema = S.Object(S.Props()), Handler = a =>
            {
                Thread.Sleep(300);
                return Tasks.Run("selftest_build", say =>
                {
                    for (int i = 0; i < 180; i++) { say("step " + i); Thread.Sleep(100); }
                    return new ToolResult().Text("built");
                });
            } });
            server.Tools.Add(new ToolDef { Name = "selftest_slow", Title = "Slow", InputSchema = S.Object(S.Props()), Handler = a => { Thread.Sleep(SlowMs); return new ToolResult().Text("slow done"); } });
            server.Tools.Add(new ToolDef { Name = "selftest_quick", Title = "Quick", InputSchema = S.Object(S.Props()), Handler = a => { Interlocked.Increment(ref _quickRuns); return new ToolResult().Text("ran"); } });
            // Vision Suite as the tasks' watcher sees it: a stand-in the test closes (never the real one)
            _vsOpen = true;
            Tasks.VisionSuiteOpen = () => _vsOpen;
            Tasks.VisionSuiteWindowOpen = () => _vsOpen;
            Tasks.CurrentJobFile = () => null;

            // ---- the real times, by client
            McpServer.ClientName = "local-agent-mode-insight-vision-suite";
            Tasks.WaitAsClientAllows();
            Check(!Tasks.ClientWaitsLong && Tasks.WaitMs == 40000, "the Code tab (local-agent-mode-...) gets 40 s per call: " + Tasks.WaitMs + " ms");
            Check(Tasks.WaitLeftMs(60 * 1000L) == 40000 && Tasks.WaitLeftMs(20 * 1000L) == 20000, "wait_seconds 60 is capped at 40 s, 20 stays 20");
            Check(Tasks.TooLateMs == 45000, "a call still queued after 45 s is not started (the app gives up at 60 s): " + Tasks.TooLateMs + " ms");
            McpServer.ClientName = "claude-ai";
            Check(!Tasks.ClientWaitsLong && Tasks.WaitMs == 40000, "the desktop app's chats (claude-ai) get 40 s too");
            McpServer.ClientName = "claude-code";
            Check(Tasks.ClientWaitsLong && Tasks.WaitMs == 540000, "Claude Code in a terminal still waits up to 9 minutes");

            // ---- the client: Claude's Code tab, through the connector's request loop
            _feed = new Feed();
            _sink = new Sink();
            var loop = new Thread(() => server.Run(_feed, _sink));
            loop.IsBackground = true;
            loop.Start();
            Send(Json.Obj("jsonrpc", "2.0", "id", "init", "method", "initialize", "params", Json.Obj("protocolVersion", "2025-06-18",
                 "clientInfo", Json.Obj("name", "local-agent-mode-insight-vision-suite", "version", "1.0.0"), "capabilities", new JsonObject())), "init");
            var init = Await("init", 5000);
            Check(init != null && McpServer.ClientName == "local-agent-mode-insight-vision-suite", "the Code tab connects as " + McpServer.ClientName);
            Tasks.WaitAtMost(Budget);

            // ---- a build hands back its task id within the budget, its own work before the wait included
            Call("b1", "selftest_build", null, null);
            var b1 = Await("b1", GiveUpMs + 3000);
            var task = b1 == null || b1.Structured == null ? null : b1.Structured.Obj("task");
            var taskId = task == null ? null : task.Str("id");
            Check(taskId != null && b1.Text.StartsWith("Still working on selftest_build"), "the build hands back its task id: " + taskId);
            Check(b1 != null && b1.Ms < Budget + 300, "after " + (b1 == null ? -1 : b1.Ms) + " ms: the 0.3 s before its wait counts (not " + (Budget + 300) + ")");
            if (taskId == null) return Done(loop);

            // ---- two waits sent together, as Claude did (wait_seconds 40 and 60): each answers before the client gives up
            Call("w1", "wait_for_task", Json.Obj("task_id", taskId, "wait_seconds", 40), "p1");
            Call("w2", "wait_for_task", Json.Obj("task_id", taskId, "wait_seconds", 60), "p2");
            var w1 = Await("w1", GiveUpMs + 3000);
            var w2 = Await("w2", GiveUpMs + 3000);
            Check(w1 != null && w2 != null && w1.Ms < GiveUpMs && w2.Ms < GiveUpMs,
                  "two waits sent together each answer before the client gives up at " + GiveUpMs + " ms: " + Ms(w1) + " and " + Ms(w2) + " ms");
            if (w1 != null && w2 != null)
            {
                var second = w1.Ms <= w2.Ms ? w1 : w2;
                var first = second == w1 ? w2 : w1;
                Check(second.Ms < 1000 && second.Text.Contains("Another call is already waiting") && second.Structured != null && second.Structured.Obj("task").Bool("another_wait"),
                      "the second answers at once (" + second.Ms + " ms) with the progress: " + Short(second.Text));
                Check(first.Text.StartsWith("Still working") && first.Ms >= Budget - 300, "the first waits " + first.Ms + " ms (wait_seconds capped to the budget)");
                Check(ProgressCount(first.Id == "w1" ? "p1" : "p2") >= 1, "the waiting call gets progress notifications (" + ProgressCount(first.Id == "w1" ? "p1" : "p2") + ")");
            }

            // ---- a wait sent behind a slow call does not queue behind it
            Call("s1", "selftest_slow", null, null);
            Call("w3", "wait_for_task", Json.Obj("task_id", taskId), null);
            var w3 = Await("w3", GiveUpMs + 3000);
            var s1 = Await("s1", GiveUpMs + 3000);
            Check(w3 != null && s1 != null && w3.Text.StartsWith("Still working") && w3.Ms < s1.Ms && w3.Ms < GiveUpMs,
                  "a wait sent behind a " + SlowMs + " ms call answers after " + Ms(w3) + " ms, on its own (queued it would take " + (SlowMs + Budget) + ")");

            // ---- a call queued too long is not started; a queued call the client cancelled is not run
            Call("s2", "selftest_slow", null, null);
            Call("q1", "selftest_quick", null, null);
            Call("q2", "selftest_quick", null, null);
            Thread.Sleep(200);
            Cancel("q1");
            var q2 = Await("q2", GiveUpMs + 3000);
            Check(q2 != null && q2.IsError && q2.Text.StartsWith("Not started: selftest_quick waited") && q2.Ms < GiveUpMs,
                  "a call queued " + Ms(q2) + " ms behind a slow one is not started, and says so before the client gives up: " + Short(q2 == null ? "" : q2.Text));
            Check(Await("q1", 500) == null, "a queued call the client cancelled gets no answer");
            Check(_quickRuns == 0, "neither of them ran");
            Call("q3", "selftest_quick", null, null);
            var q3 = Await("q3", 3000);
            Check(q3 != null && q3.Text == "ran" && _quickRuns == 1, "called again, it runs");

            // ---- the client cancels a wait (its own timeout): it answers at once, the task keeps running
            Call("w4", "wait_for_task", Json.Obj("task_id", taskId), null);
            Thread.Sleep(300);
            var cancelAt = Clock.ElapsedMilliseconds;
            Cancel("w4");
            var w4 = Await("w4", 3000);
            Check(w4 != null && w4.Text.StartsWith("Still working") && w4.At - cancelAt < 500, "a cancelled wait answers " + (w4 == null ? -1 : w4.At - cancelAt) + " ms after the cancel");

            // ---- the task survives: its result comes through wait_for_task
            string result = null;
            int waits = 0;
            var until = Clock.ElapsedMilliseconds + 30000;
            while (Clock.ElapsedMilliseconds < until)
            {
                var id = "w5-" + (++waits);
                Call(id, "wait_for_task", Json.Obj("task_id", taskId), null);
                var r = Await(id, GiveUpMs + 3000);
                if (r == null) break;
                if (!r.Text.StartsWith("Still working")) { result = r.Text; break; }
            }
            Check(result != null && result.StartsWith("built"), "the task survived and its result came through wait_for_task (" + waits + " more waits): " + Short(result));

            // ---- the dashboard's Stop reaches Claude through a wait on its own thread, once: the call after it runs
            Call("b2", "selftest_build", null, null);
            var id2 = TaskId(Await("b2", GiveUpMs + 3000));
            Check(id2 != null, "a second build hands back its task id: " + id2);
            if (id2 != null)
            {
                Call("w6", "wait_for_task", Json.Obj("task_id", id2), null);
                Call("w7", "wait_for_task", Json.Obj("task_id", id2), null);
                Thread.Sleep(300);
                var stopAt = Clock.ElapsedMilliseconds;
                Call("stop1", "stop_task", null, null);
                var w6 = Await("w6", GiveUpMs + 3000);
                var w7 = Await("w7", GiveUpMs + 3000);
                var stop1 = Await("stop1", 3000);
                Check(stop1 != null && stop1.Text.StartsWith("Stopped "), "the Stop answers beside the waits: " + Short(stop1 == null ? "" : stop1.Text));
                var stopped = new[] { w6, w7 }.Where(r => r != null && r.IsError && r.Text.StartsWith("STOPPED: the user pressed Stop")).ToList();
                var other = new[] { w6, w7 }.FirstOrDefault(r => r != null && !stopped.Contains(r));
                Check(stopped.Count == 1 && stopped[0].At - stopAt < 1000,
                      "the waiting call returns STOPPED " + (stopped.Count == 1 ? (stopped[0].At - stopAt) + " ms after the Stop" : "(" + stopped.Count + " of the two waits)"));
                Check(other != null && other.Text.Contains("Another call is already waiting"), "the other wait had answered at once: " + Short(other == null ? "" : other.Text));
                var runs = _quickRuns;
                Call("q4", "selftest_quick", null, null);
                var q4 = Await("q4", 3000);
                Check(q4 != null && q4.Text == "ran" && _quickRuns == runs + 1, "the stop went to Claude with the wait, so the next call runs: " + Short(q4 == null ? "" : q4.Text));
                // (a new build waits until the stopped one let go of Vision Suite)
                Check(Until(() => Session.StopReleased, 3000), "the stopped build let go");
            }

            // ---- closing Vision Suite reaches Claude the same way
            Call("b3", "selftest_build", null, null);
            var id3 = TaskId(Await("b3", GiveUpMs + 3000));
            Check(id3 != null, "a third build hands back its task id: " + id3);
            if (id3 != null)
            {
                Call("w8", "wait_for_task", Json.Obj("task_id", id3), null);
                Thread.Sleep(100);
                var closedAt = Clock.ElapsedMilliseconds;
                _vsOpen = false;
                // the watcher looks every second and ends the task on its second look that finds Vision Suite gone
                Reply closed = null;
                for (int i = 0; i < 3 && (closed == null || closed.Text.StartsWith("Still working")); i++)
                {
                    var id = i == 0 ? "w8" : "w8-" + i;
                    if (i > 0) Call(id, "wait_for_task", Json.Obj("task_id", id3), null);
                    closed = Await(id, GiveUpMs + 3000);
                }
                Check(closed != null && closed.IsError && closed.Text.StartsWith("STOPPED: Vision Suite was closed at ") && closed.At - closedAt < 3000,
                      "a wait returns STOPPED " + (closed == null ? "(no answer)" : (closed.At - closedAt) + " ms after Vision Suite closed") + ": " + Short(closed == null ? "" : closed.Text));
                _vsOpen = true;
                var runs = _quickRuns;
                Call("q5", "selftest_quick", null, null);
                var q5 = Await("q5", 3000);
                Check(q5 != null && q5.Text == "ran" && _quickRuns == runs + 1, "and the call after it runs: " + Short(q5 == null ? "" : q5.Text));
            }

            List<Reply> all;
            lock (Replies) all = Replies.ToList();
            var longest = all.OrderByDescending(r => r.Ms).FirstOrDefault();
            Check(all.All(r => r.Ms < GiveUpMs), "no call outlasted the client's " + GiveUpMs + " ms: " + all.Count + " calls, the longest " +
                  (longest == null ? "none" : longest.Id + " " + longest.Ms + " ms"));
            Check(!all.Any(r => r.Text.Contains("Unknown task_id")), "the task id was known to every wait");
            return Done(loop);
        }

        private static int Done(Thread loop)
        {
            if (_feed != null) _feed.Lines.CompleteAdding();
            if (loop != null) loop.Join(6000);
            Tasks.WaitForever();
            Console.WriteLine("wait selftest: " + (_n - Fails.Count) + " ok, " + Fails.Count + " failed");
            return Fails.Count == 0 ? 0 : 1;
        }

        // ---------------------------------------------------------------- the client's side of the pipes

        /// <summary>stdin of the connector: the lines the test sends.</summary>
        private sealed class Feed : TextReader
        {
            public readonly BlockingCollection<string> Lines = new BlockingCollection<string>();
            public override string ReadLine()
            {
                try { return Lines.Take(); }
                catch (InvalidOperationException) { return null; }
            }
        }

        /// <summary>stdout of the connector: every message it sends, with the time it arrived.</summary>
        private sealed class Sink : TextWriter
        {
            public readonly List<KeyValuePair<long, JsonObject>> Got = new List<KeyValuePair<long, JsonObject>>();
            public override Encoding Encoding { get { return Encoding.UTF8; } }
            public override void WriteLine(string value)
            {
                var o = Json.Parse(value) as JsonObject;
                lock (Got)
                {
                    Got.Add(new KeyValuePair<long, JsonObject>(Clock.ElapsedMilliseconds, o));
                    Monitor.PulseAll(Got);
                }
            }
        }

        private sealed class Reply
        {
            public string Id;
            public long At, Ms;
            public string Text;
            public bool IsError;
            public JsonObject Structured;
        }

        private static void Send(JsonObject msg, string id)
        {
            if (id != null) lock (Sent) Sent[id] = Clock.ElapsedMilliseconds;
            _feed.Lines.Add(Json.Write(msg));
        }

        private static void Call(string id, string tool, JsonObject args, string progressToken)
        {
            var p = Json.Obj("name", tool, "arguments", args ?? new JsonObject());
            if (progressToken != null) p["_meta"] = Json.Obj("progressToken", progressToken);
            Send(Json.Obj("jsonrpc", "2.0", "id", id, "method", "tools/call", "params", p), id);
        }

        private static void Cancel(string id)
        {
            Send(Json.Obj("jsonrpc", "2.0", "method", "notifications/cancelled", "params", Json.Obj("requestId", id, "reason", "SdkError: Request timed out")), null);
        }

        /// <summary>The answer to request <paramref name="id"/>, or null when none came within <paramref name="ms"/>.</summary>
        private static Reply Await(string id, int ms)
        {
            var until = Clock.ElapsedMilliseconds + ms;
            var key = Json.Write(id);
            lock (_sink.Got)
            {
                while (true)
                {
                    foreach (var kv in _sink.Got)
                    {
                        var o = kv.Value;
                        if (o == null || !o.Has("id") || o.Has("method") || Json.Write(o["id"]) != key) continue;
                        var res = o.Obj("result");
                        long sent;
                        lock (Sent) sent = Sent[id];
                        var r = new Reply { Id = id, At = kv.Key, Ms = kv.Key - sent, Structured = res == null ? null : res.Obj("structuredContent") };
                        r.IsError = res != null && res.Bool("isError");
                        var content = res == null ? null : res.Arr("content");
                        r.Text = content == null ? "" : string.Join("\n", content.OfType<JsonObject>().Select(c => c.Str("text")).Where(t => t != null).ToArray());
                        if (res != null && res.Has("content")) lock (Replies) if (!Replies.Any(x => x.Id == id)) Replies.Add(r);
                        return r;
                    }
                    var left = until - Clock.ElapsedMilliseconds;
                    if (left <= 0) return null;
                    Monitor.Wait(_sink.Got, (int)left);
                }
            }
        }

        private static int ProgressCount(string token)
        {
            lock (_sink.Got)
                return _sink.Got.Count(kv => kv.Value != null && kv.Value.Str("method") == "notifications/progress" &&
                                             kv.Value.Obj("params") != null && kv.Value.Obj("params").Str("progressToken") == token);
        }

        private static string Ms(Reply r) { return r == null ? "no answer" : r.Ms.ToString(); }

        /// <summary>The task id a long call handed back ("Still working on ..."), or null.</summary>
        private static string TaskId(Reply r)
        {
            var task = r == null || r.Structured == null ? null : r.Structured.Obj("task");
            return task == null || !r.Text.StartsWith("Still working") ? null : task.Str("id");
        }

        private static bool Until(Func<bool> done, int ms)
        {
            var until = Clock.ElapsedMilliseconds + ms;
            while (!done()) { if (Clock.ElapsedMilliseconds > until) return false; Thread.Sleep(20); }
            return true;
        }

        private static string Short(string s) { s = (s ?? "").Replace("\n", " "); return s.Length > 110 ? s.Substring(0, 110) + "..." : s; }
    }
}
