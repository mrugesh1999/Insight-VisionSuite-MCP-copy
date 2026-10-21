using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace IsvsMcp
{
    /// <summary>
    /// The live dashboard as a local web page, for the browser pane of the Claude desktop app's Code tab: the Quick Start
    /// panel's dashboard, served at http://127.0.0.1:47800/ (the next free port when another connector process has that
    /// one) and fed through POST /call by the same panel-only tools the in-chat panel uses (session status, step
    /// pictures, opening a deliverable, Stop, the user's answer on the approach). Loopback only; other Host names are refused (DNS rebinding), and a call
    /// needs the X-Isvs-Dashboard header, which a page from another site cannot send without a preflight this server
    /// never answers.
    /// </summary>
    public static class Dashboard
    {
        public const int FirstPort = 47800;
        /// <summary>The panel-only tools the page may call; everything else (Claude's tools) is refused.</summary>
        private static readonly HashSet<string> Allowed = new HashSet<string> { "session_status", "image_preview", "open_path", "stop_task", Plans.FeedbackTool };
        private static readonly object Gate = new object();
        private static TcpListener _listener;
        private static McpServer _server;
        private static int _port;

        /// <summary>The page's address, or null when no port was free.</summary>
        public static string Url { get; private set; }

        public static void Start(McpServer server)
        {
            _server = server;
            for (int port = FirstPort; port < FirstPort + 20 && _listener == null; port++)
            {
                try
                {
                    var l = new TcpListener(IPAddress.Loopback, port);
                    l.ExclusiveAddressUse = true;
                    l.Start();
                    _listener = l;
                    _port = port;
                }
                catch (SocketException) { }
            }
            if (_listener == null) { Log.Write("Dashboard: no free port from " + FirstPort + " to " + (FirstPort + 19)); return; }
            Url = "http://127.0.0.1:" + _port + "/";
            var th = new Thread(Accept);
            th.IsBackground = true;
            th.Name = "dashboard";
            th.Start();
            Log.Write("Dashboard: " + Url);
        }

        private static void Accept()
        {
            while (true)
            {
                TcpClient c;
                try { c = _listener.AcceptTcpClient(); }
                catch (Exception ex) { Log.Write("Dashboard stopped: " + ex.Message); return; }
                ThreadPool.QueueUserWorkItem(_ => Serve(c));
            }
        }

        private static void Serve(TcpClient c)
        {
            try
            {
                using (c)
                {
                    c.ReceiveTimeout = 10000;
                    c.SendTimeout = 30000;
                    var s = c.GetStream();
                    string method, path;
                    Dictionary<string, string> headers;
                    byte[] body;
                    if (!ReadRequest(s, out method, out path, out headers, out body)) { Reply(s, 400, "text/plain", "Bad request"); return; }
                    string host;
                    headers.TryGetValue("host", out host);
                    if (host != "127.0.0.1:" + _port && host != "localhost:" + _port) { Reply(s, 421, "text/plain", "Wrong host"); return; }
                    var route = path.Split('?')[0];
                    if (method == "GET" && (route == "/" || route == "/index.html")) { Reply(s, 200, "text/html; charset=utf-8", Page()); return; }
                    if (method == "GET" && route == "/favicon.ico") { Reply(s, 204, "text/plain", ""); return; }
                    if (method == "POST" && route == "/call")
                    {
                        string mark;
                        if (!headers.TryGetValue("x-isvs-dashboard", out mark) || mark != "1") { Reply(s, 403, "text/plain", "Forbidden"); return; }
                        Reply(s, 200, "application/json; charset=utf-8", Call(Encoding.UTF8.GetString(body)));
                        return;
                    }
                    Reply(s, 404, "text/plain", "Not found");
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { Log.Write("Dashboard request failed: " + ex.Message); }
        }

        /// <summary>The in-chat panel's page, marked so it runs as the side pane's dashboard.</summary>
        private static string Page()
        {
            var html = Guides.Embedded("quick-start.html");
            int at = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
            return at < 0 ? html : html.Substring(0, at) + "<meta name=\"isvs-pane\" content=\"1\">\n" + html.Substring(at);
        }

        /// <summary>One panel call, answered like the in-chat panel's tools/call (on this thread, next to Claude's call).</summary>
        private static string Call(string text)
        {
            JsonObject p;
            try { p = Json.Parse(text) as JsonObject; }
            catch (Exception) { p = null; }
            var name = p == null ? null : p.Str("name");
            if (name == null || !Allowed.Contains(name))
                return Json.Write(Json.Obj("isError", true, "content", Json.Arr(Json.Obj("type", "text", "text", "Not a dashboard call: " + (name ?? "?")))));
            var req = Json.Obj("jsonrpc", "2.0", "id", 1, "method", "tools/call", "params", Json.Obj("name", name, "arguments", p.Obj("arguments") ?? new JsonObject()));
            JsonObject resp;
            // Stop never waits behind a picture being sent
            if (name == "stop_task") resp = _server.Handle(req, true);
            else lock (Gate) resp = _server.Handle(req, true);
            var result = resp == null ? null : resp.Obj("result");
            if (result != null) return Json.Write(result);
            var err = resp == null ? null : resp.Obj("error");
            return Json.Write(Json.Obj("isError", true, "content", Json.Arr(Json.Obj("type", "text", "text", err == null ? "No answer" : err.Str("message")))));
        }

        private static bool ReadRequest(Stream s, out string method, out string path, out Dictionary<string, string> headers, out byte[] body)
        {
            method = path = null;
            headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            body = new byte[0];
            var buf = new List<byte>();
            int end = -1;
            var one = new byte[4096];
            while (end < 0)
            {
                int n = s.Read(one, 0, one.Length);
                if (n <= 0) return false;
                for (int i = 0; i < n; i++) buf.Add(one[i]);
                if (buf.Count > 32 * 1024) return false;
                for (int i = Math.Max(0, buf.Count - n - 3); i + 3 < buf.Count; i++)
                    if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10) { end = i; break; }
            }
            var head = Encoding.ASCII.GetString(buf.Take(end).ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = head[0].Split(' ');
            if (first.Length < 2) return false;
            method = first[0].ToUpperInvariant();
            path = first[1];
            foreach (var h in head.Skip(1))
            {
                int colon = h.IndexOf(':');
                if (colon > 0) headers[h.Substring(0, colon).Trim()] = h.Substring(colon + 1).Trim();
            }
            string lenText;
            int len = 0;
            if (headers.TryGetValue("content-length", out lenText) && (!int.TryParse(lenText, out len) || len < 0 || len > 256 * 1024)) return false;
            var got = buf.Skip(end + 4).ToList();
            while (got.Count < len)
            {
                int n = s.Read(one, 0, Math.Min(one.Length, len - got.Count));
                if (n <= 0) return false;
                for (int i = 0; i < n; i++) got.Add(one[i]);
            }
            body = got.Take(len).ToArray();
            return true;
        }

        private static void Reply(Stream s, int code, string type, string text)
        {
            var data = Encoding.UTF8.GetBytes(text ?? "");
            var reason = code == 200 ? "OK" : code == 204 ? "No Content" : code == 400 ? "Bad Request" : code == 403 ? "Forbidden" : code == 404 ? "Not Found" : "Misdirected Request";
            var head = "HTTP/1.1 " + code + " " + reason + "\r\nContent-Type: " + type + "\r\nContent-Length: " + data.Length +
                       "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
            var h = Encoding.ASCII.GetBytes(head);
            s.Write(h, 0, h.Length);
            if (data.Length > 0) s.Write(data, 0, data.Length);
            s.Flush();
        }
    }
}
