using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
        /// <summary>Vision Suite was open while the task ran: if it is gone afterwards, the user closed it (their stop).</summary>
        public volatile bool SawVisionSuite;
        /// <summary>Calls waiting for this task now (the call that started it, wait_for_task): a second one answers at once.</summary>
        public int Waiting;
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
    /// minute (Claude Desktop does, and then restarts the connector, which loses the running task), while building or
    /// testing a job can take several. A long tool therefore answers within <see cref="WaitMs"/> of the call's arrival;
    /// if the work is still going it returns a task id, and the model calls wait_for_task to collect the result.
    /// Progress notifications are sent while waiting. Only one Vision Suite operation runs at a time, because they all
    /// drive the same window.
    /// </summary>
    public static class Tasks
    {
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, LongTask> All = new Dictionary<string, LongTask>(StringComparer.OrdinalIgnoreCase);
        private static LongTask _running;
        private static int _next;

        /// <summary>How long one tool call may take before handing back a task id, counted from when the call arrived
        /// (time spent queued behind other calls included). ISVS_MCP_TOOL_WAIT_SECONDS overrides; the command line
        /// (--call) waits until the work is done.</summary>
        public static int WaitMs
        {
            get
            {
                if (_waitOverride.HasValue) return _waitOverride.Value;
                int s;
                var env = Environment.GetEnvironmentVariable("ISVS_MCP_TOOL_WAIT_SECONDS");
                if (env != null && int.TryParse(env, out s) && s > 0) return s * 1000;
                // 40 s: answered well before the 60 s even after a little queueing and the tool's own work before its wait
                return ClientWaitsLong ? 540000 : 40000;
            }
        }

        /// <summary>Claude Code in a terminal ("claude-code") waits for long tools. Claude's desktop app does not: its chats
        /// ("claude-ai") and its Code tab (which connects as "local-agent-mode-&lt;connector&gt;") give up on a call 60 s
        /// after sending it and restart the connector; most other clients also stop at about a minute.</summary>
        public static bool ClientWaitsLong
        {
            get
            {
                var c = McpServer.ClientName ?? "";
                if (c.StartsWith("local-agent-mode", StringComparison.OrdinalIgnoreCase)) return false;
                return c.IndexOf("claude-code", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }

        /// <summary>How long the call on this thread may still wait: <paramref name="wantMs"/>, but never past
        /// <see cref="WaitMs"/> counted from when the call arrived.</summary>
        public static int WaitLeftMs(long wantMs)
        {
            long left = (long)WaitMs - McpServer.CallAgeMs;
            return (int)Math.Max(1L, Math.Min(Math.Min(wantMs, left), int.MaxValue));
        }

        /// <summary>A call still queued behind others after this long is not started: it would end after the client gave
        /// up. 45 s for the desktop app, so a call queued behind one long call (answered at 40 s) still runs.</summary>
        public static long TooLateMs { get { return (long)WaitMs + WaitMs / 8; } }

        private static int? _waitOverride;
        public static void WaitForever() { _waitOverride = int.MaxValue; }
        /// <summary>Plan replay: a short wait, so a long task hands back its task id first.</summary>
        public static void WaitAtMost(int ms) { _waitOverride = Math.Max(1, ms); }
        /// <summary>Back to what the connected client allows (self-tests).</summary>
        public static void WaitAsClientAllows() { _waitOverride = null; }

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
                    return ToolResult.Error("Vision Suite is still letting go of the stopped '" + _running.Tool + "' (the user's stop). Try again in a few seconds.");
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
                    // Vision Suite closed under the work usually shows first as the work's own error ("the spreadsheet editor
                    // is not open"), before the watcher's next look: it is the user's stop all the same
                    if (exclusive && !t.StopRequested && (res == null || res.IsError) && t.SawVisionSuite && VisionSuiteGone(3000))
                        VisionSuiteClosed(t);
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
            if (exclusive) WatchVisionSuite(t);
            return Wait(t, WaitLeftMs(int.MaxValue));
        }

        // ---------------------------------------------------------------- the user closing Vision Suite

        /// <summary>Whether Vision Suite is open (its process), and its main window. The dashboard self-test swaps in stand-ins.</summary>
        public static Func<bool> VisionSuiteOpen = Setup.VisionSuiteProcessRunning;
        public static Func<bool> VisionSuiteWindowOpen = () => Setup.MainWindowOrNull() != null;

        /// <summary>The job the connector works on (its file on disk), to say what survived a closed Vision Suite.</summary>
        public static Func<string> CurrentJobFile;

        private static bool OpenNow()
        {
            try { return VisionSuiteOpen(); } catch (Exception) { return true; }
        }

        /// <summary>Gone within <paramref name="ms"/> (closing takes a moment: the window goes before the process). With its
        /// window still there it is not closing: an ordinary error does not wait.</summary>
        private static bool VisionSuiteGone(int ms)
        {
            if (OpenNow())
            {
                try { if (VisionSuiteWindowOpen()) return false; } catch (Exception) { return false; }
            }
            var sw = Stopwatch.StartNew();
            while (OpenNow())
            {
                if (sw.ElapsedMilliseconds >= ms) return false;
                Thread.Sleep(250);
            }
            return true;
        }

        /// <summary>
        /// No tool closes Vision Suite, so Vision Suite closing under a running task is the user's doing (or it quit): their
        /// stop, as the dashboard's Stop button is. A look every second while the task runs; once it has seen Vision Suite
        /// open (a task may start it), two looks that find it gone end the task with STOPPED - what it was doing and what
        /// was saved - instead of the next Vision Suite call's error, and the dashboard row says Vision Suite was closed.
        /// </summary>
        private static void WatchVisionSuite(LongTask t)
        {
            var th = new Thread(() =>
            {
                int gone = 0;
                do
                {
                    if (t.StopRequested) return;
                    if (OpenNow()) { t.SawVisionSuite = true; gone = 0; }
                    else if (t.SawVisionSuite && ++gone >= 2) { VisionSuiteClosed(t); return; }
                }
                while (!t.Done.WaitOne(1000));
            });
            th.IsBackground = true;
            th.Name = "watch " + t.Tool;
            th.Start();
        }

        private static void VisionSuiteClosed(LongTask t)
        {
            var at = DateTime.Now;
            var what = Session.Label(t.Tool);
            var notice = "STOPPED: Vision Suite was closed at " + at.ToString("HH:mm:ss") + " while '" + what + "' was running (" + t.Step + "). " +
                         "The user closed it (or it quit): that is their stop, like the dashboard's Stop. Stop here: do not reopen Vision Suite, retry or start other work. " +
                         "What Vision Suite had not saved is lost" + SavedNote(t) + ". Tell the user in a sentence or two what was done and what was not, then wait for " +
                         "their next message. If the user has told you to go on since " + at.ToString("HH:mm:ss") + ", reopen it with workspace_setup action='ready' first.";
            End(t, at, notice, true, "Vision Suite closed");
        }

        /// <summary>"; Cap-Check.jobx is as saved at 16:17:15" - the job file the task worked on (its arguments, else the
        /// connector's job), or nothing.</summary>
        private static string SavedNote(LongTask t)
        {
            try
            {
                var job = new[] { "job_file", "base_job", "save_as" }.Select(k => t.Args == null ? null : t.Args.Str(k))
                              .FirstOrDefault(p => !string.IsNullOrEmpty(p) && Path.IsPathRooted(p) && File.Exists(p));
                if (job == null && CurrentJobFile != null) job = CurrentJobFile();
                if (string.IsNullOrEmpty(job) || !File.Exists(job)) return "";
                return "; " + Path.GetFileName(job) + " is as saved at " + File.GetLastWriteTime(job).ToString("HH:mm:ss");
            }
            catch (Exception) { return ""; }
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
            if (t == null || !End(t, at, notice, false, "Stop pressed"))
            {
                Session.Stopped(null, at, true);
                Log.Write("Stop pressed: nothing running, Claude's next call stops");
                return new ToolResult().Text("Stopped: Claude's next step is refused, and Claude reports back.");
            }
            return new ToolResult().Text("Stopped " + what + ".");
        }

        /// <summary>Ends a running task for the user (Stop, or Vision Suite <paramref name="closed"/>), once: its result is
        /// <paramref name="notice"/> at once for everyone (Claude's next call too), its row ends now, and its work ends at its
        /// next step or is aborted after a short grace. False when it had already ended.</summary>
        private static bool End(LongTask t, DateTime at, string notice, bool closed, string why)
        {
            var stopped = ToolResult.Error(notice);
            stopped.PlanObserved = true;   // not a result the plan judges
            var w = t.Worker;
            // the work itself found out (its last error): it is ending already, and its own end hands the result out
            bool self = w == Thread.CurrentThread;
            lock (t)
            {
                // Stop, the watcher and the work's own last error can race: the first one ends it
                if (t.StopRequested || t.Finished) return false;
                if (!self) t.StoppedAt = at;   // (Busy waits for a stopped work to let go)
                t.StopRequested = true; t.Result = stopped;
            }
            // before the result is out: a wait that hands it to Claude takes the notice with it
            lock (Gate) { _stopNotice = notice; _stopAt = at; }
            if (!self) t.Done.Set();
            Session.Stopped(t.Tool, at, false, closed);
            Log.Write(why + ": " + t.Tool + " (" + t.Id + ", " + (int)t.Seconds + " s, at: " + t.Step + ")");
            if (self)
            {
                Session.Released(t.Tool, false);
                return true;
            }
            var watch = new Thread(() =>
            {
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
            return true;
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
            // one call waits at a time: a second one (two wait_for_task calls sent together, or one sent while the call
            // that started the task still waits) answers with the progress at once instead of piling up; a task the user
            // stopped (Stop, Vision Suite closed) is ending, so every wait for it takes its STOPPED result
            if (Interlocked.Increment(ref t.Waiting) > 1 && !t.Finished && !t.StopRequested)
            {
                Interlocked.Decrement(ref t.Waiting);
                return StillWorking(t, true);
            }
            try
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
                    if (hit == 1) return StillWorking(t, false);
                    var step = t.Step;
                    if (step != last) { McpServer.Progress(step); last = step; }
                    else McpServer.Progress(null);
                    if (sw.ElapsedMilliseconds >= waitMs)
                        return StillWorking(t, false);
                }
            }
            finally { Interlocked.Decrement(ref t.Waiting); }
            // the stop reached Claude through this wait: its next call goes ahead
            if (t.StopRequested) TakeStopNotice();
            return t.Result;
        }

        private static ToolResult StillWorking(LongTask t, bool anotherWait)
        {
            var r = new ToolResult().Text("Still working on " + t.Tool + " (" + (int)t.Seconds + " s so far). Current step: " + t.Step + "\n" +
                                          (anotherWait ? "Another call is already waiting for this task, so this one answered at once. " : "") +
                                          "Call wait_for_task with task_id \"" + t.Id + "\" to get the result" + (anotherWait ? ", one call at a time" : "") +
                                          ". Do not start the same work again; tell the user Vision Suite is busy and not to touch it until it finishes.");
            var task = Json.Obj("id", t.Id, "tool", t.Tool, "running", true, "step", t.Step, "seconds", (int)t.Seconds);
            if (anotherWait) task["another_wait"] = true;
            r.Structured = Json.Obj("task", task);
            r.PlanObserved = true;   // not a result yet: the task's thread records the real one
            return r;
        }
    }
}
