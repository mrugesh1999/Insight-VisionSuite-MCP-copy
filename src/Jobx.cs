using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace IsvsMcp
{
    public sealed class TarEntry
    {
        public string Name;
        public byte[] Data;

        public TarEntry(string name, byte[] data) { Name = name; Data = data; }
    }

    /// <summary>
    /// Reader/writer for the tar layout used by .jobx and .cxdx files: classic V7 headers
    /// (no ustar magic), mode 664, uid 0, empty gid, mtime 0, terminated by two zero blocks.
    /// </summary>
    public static class Tar
    {
        public static List<TarEntry> Read(byte[] bytes)
        {
            var entries = new List<TarEntry>();
            int pos = 0;
            while (pos + 512 <= bytes.Length)
            {
                bool allZero = true;
                for (int k = 0; k < 512; k++) if (bytes[pos + k] != 0) { allZero = false; break; }
                if (allZero) break;

                string name = ReadStr(bytes, pos, 100);
                long size = ReadOctal(bytes, pos + 124, 12);
                char type = (char)bytes[pos + 156];
                // POSIX ustar ("ustar\0") has a name prefix at 345; GNU ("ustar  ") uses that space for other fields.
                bool posixUstar = ReadStr(bytes, pos + 257, 6) == "ustar" && bytes[pos + 262] == 0;
                if (posixUstar)
                {
                    string prefix = ReadStr(bytes, pos + 345, 155);
                    if (prefix.Length > 0) name = prefix + "/" + name;
                }
                pos += 512;
                if (size < 0 || pos + size > bytes.Length) throw new InvalidDataException("Truncated archive entry '" + name + "'");
                if (type == '0' || type == '\0')
                {
                    var data = new byte[size];
                    Buffer.BlockCopy(bytes, pos, data, 0, (int)size);
                    entries.Add(new TarEntry(name, data));
                }
                pos += (int)((size + 511) / 512 * 512);
            }
            return entries;
        }

        /// <summary>One entry of an archive file, read without loading the others (a job with Edge AI data can be tens of
        /// MB); null when the archive has no such entry.</summary>
        public static byte[] ReadEntry(string path, string entryName)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var h = new byte[512];
                while (ReadFully(fs, h) == 512)
                {
                    bool allZero = true;
                    for (int k = 0; k < 512; k++) if (h[k] != 0) { allZero = false; break; }
                    if (allZero) return null;
                    string name = ReadStr(h, 0, 100);
                    if (ReadStr(h, 257, 6) == "ustar" && h[262] == 0)
                    {
                        string prefix = ReadStr(h, 345, 155);
                        if (prefix.Length > 0) name = prefix + "/" + name;
                    }
                    long size = ReadOctal(h, 124, 12);
                    if (size < 0 || size > fs.Length - fs.Position) throw new InvalidDataException("Truncated archive entry '" + name + "'");
                    if (name == entryName && (h[156] == '0' || h[156] == 0))
                    {
                        var data = new byte[size];
                        if (ReadFully(fs, data) != size) throw new InvalidDataException("Truncated archive entry '" + name + "'");
                        return data;
                    }
                    fs.Seek((size + 511) / 512 * 512, SeekOrigin.Current);
                }
                return null;
            }
        }

        private static int ReadFully(Stream s, byte[] buffer)
        {
            int got = 0;
            while (got < buffer.Length)
            {
                int n = s.Read(buffer, got, buffer.Length - got);
                if (n <= 0) break;
                got += n;
            }
            return got;
        }

        public static byte[] Write(IEnumerable<TarEntry> entries)
        {
            using (var ms = new MemoryStream())
            {
                foreach (var e in entries)
                {
                    var nameBytes = Encoding.ASCII.GetBytes(e.Name);
                    if (nameBytes.Length > 100) throw new InvalidDataException("Entry name too long: " + e.Name);
                    var h = new byte[512];
                    Buffer.BlockCopy(nameBytes, 0, h, 0, nameBytes.Length);
                    PutAscii(h, 100, "664");
                    PutAscii(h, 108, "0");
                    PutAscii(h, 124, Convert.ToString(e.Data.LongLength, 8));
                    PutAscii(h, 136, "0");
                    h[156] = (byte)'0';
                    for (int k = 148; k < 156; k++) h[k] = (byte)' ';
                    long sum = 0;
                    for (int k = 0; k < 512; k++) sum += h[k];
                    var chk = Convert.ToString(sum, 8).PadLeft(6, '0');
                    PutAscii(h, 148, chk);
                    h[154] = 0;
                    h[155] = (byte)' ';
                    ms.Write(h, 0, 512);
                    ms.Write(e.Data, 0, e.Data.Length);
                    int pad = (int)((512 - e.Data.LongLength % 512) % 512);
                    if (pad > 0) ms.Write(new byte[pad], 0, pad);
                }
                ms.Write(new byte[1024], 0, 1024);
                return ms.ToArray();
            }
        }

        private static void PutAscii(byte[] buf, int offset, string s)
        {
            var b = Encoding.ASCII.GetBytes(s);
            Buffer.BlockCopy(b, 0, buf, offset, b.Length);
        }

        private static string ReadStr(byte[] b, int offset, int len)
        {
            int end = offset;
            while (end < offset + len && b[end] != 0) end++;
            return Encoding.ASCII.GetString(b, offset, end - offset);
        }

        private static long ReadOctal(byte[] b, int offset, int len)
        {
            var s = ReadStr(b, offset, len).Trim(' ', '\0');
            if (s.Length == 0) return 0;
            return Convert.ToInt64(s, 8);
        }
    }

    /// <summary>
    /// Sheet payloads inside .jobx/.cxdx are XOR-obfuscated with a repeating 4-byte key.
    /// The key is recovered from the known plaintext prefix '{"$t' rather than hard-coded.
    /// </summary>
    public static class SheetCodec
    {
        private static readonly byte[] Prefix = Encoding.ASCII.GetBytes("{\"$t");

        public static bool IsPlainJson(byte[] raw)
        {
            return raw.Length >= 4 && raw[0] == Prefix[0] && raw[1] == Prefix[1] && raw[2] == Prefix[2] && raw[3] == Prefix[3];
        }

        public static byte[] DeriveKey(byte[] raw)
        {
            if (raw.Length < 4) throw new InvalidDataException("Sheet payload too short");
            var key = new byte[4];
            for (int k = 0; k < 4; k++) key[k] = (byte)(raw[k] ^ Prefix[k]);
            return key;
        }

        public static byte[] Apply(byte[] data, byte[] key)
        {
            var o = new byte[data.Length];
            for (int k = 0; k < data.Length; k++) o[k] = (byte)(data[k] ^ key[k & 3]);
            return o;
        }
    }

    /// <summary>An In-Sight job (.jobx) or snippet (.cxdx) archive loaded in memory.</summary>
    public sealed class JobArchive
    {
        public string SourcePath;
        public bool IsSnippet;
        public List<TarEntry> Entries;
        public JsonObject Manifest;            // Job.json (jobs only)
        public byte[] SheetKey;                // XOR key used by this archive's sheets
        public readonly Dictionary<string, Sheet> Sheets = new Dictionary<string, Sheet>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> SheetEntryNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public bool HasSignature
        {
            get { return Entries.Any(e => e.Name == "Job.json.sig" || e.Name == "snippet.json.sig"); }
        }

        public TarEntry Find(string name)
        {
            return Entries.FirstOrDefault(e => e.Name == name);
        }

        /// <summary>The bytes of a file a cell state refers to (FileRef id, e.g. "data/&lt;hex&gt;"), or null.</summary>
        public byte[] FileData(string id)
        {
            var e = Find(id);
            return e == null ? null : e.Data;
        }

        public static JobArchive Load(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var a = FromBytes(bytes);
            a.SourcePath = path;
            a.IsSnippet = a.Find("snippet.json") != null;
            return a;
        }

        /// <summary>Only Job.json of a .jobx (camera, firmware and job version), without the sheets and data files; null
        /// when the file has none or cannot be read.</summary>
        public static JsonObject ReadManifest(string path)
        {
            try
            {
                var data = Tar.ReadEntry(path, "Job.json");
                return data == null ? null : Json.Parse(data) as JsonObject;
            }
            catch (Exception) { return null; }
        }

        public static JobArchive FromBytes(byte[] bytes)
        {
            var a = new JobArchive();
            a.Entries = Tar.Read(bytes);
            var jobJson = a.Find("Job.json");
            if (jobJson != null)
            {
                a.Manifest = Json.Parse(jobJson.Data) as JsonObject;
                var sheets = a.Manifest == null ? null : a.Manifest.Obj("Sheets");
                if (sheets != null)
                {
                    foreach (var kv in sheets)
                    {
                        var fref = kv.Value as JsonObject;
                        var id = fref == null ? null : fref.Str("id");
                        var entry = id == null ? null : a.Find(id);
                        if (entry == null) continue;
                        a.Sheets[kv.Key] = a.DecodeSheet(entry.Data);
                        a.SheetEntryNames[kv.Key] = entry.Name;
                    }
                }
            }
            var snip = a.Find("snippet.json");
            if (snip != null)
            {
                a.Sheets["Snippet"] = a.DecodeSheet(snip.Data);
                a.SheetEntryNames["Snippet"] = "snippet.json";
            }
            return a;
        }

        private Sheet DecodeSheet(byte[] raw)
        {
            byte[] plain;
            if (SheetCodec.IsPlainJson(raw)) plain = raw;
            else
            {
                var key = SheetCodec.DeriveKey(raw);
                if (SheetKey == null) SheetKey = key;
                plain = SheetCodec.Apply(raw, key);
            }
            var root = Json.Parse(plain) as JsonObject;
            if (root == null) throw new InvalidDataException("Sheet payload is not a JSON object");
            return new Sheet(root);
        }

        public byte[] EncodeSheet(Sheet sheet)
        {
            var plain = Encoding.UTF8.GetBytes(Json.Write(sheet.Root));
            return SheetKey == null ? plain : SheetCodec.Apply(plain, SheetKey);
        }

        public string Range
        {
            get
            {
                var r = Find("range");
                return r == null ? null : Encoding.UTF8.GetString(r.Data).Trim();
            }
        }

        public static string Sha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                var h = sha.ComputeHash(data);
                var sb = new StringBuilder(64);
                foreach (var b in h) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }
    }
}
