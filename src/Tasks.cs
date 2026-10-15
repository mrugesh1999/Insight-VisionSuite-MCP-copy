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
        /// <summary>The thread doing the work (it can outlive Done after the user pressed Stop, until it has let go).</summary>
        public Thread Worker;
        /// <summary>The user pressed Stop: the task is over for everyone, and its work ends at its next step or is aborted.</summary>
        public volatile bool StopRequested;
        public DateTime StoppedAt;
        public double Seconds { get { return (DateTime.Now - Started).TotalSeconds; } }
        public bool Finished { get { return Done.WaitOne(0); } }
        /// <summary>Still driving Vision Suite: running, or stopped but not yet let go (for at most 30 s: a work thread
        /// stuck inside one Vision Suite call must not keep the connector from ever starting another task).</summary>
        public bool Busy { get { return !Finished || (Worker != null && Worker.IsAlive && (DateTime.Now - StoppedAt).TotalSeconds < 30); } }
    }

    /// <summary>Thrown into a task's work at its next step report once the user pressed Stop.</summary>
    public sealed class TaskStoppedException : Exception
    {
        public TaskStoppedException() : base("Stopped by the user.") { }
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
                if (exclusive && _running != null && _running.Busy)
                    return ToolResult.Error("Vision Suite is still letting go of the stopped '" + _running.Tool + "' (the user pressed Stop). Try again in a few seconds.");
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
                // after Stop the task's result is the stop: what the work returns or throws afterwards is dropped
                ToolResult res = null;
                try
                {
                    res = work(s =>
                    {
                        if (t.StopRequested) throw new TaskStoppedException();
                        if (!string.IsNullOrEmpty(s)) { t.Step = s; Session.Touch(); }
                    });
                }
                catch (ToolException ex) { res = ToolResult.Error(ex.Message); }
                catch (TaskStoppedException) { }
                catch (ThreadAbortException) { if (!t.StopRequested) res = ToolResult.Error(tool + " was aborted."); }
                catch (Exception ex)
                {
                    if (!t.StopRequested) Log.Write(tool + " failed: " + ex);
                    res = ToolResult.Error(tool + " failed: " + ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    lock (t) { if (!t.StopRequested) t.Result = res; }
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
            t.Worker = th;
            th.Start();
            return Wait(t, WaitMs);
        }

        // ---------------------------------------------------------------- the dashboard's Stop button

        private static string _stopNotice;
        private static DateTime _stopAt;

        /// <summary>
        /// The user pressed Stop in the dashboard. The Vision Suite operation running now ends for everyone at once: its
        /// row says so, and a wait for it (Claude's call) returns STOPPED right away. Its work ends at its next step report;
        /// if it is inside a longer Vision Suite wait it is aborted after a short grace. Claude's next call to the
        /// connector is refused with STOPPED as well (once), so Claude ends its turn and reports instead of going on.
        /// </summary>
        public static ToolResult StopFromUser()
        {
            var at = DateTime.Now;
            LongTask t;
            lock (Gate) t = _running != null && !_running.Finished ? _running : null;
            var what = t == null ? null : Session.Label(t.Tool);
            var notice = "STOPPED: the user pressed Stop in the dashboard at " + at.ToString("HH:mm:ss") +
                         (what != null ? " and ended '" + what + "' (" + t.Step + ")" : "") + ". Stop here: do not retry or start other work. " +
                         "Tell the user in a sentence or two what was done and what was not, then wait for their next message" +
                         (what != null ? "; Vision Suite may still show a dialog or a half-finished edit, so check it (vision_suite_status) before the next build" : "") +
                         ". If the user has told you to go on since " + at.ToString("HH:mm:ss") + ", call the tool again.";
            lock (Gate) { _stopNotice = notice; _stopAt = at; }
            if (t == null)
            {
                Session.Stopped(null, at, true);
                Log.Write("Stop pressed: nothing running, Claude's next call stops");
                return new ToolResult().Text("Stopped: Claude's next step is refused, and Claude reports back.");
            }
            var stopped = ToolResult.Error(notice);
            stopped.PlanObserved = true;   // not a result the plan judges
            lock (t) { t.StoppedAt = at; t.StopRequested = true; t.Result = stopped; }
            t.Done.Set();
            Session.Stopped(t.Tool, at, false);
            Log.Write("Stop pressed: " + t.Tool + " (" + t.Id + ", " + (int)t.Seconds + " s, at: " + t.Step + ")");
            var watch = new Thread(() =>
            {
                var w = t.Worker;
                bool aborted = false;
                if (w != null && !w.Join(1500))
                {
                    try { w.Abort(); aborted = true; } catch (Exception ex) { Log.Write("Stop: abort failed: " + ex.Message); }
                    if (!w.Join(15000)) Log.Write("Stop: " + t.Tool + " is still inside a Vision Suite call");
                }
                Log.Write("Stop: " + t.Tool + (aborted ? " aborted" : " ended at its next step") + " after " + (DateTime.Now - at).TotalSeconds.ToString("0.0") + " s");
                Session.Released(t.Tool, w != null && w.IsAlive);
            });
            watch.IsBackground = true;
            watch.Name = "stop " + t.Tool;
            watch.Start();
            return new ToolResult().Text("Stopped " + what + ".");
        }

        /// <summary>The user's Stop, once, for Claude's next call (null when there is none). Kept for three minutes: a
        /// conversation that had already ended starts the next turn with it, and the text tells Claude to go on if the user
        /// said so since.</summary>
        public static string TakeStopNotice()
        {
            lock (Gate)
            {
                var n = _stopNotice;
                _stopNotice = null;
                return n != null && (DateTime.Now - _stopAt).TotalMinutes < 3 ? n : null;
            }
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
            // the stop reached Claude through this wait: its next call goes ahead
            if (t.StopRequested) TakeStopNotice();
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
