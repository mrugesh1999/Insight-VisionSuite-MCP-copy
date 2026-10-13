using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace IsvsMcp
{
    /// <summary>
    /// Drives the running In-Sight Vision Suite window through Windows UI Automation — the same
    /// accessibility interface screen readers use. Every control used here has a stable AutomationId
    /// (e.g. SpreadsheetEditor_PasteToolBarButton) and spreadsheet cells are exposed by address (B1).
    /// Nothing is injected into Vision Suite; actions are the same clicks a user would make.
    /// </summary>
    public static class VisionSuiteUi
    {
        [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int L, T, R, B; }

        private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr lParam);

        private static List<IntPtr> ChildWindows(IntPtr parent)
        {
            var list = new List<IntPtr>();
            EnumChildWindows(parent, (h, l) => { list.Add(h); return true; }, IntPtr.Zero);
            return list;
        }

        public const string MainWindowId = "CognexDesigner_MainWindow";

        public static AutomationElement MainWindow()
        {
            var main = AutomationElement.RootElement.FindFirst(TreeScope.Children,
                new PropertyCondition(AutomationElement.AutomationIdProperty, MainWindowId));
            if (main == null) throw new ToolException("In-Sight Vision Suite is not open. Start Vision Suite and connect the spreadsheet editor to the camera or emulator.");
            return main;
        }

        // ------------------------------------------------------------------ fast element lookup
        //
        // Every UI Automation call is a cross-process round trip served by Vision Suite's UI thread, and the
        // In-Sight display exposes one element per spreadsheet cell (26 x 600 ≈ 15,600). A plain
        // FindFirst/FindAll(TreeScope.Descendants) from the window walks all of them — tens of seconds, and it
        // stalls Vision Suite while it runs. So lookups here walk breadth-first from the spreadsheet editor's
        // root, one batched call per container (children + their ids fetched together), never descend into
        // the large containers below unless asked, and remember what they found.

        /// <summary>Containers that are never searched inside unless they are the target's explicit scope:
        /// the cell grid, the function library tree, the snippet tree and the filmstrip list.</summary>
        private static readonly HashSet<string> HeavyContainers = new HashSet<string>(StringComparer.Ordinal)
        {
            "CvsInSightDisplay", "FunctionTreeListing", "SnippetTreeListing", "ListViewEx"
        };

        private static readonly Dictionary<string, AutomationElement> Found = new Dictionary<string, AutomationElement>(StringComparer.Ordinal);
        private static int _foundForWindow;

        /// <summary>Forgets cached elements (e.g. after a different job was opened).</summary>
        public static void ForgetElements() { lock (Found) Found.Clear(); }

        private static bool Alive(AutomationElement e)
        {
            try { return e != null && e.Current.ProcessId != 0; }
            catch (ElementNotAvailableException) { return false; }
        }

        /// <summary>The spreadsheet editor's root element: the menus, toolbars, status bar, docked panels and
        /// display all live under it. Reached through two Children steps from the main window.</summary>
        public static AutomationElement EditorRoot(AutomationElement main)
        {
            return Locate(main, "Root", required: true, scope: null);
        }

        /// <summary>Finds a control by AutomationId (or, with byClass, by class name) without walking the cell grid.</summary>
        public static AutomationElement Locate(AutomationElement main, string key, bool required = true, AutomationElement scope = null, bool byClass = false)
        {
            var cacheKey = (byClass ? "class:" : "id:") + key + (scope == null ? "" : "@" + scope.GetHashCode());
            lock (Found)
            {
                if (_foundForWindow != main.Current.NativeWindowHandle) { Found.Clear(); _foundForWindow = main.Current.NativeWindowHandle; }
                AutomationElement hit;
                if (Found.TryGetValue(cacheKey, out hit) && Alive(hit)) return hit;
            }
            AutomationElement start = scope;
            string[] route;
            if (start == null && Routes.TryGetValue((byClass ? "class:" : "") + key, out route))
            {
                // Known control: follow its exact parent->child chain (one small call per level).
                var from = route[0].StartsWith("@") ? Locate(main, route[0].Substring(1).Replace("class:", ""), required, null, route[0].StartsWith("@class:")) : EditorRoot(main);
                var hitRoute = from == null ? null : Walk(from, route, route[0].StartsWith("@") ? 1 : 0);
                if (hitRoute != null) { lock (Found) Found[cacheKey] = hitRoute; return hitRoute; }
            }
            if (start == null)
            {
                if (key == "Root" && !byClass)
                {
                    // main -> SpreadsheetEditor (sometimes wrapped in an HwndHost pane) -> Root
                    var editor = main.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "SpreadsheetEditor"));
                    if (editor == null)
                    {
                        var host = main.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "HwndHost"));
                        if (host != null) editor = host.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "SpreadsheetEditor"));
                    }
                    var root = editor == null ? null : editor.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "Root"));
                    if (root == null && required) throw new ToolException("The Vision Suite spreadsheet editor is not open. Open the emulator or camera in Vision Suite first.");
                    if (root != null) lock (Found) Found[cacheKey] = root;
                    return root;
                }
                start = EditorRoot(main);
            }
            var e = BreadthFirst(start, key, byClass, 4000);
            if (e == null && required) throw new ToolException("Vision Suite control '" + key + "' not found. Is the spreadsheet editor open (connected to a device/emulator) and visible?");
            if (e != null) lock (Found) Found[cacheKey] = e;
            return e;
        }

        /// <summary>
        /// Parent->child chains (below the editor root) to the controls the tools use, taken from Vision Suite
        /// 3.1 / In-Sight 26.x. Each step is an AutomationId or "class:Name"; "@key" starts from another located
        /// control. If a chain no longer matches (other Vision Suite version), the breadth-first search is used.
        /// </summary>
        private static readonly Dictionary<string, string[]> Routes = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "SpreadsheetEditor_StatusBar", new[] { "SpreadsheetEditor_StatusBar" } },
            { "RuntimeMenuBar", new[] { "RuntimeMenuBar" } },
            { "Toolbar_InSightRuntime_OpenJob", new[] { "InSightRuntimeJob", "Toolbar_InSightRuntime_OpenJob" } },
            { "Toolbar_InSightRuntime_SaveJob", new[] { "InSightRuntimeJob", "Toolbar_InSightRuntime_SaveJob" } },
            { "Toolbar_InSightRuntime_Trigger", new[] { "RuntimeActionsToolbar", "Toolbar_InSightRuntime_Trigger" } },
            { "class:SpreadsheetEditorDisplay", new[] { "DockingManager", "LayoutDocumentPaneControl", "LayoutDocumentControl", "class:SpreadsheetEditorDisplay" } },
            { "SpreadsheetEditor_PasteToolBarButton", new[] { "@class:SpreadsheetEditorDisplay", "SpreadsheetEditor_EditToolBar", "SpreadsheetEditor_PasteToolBarButton" } },
            { "SpreadsheetEditor_OpenImageToolBarButton", new[] { "@class:SpreadsheetEditorDisplay", "SpreadsheetEditor_EditToolBar", "SpreadsheetEditor_OpenImageToolBarButton" } },
            { "PART_EditableTextBox", new[] { "@class:SpreadsheetEditorDisplay", "SpreadsheetEditor_ExprToolBar", "SpreadsheetEditor_ExprToolBar_CellName", "PART_EditableTextBox" } },
            { "SpreadsheetEditor_ZoomToFitToolBarToggleButton", new[] { "@class:SpreadsheetEditorDisplay", "SpreadsheetEditor_ImageToolBar", "SpreadsheetEditor_ZoomToFitToolBarToggleButton" } },
            { "SpreadsheetEditor_ShowGridToolBarToggleButton", new[] { "@class:SpreadsheetEditorDisplay", "SpreadsheetEditor_ImageToolBar", "SpreadsheetEditor_ShowGridToolBarToggleButton" } },
            { "CvsInSightDisplay", new[] { "@class:SpreadsheetEditorDisplay", "WpfDisplay", "SpreadsheetEditor_WindowsFormsHost", "CvsInSightDisplay" } },
            { "FilmstripPanel", new[] { "DockingManager", "LayoutAnchorablePaneControl", "LayoutAnchorableControl", "FilmstripPanel" } },
            { "ListViewEx", new[] { "@FilmstripPanel", "FilmstripPanelControl_FilmstripControl", "ListViewEx" } },
            { "FilmstripActionsControl_PLayNext", new[] { "@FilmstripPanel", "FilmstripPanelControl_ActionsControl", "class:ScrollViewer", "FilmstripActionsControl_PLayNext" } },
            { "FilmstripActionsControl_PlayFirst", new[] { "@FilmstripPanel", "FilmstripPanelControl_ActionsControl", "class:ScrollViewer", "FilmstripActionsControl_PlayFirst" } },
            { "FilmstripActionsControl_PlayPrevious", new[] { "@FilmstripPanel", "FilmstripPanelControl_ActionsControl", "class:ScrollViewer", "FilmstripActionsControl_PlayPrevious" } },
            { "FilmstripActionsControl_PlayLast", new[] { "@FilmstripPanel", "FilmstripPanelControl_ActionsControl", "class:ScrollViewer", "FilmstripActionsControl_PlayLast" } },
        };

        private static AutomationElement Walk(AutomationElement from, string[] steps, int i)
        {
            if (i == steps.Length) return from;
            var s = steps[i];
            Condition cond = s.StartsWith("class:")
                ? (Condition)new PropertyCondition(AutomationElement.ClassNameProperty, s.Substring(6))
                : new PropertyCondition(AutomationElement.AutomationIdProperty, s);
            AutomationElementCollection matches;
            try { matches = from.FindAll(TreeScope.Children, cond); }
            catch (ElementNotAvailableException) { return null; }
            foreach (AutomationElement m in matches)   // ids are not always unique (two docked panes share one)
            {
                var r = Walk(m, steps, i + 1);
                if (r != null) return r;
            }
            return null;
        }

        private static AutomationElement BreadthFirst(AutomationElement start, string key, bool byClass, int maxNodes)
        {
            var cr = new CacheRequest { TreeScope = TreeScope.Element };
            cr.Add(AutomationElement.AutomationIdProperty);
            cr.Add(AutomationElement.ClassNameProperty);
            var queue = new Queue<AutomationElement>();
            queue.Enqueue(start);
            int visited = 0;
            while (queue.Count > 0 && visited < maxNodes)
            {
                var parent = queue.Dequeue();
                AutomationElementCollection kids;
                try { using (cr.Activate()) kids = parent.FindAll(TreeScope.Children, Condition.TrueCondition); }
                catch (ElementNotAvailableException) { continue; }
                foreach (AutomationElement k in kids)
                {
                    visited++;
                    string id, cls;
                    try { id = k.Cached.AutomationId ?? ""; cls = k.Cached.ClassName ?? ""; }
                    catch (ElementNotAvailableException) { continue; }
                    if (byClass ? cls == key : id == key) return k;
                    if (!HeavyContainers.Contains(id)) queue.Enqueue(k);
                }
            }
            return null;
        }

        /// <summary>Back-compat name: finds a control by AutomationId using the fast lookup.</summary>
        public static AutomationElement ById(AutomationElement main, string id, bool required = true)
        {
            return Locate(main, id, required);
        }

        public static AutomationElement Display(AutomationElement main)
        {
            return Locate(main, "CvsInSightDisplay");
        }

        public static AutomationElement Cell(AutomationElement display, string address)
        {
            var a = CellAddr.Normalize(address);
            var e = display.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, a));
            if (e == null) throw new ToolException("Cell " + a + " is not exposed by the In-Sight display.");
            return e;
        }

        public static void BringToFront(AutomationElement main)
        {
            var h = new IntPtr(main.Current.NativeWindowHandle);
            if (h == IntPtr.Zero) return;
            if (IsIconic(h)) ShowWindow(h, 9); // SW_RESTORE
            SetForegroundWindow(h);
        }

        public static void SelectCell(AutomationElement display, string address)
        {
            var cell = Cell(display, address);
            object p;
            if (!cell.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) throw new ToolException("Cell " + address + " cannot be selected via UI Automation.");
            ((SelectionItemPattern)p).Select();
            Thread.Sleep(150);
        }

        [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        /// <summary>
        /// Selects any cell instantly through the cell-address box of the formula bar (type "B300", Enter) —
        /// the same as a user would. Selecting through the grid's own accessibility tree is linear in the cell
        /// index (seconds for rows far down the sheet).
        /// </summary>
        public static void GoToCell(AutomationElement main, string address)
        {
            var a = CellAddr.Normalize(address);
            var box = Locate(main, "PART_EditableTextBox");
            object p;
            if (!box.TryGetCurrentPattern(ValuePattern.Pattern, out p)) throw new ToolException("The cell-address box of the formula bar cannot be set via UI Automation.");
            var vp = (ValuePattern)p;
            WaitForIdle(box, 20000);   // after a big paste Vision Suite is busy for a while; typing then is lost
            for (int attempt = 0; attempt < 3; attempt++)
            {
                BringToFront(main);
                box.SetFocus();
                vp.SetValue(a);
                Thread.Sleep(60);
                keybd_event(0x0D, 0, 0, UIntPtr.Zero);          // Enter
                keybd_event(0x0D, 0, 2, UIntPtr.Zero);          // key up
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 6000)
                {
                    Thread.Sleep(80);
                    // After navigation the box shows the selected cell's address — or its name, if it has one.
                    var shown = vp.Current.Value ?? "";
                    int c, r;
                    // Only once focus has left the box did Vision Suite act on the Enter (the typed text alone proves nothing).
                    if (box.Current.HasKeyboardFocus) continue;
                    if (string.Equals(shown, a, StringComparison.OrdinalIgnoreCase)) return;
                    if (shown.Length > 0 && !CellAddr.TryParse(shown, out c, out r)) return;
                }
            }
            var left = vp.Current.Value;
            keybd_event(0x1B, 0, 0, UIntPtr.Zero); keybd_event(0x1B, 0, 2, UIntPtr.Zero); // Esc: leave the address box untouched
            throw new ToolException("Could not move to cell " + a + " through the formula bar's address box (it shows '" + left + "'). Nothing was pasted.");
        }

        /// <summary>
        /// Pastes the clipboard at the selected cell with the toolbar's Paste button. Vision Suite disables its
        /// commands while it is busy (loading a job, applying the previous paste), so wait for the button rather
        /// than sending keys a busy window would drop.
        /// </summary>
        public static void PasteAtSelection(AutomationElement main, int timeoutMs = 60000)
        {
            var btn = Locate(main, "SpreadsheetEditor_PasteToolBarButton");
            if (!WaitUntil(timeoutMs, () => PasteReady(main)))
                throw new ToolException("Vision Suite's Paste button stayed disabled for " + (timeoutMs / 1000) + " s (still busy, or no cell selected). Nothing more was pasted.");
            object p;
            if (!btn.TryGetCurrentPattern(InvokePattern.Pattern, out p)) throw new ToolException("The Paste button cannot be clicked via UI Automation.");
            ((InvokePattern)p).Invoke();
        }

        /// <summary>True when Vision Suite would accept a paste now (it is idle and a cell is selected).</summary>
        public static bool PasteReady(AutomationElement main)
        {
            try { return Locate(main, "SpreadsheetEditor_PasteToolBarButton").Current.IsEnabled; }
            catch (ElementNotAvailableException) { return false; }
        }

        /// <summary>
        /// Waits until Vision Suite's UI thread is responsive: UI Automation reads are served by that thread, so
        /// while it is busy (applying a paste, redrawing) a trivial property read takes long. Idle = two quick reads.
        /// </summary>
        public static void WaitForIdle(AutomationElement anyElement, int timeoutMs)
        {
            var total = Stopwatch.StartNew();
            int quick = 0;
            while (total.ElapsedMilliseconds < timeoutMs && quick < 2)
            {
                var sw = Stopwatch.StartNew();
                try { var _ = anyElement.Current.IsEnabled; } catch (ElementNotAvailableException) { return; }
                quick = sw.ElapsedMilliseconds < 40 ? quick + 1 : 0;
                Thread.Sleep(quick == 0 ? 150 : 40);
            }
        }

        private static bool WaitUntil(int timeoutMs, Func<bool> cond)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs) { if (cond()) return true; Thread.Sleep(60); }
            return cond();
        }

        public static string CellText(AutomationElement display, string address)
        {
            return Cell(display, address).Current.HelpText;
        }

        public static void Invoke(AutomationElement scope, string id)
        {
            var e = ById(scope, id);
            if (!e.Current.IsEnabled) throw new ToolException("Vision Suite button '" + id + "' is disabled right now (is the sensor Online? Editing needs Offline).");
            object p;
            if (!e.TryGetCurrentPattern(InvokePattern.Pattern, out p)) throw new ToolException("Vision Suite control '" + id + "' cannot be clicked via UI Automation.");
            ((InvokePattern)p).Invoke();
        }

        /// <summary>Status line items and run mode from the spreadsheet editor.</summary>
        public static JsonObject Status()
        {
            var o = new JsonObject();
            AutomationElement main;
            try { main = MainWindow(); }
            catch (ToolException ex) { o["visionSuite"] = "not running"; o["message"] = ex.Message; return o; }
            o["visionSuite"] = "running";
            o["window"] = main.Current.Name;
            var root = Locate(main, "Root", required: false);
            o["spreadsheetEditor"] = root != null ? "open" : "not open (open a device/emulator in the spreadsheet editor)";
            if (root == null) return o;
            // The status bar is a small subtree, so searching inside it is cheap.
            var status = Locate(main, "SpreadsheetEditor_StatusBar", required: false);
            if (status != null)
            {
                var mode = status.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "RuntimeModeStatus"));
                if (mode != null) o["runMode"] = mode.Current.Name;
                var texts = status.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))
                    .Cast<AutomationElement>().Select(t => t.Current.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
                o["statusBar"] = texts.Cast<object>().ToList();
            }
            var sheetTab = Locate(main, "SpreadsheetEditorDisplay", required: false, byClass: true);
            if (sheetTab != null) o["sheet"] = sheetTab.Current.AutomationId.Replace("SpreadsheetEditor_", "");
            return o;
        }

        /// <summary>Captures what Vision Suite shows. part: "image" (In-Sight image + graphics),
        /// "sheet" (spreadsheet grid), "display" (both) or "window" (whole Vision Suite window).</summary>
        public static Bitmap Capture(string part)
        {
            return Capture(part, true);
        }

        /// <summary><paramref name="toggleGrid"/> false: in the overlay view the image comes with the grid drawn over it
        /// instead of hiding the grid for a moment (two clicks).</summary>
        public static Bitmap Capture(string part, bool toggleGrid)
        {
            var main = MainWindow();
            // A minimised window paints nothing (all black): show it again without taking the keyboard focus.
            var mainH = new IntPtr(main.Current.NativeWindowHandle);
            if (mainH != IntPtr.Zero && IsIconic(mainH)) { ShowWindow(mainH, 4 /* SW_SHOWNOACTIVATE */); Thread.Sleep(700); }
            AutomationElement target = part == "window" ? main : Display(main);
            var hwnd = new IntPtr(target.Current.NativeWindowHandle);
            if (hwnd == IntPtr.Zero) throw new ToolException("Could not get a window handle for the In-Sight display.");
            RECT r;
            GetWindowRect(hwnd, out r);
            int w = r.R - r.L, h = r.B - r.T;
            if (w <= 0 || h <= 0) throw new ToolException("Vision Suite window is minimised or hidden.");
            var full = Grab(main, hwnd, w, h);
            if (part == "display" || part == "window") return full;

            // The display shows the image and the grid side by side (split view), the grid over the image (overlay
            // view), or the image alone (grid hidden, Shift+F6).
            TogglePattern grid = null;
            try
            {
                var gb = Locate(main, "SpreadsheetEditor_ShowGridToolBarToggleButton", required: false);
                object tp;
                if (gb != null && gb.TryGetCurrentPattern(TogglePattern.Pattern, out tp)) grid = (TogglePattern)tp;
            }
            catch (ElementNotAvailableException) { }
            if (grid != null && grid.Current.ToggleState == ToggleState.Off) return full;   // image only

            // Split the display: image pane on the left, spreadsheet on the right. Older builds expose the splitter and
            // the image scroll bar as child windows (cvsSplitter, hScrollBarImage); otherwise the sheet's left edge is
            // found from its first visible cell, and the bottom from the horizontal scroll bar. Win32 and single-cell
            // lookups avoid scanning the display's ~15,600 cell elements.
            int splitX = -1, bottom = h;
            foreach (var child in ChildWindows(hwnd))
            {
                RECT cr;
                if (!GetWindowRect(child, out cr)) continue;
                int cw = cr.R - cr.L, ch = cr.B - cr.T;
                string id = "";
                try { id = AutomationElement.FromHandle(child).Current.AutomationId; } catch (Exception) { }
                if (id == "cvsSplitter") { if (cw > 0 && cr.L - r.L >= 64) splitX = cr.L - r.L; }   // collapsed (0 wide) in the overlay view
                else if (id == "hScrollBarImage") bottom = cr.T - r.T;
                else if (ch > 0 && ch < 40 && cw > w / 2 && cr.B - r.T >= h - 4) bottom = Math.Min(bottom, cr.T - r.T);
            }
            if (splitX < 0) splitX = SheetLeftEdge(full, bottom);
            if (Environment.GetEnvironmentVariable("ISVS_MCP_DEBUG") == "1") Log.Write("capture " + part + ": display " + w + "x" + h + ", split " + splitX + ", bottom " + bottom + ", grid " + (grid == null ? "?" : grid.Current.ToggleState.ToString()));
            if (splitX < 0)
            {
                // overlay view: the grid is drawn over the image. For the image, hide the grid for a moment.
                if (part != "image" || grid == null || !toggleGrid) return full;
                try { grid.Toggle(); }
                catch (ElementNotEnabledException) { return full; }   // the toolbar is disabled for a moment after a job opens
                catch (InvalidOperationException) { return full; }
                full.Dispose();
                try { Thread.Sleep(600); full = Grab(main, hwnd, w, h); }
                finally { try { grid.Toggle(); } catch (ElementNotAvailableException) { } catch (ElementNotEnabledException) { } catch (InvalidOperationException) { } }
                splitX = w;
            }
            var rect = part == "image" ? new Rectangle(0, 0, Math.Max(1, splitX), Math.Max(1, bottom)) : new Rectangle(splitX, 0, Math.Max(1, w - splitX), h);
            if (part == "image") rect = TrimMargins(full, rect);
            var crop = full.Clone(rect, full.PixelFormat);
            full.Dispose();
            return crop;
        }

        private static Bitmap Grab(AutomationElement main, IntPtr hwnd, int w, int h)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    var hdc = g.GetHdc();
                    try { PrintWindow(hwnd, hdc, 2); } // PW_RENDERFULLCONTENT
                    finally { g.ReleaseHdc(hdc); }
                }
                if (!AllBlack(bmp)) break;
                BringToFront(main);   // some drivers only paint a visible window
                Thread.Sleep(700);
            }
            return bmp;
        }

        /// <summary>
        /// Shows the image without the spreadsheet grid for a whole run, as an engineer watching the filmstrip would,
        /// and puts the grid back afterwards. Without it every screenshot in the overlay view hides and shows the grid
        /// again (two clicks per image).
        /// </summary>
        public static IDisposable ImageOnlyView()
        {
            TogglePattern grid = null;
            try
            {
                var gb = Locate(MainWindow(), "SpreadsheetEditor_ShowGridToolBarToggleButton", required: false);
                object tp;
                if (gb != null && gb.TryGetCurrentPattern(TogglePattern.Pattern, out tp)) grid = (TogglePattern)tp;
                if (grid != null && grid.Current.ToggleState == ToggleState.On)
                {
                    // right after a job opens the toolbar is disabled for a moment
                    for (int t0 = Environment.TickCount; !gb.Current.IsEnabled && Environment.TickCount - t0 < 3000; ) Thread.Sleep(200);
                    grid.Toggle();
                    Thread.Sleep(400);
                }
                else grid = null;   // already image only, or no toggle: nothing to restore
            }
            catch (ElementNotAvailableException) { grid = null; }
            catch (ElementNotEnabledException) { grid = null; }   // still disabled: screenshots fall back to hiding it per look
            catch (InvalidOperationException) { grid = null; }
            return new Restore(grid);
        }

        private sealed class Restore : IDisposable
        {
            private TogglePattern _grid;
            public Restore(TogglePattern grid) { _grid = grid; }
            public void Dispose()
            {
                var g = _grid;
                _grid = null;
                if (g == null) return;
                try { if (g.Current.ToggleState == ToggleState.Off) g.Toggle(); }
                catch (ElementNotAvailableException) { }
                catch (ElementNotEnabledException) { }
                catch (InvalidOperationException) { }
            }
        }

        /// <summary>A quick hash of every 9th pixel (direct bitmap access, not GetPixel), to tell whether the screen changed.</summary>
        public static long Fingerprint(Bitmap bmp)
        {
            var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                var px = new byte[data.Stride * bmp.Height];
                Marshal.Copy(data.Scan0, px, 0, px.Length);
                long h = 17;
                for (int y = 3; y < bmp.Height; y += 9)
                    for (int x = 3, i = y * data.Stride + 9; x < bmp.Width; x += 9, i += 27)
                        h = unchecked(h * 31 + ((px[i + 2] << 16) | (px[i + 1] << 8) | px[i]));
                return h;
            }
            finally { bmp.UnlockBits(data); }
        }

        /// <summary>The image pane (image + graphics). Right after a job opens the pane can be collapsed for a moment;
        /// then the whole display is returned instead of a 1-pixel strip, so screenshots and change detection still work.</summary>
        public static Bitmap CaptureImagePane(bool toggleGrid = true)
        {
            var bmp = Capture("image", toggleGrid);
            if (bmp.Width >= 64 && bmp.Height >= 64) return bmp;
            bmp.Dispose();
            return Capture("display");
        }

        /// <summary>Drops the plain grey / black margins around the image (the pane is wider than the image).</summary>
        private static Rectangle TrimMargins(Bitmap b, Rectangle area)
        {
            var data = b.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int w = area.Width, h = area.Height, stride = data.Stride;
                var px = new byte[stride * h];
                Marshal.Copy(data.Scan0, px, 0, px.Length);
                // the margin colour is whatever fills the four corners
                Func<int, int, int> at = (x, y) => { int i = y * stride + x * 3; return (px[i + 2] << 16) | (px[i + 1] << 8) | px[i]; };
                var margin = new HashSet<int> { at(0, 0), at(w - 1, 0), at(0, h - 1), at(w - 1, h - 1), 0 };
                Func<int, int, bool> content = (x, y) => !margin.Contains(at(x, y));
                int left = 0, right = w - 1, top = 0, bottomRow = h - 1;
                Func<int, bool> colHas = x => { for (int y = 0; y < h; y += 2) if (content(x, y)) return true; return false; };
                Func<int, bool> rowHas = y => { for (int x = 0; x < w; x += 2) if (content(x, y)) return true; return false; };
                while (left < right && !colHas(left)) left++;
                while (right > left && !colHas(right)) right--;
                while (top < bottomRow && !rowHas(top)) top++;
                while (bottomRow > top && !rowHas(bottomRow)) bottomRow--;
                if (right - left < 64 || bottomRow - top < 64) return area;
                return new Rectangle(area.X + left, area.Y + top, right - left + 1, bottomRow - top + 1);
            }
            finally { b.UnlockBits(data); }
        }

        private static bool AllBlack(Bitmap b)
        {
            for (int y = 2; y < b.Height; y += Math.Max(1, b.Height / 17))
                for (int x = 2; x < b.Width; x += Math.Max(1, b.Width / 23))
                {
                    var c = b.GetPixel(x, y);
                    if (c.R + c.G + c.B > 30) return false;
                }
            return true;
        }

        /// <summary>
        /// Where the spreadsheet starts in a display capture: its column-header strip along the top is light grey,
        /// the image pane next to it is dark. Scans that strip from the right until it turns dark. Returns -1 if unsure.
        /// </summary>
        private static int SheetLeftEdge(Bitmap full, int bottom)
        {
            int w = full.Width, y0 = 3, y1 = Math.Min(20, Math.Max(4, bottom - 1));
            Func<int, double> light = x =>
            {
                double sum = 0;
                for (int y = y0; y < y1; y++) { var c = full.GetPixel(x, y); sum += (c.R + c.G + c.B) / 3.0; }
                return sum / (y1 - y0);
            };
            int x0 = w - 30, dark = 0;   // start left of the vertical scroll bar
            if (x0 < 10 || light(x0) < 170) return -1;
            for (int x = x0; x > 0; x--)
            {
                if (light(x) < 140) { if (++dark >= 3) return x + 3 >= 64 ? x + 3 : -1; }   // a few dark pixels at the far left are just the border
                else dark = 0;
            }
            return -1;
        }

        public static byte[] ToPng(Bitmap bmp, int maxDim)
        {
            Bitmap scaled = bmp;
            double s = Math.Min(1.0, (double)maxDim / Math.Max(bmp.Width, bmp.Height));
            if (s < 1.0)
            {
                scaled = new Bitmap((int)(bmp.Width * s), (int)(bmp.Height * s), PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(scaled))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(bmp, 0, 0, scaled.Width, scaled.Height);
                }
            }
            using (var ms = new MemoryStream())
            {
                scaled.Save(ms, ImageFormat.Png);
                if (!ReferenceEquals(scaled, bmp)) scaled.Dispose();
                return ms.ToArray();
            }
        }

        /// <summary>Windows (top-level or owned) of the Vision Suite processes other than the main window,
        /// e.g. a file dialog or message box that just opened.</summary>
        public static List<AutomationElement> Dialogs()
        {
            var pids = new HashSet<int>(Process.GetProcesses().Where(p => p.ProcessName.StartsWith("Cognex.Explorer", StringComparison.OrdinalIgnoreCase)).Select(p => p.Id));
            var list = new List<AutomationElement>();
            var top = AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window));
            foreach (AutomationElement w in top)
            {
                // Progress windows open and close in milliseconds; a window that vanishes mid-look is skipped.
                try
                {
                    if (!pids.Contains(w.Current.ProcessId)) continue;
                    if (w.Current.AutomationId == MainWindowId)
                    {
                        // modal dialogs are often children of the main window
                        foreach (AutomationElement c in w.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window)))
                            list.Add(c);
                        continue;
                    }
                    list.Add(w);
                }
                catch (ElementNotAvailableException) { }
            }
            return list;
        }

        public static AutomationElement WaitForDialog(int timeoutMs, Func<AutomationElement, bool> match = null)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                foreach (var x in Dialogs())
                {
                    try { if (match == null || match(x)) return x; }
                    catch (ElementNotAvailableException) { } // closed while we looked
                }
                Thread.Sleep(200);
            }
            return null;
        }

        public static IEnumerable<string> Dump(AutomationElement e, int maxDepth, int depth = 0)
        {
            if (depth > maxDepth) yield break;
            var c = e.Current;
            yield return new string(' ', depth * 2) + c.ControlType.ProgrammaticName.Replace("ControlType.", "") + " name='" + c.Name + "' id='" + c.AutomationId + "' class='" + c.ClassName + "'" + (c.IsEnabled ? "" : " disabled");
            var walker = TreeWalker.ControlViewWalker;
            var ch = walker.GetFirstChild(e);
            int n = 0;
            while (ch != null && n < 200)
            {
                foreach (var s in Dump(ch, maxDepth, depth + 1)) yield return s;
                ch = walker.GetNextSibling(ch);
                n++;
            }
        }

        /// <summary>Closes a dialog via its Cancel button, falling back to the window close command.</summary>
        public static void Cancel(AutomationElement dialog)
        {
            if (PressButton(dialog, "Cancel")) return;
            object p;
            if (dialog.TryGetCurrentPattern(WindowPattern.Pattern, out p)) ((WindowPattern)p).Close();
        }

        /// <summary>
        /// Finds a push button of a dialog by its caption ("&amp;" accelerators ignored). Only real buttons
        /// qualify — Win32 message boxes expose them as panes of class "Button" — never list items:
        /// file dialogs number their file list items 0, 1, 2… which collide with button IDs (IDOK=1,
        /// IDCANCEL=2), so matching by AutomationId alone can "open" a file instead of pressing Cancel.
        /// </summary>
        public static AutomationElement FindButton(AutomationElement dialog, params string[] captions)
        {
            var buttons = dialog.FindAll(TreeScope.Descendants, new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.ClassNameProperty, "Button")));
            foreach (var caption in captions)
                foreach (AutomationElement b in buttons)
                {
                    var c = b.Current;
                    if (c.ControlType == ControlType.ListItem || c.ControlType == ControlType.TreeItem) continue;
                    if (string.Equals((c.Name ?? "").Replace("&", "").Trim(), caption, StringComparison.OrdinalIgnoreCase)) return b;
                }
            return null;
        }

        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern int GetDlgCtrlID(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr hwnd);

        /// <summary>Presses a dialog button by caption. Uses the UI Automation Invoke pattern when offered,
        /// otherwise sends the button's WM_COMMAND to its dialog (what a mouse click on it produces).</summary>
        public static bool PressButton(AutomationElement dialog, params string[] captions)
        {
            var b = FindButton(dialog, captions);
            if (b == null) return false;
            object p;
            if (b.TryGetCurrentPattern(InvokePattern.Pattern, out p)) { ((InvokePattern)p).Invoke(); return true; }
            var h = new IntPtr(b.Current.NativeWindowHandle);
            if (h == IntPtr.Zero) return false;
            var parent = GetParent(h);
            if (parent == IntPtr.Zero) return false;
            PostMessage(parent, 0x0111 /* WM_COMMAND, BN_CLICKED */, new IntPtr(GetDlgCtrlID(h)), h);
            return true;
        }

        /// <summary>The text shown in a message box (its static labels), joined.</summary>
        public static string DialogText(AutomationElement dialog)
        {
            var texts = dialog.FindAll(TreeScope.Descendants, new OrCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                    new PropertyCondition(AutomationElement.ClassNameProperty, "Static")))
                .Cast<AutomationElement>().Select(t => t.Current.Name).Where(n => !string.IsNullOrWhiteSpace(n));
            return string.Join(" ", texts.ToArray()).Trim();
        }

        /// <summary>A top-level menu (File, Sensor, View, Help) of the spreadsheet editor's menu bar.</summary>
        public static AutomationElement TopMenu(AutomationElement main, string menuName)
        {
            var bar = Locate(main, "RuntimeMenuBar");
            var menu = bar.FindFirst(TreeScope.Children, new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
                new PropertyCondition(AutomationElement.NameProperty, menuName)));
            if (menu == null) throw new ToolException("Menu '" + menuName + "' not found.");
            return menu;
        }

        /// <summary>Expands a top-level menu (File, Sensor, View, Help) and returns its item names, then closes it.</summary>
        public static List<string> MenuItems(string menuName)
        {
            var main = MainWindow();
            var menu = TopMenu(main, menuName);
            object p;
            if (!menu.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p)) throw new ToolException("Menu cannot be expanded.");
            var ec = (ExpandCollapsePattern)p;
            ec.Expand();
            Thread.Sleep(400);
            var items = menu.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem))
                .Cast<AutomationElement>().Select(m => m.Current.Name + (string.IsNullOrEmpty(m.Current.AutomationId) ? "" : " [" + m.Current.AutomationId + "]") + (m.Current.IsEnabled ? "" : " (disabled)")).ToList();
            try { ec.Collapse(); } catch (Exception) { }
            return items;
        }
    }
}
