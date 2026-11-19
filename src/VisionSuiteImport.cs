using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace IsvsMcp
{
    /// <summary>
    /// End-to-end import of a cell block into In-Sight Vision Suite, using only the clicks a user would make:
    /// (1) back up the job that is open when the build replaces it (Save Job As, so Vision Suite signs the backup),
    /// (2) open the base job, (3) paste the block at its top-left cell, (4) Save Job As the new file - one save, checked
    /// afterwards. Vision Suite and the firmware
    /// validate, apply and sign the job exactly as for a manual edit. Every step is logged for the user.
    /// </summary>
    public static class VisionSuiteImport
    {
        public sealed class Plan
        {
            public string BaseJob;          // job to open first (null = keep the job that is open)
            public bool StartBlank;         // File > New Job instead of opening BaseJob
            public string Frame;            // filmstrip frame to show before pasting (the training image)
            public string ImagePath;        // image file to load before pasting (preferred over Frame)
            public Func<string, Action<string>, string> Verify;   // checks the saved job file: null when it checks out, else the reason
            public string CheckPath;        // the check copy: a failed build is kept there; a job not saved (save: false) is saved there to be checked
            public readonly List<ThenStep> Then = new List<ThenStep>();
            public string SaveAs;           // full output path
            public bool Overwrite;
            public string BackupPath;       // where to save the currently open job first (null = no backup: nothing open is replaced)
            public bool DiscardCurrent;     // the user said the open job may be discarded (no backup needed)
            public Func<string, string> FindJobFile;   // job name -> its .jobx (to tell whether the open job has unsaved changes)
            /// <summary>The block as paste parts (top-left cell → CopyBufferObject): one part for a small block, row bands
            /// for a large one or one with an Edge AI tool (<see cref="ChunkBytesFor"/>). "WebException: NotFound" on a
            /// paste means Vision Suite rejected a cell's content (bad cell name, unsupported function form), not the size
            /// — fix the content; a paste that only does not show in time was slow.</summary>
            public readonly List<KeyValuePair<string, JsonObject>> Chunks = new List<KeyValuePair<string, JsonObject>>();
            public string FirstCell;        // a pasted cell that shows plain text or a number (LandProbe), used to see the paste land
            public string EditorDir;
            public readonly List<KeyValuePair<string, JsonObject>> Extras = new List<KeyValuePair<string, JsonObject>>(); // single cells outside the block
            /// <summary>Edge AI tool cells, pasted one by one after the block, each followed by <see cref="SingleWaitMs"/>
            /// (see <see cref="HoldOut"/>).</summary>
            public readonly List<KeyValuePair<string, JsonObject>> Singles = new List<KeyValuePair<string, JsonObject>>();
            public Action<string> OnStep;   // progress for the user (each logged step)
            public List<Cell> BlockCells;   // every pasted cell, to find the one Vision Suite refuses (blank builds)
            /// <summary>The cells of the design a saved job file lacks (null: not checked). They are pasted again and the
            /// job saved once more before the checks; still missing after that, the build fails.</summary>
            public Func<string, List<Cell>> Missing;
            /// <summary>The job's Pass/Fail cell, set in Sensor > Job Status Settings before the save (null: left as it is).
            /// It is a job setting no paste carries, and a build from a blank job starts without one.</summary>
            public Cell JobStatusCell;
            public List<string> JobStatusFailOn;   // what fails it: err, lt0, eq0, gt0
            /// <summary>The operator view set in Sensor > Custom View Settings before the save ({range, name, show_image,
            /// show_graphics}; null: left as it is). Like the Job Pass/Fail cell, a job setting no paste carries.</summary>
            public JsonObject CustomView;
        }

        public sealed class ThenStep
        {
            public string Note;
            public List<KeyValuePair<string, JsonObject>> Cells;
            public int WaitMs;
            public string Frame;       // filmstrip frame to show after the cells (the job runs on it, e.g. to train a pattern)
            public string ImagePath;   // or an image file to open instead
        }

        /// <summary>Largest serialized CopyBufferObject sent in one paste. Default: everything in one paste (up to
        /// <see cref="LargeBlockBytes"/>); set ISVS_MCP_PASTE_BYTES (e.g. 100000) to split every block into row bands.</summary>
        public static int ChunkBytes
        {
            get
            {
                int v;
                var env = Environment.GetEnvironmentVariable("ISVS_MCP_PASTE_BYTES");
                return env != null && int.TryParse(env, out v) && v > 1000 ? v : 8000000;
            }
        }

        /// <summary>Row bands for a block that holds an Edge AI tool. Pasted whole, the Edge AI layout (293 cells, 41 KB)
        /// did not show in the sheet within 45 s three times in a row while each half pasted fine; in bands of this size,
        /// each pasted once Vision Suite was idle again, it landed in 6 s (2026-10-15).</summary>
        public const int EdgeAiChunkBytes = 15000;

        /// <summary>A block holding more than this (cells as stored) is pasted in row bands of <see cref="LargeBlockBandBytes"/>
        /// even without an Edge AI tool. Pasted whole, a 2,407-cell, 404 KB block did not show in the sheet within the 15 s
        /// the connector waited, while each half pasted fine on its own and 15 KB bands built it (2026-10-20); one of two
        /// tries of a 1,435-cell block did the same.</summary>
        public const int LargeBlockBytes = 150000;
        public const int LargeBlockBandBytes = 50000;

        /// <summary>The paste size for a block: ISVS_MCP_PASTE_BYTES when set, row bands when the block holds an Edge AI
        /// (or ViDi EL / OneVision) tool or more than <see cref="LargeBlockBytes"/>, otherwise the whole block in one paste.</summary>
        public static int ChunkBytesFor(IEnumerable<Cell> block)
        {
            int set;
            var env = Environment.GetEnvironmentVariable("ISVS_MCP_PASTE_BYTES");
            if (env != null && int.TryParse(env, out set) && set > 1000) return set;
            if (HoldsEdgeAi(block)) return EdgeAiChunkBytes;
            return StoredBytes(block) > LargeBlockBytes ? LargeBlockBandBytes : ChunkBytes;
        }

        /// <summary>Why a block goes in row bands, for the build's plan ("" when it is pasted whole).</summary>
        public static string BandReason(IEnumerable<Cell> block)
        {
            int set;
            var env = Environment.GetEnvironmentVariable("ISVS_MCP_PASTE_BYTES");
            if (env != null && int.TryParse(env, out set) && set > 1000) return "row bands of ISVS_MCP_PASTE_BYTES";
            if (HoldsEdgeAi(block)) return "row bands, because Vision Suite creates the Edge AI tool while it pastes";
            if (StoredBytes(block) > LargeBlockBytes) return "row bands, because a block over " + (LargeBlockBytes / 1000) + " KB pasted whole can take longer to show than a paste is waited for";
            return "";
        }

        /// <summary>The cells' size as stored (the row bands are measured in it; a paste buffer is a little larger).</summary>
        public static long StoredBytes(IEnumerable<Cell> cells)
        {
            return cells == null ? 0 : cells.Sum(c => (long)Json.Write(c.Raw).Length + 1);
        }

        /// <summary>True when one of the cells is an Edge AI, ViDi EL or OneVision tool.</summary>
        public static bool HoldsEdgeAi(IEnumerable<Cell> cells)
        {
            return cells != null && cells.Any(c => EdgeAiState.IsLearnedTool(c.Expression));
        }

        /// <summary>
        /// Edge AI tool cells (EdgeAIClassify, EdgeAISegment, EdgeAIAnomalyDetect, EdgeAIRead, the ViDiEL* names of older
        /// firmware, OneVision) are left out of the block's row bands and pasted one by one after it, each followed by
        /// <see cref="SingleWaitMs"/>. Vision Suite creates the tool (its model and workspace) while it pastes, and a band
        /// pasted meanwhile can be lost: a 4,949-cell design with five EdgeAIClassify cells in rows 341-345 lost its last row
        /// (B372:O372), and with the Edge AI table moved up, rows 344-345 and about 56 later cells; the same design with
        /// the five cells pasted one by one after the rest, 4 s apart, landed 4,949 of 4,949 (2026-10-21).
        /// </summary>
        public static bool HoldOut(Cell c)
        {
            return c != null && EdgeAiState.IsLearnedTool(c.Expression);
        }

        /// <summary>The wait after each Edge AI tool cell pasted on its own (see <see cref="HoldOut"/>).</summary>
        public const int SingleWaitMs = 4000;

        /// <summary>The Edge AI tool cells of a design, pasted one by one after the block (see <see cref="HoldOut"/>), in row order.</summary>
        public static List<KeyValuePair<string, JsonObject>> SinglesOf(IEnumerable<Cell> cells)
        {
            return cells.Where(HoldOut).OrderBy(c => c.Row).ThenBy(c => c.Col)
                        .Select(c => new KeyValuePair<string, JsonObject>(c.Address, VisionSuiteBridge.BuildCopyBuffer(new List<Cell> { c }, c.Address))).ToList();
        }

        /// <summary>
        /// The cell a paste is seen to land by: the first, row by row, that shows plain text or a number in the grid. An
        /// image cell (Filter, AcquireImage) shows nothing that tells it from an empty cell, so a build with a Filter in B2
        /// was taken for refused twice in a row (2026-10-20). Text first, then a number, then a formula that reads no image
        /// directly, then any formula; never an Edge AI tool cell (pasted later). Null when no cell shows anything.
        /// </summary>
        public static Cell LandProbe(IEnumerable<Cell> cells)
        {
            var list = (cells ?? new List<Cell>()).Where(c => c.Expression.Trim().Length > 0 && !HoldOut(c)).OrderBy(c => c.Row).ThenBy(c => c.Col).ToList();
            double d;
            return list.FirstOrDefault(c => c.IsText && c.Expression.Substring(1).Trim().Length > 0)
                ?? list.FirstOrDefault(c => double.TryParse(c.Expression.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))
                ?? list.FirstOrDefault(c => !c.IsText && !ReadsImageRx.IsMatch(c.Expression))
                ?? list.FirstOrDefault(c => !c.IsText);
        }

        // a formula that takes the acquired image (A0) returns an image or a tool's result structure, not a value the grid shows
        private static readonly System.Text.RegularExpressions.Regex ReadsImageRx =
            new System.Text.RegularExpressions.Regex(@"(?<![A-Za-z0-9_$])\$?A\$?0(?![0-9])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>Selects a cell: near the top via the grid itself (a real cell selection, fast for low rows),
        /// further down via the formula bar's address box.</summary>
        private static void Select(AutomationElement main, AutomationElement display, string address)
        {
            // every paste selects its cell first: a formula edit left open by stray keys is cancelled (red X) before the
            // selection moves, so the stray text never lands in a cell
            VisionSuiteUi.CancelStrayEdit(main);
            VisionSuiteUi.ShowGrid(main);
            int c, r;
            CellAddr.TryParse(address, out c, out r);
            // finding a cell in the grid's own tree takes longer the further down it is (seconds below row 40): those go
            // through the address box
            if (r > 40) { VisionSuiteUi.GoToCell(main, address); return; }
            // UI Automation first: no focus and no keys, so it works while the user works in another window
            try
            {
                VisionSuiteUi.SelectCell(display, address);
                if (VisionSuiteUi.SelectedCellIs(main, address)) return;
            }
            catch (ToolException) { }
            catch (ElementNotAvailableException) { }
            VisionSuiteUi.BringToFront(main);
            VisionSuiteUi.SelectCell(display, address);
        }

        /// <summary>Checks the paste and build rules without Vision Suite: a block with an Edge AI tool goes in row bands of
        /// about <see cref="EdgeAiChunkBytes"/> without its Edge AI cells (pasted on their own after it), a block over
        /// <see cref="LargeBlockBytes"/> in bands of <see cref="LargeBlockBandBytes"/>, a small one whole; the bands cover every
        /// row once and every cell once. Also the cell a paste is seen to land by, the land and save waits, the pastes that
        /// put missing cells back, the save name and the licence errors a check names.</summary>
        public static List<string> PasteSelfTest()
        {
            var fails = new List<string>();
            BuildRuleChecks(fails);
            if (Environment.GetEnvironmentVariable("ISVS_MCP_PASTE_BYTES") != null) return fails;   // the variable decides the bands then
            Func<int, int, List<Cell>> block = (rows, textLength) =>
            {
                var cells = new List<Cell>();
                for (int r = 0; r < rows; r++)
                    for (int c = 1; c <= 8; c++)
                        cells.Add(Cell.Create(CellAddr.Format(c, r), "'" + new string('x', textLength)));
                return cells;
            };
            // bands that follow each other row by row, each within the limit, together every cell that is not held out
            Action<List<Cell>, int, int, string> checkBands = (cells, rows, limit, what) =>
            {
                var bands = SplitIntoChunks(cells, 1, 0, 8, rows - 1);
                if (bands.Count < 2) fails.Add(what + " is pasted in row bands (" + bands.Count + " part)");
                int inBands = 0, nextRow = 0;
                foreach (var band in bands)
                {
                    var bandCells = ((List<object>)band.Value["cells"]).OfType<List<object>>().Select(raw => Json.AsString(raw[0])).ToList();
                    inBands += bandCells.Count;
                    if (cells.Where(HoldOut).Any(c => bandCells.Contains(c.Address))) fails.Add("band " + Json.AsString(band.Value["range"]) + " holds an Edge AI tool cell");
                    var range = Json.AsString(band.Value["range"]).Split(':');
                    int c0, r0, c1, r1;
                    CellAddr.TryParse(range[0], out c0, out r0);
                    CellAddr.TryParse(range[1], out c1, out r1);
                    if (r0 != nextRow || c0 != 1 || c1 != 8) fails.Add("band " + Json.AsString(band.Value["range"]) + " does not follow row " + (nextRow - 1));
                    nextRow = r1 + 1;
                    // a band holds whole rows up to the limit, measured on the cells as stored (a text cell's buffer also
                    // carries its text as the result, so the clipboard is larger)
                    long stored = StoredBytes(cells.Where(c => c.Row >= r0 && c.Row <= r1 && !HoldOut(c)));
                    if (stored > limit) fails.Add("band " + Json.AsString(band.Value["range"]) + " holds " + stored + " bytes of cells (limit " + limit + ")");
                }
                int pasted = cells.Count(c => !HoldOut(c));
                if (inBands != pasted || nextRow != rows) fails.Add(what + ": the bands hold " + inBands + " of " + pasted + " cells and end at row " + (nextRow - 1));
            };
            var plain = block(30, 70);
            var whole = SplitIntoChunks(plain, 1, 0, 8, 29);
            if (whole.Count != 1) fails.Add("a small block without Edge AI is pasted whole (" + whole.Count + " parts)");
            var ai = block(30, 70);
            ai[17 * 8 + 2] = Cell.Create("D17", "EdgeAIClassify($A$0,0,0,0,10,10,100,100,0,$I$7,1,70,0)");
            checkBands(ai, 30, EdgeAiChunkBytes, "a block with an Edge AI tool");
            var singles = SinglesOf(ai);
            if (singles.Count != 1 || singles[0].Key != "D17" || Json.AsString(singles[0].Value["range"]) != "D17")
                fails.Add("the Edge AI tool cell D17 is pasted on its own after the block (" + singles.Count + " single paste(s))");
            var large = block(80, 300);
            if (StoredBytes(large) <= LargeBlockBytes) fails.Add("the large test block is over " + LargeBlockBytes + " bytes (" + StoredBytes(large) + ")");
            checkBands(large, 80, LargeBlockBandBytes, "a block over " + (LargeBlockBytes / 1000) + " KB without Edge AI");
            if (BandReason(plain).Length != 0 || BandReason(large).Length == 0 || BandReason(ai).IndexOf("Edge AI", StringComparison.Ordinal) < 0)
                fails.Add("the build's plan says why a block goes in row bands");
            if (!HoldsEdgeAi(ai) || HoldsEdgeAi(plain) || !HoldsEdgeAi(new[] { Cell.Create("A3", "ViDiELClassify($A$0,0,0,0,1,1,9,9,0,0,0,70,1)") }))
                fails.Add("Edge AI tools are recognised (EdgeAI*, ViDiEL*)");
            foreach (var f in new[] { "EdgeAISegment($A$0,0,0,0,0,0,100,100,0,32,50,0)", "EdgeAIAnomalyDetect($A$0,0,0,0,0,0,9,9,0)", "EdgeAIRead($A$0,0,0,0,0,0,9,9,0)", "ViDiELClassify($A$0,0,0,0,1,1,9,9,0,0,0,70,1)" })
                if (!HoldOut(Cell.Create("C3", f))) fails.Add("an Edge AI tool is pasted on its own: " + f);
            if (HoldOut(Cell.Create("C3", "GetX($D$22,0)")) || HoldOut(Cell.Create("C3", "'EdgeAIClassify")))
                fails.Add("only Edge AI tool cells are pasted on their own (not cells that read them, not text)");
            return fails;
        }

        /// <summary>The checks of <see cref="PasteSelfTest"/> that do not depend on ISVS_MCP_PASTE_BYTES.</summary>
        private static void BuildRuleChecks(List<string> fails)
        {
            Action<bool, string> check = (ok, what) => { if (!ok) fails.Add(what); };
            // the cell a paste is seen to land by shows text or a number, never an image
            Func<string[][], string> probe = list => { var p = LandProbe(list.Select(x => Cell.Create(x[0], x[1]))); return p == null ? null : p.Address; };
            var filter = new[] { "B2", "Filter($A$0,0,0,0,0,0,2368,1120,0,0,3,3)" };
            check(probe(new[] { filter, new[] { "C2", "12" }, new[] { "B3", "'Title" } }) == "B3", "the landed check reads a text cell, not the Filter image in B2");
            check(probe(new[] { filter, new[] { "C2", "12" } }) == "C2", "without text, the landed check reads a number");
            check(probe(new[] { filter, new[] { "C2", "GetX($D$22,0)" } }) == "C2", "without text or a number, a formula that reads no image");
            check(probe(new[] { filter }) == "B2", "a block of image cells only is still checked");
            check(probe(new[] { new[] { "B2", "" }, new[] { "C2", "'  " } }) == null, "formatted empty cells show nothing to check");
            check(probe(new[] { new[] { "J341", "EdgeAIClassify($A$0,0,0,0,10,10,100,100,0,$I$7,1,70,0)" }, new[] { "B342", "'Slot 2" } }) == "B342",
                  "the landed check never reads an Edge AI tool (it is pasted after the block)");
            // the land wait grows with the block and has an end
            var small = new List<Cell> { Cell.Create("B2", "'x") };
            var big = Enumerable.Range(0, 1500).Select(i => Cell.Create(CellAddr.Format(1 + i % 8, i / 8), "'" + new string('x', 230))).ToList();
            var huge = Enumerable.Range(0, 3200).Select(i => Cell.Create(CellAddr.Format(1 + i % 8, i / 8), "'" + new string('x', 900))).ToList();
            check(LandWaitMs(small) == 15000 && LandWaitMs(new[] { Cell.Create("D17", "EdgeAIClassify($A$0,0,0,0,10,10,100,100,0,$I$7,1,70,0)") }) == 45000,
                  "a small block is waited for 15 s, one with an Edge AI tool 45 s");
            check(LandWaitMs(big) > 30000 && LandWaitMs(big) < 60000, "a block of about 400 KB is waited for longer (" + LandWaitMs(big) + " ms)");
            check(LandWaitMs(huge) == 180000, "the land wait ends at 3 minutes (" + LandWaitMs(huge) + " ms)");
            // missing cells go back in runs of neighbours (a wider range would clear the cells between), Edge AI tools alone
            var row = Enumerable.Range(1, 14).Select(c => Cell.Create(CellAddr.Format(c, 372), "'r" + c)).ToList();
            var parts = RepairParts(row);
            check(parts.Count == 1 && Json.AsString(parts[0].Value["range"]) == "B372:O372" && ((List<object>)parts[0].Value["cells"]).Count == 14,
                  "a whole missing row goes back in one paste of exactly B372:O372");
            row.RemoveAt(1);
            row.Add(Cell.Create("J341", "EdgeAIClassify($A$0,0,0,0,10,10,100,100,0,$I$7,1,70,0)"));
            parts = RepairParts(row);
            check(parts.Select(p => Json.AsString(p.Value["range"])).SequenceEqual(new[] { "B372", "D372:O372", "J341" }),
                  "missing cells with a gap go back as two pastes, the Edge AI tool on its own last: " + string.Join(" ", parts.Select(p => Json.AsString(p.Value["range"])).ToArray()));
            // the save wait grows with the job's run time
            check(SaveWaitMs(null) == 90000 && SaveWaitMs("Total: 0.2 ms") == 90006, "a save is waited for 90 s");
            check(SaveWaitMs("Total: 1500.0 ms") == 135000 && SaveWaitMs("Total: 1,500.0 ms") == 135000 && SaveWaitMs("Total: 1500,0 ms") == 135000,
                  "a job that runs 1.5 s is waited for 135 s (" + SaveWaitMs("Total: 1,500.0 ms") + ")");
            check(SaveWaitMs("Total: 60000 ms") == 300000, "the save wait ends at 5 minutes");
            // the save name: base_job for an edit of the open job, never a nameless ".jobx"
            Func<string, bool, string, string> saveName = (s, open, b) => { try { return Toolbox.SaveAsArg(s, open, b); } catch (ToolException) { return null; } };
            check(saveName(null, true, @"C:\x\Stack.jobx") == @"C:\x\Stack.jobx", "an edit of the open job without save_as saves over base_job");
            check(saveName("Cap-Check", false, null) == "Cap-Check.jobx" && saveName(@"C:\x\New.jobx", true, @"C:\x\Stack.jobx") == @"C:\x\New.jobx", "save_as is used as given (.jobx added)");
            check(saveName(null, false, null) == null && saveName(".jobx", false, null) == null && saveName(@"C:\x\.jobx", true, @"C:\x\Stack.jobx") == null && saveName("Accounts/A/ ", false, null) == null,
                  "a save name without a file name is refused");
            // a licence lost on the emulator is named as the cause
            var sh = new Sheet(new JsonObject());
            var trained = sh.GetOrCreate("D40");
            trained.Expression = "TrainPatMaxRedLine($A$0,0,0,0,10,10,100,100,0,0)";
            trained.Result = Json.Parse("{\"$type\":\"Error\",\"message\":\"Licenses not found.\",\"status\":-2147483517}");
            var find = sh.GetOrCreate("D45");
            find.Expression = "FindPatMaxRedLine($A$0,0,0,0,10,10,100,100,0,$D$40,1,50)";
            find.Result = Json.Parse("{\"$type\":\"Error\",\"message\":\"Error in input arguments.\",\"status\":-1}");
            var lic = Toolbox.LicenceErrors(sh);
            check(lic.Count == 1 && lic[0].Address == "D40", "a 'Licenses not found' cell is found (and only that one)");
        }

        /// <summary>Splits a block (all cells inside c0..c1 × r0..r1) into row bands of at most <see cref="ChunkBytesFor"/>
        /// each (a row is never split). Edge AI tool cells are left out (their addresses are cleared with the band): they
        /// are pasted on their own afterwards (<see cref="HoldOut"/>, <see cref="SinglesOf"/>).</summary>
        /// <summary>
        /// The rectangles an edit of the open job pastes its listed cells in (start_from 'open' without 'range'), as
        /// {c0, r0, c1, r1}, largest first. Listed cells up to <paramref name="gapCols"/> columns and
        /// <paramref name="gapRows"/> rows apart share a rectangle; the job's own cells between them go into the paste as
        /// they are (a paste clears what it does not hold), so each rectangle is one paste. Pasted cell by cell, an edit took
        /// about 3 s a cell (466 cells, some 25 minutes, and the user stopped it). A rectangle never takes in a cell of
        /// <paramref name="keepOut"/> (A0, cells holding trained data a paste cannot carry): a cluster that would is cut into
        /// bands of rows around it, and a row with one into runs of listed cells beside it. A lone cell is a 1x1 rectangle.
        /// </summary>
        public static List<int[]> EditBlocks(IEnumerable<string> listed, IEnumerable<string> keepOut, int gapCols = 3, int gapRows = 2)
        {
            Func<string, int[]> parse = a => { int c, r; return CellAddr.TryParse((a ?? "").Replace("$", ""), out c, out r) ? new[] { c, r } : null; };
            var pts = listed.Select(parse).Where(p => p != null).GroupBy(p => p[0] + "," + p[1]).Select(g => g.First()).ToList();
            var keep = keepOut.Select(parse).Where(p => p != null).ToList();
            Func<int[], bool> clear = b => !keep.Any(k => k[0] >= b[0] && k[0] <= b[2] && k[1] >= b[1] && k[1] <= b[3]);
            Func<IEnumerable<int[]>, int[]> box = ps => new[] { ps.Min(p => p[0]), ps.Min(p => p[1]), ps.Max(p => p[0]), ps.Max(p => p[1]) };
            // clusters: cells near each other (union-find over the cells in row order)
            int n = pts.Count;
            var parent = Enumerable.Range(0, n).ToArray();
            Func<int, int> find = null;
            find = i => parent[i] == i ? i : (parent[i] = find(parent[i]));
            var order = Enumerable.Range(0, n).OrderBy(i => pts[i][1]).ThenBy(i => pts[i][0]).ToList();
            for (int a = 0; a < n; a++)
                for (int b = a + 1; b < n && pts[order[b]][1] - pts[order[a]][1] <= gapRows; b++)
                    if (Math.Abs(pts[order[b]][0] - pts[order[a]][0]) <= gapCols) parent[find(order[a])] = find(order[b]);
            var rects = new List<int[]>();
            foreach (var g in Enumerable.Range(0, n).GroupBy(i => find(i)))
            {
                var cluster = g.Select(i => pts[i]).ToList();
                var whole = box(cluster);
                if (clear(whole)) { rects.Add(whole); continue; }
                var band = new List<int[]>();
                int lastRow = int.MinValue;
                foreach (var row in cluster.GroupBy(p => p[1]).OrderBy(r => r.Key))
                {
                    if (band.Count > 0 && row.Key - lastRow <= gapRows && clear(box(band.Concat(row)))) { band.AddRange(row); lastRow = row.Key; continue; }
                    if (band.Count > 0) { rects.Add(box(band)); band.Clear(); }
                    if (clear(box(row))) { band.AddRange(row); lastRow = row.Key; continue; }
                    // runs of listed cells in the row that do not reach over a kept cell
                    var cols = row.Select(p => p[0]).OrderBy(c => c).ToList();
                    int s = cols[0], e = cols[0];
                    foreach (var c in cols.Skip(1))
                    {
                        if (c - e <= gapCols && clear(new[] { s, row.Key, c, row.Key })) { e = c; continue; }
                        rects.Add(new[] { s, row.Key, e, row.Key });
                        s = e = c;
                    }
                    rects.Add(new[] { s, row.Key, e, row.Key });
                }
                if (band.Count > 0) rects.Add(box(band));
            }
            return rects.OrderByDescending(r => (r[2] - r[0] + 1) * (r[3] - r[1] + 1)).ThenBy(r => r[1]).ThenBy(r => r[0]).ToList();
        }

        public static List<KeyValuePair<string, JsonObject>> SplitIntoChunks(IList<Cell> block, int c0, int r0, int c1, int r1)
        {
            int maxBytes = ChunkBytesFor(block);
            var chunks = new List<KeyValuePair<string, JsonObject>>();
            var byRow = block.Where(c => !HoldOut(c)).GroupBy(c => c.Row).ToDictionary(g => g.Key, g => g.ToList());
            int start = r0; long size = 0;
            var cur = new List<Cell>();
            Action<int> emit = end =>
            {
                var range = CellAddr.Format(c0, start) + ":" + CellAddr.Format(c1, end);
                chunks.Add(new KeyValuePair<string, JsonObject>(CellAddr.Format(c0, start), VisionSuiteBridge.BuildCopyBuffer(cur.ToList(), range)));
            };
            for (int row = r0; row <= r1; row++)
            {
                List<Cell> rowCells;
                if (!byRow.TryGetValue(row, out rowCells)) rowCells = new List<Cell>();
                long rs = rowCells.Sum(c => (long)Json.Write(c.Raw).Length + 1);
                if (size > 0 && size + rs > maxBytes) { emit(row - 1); start = row; cur.Clear(); size = 0; }
                cur.AddRange(rowCells);
                size += rs;
            }
            emit(r1);
            return chunks;
        }

        public static void Run(Plan plan, StringBuilder log)
        {
            var sw = Stopwatch.StartNew();
            Action<string> step = s =>
            {
                log.AppendLine(string.Format("[{0,5:0.0}s] {1}", sw.Elapsed.TotalSeconds, s));
                if (plan.OnStep != null) plan.OnStep(s);
            };

            var main = VisionSuiteUi.MainWindow();
            VisionSuiteUi.ShowEditorTab(main);
            var status = VisionSuiteUi.Status();
            if (status.Str("spreadsheetEditor") != "open") throw new ToolException("The Vision Suite spreadsheet editor is not open. Open the emulator or camera in Vision Suite first.");
            var notOffline = VisionSuiteUi.NotOfflineReason(status);
            if (notOffline != null) throw new ToolException(notOffline);
            CloseHiddenDialogs(step);
            var open = VisionSuiteUi.Dialogs();
            if (open.Count > 0) throw new ToolException("Vision Suite has a dialog open ('" + open[0].Current.Name + "'). Close it and try again.");
            // the paste needs the clipboard: find out now, before a new job clears anything
            var clip = VisionSuiteBridge.ClipboardProblem();
            if (clip != null) throw new ToolException(clip + " Nothing was changed in Vision Suite.");
            VisionSuiteUi.BringToFront(main);
            step("Vision Suite ready (Offline). Open job: " + (CurrentJobTitle(main) ?? "?"));

            if (plan.BackupPath != null)
                BackupIfChanged(main, Path.GetDirectoryName(plan.BackupPath), plan.FindJobFile ?? (n => null), step);

            bool mayClear = plan.BackupPath != null || plan.DiscardCurrent;
            if (plan.StartBlank)
            {
                NewJob(main, mayClear, step);
                step("New blank job (only A0 = AcquireImage)");
            }
            else if (plan.BaseJob != null)
            {
                OpenJob(main, plan.BaseJob, mayClear, step);
                step("Opened base job " + Path.GetFileName(plan.BaseJob));
            }
            int filmPos = -1;   // the filmstrip frame the build is on (counted: the thumbnail highlight does not follow)
            if (!string.IsNullOrEmpty(plan.ImagePath)) step(OpenImage(main, plan.ImagePath));
            else if (!string.IsNullOrEmpty(plan.Frame)) step(GoToFrame(main, plan.Frame, ref filmPos, plan.StartBlank ? BlankJobPress(main, step) : null));

            int strayBefore = VisionSuiteUi.StrayEditsCancelled;
            Action strayNote = () =>
            {
                int n = VisionSuiteUi.StrayEditsCancelled - strayBefore;
                if (n > 0) step("Cancelled " + n + " formula edit(s) left open in the formula bar with its red X (keys typed into Vision Suite while the build had it in front)");
            };
            bool blockPaste = true;   // a refusal the refused-cell search can look for: the block's own paste
            try
            {
                PasteAll(main, plan, step);
                blockPaste = false;
                PasteSingles(main, plan, step);
                foreach (var t in plan.Then)
                {
                    bool byFrame = string.IsNullOrEmpty(t.ImagePath) && !string.IsNullOrEmpty(t.Frame);
                    if (byFrame)
                    {
                        // go to the frame next to it with the step's cells unchanged, then one press shows the frame with
                        // them, so a Train switch set here trains on that frame only
                        var names = FrameNames(main);
                        int ti = FrameIndex(names, t.Frame);
                        if (ti < 0) throw new ToolException("Frame '" + t.Frame + "' is not in the Record/Playback filmstrip. Frames: " + string.Join(", ", names.ToArray()));
                        if (names.Count > 1) step("Next to it first: " + GoToFrame(main, names[ti > 0 ? ti - 1 : 1], ref filmPos));
                    }
                    PasteCells(main, plan, t.Cells, "for step '" + t.Note + "'");
                    if (!string.IsNullOrEmpty(t.ImagePath)) step(OpenImage(main, t.ImagePath));
                    else if (byFrame) step(GoToFrame(main, t.Frame, ref filmPos));
                    Thread.Sleep(t.WaitMs);
                    step("Then: " + t.Note);
                }
                strayNote();
            }
            catch (ToolException ex)
            {
                // a formula edit left open by stray keys disables Paste and looks like a refused paste: cancel it first
                bool stray = (VisionSuiteUi.CancelStrayEdit(main) || VisionSuiteUi.StrayEditsCancelled > strayBefore) && IsRefusedPaste(ex.Message);
                strayNote();
                const string strayHint = " A formula edit was left open in Vision Suite's formula bar (keys typed into Vision Suite while the build had it in front) " +
                                         "and was cancelled with its red X: the cells are probably fine. Build again and leave Vision Suite alone while it builds.";
                // A rejected paste can be half-applied. Never leave that in Vision Suite: go back to a clean job.
                if (plan.BaseJob == null && !plan.StartBlank)
                {
                    if (stray) throw new ToolException(ex.Message + strayHint);
                    throw;
                }
                // "WebException: NotFound" names no cell: find it by pasting parts of the block into a blank job (not when
                // the stray edit explains it: the halves would paste fine and the search would take minutes)
                string found = null;
                // the cells of the block's own paste (the Edge AI tools are pasted on their own after it, and a single paste
                // or a 'then' step names its cell)
                var pasted = plan.BlockCells == null ? new List<Cell>() : plan.BlockCells.Where(c => !HoldOut(c)).ToList();
                if (stray) found = strayHint;
                else if (blockPaste && plan.StartBlank && pasted.Count > 1 && IsRefusedPaste(ex.Message))
                {
                    try
                    {
                        // Vision Suite showed "WebException: NotFound" (it refused something), or showed nothing and the
                        // paste did not appear, twice
                        bool named = ex.Message.IndexOf("did not appear in Vision Suite", StringComparison.OrdinalIgnoreCase) < 0;
                        step("Vision Suite " + (named ? "refused the paste without naming the cell" : "did not show the paste and named no cell") +
                             ": finding the cell by pasting parts of the block into a blank job");
                        var bad = FindRefusedCell(main, plan, pasted, step);
                        // both halves landing after a paste that did not appear means it was slow, not refused (a 404 KB block
                        // pasted whole, 2026-10-20): "cells together" sent people looking for a name used twice
                        found = bad != null
                            ? " The refused cell is " + bad.Address + ": " + Cell.Clip(bad.Expression, 400) + " (found by pasting parts of the block into a blank job)." + Formula.LengthHint(bad.Expression) + " Change that cell (read_guide 'spreadsheet-primer' lists the paste rules) and build again."
                            : named ? " No single cell is refused on its own: the refusal comes from cells together (for example a name used twice)."
                            : " Each part of the block pastes on its own and Vision Suite named no cell, so no cell is refused: the paste was only slow to show (timing), " +
                              "not refused because of a cell or a name used twice. Build again" +
                              (plan.Chunks.Count > 1 ? " (it was pasted in " + plan.Chunks.Count + " row bands; a smaller ISVS_MCP_PASTE_BYTES makes them smaller)."
                                                     : "; ISVS_MCP_PASTE_BYTES=" + LargeBlockBandBytes + " pastes it in row bands.");
                    }
                    catch (ToolException tx) { found = " " + tx.Message; Log.Write("Refused cell search: " + tx.Message); }
                    catch (Exception bx) { Log.Write("Could not find the refused cell: " + bx.Message); }
                }
                ResetToClean(main, plan, step);
                throw new ToolException(ex.Message.Replace(" Nothing was saved.", "").Replace(" (dismissed; nothing was saved)", " (dismissed)") + (found ?? "") + " Nothing was saved.");
            }
            // before the one save, so the file holds it; the build goes on without it (the result then names the step by hand)
            if (plan.JobStatusCell != null)
            {
                try { step(SetJobStatus(main, plan.JobStatusCell.Address, plan.JobStatusCell.Name, plan.JobStatusFailOn)); }
                catch (ToolException ex) { step("Job Status Settings not set: " + ex.Message); }
            }
            if (plan.CustomView != null)
            {
                try { step(ApplyCustomView(main, plan.CustomView)); }
                catch (ToolException ex) { step("Custom View Settings not set: " + ex.Message); }
            }
            if (plan.SaveAs == null && plan.Verify == null) { step("Not saved (save: false)"); return; }
            Thread.Sleep(1500); // let the job run once on the current image so the saved results are fresh
            // One save: the job file itself, checked afterwards. A separate check copy before it cost a second save (each
            // save runs the job again and sends the filmstrip back to its first frame). When a check fails, the job file
            // is put back as it was and the failed build is kept as the check copy. A job that is not saved (save: false)
            // is saved only as the check copy, to be checked.
            var target = plan.SaveAs ?? plan.CheckPath;
            if (target == null) throw new ToolException("verify needs a file to check: give save_as, or the check copy's path.");
            byte[] previous = null;
            var previousStamp = DateTime.MinValue;
            if (plan.SaveAs != null && (plan.Verify != null || plan.Missing != null) && File.Exists(plan.SaveAs))
            {
                previous = File.ReadAllBytes(plan.SaveAs);
                previousStamp = File.GetLastWriteTimeUtc(plan.SaveAs);
            }
            SaveBuild(main, target, plan.SaveAs == null || plan.Overwrite, step);
            // cells of the design the saved file lacks (a band lost while Vision Suite was still busy) are pasted again and the
            // job saved once more; a build that still lacks them fails like a failed check (one saved without its last row
            // while its checks passed, 2026-10-21)
            string lacking = null;
            if (plan.Missing != null)
            {
                try { lacking = RepairMissing(main, plan, target, step); }
                catch (ToolException rx) { lacking = "the saved job lacks cells of the design, and pasting them again stopped: " + rx.Message; }
            }
            if (lacking != null || plan.Verify != null)
            {
                string why = lacking;
                if (why == null)
                {
                    try { why = plan.Verify(target, step); }
                    catch (Exception vx) { why = "the check could not run (" + vx.Message + ")."; }
                }
                if (why != null)
                {
                    string putBack = null;
                    bool restored = plan.SaveAs == null || PutBack(plan.SaveAs, previous, previousStamp, plan.CheckPath, out putBack);
                    if (putBack != null) step(putBack);
                    bool reset = plan.BaseJob != null || plan.StartBlank;
                    ResetToClean(main, plan, step);
                    var failed = lacking != null ? "The build is incomplete" : "Verification failed";
                    throw new ToolException((restored ? failed + ", the job was NOT saved: " : failed + ": ") + why +
                                            (restored ? "" : " " + putBack) + (reset ? "" : " The job open in Vision Suite still has the change (not saved)."));
                }
                step("Verification passed");
            }
            if (plan.SaveAs == null) { step("Not saved (save: false); checked on the copy " + Path.GetFileName(target)); return; }
            step("Saved and signed by Vision Suite: " + plan.SaveAs);
        }

        /// <summary>What can fail the job's Pass/Fail cell: the design's word and the Job Status Settings check box.</summary>
        public static readonly KeyValuePair<string, string>[] JobStatusBoxes =
        {
            new KeyValuePair<string, string>("err", "QueueErrIsFail"), new KeyValuePair<string, string>("lt0", "QueueNegativeIsFail"),
            new KeyValuePair<string, string>("eq0", "QueueZeroIsFail"), new KeyValuePair<string, string>("gt0", "QueuePositiveIsFail")
        };

        /// <summary>The check boxes Vision Suite ticks in a new job, and the ones the Job Pass bit wants for a 1 = PASS cell.</summary>
        public static readonly string[] JobStatusDefault = { "err", "lt0", "eq0" };

        private static AutomationElement JobStatusWindow()
        {
            return VisionSuiteUi.Dialogs().FirstOrDefault(d => { try { return d.Current.AutomationId == "JobStatusConfig_Window"; } catch (ElementNotAvailableException) { return false; } });
        }

        /// <summary>
        /// Sets the job's Pass/Fail cell in Sensor > Job Status Settings. Its Watch Cell box takes no typing: Select Cell
        /// closes the window and leaves the sheet picking a cell, and the formula bar's green check hands the picked cell
        /// back to a new window (Enter starts an edit of the cell instead). The pick starts on the selected cell, or on the
        /// first cell its formula names when the formula starts with one ($T$6==$I$5 picked T6): a click on the cell, sent
        /// as a window message (the mouse does not move), puts it there. The window then has to show that cell. Whatever
        /// goes wrong, the window and the pick are cancelled, so a build can go on. Returns what was done.
        /// </summary>
        public static string SetJobStatus(AutomationElement main, string address, string name, IList<string> failOn)
        {
            var wanted = failOn ?? JobStatusDefault;
            VisionSuiteUi.ShowGrid(main);
            VisionSuiteUi.SelectCell(VisionSuiteUi.Display(main), address);
            AutomationElement window = null;
            try
            {
                InvokeMenuItem(main, "Sensor", "Menu_InSightRuntime_ShowJobStatusSettings");
                if (!WaitFor(10000, () => (window = JobStatusWindow()) != null)) throw new ToolException("the window did not open.");
                if (!VisionSuiteUi.PressButton(window, "Select Cell")) throw new ToolException("its Select Cell button was not found.");
                AutomationElement accept = null;
                if (!WaitFor(8000, () =>
                {
                    if (JobStatusWindow() != null) return false;
                    accept = VisionSuiteUi.Locate(main, "AcceptChanges", required: false, nearOnly: true);
                    return accept != null && accept.Current.IsEnabled;
                })) throw new ToolException("the sheet did not start picking a cell.");
                if (!VisionSuiteUi.ClickBlankCell(main, address)) throw new ToolException("cell " + address + " could not be clicked (is it on the screen?).");
                VisionSuiteUi.Press(accept);
                window = null;
                if (!WaitFor(10000, () => (window = JobStatusWindow()) != null)) throw new ToolException("the window did not come back with the cell.");
                var box = window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "QueueWatchCell"));
                object p;
                string shown = null;
                // the window fills its box a moment after it opens
                WaitFor(3000, () => box != null && box.TryGetCurrentPattern(ValuePattern.Pattern, out p) && (shown = (((ValuePattern)p).Current.Value ?? "").Replace("$", "").Trim()).Length > 0);
                if (!string.Equals(shown, address, StringComparison.OrdinalIgnoreCase) && !string.Equals(shown, name, StringComparison.OrdinalIgnoreCase))
                    throw new ToolException("the Watch Cell shows '" + shown + "', not " + address + ".");
                foreach (var kv in JobStatusBoxes)
                {
                    var check = window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, kv.Value));
                    if (check == null || !check.TryGetCurrentPattern(TogglePattern.Pattern, out p)) throw new ToolException("its check box " + kv.Value + " was not found.");
                    var toggle = (TogglePattern)p;
                    if ((toggle.Current.ToggleState == ToggleState.On) != wanted.Contains(kv.Key)) toggle.Toggle();
                }
                var ok = window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "JobStatusConfig_OkButton"));
                if (ok == null) throw new ToolException("its OK button was not found.");
                VisionSuiteUi.Press(ok);
                if (!WaitFor(8000, () => JobStatusWindow() == null)) throw new ToolException("the window did not close on OK.");
                window = null;
            }
            catch (ToolException)
            {
                CancelJobStatus(main);
                throw;
            }
            catch (ElementNotAvailableException)
            {
                CancelJobStatus(main);
                throw new ToolException("the window went away while it was being set.");
            }
            return "Job Pass/Fail cell set to " + address + (string.IsNullOrEmpty(name) ? "" : " (" + name + ")") + " in Job Status Settings";
        }

        /// <summary>Leaves Job Status Settings as it was found: its window cancelled, a pick still going cancelled with the
        /// formula bar's red X.</summary>
        private static void CancelJobStatus(AutomationElement main)
        {
            try
            {
                var open = JobStatusWindow();
                if (open != null) VisionSuiteUi.PressButton(open, "Cancel");
                else VisionSuiteUi.CancelStrayEdit(main);
                WaitFor(3000, () => JobStatusWindow() == null);
            }
            catch (Exception ex) { Log.Write("Could not cancel Job Status Settings: " + ex.Message); }
        }

        private static AutomationElement CustomViewWindow()
        {
            return VisionSuiteUi.Dialogs().FirstOrDefault(d =>
            {
                try { return d.Current.Name == "Custom View Settings" || d.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "CustomViewControl")) != null; }
                catch (ElementNotAvailableException) { return false; }
            });
        }

        private static AutomationElement ById(AutomationElement scope, string id)
        {
            return scope.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
        }

        /// <summary>The views listed in Custom View Settings: each row and the name its first cell shows.</summary>
        private static List<KeyValuePair<string, AutomationElement>> CustomViewRows(AutomationElement window)
        {
            var list = new List<KeyValuePair<string, AutomationElement>>();
            var grid = ById(window, "CustomViewListDataGrid");
            if (grid == null) return list;
            foreach (AutomationElement row in grid.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "DataGridRow")))
            {
                var first = row.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "DataGridCell"));
                list.Add(new KeyValuePair<string, AutomationElement>(first == null ? "" : first.Current.Name, row));
            }
            return list;
        }

        private static void SetToggle(AutomationElement box, bool on)
        {
            object p;
            if (box == null || !box.TryGetCurrentPattern(TogglePattern.Pattern, out p)) throw new ToolException("a check box was not found.");
            var t = (TogglePattern)p;
            if ((t.Current.ToggleState == ToggleState.On) != on) t.Toggle();
        }

        /// <summary>The name of a listed view: its first cell edits on a double-click (a text box in place, committed when
        /// the focus moves on), as a person renames it.</summary>
        private static bool RenameCustomView(AutomationElement window, AutomationElement row, string name)
        {
            var cell = row.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "DataGridCell"));
            if (cell == null) return false;
            object p;
            if (cell.TryGetCurrentPattern(ValuePattern.Pattern, out p) && !((ValuePattern)p).Current.IsReadOnly)
            {
                ((ValuePattern)p).SetValue(name);
            }
            else
            {
                if (cell.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) ((SelectionItemPattern)p).Select();
                VisionSuiteUi.DoubleClickByMessage(window, cell.Current.BoundingRectangle);
                AutomationElement edit = null;
                WaitFor(2000, () => (edit = cell.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit))) != null);
                if (edit == null || !edit.TryGetCurrentPattern(ValuePattern.Pattern, out p)) return false;
                ((ValuePattern)p).SetValue(name);
            }
            // the edit is committed when the focus leaves the row
            try { ById(window, "SizeToContentsButton").SetFocus(); } catch (Exception) { }
            Thread.Sleep(300);
            return WaitFor(1500, () => CustomViewRows(window).Any(kv => kv.Key == name));
        }

        /// <summary>
        /// Sets a Custom View (Sensor > Custom View Settings) to a block of cells, as an engineer does: the view of that
        /// name (or a new one: Add Custom View starts the cell pick at once), Select Cells, a drag over the block with the
        /// formula bar's green check, then Size To Contents, Show Image and Show Graphics, and OK. The window has to show
        /// the block afterwards. The block's first cell is selected first, so the grid shows it; its last cell must be on
        /// the screen too. Whatever goes wrong, the window and the pick are cancelled, so a build can go on. Returns what
        /// was done.
        /// </summary>
        public static string SetCustomView(AutomationElement main, string range, string name, bool showImage, bool showGraphics, bool showByDefault = true)
        {
            range = (range ?? "").Replace("$", "").ToUpperInvariant();
            var parts = range.Split(':');
            if (parts.Length != 2) throw new ToolException("the cell range '" + range + "' is not a block like B18:J25.");
            name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            VisionSuiteUi.ShowGrid(main);
            VisionSuiteUi.SelectCell(VisionSuiteUi.Display(main), parts[0]);
            AutomationElement window = null;
            try
            {
                InvokeMenuItem(main, "Sensor", "Menu_CustomView");
                if (!WaitFor(10000, () => (window = CustomViewWindow()) != null)) throw new ToolException("the window did not open.");
                Thread.Sleep(300);
                var rows = CustomViewRows(window);
                var existing = name == null ? (rows.Count == 1 ? rows[0].Value : null) : rows.Where(kv => string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Value).FirstOrDefault();
                int before = rows.Count;
                object p;
                if (existing != null)
                {
                    if (existing.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) ((SelectionItemPattern)p).Select();
                    Thread.Sleep(300);
                    var select = ById(window, "SelectCellsButton");
                    if (select == null) throw new ToolException("its Select Cells button was not found.");
                    VisionSuiteUi.Press(select);
                }
                else
                {
                    var add = ById(window, "AddCustomViewButton");
                    if (add == null) throw new ToolException("its Add Custom View button was not found.");
                    VisionSuiteUi.Press(add);
                }
                // the pick: a drag over the block and the green check. A drag straight after another window (Job Status)
                // once picked B11:M599 for B11:I17, so a wrong range is picked again (Select Cells), up to three times
                string shown = null;
                for (int attempt = 1; ; attempt++)
                {
                    AutomationElement accept = null;
                    if (!WaitFor(8000, () =>
                    {
                        if (CustomViewWindow() != null) return false;
                        accept = VisionSuiteUi.Locate(main, "AcceptChanges", required: false, nearOnly: true);
                        return accept != null && accept.Current.IsEnabled;
                    })) throw new ToolException("the sheet did not start picking the cells.");
                    Thread.Sleep(400 * attempt);   // let the grid settle before its cells are measured
                    if (!VisionSuiteUi.SelectRange(main, range, picking: true)) throw new ToolException("cells " + range + " could not be dragged over (are both corners on the screen?).");
                    VisionSuiteUi.Press(accept);
                    window = null;
                    if (!WaitFor(10000, () => (window = CustomViewWindow()) != null)) throw new ToolException("the window did not come back with the cells.");
                    Thread.Sleep(300);
                    var label = ById(window, "CellRangeLabel");
                    WaitFor(3000, () => label != null && (shown = (label.Current.Name ?? "").Replace("$", "").Trim().ToUpperInvariant()).Length > 0);
                    if (shown == range) break;
                    if (attempt == 3) throw new ToolException("the view's range shows '" + shown + "', not " + range + " (picked three times).");
                    Log.Write("Custom view pick " + attempt + " gave " + shown + ", not " + range + ": picking again");
                    var again = ById(window, "SelectCellsButton");
                    if (again == null) throw new ToolException("its Select Cells button was not found.");
                    VisionSuiteUi.Press(again);
                }
                var size = ById(window, "SizeToContentsButton");
                if (size == null) throw new ToolException("its Size To Contents button was not found.");
                VisionSuiteUi.Press(size);
                Thread.Sleep(400);
                Func<string, AutomationElement> box = caption => window.FindFirst(TreeScope.Descendants, new AndCondition(
                    new PropertyCondition(AutomationElement.ClassNameProperty, "CheckBox"), new PropertyCondition(AutomationElement.NameProperty, caption)));
                SetToggle(box("Show Image"), showImage);
                SetToggle(box("Show Graphics"), showGraphics);
                // the row's check box ("Displays the custom view on login. Only one custom view can be selected as the
                // default.") is showByDefault in the saved job. It is ticked before the rename: ticked in a row still being
                // edited, it did not reach the saved job
                var listed = CustomViewRows(window);
                var mine = existing ?? (listed.Count > before ? listed.Last().Value : listed.Count == 1 ? listed[0].Value : null);
                Func<AutomationElement> defaultBox = () =>
                {
                    var rowNow = CustomViewRows(window).Where(kv => mine != null && kv.Value.Equals(mine)).Select(kv => kv.Value).FirstOrDefault() ?? mine;
                    return rowNow == null ? null : rowNow.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "CheckBox"));
                };
                var byDefault = defaultBox();
                if (byDefault != null) SetToggle(byDefault, showByDefault);
                string named = null;
                if (name != null && mine != null && listed.All(kv => !string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)))
                {
                    named = RenameCustomView(window, mine, name) ? null : " (its name stayed '" + listed.Last().Key + "': rename it in the window)";
                    // the rename's edit can take the tick back: set it again on the committed row
                    var named2 = CustomViewRows(window).Where(kv => string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Value).FirstOrDefault();
                    if (named2 != null) { mine = named2; byDefault = defaultBox(); if (byDefault != null) SetToggle(byDefault, showByDefault); }
                }
                if (!VisionSuiteUi.PressButton(window, "OK")) throw new ToolException("its OK button was not found.");
                if (!WaitFor(8000, () => CustomViewWindow() == null)) throw new ToolException("the window did not close on OK.");
                window = null;
                return "Custom view " + (name != null ? "'" + name + "' " : "") + "set to " + range + " (Size To Contents" +
                       (showImage ? ", image" : "") + (showGraphics ? ", graphics" : "") + (showByDefault && byDefault != null ? ", shown by default" : "") +
                       ") in Custom View Settings" + (named ?? "");
            }
            catch (ToolException)
            {
                CancelCustomView(main);
                throw;
            }
            catch (ElementNotAvailableException)
            {
                CancelCustomView(main);
                throw new ToolException("the window went away while it was being set.");
            }
        }

        /// <summary>A design's custom_view ({range, name, show_image, show_graphics}) set in Vision Suite.</summary>
        public static string ApplyCustomView(AutomationElement main, JsonObject view)
        {
            return SetCustomView(main, view.Str("range"), view.Str("name"), !view.Has("show_image") || view.Bool("show_image"),
                                 !view.Has("show_graphics") || view.Bool("show_graphics"), !view.Has("show_by_default") || view.Bool("show_by_default"));
        }

        /// <summary>The custom views a saved job holds (its job settings' customViewList, else customView), as
        /// "name B20:I27" each; rows and columns are stored from 0 (column A = 0, row 0 = row 0).</summary>
        public static List<string> SavedCustomViews(JsonObject manifest)
        {
            var list = new List<string>();
            var js = manifest == null ? null : manifest.Obj("JobSettings");
            if (js == null) return list;
            var views = (js.Arr("customViewList") ?? new List<object>()).OfType<JsonObject>().ToList();
            if (views.Count == 0 && js.Obj("customView") != null) views.Add(js.Obj("customView"));
            foreach (var v in views)
            {
                int l = Json.AsInt(v["left"] ?? 0, 0), t = Json.AsInt(v["top"] ?? 0, 0), r = Json.AsInt(v["right"] ?? 0, 0), b = Json.AsInt(v["bottom"] ?? 0, 0);
                if (l < 0 || r < 0 || l > 25 || r > 25) continue;
                list.Add((v.Str("name") ?? "") + " " + (char)('A' + l) + t + ":" + (char)('A' + r) + b + (v.Bool("showByDefault") ? " (shown by default)" : ""));
            }
            return list;
        }

        /// <summary>Leaves Custom View Settings as it was found: its window cancelled, a pick still going cancelled with the
        /// formula bar's red X.</summary>
        private static void CancelCustomView(AutomationElement main)
        {
            try
            {
                var open = CustomViewWindow();
                if (open != null) VisionSuiteUi.PressButton(open, "Cancel");
                else VisionSuiteUi.CancelStrayEdit(main);
                WaitFor(3000, () => CustomViewWindow() == null);
                var back = CustomViewWindow();
                if (back != null) VisionSuiteUi.PressButton(back, "Cancel");
            }
            catch (Exception ex) { Log.Write("Could not cancel Custom View Settings: " + ex.Message); }
        }

        /// <summary>A build that stopped (a refused paste can be half-applied) or failed its checks is never left in Vision Suite:
        /// back to a clean blank job, or a clean copy of the base job. An edit of the open job is left as it is.</summary>
        private static void ResetToClean(AutomationElement main, Plan plan, Action<string> step)
        {
            if (plan.BaseJob == null && !plan.StartBlank) return;
            try
            {
                var d = VisionSuiteUi.Dialogs().FirstOrDefault();
                if (d != null) PressSafest(d);
                if (plan.StartBlank) NewJob(main, true, step); else OpenJob(main, plan.BaseJob, true, step);
                step("Vision Suite was reset to a clean " + (plan.StartBlank ? "blank job" : "copy of " + Path.GetFileName(plan.BaseJob)) + ".");
            }
            catch (Exception) { }
        }

        /// <summary>Save Job As for the build's own save. A save that does not finish leaves the build open in Vision Suite,
        /// complete but unsaved (nothing is reset), and the message says how to save it.</summary>
        private static void SaveBuild(AutomationElement main, string target, bool overwrite, Action<string> step)
        {
            try { SaveJobAs(main, target, overwrite, step); }
            catch (ToolException ex)
            {
                if (ex.Message.IndexOf("Timed out waiting for Vision Suite to save", StringComparison.OrdinalIgnoreCase) < 0) throw;
                throw new ToolException(ex.Message + " The build is still open in Vision Suite, complete but not saved (nothing was reset). Save it with " +
                                        "import_to_vision_suite start_from='open', save_as='" + target + "', overwrite=true and no cells (a save only), " +
                                        "or with File > Save Job As in Vision Suite.");
            }
        }

        /// <summary>
        /// After the build's save: the cells of the design the saved file lacks are pasted again into the open job (runs of
        /// neighbours in a row, Edge AI tools on their own with their wait) and the job is saved once more. Null when the file
        /// has every cell (now), else what it still lacks.
        /// </summary>
        private static string RepairMissing(AutomationElement main, Plan plan, string target, Action<string> step)
        {
            List<Cell> missing;
            try { missing = plan.Missing(target); }
            catch (Exception ex) { Log.Write("Could not look for missing cells in " + target + ": " + ex.Message); return null; }
            if (missing == null || missing.Count == 0) return null;
            step("The saved job lacks " + missing.Count + " cell(s) of the design (" + Addresses(missing) + "): Vision Suite lost them while it pasted. Pasting them again");
            var held = new HashSet<string>(missing.Where(HoldOut).Select(c => c.Address), StringComparer.OrdinalIgnoreCase);
            foreach (var part in RepairParts(missing))
            {
                PasteCells(main, plan, new List<KeyValuePair<string, JsonObject>> { part }, "to put back cells the saved job lacked");
                if (held.Contains(part.Key)) Thread.Sleep(SingleWaitMs);
            }
            Thread.Sleep(1500);
            SaveBuild(main, target, true, step);
            try { missing = plan.Missing(target); }
            catch (Exception ex) { Log.Write("Could not look for missing cells in " + target + ": " + ex.Message); return null; }
            if (missing == null || missing.Count == 0) { step("Pasted them again and saved: the saved job has every cell of the design now"); return null; }
            return "the saved job lacks " + missing.Count + " cell(s) of the design (" + Addresses(missing) + "), also after pasting them again and saving once more.";
        }

        /// <summary>"B372, C372, D372 ...": the first addresses of a list of cells, in row order.</summary>
        private static string Addresses(List<Cell> cells)
        {
            return string.Join(", ", cells.OrderBy(c => c.Row).ThenBy(c => c.Col).Take(12).Select(c => c.Address).ToArray()) + (cells.Count > 12 ? " ..." : "");
        }

        /// <summary>
        /// The pastes that put cells back into a job: each run of neighbouring cells in a row is one paste whose range is
        /// exactly that run (a wider range would clear the cells between), in row order; then each Edge AI tool cell on its
        /// own (see <see cref="HoldOut"/>).
        /// </summary>
        public static List<KeyValuePair<string, JsonObject>> RepairParts(IEnumerable<Cell> cells)
        {
            var list = cells.ToList();
            var parts = new List<KeyValuePair<string, JsonObject>>();
            var run = new List<Cell>();
            Action flush = () =>
            {
                if (run.Count == 0) return;
                parts.Add(new KeyValuePair<string, JsonObject>(run[0].Address, VisionSuiteBridge.BuildCopyBuffer(run.ToList(), null)));
                run.Clear();
            };
            foreach (var c in list.Where(x => !HoldOut(x)).OrderBy(x => x.Row).ThenBy(x => x.Col))
            {
                var last = run.Count > 0 ? run[run.Count - 1] : null;
                if (last != null && (c.Row != last.Row || c.Col != last.Col + 1)) flush();
                run.Add(c);
            }
            flush();
            parts.AddRange(SinglesOf(list));
            return parts;
        }

        /// <summary>
        /// A Record/Playback press while the build's job is still blank (only A0): it runs in a fraction of a millisecond,
        /// so the status bar's Total hardly changes (0.2 ms before and after), and a frame that shows the same picture as the
        /// one before (one file loaded twice, two frames "0008") changes nothing on the display either. Such a press failed
        /// builds with "the job did not finish on the new frame in time" (2026-10-20). The button was enabled and pressed and
        /// the blank job has nothing to finish, so a press with no change to see counts as done.
        /// </summary>
        private static Func<string, bool> BlankJobPress(AutomationElement main, Action<string> step)
        {
            return which =>
            {
                if (PressAndWait(main, which, 8000)) return true;
                step("Pressed " + which + " in the Record/Playback filmstrip: nothing changed on the display (the same picture, or the blank job ran too fast to see); counted as done");
                return true;
            };
        }

        /// <summary>The check copy next to a job: Claude-Runs/&lt;Job&gt;__check.jobx.</summary>
        public static string CheckCopyPath(string jobFile)
        {
            return Path.Combine(Path.GetDirectoryName(jobFile), "Claude-Runs", Path.GetFileNameWithoutExtension(jobFile) + "__check.jobx");
        }

        /// <summary>
        /// After a save whose build failed its checks: the job file gets back the exact bytes Vision Suite had written and
        /// signed before (a file that did not exist before is not left behind), and the failed build is kept as the check
        /// copy to look at. Nothing is written that Vision Suite did not save.
        /// </summary>
        private static bool PutBack(string path, byte[] previous, DateTime previousStamp, string checkPath, out string note)
        {
            try
            {
                if (checkPath == null) checkPath = CheckCopyPath(path);
                Directory.CreateDirectory(Path.GetDirectoryName(checkPath));
                if (File.Exists(checkPath)) File.Delete(checkPath);
                File.Move(path, checkPath);
                if (previous == null) { note = "The failed build is kept as " + Path.GetFileName(checkPath) + "; " + Path.GetFileName(path) + " was not created."; return true; }
                File.WriteAllBytes(path, previous);
                File.SetLastWriteTimeUtc(path, previousStamp);
                note = "Put " + Path.GetFileName(path) + " back as it was; the failed build is kept as " + Path.GetFileName(checkPath) + ".";
                return true;
            }
            catch (Exception ex)
            {
                Log.Write("Could not put " + path + " back: " + ex.Message);
                note = "Could not put " + Path.GetFileName(path) + " back as it was (" + ex.Message + "): look at it before using it.";
                return false;
            }
        }

        private static bool IsRefusedPaste(string message)
        {
            return message.IndexOf("WebException: NotFound", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   message.IndexOf("Unable to complete the requested action", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   message.IndexOf("did not appear in Vision Suite", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Finds the cell Vision Suite refuses to paste ("WebException: NotFound" names none): pastes half of the cells
        /// into a new blank job, then half of the refused half, down to one cell - about nine tries for 400 cells,
        /// a few seconds each. Nothing is saved. Returns null when neither half is refused on its own.
        /// </summary>
        public static Cell FindRefusedCell(AutomationElement main, Plan plan, List<Cell> cells, Action<string> step)
        {
            int tries = 0;
            var sw = Stopwatch.StartNew();
            Func<List<Cell>, bool> refused = part =>
            {
                // a part is judged by a cell that shows something: a formatted empty cell (a band) never does, and
                // judging by it blamed such a cell for every refusal (N12 in a speed panel); nor does an image cell
                var probe = LandProbe(part);
                if (probe == null) return false;
                tries++;
                // a formula edit left open keeps the toolbar disabled: every try would look refused
                VisionSuiteUi.CancelStrayEdit(main);
                NewJob(main, true, s => { });
                int c0 = part.Min(c => c.Col), r0 = part.Min(c => c.Row);
                var display = VisionSuiteUi.Display(main);
                VisionSuiteBridge.PutOnClipboard(plan.EditorDir, VisionSuiteBridge.BuildCopyBuffer(part, null), "In-Sight cells (test)");
                Select(main, display, CellAddr.Format(c0, r0));
                var before = Handles();
                VisionSuiteUi.PasteAtSelection(main);
                try { FailOnNewDialog(before, 1500, "pasting a test part"); }
                catch (ToolException tx) { return IsRefusedPaste(tx.Message); }
                // no message: refused when nothing landed
                Select(main, display, probe.Address);
                return Landed(main, display, probe.Address, LandWaitMs(part)) == null;
            };
            // neighbours stay together: a part is a run of cells in row order
            var current = cells.OrderBy(c => c.Row).ThenBy(c => c.Col).ToList();
            // first one plain text cell on its own: when Vision Suite refuses even that, it takes no pastes at all right
            // now and no cell of the design is to blame, so the search would only loop through blank jobs for minutes
            var text = current.FirstOrDefault(c => c.IsText && c.Expression.Substring(1).Trim().Length > 0);
            if (text != null && refused(new List<Cell> { text }))
                throw new ToolException("Vision Suite takes no pastes right now: even the text cell " + text.Address + " on its own did not appear, so no cell of the design is to blame. " +
                                        "Look at Vision Suite for an open dialog or a cell left in edit mode.");
            step("Vision Suite takes a plain text cell, so a cell of the design is refused: finding it");
            while (current.Count > 1)
            {
                var a = current.Take(current.Count / 2).ToList();
                var b = current.Skip(current.Count / 2).ToList();
                if (refused(a)) current = a;
                else if (refused(b)) current = b;
                else { step("Neither half is refused on its own (" + tries + " tries, " + sw.Elapsed.TotalSeconds.ToString("0") + " s)"); return null; }
                step("The refused cell is among " + current.Count + " cell(s) from " + current[0].Address + " (" + tries + " tries)");
            }
            bool alone = current.Count == 1 && refused(current);
            step(alone ? "Vision Suite refuses " + current[0].Address + " on its own (" + tries + " tries, " + sw.Elapsed.TotalSeconds.ToString("0") + " s)"
                       : "The last cell pastes on its own; the refusal comes from cells together");
            return alone ? current[0] : null;
        }

        /// <summary>How long a paste may take to show in the sheet: 15 s; 45 s with an Edge AI tool (Vision Suite creates its
        /// model and workspace while it pastes, the first time after a start most); and 10 s more for every 100 KB of cells
        /// above the first 100 KB (a 404 KB block did not show within 15 s, 2026-10-20), at most 3 minutes. A paste that
        /// shows sooner is not waited for.</summary>
        internal static int LandWaitMs(IEnumerable<Cell> cells)
        {
            var list = cells == null ? new List<Cell>() : cells.ToList();
            long wait = list.Any(c => c.Expression.IndexOf("EdgeAI", StringComparison.OrdinalIgnoreCase) >= 0) ? 45000 : 15000;
            wait += Math.Max(0, StoredBytes(list) - 100000) / 10;   // 10 s per 100 KB
            return (int)Math.Min(180000, wait);
        }

        /// <summary>
        /// Waits up to <paramref name="waitMs"/> until a cell shows something; returns what it shows, or null. The cell is
        /// looked up once (seconds for a cell far down) and read again while the paste lands; a lookup that went stale (the
        /// grid rebuilt its cells, e.g. right after New Job) is made again from a fresh display.
        /// </summary>
        private static string Landed(AutomationElement main, AutomationElement display, string address, int waitMs)
        {
            AutomationElement cell = null;
            string shown = null;
            bool ok = WaitFor(waitMs, () =>
            {
                try
                {
                    if (cell == null) cell = VisionSuiteUi.Cell(display, address);
                    shown = Shows(cell);
                    return shown != null;
                }
                catch (ElementNotAvailableException)
                {
                    cell = null;
                    VisionSuiteUi.ForgetElements();
                    display = VisionSuiteUi.Display(main);
                    return false;
                }
            });
            return ok ? shown : null;
        }

        /// <summary>What a grid cell shows, or null while it is empty: its help text ('B2 (Float): 12.5'), or the value the
        /// grid draws in it ("Image" for an image cell, whose help text can read like an empty cell's).</summary>
        private static string Shows(AutomationElement cell)
        {
            var help = cell.Current.HelpText ?? "";
            if (!help.EndsWith("(Empty)")) return help;
            object p;
            var value = cell.TryGetCurrentPattern(ValuePattern.Pattern, out p) ? (((ValuePattern)p).Current.Value ?? "").Trim() : "";
            return value.Length > 0 && value != "(Empty)" ? value : null;
        }

        /// <summary>Pastes the Edge AI tool cells one by one after the block (see <see cref="HoldOut"/>), each followed by
        /// <see cref="SingleWaitMs"/> while Vision Suite creates the tool.</summary>
        private static void PasteSingles(AutomationElement main, Plan plan, Action<string> step)
        {
            foreach (var x in plan.Singles)
            {
                PasteCells(main, plan, new List<KeyValuePair<string, JsonObject>> { x }, "(an Edge AI tool, pasted on its own after the block)");
                Thread.Sleep(SingleWaitMs);
                step("Pasted the Edge AI tool " + x.Key + " on its own, then waited " + (SingleWaitMs / 1000) + " s while Vision Suite created it");
            }
        }

        /// <summary>Pastes single cells (each its own one-cell CopyBufferObject at its own address).</summary>
        private static void PasteCells(AutomationElement main, Plan plan, List<KeyValuePair<string, JsonObject>> cells, string when)
        {
            var display = VisionSuiteUi.Display(main);
            foreach (var x in cells)
            {
                VisionSuiteBridge.PutOnClipboard(plan.EditorDir, x.Value, "In-Sight cell " + x.Key);
                Select(main, display, x.Key);
                var before = Handles();
                VisionSuiteUi.PasteAtSelection(main);
                FailOnNewDialog(before, 1200, "after pasting " + x.Key + " " + when);
            }
        }

        /// <summary>
        /// Pastes the block (its parts and the single cells outside it) and waits until it shows in the sheet. A paste that
        /// does not show and draws no message from Vision Suite is pasted once more on the same job before it counts as
        /// refused: right after New Job replaced an open job, a small paste did not show twice and pasted fine on the next
        /// call (2026-10-20), and the refused-cell search then cost 30-60 s and blamed "cells together".
        /// </summary>
        private static void PasteAll(AutomationElement main, Plan plan, Action<string> step)
        {
            for (int attempt = 1; ; attempt++)
            {
                int waitMs = LandWaitMs(plan.BlockCells == null ? null : plan.BlockCells.Where(c => !HoldOut(c)));
                if (PasteAllOnce(main, plan, step, attempt, waitMs)) return;
                if (attempt >= 2)
                    throw new ToolException("The paste did not appear in Vision Suite (cell " + plan.FirstCell + " is still empty, also after pasting it a second time), and Vision Suite named no refused cell.");
                step("The paste did not show in the sheet within " + (waitMs / 1000) + " s (cell " + plan.FirstCell + " is still empty) and Vision Suite named nothing: " +
                     "pasting it again on the same job before looking for a refused cell");
                VisionSuiteUi.CancelStrayEdit(main);
                VisionSuiteUi.ForgetElements();
            }
        }

        /// <summary>One paste of the block; false when it did not show in the sheet within <paramref name="waitMs"/>.</summary>
        private static bool PasteAllOnce(AutomationElement main, Plan plan, Action<string> step, int attempt, int waitMs)
        {
            var display = VisionSuiteUi.Display(main);
            int cellsPasted = 0;
            var pasteWatch = Stopwatch.StartNew();
            string anchor = null;
            foreach (var chunk in plan.Chunks.Concat(plan.Extras))
            {
                var range = Json.AsString(chunk.Value["range"]);
                var n = ((List<object>)chunk.Value["cells"]).Count;
                VisionSuiteBridge.PutOnClipboard(plan.EditorDir, chunk.Value, "In-Sight cells " + range);
                // Select the anchor first (Paste is disabled while no cell is selected), then wait until Vision Suite
                // is no longer busy from opening the job or applying the previous part, then paste.
                try { Select(main, display, chunk.Key); }
                catch (ToolException sx) { throw new ToolException(sx.Message + (cellsPasted > 0 ? " " + cellsPasted + " cells were pasted before it." : " Nothing was pasted.")); }
                anchor = chunk.Key;
                var before = Handles();
                VisionSuiteUi.PasteAtSelection(main);
                var how = "Paste button";
                FailOnNewDialog(before, 1200, "after pasting " + range);
                cellsPasted += n;
                if (plan.Chunks.Count + plan.Extras.Count <= 4 || n < 3) step("Pasted " + range + " (" + n + " cells, via " + how + ")");
            }
            step("Pasted " + cellsPasted + " cells in " + (plan.Chunks.Count + plan.Extras.Count) + " paste(s), " + (pasteWatch.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s" +
                 (attempt > 1 ? " (second time)" : ""));
            if (plan.FirstCell == null) return true;
            // the anchor of the last paste stays selected (and in view): selecting it again through the address box
            // moves nothing, so the box keeps the focus and the selection looked failed
            if (anchor == null || !string.Equals(CellAddr.Normalize(anchor), CellAddr.Normalize(plan.FirstCell), StringComparison.OrdinalIgnoreCase))
            {
                try { Select(main, display, plan.FirstCell); }
                catch (ToolException sx) { throw new ToolException("Pasted " + cellsPasted + " cells, but could not select " + plan.FirstCell + " to see the paste land: " + sx.Message); }
            }
            var shown = Landed(main, display, plan.FirstCell, waitMs);
            if (shown == null) return false;
            step("Paste landed" + (attempt > 1 ? " the second time" : "") + ": " + Cell.Clip(shown, 90));
            return true;
        }

        // ------------------------------------------------------------------ steps

        public static void OpenJob(AutomationElement main, string path, bool mayClearCurrent, Action<string> step)
        {
            var before = Handles();
            VisionSuiteUi.Invoke(main, "Toolbar_InSightRuntime_OpenJob");
            var dlg = WaitFileDialog(before, 15000);
            if (dlg == null) throw new ToolException("Vision Suite did not show the Open Job dialog.");
            int dlgHandle = HandleOf(dlg);
            try
            {
                var box = SetFileName(dlg, path);
                step("Open Job dialog: " + path + " (" + ConfirmFileDialog(dlg, box, "Open") + ")");
            }
            catch (Exception) { CloseDialog(dlg); throw; }   // never left open when the step stops

            var title = Path.GetFileNameWithoutExtension(path);
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 90000)
            {
                Thread.Sleep(300);
                // the dialog closes once it has taken the file (a file in a OneDrive folder may download first): still
                // there after a minute, it did not take it, and it is cancelled rather than left on screen
                if (sw.ElapsedMilliseconds > 60000 && dlgHandle != 0 && Handles().Contains(dlgHandle))
                {
                    bool closed = CloseDialog(dlg);
                    throw new ToolException("The Open Job dialog did not open " + Path.GetFileName(path) + " within a minute; " +
                                            (closed ? "it was cancelled, nothing changed." : "it is still open in Vision Suite (press Cancel in it)."));
                }
                try
                {
                var d = PendingMessage("Open", dlgHandle);
                if (d != null)
                {
                    if (IsProgress(d)) continue; // "Loading Job" progress window
                    var text = VisionSuiteUi.DialogText(d);
                    if (text.IndexOf("clear all data", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (!mayClearCurrent)
                        {
                            VisionSuiteUi.PressButton(d, "No");
                            throw new ToolException("Vision Suite asked to clear the job that is open; answered No because it was not backed up. Nothing changed.");
                        }
                        VisionSuiteUi.PressButton(d, "Yes");
                        step("Vision Suite: \"" + text + "\" → Yes");
                        continue;
                    }
                    PressSafest(d);
                    throw new ToolException("Vision Suite: " + (d.Current.Name + ": " + text).Trim());
                }
                var cur = CurrentJobTitle(main);
                if (cur != null && cur.StartsWith(title + "@", StringComparison.OrdinalIgnoreCase)) { VisionSuiteUi.ForgetElements(); _openJobFile = Path.GetFullPath(path); return; }
                }
                catch (ElementNotAvailableException) { } // a window closed while we looked at it
            }
            if (dlgHandle != 0 && Handles().Contains(dlgHandle)) CloseDialog(dlg);
            throw new ToolException("Timed out waiting for Vision Suite to open " + Path.GetFileName(path) + ".");
        }

        /// <summary>
        /// Loads an image file as the current image (Vision Suite's Open Image), so the job runs on exactly that
        /// file. Selecting a Record/Playback frame does not reliably change the image of a freshly created job.
        /// </summary>
        public static string OpenImage(AutomationElement main, string imagePath)
        {
            if (!File.Exists(imagePath)) throw new ToolException("Image not found: " + imagePath);
            long before = ImageFingerprint();
            var handles = Handles();
            VisionSuiteUi.BringToFront(main);
            // File > Open Image (the toolbar button of the same name can stay disabled on a new job)
            InvokeMenuItemByName(main, "File", "Open Image");
            var dlg = WaitFileDialog(handles, 15000);
            if (dlg == null) throw new ToolException("Vision Suite did not show the Open Image dialog.");
            int dlgHandle = HandleOf(dlg);
            try
            {
                var box = SetFileName(dlg, imagePath);
                Log.Write("Open Image dialog: " + imagePath + " (" + ConfirmFileDialog(dlg, box, "Open") + ")");
            }
            catch (Exception) { CloseDialog(dlg); throw; }   // never left open when the step stops
            // the dialog closes once it has taken the file (a file in a OneDrive folder may download first); one still
            // open is cancelled rather than left on screen
            if (dlgHandle != 0 && !WaitFor(30000, () => !Handles().Contains(dlgHandle)))
            {
                bool closed = CloseDialog(dlg);
                throw new ToolException("The Open Image dialog did not open " + Path.GetFileName(imagePath) + " within 30 s; " +
                                        (closed ? "it was cancelled, nothing changed." : "it is still open in Vision Suite (press Cancel in it)."));
            }
            FailOnNewDialog(handles, 1500, "after opening the image");
            var sw = Stopwatch.StartNew();
            bool changed = WaitForNewImage(before, 20000);
            return "Loaded image " + Path.GetFileName(imagePath) + (changed ? "" : " (display looked the same - it may already have been showing this image)") + " in " + sw.ElapsedMilliseconds + " ms";
        }

        /// <summary>File > New Job: a blank scratch job for experiments, so a customer's built job is never used as a test bed.</summary>
        public static void NewJob(AutomationElement main, bool mayClearCurrent, Action<string> step)
        {
            var before = Handles();
            VisionSuiteUi.Invoke(main, "Toolbar_InSightRuntime_NewJob");
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 60000)
            {
                Thread.Sleep(300);
                try
                {
                    var d = VisionSuiteUi.Dialogs().FirstOrDefault(x => !before.Contains(x.Current.NativeWindowHandle));
                    if (d != null)
                    {
                        if (IsProgress(d)) continue;
                        var text = VisionSuiteUi.DialogText(d);
                        if (text.IndexOf("clear all data", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (!mayClearCurrent) { VisionSuiteUi.PressButton(d, "No"); throw new ToolException("Vision Suite asked to clear the open job; answered No. Nothing changed."); }
                            VisionSuiteUi.PressButton(d, "Yes");
                            step("Vision Suite: \"" + text + "\" -> Yes");
                            continue;
                        }
                        PressSafest(d);
                        throw new ToolException("Vision Suite: " + text);
                    }
                    var cur = CurrentJobTitle(main) ?? "";
                    if (cur.StartsWith("[Unsaved Job]", StringComparison.OrdinalIgnoreCase)) { VisionSuiteUi.ForgetElements(); _openJobFile = null; return; }
                }
                catch (ElementNotAvailableException) { }
            }
            throw new ToolException("Timed out waiting for a new blank job.");
        }

        public static void SaveJobAs(AutomationElement main, string path, bool overwrite, Action<string> step)
        {
            if (File.Exists(path) && !overwrite) throw new ToolException("Refusing to overwrite existing file " + path + ".");
            // Save As onto the open job's own file: Vision Suite leaves the file as it is (no dialog, the date never
            // changes) and the wait below would time out. Save to a copy first, so the open job is that copy, then to
            // the file.
            var openTitle = CurrentJobTitle(main) ?? "";
            var openName = openTitle.Split('@')[0].Trim().TrimEnd('*').Trim();
            if (File.Exists(path) && string.Equals(openName, Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase))
            {
                // On the emulator the toolbar's Save Job (Ctrl+S) rewrites the file the job was opened from, in place and
                // without a dialog: one save. Only when the connector opened or saved the open job from this very file (a
                // job of the same name can come from another folder), and never on a real camera (its Save Job saves to
                // the camera).
                if (string.Equals(_openJobFile, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase) && OnEmulator(openTitle))
                {
                    if (SaveInPlace(main, path, step)) return;
                    step("Save Job did not rewrite " + Path.GetFileName(path) + ": saving through the check copy instead");
                }
                var hop = CheckCopyPath(path);
                Directory.CreateDirectory(Path.GetDirectoryName(hop));
                try { if (File.Exists(hop)) File.Delete(hop); } catch (Exception) { }
                step("Saving through " + Path.GetFileName(hop) + " (Vision Suite does not save over the open job's own file)");
                SaveJobAsOnce(main, hop, true, step);
                // the save runs the job again: let it settle before the next Save Job As, and try once more if Vision
                // Suite was still busy
                Thread.Sleep(2000);
                try { SaveJobAsOnce(main, path, true, step); }
                catch (ToolException ex)
                {
                    if (ex.Message.IndexOf("Timed out", StringComparison.OrdinalIgnoreCase) < 0) throw;
                    step("Second save timed out; trying once more");
                    Thread.Sleep(2000);
                    SaveJobAsOnce(main, path, true, step);
                }
                try { File.Delete(hop); } catch (Exception) { }
                return;
            }
            SaveJobAsOnce(main, path, overwrite, step);
        }

        /// <summary>The .jobx the job open in Vision Suite was last opened from or saved to by the connector; null when not
        /// known (a new job, a job the user opened, a restarted connector). Save Job in place is used only for this file.</summary>
        private static string _openJobFile;

        /// <summary>True when Vision Suite is connected to the emulator on this PC: the document title is "Job@&lt;this PC's
        /// name&gt;" (a camera shows its own name, e.g. IS2802M-...).</summary>
        public static bool OnEmulator(string title)
        {
            var device = (title ?? "").Contains("@") ? title.Substring(title.IndexOf('@') + 1).Trim() : "";
            if (device.Length == 0) return false;
            if (string.Equals(device, Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return true;
            try { return string.Equals(device, System.Net.Dns.GetHostName(), StringComparison.OrdinalIgnoreCase); } catch (Exception) { return false; }
        }

        /// <summary>
        /// The toolbar's Save Job on the job open in Vision Suite, which the emulator writes over the file it was opened
        /// from. True once that file is rewritten, stable and readable. False when a dialog opens instead (it is closed)
        /// or the file is not rewritten within 10 s (for example when Vision Suite has nothing to save): the caller then
        /// saves with Save Job As.
        /// </summary>
        private static bool SaveInPlace(AutomationElement main, string path, Action<string> step)
        {
            var oldStamp = File.GetLastWriteTimeUtc(path);
            var before = Handles();
            try { VisionSuiteUi.Invoke(main, "Toolbar_InSightRuntime_SaveJob"); }
            catch (ToolException ex) { step("Save Job could not be pressed: " + ex.Message); return false; }
            catch (ElementNotAvailableException) { return false; }
            step("Save Job (in place): " + Path.GetFileName(path));
            var sw = Stopwatch.StartNew();
            long lastSize = -1;
            int stable = 0;
            bool writing = false;
            while (sw.ElapsedMilliseconds < (writing ? 90000 : 10000))
            {
                Thread.Sleep(250);
                AutomationElement d = null;
                foreach (var x in VisionSuiteUi.Dialogs())
                {
                    try { if (!before.Contains(x.Current.NativeWindowHandle) && !IsProgress(x)) { d = x; break; } }
                    catch (ElementNotAvailableException) { }
                }
                if (d != null)
                {
                    string name = "";
                    try { name = d.Current.Name; } catch (ElementNotAvailableException) { }
                    step("Save Job opened '" + name + "' instead of saving in place: closed it");
                    CloseDialog(d);
                    return false;
                }
                long size;
                try
                {
                    if (File.GetLastWriteTimeUtc(path) == oldStamp) continue;
                    size = new FileInfo(path).Length;
                }
                catch (IOException) { continue; }
                writing = true;
                stable = size > 0 && size == lastSize ? stable + 1 : 0;
                lastSize = size;
                if (stable < 3) continue;
                try { JobArchive.Load(path); } catch (Exception) { stable = 0; continue; }
                _openJobFile = Path.GetFullPath(path);
                return true;
            }
            return false;
        }

        /// <summary>Presses Yes on Windows' "... already exists. Do you want to replace it?" if it is showing: a window with a
        /// Yes button and that text, at the top of a Vision Suite dialog or one level inside it. Children only: a search
        /// through the whole file dialog (folder tree, file list) is slow.</summary>
        private static bool AnswerReplacePrompt()
        {
            foreach (var d in VisionSuiteUi.Dialogs())
            {
                try
                {
                    var windows = new List<AutomationElement> { d };
                    windows.AddRange(d.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window)).Cast<AutomationElement>());
                    foreach (var w in windows)
                    {
                        var yes = w.FindFirst(TreeScope.Children, new AndCondition(
                            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), new PropertyCondition(AutomationElement.NameProperty, "Yes")));
                        if (yes == null) continue;
                        var text = string.Join(" ", w.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))
                                                     .Cast<AutomationElement>().Select(t => t.Current.Name).ToArray());
                        if (text.IndexOf("already exists", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        return VisionSuiteUi.PressButton(w, "Yes");
                    }
                }
                catch (ElementNotAvailableException) { }
            }
            return false;
        }

        /// <summary>
        /// How long a save is waited for before the connector stops waiting: 90 s plus 30 times the job's last run time (the
        /// status bar's "Total: 1234.5 ms"; every save runs the job again, and a heavy job on the emulator - large Filter
        /// images, dozens of PatMax and blob tools - runs for seconds), at most 5 minutes. A heavy build's save timed out at
        /// a fixed 90 s although the job was fine, and a save by hand then took 13.5 s (2026-10-20). While Vision Suite still
        /// shows that it is saving, the wait goes on (<see cref="MaxSaveWaitMs"/>).
        /// </summary>
        internal static int SaveWaitMs(string total)
        {
            double ms = 0;
            var m = System.Text.RegularExpressions.Regex.Match(total ?? "", @"([0-9][0-9.,]*)\s*ms");
            if (m.Success)
            {
                var n = m.Groups[1].Value;
                // "1,234.5" (a thousands separator) or "1234,5" (a decimal comma)
                n = n.Contains(".") ? n.Replace(",", "") : n.Replace(',', '.');
                double.TryParse(n, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ms);
            }
            return (int)Math.Min(300000, 90000 + 30 * ms);
        }

        /// <summary>The longest wait for a save that Vision Suite still shows as going on (its Saving Job window, the file
        /// still growing).</summary>
        private const int MaxSaveWaitMs = 600000;

        private static void SaveJobAsOnce(AutomationElement main, string path, bool overwrite, Action<string> step)
        {
            int waitMs = SaveWaitMs(VisionSuiteUi.StatusTotal(main));
            var before = Handles();
            InvokeMenuItem(main, "File", "Menu_InSightRuntime_SaveJobAs");
            // the Save As window itself, not whatever other window appears first (that one was waited on for 60 s and
            // closed, and the real Save As was left open)
            var dlg = VisionSuiteUi.WaitForDialog(15000, d => !before.Contains(d.Current.NativeWindowHandle) && d.Current.ClassName == "#32770" &&
                                                              (d.Current.Name ?? "").IndexOf("Save", StringComparison.OrdinalIgnoreCase) >= 0)
                      // its title can still be empty while it builds its controls: then the new file dialog window
                      ?? VisionSuiteUi.WaitForDialog(2000, d => !before.Contains(d.Current.NativeWindowHandle) && d.Current.ClassName == "#32770");
            if (dlg == null)
            {
                // a job on a camera opens the camera's own Save Job window, with no file box: left open it stopped what came next
                var own = VisionSuiteUi.Dialogs().FirstOrDefault(d => { try { return !before.Contains(d.Current.NativeWindowHandle) && (d.Current.Name ?? "").IndexOf("Save", StringComparison.OrdinalIgnoreCase) >= 0; } catch (ElementNotAvailableException) { return false; } });
                if (own == null) throw new ToolException("Vision Suite did not show the Save Job As dialog.");
                var name = own.Current.Name;
                bool closed = CloseDialog(own);
                throw new ToolException("Vision Suite opened its own '" + name + "' window instead of the Save Job As file dialog, as it does for a job on a camera: the connector saves jobs to files from the emulator only. " +
                                        (closed ? "The window was cancelled and nothing was saved." : "It is still open: press Cancel in it."));
            }
            var oldStamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            SetFileName(dlg, path);
            if (!VisionSuiteUi.PressButton(dlg, "Save")) throw new ToolException("Save button not found in the Save Job As dialog.");

            var title = Path.GetFileNameWithoutExtension(path);
            var sw = Stopwatch.StartNew();
            long lastSize = -1; int stable = 0, tick = 0;
            // the time since Vision Suite last showed that it is still saving (its Saving Job window, the file growing): past
            // the wait for this job the save is waited for only while such a sign is at most 20 s old
            var busy = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < waitMs || (busy.ElapsedMilliseconds < 20000 && sw.ElapsedMilliseconds < MaxSaveWaitMs))
            {
                Thread.Sleep(300);
                // the "already exists, replace?" question is a window inside the (then disabled) file dialog, which the
                // look below can miss: answer it directly every couple of seconds
                if (overwrite && (++tick % 8) == 0 && AnswerReplacePrompt()) { step("Vision Suite: replace the existing file? -> Yes"); continue; }
                AutomationElement d;
                try { d = PendingMessage("Save"); }
                catch (ElementNotAvailableException) { continue; }
                if (d != null)
                {
                    try
                    {
                    if (d.Current.ClassName == "#32770" && VisionSuiteUi.FindButton(d, "Save") != null && VisionSuiteUi.FindButton(d, "Cancel") != null)
                    {
                        // Windows asks "... already exists. Do you want to replace it?" inside the open file dialog
                        if (VisionSuiteUi.FindButton(d, "Yes") != null && VisionSuiteUi.DialogText(d).IndexOf("already exists", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            VisionSuiteUi.PressButton(d, overwrite ? "Yes" : "No");
                            if (!overwrite) { VisionSuiteUi.PressButton(d, "Cancel"); throw new ToolException("The file already exists; not overwritten."); }
                        }
                        continue; // file dialog still closing
                    }
                    if (IsProgress(d)) { busy.Restart(); continue; } // "Saving Job" progress window: still saving
                    var text = VisionSuiteUi.DialogText(d);
                    if (text.IndexOf("already exists", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("replace", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        VisionSuiteUi.PressButton(d, overwrite ? "Yes" : "No");
                        if (!overwrite) throw new ToolException("The file already exists; not overwritten.");
                        continue;
                    }
                    PressSafest(d);
                    throw new ToolException("Vision Suite: " + (d.Current.Name + ": " + text).Trim());
                    }
                    catch (ElementNotAvailableException) { continue; } // the window closed while we looked at it
                }
                if (!File.Exists(path) || File.GetLastWriteTimeUtc(path) == oldStamp) continue;
                long size;
                try { size = new FileInfo(path).Length; } catch (IOException) { continue; }
                if (size != lastSize) busy.Restart();   // the file is still being written
                stable = size > 0 && size == lastSize ? stable + 1 : 0;
                lastSize = size;
                if (stable < 3) continue;
                try { JobArchive.Load(path); } catch (Exception) { stable = 0; continue; }
                var cur = CurrentJobTitle(main);
                if (cur == null || cur.StartsWith(title + "@", StringComparison.OrdinalIgnoreCase) || sw.ElapsedMilliseconds > 20000) { _openJobFile = Path.GetFullPath(path); return; }
            }
            // the Save As window still open means Vision Suite never took its Save: close it, so the job can be saved again
            bool dialogLeft = false;
            try { dialogLeft = Handles().Contains(dlg.Current.NativeWindowHandle) && CloseDialog(dlg); }
            catch (ElementNotAvailableException) { }
            throw new ToolException("Timed out waiting for Vision Suite to save " + Path.GetFileName(path) + " (" + (sw.ElapsedMilliseconds / 1000) + " s" +
                                    (File.Exists(path) && File.GetLastWriteTimeUtc(path) != oldStamp ? ", the file was written but did not settle" : ", the file was not written") + ")." +
                                    (dialogLeft ? " Its Save Job As dialog was still open and was closed again." : ""));
        }

        // ------------------------------------------------------------------ backups that are worth keeping

        // the temporary copies older versions of BackupIfChanged saved the open job as ("Cap_check_20261015-125447"): Save
        // As renamed the tab after them, and a later backup no longer found the job's own file
        private static readonly System.Text.RegularExpressions.Regex CheckSuffixRx =
            new System.Text.RegularExpressions.Regex(@"_check_\d{8}-\d{6}", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>The job's own name without the connector's suffixes ("Cap__img_0012", "Cap_backup_20261013-0808",
        /// "Cap_check_20261015-125447").</summary>
        public static string BaseJobName(string title)
        {
            var name = (title ?? "").Split('@')[0].Trim().TrimEnd('*').Trim('[', ']', ' ');
            var i = name.IndexOf("_backup_", StringComparison.OrdinalIgnoreCase);
            if (i > 0) name = name.Substring(0, i);
            name = CheckSuffixRx.Replace(name, "");
            i = name.IndexOf("__", StringComparison.Ordinal);
            if (i > 0) name = name.Substring(0, i);
            foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
            return name.Length == 0 ? "job" : name;
        }

        /// <summary>The name of the job a document tab shows ("Ring" for "Ring_check_20261015-125447*@PC"):
        /// before the '@', without the modified mark or check-copy suffixes. A never-saved job keeps its brackets
        /// ("[Unsaved Job]").</summary>
        public static string TabJobName(string title)
        {
            return CheckSuffixRx.Replace((title ?? "").Split('@')[0].Trim().TrimEnd('*').Trim(), "");
        }

        /// <summary>The .jobx of the job a tab shows, found by its name; null for a never-saved job or one not in the workspace.</summary>
        internal static string OpenJobFile(string title, Func<string, string> findJobFile)
        {
            var tabName = TabJobName(title);
            return tabName.Length == 0 || tabName.StartsWith("[", StringComparison.Ordinal) ? null : findJobFile(tabName);
        }

        /// <summary>Where the backup of the open job goes: Claude-Backups next to its own file, so a job of another project
        /// is backed up in that project; <paramref name="fallback"/> only when it has no file (never saved, or not in
        /// the workspace). A job opened from a backup is backed up beside it, one from a run copy in its job's folder.</summary>
        internal static string BackupFolderFor(string jobFile, string fallback)
        {
            if (string.IsNullOrEmpty(jobFile)) return fallback;
            var dir = Path.GetDirectoryName(Path.GetFullPath(jobFile));
            var leaf = Path.GetFileName(dir);
            if (leaf.Equals("Claude-Backups", StringComparison.OrdinalIgnoreCase)) return dir;
            if (leaf.Equals("Claude-Runs", StringComparison.OrdinalIgnoreCase)) dir = Path.GetDirectoryName(dir);
            return Path.Combine(dir, "Claude-Backups");
        }

        /// <summary>
        /// Keeps a backup of the job open in Vision Suite only when it holds work that exists nowhere else. The open job is
        /// saved to a temporary file (Save As, so Vision Suite signs it) and compared cell by cell (formulas, enables,
        /// names, region and control state) with its own file; identical or blank jobs, and work an earlier backup
        /// already holds, are not kept. The backup goes to Claude-Backups next to the open job's own file (found by
        /// <paramref name="findJobFile"/> from the tab's name), or to <paramref name="fallbackFolder"/> when it has none.
        /// Returns the backup path, or null. Note: like any Save As, the open document then refers to the saved copy;
        /// the copy has the tab's own name (in a folder of its own), so the tab keeps its name, but callers still use
        /// this only right before they open, create or close a job.
        /// </summary>
        public static string BackupIfChanged(AutomationElement main, string fallbackFolder, Func<string, string> findJobFile, Action<string> step)
        {
            var title = CurrentJobTitle(main) ?? "";
            if (title.Length == 0) return null;
            var tabName = TabJobName(title);
            var name = BaseJobName(title);
            bool neverSaved = tabName.Length == 0 || tabName.StartsWith("[", StringComparison.Ordinal);
            string file = OpenJobFile(title, findJobFile);
            var backupFolder = BackupFolderFor(file, fallbackFolder);
            if (backupFolder == null) throw new ToolException("No folder to save the backup of the open job (" + title + ") in: choose the project folder first.");
            var tmpRoot = Path.Combine(Path.GetTempPath(), "isvs-mcp-check");
            Directory.CreateDirectory(tmpRoot);
            foreach (var old in Directory.GetFiles(tmpRoot, "*.jobx")) { try { if (File.GetLastWriteTime(old) < DateTime.Now.AddDays(-1)) File.Delete(old); } catch (Exception) { } }
            foreach (var old in Directory.GetDirectories(tmpRoot)) { try { if (Directory.GetLastWriteTime(old) < DateTime.Now.AddDays(-1)) Directory.Delete(old, true); } catch (Exception) { } }
            // Save As names the tab after the file: the copy keeps the tab's name. Not "[Unsaved Job]" though: New Job
            // waits for that title to know the new job is there
            var tmpDir = Path.Combine(tmpRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            Directory.CreateDirectory(tmpDir);
            var copyName = neverSaved ? name : tabName;
            foreach (var ch in Path.GetInvalidFileNameChars()) copyName = copyName.Replace(ch, '_');
            var tmp = Path.Combine(tmpDir, copyName + ".jobx");
            Action dropCopy = () => { try { Directory.Delete(tmpDir, true); } catch (Exception) { } };
            SaveJobAs(main, tmp, false, s => { });
            string reason;
            bool keep = true;
            JobArchive now = null;
            try
            {
                now = JobArchive.Load(tmp);
                if (file != null && File.Exists(file))
                {
                    keep = !SameCells(now, JobArchive.Load(file));
                    reason = keep ? "it has changes not saved in " + Path.GetFileName(file) : "identical to " + Path.GetFileName(file);
                }
                else
                {
                    keep = !IsBlank(now);
                    reason = keep ? "never saved to a file" : "a blank job";
                }
            }
            catch (Exception ex) { reason = "could not compare (" + ex.Message + "), kept to be safe"; }
            if (!keep)
            {
                dropCopy();
                step("No backup needed: the open job (" + title + ") is " + reason + ".");
                return null;
            }
            // the same work backed up by an earlier try (a switch that stopped half way) is not kept twice
            var last = Directory.Exists(backupFolder)
                ? Directory.GetFiles(backupFolder, name + "_backup_*.jobx").OrderByDescending(f => File.GetLastWriteTimeUtc(f)).FirstOrDefault() : null;
            try
            {
                if (now != null && last != null && SameCells(now, JobArchive.Load(last)))
                {
                    dropCopy();
                    step("No new backup needed: the open job (" + title + ") is already backed up in " + last);
                    return last;
                }
            }
            catch (Exception) { }
            Directory.CreateDirectory(backupFolder);
            var backup = Path.Combine(backupFolder, name + "_backup_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".jobx");
            File.Move(tmp, backup);
            dropCopy();
            step("Backed up the open job (" + title + "; " + reason + ") to " + backup);
            JobFolders.PruneBackups(backupFolder, 5);
            return backup;
        }

        private static string CellKey(Cell c, bool workOnly)
        {
            return c.Address + "\u0001" + c.Expression + "\u0001" + Json.Write(c.Enable) + "\u0001" + c.Name + "\u0001" +
                   (workOnly ? WorkState(c) : Json.Write(c.State));
        }

        private static readonly System.Text.RegularExpressions.Regex ControlRx =
            new System.Text.RegularExpressions.Regex(@"^\s*(Edit\w*|CheckBox|ListBox|Button)\s*\(", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>A control the user sets in Vision Suite (a box, a list, a dragged region): its value may be newer in the
        /// open job than in the saved file.</summary>
        public static bool IsControl(Cell c)
        {
            return c != null && ControlRx.IsMatch(c.Expression ?? "");
        }

        // functions whose structured state only holds running statistics of the images seen so far
        private static readonly System.Text.RegularExpressions.Regex OutputStateRx =
            new System.Text.RegularExpressions.Regex(@"^\s*ComputeStats\s*\(", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>
        /// The part of a cell's state that is someone's work ("" when none): control values and regions, tool settings,
        /// scripts, trained patterns, Edge AI samples and labels (structured states, and the binary state of a control).
        /// Other functions keep their last output there, which changes on every image: the text of FormatString /
        /// Stringf / Concatenate, Status lights, CountPassFail / Accumulate / ShiftRegister counts, the time of Now /
        /// GetClock (binary or list states), ComputeStats statistics and the last bead found by InspectBead ('results').
        /// </summary>
        private static string WorkState(Cell c)
        {
            var o = c.State as JsonObject;
            if (o == null || OutputStateRx.IsMatch(c.Expression)) return "";
            if (o.Str("$type") == "Byte[]") return ControlRx.IsMatch(c.Expression) ? Json.Write(o) : "";
            if (o.Str("$type") == null && o.Has("results"))
            {
                var settings = new JsonObject();
                foreach (var kv in o) if (kv.Key != "results") settings[kv.Key] = kv.Value;
                return Json.Write(settings);
            }
            return Json.Write(o);
        }

        /// <summary>Same cells in every sheet: formulas, enables, names and state (control values, regions, models,
        /// Edge AI samples and labels). Cached results and styles are not compared. <paramref name="workOnly"/> also
        /// leaves out states that only hold a function's last output (see WorkState), so a job that merely ran on
        /// another image counts as the same.</summary>
        public static bool SameCells(JobArchive a, JobArchive b, bool workOnly = false)
        {
            if (a.Sheets.Count != b.Sheets.Count) return false;
            foreach (var kv in a.Sheets)
            {
                Sheet other;
                if (!b.Sheets.TryGetValue(kv.Key, out other)) return false;
                var x = new HashSet<string>(kv.Value.Cells.Where(c => c.Expression.Length > 0 || c.Name.Length > 0).Select(c => CellKey(c, workOnly)));
                var y = new HashSet<string>(other.Cells.Where(c => c.Expression.Length > 0 || c.Name.Length > 0).Select(c => CellKey(c, workOnly)));
                if (!x.SetEquals(y)) return false;
            }
            return true;
        }

        internal static bool IsBlank(JobArchive a)
        {
            return a.Sheets.Values.All(s => s.Cells.All(c => c.Address == "A0" || (c.Expression.Length == 0 && c.Name.Length == 0)));
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>"JobName@SensorName" from the document tab, e.g. "MyJob@MySensor".</summary>
        public static string CurrentJobTitle(AutomationElement main)
        {
            // The document tabs live in the window's header strip, outside the (huge) spreadsheet tree.
            var strip = main.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "PART_HeaderTab"));
            if (strip == null) return null;
            AutomationElement fallback = null;
            foreach (AutomationElement tab in strip.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.NameProperty, "Cognex.Explorer.ViewModels.DocumentViewModel")))
            {
                var caption = tab.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "Caption"));
                if (caption == null) continue;
                object p;
                if (tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p) && ((SelectionItemPattern)p).Current.IsSelected) return caption.Current.Name;
                if (fallback == null) fallback = caption;
            }
            return fallback == null ? null : fallback.Current.Name;
        }

        public static void InvokeMenuItem(AutomationElement main, string menuName, string itemId)
        {
            InvokeMenu(main, menuName, itemId, new PropertyCondition(AutomationElement.AutomationIdProperty, itemId));
        }

        /// <summary>Clicks a menu item that has no AutomationId, by its caption.</summary>
        public static void InvokeMenuItemByName(AutomationElement main, string menuName, string itemName)
        {
            InvokeMenu(main, menuName, menuName + " > " + itemName, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
                new PropertyCondition(AutomationElement.NameProperty, itemName)));
        }

        /// <summary>
        /// Opens a top-level menu and clicks an item. Vision Suite builds its menus lazily and greys items out for a
        /// moment while the job runs or saves, so this brings the window forward and retries (three tries, about 15 s)
        /// before reporting the item as missing or disabled.
        /// </summary>
        private static void InvokeMenu(AutomationElement main, string menuName, string what, Condition itemCondition)
        {
            string problem = null;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                VisionSuiteUi.BringToFront(main);
                AutomationElement menu;
                try { menu = VisionSuiteUi.TopMenu(main, menuName); }
                catch (ToolException ex) { problem = ex.Message; Thread.Sleep(800); continue; }
                object p;
                if (!menu.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p)) { problem = "Menu '" + menuName + "' cannot be opened."; Thread.Sleep(800); continue; }
                var ec = (ExpandCollapsePattern)p;
                try { ec.Expand(); } catch (InvalidOperationException) { }
                AutomationElement item = null;
                WaitFor(4000, () =>
                {
                    try { item = menu.FindFirst(TreeScope.Descendants, itemCondition); return item != null && item.Current.IsEnabled; }
                    catch (ElementNotAvailableException) { item = null; return false; }
                });
                object ip;
                if (item != null && item.Current.IsEnabled && item.TryGetCurrentPattern(InvokePattern.Pattern, out ip))
                {
                    ((InvokePattern)ip).Invoke();
                    return;
                }
                problem = "Menu item " + what + (item == null ? " not found." : !item.Current.IsEnabled ? " is disabled." : " cannot be clicked via UI Automation.");
                try { ec.Collapse(); } catch (Exception) { }
                Thread.Sleep(1000 * attempt);
            }
            throw new ToolException(problem + " (tried 3 times; check for a message or a busy indicator in Vision Suite)");
        }

        /// <summary>
        /// The File name box of a file dialog, reached step by step through its children: the Save dialog keeps it in its
        /// DUIViewWndClassName pane (ComboBox FileNameControlHost > Edit 1001), the Open dialog as ComboBox 1148 > Edit
        /// 1148. A walk of all its descendants instead crawls for minutes when the dialog opens in a OneDrive folder (an
        /// items view with a cloud Status column), which made the box look missing. A classic dialog without that pane is
        /// searched as a whole, another one only when <paramref name="deep"/>. Null while the dialog is still building.
        /// </summary>
        private static AutomationElement FileNameBox(AutomationElement dialog, bool deep)
        {
            var hostIds = new OrCondition(new PropertyCondition(AutomationElement.AutomationIdProperty, "FileNameControlHost"),
                                          new PropertyCondition(AutomationElement.AutomationIdProperty, "1148"));
            var boxIds = new OrCondition(new PropertyCondition(AutomationElement.AutomationIdProperty, "1001"),
                                         new PropertyCondition(AutomationElement.AutomationIdProperty, "1148"),
                                         new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
            var pane = dialog.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "DUIViewWndClassName"));
            foreach (var parent in pane != null ? new[] { pane, dialog } : new[] { dialog })
            {
                var host = parent.FindFirst(TreeScope.Children, hostIds);
                if (host == null) continue;
                var box = host.FindFirst(TreeScope.Children, boxIds);
                if (box != null) return box;
            }
            if (pane != null && !deep) return null;
            // a classic dialog: its File name box (1148, 1152), or the "Folder:" box of the classic folder picker (14148)
            return dialog.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                new OrCondition(new PropertyCondition(AutomationElement.AutomationIdProperty, "1148"),
                                new PropertyCondition(AutomationElement.AutomationIdProperty, "1001"),
                                new PropertyCondition(AutomationElement.AutomationIdProperty, "1152"),
                                new PropertyCondition(AutomationElement.AutomationIdProperty, "14148"),
                                new PropertyCondition(AutomationElement.NameProperty, "File name:"),
                                new PropertyCondition(AutomationElement.NameProperty, "Folder:"))));
        }

        /// <summary>
        /// Types the path into a file dialog's File name box (the folder picker's "Folder:" box) and returns the box. Closes
        /// the dialog and stops when the box does not come within a minute or does not take the path.
        /// </summary>
        private static AutomationElement SetFileName(AutomationElement fileDialog, string path)
        {
            // the file dialog builds its controls after its window appears (its title can still be empty then), so the
            // File name box is looked for over a minute rather than once: a folder of large images in the "Large icons"
            // view (the folder it opens in is the last one loaded) keeps it busy drawing thumbnails, and in a OneDrive
            // folder it shows a progress bar while the folder loads and builds its lower part (File name box, Open, Cancel)
            // only after that
            AutomationElement edit = null;
            object p = null;
            var sw = Stopwatch.StartNew();
            bool walked = false;
            while (true)
            {
                // the dialog's children each time; its whole tree once, after 10 s without the box (that walk crawls for
                // minutes in a OneDrive folder, so the children are looked at again after it before giving up)
                bool deep = !walked && sw.ElapsedMilliseconds > 10000;
                if (deep) walked = true;
                try
                {
                    edit = FileNameBox(fileDialog, deep);
                    if (edit != null && edit.TryGetCurrentPattern(ValuePattern.Pattern, out p)) break;
                }
                catch (ElementNotAvailableException) { }
                p = null;
                if (sw.ElapsedMilliseconds > 60000 && !deep) break;
                Thread.Sleep(250);
            }
            if (p == null)
            {
                bool closed = CloseDialog(fileDialog);
                throw new ToolException("File name box not found in the file dialog within 60 s; " +
                                        (closed ? "the dialog was closed again, nothing changed." : "the dialog is still open in Vision Suite (press Cancel in it); nothing changed."));
            }
            ((ValuePattern)p).SetValue(path);
            Thread.Sleep(200);
            if (!string.Equals(((ValuePattern)p).Current.Value, path, StringComparison.OrdinalIgnoreCase))
            {
                CloseDialog(fileDialog);
                throw new ToolException("Could not type the file name into the file dialog; the dialog was closed again, nothing changed.");
            }
            return edit;
        }

        /// <summary>
        /// Confirms a file dialog whose File name box holds the path, and says how. Its OK button (Open, Save, Select
        /// Folder) is found among the dialog's own controls by its caption, or else as its IDOK button (id 1) whatever UI
        /// Automation calls it: on some PCs the Open button shows as a Pane named "Files of type:". The button is waited for
        /// (a dialog in a OneDrive folder builds its lower part late); when it does not come, Enter in the File name box
        /// confirms the dialog, as a person would. Whether the dialog took the path is for the caller to see (it closes).
        /// </summary>
        private static string ConfirmFileDialog(AutomationElement dlg, AutomationElement box, params string[] captions)
        {
            int h = HandleOf(dlg);
            var sw = Stopwatch.StartNew();
            while (true)
            {
                if (h != 0 && !Handles().Contains(h)) return "the dialog closed by itself";
                try
                {
                    var ok = VisionSuiteUi.FindButton(dlg, false, captions) ?? VisionSuiteUi.ButtonById(dlg, "1");
                    if (ok != null && ok.Current.IsEnabled)
                    {
                        var name = (ok.Current.Name ?? "").Replace("&", "").Trim();
                        if (VisionSuiteUi.Press(ok))
                            return captions.Any(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase)) ? "pressed " + name : "pressed its OK button (id 1)";
                    }
                }
                catch (ElementNotAvailableException) { }
                catch (InvalidOperationException) { }   // disabled the moment it was pressed: look again
                if (sw.ElapsedMilliseconds > 15000) break;
                Thread.Sleep(250);
            }
            // no OK button: Enter in the File name box (the path is in it); with the box not focused, the dialog gets the
            // command Enter sends it, so the key never lands in Vision Suite itself
            bool focused = false;
            try
            {
                VisionSuiteUi.BringToFront(dlg);
                box.SetFocus();
                Thread.Sleep(150);
                focused = box.Current.HasKeyboardFocus;
            }
            catch (Exception) { }
            if (focused) { VisionSuiteUi.PressEnter(); return "no OK button found: Enter in the File name box"; }
            if (h == 0 || !Handles().Contains(h)) return "the dialog closed by itself";
            VisionSuiteUi.PostOk(new IntPtr(h));
            return "no OK button found: sent the dialog its OK command";
        }

        /// <summary>The file dialog that opened after <paramref name="before"/> was taken: a new #32770 window (Windows' file
        /// dialogs), not whatever else shows at the same moment: something UI Automation listed as a new window (its window
        /// handle read 0) was once taken for the Open Image dialog, the File name box was looked for in it for a minute and
        /// the real dialog was left open. Any new window with a handle when no such dialog came (then the File name box is
        /// not found, and that window is closed again).</summary>
        private static AutomationElement WaitFileDialog(List<int> before, int timeoutMs)
        {
            return VisionSuiteUi.WaitForDialog(timeoutMs, d => !before.Contains(d.Current.NativeWindowHandle) && d.Current.ClassName == "#32770")
                   ?? VisionSuiteUi.WaitForDialog(1000, d => d.Current.NativeWindowHandle != 0 && !before.Contains(d.Current.NativeWindowHandle));
        }

        private static int HandleOf(AutomationElement d)
        {
            try { return d.Current.NativeWindowHandle; } catch (Exception) { return 0; }
        }

        /// <summary>
        /// Closes a dialog the connector opened and could not use, and checks that it has gone: Cancel, then WM_CLOSE (the
        /// title bar's X). A dialog left open blocks the next Open Image or Save Job As (and a person had to close it by
        /// hand). A Windows dialog's Cancel is looked for among its own controls (its caption, or id 2): a walk of a file
        /// dialog's whole tree crawls in a OneDrive folder, and while the dialog is still loading there is no Cancel yet.
        /// False when it is still open.
        /// </summary>
        private static bool CloseDialog(AutomationElement d)
        {
            int handle = HandleOf(d);
            if (handle != 0 && !Handles().Contains(handle)) return true;
            bool windows = false;
            try { windows = d.Current.ClassName == "#32770"; } catch (Exception) { }
            // a message the dialog shows over itself ("Path does not exist") blocks its Cancel: answered first
            var message = ChildMessage(d);
            if (message != null) { try { PressSafest(message); Thread.Sleep(300); } catch (Exception) { } }
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    AutomationElement cancel = null;
                    if (attempt < 3 && windows) cancel = VisionSuiteUi.FindButton(d, false, "Cancel") ?? VisionSuiteUi.ButtonById(d, "2");
                    if (cancel != null) VisionSuiteUi.Press(cancel);
                    else if (attempt < 3 && !windows) VisionSuiteUi.Cancel(d);
                    else if (handle != 0) VisionSuiteUi.PostClose(new IntPtr(handle));
                }
                catch (Exception) { }
                Thread.Sleep(500);
                if (handle != 0 && !Handles().Contains(handle)) return true;
            }
            Log.Write("A file dialog the connector opened did not close (window " + handle + ").");
            return false;
        }

        /// <summary>
        /// Cancels Windows dialogs of Vision Suite's that nobody can see (hidden, or outside every screen): the user cannot
        /// close what they cannot see, and it may still hold Vision Suite's main window. The 'Select Record/Playback Folder'
        /// picker goes wherever it is: a cancelled folder load left one behind that stopped every build (2026-10-29), the
        /// user could not find it, and cancelling it loses nothing. Any other dialog on screen is left to the caller.
        /// </summary>
        public static void CloseHiddenDialogs(Action<string> step)
        {
            foreach (var d in VisionSuiteUi.Dialogs(true))
            {
                string name;
                try
                {
                    name = d.Current.Name ?? "";
                    if (d.Current.ClassName != "#32770") continue;
                    if (VisionSuiteUi.OnScreen(d) && name.IndexOf("Record/Playback Folder", StringComparison.OrdinalIgnoreCase) < 0) continue;
                }
                catch (ElementNotAvailableException) { continue; }
                step(CloseDialog(d) ? "Cancelled the '" + name + "' window left open in Vision Suite"
                                    : "Vision Suite has a '" + name + "' window open that did not close");
            }
        }

        /// <summary>
        /// A message a dialog shows over itself, e.g. the folder dialog's "... Path does not exist. Check the path and try
        /// again.": UI Automation puts a window under its owner, so it is not among <see cref="VisionSuiteUi.Dialogs"/>
        /// and was left for the user to answer. Only the dialog's own child windows of the message box class are looked at
        /// (never a walk of a file dialog's tree). Null when there is none.
        /// </summary>
        private static AutomationElement ChildMessage(AutomationElement dialog)
        {
            try
            {
                foreach (AutomationElement w in dialog.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window)))
                    if (w.Current.ClassName == "#32770" && !IsProgress(w)) return w;
            }
            catch (ElementNotAvailableException) { }
            catch (InvalidOperationException) { }
            return null;
        }

        /// <summary>Dismisses an unexpected dialog with the least destructive button available.</summary>
        private static void PressSafest(AutomationElement d)
        {
            if (!VisionSuiteUi.PressButton(d, "Cancel", "No", "OK", "Close")) VisionSuiteUi.Cancel(d);
        }

        private static List<int> Handles()
        {
            var list = new List<int>();
            foreach (var d in VisionSuiteUi.Dialogs(true))
                try { list.Add(d.Current.NativeWindowHandle); } catch (ElementNotAvailableException) { }
            return list;
        }

        private static AutomationElement WaitNewDialog(List<int> before, int timeoutMs)
        {
            return VisionSuiteUi.WaitForDialog(timeoutMs, d => !before.Contains(d.Current.NativeWindowHandle));
        }

        /// <summary>
        /// The open Vision Suite window that needs an answer, if any. A file dialog (it has a <paramref name="fileButton"/>
        /// and a Cancel button) can stay open behind its own question ("... already exists. Replace?"), so message boxes
        /// are looked at before it; a file dialog on its own is just closing and is skipped. <paramref name="fileDialog"/>:
        /// the window handle of the file dialog the connector confirmed, when known.
        /// </summary>
        private static AutomationElement PendingMessage(string fileButton, int fileDialog = 0)
        {
            foreach (var d in VisionSuiteUi.Dialogs())
            {
                if (!(fileDialog != 0 && d.Current.NativeWindowHandle == fileDialog) && !IsFileDialog(d, fileButton)) return d;
                // Windows' "... already exists. Do you want to replace it?" shows inside the file dialog, as a window of its
                // own: its Yes is found without walking the dialog's items view (that walk crawls in OneDrive folders)
                if (VisionSuiteUi.FindButton(d, false, "Yes") != null) return d;
            }
            return null;
        }

        /// <summary>A Windows file dialog (not a message box): a #32770 window with a Cancel button and its OK button
        /// (<paramref name="fileButton"/>) or File name box, all looked for among its own controls (never a walk of its
        /// tree: that crawls in a OneDrive folder). Its OK button can show under another name, so the box counts too.</summary>
        private static bool IsFileDialog(AutomationElement d, string fileButton)
        {
            if (d.Current.ClassName != "#32770") return false;
            if (VisionSuiteUi.FindButton(d, false, "Cancel") == null && VisionSuiteUi.ButtonById(d, "2") == null) return false;
            return VisionSuiteUi.FindButton(d, false, fileButton) != null || FileNameBox(d, false) != null;
        }

        /// <summary>A window with no buttons at all (e.g. "Loading Job") is progress, not a question.</summary>
        private static bool IsProgress(AutomationElement d)
        {
            try { return VisionSuiteUi.FindButton(d, "OK", "Cancel", "Yes", "No", "Close", "Retry", "Abort", "Ignore") == null; }
            catch (ElementNotAvailableException) { return true; }
        }

        /// <summary>After an action, watches for a new window. Progress windows (no buttons) are waited out —
        /// a big paste shows one for a few seconds — while any real message is dismissed and reported.</summary>
        private static void FailOnNewDialog(List<int> before, int waitMs, string when)
        {
            var seen = new List<int>(before);
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < waitMs + 120000)
            {
                var d = WaitNewDialog(seen, sw.ElapsedMilliseconds < waitMs ? (int)(waitMs - sw.ElapsedMilliseconds) : 300);
                if (d == null) return;
                try
                {
                    int h = d.Current.NativeWindowHandle;
                    if (IsProgress(d))
                    {
                        WaitFor(120000, () => !Handles().Contains(h)); // wait until it closes, then look again
                        seen.Add(h);
                        continue;
                    }
                    var title = d.Current.Name;
                    var text = VisionSuiteUi.DialogText(d);
                    PressSafest(d);
                    throw new ToolException("Vision Suite showed a message " + when + ": " + (title + ": " + text).Trim() + " (dismissed; nothing was saved).");
                }
                catch (ElementNotAvailableException) { } // it closed by itself while we looked: keep watching
            }
        }

        public static bool WaitFor(int timeoutMs, Func<bool> cond)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                try { if (cond()) return true; } catch (ElementNotAvailableException) { }
                Thread.Sleep(250);
            }
            return false;
        }

        // ------------------------------------------------------------------ filmstrip

        /// <summary>Fingerprint of the In-Sight display, used to see when a new image has been processed and drawn.
        /// Vision Suite's "Total: ... ms" readout is not always refreshed during playback, so it is only a second sign
        /// (<see cref="WaitForRun"/>).</summary>
        public static long ImageFingerprint()
        {
            // the whole display as it is (image, graphics and the sheet's results all change when the job runs): no click,
            // no search for the image pane
            using (var bmp = VisionSuiteUi.Capture("display")) return VisionSuiteUi.Fingerprint(bmp);
        }

        /// <summary>Waits until the image pane differs from <paramref name="before"/> and then stays the same for
        /// two consecutive looks (the job finished and its graphics are drawn). Returns false on timeout.</summary>
        public static bool WaitForNewImage(long before, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            long last = before; int same = 0; bool changed = false;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Thread.Sleep(150);
                long h;
                try { h = ImageFingerprint(); } catch (Exception) { continue; }
                if (!changed) { changed = h != before; last = h; continue; }
                same = h == last ? same + 1 : 0;
                last = h;
                if (same >= 2) return true;
            }
            return changed;
        }

        /// <summary>
        /// Loads every image in a folder into the Record/Playback filmstrip with its open-folder button - the way an
        /// engineer plays test images back in Vision Suite (Play, Loop, Next). Returns the frame labels afterwards, once
        /// they are the folder's images; stops when the filmstrip does not show them (still the frames it had before).
        /// </summary>
        public static List<string> LoadFilmstripFolder(AutomationElement main, string folder, Action<string> step)
        {
            var panel = VisionSuiteUi.Locate(main, "FilmstripPanel", required: false);
            if (panel == null) throw new ToolException("The Record/Playback panel is not shown in Vision Suite (open it from the View menu), so the filmstrip cannot be loaded.");
            var button = panel.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "FilmstripActionsControl_OpenDirectory"));
            object ip;
            if (button == null || !button.TryGetCurrentPattern(InvokePattern.Pattern, out ip)) throw new ToolException("The Record/Playback open-folder button was not found.");
            // the images Vision Suite plays from the folder, in name order (the order it loads them in)
            var files = Directory.Exists(folder) ? Directory.GetFiles(folder).Where(ImageTools.IsImage).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList() : new List<string>();
            if (files.Count == 0) throw new ToolException("There are no images in " + folder + " to load into the filmstrip.");
            var framesBefore = FrameNames(main);
            var before = Handles();
            VisionSuiteUi.BringToFront(main);
            ((InvokePattern)ip).Invoke();
            var dlg = WaitFileDialog(before, 15000);
            if (dlg == null) throw new ToolException("Vision Suite did not show the Record/Playback folder dialog.");
            int dlgHandle = HandleOf(dlg);
            // the folder picker's "Folder:" box is its File name box (the classic picker has a path box of its own), and its
            // Select Folder button is its OK button: both waited for through the dialog's children, as in Open Image
            try
            {
                var box = SetFileName(dlg, folder);
                step("Loading " + folder + " into the Record/Playback filmstrip (" + ConfirmFileDialog(dlg, box, "Select Folder", "OK", "Open") + ")");
            }
            catch (ToolException ex)
            {
                CloseDialog(dlg);
                throw new ToolException(ex.Message + " Load the folder by hand (Record/Playback > open folder): " + folder);
            }
            catch (Exception) { CloseDialog(dlg); throw; }
            var sw = Stopwatch.StartNew();
            List<string> frames = framesBefore, last = null;
            bool pickerOpen = true;
            while (sw.ElapsedMilliseconds < 45000)
            {
                Thread.Sleep(700);
                VisionSuiteUi.ForgetElements();
                // the picker itself is not a message: it is still closing (or never took the folder - see below)
                pickerOpen = dlgHandle != 0 && Handles().Contains(dlgHandle);
                // the picker's own answer, e.g. "Path does not exist": said as it is, and nothing is left open
                var said = pickerOpen ? ChildMessage(dlg) : null;
                if (said != null)
                {
                    string text;
                    try { text = (said.Current.Name ?? "") + ": " + VisionSuiteUi.DialogText(said); } catch (ElementNotAvailableException) { continue; }
                    bool closed = CloseDialog(dlg);
                    throw new ToolException("The Record/Playback folder dialog said: " + text.Trim() + " (" + folder + "). " +
                                            (closed ? "It was answered and cancelled; nothing changed." : "It is still open in Vision Suite (press OK, then Cancel in it).") +
                                            " Load the folder by hand (Record/Playback > open folder).");
                }
                var d = VisionSuiteUi.Dialogs().FirstOrDefault(x => { try { int h = x.Current.NativeWindowHandle; return !before.Contains(h) && h != dlgHandle && !IsProgress(x); } catch (ElementNotAvailableException) { return false; } });
                if (d != null)
                {
                    string text;
                    try { text = (d.Current.Name ?? "") + ": " + VisionSuiteUi.DialogText(d); } catch (ElementNotAvailableException) { continue; }
                    PressSafest(d);
                    if (pickerOpen) CloseDialog(dlg);
                    throw new ToolException("Vision Suite said while loading the filmstrip: " + text);
                }
                if (pickerOpen) continue;
                List<string> now;
                try { now = FrameNames(main); } catch (Exception) { continue; }
                // the same frames twice in a row: Vision Suite has finished filling the filmstrip
                bool settled = last != null && now.SequenceEqual(last);
                last = frames = now;
                if (!settled || frames.Count == 0) continue;
                if (!frames.SequenceEqual(framesBefore)) break;
                // the filmstrip showed this folder already: the same frames are the answer
                if (FramesShowingFiles(frames, files) == frames.Count && sw.ElapsedMilliseconds > 3000) break;
            }
            if (pickerOpen)
            {
                bool closed = CloseDialog(dlg);
                throw new ToolException("The Record/Playback folder dialog did not take " + folder + " within 45 s; " +
                                        (closed ? "it was cancelled, nothing changed." : "it is still open in Vision Suite (press Cancel in it).") +
                                        " Load the folder by hand (Record/Playback > open folder).");
            }
            if (frames.Count == 0) throw new ToolException("The filmstrip is still empty after loading " + folder + ".");
            // the frames must be the folder's images (by name): a filmstrip that kept its old frames is a failed load, not
            // "loaded" because it holds some frames
            var range = " (" + frames.First() + " .. " + frames.Last() + ")";
            if (FramesShowingFiles(frames, files) < frames.Count)
                throw new ToolException("Vision Suite did not load " + folder + ": the Record/Playback filmstrip " +
                                        (frames.SequenceEqual(framesBefore) ? "still shows the " + frames.Count + " frame(s) it had before" : "shows " + frames.Count + " frame(s) that are not its images") +
                                        range + ". Load the folder by hand (Record/Playback > open folder).");
            step(frames.Count < files.Count ? "Filmstrip: " + frames.Count + " of the " + files.Count + " images" + range + " - Vision Suite did not take the rest"
                                            : "Filmstrip: " + frames.Count + " frame(s)" + range);
            return frames;
        }

        /// <summary>
        /// True when a filmstrip frame's label is this image file's: its name with or without the extension
        /// ("demo_01_good"), or - for a file named the way Vision Suite records (Image_0008_20260101120200.bmp) - the
        /// counter it shows ("0008"). A counter is no name: two files can carry it.
        /// </summary>
        public static bool FrameIsFile(string label, string file)
        {
            if (string.IsNullOrEmpty(label) || string.IsNullOrEmpty(file)) return false;
            var stem = Path.GetFileNameWithoutExtension(file);
            if (string.Equals(label, stem, StringComparison.OrdinalIgnoreCase) || string.Equals(label, Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)) return true;
            return System.Text.RegularExpressions.Regex.IsMatch(label, "^[0-9]+$") &&
                   System.Text.RegularExpressions.Regex.IsMatch(stem, "(?<![0-9])" + System.Text.RegularExpressions.Regex.Escape(label) + "(?![0-9])");
        }

        /// <summary>How many of the filmstrip's frames are images of <paramref name="files"/> (a label counted no more often
        /// than the files carry it). All of them, after a folder was loaded, means the filmstrip shows that folder.</summary>
        public static int FramesShowingFiles(List<string> labels, List<string> files)
        {
            int n = 0;
            foreach (var g in labels.GroupBy(l => l ?? "", StringComparer.OrdinalIgnoreCase))
                n += Math.Min(g.Count(), files.Count(f => FrameIsFile(g.Key, f)));
            return n;
        }

        /// <summary>Labels of the frames in the Record/Playback filmstrip, in order.</summary>
        public static List<string> FrameNames(AutomationElement main)
        {
            var list = VisionSuiteUi.Locate(main, "ListViewEx");
            var names = new List<string>();
            foreach (AutomationElement it in list.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "ListViewItemEx")))
            {
                // a recorded frame shows its counter ("0012"), and so does a file loaded from a folder that is named the
                // way Vision Suite records (Image_0012_20260101120400.bmp); any other file shows its name without the
                // extension ("demo_01_good")
                var label = it.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "FrameCounterTextBlock"));
                var name = label != null ? label.Current.Name ?? "" : "";
                if (name.Length == 0)
                {
                    var file = it.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "FileNameTextBlock"));
                    if (file != null) name = file.Current.Name ?? "";
                }
                if (label != null || name.Length > 0) names.Add(name);
            }
            return names;
        }

        /// <summary>Selects a frame and waits for the job to run on it and redraw. Returns a status note.</summary>
        public static string RunFrame(AutomationElement main, string frame)
        {
            int pos = -1;   // the position is not known between tools: start from an end
            return GoToFrame(main, frame, ref pos);
        }

        /// <summary>
        /// Presses a Record/Playback button the way a person does: "First", "Previous", "Next" or "Last". The frame it
        /// shows is loaded and the job runs on it. (Selecting a thumbnail through UI Automation only highlights it: the
        /// job does not run.)
        /// </summary>
        public static void PressFilmstrip(AutomationElement main, string which)
        {
            // the buttons are disabled for a moment while the job still runs on the frame just shown
            WaitFor(3000, () => FilmstripEnabled(main, which));
            VisionSuiteUi.Invoke(main, FilmstripButton(which));
        }

        /// <summary>Presses a Record/Playback button and waits until the job has run on the frame it shows (see
        /// <see cref="WaitForRun"/>). False when that was not seen in <paramref name="timeoutMs"/>.</summary>
        public static bool PressAndWait(AutomationElement main, string which, int timeoutMs)
        {
            long before = ImageFingerprint();
            var total = VisionSuiteUi.StatusTotal(main);
            PressFilmstrip(main, which);
            return WaitForRun(main, which, before, total, timeoutMs);
        }

        /// <summary>
        /// After a Record/Playback press: true once the job has run on the frame it shows. Normally the display changes and
        /// settles. A frame can show the image the display already has (the build ran on the first training image, then the
        /// run presses First): then the status bar's total time changes, or - for First and Last - the filmstrip is at that
        /// end (its button disabled) with the buttons enabled again (they are all disabled while the job runs).
        /// </summary>
        public static bool WaitForRun(AutomationElement main, string which, long before, string total, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            string ahead = string.Equals(which, "First", StringComparison.OrdinalIgnoreCase) ? "Next"
                         : string.Equals(which, "Last", StringComparison.OrdinalIgnoreCase) ? "Previous" : null;
            int atEnd = 0;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Thread.Sleep(150);
                long h;
                try { h = ImageFingerprint(); } catch (Exception) { continue; }
                if (h != before) return WaitForNewImage(before, Math.Max(1000, timeoutMs - (int)sw.ElapsedMilliseconds));
                bool ran;
                try
                {
                    var now = VisionSuiteUi.StatusTotal(main);
                    ran = now != null && !string.Equals(now, total, StringComparison.Ordinal);
                    if (!ran && ahead != null)
                    {
                        // two looks in a row, so the moment between the move and the run does not count
                        atEnd = !FilmstripEnabled(main, which) && FilmstripEnabled(main, ahead) ? atEnd + 1 : 0;
                        ran = atEnd >= 2;
                    }
                }
                catch (ElementNotAvailableException) { atEnd = 0; continue; }
                // the graphics may still be drawn on the same image: a moment to settle
                if (ran) { WaitForNewImage(before, 1000); return true; }
            }
            return false;
        }

        /// <summary>
        /// Each file's frame in the filmstrip as a position ("#3"), in the order of <paramref name="files"/> (the
        /// filmstrip's order need not be theirs). A frame shows its file's name, or the counter of a file named the way
        /// Vision Suite records (see <see cref="FrameIsFile"/>), and counters repeat (two files numbered 0008 show "0008"
        /// twice): files that share a label take the frames with that label in filmstrip order, by file name (the order
        /// Vision Suite loads a folder in) - and only when there are as many such frames as such files. Otherwise which
        /// frame is which file cannot be told: null, as when a file has no frame (the caller then loads the files' own
        /// folder, or opens them one by one, rather than show one image under another's name).
        /// </summary>
        public static List<string> PositionsOfFiles(List<string> labels, List<string> files)
        {
            if (labels == null || labels.Count == 0 || files == null || files.Count == 0) return null;
            // each file's label: the frame labels that are its own; its name over a counter, and exactly one of them
            var labelOf = new string[files.Count];
            for (int i = 0; i < files.Count; i++)
            {
                var mine = labels.Where(l => FrameIsFile(l, files[i])).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var named = mine.Where(l => !System.Text.RegularExpressions.Regex.IsMatch(l, "^[0-9]+$") ||
                                            string.Equals(l, Path.GetFileNameWithoutExtension(files[i]), StringComparison.OrdinalIgnoreCase)).ToList();
                if (named.Count > 0) mine = named;
                if (mine.Count != 1) return null;
                labelOf[i] = mine[0];
            }
            var positions = new string[files.Count];
            foreach (var g in Enumerable.Range(0, files.Count).GroupBy(i => labelOf[i], StringComparer.OrdinalIgnoreCase))
            {
                var frames = Enumerable.Range(0, labels.Count).Where(k => string.Equals(labels[k], g.Key, StringComparison.OrdinalIgnoreCase)).ToList();
                var sameLabel = g.OrderBy(i => Path.GetFileName(files[i]), StringComparer.OrdinalIgnoreCase).ToList();
                if (frames.Count != sameLabel.Count) return null;
                for (int j = 0; j < sameLabel.Count; j++) positions[sameLabel[j]] = "#" + (frames[j] + 1);
            }
            return positions.ToList();
        }

        /// <summary>
        /// Each of <paramref name="files"/>' frame as a position ("#3"), when the filmstrip shows their whole folder
        /// (<paramref name="folderFiles"/>, its images in name order) - the real folder the user loads, of which a run may
        /// play only some images (the training set). The frames are matched to the folder's files, so two files of the
        /// folder that share a counter ("0008") are told apart even when only one of them is to run. Null when the
        /// filmstrip is not that folder or one of the files has no frame (Vision Suite took only part of the folder).
        /// </summary>
        public static List<string> PositionsInFolder(List<string> labels, List<string> folderFiles, List<string> files)
        {
            if (labels == null || folderFiles == null || files == null || files.Count == 0) return null;
            // a filmstrip of exactly the folder's frames (all of them, or the first ones Vision Suite took)
            if (FramesShowingFiles(labels, folderFiles) < labels.Count) return null;
            var all = PositionsOfFiles(labels, folderFiles);
            if (all == null)
            {
                // Vision Suite took only the first frames of the folder: match those to the first files
                if (labels.Count >= folderFiles.Count) return null;
                all = PositionsOfFiles(labels, folderFiles.Take(labels.Count).ToList());
                if (all == null) return null;
            }
            var at = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < all.Count; i++) at[Path.GetFullPath(folderFiles[i])] = all[i];
            var positions = new List<string>();
            foreach (var f in files)
            {
                string p;
                if (!at.TryGetValue(Path.GetFullPath(f), out p)) return null;
                positions.Add(p);
            }
            return positions;
        }

        /// <summary>Whether a Record/Playback button can be pressed (First and Previous are disabled on the first frame,
        /// Next and Last on the last one).</summary>
        public static bool FilmstripEnabled(AutomationElement main, string which)
        {
            var e = VisionSuiteUi.Locate(main, FilmstripButton(which), required: false);
            return e != null && e.Current.IsEnabled;
        }

        private static string FilmstripButton(string which)
        {
            // the button's automation id really is spelled "PLayNext"
            return string.Equals(which, "Next", StringComparison.OrdinalIgnoreCase) ? "FilmstripActionsControl_PLayNext" : "FilmstripActionsControl_Play" + which;
        }

        /// <summary>
        /// Shows a filmstrip frame the way a person does, with the Record/Playback buttons, so the job runs on it: First or
        /// Last (whichever end is nearer), then Next or Previous one frame at a time. Selecting a thumbnail through UI
        /// Automation only highlights it (the job does not run on it), and the highlight does not follow the buttons, so
        /// the position is counted: <paramref name="pos"/> is the frame index the filmstrip is on (-1 = not known: start
        /// from an end). <paramref name="press"/> presses a button and waits until the job has run on the frame it shows
        /// (default: <see cref="PressAndWait"/>). The last press always lands on the frame, so the job has just run on it;
        /// when the filmstrip is already there it moves off and back.
        /// </summary>
        /// <summary>A frame by its label ("0012", the number in the file name) or by its position ("#12", the 12th frame,
        /// 1-based). Labels can repeat (Frame_0007 recorded twice): a position reaches every frame. -1 when not there.</summary>
        public static int FrameIndex(List<string> names, string frame)
        {
            int k;
            if (!string.IsNullOrEmpty(frame) && frame.StartsWith("#") && int.TryParse(frame.Substring(1), out k))
                return k >= 1 && k <= names.Count ? k - 1 : -1;
            return names.FindIndex(x => string.Equals(x, frame, StringComparison.OrdinalIgnoreCase));
        }

        public static string GoToFrame(AutomationElement main, string frame, ref int pos, Func<string, bool> press = null)
        {
            var names = FrameNames(main);
            int n = names.Count, target = FrameIndex(names, frame);
            if (target < 0) throw new ToolException("Frame '" + frame + "' is not in the Record/Playback filmstrip. Frames: " + string.Join(", ", names.ToArray()));
            if (press == null) press = which => PressAndWait(main, which, 15000);
            var sw = Stopwatch.StartNew();
            int presses = 0, p = pos;
            bool landed = false;
            Action<string, int> go = (which, to) =>
            {
                int from = p;
                bool seen = press(which);
                // First or Last that was not seen to run (the frame showed the image already on the display) but did reach
                // its end (the button is disabled there): count it as a move only, so the job runs on the frame by moving
                // off it and back
                bool end = string.Equals(which, "First", StringComparison.OrdinalIgnoreCase) || string.Equals(which, "Last", StringComparison.OrdinalIgnoreCase);
                // a move between two frames of the same name (one file loaded twice) shows the same picture, so nothing on
                // the display can change: the press is taken as done
                bool samePicture = !seen && from >= 0 && from < n && string.Equals(names[from], names[to], StringComparison.OrdinalIgnoreCase);
                if (!seen && !samePicture && !(end && !FilmstripEnabled(main, which)))
                    throw new ToolException("Pressed " + which + " in the Record/Playback filmstrip on the way to frame " + frame + ", but the job did not finish on the new frame in time.");
                presses++;
                p = to;
                landed = (seen || samePicture) && to == target;
            };
            if (p < 0 || p >= n)
            {
                bool fromStart = target <= (n - 1) / 2;
                // already at that end, the button is disabled and nothing runs
                if (FilmstripEnabled(main, fromStart ? "First" : "Last")) go(fromStart ? "First" : "Last", fromStart ? 0 : n - 1);
                p = fromStart ? 0 : n - 1;
            }
            while (p != target) go(p < target ? "Next" : "Previous", p < target ? p + 1 : p - 1);
            if (!landed && n > 1)
            {
                if (target < n - 1) { go("Next", target + 1); go("Previous", target); }
                else { go("Previous", target - 1); go("Next", target); }
            }
            pos = p;
            return "ran on frame " + frame + " (" + presses + " Record/Playback button press" + (presses == 1 ? "" : "es") + ", " + sw.ElapsedMilliseconds + " ms)";
        }


    }
}
