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
            /// <summary>The block as paste parts (top-left cell → CopyBufferObject). Normally one part: a 6,000-cell,
            /// 930 KB block pastes fine in one go. "WebException: NotFound" on a paste means Vision Suite rejected a
            /// cell's content (bad cell name, unsupported function form), not the size — fix the content.</summary>
            public readonly List<KeyValuePair<string, JsonObject>> Chunks = new List<KeyValuePair<string, JsonObject>>();
            public string FirstCell;        // a non-empty pasted cell, used to see the paste land
            public string EditorDir;
            public readonly List<KeyValuePair<string, JsonObject>> Extras = new List<KeyValuePair<string, JsonObject>>(); // single cells outside the block
            public Action<string> OnStep;   // progress for the user (each logged step)
            public List<Cell> BlockCells;   // every pasted cell, to find the one Vision Suite refuses (blank builds)
        }

        public sealed class ThenStep
        {
            public string Note;
            public List<KeyValuePair<string, JsonObject>> Cells;
            public int WaitMs;
            public string Frame;       // filmstrip frame to show after the cells (the job runs on it, e.g. to train a pattern)
            public string ImagePath;   // or an image file to open instead
        }

        /// <summary>Largest serialized CopyBufferObject sent in one paste. Default: everything in one paste; set
        /// ISVS_MCP_PASTE_BYTES (e.g. 100000) to split a block into row bands, which helps pin down a rejected cell.</summary>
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

        /// <summary>The paste size for a block: ISVS_MCP_PASTE_BYTES when set, row bands when the block holds an Edge AI
        /// (or ViDi EL / OneVision) tool, otherwise the whole block in one paste.</summary>
        public static int ChunkBytesFor(IEnumerable<Cell> block)
        {
            int set;
            var env = Environment.GetEnvironmentVariable("ISVS_MCP_PASTE_BYTES");
            if (env != null && int.TryParse(env, out set) && set > 1000) return set;
            return HoldsEdgeAi(block) ? EdgeAiChunkBytes : ChunkBytes;
        }

        /// <summary>True when one of the cells is an Edge AI, ViDi EL or OneVision tool.</summary>
        public static bool HoldsEdgeAi(IEnumerable<Cell> cells)
        {
            return cells != null && cells.Any(c => EdgeAiState.IsLearnedTool(c.Expression));
        }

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

        /// <summary>Checks the paste bands without Vision Suite: a block with an Edge AI tool goes in row bands of about
        /// <see cref="EdgeAiChunkBytes"/> that cover every row once and every cell once; one without goes whole.</summary>
        public static List<string> PasteSelfTest()
        {
            var fails = new List<string>();
            if (Environment.GetEnvironmentVariable("ISVS_MCP_PASTE_BYTES") != null) return fails;   // the variable decides then
            Func<bool, List<Cell>> block = edgeAi =>
            {
                var cells = new List<Cell>();
                for (int r = 0; r < 30; r++)
                    for (int c = 1; c <= 8; c++)
                        cells.Add(Cell.Create(CellAddr.Format(c, r), "'" + new string('x', 70)));
                if (edgeAi) cells[17 * 8 + 2] = Cell.Create("D17", "EdgeAIClassify($A$0,0,0,0,10,10,100,100,0,$I$7,1,70,0)");
                return cells;
            };
            var plain = block(false);
            var whole = SplitIntoChunks(plain, 1, 0, 8, 29);
            if (whole.Count != 1) fails.Add("a block without Edge AI is pasted whole (" + whole.Count + " parts)");
            var ai = block(true);
            var bands = SplitIntoChunks(ai, 1, 0, 8, 29);
            if (bands.Count < 2) fails.Add("a block with an Edge AI tool is pasted in row bands (" + bands.Count + " part)");
            int inBands = 0, nextRow = 0;
            foreach (var band in bands)
            {
                inBands += ((List<object>)band.Value["cells"]).Count;
                var range = Json.AsString(band.Value["range"]).Split(':');
                int c0, r0, c1, r1;
                CellAddr.TryParse(range[0], out c0, out r0);
                CellAddr.TryParse(range[1], out c1, out r1);
                if (r0 != nextRow || c0 != 1 || c1 != 8) fails.Add("band " + Json.AsString(band.Value["range"]) + " does not follow row " + (nextRow - 1));
                nextRow = r1 + 1;
                // a band holds whole rows up to the limit, measured on the cells as stored (a text cell's buffer also
                // carries its text as the result, so the clipboard is larger)
                long stored = ai.Where(c => c.Row >= r0 && c.Row <= r1).Sum(c => (long)Json.Write(c.Raw).Length + 1);
                if (stored > EdgeAiChunkBytes) fails.Add("band " + Json.AsString(band.Value["range"]) + " holds " + stored + " bytes of cells");
            }
            if (inBands != ai.Count || nextRow != 30) fails.Add("the bands hold " + inBands + " of " + ai.Count + " cells and end at row " + (nextRow - 1));
            if (!HoldsEdgeAi(ai) || HoldsEdgeAi(plain) || !HoldsEdgeAi(new[] { Cell.Create("A3", "ViDiELClassify($A$0,0,0,0,1,1,9,9,0,0,0,70,1)") }))
                fails.Add("Edge AI tools are recognised (EdgeAI*, ViDiEL*)");
            return fails;
        }

        /// <summary>Splits a block (all cells inside c0..c1 × r0..r1) into row bands of at most <see cref="ChunkBytesFor"/>
        /// each (a row is never split).</summary>
        public static List<KeyValuePair<string, JsonObject>> SplitIntoChunks(IList<Cell> block, int c0, int r0, int c1, int r1)
        {
            int maxBytes = ChunkBytesFor(block);
            var chunks = new List<KeyValuePair<string, JsonObject>>();
            var byRow = block.GroupBy(c => c.Row).ToDictionary(g => g.Key, g => g.ToList());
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
            var status = VisionSuiteUi.Status();
            if (status.Str("spreadsheetEditor") != "open") throw new ToolException("The Vision Suite spreadsheet editor is not open. Open the emulator or camera in Vision Suite first.");
            var notOffline = VisionSuiteUi.NotOfflineReason(status);
            if (notOffline != null) throw new ToolException(notOffline);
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
            else if (!string.IsNullOrEmpty(plan.Frame)) step(GoToFrame(main, plan.Frame, ref filmPos));

            int strayBefore = VisionSuiteUi.StrayEditsCancelled;
            Action strayNote = () =>
            {
                int n = VisionSuiteUi.StrayEditsCancelled - strayBefore;
                if (n > 0) step("Cancelled " + n + " formula edit(s) left open in the formula bar with its red X (keys typed into Vision Suite while the build had it in front)");
            };
            try
            {
                PasteAll(main, plan, step);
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
                if (stray) found = strayHint;
                // an Edge AI paste that only did not show in time (Vision Suite named nothing) was slow, not refused: the
                // search would paste halves into blank jobs for nothing and blame "cells together"
                else if (ex.Message.IndexOf("did not appear in Vision Suite", StringComparison.OrdinalIgnoreCase) >= 0 && HoldsEdgeAi(plan.BlockCells))
                    found = " The design holds an Edge AI tool, which Vision Suite creates while it pastes, and it named no refused cell: it was slow, not " +
                            "refusing. Build again (it is pasted in row bands of " + (ChunkBytesFor(plan.BlockCells) / 1000) + " KB); a smaller ISVS_MCP_PASTE_BYTES makes the bands smaller.";
                else if (plan.StartBlank && plan.BlockCells != null && plan.BlockCells.Count > 1 && IsRefusedPaste(ex.Message))
                {
                    try
                    {
                        step("Vision Suite refused the paste without naming the cell: finding it by pasting parts of the block into a blank job");
                        var bad = FindRefusedCell(main, plan, plan.BlockCells, step);
                        found = bad != null
                            ? " The refused cell is " + bad.Address + ": " + bad.Expression + " (found by pasting parts of the block into a blank job). Change that cell (read_guide 'spreadsheet-primer' lists the paste rules) and build again."
                            : " No single cell is refused on its own: the refusal comes from cells together (for example a name used twice).";
                    }
                    catch (ToolException tx) { found = " " + tx.Message; Log.Write("Refused cell search: " + tx.Message); }
                    catch (Exception bx) { Log.Write("Could not find the refused cell: " + bx.Message); }
                }
                ResetToClean(main, plan, step);
                throw new ToolException(ex.Message.Replace(" Nothing was saved.", "").Replace(" (dismissed; nothing was saved)", " (dismissed)") + (found ?? "") + " Nothing was saved.");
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
            if (plan.SaveAs != null && plan.Verify != null && File.Exists(plan.SaveAs))
            {
                previous = File.ReadAllBytes(plan.SaveAs);
                previousStamp = File.GetLastWriteTimeUtc(plan.SaveAs);
            }
            SaveJobAs(main, target, plan.SaveAs == null || plan.Overwrite, step);
            if (plan.Verify != null)
            {
                string why;
                try { why = plan.Verify(target, step); }
                catch (Exception vx) { why = "the check could not run (" + vx.Message + ")."; }
                if (why != null)
                {
                    string putBack = null;
                    bool restored = plan.SaveAs == null || PutBack(plan.SaveAs, previous, previousStamp, plan.CheckPath, out putBack);
                    if (putBack != null) step(putBack);
                    bool reset = plan.BaseJob != null || plan.StartBlank;
                    ResetToClean(main, plan, step);
                    throw new ToolException((restored ? "Verification failed, the job was NOT saved: " : "Verification failed: ") + why +
                                            (restored ? "" : " " + putBack) + (reset ? "" : " The job open in Vision Suite still has the change (not saved)."));
                }
                step("Verification passed");
            }
            if (plan.SaveAs == null) { step("Not saved (save: false); checked on the copy " + Path.GetFileName(target)); return; }
            step("Saved and signed by Vision Suite: " + plan.SaveAs);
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
                // judging by it blamed such a cell for every refusal (N12 in a speed panel)
                var probe = part.FirstOrDefault(c => c.Expression.Length > 0);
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
                return !WaitFor(LandWaitMs(part), () => !VisionSuiteUi.CellText(display, probe.Address).EndsWith("(Empty)"));
            };
            // neighbours stay together: a part is a run of cells in row order
            var current = cells.OrderBy(c => c.Row).ThenBy(c => c.Col).ToList();
            // first one plain text cell on its own: when Vision Suite refuses even that, it takes no pastes at all right
            // now and no cell of the design is to blame, so the search would only loop through blank jobs for minutes
            var text = current.FirstOrDefault(c => c.Expression.StartsWith("'"));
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

        /// <summary>How long a paste may take to show in the sheet: Vision Suite creates an Edge AI tool (its model and
        /// workspace) while it pastes, which can take far longer than plain cells, the first time after a start most.</summary>
        static int LandWaitMs(IEnumerable<Cell> cells)
        {
            return cells != null && cells.Any(c => c.Expression.IndexOf("EdgeAI", StringComparison.OrdinalIgnoreCase) >= 0) ? 45000 : 15000;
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

        private static void PasteAll(AutomationElement main, Plan plan, Action<string> step)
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
            step("Pasted " + cellsPasted + " cells in " + (plan.Chunks.Count + plan.Extras.Count) + " paste(s), " + (pasteWatch.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s");
            if (plan.FirstCell != null)
            {
                // the anchor of the last paste stays selected (and in view): selecting it again through the address box
                // moves nothing, so the box keeps the focus and the selection looked failed
                if (anchor == null || !string.Equals(CellAddr.Normalize(anchor), CellAddr.Normalize(plan.FirstCell), StringComparison.OrdinalIgnoreCase))
                {
                    try { Select(main, display, plan.FirstCell); }
                    catch (ToolException sx) { throw new ToolException("Pasted " + cellsPasted + " cells, but could not select " + plan.FirstCell + " to see the paste land: " + sx.Message); }
                }
                // the cell is looked up once (seconds for a cell far down) and read again while the paste lands
                AutomationElement first = null;
                Func<string> text = () =>
                {
                    try { if (first == null) first = VisionSuiteUi.Cell(display, plan.FirstCell); return first.Current.HelpText ?? ""; }
                    catch (ElementNotAvailableException) { first = null; return ""; }
                };
                if (!WaitFor(LandWaitMs(plan.BlockCells), () => !text().EndsWith("(Empty)")))
                    throw new ToolException("The paste did not appear in Vision Suite (cell " + plan.FirstCell + " is still empty): Vision Suite refused it.");
                step("Paste landed: " + Cell.Clip(text(), 90));
            }
        }

        // ------------------------------------------------------------------ steps

        public static void OpenJob(AutomationElement main, string path, bool mayClearCurrent, Action<string> step)
        {
            var before = Handles();
            VisionSuiteUi.Invoke(main, "Toolbar_InSightRuntime_OpenJob");
            var dlg = WaitNewDialog(before, 15000);
            if (dlg == null) throw new ToolException("Vision Suite did not show the Open Job dialog.");
            SetFileName(dlg, path);
            if (!VisionSuiteUi.PressButton(dlg, "Open")) throw new ToolException("Open button not found in the Open Job dialog.");
            step("Open Job dialog: " + path);

            var title = Path.GetFileNameWithoutExtension(path);
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 90000)
            {
                Thread.Sleep(300);
                try
                {
                var d = PendingMessage("Open");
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
            var dlg = WaitNewDialog(handles, 15000);
            if (dlg == null) throw new ToolException("Vision Suite did not show the Open Image dialog.");
            SetFileName(dlg, imagePath);
            if (!VisionSuiteUi.PressButton(dlg, "Open")) throw new ToolException("Open button not found in the Open Image dialog.");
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

        private static void SaveJobAsOnce(AutomationElement main, string path, bool overwrite, Action<string> step)
        {
            var before = Handles();
            InvokeMenuItem(main, "File", "Menu_InSightRuntime_SaveJobAs");
            // the Save As window itself, not whatever other window appears first (that one was waited on for 60 s and
            // closed, and the real Save As was left open)
            var dlg = VisionSuiteUi.WaitForDialog(15000, d => !before.Contains(d.Current.NativeWindowHandle) && d.Current.ClassName == "#32770" &&
                                                              (d.Current.Name ?? "").IndexOf("Save", StringComparison.OrdinalIgnoreCase) >= 0)
                      // its title can still be empty while it builds its controls: then the new file dialog window
                      ?? VisionSuiteUi.WaitForDialog(2000, d => !before.Contains(d.Current.NativeWindowHandle) && d.Current.ClassName == "#32770");
            if (dlg == null) throw new ToolException("Vision Suite did not show the Save Job As dialog.");
            var oldStamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            SetFileName(dlg, path);
            if (!VisionSuiteUi.PressButton(dlg, "Save")) throw new ToolException("Save button not found in the Save Job As dialog.");

            var title = Path.GetFileNameWithoutExtension(path);
            var sw = Stopwatch.StartNew();
            long lastSize = -1; int stable = 0, tick = 0;
            while (sw.ElapsedMilliseconds < 90000)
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
                    if (IsProgress(d)) continue; // "Saving Job" progress window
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
                stable = size > 0 && size == lastSize ? stable + 1 : 0;
                lastSize = size;
                if (stable < 3) continue;
                try { JobArchive.Load(path); } catch (Exception) { stable = 0; continue; }
                var cur = CurrentJobTitle(main);
                if (cur == null || cur.StartsWith(title + "@", StringComparison.OrdinalIgnoreCase) || sw.ElapsedMilliseconds > 20000) { _openJobFile = Path.GetFullPath(path); return; }
            }
            throw new ToolException("Timed out waiting for Vision Suite to save " + Path.GetFileName(path) + ".");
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
            return dialog.FindFirst(TreeScope.Descendants, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                new OrCondition(new PropertyCondition(AutomationElement.AutomationIdProperty, "1148"),
                                new PropertyCondition(AutomationElement.AutomationIdProperty, "1001"),
                                new PropertyCondition(AutomationElement.NameProperty, "File name:"))));
        }

        private static void SetFileName(AutomationElement fileDialog, string path)
        {
            // the file dialog builds its controls after its window appears (its title can still be empty then), so the
            // File name box is looked for over several seconds rather than once; a folder of large images in the "Large
            // icons" view (the folder it opens in is the last one loaded) keeps it busy drawing thumbnails for up to a minute
            object p = null;
            var sw = Stopwatch.StartNew();
            long lastDeep = 0;
            while (true)
            {
                try
                {
                    // the whole tree only now and then, when the path has found nothing for a while
                    bool deep = sw.ElapsedMilliseconds - lastDeep > 10000;
                    if (deep) lastDeep = sw.ElapsedMilliseconds;
                    var edit = FileNameBox(fileDialog, deep);
                    if (edit != null && edit.TryGetCurrentPattern(ValuePattern.Pattern, out p)) break;
                }
                catch (ElementNotAvailableException) { }
                p = null;
                if (sw.ElapsedMilliseconds > 60000) break;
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
        }

        /// <summary>
        /// Closes a dialog the connector opened and could not use, and checks that it has gone: Cancel, then the window's
        /// own Close, then WM_CLOSE. A dialog left open blocks the next Open Image or Save Job As (and a person had to
        /// close it by hand).
        /// </summary>
        /// <summary>Cancels a file dialog the connector opened; false when it is still open.</summary>
        private static bool CloseDialog(AutomationElement d)
        {
            int handle = 0;
            try { handle = d.Current.NativeWindowHandle; } catch (Exception) { }
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    if (attempt < 3) VisionSuiteUi.Cancel(d);
                    else if (handle != 0) VisionSuiteUi.PostClose(new IntPtr(handle));
                }
                catch (Exception) { }
                Thread.Sleep(500);
                if (handle != 0 && !Handles().Contains(handle)) return true;
            }
            Log.Write("A file dialog the connector opened did not close (window " + handle + ").");
            return false;
        }

        /// <summary>Dismisses an unexpected dialog with the least destructive button available.</summary>
        private static void PressSafest(AutomationElement d)
        {
            if (!VisionSuiteUi.PressButton(d, "Cancel", "No", "OK", "Close")) VisionSuiteUi.Cancel(d);
        }

        private static List<int> Handles()
        {
            var list = new List<int>();
            foreach (var d in VisionSuiteUi.Dialogs())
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
        /// are looked at before it; a file dialog on its own is just closing and is skipped.
        /// </summary>
        private static AutomationElement PendingMessage(string fileButton)
        {
            foreach (var d in VisionSuiteUi.Dialogs())
            {
                bool fileDialog = d.Current.ClassName == "#32770" && VisionSuiteUi.FindButton(d, fileButton) != null && VisionSuiteUi.FindButton(d, "Cancel") != null;
                if (!fileDialog) return d;
                // Windows' "... already exists. Do you want to replace it?" shows inside the file dialog, as a window of its
                // own: its Yes is found without walking the dialog's items view (that walk crawls in OneDrive folders)
                if (VisionSuiteUi.FindButton(d, false, "Yes") != null) return d;
            }
            return null;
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
        /// engineer plays test images back in Vision Suite (Play, Loop, Next). Returns the frame labels afterwards.
        /// </summary>
        public static List<string> LoadFilmstripFolder(AutomationElement main, string folder, Action<string> step)
        {
            var panel = VisionSuiteUi.Locate(main, "FilmstripPanel", required: false);
            if (panel == null) throw new ToolException("The Record/Playback panel is not shown in Vision Suite (open it from the View menu), so the filmstrip cannot be loaded.");
            var button = panel.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "FilmstripActionsControl_OpenDirectory"));
            object ip;
            if (button == null || !button.TryGetCurrentPattern(InvokePattern.Pattern, out ip)) throw new ToolException("The Record/Playback open-folder button was not found.");
            var framesBefore = FrameNames(main);
            var before = Handles();
            VisionSuiteUi.BringToFront(main);
            ((InvokePattern)ip).Invoke();
            var dlg = WaitNewDialog(before, 15000);
            if (dlg == null) throw new ToolException("Vision Suite did not show the Record/Playback folder dialog.");
            // The modern folder picker has a "Folder:" box and a "Select Folder" button; the classic one may have a path box too.
            AutomationElement edit = null;
            foreach (AutomationElement e in dlg.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)))
            {
                string id, name;
                try { id = e.Current.AutomationId; name = e.Current.Name ?? ""; } catch (ElementNotAvailableException) { continue; }
                if (id == "1152" || id == "1148" || id == "1001" || id == "14148" || name.StartsWith("Folder", StringComparison.OrdinalIgnoreCase) || name.StartsWith("File name", StringComparison.OrdinalIgnoreCase)) { edit = e; break; }
            }
            object vp;
            if (edit == null || !edit.TryGetCurrentPattern(ValuePattern.Pattern, out vp))
            {
                VisionSuiteUi.Cancel(dlg);
                throw new ToolException("The Record/Playback folder dialog has no path box to fill in. Load the folder by hand (Record/Playback > open folder): " + folder);
            }
            ((ValuePattern)vp).SetValue(folder);
            Thread.Sleep(250);
            if (!VisionSuiteUi.PressButton(dlg, "Select Folder", "OK", "Open"))
            {
                VisionSuiteUi.Cancel(dlg);
                throw new ToolException("No Select Folder / OK button in the Record/Playback folder dialog.");
            }
            step("Loading " + folder + " into the Record/Playback filmstrip");
            var sw = Stopwatch.StartNew();
            List<string> frames = framesBefore;
            while (sw.ElapsedMilliseconds < 45000)
            {
                Thread.Sleep(700);
                VisionSuiteUi.ForgetElements();
                var d = VisionSuiteUi.Dialogs().FirstOrDefault(x => { try { return !before.Contains(x.Current.NativeWindowHandle) && !IsProgress(x); } catch (ElementNotAvailableException) { return false; } });
                if (d != null)
                {
                    string text;
                    try { text = (d.Current.Name ?? "") + ": " + VisionSuiteUi.DialogText(d); } catch (ElementNotAvailableException) { continue; }
                    if (VisionSuiteUi.FindButton(d, "Select Folder") != null) continue;   // the picker is still closing
                    PressSafest(d);
                    throw new ToolException("Vision Suite said while loading the filmstrip: " + text);
                }
                try { frames = FrameNames(main); } catch (Exception) { continue; }
                if (frames.Count > 0 && !frames.SequenceEqual(framesBefore) && sw.ElapsedMilliseconds > 2000) break;
            }
            if (frames.Count == 0) throw new ToolException("The filmstrip is still empty after loading " + folder + ".");
            step("Filmstrip: " + frames.Count + " frame(s) (" + frames.First() + " .. " + frames.Last() + ")");
            return frames;
        }

        /// <summary>Labels of the frames in the Record/Playback filmstrip, in order.</summary>
        public static List<string> FrameNames(AutomationElement main)
        {
            var list = VisionSuiteUi.Locate(main, "ListViewEx");
            var names = new List<string>();
            foreach (AutomationElement it in list.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "ListViewItemEx")))
            {
                // a recorded frame shows its counter ("0012"); a frame loaded from a folder has none and shows its file
                // name without the extension ("demo_01_good")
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
        /// Each file's frame position ("#3") in a filmstrip loaded from a folder of those files, in the order of
        /// <paramref name="files"/>: folder frames are labelled with the file name without its extension, and the
        /// filmstrip's order need not be the files' order. Null when a file has no frame of its own (a run then opens the
        /// files one by one instead of showing one image under another's name).
        /// </summary>
        public static List<string> PositionsOfFiles(List<string> labels, List<string> files)
        {
            var used = new bool[labels.Count];
            var positions = new List<string>();
            foreach (var f in files)
            {
                var stem = Path.GetFileNameWithoutExtension(f);
                int i = -1;
                for (int k = 0; k < labels.Count && i < 0; k++)
                    if (!used[k] && (string.Equals(labels[k], stem, StringComparison.OrdinalIgnoreCase) || string.Equals(labels[k], Path.GetFileName(f), StringComparison.OrdinalIgnoreCase))) i = k;
                if (i < 0) return null;
                used[i] = true;
                positions.Add("#" + (i + 1));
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
                bool seen = press(which);
                // First or Last that was not seen to run (the frame showed the image already on the display) but did reach
                // its end (the button is disabled there): count it as a move only, so the job runs on the frame by moving
                // off it and back
                bool end = string.Equals(which, "First", StringComparison.OrdinalIgnoreCase) || string.Equals(which, "Last", StringComparison.OrdinalIgnoreCase);
                if (!seen && !(end && !FilmstripEnabled(main, which)))
                    throw new ToolException("Pressed " + which + " in the Record/Playback filmstrip on the way to frame " + frame + ", but the job did not finish on the new frame in time.");
                presses++;
                p = to;
                landed = seen && to == target;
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
