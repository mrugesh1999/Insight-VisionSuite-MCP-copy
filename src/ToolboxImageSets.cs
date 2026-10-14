using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    /// <summary>Image sets (training / held-back test images), contact sheets and the Record/Playback filmstrip.</summary>
    public sealed partial class Toolbox
    {
        private void RegisterImageSetTools(McpServer server)
        {
            server.Tools.Add(new ToolDef
            {
                Name = "image_sets",
                Title = "Training and test images",
                ReadOnly = false,
                Description =
                    "Splits the customer's images into a TRAINING set (develop and tune the job on these only: 5-15 images that cover every class and " +
                    "variation, e.g. each orientation x each colour plus odd cases) and a held-back TEST set (everything else, run once at the end to " +
                    "measure accuracy and speed honestly). action 'create' makes the job's own folder <project>\\<Name>-Claude-<MMdd-HHmm> (if it has none " +
                    "yet) and writes images.json there; the images themselves are never copied. Pick 'train' yourself after looking at a contact_sheet " +
                    "(file names or numbers), or give train_count for an even spread. 'move' moves images between the sets, 'show' lists them, " +
                    "'filmstrip' loads a set into Vision Suite's Record/Playback filmstrip. Then use images='train' / 'test' in vision_suite_run_images, " +
                    "contact_sheet and view_image.",
                InputSchema = S.Object(S.Props(
                    "action", S.Enum("What to do (default show).", "create", "show", "move", "filmstrip"),
                    "name", S.Str("create: the application / job name for the new job folder, e.g. 'Cap-Orientation'."),
                    "images", S.Str("create: folder with the customer's images (default: the test images chosen in Quick Start). filmstrip: 'train', 'test' or 'all'."),
                    "train", S.StrArray("create / move: images for the training set - file names, paths or 1-based numbers from the contact sheet."),
                    "test", S.StrArray("move: images to move to the test set."),
                    "train_count", S.Int("create: pick this many training images spread evenly when 'train' is not given (default 20 %, 5-15).", 1, 200),
                    "note", S.Str("create: why these images were chosen (kept in images.json and the report).")))
                ,
                Handler = ImageSetsTool
            });
            server.Tools.Add(new ToolDef
            {
                Name = "contact_sheet",
                Title = "Contact sheet",
                Meta = UiMeta(WalkthroughUi),
                Description =
                    "One picture with many images as numbered thumbnails - the fast, local way to look through a whole image set (sort by orientation, " +
                    "colour, defect type, lighting) without opening each image or uploading anything. images: 'train', 'test', 'all', a folder or files " +
                    "(default: the project's test images). In Claude Desktop it shows large in the chat with your note; write in 'note' what you are " +
                    "looking for and what you see, so the user can follow along.",
                InputSchema = S.Object(S.Props(
                    "images", S.StrArray("'train', 'test', 'all', a folder, or image files."),
                    "start", S.Int("First image (1-based) for long sets (default 1).", 1),
                    "count", S.Int("How many images (default 24, max 60).", 1, 60),
                    "columns", S.Int("Thumbnails per row (default: about square).", 1, 12),
                    "thumb", S.Int("Thumbnail width in pixels (default 260).", 80, 600),
                    "title", S.Str("Short title shown above the sheet in the chat, e.g. 'All 54 cap images'."),
                    "note", S.Str("What you are checking and what you notice - shown with the sheet in the chat."))),
                Handler = ContactSheet
            });
            server.Tools.Add(new ToolDef
            {
                Name = "vision_suite_filmstrip",
                Title = "Load filmstrip",
                ReadOnly = false,
                Description = "Loads images into Vision Suite's Record/Playback filmstrip with its open-folder button, so the user (or vision_suite_run_images " +
                              "frames=...) can play them back: images 'train', 'test', 'all' or a folder. A set is presented as a folder of hard links (no copies). " +
                              "Tell the user not to touch Vision Suite meanwhile.",
                InputSchema = S.Object(S.Props("images", S.Str("'train', 'test', 'all', a folder, or a list of image files (e.g. one class of a labelled set).")), "images"),
                Handler = a => ImageSetsTool(Json.Obj("action", "filmstrip", "images", a["images"]))
            });
            server.Tools.Add(new ToolDef
            {
                Name = "image_preview",
                Title = "Image preview (panel)",
                Meta = AppOnly(),
                Description = "One image, downscaled, for the in-chat image walkthrough panel. Not for the model: use view_image.",
                InputSchema = S.Object(S.Props("path", S.Str("Image path."), "max_size", S.Int("Longest side (default 1600).", 100, 4096)), "path"),
                Handler = a =>
                {
                    string mime; int w, h; double scale; Size src;
                    var p = ResolveImage(a.Str("path"));
                    var bytes = ImageTools.Render(p, null, Json.AsInt(a["max_size"] ?? 1600, 1600), 1, false, new List<Overlay>(), "jpeg", out mime, out w, out h, out scale, out src);
                    var r = new ToolResult().Image(bytes, mime).Text(Path.GetFileName(p) + " " + src.Width + "x" + src.Height);
                    r.Structured = Json.Obj("name", Path.GetFileName(p), "width", src.Width, "height", src.Height);
                    return r;
                }
            });
        }

        // ------------------------------------------------------------------ resolving sets

        private JobFolders.ImageSets CurrentSets()
        {
            if (Cfg.JobFolder != null && Directory.Exists(Cfg.JobFolder)) return JobFolders.Load(Cfg.JobFolder);
            return null;
        }

        /// <summary>'train' / 'test' / 'all', folders and files -> image files (name order within a folder).</summary>
        private List<string> ResolveImageList(IEnumerable<string> specs)
        {
            var list = new List<string>();
            var sets = CurrentSets();
            foreach (var s in specs.Where(x => !string.IsNullOrWhiteSpace(x)))
            {
                var named = sets == null ? null : sets.Get(s);
                if (named != null) { list.AddRange(named); continue; }
                if (s == "train" || s == "test" || s == "all") throw new ToolException("No image sets yet: create them with image_sets action='create'.");
                var p = ResolveInProject(s);
                if (Directory.Exists(p)) list.AddRange(Directory.GetFiles(p).Where(ImageTools.IsImage).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
                else list.Add(p);
            }
            if (list.Count == 0 && !specs.Any())
            {
                var folder = Cfg.DefaultImages;
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) throw new ToolException("No images given and no test images chosen yet (Quick Start).");
                list.AddRange(Directory.GetFiles(folder).Where(ImageTools.IsImage).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        // ------------------------------------------------------------------ image_sets

        private ToolResult ImageSetsTool(JsonObject args)
        {
            var action = args.Str("action") ?? "show";
            var sets = CurrentSets();
            switch (action)
            {
                case "create":
                    {
                        if (string.IsNullOrEmpty(Cfg.DefaultProject) || !Session.ProjectConfirmed)
                            throw new ToolException("Choose the project folder first (the Quick Start panel, or workspace_setup action='choose').");
                        var source = args.Has("images") ? ResolveInProject(args.Str("images")) : Cfg.DefaultImages;
                        if (string.IsNullOrEmpty(source) || !Directory.Exists(source)) throw new ToolException("images must be the folder with the customer's images.");
                        var files = Directory.GetFiles(source).Where(ImageTools.IsImage).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                        if (files.Count < 2) throw new ToolException("Need at least 2 images in " + Cfg.Display(source) + " to make a training and a test set.");
                        var folder = Cfg.JobFolder;
                        if (folder == null || !Directory.Exists(folder) || !Setup.IsInside(folder, Cfg.DefaultProject))
                        {
                            var name = args.Str("name");
                            if (string.IsNullOrWhiteSpace(name)) throw new ToolException("Give the application / job name (name), e.g. 'Cap-Orientation': it names the new job folder.");
                            folder = JobFolders.Create(Cfg.DefaultProject, name);
                            Cfg.JobFolder = folder;
                            Cfg.DefaultJob = NewJobChoice;
                            Session.Note("folder", "New job folder " + Cfg.Display(folder));
                        }
                        var train = args.Arr("train") != null ? Pick(files, args.Arr("train").Select(Json.AsString)) :
                                    JobFolders.Spread(files, Json.AsInt(args["train_count"] ?? JobFolders.DefaultTrainCount(files.Count), JobFolders.DefaultTrainCount(files.Count)));
                        if (train.Count == 0) throw new ToolException("The training set is empty.");
                        var s = new JobFolders.ImageSets { Folder = folder, Source = source, Note = args.Str("note"), Train = train, Test = files.Where(f => !train.Contains(f)).ToList() };
                        var size = Setup.Images(files[0]);
                        s.Width = size.Width; s.Height = size.Height;
                        JobFolders.Save(s);
                        Cfg.DefaultImages = source;
                        try { Cfg.Save(); } catch (Exception) { }
                        Session.Note("sets", "Image sets: " + s.Train.Count + " training, " + s.Test.Count + " test");
                        return DescribeSets(s, "Created the image sets.");
                    }
                case "move":
                    {
                        if (sets == null) throw new ToolException("No image sets yet: action='create' first.");
                        var all = sets.All;
                        foreach (var f in Pick(all, (args.Arr("train") ?? new List<object>()).Select(Json.AsString))) { sets.Test.Remove(f); if (!sets.Train.Contains(f)) sets.Train.Add(f); }
                        foreach (var f in Pick(all, (args.Arr("test") ?? new List<object>()).Select(Json.AsString))) { sets.Train.Remove(f); if (!sets.Test.Contains(f)) sets.Test.Add(f); }
                        sets.Train = all.Where(sets.Train.Contains).ToList();
                        sets.Test = all.Where(sets.Test.Contains).ToList();
                        JobFolders.Save(sets);
                        Session.Note("sets", "Image sets: " + sets.Train.Count + " training, " + sets.Test.Count + " test");
                        return DescribeSets(sets, "Updated the image sets.");
                    }
                case "filmstrip":
                    {
                        // one name (a set or a folder) or a list of image files
                        var list = args["images"] as List<object>;
                        var specs = list != null ? list.Select(Json.AsString).ToList() : new List<string> { args.Str("images") ?? "test" };
                        var which = list != null ? (list.Count == 1 ? Path.GetFileName(specs[0]) : list.Count + " images") : specs[0];
                        var files = ResolveImageList(specs);
                        if (files.Count == 0) throw new ToolException("No images for '" + which + "'.");
                        var job = VisionSuiteImport.CurrentJobTitle(VisionSuiteUi.MainWindow()) ?? "job";
                        return Tasks.Run("vision_suite_filmstrip", say =>
                        {
                            var folder = JobFolders.PlaybackFolder(VisionSuiteImport.BaseJobName(job) + "-" + JobFolders.Slug(list != null ? "selection" : Path.GetFileName(which)), files);
                            var frames = VisionSuiteImport.LoadFilmstripFolder(VisionSuiteUi.MainWindow(), folder, say);
                            return new ToolResult().Text("Loaded " + files.Count + " image(s) (" + which + ") into the Record/Playback filmstrip: " + frames.Count + " frame(s). " +
                                                         "The user can press Play (or Loop) in Record/Playback; vision_suite_run_images frames=[...] runs them one by one.");
                        });
                    }
                default:
                    if (sets == null) return new ToolResult().Text("No image sets yet. Look at the images (contact_sheet), then image_sets action='create' with name and train.");
                    return DescribeSets(sets, null);
            }
        }

        /// <summary>Matches names, paths or 1-based numbers against a list of files.</summary>
        private static List<string> Pick(List<string> files, IEnumerable<string> specs)
        {
            var picked = new List<string>();
            foreach (var raw in specs)
            {
                var s = (raw ?? "").Trim();
                if (s.Length == 0) continue;
                int n;
                string hit = null;
                if (int.TryParse(s, out n) && n >= 1 && n <= files.Count) hit = files[n - 1];
                hit = hit ?? files.FirstOrDefault(f => string.Equals(f, s, StringComparison.OrdinalIgnoreCase))
                          ?? files.FirstOrDefault(f => string.Equals(Path.GetFileName(f), s, StringComparison.OrdinalIgnoreCase))
                          ?? files.FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), s, StringComparison.OrdinalIgnoreCase))
                          ?? files.FirstOrDefault(f => Path.GetFileName(f).IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0);
                if (hit == null) throw new ToolException("Image '" + s + "' is not in the set (" + files.Count + " images; use file names or contact-sheet numbers).");
                if (!picked.Contains(hit)) picked.Add(hit);
            }
            return picked;
        }

        private ToolResult DescribeSets(JobFolders.ImageSets s, string message)
        {
            var sb = new StringBuilder();
            if (message != null) sb.AppendLine(message);
            sb.AppendLine("Job folder: " + Cfg.Display(s.Folder) + "   (images.json; the images stay in " + Cfg.Display(s.Source ?? "?") + ", nothing copied)");
            sb.AppendLine("TRAINING set (" + s.Train.Count + ", develop and tune on these): " + string.Join(", ", s.Train.Select(Path.GetFileNameWithoutExtension).ToArray()));
            sb.AppendLine("TEST set (" + s.Test.Count + ", held back to measure the finished job): " + string.Join(", ", s.Test.Take(60).Select(Path.GetFileNameWithoutExtension).ToArray()) + (s.Test.Count > 60 ? " ..." : ""));
            if (!string.IsNullOrEmpty(s.Note)) sb.AppendLine("Why: " + s.Note);
            sb.AppendLine("Next: build on a training image (import_to_vision_suite image=<one of them>), run images='train' while improving, then images='test' once to measure.");
            var r = new ToolResult().Text(sb.ToString().TrimEnd());
            r.Structured = Json.Obj("folder", s.Folder, "train", s.Train.Cast<object>().ToList(), "test", s.Test.Count);
            return r;
        }

        // ------------------------------------------------------------------ contact sheet

        private ToolResult ContactSheet(JsonObject args)
        {
            var specs = (args.Arr("images") ?? new List<object>()).Select(Json.AsString).ToList();
            var all = ResolveImageList(specs);
            if (all.Count == 0) throw new ToolException("No images found.");
            int start = Math.Max(1, Json.AsInt(args["start"] ?? 1, 1));
            int count = Math.Min(60, Json.AsInt(args["count"] ?? 24, 24));
            var files = all.Skip(start - 1).Take(count).ToList();
            if (files.Count == 0) throw new ToolException("start " + start + " is past the end (" + all.Count + " images).");
            int thumb = Json.AsInt(args["thumb"] ?? 260, 260);
            int cols = Json.AsInt(args["columns"] ?? (int)Math.Ceiling(Math.Sqrt(files.Count * 1.4)), 6);
            cols = Math.Max(1, Math.Min(cols, files.Count));
            int rows = (files.Count + cols - 1) / cols;
            var sets = CurrentSets();
            // thumbnail height from the first image's aspect
            int th = thumb * 3 / 4;
            try { using (var fs = new FileStream(files[0], FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var im = Image.FromStream(fs, false, false)) th = Math.Max(40, thumb * im.Height / Math.Max(1, im.Width)); }
            catch (Exception) { }
            const int pad = 6, labelH = 22;
            int W = cols * (thumb + pad) + pad, H = rows * (th + labelH + pad) + pad;
            var items = new List<object>();
            using (var sheet = new Bitmap(W, H, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(sheet))
            using (var font = new Font("Arial", 9f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var small = new Font("Arial", 9f, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                g.Clear(Color.FromArgb(17, 18, 20));
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                for (int k = 0; k < files.Count; k++)
                {
                    int cx = pad + (k % cols) * (thumb + pad), cy = pad + (k / cols) * (th + labelH + pad);
                    int number = start + k;
                    var set = sets == null ? null : sets.SetOf(files[k]);
                    try
                    {
                        using (var fs = new FileStream(files[k], FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (var im = Image.FromStream(fs, false, false))
                            g.DrawImage(im, new Rectangle(cx, cy, thumb, th));
                    }
                    catch (Exception) { g.FillRectangle(Brushes.DimGray, cx, cy, thumb, th); }
                    using (var band = new SolidBrush(set == "train" ? Color.FromArgb(255, 242, 0) : Color.FromArgb(38, 38, 38)))
                        g.FillRectangle(band, cx, cy + th, thumb, labelH);
                    var fg = set == "train" ? Brushes.Black : Brushes.White;
                    g.DrawString(number.ToString(CultureInfo.InvariantCulture) + (set == "train" ? "  TRAIN" : set == "test" ? "  test" : ""), font, fg, cx + 4, cy + th + 5);
                    var nm = Path.GetFileNameWithoutExtension(files[k]);
                    if (nm.Length > 26) nm = "…" + nm.Substring(nm.Length - 25);
                    var sz = g.MeasureString(nm, small);
                    g.DrawString(nm, small, fg, cx + thumb - sz.Width - 3, cy + th + 6);
                    items.Add(Json.Obj("n", number, "name", Path.GetFileName(files[k]), "path", files[k], "set", set));
                }
                byte[] jpeg;
                using (var ms = new MemoryStream())
                {
                    var enc = ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid);
                    var ep = new EncoderParameters(1);
                    ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
                    sheet.Save(ms, enc, ep);
                    jpeg = ms.ToArray();
                }
                var text = "Contact sheet: images " + start + "-" + (start + files.Count - 1) + " of " + all.Count + " (" + cols + " per row, numbered; yellow = training set). " +
                           (start + files.Count - 1 < all.Count ? "More: start=" + (start + files.Count) + ". " : "") +
                           "Refer to images by number or file name (image_sets train=[...], view_image path=...).";
                var r = new ToolResult().Image(jpeg, "image/jpeg").Text(text);
                r.Structured = Json.Obj("kind", "sheet", "title", args.Str("title"), "note", args.Str("note"), "items", items, "total", all.Count, "columns", cols);
                return r;
            }
        }
    }
}
