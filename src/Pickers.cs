using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace IsvsMcp
{
    /// <summary>
    /// Native Windows pickers shown on the user's desktop, in front of Claude: the modern folder picker
    /// (IFileOpenDialog with FOS_PICKFOLDERS) and the standard file picker. The connector runs on the user's own
    /// PC, so a dialog is the simplest way for anyone to point it at a job, account folder or image folder.
    /// </summary>
    public static class Pickers
    {
        /// <summary>Shows the picker and returns the chosen path, or null if the user cancelled.</summary>
        public static string Pick(bool folder, string title, string startIn, string filter)
        {
            string result = null;
            Exception failure = null;
            var t = new Thread(() =>
            {
                try
                {
                    using (var owner = new Form
                    {
                        TopMost = true, ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, Opacity = 0,
                        StartPosition = FormStartPosition.CenterScreen, Size = new System.Drawing.Size(1, 1)
                    })
                    {
                        owner.Show();
                        owner.Activate();
                        result = folder ? PickFolder(owner.Handle, title, startIn) : PickFile(owner, title, startIn, filter);
                    }
                }
                catch (Exception ex) { failure = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (failure != null) throw new ToolException("Could not show the Windows " + (folder ? "folder" : "file") + " picker: " + failure.Message);
            return result;
        }

        private static string PickFile(IWin32Window owner, string title, string startIn, string filter)
        {
            using (var d = new OpenFileDialog { Title = title ?? "Choose a file", Filter = filter ?? "All files (*.*)|*.*", CheckFileExists = true, RestoreDirectory = true })
            {
                if (!string.IsNullOrEmpty(startIn) && Directory.Exists(startIn)) d.InitialDirectory = startIn;
                return d.ShowDialog(owner) == DialogResult.OK ? d.FileName : null;
            }
        }

        private static string PickFolder(IntPtr owner, string title, string startIn)
        {
            var dialog = (IFileDialog)new FileOpenDialogRcw();
            try
            {
                uint opts;
                dialog.GetOptions(out opts);
                dialog.SetOptions(opts | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);
                if (!string.IsNullOrEmpty(title)) dialog.SetTitle(title);
                if (!string.IsNullOrEmpty(startIn) && Directory.Exists(startIn))
                {
                    var iid = typeof(IShellItem).GUID;
                    IShellItem folderItem;
                    if (SHCreateItemFromParsingName(startIn, IntPtr.Zero, ref iid, out folderItem) == 0 && folderItem != null) dialog.SetFolder(folderItem);
                }
                var hr = dialog.Show(owner);
                if (hr != 0) return null; // cancelled (HRESULT_FROM_WIN32(ERROR_CANCELLED)) or failed
                IShellItem item;
                dialog.GetResult(out item);
                string path;
                item.GetDisplayName(SIGDN_FILESYSPATH, out path);
                return path;
            }
            finally { Marshal.ReleaseComObject(dialog); }
        }

        private const uint FOS_PICKFOLDERS = 0x20, FOS_FORCEFILESYSTEM = 0x40, FOS_PATHMUSTEXIST = 0x800;
        private const uint SIGDN_FILESYSPATH = 0x80058000;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, out IShellItem item);

        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        private class FileOpenDialogRcw { }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint count, IntPtr filterSpec);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
            void AddPlace(IShellItem item, int where);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string ext);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr filter);
        }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint sigdn, [MarshalAs(UnmanagedType.LPWStr)] out string name);
            void GetAttributes(uint mask, out uint attributes);
            void Compare(IShellItem other, uint hint, out int order);
        }
    }
}
