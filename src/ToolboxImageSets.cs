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
                    "Splits ALL the customer's images (every image in the project folder and its sub-folders) into a TRAINING set and a held-back TEST " +
                    "set. Default: 80 % training, 20 % test, spread evenly over the images. Adapt it to the tools and the data: Edge AI tools (Classify, " +
                    "Segment, AnomalyDetect, Read) learn from the labelled training images - keep every class in both sets and give them enough training " +
                    "images per class; rules-based tools (PatMax, histograms, calipers, blobs) are tuned on the training images - with a large set a smaller " +
                    "training subset that covers every class and variation is enough to develop on. Either way the test set is run once at the end to " +
                    "measure accuracy and speed honestly. action 'create' makes the job's own folder <project>\\<Name>-Claude-<MMdd-HHmm> (if it has none " +
                    "yet) and writes images.json there; the images themselves are never copied. Pick 'train' yourself after looking at a contact_sheet " +
                    "(file names or numbers), or give train_count for an even spread. 'move' moves images between the sets, 'show' lists them, " +
                    "'filmstrip' loads a set into Vision Suite's Record/Playback filmstrip. Then use images='train' / 'test' in vision_suite_run_images, " +
                    "contact_sheet and view_image. Images without a label get one proposed from their file and folder names (ok, ng, good, bad, " +
                    "fwd, bwd, none, empty): confirm the proposals with the user before you pass them as labels. create leaves out images that are " +
                    "not like the camera images (another size or colour than most of them, e.g. phone photos) and names them; exclude=[...] leaves " +
                    "out others. Images added to the folder later (recorded on the camera) are named as new: 'move' adds them by file name.",
                InputSchema = S.Object(S.Props(
                    "action", S.Enum("What to do (default show).", "create", "show", "move", "label", "filmstrip"),
                    "name", S.Str("create: the application / job name for the new job folder, e.g. 'Cap-Orientation'."),
                    "images", S.Str("create: folder with the customer's images (default: the project's images, i.e. the project folder and its sub-folders). filmstrip: 'train', 'test' or 'all'."),
                    "train", S.StrArray("create / move: images for the training set - file names, paths, 1-based numbers from the contact sheet or ranges like '1-12'."),
                    "test", S.StrArray("move: images to move to the test set."),
                    "exclude", S.StrArray("create / move: images to leave out of both sets (not from the camera, another part, a bad shot) - names, numbers or ranges as for train. They are kept out for good."),
                    "include", S.StrArray("create: images to keep although their size or colour is not like the camera images (create names those it leaves out)."),
                    "labels", S.FreeObject("create / move / label: the class of each image, e.g. {\"forward\": [\"1-12\", \"img_30.png\"], \"backward\": [...], \"none\": [...]} " +
                                           "(good/bad, forward/backward/none or the Edge AI class names; ok, ng, fwd, bwd and empty are stored as good, bad, forward, " +
                                           "backward and none; images by file name, path, contact-sheet number or range)."),
                    "train_count", S.Int("create: pick this many training images spread evenly when 'train' is not given (default 80 % of the images; the rest are the test set).", 1, 200),
                    "note", S.Str("create: why these images were chosen (kept in images.json and the report).")))
                ,
                Handler = ImageSetsTool
            });
            server.Tools.Add(new ToolDef
            {
                Name = "contact_sheet",
                Title = "Contact sheet",
                Description =
                    "One picture with many images as numbered thumbnails - the fast, local way to look through a whole image set (sort by orientation, " +
                    "colour, defect type, lighting) without opening each image or uploading anything. images: 'train', 'test', 'all', a folder or files " +
                    "(default: the project's test images). It shows large in the live dashboard with your title and note; write in 'note' what you are " +
                    "looking for and what you see, so the user can follow along.",
                InputSchema = S.Object(S.Props(
                    "images", S.StrArray("'train', 'test', 'all', a folder, or image files."),
                    "start", S.Int("First image (1-based) for long sets (default 1).", 1),
                    "count", S.Int("How many images (default 24, max 60).", 1, 60),
                    "columns", S.Int("Thumbnails per row (default: about square).", 1, 12),
                    "thumb", S.Int("Thumbnail width in pixels (default 260).", 80, 600),
                    "title", S.Str("Short title shown above the sheet in the dashboard, e.g. 'All 54 cap images'."),
                    "note", S.Str("What you are checking and what you notice - shown with the sheet in the dashboard."))),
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
                InputSchema = S.Object(S.Props("images", S.StrOrArray("'train', 'test', 'all', a folder, or a list of image files (e.g. one class of a labelled set).")), "images"),
                Handler = a => ImageSetsTool(Json.Obj("action", "filmstrip", "images", a["images"]))
            });
            server.Tools.Add(new ToolDef
            {
                Name = "image_preview",
                Title = "Image preview (panel)",
                Meta = AppOnly(),
                Description = "One image, downscaled, for the dashboard (the picture a step returned). Not for the model: use view_image.",
                InputSchema = S.Object(S.Props("path", S.Str("Image path."), "step", S.Int("Or: the dashboard row whose picture to show again (what the step returned)."),
                                               "max_size", S.Int("Longest side (default 1600).", 100, 4096))),
                Handler = a =>
                {
                    if (a.Has("step"))
                    {
                        string label;
                        var kept = Session.Image(Json.AsInt(a["step"], 0), out label);
                        if (kept == null) return ToolResult.Error("That step's picture is no longer kept (only the newest " + Session.KeptImages + " are).");
                        var k = new ToolResult();
                        k.Content.Add(Json.Obj("type", "image", "data", kept.Value.Key, "mimeType", kept.Value.Value));
                        k.Text(label ?? "Step picture");
                        k.Structured = Json.Obj("name", label);
                        return k;
                    }
                    if (string.IsNullOrEmpty(a.Str("path"))) throw new ToolException("path or step is required.");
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
                // before the sets are made, 'all' is every image of the project, numbered as image_sets create numbers them
                var project = s == "all" && sets == null ? ProjectImages() : null;
                if (project != null) { list.AddRange(project); continue; }
                if (s == "train" || s == "test" || s == "all") throw new ToolException("No image sets yet: create them with image_sets action='create'.");
                var p = ResolveInProject(s);
                if (Directory.Exists(p)) list.AddRange(Setup.ImageFiles(p));
                else list.Add(p);
            }
            if (list.Count == 0 && !specs.Any())
            {
                var folder = Cfg.DefaultImages;
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) throw new ToolException("No images given and the project has no images yet: ask the user where they are.");
                list.AddRange(Setup.ImageFiles(folder));
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The project's images (the chosen image folder, else the project folder, with sub-folders) in the order
        /// image_sets create numbers them; null when there is no such folder.</summary>
        private List<string> ProjectImages()
        {
            var folder = !string.IsNullOrEmpty(Cfg.DefaultImages) ? Cfg.DefaultImages : Cfg.DefaultProject;
            if (string.IsNullOrEmpty(folder)) return null;
            if (Directory.Exists(folder)) return Setup.ImageFiles(folder);
            return File.Exists(folder) ? new List<string> { folder } : null;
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
                        // every image of the folder, numbered as a contact sheet of it shows them (train, exclude and labels use these numbers)
                        var files = Setup.ImageFiles(source);
                        if (files.Count < 2) throw new ToolException("Need at least 2 images in " + Cfg.Display(source) + " to make a training and a test set.");
                        // images not like the camera's (phone photos: another size, colour) are left out unless named in
                        // include or train; exclude leaves out any others
                        JobFolders.ImageKind camera;
                        var odd = JobFolders.OddImages(files, out camera);
                        var keep = Pick(files, (args.Arr("include") ?? new List<object>()).Concat(args.Arr("train") ?? new List<object>()).Select(Json.AsString));
                        var leftOut = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var f in Pick(files, (args.Arr("exclude") ?? new List<object>()).Select(Json.AsString)))
                        {
                            if (keep.Contains(f)) throw new ToolException(Path.GetFileName(f) + " is both in exclude and in train/include: name it in one of them.");
                            leftOut[f] = "left out by the user";
                        }
                        foreach (var kv in odd) if (!keep.Contains(kv.Key) && !leftOut.ContainsKey(kv.Key)) leftOut[kv.Key] = kv.Value;
                        var usable = files.Where(f => !leftOut.ContainsKey(f)).ToList();
                        if (usable.Count < 2)
                            throw new ToolException("Only " + usable.Count + " of the " + files.Count + " images in " + Cfg.Display(source) + " are left after leaving out " + leftOut.Count +
                                                    " (" + string.Join("; ", leftOut.Take(4).Select(kv => Path.GetFileName(kv.Key) + ": " + kv.Value).ToArray()) + "): need at least 2. include=[...] keeps images.");
                        var folder = Cfg.JobFolder;
                        var name = args.Str("name");
                        // another job's name: its own folder, so its labels, plan and builds never mix with the job before
                        bool otherJob = !string.IsNullOrWhiteSpace(name) && folder != null && !SameJobName(folder, name);
                        if (folder == null || !Directory.Exists(folder) || !Setup.IsInside(folder, Cfg.DefaultProject) || otherJob)
                        {
                            if (string.IsNullOrWhiteSpace(name)) throw new ToolException("Give the application / job name (name), e.g. 'Cap-Orientation': it names the new job folder.");
                            folder = JobFolders.Create(Cfg.DefaultProject, name);
                            Cfg.JobFolder = folder;
                            Cfg.DefaultJob = NewJobChoice;
                            Session.Note("folder", "New job folder " + Cfg.Display(folder));
                        }
                        var train = args.Arr("train") != null ? Pick(files, args.Arr("train").Select(Json.AsString)) :
                                    JobFolders.Spread(usable, Json.AsInt(args["train_count"] ?? JobFolders.DefaultTrainCount(usable.Count), JobFolders.DefaultTrainCount(usable.Count)));
                        if (train.Count == 0) throw new ToolException("The training set is empty.");
                        var s = new JobFolders.ImageSets { Folder = folder, Source = source, Note = args.Str("note"), Train = train, Test = usable.Where(f => !train.Contains(f)).ToList() };
                        // the size of the camera images, never of an odd one that happens to come first
                        if (camera != null) { s.Width = camera.Width; s.Height = camera.Height; }
                        else { var size = Setup.Images(usable[0]); s.Width = size.Width; s.Height = size.Height; }
                        foreach (var kv in leftOut) s.Excluded[s.Key(kv.Key)] = kv.Value;
                        int labelled = ApplyLabels(s, LabelsArg(args), files);
                        JobFolders.Save(s);
                        Cfg.DefaultImages = source;
                        try { Cfg.Save(); } catch (Exception) { }
                        Session.Note("sets", "Image sets: " + s.Train.Count + " training, " + s.Test.Count + " test" + (labelled > 0 ? ", " + labelled + " labelled" : "") +
                                             (leftOut.Count > 0 ? ", " + leftOut.Count + " left out" : ""));
                        return DescribeSets(s, "Created the image sets." + (leftOut.Count > 0 ? " Left out " + leftOut.Count + " of the " + files.Count + " images (below)." : ""));
                    }
                case "move":
                    {
                        if (sets == null) throw new ToolException("No image sets yet: action='create' first.");
                        var all = sets.All;
                        // images added to the folder since the sets were made, or left out before, are named by file name
                        // (numbers count on after the sets' own images)
                        var others = sets.Source != null && Directory.Exists(sets.Source)
                            ? Setup.ImageFiles(sets.Source).Where(f => !all.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList() : new List<string>();
                        var pool = all.Concat(others).ToList();
                        foreach (var f in Pick(pool, (args.Arr("train") ?? new List<object>()).Select(Json.AsString))) { sets.Test.Remove(f); if (!sets.Train.Contains(f)) sets.Train.Add(f); sets.Excluded.Remove(sets.Key(f)); }
                        foreach (var f in Pick(pool, (args.Arr("test") ?? new List<object>()).Select(Json.AsString))) { sets.Train.Remove(f); if (!sets.Test.Contains(f)) sets.Test.Add(f); sets.Excluded.Remove(sets.Key(f)); }
                        foreach (var f in Pick(pool, (args.Arr("exclude") ?? new List<object>()).Select(Json.AsString))) { sets.Train.Remove(f); sets.Test.Remove(f); sets.Excluded[sets.Key(f)] = "left out by the user"; }
                        var order = pool.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                        sets.Train = order.Where(sets.Train.Contains).ToList();
                        sets.Test = order.Where(sets.Test.Contains).ToList();
                        if (sets.Train.Count == 0) throw new ToolException("That would leave the training set empty: nothing was changed.");
                        ApplyLabels(sets, LabelsArg(args), pool);
                        JobFolders.Save(sets);
                        Session.Note("sets", "Image sets: " + sets.Train.Count + " training, " + sets.Test.Count + " test");
                        return DescribeSets(sets, "Updated the image sets.");
                    }
                case "label":
                    {
                        if (sets == null) throw new ToolException("No image sets yet: action='create' first (it takes labels too).");
                        var labels = LabelsArg(args);
                        if (labels == null || labels.Count == 0) return DescribeSets(sets, "No labels given: pass labels, e.g. {\"good\": [\"1-6\"], \"bad\": [\"7-12\"]}.");
                        int n = ApplyLabels(sets, labels, sets.All);
                        JobFolders.Save(sets);
                        Session.Note("sets", "Labelled " + n + " image(s): " + LabelCounts(sets));
                        return DescribeSets(sets, "Labelled " + n + " image(s).");
                    }
                case "filmstrip":
                    {
                        // one name (a set or a folder) or a list of image files
                        var list = args["images"] as List<object> ?? Session.JsonList(args.Str("images"));
                        var specs = list != null ? list.Select(Json.AsString).ToList() : new List<string> { args.Str("images") ?? "test" };
                        var which = list != null ? (list.Count == 1 ? Path.GetFileName(specs[0]) : list.Count + " images") : specs[0];
                        var files = ResolveImageList(specs);
                        if (files.Count == 0) throw new ToolException("No images for '" + which + "'.");
                        var job = VisionSuiteImport.CurrentJobTitle(VisionSuiteUi.MainWindow()) ?? "job";
                        return Tasks.Run("vision_suite_filmstrip", say =>
                        {
                            const string next = "The user can press Play (or Loop) in Record/Playback; vision_suite_run_images frames=[...] runs them one by one.";
                            // a filmstrip that holds exactly these images already (matched by name and position: labels
                            // repeat) is left as it is - loading it again only opens the folder dialog
                            var main = VisionSuiteUi.MainWindow();
                            List<string> held;
                            try { held = VisionSuiteImport.FrameNames(main); }
                            catch (Exception) { held = new List<string>(); }   // no filmstrip shown: the load below says so
                            // every image of one folder ('all', the folder itself): that real folder is loaded, as the user
                            // does with Select directory, never a copy of it
                            List<string> folderFiles;
                            var real = JobFolders.RealFolder(files, out folderFiles);
                            bool whole = real != null && (files.Count == folderFiles.Count || string.Equals(which, "all", StringComparison.OrdinalIgnoreCase));
                            if ((held.Count == files.Count && VisionSuiteImport.PositionsOfFiles(held, files) != null) ||
                                (whole && held.Count == folderFiles.Count && VisionSuiteImport.PositionsInFolder(held, folderFiles, files) != null))
                                return new ToolResult().Text("The Record/Playback filmstrip already holds the " + files.Count + " image(s) (" + which + "): left as it is. " + next);
                            if (whole)
                            {
                                var shown = VisionSuiteImport.LoadFilmstripFolder(main, real, say);
                                return new ToolResult().Text((shown.Count < folderFiles.Count
                                                                 ? "Loaded only " + shown.Count + " of the " + folderFiles.Count + " images in " + Cfg.Display(real) + " into the Record/Playback filmstrip: Vision Suite did not take the rest. "
                                                                 : "Loaded the image folder " + Cfg.Display(real) + " (" + which + ") into the Record/Playback filmstrip: " + shown.Count + " frame(s). ") + next);
                            }
                            // part of a folder (one set) gets a folder of the images alone, so Play runs exactly them. A list gets a
                            // folder of its own (named by its files): Vision Suite keeps a loaded folder's frames, so refilling the
                            // same folder with other files left it playing files that were gone
                            var folder = JobFolders.PlaybackFolder(VisionSuiteImport.BaseJobName(job) + "-" + JobFolders.Slug(list != null ? "selection-" + JobFolders.ShortHash(string.Join("|", files.ToArray())) : Path.GetFileName(which)), files);
                            // stops when the filmstrip does not show the folder's images afterwards
                            var frames = VisionSuiteImport.LoadFilmstripFolder(main, folder, say);
                            return new ToolResult().Text((frames.Count < files.Count
                                                             ? "Loaded only " + frames.Count + " of the " + files.Count + " image(s) (" + which + ") into the Record/Playback filmstrip: Vision Suite did not take the rest. "
                                                             : "Loaded the " + files.Count + " image(s) (" + which + ") into the Record/Playback filmstrip: " + frames.Count + " frame(s). ") + next);
                        });
                    }
                default:
                    if (sets == null) return new ToolResult().Text("No image sets yet. Look at the images (contact_sheet), then image_sets action='create' with name and train.");
                    return DescribeSets(sets, null);
            }
        }

        /// <summary>True when a job folder (&lt;Name&gt;-Claude-&lt;MMdd-HHmm&gt;) is the folder of the job named <paramref name="name"/>.</summary>
        private static bool SameJobName(string folder, string name)
        {
            var f = Path.GetFileName(folder.TrimEnd('\\'));
            int i = f.IndexOf(JobFolders.Marker, StringComparison.OrdinalIgnoreCase);
            return string.Equals(i > 0 ? f.Substring(0, i) : f, JobFolders.Slug(name), StringComparison.OrdinalIgnoreCase);
        }

        private static readonly System.Text.RegularExpressions.Regex NumberRangeRx = new System.Text.RegularExpressions.Regex(@"^(\d+)\s*-\s*(\d+)$");

        /// <summary>Matches names, paths, 1-based numbers or ranges of numbers ("1-12") against a list of files.</summary>
        private static List<string> Pick(List<string> files, IEnumerable<string> specs)
        {
            var picked = new List<string>();
            foreach (var raw in specs)
            {
                var s = (raw ?? "").Trim();
                if (s.Length == 0) continue;
                int n;
                string hit = null;
                var range = NumberRangeRx.Match(s);
                // "1-12" is a range, unless an image is named exactly that
                if (range.Success && !files.Any(f => string.Equals(Path.GetFileNameWithoutExtension(f), s, StringComparison.OrdinalIgnoreCase)))
                {
                    int a = int.Parse(range.Groups[1].Value, CultureInfo.InvariantCulture), b = int.Parse(range.Groups[2].Value, CultureInfo.InvariantCulture);
                    if (a > b) { var t = a; a = b; b = t; }
                    if (a < 1 || b > files.Count) throw new ToolException("Images " + s + " are outside 1-" + files.Count + " (the contact-sheet numbers of the whole set).");
                    for (int k = a; k <= b; k++) if (!picked.Contains(files[k - 1])) picked.Add(files[k - 1]);
                    continue;
                }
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
            if (s.Excluded.Count > 0)
                sb.AppendLine("LEFT OUT (" + s.Excluded.Count + ", in neither set): " +
                              string.Join("; ", s.Excluded.Take(12).Select(kv => Path.GetFileName(kv.Key) + ": " + kv.Value).ToArray()) + (s.Excluded.Count > 12 ? " ..." : "") +
                              ". image_sets action='move' train=[...] or test=[...] takes one back.");
            // the folder changed since the sets were made: new images (recorded on the camera, say) or images gone
            var fresh = s.Source != null && Directory.Exists(s.Source) ? s.NotListed(Setup.ImageFiles(s.Source)) : new List<string>();
            if (fresh.Count > 0)
                sb.AppendLine("NEW: " + fresh.Count + " image(s) in " + Cfg.Display(s.Source) + " are in neither set (added after the sets were made): " +
                              string.Join(", ", fresh.Take(12).Select(Path.GetFileName).ToArray()) + (fresh.Count > 12 ? " ..." : "") +
                              ". Look at them (contact_sheet images=[their folder]), then add them with action='move' train=[...] / test=[...] (file names), or exclude=[...].");
            var gone = s.Gone();
            if (gone.Count > 0)
                sb.AppendLine("GONE: " + gone.Count + " image(s) of the sets are no longer in the folder: " + string.Join(", ", gone.Take(12).Select(Path.GetFileName).ToArray()) +
                              (gone.Count > 12 ? " ..." : "") + ". action='move' exclude=[...] takes them out of the sets.");
            // labels: what the plan compares the job's decisions with
            var all = s.All;
            var unlabelled = all.Where(f => s.LabelOf(f) == null).ToList();
            if (s.Labels.Count > 0) sb.AppendLine("Labels: " + LabelCounts(s) + (unlabelled.Count > 0 ? "; unlabelled " + unlabelled.Count + ": " + Numbers(all, unlabelled) : "; every image labelled") + ".");
            var proposed = ProposeLabels(unlabelled);
            if (proposed.Count > 0)
                sb.AppendLine("Proposed labels from the file and folder names (" + proposed.Values.Sum(v => v.Count) + " of " + unlabelled.Count + " unlabelled image(s)); confirm them with the user, " +
                              "then image_sets action='label' labels=" + Json.Write(ProposalJson(all, proposed)));
            else if (unlabelled.Count > 0 && s.Labels.Count == 0)
                sb.AppendLine("No labels yet: label every image with the user (image_sets action='label' labels={\"good\": [\"1-6\"], \"bad\": [\"7-12\"]}, numbers as in a contact sheet of 'all').");
            // with a plan, its Plan: line says what is next; without one, the plan comes first
            if (!Plans.HasPlan())
                sb.AppendLine("Next: confirm the labels with the user, then job_plan start request=<the user's goal, PASS/FAIL rule and line rate>: it picks the application graph and each later result names the next step.");
            var r = new ToolResult().Text(sb.ToString().TrimEnd());
            r.Structured = Json.Obj("folder", s.Folder, "train", s.Train.Cast<object>().ToList(), "test", s.Test.Count,
                                    "classes", s.Classes.Cast<object>().ToList(), "labels", LabelCountJson(s), "unlabelled", unlabelled.Count,
                                    "proposed", proposed.Count > 0 ? ProposalJson(all, proposed) : null,
                                    "excluded", s.Excluded.Count, "new", fresh.Count, "gone", gone.Count);
            return r;
        }

        // ------------------------------------------------------------------ labels

        /// <summary>The labels argument: an object, or the same object sent as JSON text.</summary>
        private static JsonObject LabelsArg(JsonObject args)
        {
            var v = args["labels"];
            var s = v as string;
            if (s != null && s.Trim().StartsWith("{"))
            {
                try { v = Json.Parse(s); } catch (Exception) { throw new ToolException("labels is not valid JSON: give an object like {\"good\": [\"1-6\"], \"bad\": [\"7-12\"]}."); }
            }
            if (v != null && !(v is JsonObject)) throw new ToolException("labels must be an object like {\"forward\": [\"1-12\", \"img_30.png\"], \"none\": [\"13\"]}.");
            return v as JsonObject;
        }

        private static readonly System.Text.RegularExpressions.Regex ClassRx = new System.Text.RegularExpressions.Regex(@"^[a-z0-9][a-z0-9 _-]{0,39}$");

        /// <summary>
        /// Sets the class of the images named in <paramref name="labels"/> ({class: [names, numbers or ranges]}, numbered as
        /// in <paramref name="numbering"/>). Classes are kept lower case, in the order first used; classes no image has any
        /// more are dropped. Returns how many images got a label.
        /// </summary>
        private static int ApplyLabels(JobFolders.ImageSets s, JsonObject labels, List<string> numbering)
        {
            if (labels == null || labels.Count == 0) return 0;
            var given = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            foreach (var kv in labels)
            {
                var cls = (kv.Key ?? "").Trim().ToLowerInvariant();
                if (!ClassRx.IsMatch(cls)) throw new ToolException("Label '" + kv.Key + "' is not a usable class name: letters, digits, space, _ or -, at most 40 characters.");
                // the plan's checks speak good/bad/none and forward/backward: ok, ng, fwd ... are stored as those classes
                cls = Plans.StoredLabel(cls);
                var specs = kv.Value is string ? new List<string> { (string)kv.Value } : (kv.Value as List<object> ?? new List<object>()).Select(Json.AsString).ToList();
                foreach (var f in Pick(numbering, specs))
                {
                    string other;
                    if (given.TryGetValue(f, out other) && other != cls)
                        throw new ToolException(Path.GetFileName(f) + " is labelled both '" + other + "' and '" + cls + "': give each image one class.");
                    given[f] = cls;
                }
                if (!order.Contains(cls)) order.Add(cls);
            }
            foreach (var kv in given) s.Labels[s.Key(kv.Key)] = kv.Value;
            var used = new HashSet<string>(s.All.Select(f => s.LabelOf(f)).Where(x => x != null), StringComparer.OrdinalIgnoreCase);
            s.Classes = s.Classes.Concat(order).Distinct(StringComparer.OrdinalIgnoreCase).Where(used.Contains).ToList();
            return given.Count;
        }

        /// <summary>"forward 6 (4 train), backward 5 (3 train), none 1 (1 train)".</summary>
        private static string LabelCounts(JobFolders.ImageSets s)
        {
            return string.Join(", ", LabelClasses(s).Select(c => c + " " + s.All.Count(f => SameClass(s.LabelOf(f), c)) + " (" + s.Train.Count(f => SameClass(s.LabelOf(f), c)) + " train)").ToArray());
        }

        private static JsonObject LabelCountJson(JobFolders.ImageSets s)
        {
            var o = new JsonObject();
            foreach (var c in LabelClasses(s)) o[c] = Json.Obj("train", s.Train.Count(f => SameClass(s.LabelOf(f), c)), "test", s.Test.Count(f => SameClass(s.LabelOf(f), c)));
            return o;
        }

        private static bool SameClass(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        private static List<string> LabelClasses(JobFolders.ImageSets s)
        {
            return s.Classes.Concat(s.Labels.Values).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        // words in file and folder names (whole words only: "background" is not "back")
        private static readonly System.Text.RegularExpressions.Regex WordRx = new System.Text.RegularExpressions.Regex("[A-Z]?[a-z]+|[A-Z]+(?![a-z])|[0-9]+");

        /// <summary>The class a name points to, or null when it names none or several.</summary>
        private static string ClassOfName(string name)
        {
            var hits = WordRx.Matches(name ?? "").Cast<System.Text.RegularExpressions.Match>()
                .Select(m => Plans.ProposedLabel(m.Value)).Where(c => c != null).Distinct().ToList();
            return hits.Count == 1 ? hits[0] : null;
        }

        /// <summary>Labels proposed for the unlabelled images from their file name, else their folder's name; for Claude
        /// to confirm with the user, never stored by themselves.</summary>
        private static Dictionary<string, List<string>> ProposeLabels(List<string> unlabelled)
        {
            var d = new Dictionary<string, List<string>>();
            foreach (var f in unlabelled)
            {
                var c = ClassOfName(Path.GetFileNameWithoutExtension(f)) ?? ClassOfName(Path.GetFileName(Path.GetDirectoryName(f) ?? ""));
                if (c == null) continue;
                List<string> list;
                if (!d.TryGetValue(c, out list)) { list = new List<string>(); d[c] = list; }
                list.Add(f);
            }
            return d;
        }

        private static JsonObject ProposalJson(List<string> all, Dictionary<string, List<string>> proposed)
        {
            var o = new JsonObject();
            foreach (var kv in proposed) o[kv.Key] = Ranges(all, kv.Value).Cast<object>().ToList();
            return o;
        }

        /// <summary>Contact-sheet numbers of <paramref name="some"/> within <paramref name="all"/>, runs joined: "1-6", "9".</summary>
        private static List<string> Ranges(List<string> all, List<string> some)
        {
            var nums = some.Select(f => all.IndexOf(f) + 1).Where(n => n > 0).Distinct().OrderBy(n => n).ToList();
            var list = new List<string>();
            for (int i = 0; i < nums.Count; )
            {
                int j = i;
                while (j + 1 < nums.Count && nums[j + 1] == nums[j] + 1) j++;
                list.Add(j == i ? nums[i].ToString(CultureInfo.InvariantCulture) : nums[i] + "-" + nums[j]);
                i = j + 1;
            }
            return list;
        }

        private static string Numbers(List<string> all, List<string> some)
        {
            var r = Ranges(all, some);
            return string.Join(", ", r.Take(20).ToArray()) + (r.Count > 20 ? " ..." : "");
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
                           "Refer to images by number or file name (image_sets train=[...], view_image path=...)." +
                           (sets == null && specs.Contains("all") ? " No image sets yet: these are the project's images, numbered as image_sets create takes them (train=[...], exclude=[...])." : "");
                var r = new ToolResult().Image(jpeg, "image/jpeg").Text(text);
                r.Structured = Json.Obj("kind", "sheet", "title", args.Str("title"), "note", args.Str("note"), "items", items, "total", all.Count, "columns", cols);
                return r;
            }
        }
    }
}
