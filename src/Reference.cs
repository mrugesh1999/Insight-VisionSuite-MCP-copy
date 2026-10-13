using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace IsvsMcp
{
    public sealed class CameraInfo
    {
        public string Model, Name, Family, FamilyId, OpticalFormat, Shutter, EdgeAi, Notes, Source;
        public bool Color, Spreadsheet;
        public int Width, Height;
        public double Megapixels, PixelUm, SensorW, SensorH, MaxFps;
        public List<string> LensMount = new List<string>();

        /// <summary>Active sensor area in mm (from the data, or resolution x pixel size).</summary>
        public double SensorWidthMm { get { return SensorW > 0 ? SensorW : Width * PixelUm / 1000.0; } }
        public double SensorHeightMm { get { return SensorH > 0 ? SensorH : Height * PixelUm / 1000.0; } }
    }

    public sealed class LensInfo
    {
        public string Part, Mount, Type, Notes;
        public double FocalMm, MinWdMm;
        public List<string> Fits = new List<string>();
    }

    public sealed class FovTable
    {
        public string Model;
        public double FocalMm;
        public List<double[]> Rows = new List<double[]>();   // wd, fov width, fov height
    }

    /// <summary>A searchable piece of the reference library: a section of a curated card or a passage of a document.</summary>
    public sealed class RefPassage
    {
        public string Id, Title, Source, Family, Text, Compact;
        public bool Curated, Superseded;
        public DateTime Date;
    }

    /// <summary>
    /// The reference library Claude designs with. Two layers:
    /// <list type="number">
    /// <item>Curated cards (docs/reference/*.md, built into the exe): one per camera family and topic (lighting, lenses
    /// and optics, communications, accessories, validation, Edge AI ...) plus structured camera / lens / light data
    /// (docs/reference/data/*.json) for sensor matching and the optics calculator.</item>
    /// <item>The user's own documents (datasheets, reference manuals, catalogues, wiring guides - by default the
    /// "Helpful Resources" folder in Documents or OneDrive): their text is extracted once with the Windows PDF filter,
    /// cached in %LOCALAPPDATA%\ISVS-MCP\reference-cache and searched together with the cards. The newest version of
    /// a document wins; older ones are marked superseded.</item>
    /// </list>
    /// </summary>
    public static class Reference
    {
        // ------------------------------------------------------------------ curated data (embedded)

        private static readonly object Gate = new object();
        private static List<CameraInfo> _cameras;
        private static List<LensInfo> _lenses;
        private static List<FovTable> _fov;
        private static List<JsonObject> _lights;
        private static List<Card> _cards;

        public sealed class Card
        {
            public string Id, Title, Covers, Sources, Text;
            public List<KeyValuePair<string, string>> Sections = new List<KeyValuePair<string, string>>();
        }

        private static IEnumerable<KeyValuePair<string, string>> EmbeddedFiles(string prefix, string ext)
        {
            var asm = Assembly.GetExecutingAssembly();
            var found = false;
            foreach (var n in asm.GetManifestResourceNames().Where(n => n.StartsWith("IsvsMcp." + prefix + ".", StringComparison.Ordinal) && n.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
            {
                found = true;
                string text;
                using (var s = asm.GetManifestResourceStream(n))
                using (var r = new StreamReader(s, Encoding.UTF8)) text = r.ReadToEnd();
                yield return new KeyValuePair<string, string>(n.Substring(("IsvsMcp." + prefix + ".").Length), text);
            }
            if (found) yield break;
            // running from a source checkout (bin\isvs-mcp.exe): read docs\reference directly
            var dir = Path.Combine(Path.GetDirectoryName(asm.Location), "..", "docs", "reference");
            if (prefix == "refdata") dir = Path.Combine(dir, "data");
            if (!Directory.Exists(dir)) yield break;
            foreach (var f in Directory.GetFiles(dir, "*" + ext))
                yield return new KeyValuePair<string, string>(Path.GetFileName(f), File.ReadAllText(f, Encoding.UTF8));
        }

        private static void LoadData()
        {
            lock (Gate)
            {
                if (_cameras != null) return;
                var cams = new List<CameraInfo>();
                var lenses = new List<LensInfo>();
                var fov = new List<FovTable>();
                var lights = new List<JsonObject>();
                foreach (var kv in EmbeddedFiles("refdata", ".json"))
                {
                    JsonObject o;
                    try { o = Json.Parse(kv.Value) as JsonObject; }
                    catch (Exception ex) { Log.Write("Bad reference data " + kv.Key + ": " + ex.Message); continue; }
                    if (o == null) continue;
                    var fam = o.Str("family");
                    var famId = o.Str("id") ?? Path.GetFileNameWithoutExtension(kv.Key);
                    var src = string.Join("; ", (o.Arr("sources") ?? new List<object>()).OfType<JsonObject>().Select(s => s.Str("file") + (s.Str("date") != null ? " (" + s.Str("date") + ")" : "")).ToArray());
                    foreach (var m in (o.Arr("models") ?? new List<object>()).OfType<JsonObject>())
                    {
                        var c = new CameraInfo
                        {
                            Model = (m.Str("model") ?? "").Trim().ToUpperInvariant(), Name = m.Str("name"), Family = m.Str("family") ?? fam, FamilyId = famId,
                            Color = m.Bool("color"), OpticalFormat = m.Str("optical_format"), Shutter = m.Str("shutter"), EdgeAi = m.Str("edge_ai"),
                            Notes = m.Str("notes"), Source = src, Megapixels = m.Num("megapixels"), PixelUm = m.Num("pixel_um"), MaxFps = m.Num("max_fps"),
                            Spreadsheet = !m.Has("spreadsheet") || m.Bool("spreadsheet")
                        };
                        var res = m.Arr("resolution");
                        if (res != null && res.Count >= 2) { c.Width = Json.AsInt(res[0]); c.Height = Json.AsInt(res[1]); }
                        var sm = m.Arr("sensor_mm");
                        if (sm != null && sm.Count >= 2) { c.SensorW = Json.AsDouble(sm[0]); c.SensorH = Json.AsDouble(sm[1]); }
                        foreach (var x in m.Arr("lens_mount") ?? new List<object>()) c.LensMount.Add(Json.AsString(x));
                        if (c.Model.Length > 0) cams.Add(c);
                    }
                    foreach (var l in (o.Arr("lenses") ?? new List<object>()).OfType<JsonObject>())
                    {
                        var li = new LensInfo { Part = l.Str("part"), Mount = l.Str("mount"), Type = l.Str("type"), Notes = l.Str("notes"), FocalMm = l.Num("focal_mm"), MinWdMm = l.Num("min_wd_mm") };
                        foreach (var x in l.Arr("fits") ?? new List<object>()) li.Fits.Add(Json.AsString(x));
                        if (li.FocalMm > 0) lenses.Add(li);
                    }
                    foreach (var l in (o.Arr("lights") ?? new List<object>()).OfType<JsonObject>()) lights.Add(l);
                    foreach (var t in (o.Arr("fov_tables") ?? new List<object>()).OfType<JsonObject>())
                    {
                        var ft = new FovTable { Model = (t.Str("model") ?? "").ToUpperInvariant(), FocalMm = t.Num("focal_mm") };
                        foreach (var r in (t.Arr("rows") ?? new List<object>()).OfType<JsonObject>())
                        {
                            var f = r.Arr("fov_mm");
                            if (r.Has("wd_mm") && f != null && f.Count >= 1) ft.Rows.Add(new[] { r.Num("wd_mm"), Json.AsDouble(f[0]), f.Count > 1 ? Json.AsDouble(f[1]) : 0 });
                        }
                        if (ft.Rows.Count > 1) fov.Add(ft);
                    }
                }
                _lenses = lenses; _fov = fov; _lights = lights;
                _cameras = cams;
            }
        }

        public static List<CameraInfo> Cameras { get { LoadData(); return _cameras; } }
        public static List<LensInfo> Lenses { get { LoadData(); return _lenses; } }
        public static List<FovTable> FovTables { get { LoadData(); return _fov; } }
        public static List<JsonObject> Lights { get { LoadData(); return _lights; } }

        /// <summary>Sensor data for an emulator / catalogue model code (IS3905M, IS3905C, In-Sight 3905 ...). A colour
        /// or mono twin with the same resolution is used when only one of them is listed.</summary>
        public static CameraInfo Camera(string model)
        {
            if (string.IsNullOrWhiteSpace(model)) return null;
            var key = Setup.ModelKey(model);
            var all = Cameras;
            var hit = all.FirstOrDefault(c => Setup.ModelKey(c.Model) == key);
            if (hit != null) return hit;
            if (key.Length > 2 && (key.EndsWith("M") || key.EndsWith("C")))
            {
                var twin = key.Substring(0, key.Length - 1);
                hit = all.FirstOrDefault(c => { var k = Setup.ModelKey(c.Model); return k.Length == key.Length && k.StartsWith(twin); });
                if (hit != null) return hit;
            }
            return all.FirstOrDefault(c => Setup.ModelKey(c.Model) == key + "M") ?? all.FirstOrDefault(c => Setup.ModelKey(c.Model).StartsWith(key));
        }

        /// <summary>The card id for a camera model or family ("IS3905M" -> is3900).</summary>
        public static string FamilyId(string model)
        {
            var k = Setup.ModelKey(model ?? "");
            if (k.StartsWith("L38")) return "l38";
            var m = Regex.Match(k, @"^(\d\d)");
            if (!m.Success) return null;
            return "is" + m.Groups[1].Value + "00";
        }

        // ------------------------------------------------------------------ cards

        public static List<Card> Cards
        {
            get
            {
                lock (Gate)
                {
                    if (_cards != null) return _cards;
                    var list = new List<Card>();
                    foreach (var kv in EmbeddedFiles("reference", ".md"))
                    {
                        var c = ParseCard(kv.Key, kv.Value);
                        if (c != null) list.Add(c);
                    }
                    _cards = list.OrderBy(c => c.Id).ToList();
                    return _cards;
                }
            }
        }

        private static Card ParseCard(string file, string text)
        {
            text = text.Replace("\r\n", "\n");
            var c = new Card { Id = Path.GetFileNameWithoutExtension(file).ToLowerInvariant() };
            if (text.StartsWith("---\n"))
            {
                var end = text.IndexOf("\n---", 4, StringComparison.Ordinal);
                if (end > 0)
                {
                    foreach (var line in text.Substring(4, end - 4).Split('\n'))
                    {
                        var i = line.IndexOf(':');
                        if (i <= 0) continue;
                        var k = line.Substring(0, i).Trim().ToLowerInvariant(); var v = line.Substring(i + 1).Trim();
                        if (k == "id" && v.Length > 0) c.Id = v.ToLowerInvariant();
                        else if (k == "title") c.Title = v;
                        else if (k == "covers") c.Covers = v;
                        else if (k == "sources") c.Sources = v;
                    }
                    text = text.Substring(text.IndexOf('\n', end + 1) + 1);
                }
            }
            c.Text = text.Trim();
            if (c.Title == null) { var h = Regex.Match(c.Text, @"^# (.+)$", RegexOptions.Multiline); c.Title = h.Success ? h.Groups[1].Value.Trim() : c.Id; }
            string head = "Overview";
            var sb = new StringBuilder();
            foreach (var line in c.Text.Split('\n'))
            {
                if (line.StartsWith("## "))
                {
                    if (sb.Length > 0) c.Sections.Add(new KeyValuePair<string, string>(head, sb.ToString().Trim()));
                    head = line.Substring(3).Trim(); sb.Clear();
                    continue;
                }
                if (line.StartsWith("# ")) continue;
                sb.AppendLine(line);
            }
            if (sb.Length > 0) c.Sections.Add(new KeyValuePair<string, string>(head, sb.ToString().Trim()));
            return c;
        }

        public static Card FindCard(string idOrModel)
        {
            if (string.IsNullOrWhiteSpace(idOrModel)) return null;
            var q = idOrModel.Trim().ToLowerInvariant();
            var card = Cards.FirstOrDefault(c => c.Id == q) ?? Cards.FirstOrDefault(c => c.Id == q.Replace(" ", "-"));
            if (card != null) return card;
            var fam = FamilyId(idOrModel);
            if (fam != null) card = Cards.FirstOrDefault(c => c.Id == fam);
            if (card != null) return card;
            return Cards.FirstOrDefault(c => (c.Title ?? "").ToLowerInvariant().Contains(q) || (c.Covers ?? "").ToLowerInvariant().Contains(q));
        }

        // ------------------------------------------------------------------ the user's documents

        private static List<RefPassage> _passages;
        private static List<RefDoc> _docs;
        private static volatile bool _building;
        private static string _status = "not indexed yet";
        private static List<string> _folders = new List<string>();

        public sealed class RefDoc
        {
            public string Path, Rel, Title, Family, Key;
            public DateTime Date;
            public bool Superseded;
            public int Passages;
            public string NewerVersion;
        }

        public static List<RefDoc> Documents { get { lock (Gate) return _docs == null ? new List<RefDoc>() : _docs.ToList(); } }
        public static string IndexStatus { get { return _status; } }
        public static List<string> Folders { get { lock (Gate) return _folders.ToList(); } }

        private static readonly string[] SkipFolderNames =
        {
            "node_modules", ".git", "AI Tools", "Competitive Literature", "Competitive Pricing", "Customer Presentations", "Pre-visit Planning",
            "Power Point Templates", "Bulletin", "Brochures", "Feasibility Examples", "Training", "FTP"
        };

        /// <summary>Default library folders: "Helpful Resources" in Documents (OneDrive or local).</summary>
        public static List<string> DetectFolders(Config cfg)
        {
            var list = new List<string>();
            foreach (var f in cfg.ReferenceFolders) if (Directory.Exists(f)) list.Add(f);
            if (list.Count > 0) return list;
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var docs = new List<string>();
            try { foreach (var d in Directory.GetDirectories(profile, "OneDrive*")) docs.Add(System.IO.Path.Combine(d, "Documents")); } catch (Exception) { }
            docs.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            foreach (var d in docs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var hr = System.IO.Path.Combine(d, "Helpful Resources");
                if (Directory.Exists(hr) && !list.Contains(hr, StringComparer.OrdinalIgnoreCase)) list.Add(hr);
            }
            return list;
        }

        /// <summary>Starts (re)indexing in the background; returns at once. Cached text makes later runs quick.</summary>
        public static void StartIndex(Config cfg)
        {
            lock (Gate)
            {
                if (_building) return;
                _building = true;
            }
            var folders = DetectFolders(cfg);
            var th = new Thread(() =>
            {
                try { BuildIndex(folders); }
                catch (Exception ex) { _status = "indexing failed: " + ex.Message; Log.Write("Reference index failed: " + ex); }
                finally { _building = false; }
            });
            th.IsBackground = true;
            th.Priority = ThreadPriority.BelowNormal;
            th.Name = "reference-index";
            th.Start();
        }

        /// <summary>Waits up to <paramref name="ms"/> for a running index build.</summary>
        public static void WaitForIndex(int ms)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (_building && sw.ElapsedMilliseconds < ms) Thread.Sleep(200);
        }

        public static bool Building { get { return _building; } }

        private static string CacheDir
        {
            get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ISVS-MCP", "reference-cache"); }
        }

        private static bool IsCloudOnly(string path)
        {
            try
            {
                var a = File.GetAttributes(path);
                return (a & FileAttributes.Offline) != 0 || ((int)a & 0x00400000) != 0 || ((int)a & 0x00040000) != 0;
            }
            catch (Exception) { return true; }
        }

        private static void BuildIndex(List<string> folders)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            _status = "indexing " + string.Join("; ", folders.ToArray());
            var files = new List<KeyValuePair<string, string>>();   // file, root
            foreach (var root in folders)
            {
                var stack = new Stack<string>();
                stack.Push(root);
                while (stack.Count > 0)
                {
                    var dir = stack.Pop();
                    string[] subs, here;
                    try { subs = Directory.GetDirectories(dir); here = Directory.GetFiles(dir); } catch (Exception) { continue; }
                    foreach (var s in subs)
                    {
                        var n = System.IO.Path.GetFileName(s);
                        if (SkipFolderNames.Any(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)) || n.StartsWith(".") ||
                            n.IndexOf("pric", StringComparison.OrdinalIgnoreCase) >= 0 || n.StartsWith("Claude-", StringComparison.OrdinalIgnoreCase)) continue;
                        stack.Push(s);
                    }
                    foreach (var f in here)
                    {
                        var ext = System.IO.Path.GetExtension(f).ToLowerInvariant();
                        if (ext != ".pdf" && ext != ".txt" && ext != ".md") continue;
                        var name = System.IO.Path.GetFileName(f);
                        if (name.IndexOf("pric", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("quote", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        files.Add(new KeyValuePair<string, string>(f, root));
                    }
                }
            }
            Directory.CreateDirectory(CacheDir);
            var docs = new List<RefDoc>();
            var passages = new List<RefPassage>();
            int extracted = 0, cached = 0, skipped = 0, failed = 0;
            foreach (var kv in files)
            {
                var f = kv.Key;
                FileInfo fi;
                try { fi = new FileInfo(f); } catch (Exception) { continue; }
                var hash = Hash(f.ToLowerInvariant() + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks);
                var cache = System.IO.Path.Combine(CacheDir, hash + ".txt");
                string text = null;
                if (File.Exists(cache)) { try { text = File.ReadAllText(cache, Encoding.UTF8); cached++; } catch (Exception) { } }
                if (text == null)
                {
                    if (IsCloudOnly(f)) { skipped++; continue; }
                    try
                    {
                        text = f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? PdfText.Extract(f, 90000) : File.ReadAllText(f, Encoding.UTF8);
                        File.WriteAllText(cache, text, new UTF8Encoding(false));
                        extracted++;
                    }
                    catch (Exception ex) { failed++; Log.Write("Reference: could not read " + f + ": " + ex.Message); continue; }
                }
                if (string.IsNullOrWhiteSpace(text)) continue;
                var rel = f.Substring(kv.Value.Length).TrimStart('\\');
                var top = rel.Contains("\\") ? rel.Substring(0, rel.IndexOf('\\')) : "";
                var doc = new RefDoc
                {
                    Path = f, Rel = rel, Title = System.IO.Path.GetFileNameWithoutExtension(f), Family = FamilyOfFolder(top),
                    Date = DocDate(System.IO.Path.GetFileNameWithoutExtension(f), fi.LastWriteTime)
                };
                if (Regex.IsMatch(doc.Title, "^[0-9a-f]{20,}$"))
                {
                    // a download named by its hash: the first line of the document names it
                    var first = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 8 && l.Length < 120 && l.Any(char.IsLetter));
                    if (first != null) doc.Title = Readable(first);
                }
                doc.Key = doc.Family + "|" + TitleKey(doc.Title);
                docs.Add(doc);
                int n = 0;
                foreach (var chunk in Chunks(text, 1400))
                {
                    passages.Add(new RefPassage
                    {
                        Id = "doc:" + hash.Substring(0, 10) + "#" + (n++), Title = doc.Title, Source = rel, Family = doc.Family, Text = chunk,
                        Compact = Compact(chunk), Date = doc.Date
                    });
                }
                doc.Passages = n;
                _status = "indexing: " + docs.Count + " of " + files.Count + " documents";
            }
            // newest version of each document wins
            foreach (var g in docs.GroupBy(d => d.Key).Where(g => g.Count() > 1))
            {
                var newest = g.OrderByDescending(d => d.Date).First();
                foreach (var d in g.Where(d => d != newest)) { d.Superseded = true; d.NewerVersion = newest.Rel; }
            }
            var superseded = new HashSet<string>(docs.Where(d => d.Superseded).Select(d => d.Rel), StringComparer.OrdinalIgnoreCase);
            foreach (var p in passages) p.Superseded = superseded.Contains(p.Source);
            lock (Gate) { _docs = docs; _passages = passages; _folders = folders; }
            _status = docs.Count + " documents indexed (" + passages.Count + " passages; " + extracted + " read now, " + cached + " from cache" +
                      (skipped > 0 ? ", " + skipped + " cloud-only files skipped - open them once in OneDrive to include them" : "") +
                      (failed > 0 ? ", " + failed + " unreadable" : "") + ") in " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s";
            Log.Write("Reference library: " + _status);
        }

        private static string FamilyOfFolder(string top)
        {
            var t = (top ?? "").ToLowerInvariant().Replace(" ", "");
            if (Regex.IsMatch(t, @"^is\d{4}$")) return t.Substring(0, 4) + "00";
            if (t == "l38") return "l38";
            if (t == "accessories" || t == "moritex" || t == "apgenclosures") return "accessories";
            if (t.Contains("communication") || t == "cognexaop") return "communications";
            if (t == "isvstools") return "vision-suite-tools";
            return t.Length == 0 ? "general" : t;
        }

        private static readonly Regex DateRx1 = new Regex(@"(?<!\d)(0?[1-9]|1[0-2])[-_.](20\d\d)(?!\d)");               // 04-2024
        private static readonly Regex DateRx2 = new Regex(@"(?<!\d)(20\d\d)[-_.](0?[1-9]|1[0-2])(?:[-_.](\d\d?))?(?!\d)"); // 2024-07, 2023 11 01
        private static readonly Regex DateRx3 = new Regex(@"(?<!\d)(0?[1-9]|1[0-2])[-_.](\d\d?)[-_.](\d\d)(?!\d)");       // 7-26-24
        private static readonly Regex VersionRx = new Regex(@"(?i)(?<![a-z])v(\d+(?:\.\d+)*)");

        /// <summary>The document's date from its name (04-2024, 2024-07-24, 7-26-24) or else the file date; a
        /// version number (v1.1) nudges it so v1.1 sorts after v1.0.</summary>
        private static DateTime DocDate(string name, DateTime fileDate)
        {
            DateTime d = DateTime.MinValue;
            var m = DateRx2.Match(name);
            if (m.Success) d = new DateTime(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? Math.Min(28, int.Parse(m.Groups[3].Value)) : 1);
            else if ((m = DateRx1.Match(name)).Success) d = new DateTime(int.Parse(m.Groups[2].Value), int.Parse(m.Groups[1].Value), 1);
            else if ((m = DateRx3.Match(name)).Success) d = new DateTime(2000 + int.Parse(m.Groups[3].Value), int.Parse(m.Groups[1].Value), Math.Min(28, int.Parse(m.Groups[2].Value)));
            if (d == DateTime.MinValue) d = fileDate;
            var v = VersionRx.Match(name);
            if (v.Success)
            {
                double ver;
                if (double.TryParse(v.Groups[1].Value.Split('.').Take(2).Aggregate((a, b) => a + "." + b), NumberStyles.Float, CultureInfo.InvariantCulture, out ver)) d = d.AddMinutes(ver * 10);
            }
            return d;
        }

        private static string TitleKey(string title)
        {
            var t = title.ToLowerInvariant();
            t = DateRx2.Replace(t, " "); t = DateRx1.Replace(t, " "); t = DateRx3.Replace(t, " "); t = VersionRx.Replace(t, " ");
            t = Regex.Replace(t, @"\(\d+\)|\bcopy\b|\brev\d*\b|\b(en|eng)\b", " ");
            return Regex.Replace(t, @"[^a-z0-9]+", "");
        }

        private static string Hash(string s)
        {
            using (var sha = System.Security.Cryptography.SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>Lower-case letters and digits only: "Mounting the Vision System" and "MountingtheVisionSystem" match.</summary>
        public static string Compact(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s) if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            return sb.ToString();
        }

        private static IEnumerable<string> Chunks(string text, int size)
        {
            var paras = text.Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries);
            var sb = new StringBuilder();
            foreach (var p in paras)
            {
                var para = p.Trim();
                if (para.Length == 0) continue;
                if (sb.Length > 0 && sb.Length + para.Length > size) { yield return sb.ToString(); sb.Clear(); }
                while (para.Length > size * 2)
                {
                    var cut = para.LastIndexOfAny(new[] { '.', ' ' }, size);
                    if (cut < size / 2) cut = size;
                    if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
                    yield return para.Substring(0, cut + 1);
                    para = para.Substring(cut + 1).Trim();
                }
                if (sb.Length > 0) sb.Append("\n\n");
                sb.Append(para);
            }
            if (sb.Length > 0) yield return sb.ToString();
        }

        /// <summary>Puts spaces back where a PDF lost them ("MountingtheVisionSystem" -> "Mountingthe Vision System"):
        /// only applied to text with almost no spaces.</summary>
        public static string Readable(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var words = s.Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length > 0 && words.Average(w => w.Length) < 10) return s;
            s = Regex.Replace(s, @"(?<=[a-z])(?=[A-Z])", " ");
            s = Regex.Replace(s, @"(?<=[a-zA-Z])(?=\d)|(?<=\d)(?=[A-Za-z]{2})", " ");
            s = Regex.Replace(s, @"(?<=[.,;:)])(?=[A-Za-z(])", " ");
            return s;
        }

        // ------------------------------------------------------------------ search

        public sealed class Hit
        {
            public RefPassage Passage;
            public double Score;
            public string Snippet;
        }

        private static List<RefPassage> CardPassages()
        {
            var list = new List<RefPassage>();
            foreach (var c in Cards)
                for (int i = 0; i < c.Sections.Count; i++)
                {
                    var text = c.Sections[i].Value;
                    list.Add(new RefPassage
                    {
                        Id = "card:" + c.Id + "#" + i, Title = c.Title + " - " + c.Sections[i].Key, Source = "reference card " + c.Id, Family = c.Id,
                        Text = text, Compact = Compact(c.Sections[i].Key + " " + text), Curated = true, Date = DateTime.Now
                    });
                }
            return list;
        }

        private static List<RefPassage> _cardPassages;

        public static List<Hit> Search(string query, string family, int limit, bool includeDocs)
        {
            var terms = Regex.Split((query ?? "").ToLowerInvariant(), @"[^a-z0-9.]+").Select(t => t.Trim('.')).Where(t => t.Length > 1 && !Stop.Contains(t)).Distinct().Select(Compact).Where(t => t.Length > 1).ToList();
            if (terms.Count == 0) return new List<Hit>();
            var phrase = Compact(query ?? "");
            if (_cardPassages == null) _cardPassages = CardPassages();
            var pool = new List<RefPassage>(_cardPassages);
            if (includeDocs) lock (Gate) if (_passages != null) pool.AddRange(_passages);
            // document frequency per term
            var idf = new Dictionary<string, double>();
            foreach (var t in terms)
            {
                int df = pool.Count(p => p.Compact.Contains(t));
                idf[t] = Math.Log(1 + (pool.Count + 1.0) / (df + 1.0));
            }
            var fam = family == null ? null : (FamilyId(family) ?? family.ToLowerInvariant());
            var hits = new List<Hit>();
            foreach (var p in pool)
            {
                double score = 0; int matched = 0;
                foreach (var t in terms)
                {
                    int c = Count(p.Compact, t, 30);
                    if (c == 0) continue;
                    matched++;
                    score += idf[t] * (1 + Math.Log(c));
                }
                if (matched == 0) continue;
                score *= 0.35 + 0.65 * matched / terms.Count;
                if (phrase.Length > 5 && p.Compact.Contains(phrase)) score += 6;
                if (Compact(p.Title).Contains(terms[0])) score += 1.5;
                if (p.Curated) score *= 1.35;
                if (p.Superseded) score *= 0.55;
                if (fam != null)
                {
                    if (p.Family == fam) score *= 1.8;
                    else if (Regex.IsMatch(p.Family ?? "", @"^(is\d{4}|l38)$")) score *= 0.45;
                }
                hits.Add(new Hit { Passage = p, Score = score });
            }
            var top = hits.OrderByDescending(h => h.Score).Take(limit).ToList();
            foreach (var h in top) h.Snippet = Snippet(h.Passage.Text, terms, 320);
            return top;
        }

        private static readonly HashSet<string> Stop = new HashSet<string> { "the", "and", "for", "with", "how", "what", "which", "of", "to", "in", "on", "is", "a", "an", "do", "does", "can", "i" };

        private static int Count(string hay, string needle, int max)
        {
            int n = 0, i = 0;
            while (n < max && (i = hay.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static string Snippet(string text, List<string> terms, int len)
        {
            // map positions in the compact text back to the original
            var map = new List<int>(text.Length);
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
                if (char.IsLetterOrDigit(text[i])) { sb.Append(char.ToLowerInvariant(text[i])); map.Add(i); }
            var compact = sb.ToString();
            int best = -1;
            foreach (var t in terms) { var i = compact.IndexOf(t, StringComparison.Ordinal); if (i >= 0 && (best < 0 || i < best)) best = i; }
            int start = best < 0 ? 0 : Math.Max(0, map[best] - len / 3);
            var s = text.Substring(start, Math.Min(len, text.Length - start)).Replace('\n', ' ');
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return Readable((start > 0 ? "…" : "") + s + (start + len < text.Length ? "…" : ""));
        }

        public static RefPassage Passage(string id, out List<RefPassage> neighbours)
        {
            neighbours = new List<RefPassage>();
            if (string.IsNullOrEmpty(id)) return null;
            if (_cardPassages == null) _cardPassages = CardPassages();
            var all = new List<RefPassage>(_cardPassages);
            lock (Gate) if (_passages != null) all.AddRange(_passages);
            int idx = all.FindIndex(p => p.Id == id);
            if (idx < 0) return null;
            var hash = id.Substring(0, id.IndexOf('#') + 1);
            for (int k = idx + 1; k < all.Count && k <= idx + 2; k++) if (all[k].Id.StartsWith(hash)) neighbours.Add(all[k]);
            return all[idx];
        }
    }
}
