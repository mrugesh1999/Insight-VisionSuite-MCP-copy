using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;

namespace IsvsMcp
{
    /// <summary>
    /// Text of a PDF through the PDF filter built into Windows 8 and later (Windows.Data.Pdf.dll, the one Windows Search
    /// uses), so no PDF library ships with the connector. Some PDFs come out without the spaces between words; the
    /// reference search compares text with spaces removed, so that still matches. Runs on its own MTA thread (the filter
    /// does not work from an STA thread).
    /// </summary>
    public static class PdfText
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct FULLPROPSPEC { public Guid guidPropSet; public uint ulKind; public IntPtr propid; }

        [StructLayout(LayoutKind.Sequential)]
        private struct STAT_CHUNK
        {
            public uint idChunk; public int breakType; public int flags; public uint locale;
            public FULLPROPSPEC attribute; public uint idChunkSource; public uint cwcStartSource; public uint cwcLenSource;
        }

        [ComImport, Guid("89BCB740-6119-101A-BCB7-00DD010655AF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFilter
        {
            [PreserveSig] int Init(uint grfFlags, uint cAttributes, IntPtr aAttributes, out uint pdwFlags);
            [PreserveSig] int GetChunk(out STAT_CHUNK pStat);
            [PreserveSig] int GetText(ref uint pcwcBuffer, IntPtr awcBuffer);
            [PreserveSig] int GetValue(out IntPtr ppPropValue);
            [PreserveSig] int BindRegion(IntPtr origPos, ref Guid riid, out IntPtr ppunk);
        }

        [ComImport, Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IInitializeWithStream { [PreserveSig] int Initialize(IStream pstream, uint grfMode); }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        private static extern int SHCreateStreamOnFileEx(string pszFile, uint grfMode, uint dwAttributes, bool fCreate, IStream pstmTemplate, out IStream ppstm);

        /// <summary>The Windows PDF filter's class id (registered for .pdf by Windows itself).</summary>
        private static readonly Guid PdfFilterClsid = new Guid("6C337B26-3E38-4F98-813B-FBA18BAB64F5");

        /// <summary>Extracts the text of a PDF, paragraphs separated by blank lines. Throws on failure.</summary>
        public static string Extract(string path, int timeoutMs = 120000)
        {
            string text = null;
            Exception error = null;
            var th = new Thread(() =>
            {
                try { text = ExtractOnThisThread(path); }
                catch (Exception ex) { error = ex; }
            });
            th.SetApartmentState(ApartmentState.MTA);
            th.IsBackground = true;
            th.Start();
            if (!th.Join(timeoutMs)) throw new TimeoutException("Reading " + path + " took longer than " + timeoutMs / 1000 + " s.");
            if (error != null) throw error;
            return text ?? "";
        }

        private static string ExtractOnThisThread(string path)
        {
            var type = Type.GetTypeFromCLSID(PdfFilterClsid, false);
            if (type == null) throw new InvalidOperationException("The Windows PDF filter is not available on this PC.");
            object o = Activator.CreateInstance(type);
            IStream stm = null;
            IntPtr buf = IntPtr.Zero;
            try
            {
                var init = o as IInitializeWithStream;
                var filter = o as IFilter;
                if (init == null || filter == null) throw new InvalidOperationException("Unexpected PDF filter interfaces.");
                int hr = SHCreateStreamOnFileEx(path, 0x20 /* STGM_READ | STGM_SHARE_DENY_WRITE */, 0, false, null, out stm);
                if (hr != 0) throw new InvalidOperationException("Cannot open " + path + " (0x" + hr.ToString("X8") + ").");
                hr = init.Initialize(stm, 0);
                if (hr != 0) throw new InvalidOperationException("The PDF filter could not read " + path + " (0x" + hr.ToString("X8") + ").");
                uint flags;
                // canonical paragraphs, hard line breaks, hyphens, spaces
                hr = filter.Init(1 | 2 | 4 | 8, 0, IntPtr.Zero, out flags);
                if (hr != 0) throw new InvalidOperationException("PDF filter Init failed (0x" + hr.ToString("X8") + ").");
                const int cap = 16384;
                buf = Marshal.AllocHGlobal(cap * 2 + 2);
                var sb = new StringBuilder();
                while (true)
                {
                    STAT_CHUNK st;
                    hr = filter.GetChunk(out st);
                    if (hr != 0) break;                    // FILTER_E_END_OF_CHUNKS (or an error: keep what we have)
                    if ((st.flags & 1) == 0) continue;     // properties, not text
                    if (sb.Length > 0) sb.Append("\n\n");
                    while (true)
                    {
                        uint n = cap;
                        hr = filter.GetText(ref n, buf);
                        if (n > 0) sb.Append(Marshal.PtrToStringUni(buf, (int)n));
                        if (hr != 0) break;               // FILTER_E_NO_MORE_TEXT / FILTER_S_LAST_TEXT
                    }
                    if (sb.Length > 20000000) break;
                }
                return sb.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
            }
            finally
            {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                if (stm != null) Marshal.ReleaseComObject(stm);
                Marshal.ReleaseComObject(o);
            }
        }
    }
}
