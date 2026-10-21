using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    /// <summary>An error the model can act on (bad path, invalid argument). Reported as a tool error, not a protocol error.</summary>
    public sealed class ToolException : Exception
    {
        public ToolException(string message) : base(message) { }
    }

    /// <summary>stderr (shown by some hosts) plus a daily file in %LOCALAPPDATA%\ISVS-MCP\logs, kept 14 days, so a
    /// problem in Claude Desktop can be traced afterwards.</summary>
    public static class Log
    {
        private static readonly object Gate = new object();
        private static string _file;

        public static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ISVS-MCP", "logs"); } }

        public static void Write(string msg)
        {
            try { Console.Error.WriteLine("[isvs-mcp] " + msg); } catch (Exception) { }
            try
            {
                lock (Gate)
                {
                    if (_file == null)
                    {
                        Directory.CreateDirectory(Folder);
                        foreach (var old in Directory.GetFiles(Folder, "isvs-mcp-*.log")) if (File.GetLastWriteTime(old) < DateTime.Now.AddDays(-14)) File.Delete(old);
                    }
                    _file = Path.Combine(Folder, "isvs-mcp-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                    File.AppendAllText(_file, DateTime.Now.ToString("HH:mm:ss.fff") + " [" + System.Diagnostics.Process.GetCurrentProcess().Id + "] " + msg + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch (Exception) { }
        }
    }

    public sealed class ToolDef
    {
        public string Name;
        public string Title;
        public string Description;
        public JsonObject InputSchema;
        public bool ReadOnly = true;
        public Func<JsonObject, ToolResult> Handler;
        /// <summary>Tool _meta, e.g. {"ui":{"resourceUri":"ui://..."}} for an MCP Apps view (shown in hosts that support it).</summary>
        public JsonObject Meta;
    }

    public sealed class ToolResult
    {
        public readonly List<object> Content = new List<object>();
        public bool IsError;
        /// <summary>Machine-readable result for an in-chat panel (MCP Apps); not shown to the model.</summary>
        public JsonObject Structured;
        /// <summary>What the tool did, for the application plan (Plans.AfterTool). Never sent to the client.</summary>
        public JsonObject Evidence;
        /// <summary>The plan has already seen this result (a long task's thread records it before handing it out).
        /// Never sent to the client.</summary>
        public bool PlanObserved;

        public ToolResult Text(string text)
        {
            Content.Add(Json.Obj("type", "text", "text", text));
            return this;
        }

        public ToolResult Image(byte[] data, string mime)
        {
            Content.Add(Json.Obj("type", "image", "data", Convert.ToBase64String(data), "mimeType", mime));
            return this;
        }

        /// <summary>A link to a local file the user may want to open or download (MCP resource_link, protocol 2025-06-18+).
        /// Older clients get nothing extra: the path is always in the text as well.</summary>
        public ToolResult FileLink(string path, string description)
        {
            if (!McpServer.SupportsResourceLinks || string.IsNullOrEmpty(path) || !File.Exists(path)) return this;
            var o = Json.Obj("type", "resource_link", "uri", new Uri(path).AbsoluteUri, "name", Path.GetFileName(path), "mimeType", MimeOf(path));
            if (description != null) o["description"] = description;
            Content.Add(o);
            return this;
        }

        public static string MimeOf(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".html": case ".htm": return "text/html";
                case ".png": return "image/png";
                case ".jpg": case ".jpeg": return "image/jpeg";
                case ".json": return "application/json";
                case ".zip": return "application/zip";
                case ".md": return "text/markdown";
                case ".txt": return "text/plain";
                default: return "application/octet-stream";
            }
        }

        public static ToolResult Error(string message)
        {
            var r = new ToolResult { IsError = true };
            return r.Text(message);
        }
    }

    public sealed class PromptDef
    {
        public string Name;
        public string Title;
        public string Description;
        public List<object> Arguments = new List<object>();
        public Func<JsonObject, string> Render;
    }

    public sealed class ResourceDef
    {
        public string Uri;
        public string Name;
        public string Description;
        public string MimeType = "text/markdown";
        public Func<string> Read;
        /// <summary>Resource _meta, e.g. {"ui":{"prefersBorder":true}} for an MCP Apps view.</summary>
        public JsonObject Meta;
    }

    /// <summary>Model Context Protocol server over stdio (newline-delimited JSON-RPC 2.0).</summary>
    public sealed class McpServer
    {
        private static readonly string[] SupportedVersions = { "2025-06-18", "2025-03-26", "2024-11-05" };

        public string Name = "insight-vision-suite";
        public string Version = "1.0.0";
        public string Instructions = "";
        public readonly List<ToolDef> Tools = new List<ToolDef>();
        public readonly List<PromptDef> Prompts = new List<PromptDef>();
        public readonly List<ResourceDef> Resources = new List<ResourceDef>();

        /// <summary>The connected app, from initialize (e.g. "claude-ai" for Claude Desktop, "claude-code").</summary>
        public static string ClientName = "";
        /// <summary>Negotiated protocol version; resource_link content needs 2025-06-18 or later.</summary>
        public static string Protocol = "";
        /// <summary>True when the client said it renders MCP Apps views (io.modelcontextprotocol/ui).</summary>
        public static bool ClientShowsApps;
        public static bool SupportsResourceLinks { get { return string.CompareOrdinal(Protocol, "2025-06-18") >= 0; } }

        private static McpServer _current;
        /// <summary>The arguments of the tool call running on this thread (a long task keeps them for the plan).</summary>
        [ThreadStatic] public static JsonObject CurrentArgs;
        private object _progressToken;
        private double _progress;

        private TextWriter _out;

        /// <summary>
        /// Sends notifications/progress for the tool call being handled, if the client asked for progress
        /// (params._meta.progressToken). Long Vision Suite operations call this every few seconds so the user
        /// sees what is happening and clients that reset their timeout on progress keep waiting.
        /// </summary>
        public static void Progress(string message)
        {
            var s = _current;
            if (s == null || s._progressToken == null || s._out == null) return;
            s._progress += 1;
            var p = Json.Obj("progressToken", s._progressToken, "progress", s._progress);
            if (!string.IsNullOrEmpty(message)) p["message"] = message;
            s.Send(Json.Obj("jsonrpc", "2.0", "method", "notifications/progress", "params", p));
        }

        // the request the worker is handling, and the signal a notifications/cancelled for it sets
        private volatile string _handlingId;
        private readonly System.Threading.ManualResetEvent _cancel = new System.Threading.ManualResetEvent(false);

        /// <summary>Set when the client cancelled the tool call being handled (e.g. its own timeout ran out): a wait for
        /// a long task returns at once, so the calls queued behind it are not held up.</summary>
        public static System.Threading.WaitHandle Cancelled { get { var s = _current; return s == null ? null : s._cancel; } }

        /// <summary>The panels' own small calls: answered on a second thread, so a panel stays live while a tool call waits
        /// for Vision Suite (otherwise its polls queue behind that wait and time out, and the dashboard never moves).
        /// Each only reads state or opens a file, except stop_task (the dashboard's Stop button), which must never wait, and
        /// approach_feedback (the user's answer on the approach), a small write to the plan.</summary>
        public static readonly HashSet<string> FastTools = new HashSet<string> { "session_status", "image_preview", "browse_folders", "open_path", "stop_task", Plans.FeedbackTool };

        /// <summary>True for a request the second thread answers: one of <see cref="FastTools"/>, or reading a panel.</summary>
        public static bool IsFast(JsonObject req)
        {
            var method = req == null ? null : req.Str("method");
            if (method == "resources/read" || method == "resources/list") return true;
            if (method != "tools/call") return false;
            var p = req.Obj("params");
            return p != null && FastTools.Contains(p.Str("name") ?? "");
        }

        /// <summary>
        /// Reads requests on this thread and handles them in order on one worker thread. A ping is answered here at once,
        /// even while a tool call waits for Vision Suite: a host that pings a busy server and gets no answer restarts it,
        /// which lost the running task (a run with a long wait_for_task). A notifications/cancelled for the call being
        /// handled ends its wait. The panels' small calls (<see cref="IsFast"/>) go to a second worker.
        /// </summary>
        public void Run()
        {
            var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            _out = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            var queue = new System.Collections.Concurrent.BlockingCollection<object>();
            var worker = new System.Threading.Thread(() =>
            {
                foreach (var msg in queue.GetConsumingEnumerable())
                {
                    var batch = msg as List<object>;
                    if (batch != null)
                    {
                        var responses = batch.Select(m => Handle(m as JsonObject)).Where(r => r != null).Cast<object>().ToList();
                        if (responses.Count > 0) Send(responses);
                        continue;
                    }
                    var req = msg as JsonObject;
                    _handlingId = req != null && req.Has("id") ? Json.Write(req["id"]) : null;
                    _cancel.Reset();
                    var resp = Handle(req);
                    _handlingId = null;
                    if (resp != null) Send(resp);
                }
            });
            worker.IsBackground = true;
            worker.Name = "mcp-requests";
            worker.Start();
            var fast = new System.Collections.Concurrent.BlockingCollection<JsonObject>();
            var fastWorker = new System.Threading.Thread(() =>
            {
                foreach (var req in fast.GetConsumingEnumerable())
                {
                    var resp = Handle(req, true);
                    if (resp != null) Send(resp);
                }
            });
            fastWorker.IsBackground = true;
            fastWorker.Name = "mcp-panel-requests";
            fastWorker.Start();
            string line;
            while ((line = stdin.ReadLine()) != null)
            {
                if (line.Trim().Length == 0) continue;
                object msg;
                try { msg = Json.Parse(line); }
                catch (Exception ex)
                {
                    Send(Json.Obj("jsonrpc", "2.0", "id", null, "error", Json.Obj("code", -32700, "message", "Parse error: " + ex.Message)));
                    continue;
                }
                var one = msg as JsonObject;
                var method = one == null ? null : one.Str("method");
                if (method == "ping" && one.Has("id"))
                {
                    if (_handlingId != null) Log.Write("ping answered while a tool call runs");
                    Send(Json.Obj("jsonrpc", "2.0", "id", one["id"], "result", new JsonObject()));
                    continue;
                }
                if (method == "notifications/cancelled")
                {
                    var p = one.Obj("params");
                    var rid = p == null ? null : p["requestId"];
                    if (rid != null && _handlingId != null && Json.Write(rid) == _handlingId)
                    {
                        Log.Write("the client cancelled request " + _handlingId + (p.Str("reason") != null ? " (" + p.Str("reason") + ")" : ""));
                        _cancel.Set();
                    }
                    continue;
                }
                if (one != null && IsFast(one)) { fast.Add(one); continue; }
                queue.Add(msg);
            }
            queue.CompleteAdding();
            fast.CompleteAdding();
            worker.Join(5000);
        }

        private void Send(object payload)
        {
            lock (this) _out.WriteLine(Json.Write(payload));
        }

        /// <summary>Handles one request. <paramref name="fast"/>: on the panels' thread, next to a running tool call, so it
        /// leaves that call's progress token and the application plan alone.</summary>
        public JsonObject Handle(JsonObject req, bool fast = false)
        {
            if (req == null) return Json.Obj("jsonrpc", "2.0", "id", null, "error", Json.Obj("code", -32600, "message", "Invalid request"));
            var method = req.Str("method");
            var id = req["id"];
            bool isNotification = !req.Has("id");
            if (method == null) return null; // a response to something we never send
            try
            {
                object result;
                switch (method)
                {
                    case "initialize": result = Initialize(req.Obj("params")); break;
                    case "ping": result = new JsonObject(); break;
                    case "tools/list": result = ListTools(); break;
                    case "tools/call": result = CallTool(req.Obj("params"), fast); break;
                    case "prompts/list": result = ListPrompts(); break;
                    case "prompts/get": result = GetPrompt(req.Obj("params")); break;
                    case "resources/list": result = ListResources(); break;
                    case "resources/templates/list": result = Json.Obj("resourceTemplates", new List<object>()); break;
                    case "resources/read": result = ReadResource(req.Obj("params")); break;
                    default:
                        if (method.StartsWith("notifications/")) return null;
                        if (isNotification) return null;
                        return Json.Obj("jsonrpc", "2.0", "id", id, "error", Json.Obj("code", -32601, "message", "Method not found: " + method));
                }
                return isNotification ? null : Json.Obj("jsonrpc", "2.0", "id", id, "result", result);
            }
            catch (Exception ex)
            {
                Log.Write("Error handling " + method + ": " + ex);
                return isNotification ? null : Json.Obj("jsonrpc", "2.0", "id", id, "error", Json.Obj("code", -32603, "message", ex.Message));
            }
        }

        private JsonObject Initialize(JsonObject p)
        {
            var requested = p == null ? null : p.Str("protocolVersion");
            var version = SupportedVersions.Contains(requested) ? requested : SupportedVersions[0];
            Protocol = version;
            var client = p == null ? null : p.Obj("clientInfo");
            ClientName = client == null ? "" : (client.Str("name") ?? "");
            var ccaps = p == null ? null : p.Obj("capabilities");
            var ext = ccaps == null ? null : ccaps.Obj("extensions");
            ClientShowsApps = ext != null && ext.Has("io.modelcontextprotocol/ui");
            Log.Write("client: " + ClientName + " " + (client == null ? "" : client.Str("version") ?? "") + ", protocol " + version + (ClientShowsApps ? ", shows in-chat apps" : ""));
            var caps = new JsonObject();
            caps["tools"] = Json.Obj("listChanged", false);
            caps["prompts"] = Json.Obj("listChanged", false);
            caps["resources"] = Json.Obj("listChanged", false, "subscribe", false);
            var o = new JsonObject();
            o["protocolVersion"] = version;
            o["capabilities"] = caps;
            o["serverInfo"] = Json.Obj("name", Name, "title", "In-Sight Vision Suite", "version", Version);
            o["instructions"] = Instructions;
            return o;
        }

        private JsonObject ListTools()
        {
            var list = Tools.Select(t =>
            {
                var o = new JsonObject();
                o["name"] = t.Name;
                o["title"] = t.Title;
                o["description"] = t.Description;
                o["inputSchema"] = t.InputSchema;
                o["annotations"] = Json.Obj("title", t.Title, "readOnlyHint", t.ReadOnly, "destructiveHint", false, "openWorldHint", false);
                if (t.Meta != null) o["_meta"] = t.Meta;
                return (object)o;
            }).ToList();
            return Json.Obj("tools", list);
        }

        private JsonObject CallTool(JsonObject p, bool fast)
        {
            var name = p == null ? null : p.Str("name");
            var tool = Tools.FirstOrDefault(t => t.Name == name);
            ToolResult r;
            // the user pressed Stop in the dashboard since Claude's last call: this call stops instead (once); a wait for
            // the stopped task returns the stop itself
            var stop = fast || tool == null || name == "wait_for_task" ? null : Tasks.TakeStopNotice();
            if (tool == null) r = ToolResult.Error("Unknown tool: " + name);
            else if (stop != null)
            {
                r = ToolResult.Error(stop);
                Log.Write("tool " + name + " refused: the user pressed Stop");
            }
            else
            {
                var args = (p.Obj("arguments")) ?? new JsonObject();
                var meta = p.Obj("_meta");
                if (!fast)
                {
                    _current = this;
                    _progressToken = meta == null ? null : meta["progressToken"];
                    _progress = 0;
                }
                var sw = System.Diagnostics.Stopwatch.StartNew();
                // a row in the panel's live stream (panel polling and browsing are left out)
                var item = Session.CurrentItem = Session.ToolStarted(name, args);
                CurrentArgs = args;
                try { r = tool.Handler(args); }
                catch (ToolException tex) { r = ToolResult.Error(tex.Message); }
                catch (Exception ex)
                {
                    Log.Write("Tool " + name + " failed: " + ex);
                    r = ToolResult.Error(name + " failed: " + ex.GetType().Name + ": " + ex.Message);
                }
                finally { if (!fast) _progressToken = null; Session.CurrentItem = 0; CurrentArgs = null; }
                // the application plan records what the tool did and adds its Plan: line; a plan problem never fails the tool
                if (!r.PlanObserved && !fast)
                {
                    try { Plans.AfterTool(name, args, r); }
                    catch (Exception ex) { Log.Write("Plan update after " + name + " failed: " + ex.Message); }
                }
                Session.ToolFinished(item, r, sw.Elapsed.TotalSeconds);
                if (name != "session_status")
                {
                    var err = r.IsError ? r.Content.OfType<JsonObject>().Select(c => c.Str("text")).FirstOrDefault() : null;
                    Log.Write("tool " + name + " " + Json.Write(args).Substring(0, Math.Min(300, Json.Write(args).Length)) + " -> " + (r.IsError ? "ERROR " + (err ?? "").Replace("\n", " | ").Substring(0, Math.Min(600, (err ?? "").Length)) : "ok") + " (" + sw.ElapsedMilliseconds + " ms)");
                }
            }
            var o = new JsonObject();
            o["content"] = r.Content;
            if (r.Structured != null) o["structuredContent"] = r.Structured;
            if (r.IsError) o["isError"] = true;
            return o;
        }

        private JsonObject ListPrompts()
        {
            return Json.Obj("prompts", Prompts.Select(pd => (object)Json.Obj("name", pd.Name, "title", pd.Title, "description", pd.Description, "arguments", pd.Arguments)).ToList());
        }

        private JsonObject GetPrompt(JsonObject p)
        {
            var name = p == null ? null : p.Str("name");
            var pd = Prompts.FirstOrDefault(x => x.Name == name);
            if (pd == null) throw new ToolException("Unknown prompt: " + name);
            var text = pd.Render((p.Obj("arguments")) ?? new JsonObject());
            var msg = Json.Obj("role", "user", "content", Json.Obj("type", "text", "text", text));
            return Json.Obj("description", pd.Description, "messages", Json.Arr(msg));
        }

        private JsonObject ListResources()
        {
            return Json.Obj("resources", Resources.Select(r =>
            {
                var o = Json.Obj("uri", r.Uri, "name", r.Name, "description", r.Description, "mimeType", r.MimeType);
                if (r.Meta != null) o["_meta"] = r.Meta;
                return (object)o;
            }).ToList());
        }

        private JsonObject ReadResource(JsonObject p)
        {
            var uri = p == null ? null : p.Str("uri");
            var rd = Resources.FirstOrDefault(x => x.Uri == uri);
            if (rd == null) throw new ToolException("Unknown resource: " + uri);
            var c = Json.Obj("uri", rd.Uri, "mimeType", rd.MimeType, "text", rd.Read());
            if (rd.Meta != null) c["_meta"] = rd.Meta;
            return Json.Obj("contents", Json.Arr(c));
        }
    }
}
