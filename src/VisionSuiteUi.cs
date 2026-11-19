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
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

        /// <summary>True when Vision Suite's main window is the one the user is typing into.</summary>
        public static bool IsForeground()
        {
            try { return GetForegroundWindow() == new IntPtr(MainWindow().Current.NativeWindowHandle); } catch (Exception) { return false; }
        }
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);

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

        /// <summary>Finds a control by AutomationId (or, with byClass, by class name) without walking the cell grid.
        /// <paramref name="nearOnly"/>: for a control shown only at times (the formula bar's red X), when its route does not
        /// reach it, look inside the control its route starts from (a few elements), never through the whole editor.</summary>
        public static AutomationElement Locate(AutomationElement main, string key, bool required = true, AutomationElement scope = null, bool byClass = false, bool nearOnly = false)
        {
            var cacheKey = (byClass ? "class:" : "id:") + key + (scope == null ? "" : "@" + scope.GetHashCode());
            lock (Found)
            {
                if (_foundForWindow != main.Current.NativeWindowHandle) { Found.Clear(); _foundForWindow = main.Current.NativeWindowHandle; }
                AutomationElement hit;
                if (Found.TryGetValue(cacheKey, out hit) && Alive(hit)) return hit;
            }
            AutomationElement start = scope, anchor = null;
            string[] route;
            if (start == null && Routes.TryGetValue((byClass ? "class:" : "") + key, out route))
            {
                // Known control: follow its exact parent->child chain (one small call per level).
                var from = route[0].StartsWith("@") ? Locate(main, route[0].Substring(1).Replace("class:", ""), required && !nearOnly, null, route[0].StartsWith("@class:")) : EditorRoot(main);
                if (route[0].StartsWith("@")) anchor = from;
                var hitRoute = from == null ? null : Walk(from, route, route[0].StartsWith("@") ? 1 : 0);
                if (hitRoute != null) { lock (Found) Found[cacheKey] = hitRoute; return hitRoute; }
            }
            if (start == null && nearOnly)
            {
                var near = anchor == null ? null : BreadthFirst(anchor, key, byClass, 400);
                if (near != null) lock (Found) Found[cacheKey] = near;
                return near;
            }
            if (start == null)
            {
                if (key == "Root" && !byClass)
                {
                    var root = FindEditorRoot(main);
                    if (root == null && required && ShowEditorTab(main)) root = FindEditorRoot(main);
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

        /// <summary>main -> SpreadsheetEditor (sometimes wrapped in an HwndHost pane) -> Root; null while no editor is shown.</summary>
        private static AutomationElement FindEditorRoot(AutomationElement main)
        {
            var editor = main.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "SpreadsheetEditor"));
            if (editor == null)
            {
                var host = main.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "HwndHost"));
                if (host != null) editor = host.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "SpreadsheetEditor"));
            }
            return editor == null ? null : editor.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "Root"));
        }

        private static List<AutomationElement> HeaderTabs(AutomationElement main)
        {
            var strip = main.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "PART_HeaderTab"));
            return strip == null ? new List<AutomationElement>() : strip.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>().ToList();
        }

        private static bool IsJobTab(AutomationElement tab) { return (tab.Current.Name ?? "").EndsWith("DocumentViewModel", StringComparison.Ordinal); }

        private static bool IsSelectedTab(AutomationElement tab)
        {
            object p;
            return tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p) && ((SelectionItemPattern)p).Current.IsSelected;
        }

        /// <summary>True when a job tab is open but another tab (the Home page) is shown: the editor's controls are in UI
        /// Automation's tree only while its tab is selected, so the editor reads as closed although nothing is lost.</summary>
        public static bool JobTabBehind(AutomationElement main)
        {
            try
            {
                var tabs = HeaderTabs(main);
                return tabs.Any(IsJobTab) && !tabs.Any(t => IsJobTab(t) && IsSelectedTab(t));
            }
            catch (ElementNotAvailableException) { return false; }
        }

        /// <summary>
        /// Brings the job tab forward when Vision Suite shows its Home page in front of it. The Home page in front read as
        /// "the spreadsheet editor is not open": connecting left it there once (2026-11-04, the job tab stayed open) and
        /// runs stopped on it part way (2026-10-22). With several job tabs the choice is the user's. Called by what is about
        /// to use the editor, never by a status read: the user may be working on the Home page. True when the tab came
        /// forward and the editor is shown.
        /// </summary>
        public static bool ShowEditorTab(AutomationElement main)
        {
            try
            {
                var tabs = HeaderTabs(main).Where(IsJobTab).ToList();
                if (tabs.Count != 1 || IsSelectedTab(tabs[0])) return false;
                object p;
                if (!tabs[0].TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) return false;
                ((SelectionItemPattern)p).Select();
                ForgetElements();
                Log.Write("Vision Suite showed another tab in front of the job tab: brought the job tab forward");
                return WaitUntil(5000, () => FindEditorRoot(main) != null);
            }
            catch (ElementNotAvailableException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        /// <summary>Vision Suite's tabs and windows as they are now, for the log of a run that lost the editor.</summary>
        public static string TabsNow(AutomationElement main)
        {
            try
            {
                var tabs = HeaderTabs(main).Select(t => (t.Current.Name ?? "").Split('.').Last() + (IsSelectedTab(t) ? " (shown)" : "")).ToArray();
                var windows = Dialogs(true).Select(d => d.Current.Name).ToArray();
                return "tabs: " + string.Join(", ", tabs) + "; windows: " + (windows.Length > 0 ? string.Join(", ", windows) : "none");
            }
            catch (Exception ex) { return "tabs could not be read: " + ex.Message; }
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
            { "SpreadsheetEditor_CopyToolBarButton", new[] { "@class:SpreadsheetEditorDisplay", "SpreadsheetEditor_EditToolBar", "SpreadsheetEditor_CopyToolBarButton" } },
            { "SpreadsheetEditor_OpenImageToolBarButton", new[] { "@class:SpreadsheetEditorDisplay", "SpreadsheetEditor_EditToolBar", "SpreadsheetEditor_OpenImageToolBarButton" } },
            { "PART_EditableTextBox", new[] { "@class:SpreadsheetEditorDisplay", "SpreadsheetEditor_ExprToolBar", "SpreadsheetEditor_ExprToolBar_CellName", "PART_EditableTextBox" } },
            // the formula bar, and its red X (Cancel Changes) next to the green check (AcceptChanges)
            { "SpreadsheetEditor_ExprToolBar", new[] { "@class:SpreadsheetEditorDisplay", "SpreadsheetEditor_ExprToolBar" } },
            { "CancelChanges", new[] { "@SpreadsheetEditor_ExprToolBar", "CancelChanges" } },
            { "AcceptChanges", new[] { "@SpreadsheetEditor_ExprToolBar", "AcceptChanges" } },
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

        /// <summary>
        /// The values the spreadsheet shows in some cells, read through UI Automation: no focus, no mouse, no file. The grid
        /// is shown if it was hidden, and a cell outside the visible part is brought into view by selecting it (the grid
        /// only fills in the cells it shows). Returns address -> displayed text ("#ERR" for an error); a cell that could not
        /// be brought into view is left out.
        /// </summary>
        public static Dictionary<string, string> ReadCells(AutomationElement main, IList<string> addresses)
        {
            return ReadCells(main, addresses, null);
        }

        /// <summary><paramref name="scrollVia"/>: for a cell, an empty cell next to it that is selected instead of it to bring
        /// it into view, so no formula cell is selected (a selected plot cell draws its hidden graphic).
        /// <paramref name="keepGridHidden"/>: the grid stays as it is: hidden, its cells still give their values and their
        /// place in the grid, and a cell out of view is empty as it is with the grid shown (checked 2026-11-05).</summary>
        public static Dictionary<string, string> ReadCells(AutomationElement main, IList<string> addresses, IDictionary<string, string> scrollVia, bool keepGridHidden = false)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!keepGridHidden) ShowGrid(main);
            var display = Display(main);
            Func<AutomationElement, string> valueOf = cell =>
            {
                try
                {
                    if (cell == null || cell.Current.BoundingRectangle.IsEmpty) return null;
                    object p;
                    if (!cell.TryGetCurrentPattern(ValuePattern.Pattern, out p)) return null;
                    var v = ((ValuePattern)p).Current.Value ?? "";
                    // a text cell can show its text only in the help text: 'E16 (GridString): "some text"'
                    return v.Length > 0 ? v : HelpTextValue(cell.Current.HelpText);
                }
                catch (ElementNotAvailableException) { return null; }
            };
            // finding a cell searches ~15,000 cell elements (about 0.7 s); the element found stays valid while the grid is
            // not rebuilt, so it is kept: reading it again for the next image takes milliseconds
            var dh = display.Current.NativeWindowHandle;
            if (dh != _cellCacheDisplay) { CellCache.Clear(); _cellCacheDisplay = dh; }
            Func<string, string> read = a =>
            {
                AutomationElement cell;
                if (CellCache.TryGetValue(a, out cell))
                {
                    // the grid may reuse an element for another cell after it scrolls: only trust it while it is still a
                    try { if (string.Equals(cell.Current.AutomationId, a, StringComparison.OrdinalIgnoreCase)) { var v = valueOf(cell); if (v != null) return v; } }
                    catch (Exception) { }
                    CellCache.Remove(a);
                }
                try
                {
                    cell = Cell(display, a);
                    var v = valueOf(cell);
                    if (v != null) CellCache[a] = cell;
                    return v;
                }
                catch (ElementNotAvailableException) { return null; }
                catch (ToolException) { return null; }
            };
            var wanted = addresses.Select(CellAddr.Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var a in wanted)
            {
                var v = read(a);
                if (v == null)
                {
                    // out of view: select it (or the empty cell next to it) so the grid scrolls there, then read again
                    string via;
                    if (scrollVia == null || !scrollVia.TryGetValue(a, out via)) via = a;
                    try { SelectCell(display, via); } catch (ToolException) { } catch (ElementNotAvailableException) { }
                    Thread.Sleep(250);
                    v = read(a);
                }
                if (v != null) values[CellAddr.Normalize(a)] = v;
            }
            return values;
        }

        /// <summary>The value in a cell's help text, 'B92 (GridString): "text"' -> text, 'A1 (Float): 12.5' -> 12.5; "" when
        /// the cell is empty or the text has no value.</summary>
        internal static string HelpTextValue(string help)
        {
            if (string.IsNullOrEmpty(help)) return "";
            int i = help.IndexOf("): ", StringComparison.Ordinal);
            if (i < 0) return "";
            var v = help.Substring(i + 3).Trim();
            if (v == "(Empty)") return "";
            if (v.Length >= 2 && v[0] == '"' && v[v.Length - 1] == '"') v = v.Substring(1, v.Length - 2);
            return v;
        }

        /// <summary>The status bar's "Total: 12.3 ms" (the last run's time), or null.</summary>
        public static string StatusTotal(AutomationElement main)
        {
            try
            {
                var bar = Status().Arr("statusBar");
                return bar == null ? null : bar.Select(Json.AsString).FirstOrDefault(t => t != null && t.StartsWith("Total", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception) { return null; }
        }

        /// <summary>Waits until the status bar's total time differs from <paramref name="before"/> (the job has run on the new
        /// image), at most <paramref name="timeoutMs"/>, then lets the grid settle. Returns the new total.</summary>
        public static string WaitForNewTotal(AutomationElement main, string before, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            string now = before;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                now = StatusTotal(main);
                if (now != null && !string.Equals(now, before, StringComparison.Ordinal)) break;
                Thread.Sleep(150);
            }
            Thread.Sleep(250);
            return now;
        }

        private static readonly Dictionary<string, AutomationElement> CellCache = new Dictionary<string, AutomationElement>(StringComparer.OrdinalIgnoreCase);
        private static int _cellCacheDisplay;

        /// <summary>Shows the spreadsheet grid if it is hidden (Show Grid toggle), without taking the focus.</summary>
        public static void ShowGrid(AutomationElement main)
        {
            try
            {
                var gb = Locate(main, "SpreadsheetEditor_ShowGridToolBarToggleButton", required: false);
                object tp;
                if (gb != null && gb.TryGetCurrentPattern(TogglePattern.Pattern, out tp) && ((TogglePattern)tp).Current.ToggleState == ToggleState.Off)
                {
                    ((TogglePattern)tp).Toggle();
                    Thread.Sleep(500);
                }
            }
            catch (ElementNotAvailableException) { }
            catch (ElementNotEnabledException) { }
            catch (InvalidOperationException) { }
        }

        /// <summary>The image toolbar's Zoom to Fit, if it is not on: the whole image in the pane (Zoom to Fill crops it).</summary>
        public static void ZoomToFit(AutomationElement main)
        {
            try
            {
                var b = Locate(main, "SpreadsheetEditor_ZoomToFitToolBarToggleButton", required: false);
                object tp;
                if (b != null && b.Current.IsEnabled && b.TryGetCurrentPattern(TogglePattern.Pattern, out tp) && ((TogglePattern)tp).Current.ToggleState != ToggleState.On)
                {
                    ((TogglePattern)tp).Toggle();
                    Thread.Sleep(400);
                }
            }
            catch (ElementNotAvailableException) { }
            catch (ElementNotEnabledException) { }
            catch (InvalidOperationException) { }
        }

        /// <summary>One click on a blank cell the grid shows, sent as mouse messages (the pointer does not move, nothing needs
        /// the focus), as a person clicks an empty cell: nothing is selected that draws a hidden graphic or opens an editor.
        /// False when the cell is not on the screen.</summary>
        public static bool ClickBlankCell(AutomationElement main, string address)
        {
            try
            {
                var display = Display(main);
                var cell = Cell(display, address);
                var r = cell.Current.BoundingRectangle;
                if (r.IsEmpty || r.Width < 4 || r.Height < 4) return false;
                var ok = ClickByMessage(display, r, false);
                Thread.Sleep(300);
                return ok;
            }
            catch (ElementNotAvailableException) { return false; }
            catch (ToolException) { return false; }
        }

        /// <summary>True when the formula bar's cell box shows this cell (its address; a named cell shows its name and
        /// reads as false, so the caller falls back to typing the address).</summary>
        public static bool SelectedCellIs(AutomationElement main, string address)
        {
            try
            {
                var box = Locate(main, "PART_EditableTextBox", required: false);
                object p;
                if (box == null || !box.TryGetCurrentPattern(ValuePattern.Pattern, out p)) return false;
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 1500)
                {
                    if (string.Equals((((ValuePattern)p).Current.Value ?? "").Trim(), CellAddr.Normalize(address), StringComparison.OrdinalIgnoreCase)) return true;
                    Thread.Sleep(100);
                }
            }
            catch (ElementNotAvailableException) { }
            return false;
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
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr hwnd, ref POINT p);
        [DllImport("user32.dll")] private static extern IntPtr ChildWindowFromPointEx(IntPtr parent, POINT p, uint flags);
        [DllImport("user32.dll", EntryPoint = "PostMessage")] private static extern bool PostMsg(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

        /// <summary>
        /// Double-clicks a point of a window by sending the window the mouse messages directly (WM_LBUTTONDBLCLK): the
        /// mouse pointer does not move and nothing else on the screen can catch the click. Returns false when the element
        /// has no window of its own on the screen.
        /// </summary>
        public static bool DoubleClickByMessage(AutomationElement host, System.Windows.Rect screenRect)
        {
            return ClickByMessage(host, screenRect, true);
        }

        /// <summary>A single click (or a double-click) sent to the window under a point as mouse messages: the pointer
        /// does not move. A click on a CheckBox control cell ticks or unticks it, as a person's click does.</summary>
        public static bool ClickByMessage(AutomationElement host, System.Windows.Rect screenRect, bool twice)
        {
            var root = new IntPtr(host.Current.NativeWindowHandle);
            if (root == IntPtr.Zero || screenRect.IsEmpty) return false;
            var at = new POINT { X = (int)(screenRect.Left + screenRect.Width / 2), Y = (int)(screenRect.Top + screenRect.Height / 2) };
            // the deepest child window under that point (the grid itself), whatever lies on top of Vision Suite
            var target = root;
            for (int depth = 0; depth < 8; depth++)
            {
                var c = at;
                ScreenToClient(target, ref c);
                var child = ChildWindowFromPointEx(target, c, 0x0001 | 0x0004);   // skip invisible and transparent
                if (child == IntPtr.Zero || child == target) break;
                target = child;
            }
            var cp = at;
            ScreenToClient(target, ref cp);
            var lp = new IntPtr((cp.Y << 16) | (cp.X & 0xFFFF));
            PostMsg(target, 0x0201, new IntPtr(1), lp);   // WM_LBUTTONDOWN
            PostMsg(target, 0x0202, IntPtr.Zero, lp);     // WM_LBUTTONUP
            if (twice)
            {
                PostMsg(target, 0x0203, new IntPtr(1), lp);   // WM_LBUTTONDBLCLK
                PostMsg(target, 0x0202, IntPtr.Zero, lp);     // WM_LBUTTONUP
            }
            return true;
        }
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

        /// <summary>A drag from one point to another of the same window, sent as mouse messages (button down, moves with
        /// the button held, button up): the pointer does not move. The grid selects the cells between, as a person's drag
        /// does. Returns false when the host has no window of its own.</summary>
        public static bool DragByMessage(AutomationElement host, System.Windows.Point from, System.Windows.Point to)
        {
            var root = new IntPtr(host.Current.NativeWindowHandle);
            if (root == IntPtr.Zero) return false;
            var a = new POINT { X = (int)from.X, Y = (int)from.Y };
            var b = new POINT { X = (int)to.X, Y = (int)to.Y };
            var target = root;
            for (int depth = 0; depth < 8; depth++)
            {
                var c = a;
                ScreenToClient(target, ref c);
                var child = ChildWindowFromPointEx(target, c, 0x0001 | 0x0004);
                if (child == IntPtr.Zero || child == target) break;
                target = child;
            }
            Func<POINT, IntPtr> lp = p => { var q = p; ScreenToClient(target, ref q); return new IntPtr((q.Y << 16) | (q.X & 0xFFFF)); };
            PostMsg(target, 0x0201, new IntPtr(1), lp(a));   // WM_LBUTTONDOWN
            Thread.Sleep(60);
            const int steps = 6;
            for (int k = 1; k <= steps; k++)
            {
                var m = new POINT { X = a.X + (b.X - a.X) * k / steps, Y = a.Y + (b.Y - a.Y) * k / steps };
                PostMsg(target, 0x0200, new IntPtr(1), lp(m));   // WM_MOUSEMOVE, left button held
                Thread.Sleep(40);
            }
            PostMsg(target, 0x0202, IntPtr.Zero, lp(b));      // WM_LBUTTONUP
            Thread.Sleep(200);
            return true;
        }

        /// <summary>Selects a block of cells (e.g. "B18:J25") the way a person drags over it: from the middle of its first
        /// cell to the inside of the bottom-right corner of its last one. A cell pick (Custom View Settings > Select
        /// Cells) ends the range at the grid line nearest the pointer: a drag that ended in the middle of J9 picked
        /// B4:I8, one that ended at its corner B4:J9 (measured on 26.2). The first cell is selected first so the grid
        /// scrolls to it; both corner cells must then be on the screen. False when they are not.</summary>
        public static bool SelectRange(AutomationElement main, string range, bool picking = false)
        {
            var parts = (range ?? "").Split(':');
            if (parts.Length != 2) return false;
            var display = Display(main);
            if (!picking) SelectCell(display, parts[0]);
            Thread.Sleep(250);
            var r0 = Cell(display, parts[0]).Current.BoundingRectangle;
            var r1 = Cell(display, parts[1]).Current.BoundingRectangle;
            if (r0.IsEmpty || r1.IsEmpty || r0.Width < 4 || r1.Width < 4) return false;
            return DragByMessage(display, new System.Windows.Point(r0.Left + r0.Width / 2, r0.Top + r0.Height / 2),
                                 new System.Windows.Point(r1.Right - 3, r1.Bottom - 3));
        }

        /// <summary>
        /// Double-clicks the middle of an element, as a person does, for the few Vision Suite actions that have no UI
        /// Automation pattern (opening a cell's property sheet). The mouse pointer goes back where it was.
        /// </summary>
        public static void DoubleClick(AutomationElement e)
        {
            var r = e.Current.BoundingRectangle;
            if (r.IsEmpty || r.Width < 2 || r.Height < 2) throw new ToolException("'" + e.Current.Name + "' is not on the screen, so it cannot be double-clicked.");
            var at = new POINT { X = (int)(r.Left + r.Width / 2), Y = (int)(r.Top + r.Height / 2) };
            // the click goes to whatever window is on top: only into Vision Suite itself
            uint pid;
            GetWindowThreadProcessId(WindowFromPoint(at), out pid);
            string owner = "";
            try { owner = Process.GetProcessById((int)pid).ProcessName; } catch (Exception) { }
            if (!owner.StartsWith("Cognex.Explorer", StringComparison.OrdinalIgnoreCase))
                throw new ToolException("Another window (" + (owner.Length > 0 ? owner : "unknown") + ") covers '" + e.Current.Name + "' in Vision Suite, so it was not clicked. Bring Vision Suite to the front and try again.");
            POINT old;
            GetCursorPos(out old);
            SetCursorPos(at.X, at.Y);
            for (int k = 0; k < 2; k++) { mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(70); }
            Thread.Sleep(150);
            SetCursorPos(old.X, old.Y);
        }

        /// <summary>The property sheet window of the job (title "... - Property Sheet - Function"), if one is open.</summary>
        public static AutomationElement OpenPropertySheetWindow()
        {
            return Dialogs().FirstOrDefault(d => { try { return (d.Current.Name ?? "").IndexOf("Property Sheet", StringComparison.OrdinalIgnoreCase) >= 0; } catch (ElementNotAvailableException) { return false; } });
        }

        /// <summary>Opens the property sheet of a function cell by double-clicking it, as a person does.</summary>
        public static AutomationElement OpenPropertySheet(AutomationElement main, string address)
        {
            var open = OpenPropertySheetWindow();
            if (open != null) return open;
            BringToFront(main);
            var display = Display(main);
            SelectCell(display, address);
            var cell = Cell(display, address);
            // the double-click goes to the grid as window messages: the mouse pointer never moves
            if (!DoubleClickByMessage(display, cell.Current.BoundingRectangle))
                throw new ToolException("Cell " + address + " is not on the screen, so its property sheet cannot be opened.");
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 10000)
            {
                var w = OpenPropertySheetWindow();
                if (w != null) return w;
                Thread.Sleep(200);
            }
            throw new ToolException("Double-clicking " + address + " did not open a property sheet (is it a function cell, and is it visible?).");
        }

        /// <summary>Like <see cref="Dump"/>, with each control's patterns and value, toggle or selection state.</summary>
        public static IEnumerable<string> DumpRich(AutomationElement e, int maxDepth, int depth = 0)
        {
            if (depth > maxDepth) yield break;
            string line;
            try
            {
                var c = e.Current;
                var pats = new List<string>();
                string state = "";
                foreach (var pt in e.GetSupportedPatterns())
                {
                    var pn = pt.ProgrammaticName.Replace("PatternIdentifiers.Pattern", "");
                    pats.Add(pn);
                    object o;
                    try
                    {
                        if (pt == ValuePattern.Pattern && e.TryGetCurrentPattern(ValuePattern.Pattern, out o)) state += " value='" + ((ValuePattern)o).Current.Value + "'";
                        else if (pt == TogglePattern.Pattern && e.TryGetCurrentPattern(TogglePattern.Pattern, out o)) state += " toggle=" + ((TogglePattern)o).Current.ToggleState;
                        else if (pt == SelectionItemPattern.Pattern && e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out o) && ((SelectionItemPattern)o).Current.IsSelected) state += " selected";
                        else if (pt == ExpandCollapsePattern.Pattern && e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out o)) state += " " + ((ExpandCollapsePattern)o).Current.ExpandCollapseState;
                    }
                    catch (Exception) { }
                }
                line = new string(' ', depth * 2) + c.ControlType.ProgrammaticName.Replace("ControlType.", "") + " name='" + c.Name + "' id='" + c.AutomationId + "' class='" + c.ClassName + "'" +
                       (c.IsEnabled ? "" : " disabled") + (c.IsOffscreen ? " offscreen" : "") + (pats.Count > 0 ? " [" + string.Join(",", pats.ToArray()) + "]" : "") + state;
            }
            catch (ElementNotAvailableException) { yield break; }
            yield return line;
            var walker = TreeWalker.ControlViewWalker;
            AutomationElement ch = null;
            try { ch = walker.GetFirstChild(e); } catch (ElementNotAvailableException) { }
            int n = 0;
            while (ch != null && n < 300)
            {
                foreach (var s2 in DumpRich(ch, maxDepth, depth + 1)) yield return s2;
                try { ch = walker.GetNextSibling(ch); } catch (ElementNotAvailableException) { ch = null; }
                n++;
            }
        }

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
            // already selected: typing its address again moves nothing, so the focus would never leave the box
            if (!box.Current.HasKeyboardFocus && string.Equals((vp.Current.Value ?? "").Trim(), a, StringComparison.OrdinalIgnoreCase)) return;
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
            throw new ToolException("Could not move to cell " + a + " through the formula bar's address box (it shows '" + left + "').");
        }

        /// <summary>
        /// Pastes the clipboard at the selected cell with the toolbar's Paste button. Vision Suite disables its
        /// commands while it is busy (loading a job, applying the previous paste), so wait for the button rather
        /// than sending keys a busy window would drop.
        /// </summary>
        public static void PasteAtSelection(AutomationElement main, int timeoutMs = 60000)
        {
            var btn = Locate(main, "SpreadsheetEditor_PasteToolBarButton");
            // with the grid hidden (image-only view, e.g. left by a run that stopped) Paste stays disabled
            ShowGrid(main);
            // a formula left in the middle of an edit in the formula bar (its green check and red X showing) keeps Paste
            // disabled until the edit is accepted or cancelled: cancel it with the red X first; if keys start one while
            // Paste waits, again after a moment (Escape to Vision Suite's own window where there is no red X). Never accept
            // it: that would write the unfinished formula into a cell.
            CancelStrayEdit(main);
            bool escaped = false;
            var sw = Stopwatch.StartNew();
            if (!WaitUntil(timeoutMs, () =>
            {
                if (PasteReady(main)) return true;
                if (!escaped && sw.ElapsedMilliseconds > 2000) { escaped = true; if (!CancelStrayEdit(main)) CancelFormulaEdit(main); }
                return false;
            }))
                throw new ToolException("Vision Suite's Paste button stayed disabled for " + (timeoutMs / 1000) + " s (still busy, no cell selected, or a formula edit " +
                                        "left open in the formula bar: press its red X). Nothing more was pasted.");
            object p;
            if (!btn.TryGetCurrentPattern(InvokePattern.Pattern, out p)) throw new ToolException("The Paste button cannot be clicked via UI Automation.");
            ((InvokePattern)p).Invoke();
        }

        /// <summary>
        /// Copies the selected cell with the toolbar's Copy button, as a person does: Vision Suite puts the cell on the
        /// clipboard with everything it holds (a trained Edge AI tool's samples, labels and model too, which a JSON paste
        /// cannot carry). The clipboard is set to plain text first, so an older copy of cells never passes for this one;
        /// throws unless Vision Suite's cell data is on the clipboard within <paramref name="timeoutMs"/>.
        /// </summary>
        public static void CopySelection(AutomationElement main, int timeoutMs = 30000)
        {
            var btn = Locate(main, "SpreadsheetEditor_CopyToolBarButton", required: false);
            if (btn == null)
            {
                // in the toolbar that holds Paste (a few elements: never a walk of the whole editor, which stalls Vision Suite)
                var bar = TreeWalker.ControlViewWalker.GetParent(Locate(main, "SpreadsheetEditor_PasteToolBarButton"));
                btn = bar == null ? null : bar.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "SpreadsheetEditor_CopyToolBarButton"));
            }
            if (btn == null) throw new ToolException("Vision Suite's Copy button (SpreadsheetEditor_CopyToolBarButton) was not found beside Paste in the spreadsheet editor's toolbar.");
            CancelStrayEdit(main);
            if (!WaitUntil(timeoutMs, () => { try { return btn.Current.IsEnabled; } catch (ElementNotAvailableException) { return false; } }))
                throw new ToolException("Vision Suite's Copy button stayed disabled for " + (timeoutMs / 1000) + " s (still busy, or no cell selected).");
            const string marker = "In-Sight Vision Suite connector: copying a cell";
            if (!OnClipboard(() => { System.Windows.Forms.Clipboard.SetText(marker); return true; }))
                throw new ToolException(VisionSuiteBridge.ClipboardProblem() ?? "The Windows clipboard could not be used.");
            object p;
            if (!btn.TryGetCurrentPattern(InvokePattern.Pattern, out p)) throw new ToolException("The Copy button cannot be clicked via UI Automation.");
            ((InvokePattern)p).Invoke();
            // Vision Suite's cell data, or at least something of Vision Suite's in place of the marker
            if (!WaitUntil(timeoutMs, () =>
            {
                Thread.Sleep(200);
                return OnClipboard(() => System.Windows.Forms.Clipboard.ContainsData(VisionSuiteBridge.ClipboardTypeName) ||
                                         !(System.Windows.Forms.Clipboard.ContainsText() && System.Windows.Forms.Clipboard.GetText() == marker));
            }))
                throw new ToolException("Vision Suite's Copy did not put the cell on the clipboard within " + (timeoutMs / 1000) + " s.");
        }

        /// <summary>Runs a clipboard call on a thread of its own (the clipboard needs a single-threaded apartment); false
        /// when it fails or the clipboard is held by another program.</summary>
        private static bool OnClipboard(Func<bool> call)
        {
            bool ok = false;
            var t = new Thread(() => { try { ok = call(); } catch (Exception) { ok = false; } });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join(10000);
            return ok;
        }

        /// <summary>Formula edits cancelled with the red X since the program started (a build reports the ones it met).</summary>
        public static int StrayEditsCancelled;
        // the red X stayed enabled after a press: in this Vision Suite it does not show an open edit, so it is not used
        private static bool _redXStaysEnabled;

        /// <summary>
        /// Cancels a formula edit left open in the formula bar by pressing its red X (Cancel Changes), as a person does. Keys
        /// that reach Vision Suite while it has the focus (typed while a tool brought it to the front) start an edit in the
        /// selected cell; while it is open the edit toolbar is disabled and pastes fail. Never accepted: the green check would
        /// write the stray text into the cell. True when there was an edit to cancel.
        /// </summary>
        public static bool CancelStrayEdit(AutomationElement main)
        {
            try
            {
                if (_redXStaysEnabled) return false;
                var x = Locate(main, "CancelChanges", required: false, nearOnly: true);
                object p;
                if (x == null || !x.Current.IsEnabled || !x.TryGetCurrentPattern(InvokePattern.Pattern, out p)) return false;
                ((InvokePattern)p).Invoke();
                // the edit is gone when the red X (and the green check) go disabled again
                if (!WaitUntil(2000, () => { try { return !x.Current.IsEnabled; } catch (ElementNotAvailableException) { return true; } }))
                {
                    _redXStaysEnabled = true;
                    Log.Write("The formula bar's red X (Cancel Changes) stays enabled after a press: it does not show an open edit here; not used again");
                    return false;
                }
                StrayEditsCancelled++;
                Log.Write("A formula edit was left open in Vision Suite's formula bar: cancelled it with the red X (Cancel Changes)");
                return true;
            }
            catch (ElementNotAvailableException) { return false; }
            catch (ElementNotEnabledException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        /// <summary>Cancels an edit in progress in the formula bar, as its red X does: Escape posted to Vision Suite's own
        /// window (the element with keyboard focus, the formula box, gets it). Nothing else on the PC receives a key.</summary>
        public static void CancelFormulaEdit(AutomationElement main)
        {
            var hwnd = new IntPtr(main.Current.NativeWindowHandle);
            if (hwnd == IntPtr.Zero) return;
            PostMsg(hwnd, 0x0100, new IntPtr(0x1B), new IntPtr(0x00010001));                 // WM_KEYDOWN, VK_ESCAPE
            PostMsg(hwnd, 0x0101, new IntPtr(0x1B), new IntPtr(unchecked((int)0xC0010001)));  // WM_KEYUP
            Log.Write("Paste was disabled: sent Escape to cancel a formula edit left in the formula bar");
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

        /// <summary>Status line items and run mode from the spreadsheet editor. A run mode that cannot be read (a cached
        /// status bar that went stale when the editor was reconnected to another device) is read again from scratch.</summary>
        public static JsonObject Status()
        {
            var o = StatusOnce();
            if (o.Str("spreadsheetEditor") == "open" && o.Str("runMode") == null && o.Str("view") == null)
            {
                ForgetElements();
                Thread.Sleep(300);
                o = StatusOnce();
            }
            return o;
        }

        /// <summary>Why Vision Suite cannot be edited now, or null when it is Offline: Online, or a run mode that could
        /// not be read (not the same as Online).</summary>
        public static string NotOfflineReason(JsonObject status)
        {
            var mode = status == null ? null : status.Str("runMode");
            if (string.Equals(mode, "Offline", StringComparison.OrdinalIgnoreCase)) return null;
            if (mode == null)
                return "Could not read whether Vision Suite is Online or Offline (its status bar did not answer" + (status != null && status.Str("view") != null ? ": " + status.Str("view") : "") + "). Check that the spreadsheet editor tab is showing, then try again.";
            return "Vision Suite is " + mode + ". Editing needs Offline: put the sensor Offline (it stops inspecting) and try again.";
        }

        static JsonObject StatusOnce()
        {
            var o = new JsonObject();
            AutomationElement main;
            try { main = MainWindow(); }
            catch (ToolException ex) { o["visionSuite"] = "not running"; o["message"] = ex.Message; return o; }
            o["visionSuite"] = "running";
            o["window"] = main.Current.Name;
            if (JobTabBehind(main))
            {
                // the element found earlier stays alive while its tab is hidden: nothing can be read from it now
                ForgetElements();
                o["spreadsheetEditor"] = "open";
                o["view"] = "the Home page is in front of the job tab";
                return o;
            }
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
            // Window positions are in screen pixels, but with display scaling Vision Suite paints at 96 DPI into the
            // top-left of the capture (e.g. 1218x462 of 1523x578, the rest black). Keep only what it painted, so no
            // screenshot carries a black border, and work in its pixels from here on.
            double scale = PaintedScale(full);
            if (scale < 1) full = CropTo(full, (int)Math.Round(w * scale), (int)Math.Round(h * scale));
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
            var bars = new List<RECT>();
            foreach (var child in ChildWindows(hwnd))
            {
                RECT cr;
                // a hidden window keeps its place (the image's scroll bar when the whole image fits): it limits nothing
                if (!IsWindowVisible(child) || !GetWindowRect(child, out cr)) continue;
                int cw = cr.R - cr.L, ch = cr.B - cr.T;
                string id = "";
                try { id = AutomationElement.FromHandle(child).Current.AutomationId; } catch (Exception) { }
                if (id == "cvsSplitter") { if (cw > 0 && cr.L - r.L >= 64) splitX = cr.L - r.L; }   // collapsed (0 wide) in the overlay view
                else if (id == "hScrollBarImage") bottom = cr.T - r.T;
                else if (ch > 0 && ch < 40 && cw > w / 2 && cr.B - r.T >= h - 4) bars.Add(cr);
            }
            // a scroll bar along the bottom limits the image, unless it is the spreadsheet's own (right of the split)
            foreach (var b in bars)
                if (splitX < 0 || b.L - r.L < splitX - 8) bottom = Math.Min(bottom, b.T - r.T);
            // the child windows' positions are screen pixels too: scale them to the painted picture
            if (scale < 1)
            {
                if (splitX >= 0) splitX = (int)Math.Round(splitX * scale);
                bottom = (int)Math.Round(bottom * scale);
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
                int pw = full.Width, ph = full.Height;
                full.Dispose();
                try { Thread.Sleep(600); full = Grab(main, hwnd, w, h); }
                finally { try { grid.Toggle(); } catch (ElementNotAvailableException) { } catch (ElementNotEnabledException) { } catch (InvalidOperationException) { } }
                if (scale < 1) full = CropTo(full, pw, ph);
                splitX = full.Width;
            }
            splitX = Math.Max(0, Math.Min(splitX, part == "image" ? full.Width : full.Width - 1));
            bottom = Math.Min(bottom, full.Height);
            var rect = part == "image" ? new Rectangle(0, 0, Math.Max(1, splitX), Math.Max(1, bottom)) : new Rectangle(splitX, 0, Math.Max(1, full.Width - splitX), full.Height);
            if (part == "image") rect = TrimMargins(full, rect);
            var crop = full.Clone(rect, full.PixelFormat);
            full.Dispose();
            return crop;
        }

        /// <summary>The share of a capture the window painted (1 = all of it): with display scaling a window that is not
        /// DPI-aware paints at 96 DPI in the top-left part and leaves the rest black. Width and height must agree.</summary>
        private static double PaintedScale(Bitmap b)
        {
            int w = b.Width, h = b.Height;
            if (w < 64 || h < 64) return 1;
            Func<int, int, bool> lit = (x, y) => { var c = b.GetPixel(x, y); return c.R + c.G + c.B > 30; };
            int pw = w, ph = h;
            while (pw > w / 3) { bool any = false; for (int y = 0; y < h && !any; y += 3) any = lit(pw - 1, y); if (any) break; pw--; }
            while (ph > h / 3) { bool any = false; for (int x = 0; x < pw && !any; x += 3) any = lit(x, ph - 1); if (any) break; ph--; }
            double sx = (double)pw / w, sy = (double)ph / h;
            return sx < 0.98 && Math.Abs(sx - sy) < 0.02 ? (sx + sy) / 2 : 1;
        }

        /// <summary>The top-left w x h of a capture (the part the window painted); the original is disposed.</summary>
        private static Bitmap CropTo(Bitmap b, int w, int h)
        {
            w = Math.Max(1, Math.Min(w, b.Width));
            h = Math.Max(1, Math.Min(h, b.Height));
            if (w == b.Width && h == b.Height) return b;
            var c = b.Clone(new Rectangle(0, 0, w, h), b.PixelFormat);
            b.Dispose();
            return c;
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
            int splits = 0;
            var main = MainWindow();
            try
            {
                var gb = Locate(main, "SpreadsheetEditor_ShowGridToolBarToggleButton", required: false);
                object tp;
                if (gb != null && gb.TryGetCurrentPattern(TogglePattern.Pattern, out tp)) grid = (TogglePattern)tp;
                if (grid != null && grid.Current.ToggleState == ToggleState.On)
                {
                    // Show Grid works only with the grid over the image: from side by side or one above the other, Change
                    // Split moves on to that view (it cycles side by side -> one above the other -> over the image), and
                    // the view is put back afterwards
                    while (!gb.Current.IsEnabled && splits < 2 && SplitterShown(main)) { NextSplit(main); splits++; }
                    // right after a job opens the toolbar is disabled for a moment
                    for (int t0 = Environment.TickCount; !gb.Current.IsEnabled && Environment.TickCount - t0 < 3000; ) Thread.Sleep(200);
                    grid.Toggle();
                    Thread.Sleep(400);
                }
                else grid = null;   // already image only, or no toggle: nothing to restore
            }
            catch (ElementNotAvailableException) { grid = null; }
            catch (ElementNotEnabledException) { grid = null; }   // still disabled: screenshots fall back to cutting the image pane out
            catch (InvalidOperationException) { grid = null; }
            return new Restore(main, grid, splits);
        }

        /// <summary>
        /// The grid over the image (the one view where Show Grid works) for a whole run, and the user's split put back once
        /// at the end. A run that reads each image's results from the grid hides it for each screenshot: from side by side
        /// that cost three Change Split presses per image (two there, one back), now none - only Show Grid off and on.
        /// </summary>
        public static IDisposable OverlaySplit()
        {
            int splits = 0;
            var main = MainWindow();
            try
            {
                var gb = Locate(main, "SpreadsheetEditor_ShowGridToolBarToggleButton", required: false);
                while (gb != null && !gb.Current.IsEnabled && splits < 2 && SplitterShown(main)) { NextSplit(main); splits++; }
            }
            catch (ElementNotAvailableException) { }
            catch (InvalidOperationException) { }
            return new Restore(main, null, splits);
        }

        /// <summary>The image/sheet splitter is on the screen: side by side or one above the other (0 wide over the image).</summary>
        private static bool SplitterShown(AutomationElement main)
        {
            var hwnd = new IntPtr(Display(main).Current.NativeWindowHandle);
            foreach (var child in ChildWindows(hwnd))
            {
                RECT cr;
                if (!IsWindowVisible(child) || !GetWindowRect(child, out cr) || cr.R - cr.L <= 0 || cr.B - cr.T <= 0) continue;
                string id = "";
                try { id = AutomationElement.FromHandle(child).Current.AutomationId; } catch (Exception) { }
                if (id == "cvsSplitter") return true;
            }
            return false;
        }

        private sealed class Restore : IDisposable
        {
            private readonly AutomationElement _main;
            private TogglePattern _grid;
            private int _splits;
            public Restore(AutomationElement main, TogglePattern grid, int splits) { _main = main; _grid = grid; _splits = splits; }
            public void Dispose()
            {
                var g = _grid;
                _grid = null;
                try { if (g != null && g.Current.ToggleState == ToggleState.Off) g.Toggle(); }
                catch (ElementNotAvailableException) { }
                catch (ElementNotEnabledException) { }
                catch (InvalidOperationException) { }
                // back to the user's split: the cycle has three views
                try { for (int i = _splits == 0 ? 3 : _splits; i < 3; i++) NextSplit(_main); }
                catch (ElementNotAvailableException) { }
                _splits = 0;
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
            if (bmp.Width < 64 || bmp.Height < 64) { bmp.Dispose(); bmp = Capture("display"); }
            return CropToImageFrame(bmp);
        }

        /// <summary>The image toolbar's Change Split (Shift+F7): side by side, one above the other, the grid over the image.</summary>
        public static void NextSplit(AutomationElement main)
        {
            var b = Locate(main, "SpreadsheetEditor_NextSplitterTypeToolBarButton", required: false);
            object ip;
            if (b == null || !b.Current.IsEnabled || !b.TryGetCurrentPattern(InvokePattern.Pattern, out ip)) return;
            ((InvokePattern)ip).Invoke();
            Thread.Sleep(500);
        }

        /// <summary>The view as one short text: whether Show Grid can be used (only in the overlay view) and is on, and
        /// where the image/sheet splitter is (0 wide in the overlay view).</summary>
        public static string ViewState(AutomationElement main)
        {
            var sb = new System.Text.StringBuilder();
            var gb = Locate(main, "SpreadsheetEditor_ShowGridToolBarToggleButton", required: false);
            object tp;
            sb.Append("grid " + (gb == null ? "?" : (gb.Current.IsEnabled ? "enabled" : "disabled") +
                      (gb.TryGetCurrentPattern(TogglePattern.Pattern, out tp) ? " " + ((TogglePattern)tp).Current.ToggleState : "")));
            var hwnd = new IntPtr(Display(main).Current.NativeWindowHandle);
            RECT r;
            GetWindowRect(hwnd, out r);
            foreach (var child in ChildWindows(hwnd))
            {
                string id = "";
                try { id = AutomationElement.FromHandle(child).Current.AutomationId; } catch (Exception) { }
                RECT cr;
                if (id == "cvsSplitter" && GetWindowRect(child, out cr))
                    sb.Append(", splitter at " + (cr.L - r.L) + "," + (cr.T - r.T) + " size " + (cr.R - cr.L) + "x" + (cr.B - cr.T) + (IsWindowVisible(child) ? "" : " hidden"));
            }
            return sb.ToString();
        }

        private static bool GridShown()
        {
            try
            {
                var gb = Locate(MainWindow(), "SpreadsheetEditor_ShowGridToolBarToggleButton", required: false);
                object tp;
                return gb != null && gb.TryGetCurrentPattern(TogglePattern.Pattern, out tp) && ((TogglePattern)tp).Current.ToggleState == ToggleState.On;
            }
            catch (ElementNotAvailableException) { return true; }
        }

        /// <summary>The image with its graphics while the grid is hidden (ImageOnlyView): the display is the image pane, so
        /// only the plain margins are trimmed. No search for the blue image frame: a region drawn in the same Cognex blue
        /// (the default region colour) would be taken for it and the picture cut down to that region.</summary>
        public static Bitmap CaptureImageOnly()
        {
            if (GridShown()) return CaptureImagePane();   // the grid could not be hidden: cut the image pane out as before
            var bmp = Capture("display");
            if (bmp.Width < 64 || bmp.Height < 64) return bmp;
            var inner = TrimMargins(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
            if (inner.Width == bmp.Width && inner.Height == bmp.Height) return bmp;
            var crop = bmp.Clone(inner, bmp.PixelFormat);
            bmp.Dispose();
            return crop;
        }

        /// <summary>
        /// Vision Suite draws a thin blue frame (RGB 0,174,239) around the camera image. Everything outside it (grey margins,
        /// a strip of the spreadsheet in the split view) is cut away, so a screenshot shows the image and its graphics only.
        /// Returned unchanged when no frame is found.
        /// </summary>
        public static Bitmap CropToImageFrame(Bitmap b)
        {
            int w = b.Width, h = b.Height;
            if (w < 64 || h < 64) return b;
            var data = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            int[] cols = new int[w], rows = new int[h];
            try
            {
                int stride = data.Stride;
                var px = new byte[stride * h];
                Marshal.Copy(data.Scan0, px, 0, px.Length);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * stride + x * 3;   // B, G, R
                        if (px[i] - px[i + 2] > 90 && px[i + 1] > 120 && px[i] > 160) { cols[x]++; rows[y]++; }   // clearly blue (the image itself is grey)
                    }
            }
            finally { b.UnlockBits(data); }
            var frameCols = Enumerable.Range(0, w).Where(x => cols[x] > h * 0.4).ToList();
            var frameRows = Enumerable.Range(0, h).Where(y => rows[y] > w * 0.4).ToList();
            if (frameCols.Count < 2 || frameRows.Count < 2) return b;
            int left = frameCols.First(), right = frameCols.Last(), top = frameRows.First(), bottom = frameRows.Last();
            // inside the frame lines (they are one or two pixels wide)
            while (left + 1 < right && cols[left + 1] > h * 0.4) left++;
            while (right - 1 > left && cols[right - 1] > h * 0.4) right--;
            while (top + 1 < bottom && rows[top + 1] > w * 0.4) top++;
            while (bottom - 1 > top && rows[bottom - 1] > w * 0.4) bottom--;
            var inner = new Rectangle(left + 1, top + 1, right - left - 1, bottom - top - 1);
            if (inner.Width < w / 4 || inner.Height < h / 4) return b;
            inner = TrimMargins(b, inner);
            var crop = b.Clone(inner, b.PixelFormat);
            b.Dispose();
            return crop;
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
            int w = full.Width, y0 = 3, y1 = Math.Min(15, Math.Max(4, bottom - 1));   // the column-header strip only
            Func<int, double> light = x =>
            {
                double sum = 0;
                for (int y = y0; y < y1; y++) { var c = full.GetPixel(x, y); sum += (c.R + c.G + c.B) / 3.0; }
                return sum / (y1 - y0);
            };
            // with display scaling the window can paint less than its size: the rest of the capture stays black
            int painted = w;
            Func<int, bool> blank = x => { for (int y = 0; y < full.Height; y += 4) { var c = full.GetPixel(x, y); if (c.R + c.G + c.B > 30) return false; } return true; };
            while (painted > 64 && blank(painted - 1)) painted--;
            int x0 = painted - 30, dark = 0;   // start left of the vertical scroll bar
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
        /// e.g. a file dialog or message box that just opened. A window nobody can see (hidden, or outside every screen)
        /// is not listed unless <paramref name="includeHidden"/>: a cancelled folder load once left a hidden 'Select
        /// Record/Playback Folder' window that stopped every build as "a dialog is open" (2026-10-29).</summary>
        public static List<AutomationElement> Dialogs(bool includeHidden = false)
        {
            var all = AllDialogs();
            return includeHidden ? all : all.Where(d => { try { return OnScreen(d); } catch (ElementNotAvailableException) { return false; } }).ToList();
        }

        /// <summary>True unless the window is hidden or lies outside every screen (a minimised one counts as shown: the
        /// user can bring it back). A window without a handle counts as shown.</summary>
        public static bool OnScreen(AutomationElement w)
        {
            var h = new IntPtr(w.Current.NativeWindowHandle);
            if (h == IntPtr.Zero) return true;
            if (!IsWindowVisible(h)) return false;
            if (IsIconic(h)) return true;
            RECT r;
            if (!GetWindowRect(h, out r)) return true;
            return System.Windows.Forms.SystemInformation.VirtualScreen.IntersectsWith(new System.Drawing.Rectangle(r.L, r.T, r.R - r.L, r.B - r.T));
        }

        private static List<AutomationElement> AllDialogs()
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
                            if (!IsTooltip(c)) list.Add(c);
                        continue;
                    }
                    if (!IsTooltip(w)) list.Add(w);
                }
                catch (ElementNotAvailableException) { }
            }
            return list;
        }

        /// <summary>A tooltip popup (the mouse resting on a tab or a button) is a window too, but nothing to answer: it
        /// must not stop a build as "a dialog is open".</summary>
        static bool IsTooltip(AutomationElement w)
        {
            if (w.Current.ControlType == ControlType.ToolTip) return true;
            if (!string.Equals(w.Current.ClassName, "Popup", StringComparison.Ordinal)) return false;
            var kids = w.FindAll(TreeScope.Children, Condition.TrueCondition);
            return kids.Count > 0 && kids.Cast<AutomationElement>().All(k => k.Current.ControlType == ControlType.ToolTip);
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
            return FindButton(dialog, true, captions);
        }

        /// <summary>
        /// Like <see cref="FindButton(AutomationElement, string[])"/>: the dialog's own buttons and those of the windows
        /// it holds (a question inside a file dialog) are looked at first; the whole tree only when <paramref name="deep"/>
        /// and none matched. A file dialog that opens in a OneDrive folder (an items view with a cloud Status column)
        /// makes every walk of its tree crawl for minutes, while its Save, Open and Cancel buttons are direct children.
        /// </summary>
        public static AutomationElement FindButton(AutomationElement dialog, bool deep, params string[] captions)
        {
            var isButton = new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.ClassNameProperty, "Button"));
            var near = dialog.FindAll(TreeScope.Children, isButton).Cast<AutomationElement>().ToList();
            foreach (AutomationElement w in dialog.FindAll(TreeScope.Children, new OrCondition(
                         new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window),
                         new PropertyCondition(AutomationElement.ClassNameProperty, "#32770"))))
                near.AddRange(w.FindAll(TreeScope.Children, isButton).Cast<AutomationElement>());
            var hit = MatchButton(near, captions);
            if (hit != null || !deep) return hit;
            return MatchButton(dialog.FindAll(TreeScope.Descendants, isButton).Cast<AutomationElement>(), captions);
        }

        /// <summary>
        /// A dialog's own push button by its control id ("1" = IDOK, the Open, Save or Select Folder button of a file
        /// dialog; "2" = IDCANCEL), whatever UI Automation calls it: on some PCs the Open button of a file dialog shows as a
        /// Pane named after the "Files of type:" label beside it, so a look for a button named "Open" finds nothing. Only
        /// the dialog's direct children of class Button count: its items view numbers its files 1, 2 ... too, deeper down.
        /// </summary>
        public static AutomationElement ButtonById(AutomationElement dialog, string controlId)
        {
            foreach (AutomationElement c in dialog.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, controlId)))
            {
                try
                {
                    var cur = c.Current;
                    if (cur.ControlType == ControlType.ListItem || cur.ControlType == ControlType.TreeItem) continue;
                    if (string.Equals(cur.ClassName, "Button", StringComparison.OrdinalIgnoreCase)) return c;
                }
                catch (ElementNotAvailableException) { }
            }
            return null;
        }

        static AutomationElement MatchButton(IEnumerable<AutomationElement> buttons, string[] captions)
        {
            var list = buttons.ToList();
            foreach (var caption in captions)
                foreach (var b in list)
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

        /// <summary>
        /// The Acquisition panel of the spreadsheet editor (the right-hand docked pane's "Acquisition" tab), brought to the
        /// front: each docked pane is a tab control whose items are the panels; the panel's title text says which it is.
        /// Searches stay inside the editor (never the whole desktop).
        /// </summary>
        public static AutomationElement AcquisitionPanel(AutomationElement main)
        {
            return ShowPanel(main, "Acquisition");
        }

        /// <summary>
        /// Brings a docked panel of the spreadsheet editor to the front by its title ("Functions", "Acquisition",
        /// "Snippets", ...) and returns its body. The panel tabs (AvalonDock LayoutAnchorable items) offer no UI Automation
        /// pattern, so a tab header is clicked with mouse messages sent to the window (the pointer does not move). Vision
        /// Suite handles such a click a moment later, so each tab is clicked once and its panel waited for, one at a time.
        /// </summary>
        public static AutomationElement ShowPanel(AutomationElement main, string panelTitle)
        {
            var dock = Locate(main, "DockingManager");
            var panes = dock.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "LayoutAnchorablePaneControl"));
            Func<AutomationElement, AutomationElement> bodyOf = pane => pane.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "LayoutAnchorableControl"));
            Func<AutomationElement, bool> showing = pane =>
            {
                try
                {
                    var body = bodyOf(pane);
                    var title = body == null ? null : body.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "DropDownControlArea"));
                    var text = title == null ? "" : string.Join(" ", title.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>().Select(t => t.Current.Name).ToArray());
                    return text.IndexOf(panelTitle, StringComparison.OrdinalIgnoreCase) >= 0;
                }
                catch (ElementNotAvailableException) { return false; }
            };
            foreach (AutomationElement pane in panes) if (showing(pane)) return bodyOf(pane);
            foreach (AutomationElement pane in panes)
            {
                var items = pane.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>()
                                .Where(i => i.Current.Name.IndexOf("LayoutAnchorable", StringComparison.Ordinal) >= 0 && !i.Current.BoundingRectangle.IsEmpty)
                                .OrderBy(i => i.Current.BoundingRectangle.Left).ToList();
                foreach (var item in items)
                {
                    ClickByMessage(main, item.Current.BoundingRectangle, false);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 3000)
                    {
                        Thread.Sleep(200);
                        if (showing(pane)) return bodyOf(pane);
                    }
                }
            }
            throw new ToolException("The " + panelTitle + " panel was not found in the spreadsheet editor.");
        }

        /// <summary>
        /// Sets Exposure (ms) and Gain Factor in the Acquisition panel, as a person types them: the value box right of each
        /// label, then Enter so the editor takes it (NaN leaves a value as it is). Returns what changed. The job keeps
        /// them once it is saved.
        /// </summary>
        public static List<string> SetAcquisition(AutomationElement panel, double exposureMs, double gainFactor)
        {
            var done = new List<string>();
            Func<string, AutomationElement> boxOf = label =>
            {
                var texts = panel.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>();
                var t = texts.FirstOrDefault(x => x.Current.Name.Trim().StartsWith(label, StringComparison.OrdinalIgnoreCase) && !x.Current.IsOffscreen);
                if (t == null) return null;
                // the value box sits right of its label in the same row
                var r = t.Current.BoundingRectangle;
                var edits = panel.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)).Cast<AutomationElement>()
                                 .Where(e => !e.Current.IsOffscreen && Math.Abs((e.Current.BoundingRectangle.Top + e.Current.BoundingRectangle.Bottom) / 2 - (r.Top + r.Bottom) / 2) < r.Height &&
                                             e.Current.BoundingRectangle.Left > r.Left).OrderBy(e => e.Current.BoundingRectangle.Left).ToList();
                return edits.FirstOrDefault();
            };
            Action<string, double, string> set = (label, value, fmt) =>
            {
                if (double.IsNaN(value)) return;
                var box = boxOf(label);
                object vp;
                if (box == null || !box.TryGetCurrentPattern(ValuePattern.Pattern, out vp)) { done.Add(label + ": value box not found"); return; }
                var v = (ValuePattern)vp;
                var before = v.Current.Value;
                box.SetFocus();
                v.SetValue(value.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture));
                System.Windows.Forms.SendKeys.SendWait("{ENTER}");
                Thread.Sleep(700);
                done.Add(label + ": " + before + " -> " + v.Current.Value);
            };
            set("Exposure", exposureMs, "0.###");
            set("Gain", gainFactor, "0.###");
            return done;
        }

        /// <summary>Asks a window to close (WM_CLOSE), as its title-bar X does: for a dialog whose buttons are not there yet.</summary>
        public static void PostClose(IntPtr hwnd)
        {
            PostMessage(hwnd, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>Sends a dialog the command its OK button sends (WM_COMMAND IDOK), which is also what Enter in it does:
        /// for a file dialog whose OK button UI Automation does not show.</summary>
        public static void PostOk(IntPtr hwnd)
        {
            PostMessage(hwnd, 0x0111 /* WM_COMMAND */, new IntPtr(1) /* IDOK, BN_CLICKED */, IntPtr.Zero);
        }

        /// <summary>Enter on the keyboard, for the control that has the keyboard focus.</summary>
        public static void PressEnter()
        {
            keybd_event(0x0D, 0, 0, UIntPtr.Zero);
            keybd_event(0x0D, 0, 2, UIntPtr.Zero);   // key up
        }

        /// <summary>Presses a dialog button by caption. Uses the UI Automation Invoke pattern when offered,
        /// otherwise sends the button's WM_COMMAND to its dialog (what a mouse click on it produces).</summary>
        public static bool PressButton(AutomationElement dialog, params string[] captions)
        {
            var b = FindButton(dialog, captions);
            return b != null && Press(b);
        }

        /// <summary>Presses a button found already: the UI Automation Invoke pattern when offered, otherwise its WM_COMMAND
        /// to its dialog (what a mouse click on it produces; a button shown as a Pane offers no Invoke).</summary>
        public static bool Press(AutomationElement b)
        {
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
