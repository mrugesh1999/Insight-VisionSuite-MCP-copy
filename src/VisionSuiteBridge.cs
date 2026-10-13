using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

namespace IsvsMcp
{
    /// <summary>
    /// Hands cells to In-Sight Vision Suite through its own copy/paste mechanism.
    ///
    /// When you copy cells in Vision Suite, the firmware returns a "CopyBufferObject" JSON document
    /// ({"$type":"CopyBufferObject","range":"B1:Z40","cells":[...]}) and Vision Suite places it on the
    /// Windows clipboard wrapped in Cognex.InSight.Internal.CvsCellClipboardData. Pasting sends those
    /// bytes back to the firmware's normal paste command. This class builds the same clipboard object
    /// (using the CvsCellClipboardData type from the locally installed In-Sight editor), so the user can
    /// press Ctrl+V in Vision Suite and then Save: Vision Suite and the firmware validate, apply and sign
    /// the job exactly as for a manual paste. Nothing is forged or bypassed.
    /// </summary>
    public static class VisionSuiteBridge
    {
        public const string ClipboardTypeName = "Cognex.InSight.Internal.CvsCellClipboardData";

        /// <summary>Finds the In-Sight editor folder Vision Suite is currently using (from the running
        /// spreadsheet editor process), falling back to the preferred/latest installed editor.</summary>
        public static string ResolveEditorDir(CognexInstall install, out string how)
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("Cognex.Explorer.ProcHost"))
                {
                    try
                    {
                        foreach (ProcessModule m in p.Modules)
                        {
                            if (!string.Equals(m.ModuleName, "Cognex.InSight.dll", StringComparison.OrdinalIgnoreCase)) continue;
                            var dir = Path.GetDirectoryName(m.FileName);
                            if (dir != null && dir.IndexOf("Vision Suite Editors", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                how = "running Vision Suite spreadsheet editor (" + Path.GetFileName(dir) + ")";
                                return dir;
                            }
                        }
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            if (install.ActiveEditor != null)
            {
                how = "installed editor " + install.ActiveEditor.Version + " (Vision Suite spreadsheet editor not open)";
                return install.ActiveEditor.Path;
            }
            how = "none";
            return null;
        }

        /// <summary>Builds a CopyBufferObject covering the given cells. Cells are written as-is;
        /// addresses inside the range that have no cell are cleared by the paste.</summary>
        public static JsonObject BuildCopyBuffer(IList<Cell> cells, string rangeOverride)
        {
            if (cells.Count == 0 && string.IsNullOrEmpty(rangeOverride)) throw new ToolException("Nothing to copy.");
            int c0 = int.MaxValue, r0 = int.MaxValue, c1 = -1, r1 = -1;
            foreach (var c in cells)
            {
                c0 = Math.Min(c0, c.Col); r0 = Math.Min(r0, c.Row);
                c1 = Math.Max(c1, c.Col); r1 = Math.Max(r1, c.Row);
            }
            var range = rangeOverride;
            if (string.IsNullOrEmpty(range))
                range = (c0 == c1 && r0 == r1) ? CellAddr.Format(c0, r0) : CellAddr.Format(c0, r0) + ":" + CellAddr.Format(c1, r1);
            var buf = new JsonObject();
            buf["$type"] = "CopyBufferObject";
            buf["range"] = range;
            buf["cells"] = cells.OrderBy(c => c.Row).ThenBy(c => c.Col).Select(c => (object)CopyCell(c)).ToList();
            return buf;
        }

        private static List<object> CopyCell(Cell c)
        {
            var raw = new List<object>(c.Raw);
            // Results are recomputed by the firmware; text cells carry their text, like Vision Suite's own buffers.
            raw[3] = c.IsText ? (object)c.Expression.Substring(1) : null;
            return raw;
        }

        /// <summary>Places a CopyBufferObject on the Windows clipboard in Vision Suite's cell format,
        /// plus a plain-text description. Returns a short status string.</summary>
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr owner);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool CloseClipboard();

        /// <summary>
        /// Null when the Windows clipboard can be used (opened and closed again, its content untouched); otherwise why
        /// not. Pastes go through the clipboard, so a build checks this before it changes anything in Vision Suite.
        /// </summary>
        public static string ClipboardProblem()
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                if (OpenClipboard(IntPtr.Zero)) { CloseClipboard(); return null; }
                Thread.Sleep(250);
            }
            // the lock screen (LockApp, LogonUI) keeps every program off the clipboard until the user signs in again
            if (Process.GetProcessesByName("LockApp").Length > 0 && Process.GetProcessesByName("LogonUI").Length > 0)
                return "Windows looks locked (the lock screen is up), and Windows keeps programs off the clipboard until you sign in again. Unlock the PC, then run this again.";
            return "Another program is holding the Windows clipboard (Access is denied). Close or restart the program that is copying or recording, or try again in a moment.";
        }

        public static string PutOnClipboard(string editorDir, JsonObject copyBuffer, string plainText)
        {
            var dll = Path.Combine(editorDir, "Cognex.InSight.dll");
            if (!File.Exists(dll)) throw new ToolException("In-Sight editor assembly not found: " + dll);
            var bytes = Encoding.UTF8.GetBytes(Json.Write(copyBuffer));

            ResolveEventHandler resolver = (s, e) =>
            {
                var n = new AssemblyName(e.Name).Name;
                var p = Path.Combine(editorDir, n + ".dll");
                return File.Exists(p) ? Assembly.LoadFrom(p) : null;
            };
            AppDomain.CurrentDomain.AssemblyResolve += resolver;
            try
            {
                var asm = Assembly.LoadFrom(dll);
                var type = asm.GetType(ClipboardTypeName, true);
                var payload = Activator.CreateInstance(type, new object[] { bytes });

                Exception failure = null;
                bool verified = false;
                var t = new Thread(() =>
                {
                    try
                    {
                        var data = new System.Windows.Forms.DataObject();
                        data.SetData(type.FullName, payload);
                        data.SetData(System.Windows.Forms.DataFormats.UnicodeText, plainText ?? "");
                        // another program (a clipboard manager, a chat app) can hold the clipboard for a moment: try a few times
                        for (int attempt = 0; attempt < 5 && !verified; attempt++)
                        {
                            try
                            {
                                if (attempt > 0) Thread.Sleep(400 * attempt);
                                System.Windows.Forms.Clipboard.SetDataObject(data, true, 10, 150);
                                var back = System.Windows.Forms.Clipboard.GetDataObject();
                                verified = back != null && back.GetDataPresent(type.FullName);
                                failure = null;
                            }
                            catch (System.Runtime.InteropServices.ExternalException ex) { failure = ex; }
                        }
                    }
                    catch (Exception ex) { failure = ex; }
                });
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
                t.Join(15000);
                if (failure != null) throw new ToolException("Could not write to the Windows clipboard: " + failure.Message);
                if (!verified) throw new ToolException("The clipboard did not keep the In-Sight cell data (another program may be holding the clipboard). Try again.");
                return "On clipboard: " + Json.AsString(copyBuffer["range"]) + " (" + ((List<object>)copyBuffer["cells"]).Count + " cells, " + bytes.Length + " bytes) using " + Path.GetFileName(editorDir) + " editor format.";
            }
            finally
            {
                AppDomain.CurrentDomain.AssemblyResolve -= resolver;
            }
        }
    }
}
