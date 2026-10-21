using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace IsvsMcp
{
    /// <summary>
    /// '--selftest dashboard': the side pane's page and the Stop button, on stand-in tasks that never touch Vision Suite.
    /// The page and its /call answers, the guards (Host, header, panel tools only), a stop that ends a task at its next
    /// step, a stop that has to abort a task stuck in a long wait, the one refusal Claude's next call gets, and the plain
    /// dashboard notes.
    /// </summary>
    public static class DashboardSelfTest
    {
        private static int _n;
        private static readonly List<string> Fails = new List<string>();

        private static void Check(bool ok, string what)
        {
            _n++;
            Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
            if (!ok) Fails.Add(what);
        }

        public static int Run(Toolbox tb)
        {
            var server = new McpServer();
            tb.Register(server);
            // stand-ins for a Vision Suite operation: one reports a step every 100 ms, one sits in a long wait
            server.Tools.Add(new ToolDef { Name = "selftest_steps", Title = "Steps", InputSchema = S.Object(S.Props()), Handler = a => Tasks.Run("selftest_steps", say =>
            {
                for (int i = 0; i < 300; i++) { say("step " + i); Thread.Sleep(100); }
                return new ToolResult().Text("finished");
            }) });
            server.Tools.Add(new ToolDef { Name = "selftest_stuck", Title = "Stuck", InputSchema = S.Object(S.Props()), Handler = a => Tasks.Run("selftest_stuck", say =>
            {
                say("waiting for Vision Suite");
                Thread.Sleep(30000);
                return new ToolResult().Text("finished");
            }) });
            server.Tools.Add(new ToolDef { Name = "selftest_quick", Title = "Quick", InputSchema = S.Object(S.Props()), Handler = a => new ToolResult().Text("ran") });
            // Vision Suite as the tasks see it: a stand-in the test opens and closes (never the real one)
            bool vsOpen = true;
            Tasks.VisionSuiteOpen = () => vsOpen;
            Tasks.VisionSuiteWindowOpen = () => vsOpen;
            Tasks.CurrentJobFile = () => null;
            // one whose own next Vision Suite call fails because Vision Suite is gone, one that fails with it still open
            server.Tools.Add(new ToolDef { Name = "selftest_editor_gone", Title = "Editor gone", InputSchema = S.Object(S.Props()), Handler = a => Tasks.Run("selftest_editor_gone", say =>
            {
                say("collecting frame 1 of 17");
                Thread.Sleep(1200);   // (the watcher has seen Vision Suite open)
                vsOpen = false;
                throw new ToolException("The Vision Suite spreadsheet editor is not open. Open the emulator or camera in Vision Suite first.");
            }) });
            server.Tools.Add(new ToolDef { Name = "selftest_refused", Title = "Refused", InputSchema = S.Object(S.Props()), Handler = a => Tasks.Run("selftest_refused", say =>
            {
                say("pasting");
                Thread.Sleep(1200);
                throw new ToolException("Vision Suite refused the paste.");
            }) });
            Tasks.WaitAtMost(20000);
            Dashboard.Start(server);
            Check(Dashboard.Url != null, "the dashboard page has a port: " + Dashboard.Url);
            if (Dashboard.Url == null) return Done();
            var hostPort = Dashboard.Url.Substring("http://".Length).TrimEnd('/');

            // ---- the page and its guards
            var page = Http("GET", "/", hostPort, null, false);
            Check(page.Key == 200 && page.Value.Contains("name=\"isvs-pane\"") && page.Value.Contains("id=\"stopBtn\""), "GET / serves the dashboard marked for the side pane, with the Stop button");
            Check(Http("GET", "/", "evil.example:" + hostPort.Split(':')[1], null, false).Key == 421, "another Host name is refused (DNS rebinding)");
            Check(Http("POST", "/call", hostPort, "{\"name\":\"session_status\",\"arguments\":{}}", false).Key == 403, "a call without the dashboard header is refused (another site's page)");
            var claudeTool = Http("POST", "/call", hostPort, "{\"name\":\"import_to_vision_suite\",\"arguments\":{\"dry_run\":true}}", true);
            Check(claudeTool.Key == 200 && claudeTool.Value.Contains("Not a dashboard call"), "Claude's tools cannot be called from the page");
            // the approach card's Agree / Tweak / Comment: a page call, answered on the panels' own thread (no plan here, so it says so)
            var answer = Http("POST", "/call", hostPort, "{\"name\":\"" + Plans.FeedbackTool + "\",\"arguments\":{\"answer\":\"agree\"}}", true);
            Check(answer.Key == 200 && !answer.Value.Contains("Not a dashboard call") && (answer.Value.Contains("no plan") || answer.Value.Contains("No project is chosen")), "the approach card's answer reaches the plan from the page: " + Short(answer.Value));
            Check(McpServer.IsFast(Json.Obj("jsonrpc", "2.0", "method", "tools/call", "params", Json.Obj("name", Plans.FeedbackTool))),
                  "and from the chat panel it is answered beside Claude's call, never behind it");
            var status = Http("POST", "/call", hostPort, "{\"name\":\"session_status\",\"arguments\":{}}", true);
            var sc = Structured(status.Value);
            Check(sc != null && sc["rev"] != null && sc.Str("dashboardUrl") == Dashboard.Url, "session_status answers through the page, with the dashboard address");

            // ---- Stop ends a task at its next step, at once for Claude's waiting call
            var steps = CallAsync(server, "selftest_steps");
            Check(WaitFor(() => Tasks.Current != null && Tasks.Current.Tool == "selftest_steps" && Tasks.Current.Step.StartsWith("step "), 5000), "the stand-in task runs and reports steps");
            var first = Tasks.Current;
            var sw = Stopwatch.StartNew();
            var stop = Http("POST", "/call", hostPort, "{\"name\":\"stop_task\",\"arguments\":{}}", true);
            Check(stop.Key == 200 && stop.Value.Contains("Stopped "), "the page's Stop answers: " + Short(stop.Value));
            Check(steps.Join(2000), "Claude's waiting call returns right after Stop");
            var ms = sw.ElapsedMilliseconds;
            Check(ms < 1000, "within a second (" + ms + " ms)");
            Check(Text(steps.Result).StartsWith("STOPPED: the user pressed Stop in the dashboard") && steps.Result.Bool("isError"), "it returns STOPPED to Claude: " + Short(Text(steps.Result)));
            var row = LastRow("selftest_steps");
            Check(row != null && row.Str("state") == "stopped" && (row.Str("note") ?? "").StartsWith("Stopped by you at "), "its row in the stream is stopped at once");
            Check(WaitFor(() => first.Worker == null || !first.Worker.IsAlive, 1000), "the work ended at its next step, before the abort grace");
            Check(WaitFor(() => { var s = Session.LastStop(); return s != null && s.Bool("released"); }, 3000), "the dashboard says Vision Suite is free again");
            var after = CallSync(server, "selftest_quick");
            Check(Text(after) == "ran", "the stop reached Claude through its wait: the next call runs");

            // ---- Stop aborts a task that sits in a long Vision Suite wait; nothing new starts until it let go
            var stuck = CallAsync(server, "selftest_stuck");
            // (wait for it to be inside its long wait: a Stop before its first step report would end it right there, cooperatively)
            Check(WaitFor(() => Tasks.Current != null && Tasks.Current.Tool == "selftest_stuck" && Tasks.Current.Step == "waiting for Vision Suite", 5000),
                  "the stuck stand-in runs and sits in its long wait");
            var second = Tasks.Current;
            sw.Restart();
            Http("POST", "/call", hostPort, "{\"name\":\"stop_task\",\"arguments\":{}}", true);
            Check(stuck.Join(2000) && sw.ElapsedMilliseconds < 1000, "its waiting call returns at once too (" + sw.ElapsedMilliseconds + " ms)");
            var alive = second.Worker != null && second.Worker.IsAlive;
            Check(alive, "the stuck work is still in its wait right after Stop (the abort has a grace)");
            // (only then: otherwise this call would start a real stand-in task and hold the test up)
            var early = alive ? CallSync(server, "selftest_steps") : null;
            Check(Text(early).Contains("still letting go"), "a new Vision Suite task waits until the stopped one let go: " + Short(Text(early)));
            var aborted = WaitFor(() => second.Worker != null && !second.Worker.IsAlive, 5000);
            Check(aborted && sw.ElapsedMilliseconds >= 1000 && sw.ElapsedMilliseconds < 3000, "the stuck work is aborted after the grace (" + sw.ElapsedMilliseconds + " ms)");
            // (the refused call above is a newer step, so the banner itself has already given way to it)
            Check(WaitFor(() => Session.StopReleased, 3000), "and Vision Suite is marked free again");

            // ---- Stop between Claude's steps: the next call is refused once
            var idle = Http("POST", "/call", hostPort, "{\"name\":\"stop_task\",\"arguments\":{}}", true);
            Check(idle.Value.Contains("next step is refused"), "Stop with nothing running: " + Short(idle.Value));
            var refused = CallSync(server, "selftest_quick");
            Check(Text(refused).StartsWith("STOPPED: the user pressed Stop") && refused.Bool("isError"), "Claude's next call is refused with STOPPED");
            Check(Text(CallSync(server, "selftest_quick")) == "ran", "once: the call after it runs");
            var marker = Session.Recent(60).OfType<JsonObject>().LastOrDefault(r => r.Str("label") == "You pressed Stop");
            Check(marker != null && marker.Str("state") == "stopped", "the stream shows the Stop as a row of its own");
            var shown = Structured(Http("POST", "/call", hostPort, "{\"name\":\"session_status\",\"arguments\":{}}", true).Value);
            Check(shown == null || shown["stop"] == null, "a step after the Stop clears the stopped banner");

            // ---- the user closes Vision Suite under a running task: their stop, like the Stop button
            var closing = CallAsync(server, "selftest_steps");
            Check(WaitFor(() => Tasks.Current != null && Tasks.Current.Tool == "selftest_steps" && Tasks.Current.SawVisionSuite, 5000),
                  "a task runs with Vision Suite open");
            var third = Tasks.Current;
            sw.Restart();
            vsOpen = false;
            Check(closing.Join(4000), "Claude's waiting call returns once Vision Suite is gone (" + sw.ElapsedMilliseconds + " ms)");
            Check(Text(closing.Result).StartsWith("STOPPED: Vision Suite was closed at ") && closing.Result.Bool("isError") && Text(closing.Result).Contains("'"),
                  "it returns STOPPED, saying what was running: " + Short(Text(closing.Result)));
            row = LastRow("selftest_steps");
            Check(row != null && row.Str("state") == "stopped" && (row.Str("note") ?? "").StartsWith("Vision Suite was closed at "), "its row says Vision Suite was closed");
            var lastStop = Session.LastStop();
            Check(lastStop != null && lastStop.Bool("closed"), "the banner knows it was closed, not the Stop button");
            Check(WaitFor(() => third.Worker == null || !third.Worker.IsAlive, 2000), "the work ended at its next step");
            vsOpen = true;
            Check(Text(CallSync(server, "selftest_quick")) == "ran", "the stop reached Claude through its wait: the next call runs");

            // ---- the work's own error comes first ("the editor is not open"): still the user's stop, not that error
            sw.Restart();
            var gone = CallSync(server, "selftest_editor_gone");
            Check(Text(gone).StartsWith("STOPPED: Vision Suite was closed at ") && Text(gone).Contains("collecting frame 1 of 17"),
                  "a Vision Suite call failing because it was closed returns STOPPED with the step: " + Short(Text(gone)));
            Check(sw.ElapsedMilliseconds < 3000, "without waiting for the watcher (" + sw.ElapsedMilliseconds + " ms)");
            vsOpen = true;
            Check(Text(CallSync(server, "selftest_quick")) == "ran", "and the call after it runs");

            // ---- an ordinary error with Vision Suite open stays that error, at once
            sw.Restart();
            var refusedPaste = CallSync(server, "selftest_refused");
            Check(Text(refusedPaste) == "Vision Suite refused the paste." && sw.ElapsedMilliseconds < 2500,
                  "an error with Vision Suite still open is reported as it is (" + sw.ElapsedMilliseconds + " ms): " + Short(Text(refusedPaste)));

            // ---- dashboard notes in the user's words
            Check(Session.Plain("Vision Suite is busy with 'x' (task-1, 3 s, now: y). Call wait_for_task with task_id \"task-1\" first.") == "Vision Suite is busy with 'x' (task-1, 3 s, now: y).",
                  "a note leaves out what is addressed to Claude");
            Check(Session.Plain("Pasted 412 cells\nSTOPPED: Vision Suite refused the paste.\nPlan: refine 1/5 (job_plan for the brief)") == "Vision Suite refused the paste.",
                  "a note is the STOPPED reason, never the Plan line");
            return Done();
        }

        private static int Done()
        {
            Console.WriteLine("dashboard selftest: " + (_n - Fails.Count) + " ok, " + Fails.Count + " failed");
            return Fails.Count == 0 ? 0 : 1;
        }

        private sealed class Pending
        {
            public Thread Thread;
            public JsonObject Result;
            public bool Join(int ms) { return Thread.Join(ms); }
        }

        private static Pending CallAsync(McpServer server, string tool)
        {
            var p = new Pending();
            p.Thread = new Thread(() => { p.Result = CallSync(server, tool); });
            p.Thread.IsBackground = true;
            p.Thread.Start();
            return p;
        }

        private static JsonObject CallSync(McpServer server, string tool)
        {
            var resp = server.Handle(Json.Obj("jsonrpc", "2.0", "id", 1, "method", "tools/call", "params", Json.Obj("name", tool, "arguments", new JsonObject())));
            return resp == null ? null : resp.Obj("result");
        }

        private static string Text(JsonObject result)
        {
            if (result == null) return "";
            var c = result.Arr("content");
            return c == null ? "" : string.Join("\n", c.OfType<JsonObject>().Select(x => x.Str("text")).Where(x => x != null).ToArray());
        }

        private static JsonObject Structured(string body)
        {
            try { var o = Json.Parse(body) as JsonObject; return o == null ? null : o.Obj("structuredContent"); }
            catch (Exception) { return null; }
        }

        private static JsonObject LastRow(string tool)
        {
            var label = char.ToUpper(tool[0]) + tool.Substring(1).Replace('_', ' ');
            return Session.Recent(60).OfType<JsonObject>().LastOrDefault(r => r.Str("label") == label);
        }

        private static bool WaitFor(Func<bool> done, int ms)
        {
            var sw = Stopwatch.StartNew();
            while (!done()) { if (sw.ElapsedMilliseconds > ms) return false; Thread.Sleep(20); }
            return true;
        }

        private static string Short(string s) { s = (s ?? "").Replace("\n", " "); return s.Length > 110 ? s.Substring(0, 110) + "..." : s; }

        /// <summary>One raw HTTP/1.1 request to the dashboard (status code, body).</summary>
        private static KeyValuePair<int, string> Http(string method, string path, string host, string body, bool mark)
        {
            var port = int.Parse(Dashboard.Url.Substring(Dashboard.Url.LastIndexOf(':') + 1).TrimEnd('/'));
            using (var c = new TcpClient("127.0.0.1", port))
            {
                var s = c.GetStream();
                var data = Encoding.UTF8.GetBytes(body ?? "");
                var head = method + " " + path + " HTTP/1.1\r\nHost: " + host + "\r\nConnection: close\r\n" + (mark ? "X-Isvs-Dashboard: 1\r\n" : "") +
                           (body != null ? "Content-Type: application/json\r\nContent-Length: " + data.Length + "\r\n" : "") + "\r\n";
                var h = Encoding.ASCII.GetBytes(head);
                s.Write(h, 0, h.Length);
                if (data.Length > 0) s.Write(data, 0, data.Length);
                var ms = new MemoryStream();
                s.CopyTo(ms);
                var text = Encoding.UTF8.GetString(ms.ToArray());
                int code;
                int.TryParse(text.Length > 12 ? text.Substring(9, 3) : "0", out code);
                int split = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                return new KeyValuePair<int, string>(code, split < 0 ? "" : text.Substring(split + 4));
            }
        }
    }
}
