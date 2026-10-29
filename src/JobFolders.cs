using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    /// <summary>
    /// A new job gets its own folder inside the project, so nothing mixes with what the customer's folder already
    /// holds:
    ///
    ///   &lt;project&gt;\&lt;Name&gt;-Claude-&lt;MMdd-HHmm&gt;\
    ///       &lt;Name&gt;.jobx          the job Vision Suite saved and signed
    ///       images.json            which of the original images are the training set and which are held back for testing
    ///       Claude-Designs, Claude-Docs, Claude-Runs, Claude-Backups
    ///
    /// Images are never copied: images.json lists the originals, so a 270 MB image set costs nothing extra on disk
    /// or in OneDrive.
    /// </summary>
    public static class JobFolders
    {
        public const string Marker = "-Claude-";

        public static bool IsJobFolder(string folder)
        {
            return !string.IsNullOrEmpty(folder) && Path.GetFileName(folder.TrimEnd('\\')).IndexOf(Marker, StringComparison.OrdinalIgnoreCase) > 0;
        }

        /// <summary>The job folder (&lt;Name&gt;-Claude-&lt;MMdd-HHmm&gt;) a job file lies in, when that folder is inside
        /// <paramref name="project"/>; null for a job of the customer's own, or one in another project. A job chosen in
        /// a new project brings its folder's labels, plan and builds with it.</summary>
        public static string FolderOfJob(string job, string project)
        {
            if (string.IsNullOrEmpty(job) || string.IsNullOrEmpty(project)) return null;
            string dir;
            try { dir = Path.GetDirectoryName(Path.GetFullPath(job)); }
            catch (Exception) { return null; }
            return IsJobFolder(dir) && Setup.IsInside(dir, project) ? dir : null;
        }

        public static string Slug(string name)
        {
            var sb = new StringBuilder();
            foreach (var ch in (name ?? "").Trim())
            {
                if (char.IsLetterOrDigit(ch)) sb.Append(ch);
                else if ((ch == ' ' || ch == '-' || ch == '_' || ch == '.') && sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
            }
            var s = sb.ToString().Trim('-');
            if (s.EndsWith("-jobx", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 5);
            if (s.Length > 40) s = s.Substring(0, 40).TrimEnd('-');
            return s.Length == 0 ? "Job" : s;
        }

        /// <summary>Creates &lt;project&gt;\&lt;Name&gt;-Claude-&lt;MMdd-HHmm&gt; (with -2, -3 ... if it exists).</summary>
        public static string Create(string project, string name)
        {
            var stamp = DateTime.Now.ToString("MMdd-HHmm");
            var baseName = Slug(name) + Marker + stamp;
            var dir = Path.Combine(project, baseName);
            for (int n = 2; Directory.Exists(dir); n++) dir = Path.Combine(project, baseName + "-" + n);
            Directory.CreateDirectory(dir);
            return dir;
        }

        // ------------------------------------------------------------------ image sets

        public sealed class ImageSets
        {
            public string Folder;            // the job folder holding images.json
            public string Source;            // where the originals are
            public List<string> Train = new List<string>(), Test = new List<string>();
            public string Created, Note;
            public int Width, Height;
            /// <summary>The class of each image ("forward", "good", "none" ...), keyed as in the train and test lists
            /// (relative to Source), and the classes in their order. Gates compare run results with these labels.</summary>
            public Dictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public List<string> Classes = new List<string>();
            /// <summary>Images of the source folder left out of both sets, with why ("3024x4032 colour, not like the
            /// camera images", "left out by the user"), keyed like the labels. They are not "new" images later.</summary>
            public Dictionary<string, string> Excluded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            /// <summary>Images of <paramref name="files"/> (the source folder's images now) that neither set lists and
            /// that were not left out: added after the sets were made, e.g. recorded on the real camera.</summary>
            public List<string> NotListed(IEnumerable<string> files)
            {
                var known = new HashSet<string>(Train.Concat(Test), StringComparer.OrdinalIgnoreCase);
                return files.Where(f => !known.Contains(f) && !Excluded.ContainsKey(Key(f))).ToList();
            }

            /// <summary>Images the sets list that are no longer on disk (deleted or moved since).</summary>
            public List<string> Gone()
            {
                return Train.Concat(Test).Where(f => { try { return !File.Exists(f); } catch (Exception) { return false; } }).ToList();
            }

            /// <summary>Every image in name order - the numbering a contact sheet of the whole set shows.</summary>
            public List<string> All { get { return Train.Concat(Test).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList(); } }

            public List<string> Get(string which)
            {
                switch ((which ?? "").ToLowerInvariant())
                {
                    case "train": case "training": return Train.ToList();
                    case "test": case "testing": case "validation": return Test.ToList();
                    case "all": return All;
                }
                return null;
            }

            public string SetOf(string file)
            {
                if (Train.Any(f => string.Equals(f, file, StringComparison.OrdinalIgnoreCase))) return "train";
                if (Test.Any(f => string.Equals(f, file, StringComparison.OrdinalIgnoreCase))) return "test";
                return null;
            }

            /// <summary>"train", "test" or null for an image given by file name, with or without its extension (a run
            /// reports images by name).</summary>
            public string SetOfName(string name)
            {
                if (string.IsNullOrEmpty(name)) return null;
                var n = Path.GetFileName(name);
                Func<string, bool> same = f => string.Equals(Path.GetFileName(f), n, StringComparison.OrdinalIgnoreCase) ||
                                               string.Equals(Path.GetFileNameWithoutExtension(f), n, StringComparison.OrdinalIgnoreCase);
                if (Train.Any(same)) return "train";
                if (Test.Any(same)) return "test";
                return null;
            }

            /// <summary>The key an image has in images.json: its path relative to Source.</summary>
            public string Key(string file)
            {
                var src = (Source ?? "").TrimEnd('\\') + "\\";
                return file != null && file.StartsWith(src, StringComparison.OrdinalIgnoreCase) ? file.Substring(src.Length) : file;
            }

            /// <summary>The label of an image given by path, relative key, file name or file name without extension
            /// (a run reports images by name); null when it has none.</summary>
            public string LabelOf(string image)
            {
                if (string.IsNullOrEmpty(image) || Labels.Count == 0) return null;
                string v;
                if (Labels.TryGetValue(Key(image), out v)) return v;
                var name = Path.GetFileName(image);
                foreach (var kv in Labels)
                {
                    var k = Path.GetFileName(kv.Key);
                    if (string.Equals(k, name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(Path.GetFileNameWithoutExtension(k), name, StringComparison.OrdinalIgnoreCase)) return kv.Value;
                }
                return null;
            }
        }

        public static string ManifestPath(string jobFolder) { return Path.Combine(jobFolder, "images.json"); }

        public static ImageSets Load(string jobFolder)
        {
            if (string.IsNullOrEmpty(jobFolder)) return null;
            var p = ManifestPath(jobFolder);
            if (!File.Exists(p)) return null;
            try
            {
                var o = Json.Parse(File.ReadAllText(p, Encoding.UTF8)) as JsonObject;
                if (o == null) return null;
                // one spelling of the source folder, so the image keys and labels match whatever slashes the file has
                var source = o.Str("source");
                if (!string.IsNullOrEmpty(source) && Path.IsPathRooted(source)) source = Path.GetFullPath(source);
                var s = new ImageSets { Folder = jobFolder, Source = source, Created = o.Str("created"), Note = o.Str("note") };
                Func<string, string> full = f => Path.IsPathRooted(f) ? f : Path.GetFullPath(Path.Combine(s.Source ?? jobFolder, f));
                s.Train = (o.Arr("train") ?? new List<object>()).Select(x => full(Json.AsString(x))).ToList();
                s.Test = (o.Arr("test") ?? new List<object>()).Select(x => full(Json.AsString(x))).ToList();
                var size = o.Arr("size");
                if (size != null && size.Count == 2) { s.Width = Json.AsInt(size[0]); s.Height = Json.AsInt(size[1]); }
                var labels = o.Obj("labels");
                if (labels != null) foreach (var kv in labels) if (kv.Value != null) s.Labels[kv.Key] = Json.AsString(kv.Value);
                s.Classes = (o.Arr("classes") ?? new List<object>()).Select(Json.AsString).Where(x => !string.IsNullOrEmpty(x)).ToList();
                var excluded = o.Obj("excluded");
                if (excluded != null) foreach (var kv in excluded) s.Excluded[kv.Key] = Json.AsString(kv.Value) ?? "";
                return s;
            }
            catch (Exception ex) { Log.Write("Could not read " + p + ": " + ex.Message); return null; }
        }

        public static void Save(ImageSets s)
        {
            Func<string, string> rel = f =>
            {
                var src = (s.Source ?? "").TrimEnd('\\') + "\\";
                return f.StartsWith(src, StringComparison.OrdinalIgnoreCase) ? f.Substring(src.Length) : f;
            };
            var o = new JsonObject();
            o["about_this_file"] = "Which of the original images Claude develops the job on (train) and which are held back to measure how well it works (test). " +
                                   "The images are not copied; paths are relative to 'source'.";
            o["created"] = s.Created ?? DateTime.Now.ToString("s");
            o["source"] = s.Source;
            if (s.Width > 0) o["size"] = Json.Arr(s.Width, s.Height);
            if (!string.IsNullOrEmpty(s.Note)) o["note"] = s.Note;
            o["train"] = s.Train.Select(rel).Cast<object>().ToList();
            o["test"] = s.Test.Select(rel).Cast<object>().ToList();
            if (s.Labels.Count > 0)
            {
                var labels = new JsonObject();
                foreach (var f in s.Train.Concat(s.Test).Select(rel)) { string v; if (s.Labels.TryGetValue(f, out v)) labels[f] = v; }
                o["labels"] = labels;
            }
            if (s.Classes.Count > 0) o["classes"] = s.Classes.Cast<object>().ToList();
            if (s.Excluded.Count > 0)
            {
                // left out of both sets on purpose: never offered again as new images
                var excluded = new JsonObject();
                foreach (var kv in s.Excluded.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)) excluded[kv.Key] = kv.Value;
                o["excluded"] = excluded;
            }
            Directory.CreateDirectory(s.Folder);
            File.WriteAllText(ManifestPath(s.Folder), Json.Write(o, true), new UTF8Encoding(false));
        }

        /// <summary>Picks <paramref name="count"/> files spread evenly over the (name-sorted, so usually time-ordered) list.</summary>
        public static List<string> Spread(List<string> files, int count)
        {
            var list = new List<string>();
            if (files.Count == 0 || count <= 0) return list;
            if (count >= files.Count) return files.ToList();
            for (int i = 0; i < count; i++)
            {
                var idx = (int)Math.Round((i + 0.5) * files.Count / count - 0.5);
                idx = Math.Max(0, Math.Min(files.Count - 1, idx));
                if (!list.Contains(files[idx])) list.Add(files[idx]);
            }
            return list;
        }

        /// <summary>The default split: 80 % of the images for training, 20 % held back for the test (at least one image
        /// in each set). Claude adapts it to the tools and the data (see image_sets).</summary>
        public static int DefaultTrainCount(int total)
        {
            if (total <= 1) return total;
            return Math.Max(1, Math.Min(total - 1, (int)Math.Round(total * 0.8)));
        }

        // ------------------------------------------------------------------ images not like the camera's

        /// <summary>What an image file is, from its header: its size, mono or colour, and the device that took it when the
        /// file says (phones and photo cameras write their make and model; machine-vision images carry none).</summary>
        public sealed class ImageKind
        {
            public int Width, Height;
            public bool Colour;
            public string Device;
            public string Describe() { return Width + "x" + Height + (Colour ? " colour" : " mono"); }
        }

        /// <summary>The kind of an image, read from its header only (nothing is decoded); null when it cannot be read.</summary>
        public static ImageKind KindOf(string file)
        {
            try
            {
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var img = System.Drawing.Image.FromStream(fs, false, false))
                {
                    var k = new ImageKind { Width = img.Width, Height = img.Height, Colour = IsColour(img) };
                    var device = (ExifText(img, 0x010F) + " " + ExifText(img, 0x0110)).Trim();
                    if (device.Length > 0) k.Device = device;
                    return k;
                }
            }
            catch (Exception) { return null; }
        }

        /// <summary>Mono: a grey-scale format, or an indexed one whose palette is all grey (a mono camera's BMP). Colour
        /// otherwise, even when the picture itself is grey (a 24-bit photo).</summary>
        static bool IsColour(System.Drawing.Image img)
        {
            var f = img.PixelFormat;
            if (f == System.Drawing.Imaging.PixelFormat.Format16bppGrayScale) return false;
            if ((f & System.Drawing.Imaging.PixelFormat.Indexed) != 0)
            {
                try { return img.Palette.Entries.Any(c => c.R != c.G || c.G != c.B); }
                catch (Exception) { return false; }
            }
            return true;
        }

        static string ExifText(System.Drawing.Image img, int id)
        {
            try
            {
                if (!img.PropertyIdList.Contains(id)) return "";
                var v = img.GetPropertyItem(id).Value;
                return v == null ? "" : Encoding.ASCII.GetString(v).Trim('\0', ' ');
            }
            catch (Exception) { return ""; }
        }

        /// <summary>
        /// The images that are not like the others: another size or colour than most of them (the camera's images, the
        /// kind more than half the images have), or a file that cannot be read as an image. Keyed by file, with why
        /// ("3024x4032 colour, not like the camera images (2448x2048 mono); Apple iPhone 12"). Empty when no kind holds
        /// more than half the images: then nothing is the odd one out. <paramref name="camera"/> is the camera images'
        /// kind (null then).
        /// </summary>
        public static Dictionary<string, string> OddImages(List<string> files, out ImageKind camera)
        {
            camera = null;
            var odd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var kinds = files.Select(f => new KeyValuePair<string, ImageKind>(f, KindOf(f))).ToList();
            var top = kinds.Where(kv => kv.Value != null).GroupBy(kv => kv.Value.Describe()).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (top == null || top.Count() * 2 <= files.Count) return odd;
            camera = top.First().Value;
            foreach (var kv in kinds)
            {
                if (kv.Value == null) odd[kv.Key] = "cannot be read as an image";
                else if (kv.Value.Describe() != camera.Describe())
                    odd[kv.Key] = kv.Value.Describe() + ", not like the camera images (" + camera.Describe() + ")" + (kv.Value.Device != null ? "; " + kv.Value.Device : "");
            }
            return odd;
        }

        // ------------------------------------------------------------------ filmstrip playback folders

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateHardLink(string newFile, string existingFile, IntPtr security);

        /// <summary>Six hex characters of SHA-1: a short, stable name part for a list of files.</summary>
        public static string ShortHash(string s)
        {
            using (var sha = System.Security.Cryptography.SHA1.Create())
                return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(s ?? ""))).Replace("-", "").Substring(0, 6).ToLowerInvariant();
        }

        /// <summary>
        /// A folder holding exactly <paramref name="files"/>, for Vision Suite's Record/Playback open-folder button
        /// (which plays a whole folder), when the images' own folder will not do (<see cref="RealFolder"/>). It lives in
        /// %TEMP%\ISVS-MCP\playback (<see cref="Housekeeping.PlaybackRoot"/>), outside OneDrive, and is made of hard
        /// links: second names for the same files, so it takes no disk space (a copy only if a link is impossible, e.g.
        /// across drives).
        /// </summary>
        public static string PlaybackFolder(string name, List<string> files)
        {
            var dir = Path.Combine(Housekeeping.PlaybackRoot, Slug(name));
            if (Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir)) { try { File.Delete(f); } catch (Exception) { } }
            Directory.CreateDirectory(dir);
            int copied = 0;
            foreach (var f in files)
            {
                var target = Path.Combine(dir, Path.GetFileName(f));
                if (File.Exists(target)) continue;
                if (!CreateHardLink(target, f, IntPtr.Zero)) { File.Copy(f, target, true); copied++; }
            }
            if (copied > 0) Log.Write("Playback folder " + dir + ": " + copied + " file(s) copied (hard links not possible)");
            // folders of other jobs not used for two weeks go (the server's start prunes them too)
            Housekeeping.PrunePlayback(Housekeeping.PlaybackDays, dir);
            return dir;
        }

        /// <summary>
        /// The images' own folder, when every one of <paramref name="files"/> lies in the same folder: the folder the user
        /// loads into the Record/Playback filmstrip (its Select directory button) to play them back. Null when they lie in
        /// several folders. <paramref name="all"/>: the folder's images in name order (the order Vision Suite loads them in),
        /// other images of the folder included.
        /// </summary>
        public static string RealFolder(List<string> files, out List<string> all)
        {
            all = null;
            var dirs = (files ?? new List<string>()).Select(f => Path.GetDirectoryName(Path.GetFullPath(f))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (dirs.Count != 1 || !Directory.Exists(dirs[0])) return null;
            all = Directory.GetFiles(dirs[0]).Where(ImageTools.IsImage).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            return dirs[0];
        }

        // ------------------------------------------------------------------ housekeeping

        /// <summary>Keeps the newest <paramref name="keep"/> backups per job name in a Claude-Backups folder.</summary>
        public static int PruneBackups(string backupFolder, int keep)
        {
            if (string.IsNullOrEmpty(backupFolder) || !Directory.Exists(backupFolder)) return 0;
            int removed = 0;
            try
            {
                var groups = Directory.GetFiles(backupFolder, "*.jobx")
                    .GroupBy(f => { var n = Path.GetFileNameWithoutExtension(f); var i = n.IndexOf("_backup_", StringComparison.OrdinalIgnoreCase); return i > 0 ? n.Substring(0, i) : n; },
                             StringComparer.OrdinalIgnoreCase);
                foreach (var g in groups)
                    foreach (var old in g.OrderByDescending(f => File.GetLastWriteTimeUtc(f)).Skip(keep))
                    {
                        try { File.Delete(old); removed++; } catch (Exception) { }
                    }
            }
            catch (Exception ex) { Log.Write("Could not prune backups: " + ex.Message); }
            return removed;
        }
    }
}
