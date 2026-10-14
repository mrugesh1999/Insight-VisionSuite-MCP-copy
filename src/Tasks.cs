using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace IsvsMcp
{
    /// <summary>A Vision Suite operation running in the background (import, image runs, starting the emulator).</summary>
    public sealed class LongTask
    {
        public string Id;
        public string Tool;
        /// <summary>The arguments of the tool call that started the task, for the application plan.</summary>
        public JsonObject Args;
        /// <summary>The job folder and project when the task started: its result goes to that job's plan.</summary>
        public Plans.PlanTarget Plan;
        public readonly DateTime Started = DateTime.Now;
        public volatile string Step = "starting";
        public ToolResult Result;
        public readonly ManualResetEvent Done = new ManualResetEvent(false);
        public double Seconds { get { return (DateTime.Now - Started).TotalSeconds; } }
        public bool Finished { get { return Done.WaitOne(0); } }
    }

    /// <summary>
    /// Runs long Vision Suite work off the request thread. Some MCP clients give up on a tool call after about a
    /// minute (Claude Desktop does), while building or testing a job can take several. A long tool therefore waits
    /// up to <see cref="WaitMs"/> for its work; if the work is still going it returns a task id, and the model calls
    /// wait_for_task to collect the result. Progress notifications are sent while waiting. Only one Vision Suite
    /// operation runs at a time, because they all drive the same window.
    /// </summary>
    public static class Tasks
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, LongTask> All = new Dictionary<string, LongTask>(StringComparer.OrdinalIgnoreCase);
        private static LongTask _running;
        private static int _next;

        /// <summary>How long one tool call waits before handing back a task id. ISVS_MCP_TOOL_WAIT_SECONDS overrides;
        /// the command line (--call) waits until the work is done.</summary>
        public static int WaitMs
        {
            get
            {
                if (_waitOverride.HasValue) return _waitOverride.Value;
                int s;
                var env = Environment.GetEnvironmentVariable("ISVS_MCP_TOOL_WAIT_SECONDS");
                if (env != null && int.TryParse(env, out s) && s > 0) return s * 1000;
                // Claude Code waits for long tools; Claude Desktop and most other clients stop at ~60 s.
                return McpServer.ClientName.IndexOf("claude-code", StringComparison.OrdinalIgnoreCase) >= 0 ? 540000 : 45000;
            }
        }
        private static int? _waitOverride;
        public static void WaitForever() { _waitOverride = int.MaxValue; }
        /// <summary>Plan replay: a short wait, so a long task hands back its task id first.</summary>
        public static void WaitAtMost(int ms) { _waitOverride = Math.Max(1, ms); }

        public static LongTask Current { get { lock (Gate) return _running != null && !_running.Finished ? _running : null; } }

        static Plans.PlanTarget PlanTarget()
        {
            try { return Plans.Target(); }
            catch (Exception ex) { Log.Write("Plan target: " + ex.Message); return null; }
        }

        /// <summary>Starts <paramref name="work"/> in the background (one at a time) and waits for it as long as the
        /// client allows. <paramref name="work"/> receives a callback to report the current step.</summary>
        public static ToolResult Run(string tool, Func<Action<string>, ToolResult> work, bool exclusive = true)
        {
            LongTask t;
            lock (Gate)
            {
                if (exclusive && _running != null && !_running.Finished)
                    return ToolResult.Error("Vision Suite is busy with '" + _running.Tool + "' (task " + _running.Id + ", " + (int)_running.Seconds +
                                            " s, now: " + _running.Step + "). Call wait_for_task with task_id \"" + _running.Id + "\" first.");
                t = new LongTask { Id = "task-" + (++_next), Tool = tool, Args = McpServer.CurrentArgs, Plan = PlanTarget() };
                All[t.Id] = t;
                if (exclusive) _running = t;
                foreach (var old in All.Values.Where(x => x.Finished && (DateTime.Now - x.Started).TotalHours > 6).Select(x => x.Id).ToList()) All.Remove(old);
            }
            Session.TaskStarted(tool);
            var item = Session.CurrentItem;
            var th = new Thread(() =>
            {
                Session.CurrentItem = item;   // notes from the background work go to the tool call's row
                try { t.Result = work(s => { if (!string.IsNullOrEmpty(s)) { t.Step = s; Session.Touch(); } }); }
                catch (ToolException ex) { t.Result = ToolResult.Error(ex.Message); }
                catch (Exception ex)
                {
                    Log.Write(tool + " failed: " + ex);
                    t.Result = ToolResult.Error(tool + " failed: " + ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    if (t.Result == null) t.Result = ToolResult.Error(tool + " ended without a result.");
                    // the plan sees the result here, once, before wait_for_task can hand it out (with its Plan: line)
                    try { Plans.AfterTool(tool, t.Args, t.Result, t.Plan); }
                    catch (Exception ex) { Log.Write("Plan update after " + tool + " failed: " + ex.Message); }
                    t.Result.PlanObserved = true;
                    t.Done.Set();
                    Session.TaskFinished(tool, t.Result, t.Seconds);
                }
            });
            th.IsBackground = true;
            th.Name = tool;
            th.Start();
            return Wait(t, WaitMs);
        }

        /// <summary>Waits for a task (by id, or the latest one) and returns its result, or a progress note.</summary>
        public static ToolResult Wait(string id, int waitMs)
        {
            LongTask t;
            lock (Gate)
            {
                if (string.IsNullOrEmpty(id)) t = _running ?? All.Values.OrderByDescending(x => x.Started).FirstOrDefault();
                else All.TryGetValue(id, out t);
            }
            if (t == null) return ToolResult.Error(string.IsNullOrEmpty(id) ? "No Vision Suite task has been started." : "Unknown task_id '" + id + "' (tasks are kept until the connector restarts).");
            return Wait(t, waitMs);
        }

        private static ToolResult Wait(LongTask t, int waitMs)
        {
            var sw = Stopwatch.StartNew();
            string last = null;
            // the client may give up on this call (its own timeout): then stop waiting, the task keeps running
            var cancelled = McpServer.Cancelled;
            var handles = cancelled == null ? new WaitHandle[] { t.Done } : new WaitHandle[] { t.Done, cancelled };
            while (true)
            {
                int hit = WaitHandle.WaitAny(handles, (int)Math.Min(1500L, Math.Max(1L, (long)waitMs - sw.ElapsedMilliseconds)));
                if (hit == 0) break;
                if (hit == 1) return StillWorking(t);
                var step = t.Step;
                if (step != last) { McpServer.Progress(step); last = step; }
                else McpServer.Progress(null);
                if (sw.ElapsedMilliseconds >= waitMs)
                    return StillWorking(t);
            }
            return t.Result;
        }

        private static ToolResult StillWorking(LongTask t)
        {
            var r = new ToolResult().Text("Still working on " + t.Tool + " (" + (int)t.Seconds + " s so far). Current step: " + t.Step + "\n" +
                                          "Call wait_for_task with task_id \"" + t.Id + "\" to get the result. Do not start the same work again; " +
                                          "tell the user Vision Suite is busy and not to touch it until it finishes.");
            r.Structured = Json.Obj("task", Json.Obj("id", t.Id, "tool", t.Tool, "running", true, "step", t.Step, "seconds", (int)t.Seconds));
            r.PlanObserved = true;   // not a result yet: the task's thread records the real one
            return r;
        }
    }
}
