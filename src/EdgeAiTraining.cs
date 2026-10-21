using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

namespace IsvsMcp
{
    /// <summary>
    /// Trains an EdgeAIClassify cell the way an engineer does it by hand, one class at a time: the class's training
    /// images go into the Record/Playback filmstrip, Collect samples is ticked on the first frame and Next collects the
    /// rest, then the classifier's property sheet labels every new (unlabelled) image with the class on its Images tab:
    /// one image selected, Ctrl+A, the class picked, Apply Label, OK.
    ///
    /// Facts this relies on (In-Sight Vision Suite 3.1 / In-Sight 26.2, checked live on 2026-10-15):
    /// - UI Automation multi-select (AddToSelection) does not work in the Images tab; Ctrl+A in one list does.
    /// - The unlabelled images sit in one list per class row (the class the tool guesses): Ctrl+A per list.
    /// - A row reads "FORWARD 12 (6)": 12 images in the row, 6 of them labelled. The tab is not in collection order.
    /// - Labels are kept only on OK; Vision Suite shows a WaitingDialog after opening, Apply Label and OK.
    /// - Walking the classifier's DataGrid again and again while it retrains crashed the spreadsheet editor: the grid is
    ///   read once per round, and only once Vision Suite is idle.
    /// </summary>
    public static class EdgeAiTraining
    {
        // ================================================================= what the job holds (no Vision Suite needed)

        /// <summary>An EdgeAIClassify (or legacy ViDiELClassify) cell and the cell holding its Collect Samples switch.</summary>
        public sealed class Classifier
        {
            public string Cell, Function, Name, CollectArg, CollectCell;
        }

        static readonly Regex ClassifyRx = new Regex(@"^(EdgeAIClassify|ViDiELClassify)$", RegexOptions.IgnoreCase);

        /// <summary>The classifier cells of a sheet, with the cell their 10th argument (Collect Samples) refers to.</summary>
        public static List<Classifier> FindClassifiers(Sheet sh)
        {
            var list = new List<Classifier>();
            foreach (var c in sh.Cells.OrderBy(x => x.Row).ThenBy(x => x.Col))
                foreach (var call in Formula.CallArguments(c.Expression))
                {
                    if (!ClassifyRx.IsMatch(call.Key)) continue;
                    var k = new Classifier { Cell = c.Address, Function = call.Key, Name = c.Name };
                    if (call.Value.Count >= 10)
                    {
                        k.CollectArg = call.Value[9].Trim();
                        var refs = Formula.RefGroups(k.CollectArg);
                        if (refs.Count == 1 && refs[0].Value.Count == 1) k.CollectCell = refs[0].Value[0];
                    }
                    list.Add(k);
                    break;
                }
            return list;
        }

        /// <summary>The classifier to train: the one at <paramref name="cell"/>, or the only one in the sheet. Throws with
        /// what to pass when there is none or more than one.</summary>
        public static Classifier PickClassifier(Sheet sh, string cell)
        {
            var all = FindClassifiers(sh);
            if (!string.IsNullOrEmpty(cell))
            {
                var a = CellAddr.Normalize(cell);
                var k = all.FirstOrDefault(x => x.Cell == a);
                if (k == null) throw new ToolException("Cell " + a + " holds no EdgeAIClassify tool" + (all.Count > 0 ? " (classifiers: " + string.Join(", ", all.Select(x => x.Cell).ToArray()) + ")." : "."));
                return k;
            }
            if (all.Count == 0) throw new ToolException("The job has no EdgeAIClassify cell to train.");
            if (all.Count > 1) throw new ToolException("The job has " + all.Count + " classifiers (" + string.Join(", ", all.Select(x => x.Cell + (x.Name.Length > 0 ? " " + x.Name : "")).ToArray()) + "): pass cell= the one to train.");
            return all[0];
        }

        /// <summary>The Collect Samples check box cell, or why it cannot be switched (a fixed 0/1, a missing cell, another
        /// control): the training needs a CheckBox cell, as Vision Suite's own result block puts beside the tool.</summary>
        public static Cell CollectSwitch(Sheet sh, Classifier k, out string problem)
        {
            problem = null;
            if (k.CollectCell == null)
            {
                problem = "the classifier's Collect Samples argument is '" + (k.CollectArg ?? "missing") + "', not a cell: make it a CheckBox cell (e.g. H14 CheckBox(\"Collect Samples\")) and refer to it";
                return null;
            }
            var c = sh.Get(k.CollectCell);
            if (c == null || !Regex.IsMatch(c.Expression ?? "", @"^\s*=?\s*CheckBox\s*\(", RegexOptions.IgnoreCase))
            {
                problem = "Collect Samples (" + k.CollectCell + ") is " + (c == null ? "an empty cell" : "'" + Cell.Clip(c.Expression, 60) + "'") + ", not a CheckBox cell";
                return null;
            }
            return c;
        }

        static readonly Regex CheckBoxLabelRx = new Regex(@"CheckBox\s*\(\s*""((?:[^""]|"""")*)""", RegexOptions.IgnoreCase);

        /// <summary>A copy of the Collect Samples check box cell, ticked or not: the cell as the job has it (name, style,
        /// label) with only its state changed, for an unsaved edit of the open job.</summary>
        public static Cell SwitchedCopy(Cell checkBox, bool on)
        {
            var copy = new Cell((List<object>)Json.Parse(Json.Write(checkBox.Raw)));
            var m = CheckBoxLabelRx.Match(checkBox.Expression ?? "");
            copy.State = ControlStates.Bytes(ControlStates.CheckBox(m.Success ? m.Groups[1].Value.Replace("\"\"", "\"") : "", on));
            copy.Result = null;
            return copy;
        }

        /// <summary>Whether a saved check box state is ticked (its first int32), or null when the state cannot be read.</summary>
        public static bool? IsTicked(Cell checkBox)
        {
            var o = checkBox == null ? null : checkBox.State as JsonObject;
            if (o == null || o.Str("$type") != "Byte[]") return null;
            try
            {
                var b = Convert.FromBase64String(o.Str("base64") ?? "");
                return b.Length >= 4 ? (bool?)(BitConverter.ToInt32(b, 0) != 0) : null;
            }
            catch (FormatException) { return null; }
        }

        /// <summary>What a check box cell shows in the grid, read through UI Automation ("1", "True" ...): ticked or not,
        /// null when it does not say.</summary>
        public static bool? ShownTicked(string value)
        {
            var v = (value ?? "").Trim().ToLowerInvariant();
            if (v == "1" || v == "true" || v == "checked" || v == "on") return true;
            if (v == "0" || v == "false" || v == "unchecked" || v == "off") return false;
            return null;
        }

        /// <summary>One class to train: the classifier's class name, the image-set label it comes from and its images.</summary>
        public sealed class ClassBatch
        {
            public string Class, Label;
            public List<string> Images = new List<string>();
        }

        /// <summary>
        /// The classes to train, in the image sets' class order: each label of the chosen set ('train' by default) with
        /// its images, named as the classifier names it. <paramref name="map"/> renames labels ({"good": "FORWARD"});
        /// otherwise a label takes the classifier's class of the same name in any case, or its own name in capitals (the
        /// job's decisions compare the class label with Exact, so the case matters). <paramref name="only"/> keeps the
        /// listed classes or labels.
        /// </summary>
        public static List<ClassBatch> PlanClasses(JobFolders.ImageSets sets, string set, JsonObject map, IList<string> existing, IList<string> only)
        {
            var images = sets.Get(set ?? "train");
            if (images == null) throw new ToolException("images must be 'train' (default) or 'all'.");
            var labels = images.Select(f => sets.LabelOf(f)).Where(l => l != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var order = sets.Classes.Where(c => labels.Contains(c, StringComparer.OrdinalIgnoreCase)).Concat(labels).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var batches = new List<ClassBatch>();
            foreach (var label in order)
            {
                string name = null;
                if (map != null)
                    foreach (var kv in map)
                        if (string.Equals(kv.Key, label, StringComparison.OrdinalIgnoreCase)) name = Json.AsString(kv.Value);
                name = (name ?? "").Trim();
                if (name.Length == 0) name = (existing ?? new List<string>()).FirstOrDefault(e => string.Equals(e, label, StringComparison.OrdinalIgnoreCase)) ?? label.ToUpperInvariant();
                var b = batches.FirstOrDefault(x => x.Class == name);
                if (b == null) { b = new ClassBatch { Class = name, Label = label }; batches.Add(b); }
                else b.Label += "+" + label;
                b.Images.AddRange(images.Where(f => string.Equals(sets.LabelOf(f), label, StringComparison.OrdinalIgnoreCase)));
            }
            if (only != null && only.Count > 0)
            {
                var keep = batches.Where(b => only.Any(o => string.Equals(o, b.Class, StringComparison.OrdinalIgnoreCase) || b.Label.Split('+').Contains(o, StringComparer.OrdinalIgnoreCase))).ToList();
                var unknown = only.Where(o => !batches.Any(b => string.Equals(o, b.Class, StringComparison.OrdinalIgnoreCase) || b.Label.Split('+').Contains(o, StringComparer.OrdinalIgnoreCase))).ToList();
                if (unknown.Count > 0) throw new ToolException("only names no class of the image sets: " + string.Join(", ", unknown.ToArray()) + " (classes: " + string.Join(", ", batches.Select(b => b.Class).ToArray()) + ").");
                batches = keep;
            }
            return batches;
        }

        /// <summary>
        /// The files of <paramref name="files"/> that the Record/Playback filmstrip holds after a folder of them was loaded
        /// (a folder's frames are labelled with the file name without its extension). The filmstrip holds only so many
        /// frames (62 of 112 images of 5 MP): the files it did not take are collected in the next batch. A file whose name
        /// another file of the batch already has is not in the folder either and waits for a later batch. When no frame
        /// label names a file (frames labelled otherwise), the first frames' worth of files counts as loaded.
        /// </summary>
        public static List<string> FilesInFilmstrip(List<string> frames, List<string> files)
        {
            var used = new bool[frames.Count];
            var held = new List<string>();
            foreach (var f in files)
            {
                var stem = Path.GetFileNameWithoutExtension(f);
                for (int k = 0; k < frames.Count; k++)
                    if (!used[k] && (string.Equals(frames[k], stem, StringComparison.OrdinalIgnoreCase) || string.Equals(frames[k], Path.GetFileName(f), StringComparison.OrdinalIgnoreCase)))
                    {
                        used[k] = true;
                        held.Add(f);
                        break;
                    }
            }
            return held.Count == 0 ? files.Take(frames.Count).ToList() : held;
        }

        /// <summary>One copy of a trained classifier cell: the cell it goes to, the formula it gets there (relative references
        /// move with the paste, as Vision Suite's own Copy/Paste moves them) and what the cell holds now (null: empty).</summary>
        public sealed class CellCopy
        {
            public string Target, Formula, Replaces;
        }

        static readonly Regex FunctionRx = new Regex(@"^\s*=?\s*(\w+)\s*\(");

        /// <summary>
        /// The copies of classifier <paramref name="k"/> that copy_to asks for ("J343", "J343:J345"), each with the formula
        /// the paste gives it. A target must be empty or hold a classifier (an untrained one from the design, or an older
        /// copy): it is replaced. A0, the classifier itself, any other cell (its Collect Samples switch too) and a move that
        /// pushes a reference off the sheet are refused before anything is touched.
        /// </summary>
        public static List<CellCopy> PlanCopies(Sheet sh, Classifier k, IEnumerable<string> targets)
        {
            var src = sh.Get(k.Cell);
            int sc, sr;
            CellAddr.TryParse(k.Cell, out sc, out sr);
            var list = new List<CellCopy>();
            foreach (var spec in targets.Where(t => !string.IsNullOrWhiteSpace(t)))
            {
                List<string> cells;
                try { cells = CellAddr.Expand(spec.Replace("$", "")); }
                catch (ArgumentException) { throw new ToolException("copy_to: '" + spec + "' is not a cell or a range of cells (e.g. 'J343' or 'J343:J345')."); }
                foreach (var t in cells)
                {
                    if (list.Any(x => x.Target == t)) continue;
                    int tc, tr;
                    CellAddr.TryParse(t, out tc, out tr);
                    if (tc >= CellAddr.MaxCols || tr >= CellAddr.MaxRows) throw new ToolException("copy_to: " + t + " is outside the sheet (A0:" + CellAddr.Format(CellAddr.MaxCols - 1, CellAddr.MaxRows - 1) + ").");
                    if (t == k.Cell) throw new ToolException("copy_to names " + t + ", the classifier that is copied.");
                    if (t == "A0") throw new ToolException("copy_to must not name A0 (the image acquisition cell).");
                    var there = sh.Get(t);
                    string replaces = null;
                    if (there != null && there.Expression.Length > 0)
                    {
                        if (!ClassifyRx.IsMatch(FunctionRx.Match(there.Expression).Groups[1].Value))
                            throw new ToolException("copy_to: " + t + " holds '" + Cell.Clip(there.Expression, 60) + "', not a classifier, and the paste would replace it. " +
                                                    "Name empty cells or classifier cells only. Nothing was changed.");
                        replaces = there.Expression;
                    }
                    string formula;
                    try { formula = Formula.Shift(src.Expression, tc - sc, tr - sr); }
                    catch (ToolException ex) { throw new ToolException("copy_to: " + t + ": " + ex.Message.Replace("Fill would move", "the copy would move") + " Nothing was changed."); }
                    list.Add(new CellCopy { Target = t, Formula = formula, Replaces = replaces });
                }
            }
            return list;
        }

        /// <summary>
        /// How a copy in the saved job differs from its source: the formula the paste should have given it, and the same
        /// samples with the same labels per class. Null when it matches; otherwise what differs, in plain words.
        /// </summary>
        public static string CopyDifference(Cell source, Cell copy, CellCopy planned, Func<string, byte[]> file)
        {
            if (copy == null || copy.Expression.Length == 0) return "it is empty in the saved job (the paste did not land)";
            if (!ClassifyRx.IsMatch(FunctionRx.Match(copy.Expression).Groups[1].Value)) return "it holds '" + Cell.Clip(copy.Expression, 60) + "', not a classifier";
            var problems = new List<string>();
            int want = EdgeAiState.SampleCount(source.State as JsonObject), got = EdgeAiState.SampleCount(copy.State as JsonObject);
            if (got != want) problems.Add(got + " samples where " + source.Address + " has " + want);
            int? u1, u2;
            var a = EdgeAiState.ClassCounts(source.State as JsonObject, file, out u1);
            var b = EdgeAiState.ClassCounts(copy.State as JsonObject, file, out u2);
            Func<List<KeyValuePair<string, int>>, string> text = l => l == null ? "?" : string.Join(", ", l.Select(kv => kv.Key + " " + kv.Value).ToArray());
            if (a != null && text(a) != text(b)) problems.Add("labels " + text(b) + " where " + source.Address + " has " + text(a));
            if (planned != null && !string.Equals(copy.Expression.Replace(" ", ""), planned.Formula.Replace(" ", ""), StringComparison.OrdinalIgnoreCase))
                problems.Add("formula " + Cell.Clip(copy.Expression, 90) + " where the copy should read " + Cell.Clip(planned.Formula, 90));
            return problems.Count == 0 ? null : string.Join("; ", problems.ToArray());
        }

        /// <summary>A class row of the Images tab: "FORWARD 12 (6)" = 12 images in the row, 6 of them labelled.</summary>
        public sealed class ClassRow
        {
            public string Name;
            public int Total, Labelled;
            public int Unlabelled { get { return Math.Max(0, Total - Labelled); } }
            public override string ToString() { return Name + " " + Total + " (" + Labelled + " labelled)"; }
        }

        static readonly Regex RowRx = new Regex(@"^\s*(.+?)\s+(\d+)\s*\(\s*(\d+)\s*\)\s*$", RegexOptions.Singleline);

        /// <summary>Reads a class row's text ("FORWARD\n12 (6)" or "FORWARD 12 (6)"); null when it is not one.</summary>
        public static ClassRow ParseRow(string text)
        {
            var m = RowRx.Match(text ?? "");
            if (!m.Success) return null;
            return new ClassRow
            {
                Name = Regex.Replace(m.Groups[1].Value, @"\s+", " ").Trim(),
                Total = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
                Labelled = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)
            };
        }

        /// <summary>"FORWARD 12 (12), BACKWARD 12 (12)": every row, labelled in brackets.</summary>
        public static string RowsText(IEnumerable<ClassRow> rows)
        {
            var list = rows.ToList();
            return list.Count == 0 ? "no classes" : string.Join(", ", list.Select(r => r.Name + " " + r.Total + " (" + r.Labelled + ")").ToArray());
        }

        // ================================================================= preparing a job for delivery

        static readonly Regex TestLogHeadingRx = new Regex(@"^'\s*TEST\s+LOG\b", RegexOptions.IgnoreCase);

        /// <summary>
        /// The emulator-only TEST LOG rows of a job: cells named Output_Test* (a CSV line per image for Claude's test runs)
        /// with their 'TEST LOG ...' heading. Null when the job has none. The range covers them and nothing else; a cell
        /// in it that belongs to neither is named in <paramref name="others"/>.
        /// </summary>
        public static string TestLogRange(Sheet sh, out List<string> others)
        {
            others = new List<string>();
            var log = sh.Cells.Where(c => c.Name.StartsWith("Output_Test", StringComparison.OrdinalIgnoreCase)).ToList();
            var heads = sh.Cells.Where(c => TestLogHeadingRx.IsMatch(c.Expression ?? "")).ToList();
            if (log.Count == 0 && heads.Count == 0) return null;
            if (log.Count > 0)
            {
                // the heading that belongs to the log: the nearest one at or above its first row
                int top = log.Min(c => c.Row);
                heads = heads.Where(h => h.Row <= top && top - h.Row <= 3).OrderByDescending(h => h.Row).Take(1).ToList();
            }
            else
            {
                // a heading alone: the rows under it up to the first empty row
                var h = heads.OrderBy(x => x.Row).First();
                heads = new List<Cell> { h };
                for (int r = h.Row + 1; r < CellAddr.MaxRows; r++)
                {
                    var row = sh.Cells.Where(c => c.Row == r && c.Expression.Length > 0).ToList();
                    if (row.Count == 0) break;
                    log.AddRange(row);
                }
            }
            var all = log.Concat(heads).ToList();
            int c0 = all.Min(c => c.Col), c1 = all.Max(c => c.Col), r0 = all.Min(c => c.Row), r1 = all.Max(c => c.Row);
            var range = CellAddr.Format(c0, r0) + ":" + CellAddr.Format(c1, r1);
            var mine = new HashSet<string>(all.Select(c => c.Address), StringComparer.OrdinalIgnoreCase);
            foreach (var c in sh.Cells)
                if (CellAddr.InRange(c.Address, range) && c.Expression.Length > 0 && !mine.Contains(c.Address)) others.Add(c.Address);
            return range;
        }

        /// <summary>Cells outside <paramref name="range"/> that read a cell inside it (they would show #ERR once it is
        /// cleared), as "F60 -> D52".</summary>
        public static List<string> ReadersOf(Sheet sh, string range)
        {
            var list = new List<string>();
            foreach (var c in sh.Cells)
            {
                if (CellAddr.InRange(c.Address, range)) continue;
                foreach (var r in Formula.CellRefs(c.Expression))
                    if (CellAddr.InRange(r, range)) { list.Add(c.Address + " -> " + r); break; }
                var en = c.Enable as string;
                if (en != null && CellAddr.InRange(en.Replace("$", ""), range)) list.Add(c.Address + " (enabled by " + en + ")");
            }
            return list;
        }

        // ================================================================= the property sheet (UI Automation)

        static AutomationElement ById(AutomationElement root, string id)
        {
            return root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
        }

        static bool IsWaiting(AutomationElement e)
        {
            var c = e.Current;
            return (c.ClassName ?? "").IndexOf("WaitingDialog", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   (c.AutomationId ?? "").IndexOf("WaitingDialog", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   (c.Name ?? "").IndexOf("WaitingDialog", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>The message Vision Suite shows when the spreadsheet editor lost the device (the editor crashed), or null.</summary>
        public static string LostConnection()
        {
            foreach (var d in VisionSuiteUi.Dialogs())
            {
                try
                {
                    // never the text of the property sheet itself: a walk of its image grid while it retrains is what crashes
                    var title = d.Current.Name ?? "";
                    if (title.IndexOf("Property Sheet", StringComparison.OrdinalIgnoreCase) >= 0 || IsWaiting(d)) continue;
                    var text = title + " " + VisionSuiteUi.DialogText(d);
                    if (text.IndexOf("unexpectedly closed", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("Break Existing Connection", StringComparison.OrdinalIgnoreCase) >= 0)
                        return text.Trim();
                }
                catch (ElementNotAvailableException) { }
            }
            return null;
        }

        public const string CrashHelp = "Vision Suite lost its connection to the spreadsheet editor (the job is still on the emulator). Recover with " +
                                        "workspace_setup action='connect' and answer 'Break Existing Connection?' with Yes: the classes and collected samples are kept, " +
                                        "labels not yet confirmed with OK are lost. Then edge_ai_train only=['<the class it was on>'] collect=false labels its collected images, and " +
                                        "edge_ai_train only=[the classes not done] trains the rest.";

        /// <summary>True while Vision Suite shows its busy window (after opening the property sheet, Apply Label or OK).</summary>
        public static bool Busy()
        {
            foreach (var d in VisionSuiteUi.Dialogs())
            {
                try
                {
                    if (IsWaiting(d)) return true;
                    foreach (AutomationElement c in d.FindAll(TreeScope.Children, Condition.TrueCondition))
                        if (IsWaiting(c)) return true;
                }
                catch (ElementNotAvailableException) { }
            }
            return false;
        }

        /// <summary>Waits until Vision Suite's busy window has come and gone (or never came): idle on two looks a second
        /// apart. Throws when the editor crashed meanwhile, or after <paramref name="timeoutMs"/>.</summary>
        public static void WaitUntilIdle(int timeoutMs, Action<string> say, string what)
        {
            var sw = Stopwatch.StartNew();
            Thread.Sleep(1500);
            int idle = 0;
            bool told = false;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                var lost = LostConnection();
                if (lost != null) throw new ToolException(CrashHelp + " (Vision Suite: " + Cell.Clip(lost, 160) + ")");
                bool busy;
                try { busy = Busy(); } catch (Exception) { busy = true; }
                idle = busy ? 0 : idle + 1;
                if (idle >= 2) return;
                if (busy && !told && sw.ElapsedMilliseconds > 8000) { say("Vision Suite is busy " + what); told = true; }
                Thread.Sleep(1000);
            }
            throw new ToolException("Vision Suite was still busy " + what + " after " + (timeoutMs / 1000) + " s.");
        }

        /// <summary>The classifier's property sheet window, if it is open.</summary>
        public static AutomationElement OpenSheetWindow()
        {
            var w = VisionSuiteUi.OpenPropertySheetWindow();
            return w != null && (w.Current.Name ?? "").IndexOf("Classify", StringComparison.OrdinalIgnoreCase) >= 0 ? w : null;
        }

        /// <summary>Opens the classifier's property sheet (a double-click on its cell, as a person does) and waits until it
        /// has loaded its images.</summary>
        public static AutomationElement OpenSheet(AutomationElement main, string cell, Action<string> say)
        {
            var other = VisionSuiteUi.OpenPropertySheetWindow();
            if (other != null && OpenSheetWindow() == null) throw new ToolException("Another property sheet is open in Vision Suite ('" + other.Current.Name + "'): close it first.");
            AutomationElement w;
            try { w = VisionSuiteUi.OpenPropertySheet(main, cell); }
            catch (ToolException)
            {
                // the cell is out of view: the formula bar's address box brings it in, then the double-click
                VisionSuiteUi.GoToCell(main, cell);
                w = VisionSuiteUi.OpenPropertySheet(main, cell);
            }
            if ((w.Current.Name ?? "").IndexOf("Classify", StringComparison.OrdinalIgnoreCase) < 0)
            {
                VisionSuiteUi.Cancel(w);
                throw new ToolException("Cell " + cell + " opened '" + w.Current.Name + "', not an EdgeAIClassify property sheet.");
            }
            WaitUntilIdle(180000, say, "loading the classifier's images");
            return w;
        }

        /// <summary>Shows a tab of the property sheet; with <paramref name="say"/>, waits until Vision Suite has drawn it
        /// (the Images tab loads its thumbnails behind the busy window).</summary>
        public static void SelectTab(AutomationElement sheet, string id, Action<string> say = null)
        {
            var tab = ById(sheet, id);
            object p;
            if (tab == null || !tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) throw new ToolException("The classifier's property sheet has no tab '" + id + "'.");
            if (((SelectionItemPattern)p).Current.IsSelected) return;
            ((SelectionItemPattern)p).Select();
            Thread.Sleep(800);
            if (say != null) WaitUntilIdle(120000, say, "showing the classifier's images");
        }

        /// <summary>One look at the Images tab: the class rows, and the list of unlabelled images of each row that has any.</summary>
        public static List<ClassRow> ReadRows(AutomationElement sheet, List<AutomationElement> unlabelledLists)
        {
            var rows = new List<ClassRow>();
            var grid = ById(sheet, "ClassifyDialog_ImagesGridDataGrid");
            if (grid == null) throw new ToolException("The Images tab of the classifier's property sheet shows no image grid.");
            ClassRow row = null;
            foreach (AutomationElement cell in grid.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "DataGridCell")))
            {
                var name = cell.Current.Name ?? "";
                if (!name.StartsWith("Item:", StringComparison.Ordinal))
                {
                    row = ParseRow(name);
                    if (row != null) rows.Add(row);
                    continue;
                }
                // the 'Unlabeled Images' column of the row
                if (unlabelledLists == null || row == null || row.Unlabelled == 0 || !name.EndsWith("Column Display Index: 2", StringComparison.Ordinal)) continue;
                var item = cell.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "ListBoxItem"));
                if (item != null) unlabelledLists.Add(item);
            }
            return rows;
        }

        /// <summary>The Model Health bar's value (0-100), or null.</summary>
        public static double? ModelHealth(AutomationElement sheet)
        {
            foreach (AutomationElement bar in sheet.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "ModelHealthControl_ProgressBar")))
            {
                object p;
                try { if (bar.TryGetCurrentPattern(RangeValuePattern.Pattern, out p)) return ((RangeValuePattern)p).Current.Value; }
                catch (ElementNotAvailableException) { }
            }
            return null;
        }

        /// <summary>Adds a class on the Train tab (Add Class, its name, OK), as a person does.</summary>
        public static void AddClass(AutomationElement sheet, string name)
        {
            SelectTab(sheet, "ClassifyDialog_TrainTab");
            var before = VisionSuiteUi.Dialogs().Select(d => d.Current.NativeWindowHandle).ToList();
            var add = ById(sheet, "ClassifyControl_AddClass");
            object p;
            if (add == null || !add.Current.IsEnabled || !add.TryGetCurrentPattern(InvokePattern.Pattern, out p)) throw new ToolException("The classifier's Add Class button is not available.");
            ((InvokePattern)p).Invoke();
            var dlg = VisionSuiteUi.WaitForDialog(10000, d => !before.Contains(d.Current.NativeWindowHandle) && ById(d, "NewClassName_TextBox") != null);
            if (dlg == null) throw new ToolException("Add Class did not open the 'Add New Class' window.");
            var box = ById(dlg, "NewClassName_TextBox");
            object vp;
            if (!box.TryGetCurrentPattern(ValuePattern.Pattern, out vp)) throw new ToolException("The class name box cannot be filled in.");
            ((ValuePattern)vp).SetValue(name);
            Thread.Sleep(300);
            var ok = ById(dlg, "NewClassName_Accept");
            if (ok == null || !ok.Current.IsEnabled)
            {
                var cancel = ById(dlg, "NewClassName_Reject");
                if (cancel != null) ((InvokePattern)cancel.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                throw new ToolException("Vision Suite would not take the class name '" + name + "'.");
            }
            ((InvokePattern)ok.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 8000)
            {
                Thread.Sleep(300);
                try { var _ = dlg.Current.Name; } catch (ElementNotAvailableException) { return; }
                if (!VisionSuiteUi.Dialogs().Any(d => { try { return d.Current.NativeWindowHandle == dlg.Current.NativeWindowHandle; } catch (ElementNotAvailableException) { return false; } })) return;
            }
            throw new ToolException("The 'Add New Class' window stayed open after OK (is '" + name + "' already a class?).");
        }

        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        /// <summary>True when the keyboard focus is inside <paramref name="sheet"/>: keys go only there.</summary>
        static bool FocusInside(AutomationElement sheet)
        {
            var f = AutomationElement.FocusedElement;
            var walker = TreeWalker.ControlViewWalker;
            for (int depth = 0; f != null && depth < 60; depth++)
            {
                if (Automation.Compare(f, sheet)) return true;
                f = walker.GetParent(f);
            }
            return false;
        }

        /// <summary>
        /// Labels every unlabelled image of the open Images tab as <paramref name="className"/>, list by list: one image
        /// selected, Ctrl+A (only with the keyboard focus inside the property sheet), the class picked in the label box,
        /// Apply Label, then the busy window waited out. Returns the class rows afterwards.
        /// </summary>
        public static List<ClassRow> LabelAll(AutomationElement sheet, string className, int expected, Action<string> say, out int labelled)
        {
            labelled = 0;
            SelectTab(sheet, "ClassifyDialog_ImagesTab", say);
            var lists = new List<AutomationElement>();
            var rows = ReadRows(sheet, lists);
            int unlabelled = rows.Sum(r => r.Unlabelled);
            if (unlabelled == 0) throw new ToolException("The classifier holds no unlabelled image after collecting " + className + ": Collect samples collected nothing.");
            if (expected > 0 && unlabelled > expected)
                throw new ToolException("The classifier holds " + unlabelled + " unlabelled images but only " + expected + " were collected for " + className +
                                        ": the others are not this class, so nothing was labelled (" + RowsText(rows) + ").");
            for (int round = 0; round < rows.Count + 3 && lists.Count > 0; round++)
            {
                var first = lists[0];
                var list = TreeWalker.ControlViewWalker.GetParent(first);
                int inList = list.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "ListBoxItem")).Count;
                say("Labelling " + inList + " image" + (inList == 1 ? "" : "s") + " as " + className);
                ((SelectionItemPattern)first.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
                bool focused = false;
                for (int attempt = 0; attempt < 3 && !focused; attempt++)
                {
                    try { first.SetFocus(); } catch (InvalidOperationException) { }
                    Thread.Sleep(400);
                    focused = FocusInside(sheet);
                }
                if (!focused) throw new ToolException("The keyboard focus is not in the classifier's property sheet (another window has it), so no keys were sent. " +
                                                      "Leave the PC alone while the classifier is trained and call edge_ai_train again (only=['" + className + "']).");
                keybd_event(0x11, 0, 0, UIntPtr.Zero);   // Ctrl
                keybd_event(0x41, 0, 0, UIntPtr.Zero);   // A
                keybd_event(0x41, 0, 2, UIntPtr.Zero);
                keybd_event(0x11, 0, 2, UIntPtr.Zero);
                Thread.Sleep(600);
                object sp;
                int selected = list.TryGetCurrentPattern(SelectionPattern.Pattern, out sp) ? ((SelectionPattern)sp).Current.GetSelection().Length : 0;
                if (selected < inList) throw new ToolException("Ctrl+A selected " + selected + " of the " + inList + " unlabelled images in the list: nothing was labelled.");
                PickLabel(sheet, className);
                var apply = ById(sheet, "ClassifyEditControl_ApplyLabelButton");
                if (apply == null || !apply.Current.IsEnabled) throw new ToolException("Apply Label is not available in the classifier's property sheet.");
                ((InvokePattern)apply.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                labelled += selected;
                WaitUntilIdle(180000, say, "applying the labels");
                lists.Clear();
                rows = ReadRows(sheet, lists);
            }
            if (lists.Count > 0) throw new ToolException("Unlabelled images are still left after labelling " + className + " (" + RowsText(rows) + ").");
            return rows;
        }

        /// <summary>Picks a class in the Images tab's label box and checks the box shows it.</summary>
        static void PickLabel(AutomationElement sheet, string className)
        {
            var combo = ById(sheet, "ClassifyEditControl_SelectedLabelComboBox");
            if (combo == null) throw new ToolException("The classifier's label box was not found.");
            object ep, vp;
            if (combo.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out ep)) { ((ExpandCollapsePattern)ep).Expand(); Thread.Sleep(400); }
            var opt = combo.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
                new PropertyCondition(AutomationElement.NameProperty, className)));
            object ip;
            if (opt != null && opt.TryGetCurrentPattern(SelectionItemPattern.Pattern, out ip)) ((SelectionItemPattern)ip).Select();
            else if (combo.TryGetCurrentPattern(ValuePattern.Pattern, out vp)) ((ValuePattern)vp).SetValue(className);
            if (ep != null) { try { ((ExpandCollapsePattern)ep).Collapse(); } catch (InvalidOperationException) { } }
            Thread.Sleep(300);
            var shown = combo.TryGetCurrentPattern(ValuePattern.Pattern, out vp) ? ((ValuePattern)vp).Current.Value : null;
            if (!string.Equals(shown, className, StringComparison.Ordinal))
                throw new ToolException("The label box shows '" + shown + "', not " + className + ": nothing was labelled.");
        }

        /// <summary>Presses the property sheet's OK (labels are kept only on OK) and waits until it has closed.</summary>
        public static void PressOk(AutomationElement sheet, Action<string> say)
        {
            var ok = ById(sheet, "OkayCancelPanel_OkayButton");
            if (ok == null || !ok.Current.IsEnabled) throw new ToolException("The property sheet's OK button is not available.");
            ((InvokePattern)ok.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            WaitUntilIdle(180000, say, "keeping the labels");
            var sw = Stopwatch.StartNew();
            while (OpenSheetWindow() != null && sw.ElapsedMilliseconds < 15000) Thread.Sleep(500);
            if (OpenSheetWindow() != null) throw new ToolException("The classifier's property sheet did not close after OK.");
        }

        /// <summary>Closes the property sheet without changes (Cancel) and waits until Vision Suite is idle again, so the
        /// next step never takes its busy window for a dialog of its own.</summary>
        public static void PressCancel(AutomationElement sheet, Action<string> say)
        {
            var cancel = ById(sheet, "OkayCancelPanel_CancelButton");
            if (cancel != null && cancel.Current.IsEnabled) ((InvokePattern)cancel.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            else VisionSuiteUi.Cancel(sheet);
            var sw = Stopwatch.StartNew();
            while (OpenSheetWindow() != null && sw.ElapsedMilliseconds < 15000) Thread.Sleep(500);
            WaitUntilIdle(60000, say, "closing the property sheet");
        }

        // ================================================================= self-test (no Vision Suite)

        public static List<string> SelfTest()
        {
            var fails = new List<string>();
            Action<bool, string> check = (ok, what) => { if (!ok) fails.Add(what); };

            // class rows as the Images tab names them
            var r = ParseRow("FORWARD\r\n12 (6)");
            check(r != null && r.Name == "FORWARD" && r.Total == 12 && r.Labelled == 6 && r.Unlabelled == 6, "row 'FORWARD\\n12 (6)'");
            r = ParseRow("NO CAP 3 (0)");
            check(r != null && r.Name == "NO CAP" && r.Total == 3 && r.Labelled == 0, "row 'NO CAP 3 (0)'");
            check(ParseRow("Item: Cognex.InSight.EdgeAI.ViewModels.PropertySheets.ClassViewModel, Column Display Index: 2") == null, "a cell that is not a class row");
            check(RowsText(new[] { ParseRow("A 2 (1)"), ParseRow("B 4 (4)") }) == "A 2 (1), B 4 (4)", "rows text");

            // the classifier and its Collect Samples check box (the layout's own cells and a hand-built result block)
            var sh = new Sheet(new JsonObject());
            sh.GetOrCreate("I7").Expression = "CheckBox(\"\")";
            sh.GetOrCreate("I7").Name = "Setting_CollectSamples";
            sh.GetOrCreate("I7").State = ControlStates.Bytes(ControlStates.CheckBox("", false));
            sh.GetOrCreate("D17").Expression = "EdgeAIClassify($A$0,0,0,0,GetX($I$9),GetY($I$9),GetWidth($I$9),GetHeight($I$9),GetAngle($I$9),$I$7,1,$I$8,0)";
            sh.GetOrCreate("D17").Name = "Step_Classify";
            sh.GetOrCreate("H14").Expression = "CheckBox(\"Collect Samples\")";
            sh.GetOrCreate("A14").Expression = "ViDiELClassify($A$0,0,0,0,10,10,100,100,0,$H$14,0,70,1)";
            sh.GetOrCreate("A30").Expression = "EdgeAIClassify($A$0,0,0,0,10,10,100,100,0,1,0,70,1)";
            var all = FindClassifiers(sh);
            check(all.Count == 3 && all[0].Cell == "A14" && all[0].CollectCell == "H14" && all[1].Cell == "D17" && all[1].CollectCell == "I7" && all[2].CollectCell == null,
                  "classifiers and their Collect Samples cells: " + string.Join("; ", all.Select(k => k.Cell + "=" + k.CollectCell).ToArray()));
            string why = null;
            try { PickClassifier(sh, null); } catch (ToolException ex) { why = ex.Message; }
            check(why != null && why.Contains("pass cell="), "several classifiers need cell=");
            var k17 = PickClassifier(sh, "$D$17");
            string problem;
            var box = CollectSwitch(sh, k17, out problem);
            check(box != null && problem == null && box.Address == "I7", "I7 is D17's Collect Samples switch");
            CollectSwitch(sh, all[2], out problem);
            check(problem != null && problem.Contains("not a cell"), "a fixed 1 is no switch");
            var on = SwitchedCopy(box, true);
            check(IsTicked(on) == true && IsTicked(box) == false && on.Name == "Setting_CollectSamples" && on.Expression == box.Expression && Json.Write(on.State).Contains("AQAAAAAAAAAAAAA="),
                  "switched copy ticks only the copy: " + Json.Write(on.State));
            var labelled = SwitchedCopy(sh.Get("H14"), true);
            check(Json.Write(labelled.State).Contains(Convert.ToBase64String(ControlStates.CheckBox("Collect Samples", true))), "the check box keeps its label");
            check(ShownTicked("1") == true && ShownTicked("False") == false && ShownTicked("?") == null, "a shown check box value");

            // classes from the labelled training set
            var sets = new JobFolders.ImageSets { Folder = "C:\\job", Source = "C:\\img" };
            sets.Train = new List<string> { "C:\\img\\a1.bmp", "C:\\img\\a2.bmp", "C:\\img\\b1.bmp", "C:\\img\\n1.bmp", "C:\\img\\x1.bmp" };
            sets.Test = new List<string> { "C:\\img\\a3.bmp" };
            sets.Labels["a1.bmp"] = "good"; sets.Labels["a2.bmp"] = "good"; sets.Labels["a3.bmp"] = "good";
            sets.Labels["b1.bmp"] = "bad"; sets.Labels["n1.bmp"] = "none";
            sets.Classes = new List<string> { "none", "good", "bad" };
            var plan = PlanClasses(sets, "train", Json.Obj("good", "FORWARD", "bad", "BACKWARD"), new List<string> { "None" }, null);
            check(plan.Count == 3 && plan[0].Class == "None" && plan[0].Images.Count == 1 && plan[1].Class == "FORWARD" && plan[1].Images.Count == 2 && plan[2].Class == "BACKWARD",
                  "class plan: " + string.Join(", ", plan.Select(b => b.Label + "->" + b.Class + " " + b.Images.Count).ToArray()));
            plan = PlanClasses(sets, "train", null, null, new List<string> { "bad" });
            check(plan.Count == 1 && plan[0].Class == "BAD" && plan[0].Images.Single() == "C:\\img\\b1.bmp", "only one class, named in capitals");
            check(PlanClasses(sets, "all", null, null, null).First(b => b.Label == "good").Images.Count == 3, "the 'all' set");
            why = null;
            try { PlanClasses(sets, "train", null, null, new List<string> { "sideways" }); } catch (ToolException ex) { why = ex.Message; }
            check(why != null && why.Contains("sideways"), "an unknown class in only");

            // a class larger than the filmstrip holds: what it took is collected, the rest goes in the next batch
            var down = Enumerable.Range(1, 5).Select(i => "C:\\img\\down_" + i + ".bmp").ToList();
            var held = FilesInFilmstrip(new List<string> { "down_1", "down_2", "down_3" }, down);
            check(held.Count == 3 && held[2] == "C:\\img\\down_3.bmp", "the filmstrip held 3 of 5: " + string.Join(", ", held.ToArray()));
            held = FilesInFilmstrip(new List<string> { "down_4", "down_5" }, down.Skip(3).ToList());
            check(held.Count == 2, "the next batch holds the other 2");
            held = FilesInFilmstrip(new List<string> { "x" }, new List<string> { "C:\\a\\x.bmp", "C:\\b\\x.bmp" });
            check(held.Count == 1 && held[0] == "C:\\a\\x.bmp", "a file named like another waits for a later batch");
            held = FilesInFilmstrip(new List<string> { "0001", "0002" }, down);
            check(held.Count == 2 && held[0] == down[0] && held[1] == down[1], "frames labelled otherwise: the first frames' worth of files");

            // copy_to: a trained per-row classifier copied to the rows below (relative references move, $ ones stay)
            var rows = new Sheet(new JsonObject());
            rows.GetOrCreate("H14").Expression = "CheckBox(\"Collect Samples\")";
            rows.GetOrCreate("J341").Expression = "EdgeAIClassify($A$0,0,0,0,GetX(I341),GetY(I341),GetWidth(I341),GetHeight(I341),GetAngle(I341),$H$14,0,70,1)";
            rows.GetOrCreate("J342").Expression = "EdgeAIClassify($A$0,0,0,0,GetX(I342),GetY(I342),GetWidth(I342),GetHeight(I342),GetAngle(I342),$H$14,0,70,1)";
            rows.GetOrCreate("K341").Expression = "GetClass($J$341)";
            rows.GetOrCreate("J5").Expression = "EdgeAIClassify($A$0,0,0,0,GetX(I0),GetY(I0),GetWidth(I0),GetHeight(I0),GetAngle(I0),$H$14,0,70,1)";
            var k341 = PickClassifier(rows, "J341");
            var copies = PlanCopies(rows, k341, new[] { "J342:J343", "$J$343" });
            check(copies.Count == 2 && copies[0].Target == "J342" && copies[0].Replaces != null && copies[0].Formula == rows.Get("J342").Expression &&
                  copies[1].Target == "J343" && copies[1].Replaces == null && copies[1].Formula.Contains("GetX(I343)") && copies[1].Formula.Contains("$H$14"),
                  "copies: " + string.Join("; ", copies.Select(c => c.Target + "=" + c.Formula).ToArray()));
            foreach (var bad in new[] { "K341", "J341", "H14", "A0", "nonsense" })
            {
                why = null;
                try { PlanCopies(rows, k341, new[] { bad }); } catch (ToolException ex) { why = ex.Message; }
                check(why != null, "copy_to " + bad + " is refused");
            }
            why = null;
            try { PlanCopies(rows, PickClassifier(rows, "J5"), new[] { "J4" }); } catch (ToolException ex) { why = ex.Message; }
            check(why != null && why.Contains("off the sheet"), "a copy that moves a reference off the sheet is refused: " + why);
            // the saved copies checked against the trained cell
            rows.Get("J341").State = Json.Obj("num_images", 146);
            rows.Get("J342").State = Json.Obj("num_images", 146);
            check(CopyDifference(rows.Get("J341"), rows.Get("J342"), copies[0], null) == null, "a copy with the same samples and formula matches");
            rows.Get("J342").State = Json.Obj("num_images", 0);
            var diff = CopyDifference(rows.Get("J341"), rows.Get("J342"), copies[0], null);
            check(diff != null && diff.Contains("0 samples where J341 has 146"), "an untrained copy is named: " + diff);
            check(CopyDifference(rows.Get("J341"), rows.Get("J343"), copies[1], null) != null, "a copy that did not land is named");

            // the TEST LOG rows of a job (as in the Cap-EdgeAI design: B50 heading, D51:E52 the log)
            var job = new Sheet(new JsonObject());
            job.GetOrCreate("B50").Expression = "'TEST LOG  (Claude's test runs on the emulator only - these rows are cleared before delivery)";
            job.GetOrCreate("D51").Expression = "Now($A$0)"; job.GetOrCreate("D51").Name = "Output_TestNow";
            job.GetOrCreate("E51").Expression = "GetClock($D$51,\"%Y%m%d\")"; job.GetOrCreate("E51").Name = "Output_TestTime";
            job.GetOrCreate("D52").Expression = "Stringf(\"%s\\r\\n\",$E$51)"; job.GetOrCreate("D52").Name = "Output_TestLine";
            job.GetOrCreate("E52").Expression = "WriteData($D$52,$A$0,0,\"\",\"\",\"\",\"\",\"log\",3,1)"; job.GetOrCreate("E52").Name = "Output_TestWrite";
            job.GetOrCreate("B40").Expression = "'RESULTS";
            List<string> others;
            var range = TestLogRange(job, out others);
            check(range == "B50:E52" && others.Count == 0, "test log range: " + range + " others " + string.Join(",", others.ToArray()));
            check(ReadersOf(job, range).Count == 0, "nothing else reads the test log");
            job.GetOrCreate("C51").Expression = "1";
            job.GetOrCreate("F70").Expression = "Len($D$52)";
            range = TestLogRange(job, out others);
            check(others.SequenceEqual(new[] { "C51" }), "a cell in the range that is not part of the log is named");
            check(ReadersOf(job, range).SequenceEqual(new[] { "F70 -> D52" }), "a reader outside the range is named");
            var none = new Sheet(new JsonObject());
            none.GetOrCreate("B2").Expression = "'TITLE";
            check(TestLogRange(none, out others) == null, "a job without a test log");
            var headOnly = new Sheet(new JsonObject());
            headOnly.GetOrCreate("B60").Expression = "'Test log (emulator)";
            headOnly.GetOrCreate("C61").Expression = "Now($A$0)";
            headOnly.GetOrCreate("D62").Expression = "WriteData($C$61,$A$0,0,\"\",\"\",\"\",\"\",\"x\",3,1)";
            headOnly.GetOrCreate("B64").Expression = "'NOTES";
            check(TestLogRange(headOnly, out others) == "B60:D62", "a heading alone takes the rows under it up to an empty row");
            return fails;
        }
    }
}
