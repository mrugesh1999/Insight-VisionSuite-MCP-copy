using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace IsvsMcp
{
    /// <summary>Spreadsheet address helpers. In-Sight rows start at 0 (A0 is the first cell).</summary>
    public static class CellAddr
    {
        public const int MaxRows = 400;
        public const int MaxCols = 26;
        private static readonly Regex AddrRx = new Regex(@"^\$?([A-Za-z]{1,2})\$?(\d{1,4})$");

        public static bool TryParse(string addr, out int col, out int row)
        {
            col = row = -1;
            if (string.IsNullOrEmpty(addr)) return false;
            var m = AddrRx.Match(addr.Trim());
            if (!m.Success) return false;
            col = 0;
            foreach (char ch in m.Groups[1].Value.ToUpperInvariant()) col = col * 26 + (ch - 'A' + 1);
            col -= 1;
            row = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            return true;
        }

        public static string Format(int col, int row)
        {
            var letters = "";
            int c = col + 1;
            while (c > 0) { int r = (c - 1) % 26; letters = (char)('A' + r) + letters; c = (c - 1) / 26; }
            return letters + row.ToString(CultureInfo.InvariantCulture);
        }

        public static string Normalize(string addr)
        {
            int c, r;
            if (!TryParse(addr, out c, out r)) throw new ArgumentException("Invalid cell address '" + addr + "'");
            return Format(c, r);
        }

        /// <summary>Expands "A0", "A0:C5" or "A0,B2,C3:C9" into addresses.</summary>
        public static List<string> Expand(string spec)
        {
            var result = new List<string>();
            foreach (var part0 in spec.Split(','))
            {
                var part = part0.Trim();
                if (part.Length == 0) continue;
                var bits = part.Split(':');
                int c1, r1, c2, r2;
                if (!TryParse(bits[0], out c1, out r1)) throw new ArgumentException("Invalid cell address '" + bits[0] + "'");
                if (bits.Length == 1) { result.Add(Format(c1, r1)); continue; }
                if (!TryParse(bits[1], out c2, out r2)) throw new ArgumentException("Invalid cell address '" + bits[1] + "'");
                for (int r = Math.Min(r1, r2); r <= Math.Max(r1, r2); r++)
                    for (int c = Math.Min(c1, c2); c <= Math.Max(c1, c2); c++)
                        result.Add(Format(c, r));
            }
            return result;
        }

        public static bool InRange(string addr, string rangeSpec)
        {
            if (string.IsNullOrEmpty(rangeSpec)) return true;
            int c, r;
            if (!TryParse(addr, out c, out r)) return false;
            foreach (var part0 in rangeSpec.Split(','))
            {
                var bits = part0.Trim().Split(':');
                int c1, r1, c2, r2;
                if (!TryParse(bits[0], out c1, out r1)) continue;
                if (bits.Length == 1) { if (c == c1 && r == r1) return true; continue; }
                if (!TryParse(bits[1], out c2, out r2)) continue;
                if (c >= Math.Min(c1, c2) && c <= Math.Max(c1, c2) && r >= Math.Min(r1, r2) && r <= Math.Max(r1, r2)) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// One spreadsheet cell. Stored as a 12-element array:
    /// [0] address, [1] expression, [2] enable (1 or a cell reference), [3] cached result,
    /// [4] cell name, [5] editor state (control values, region bytes, model FileRef),
    /// [6] cell CSS style, [7] graphics style, [8] tool/snippet tag GUID, [9..11] reserved ints.
    /// </summary>
    public sealed class Cell
    {
        public readonly List<object> Raw;

        public Cell(List<object> raw)
        {
            Raw = raw;
            while (Raw.Count < 12) Raw.Add(Raw.Count >= 9 ? (object)new JsonNumber("0") : (Raw.Count == 5 || Raw.Count == 3 ? null : (object)""));
        }

        public static Cell Create(string address, string expression)
        {
            var raw = new List<object>
            {
                address, expression ?? "", new JsonNumber("1"), null, "", null, "", "", "",
                new JsonNumber("0"), new JsonNumber("0"), new JsonNumber("0")
            };
            return new Cell(raw);
        }

        public string Address { get { return Json.AsString(Raw[0]); } set { Raw[0] = value; } }
        public string Expression { get { return Json.AsString(Raw[1]) ?? ""; } set { Raw[1] = value ?? ""; } }
        public object Enable { get { return Raw[2]; } set { Raw[2] = value; } }
        public object Result { get { return Raw[3]; } set { Raw[3] = value; } }
        public string Name { get { return Json.AsString(Raw[4]) ?? ""; } set { Raw[4] = value ?? ""; } }
        public object State { get { return Raw[5]; } set { Raw[5] = value; } }
        public string Style { get { return Json.AsString(Raw[6]) ?? ""; } set { Raw[6] = value ?? ""; } }
        public string GraphicsStyle { get { return Json.AsString(Raw[7]) ?? ""; } set { Raw[7] = value ?? ""; } }
        public string Tag { get { return Json.AsString(Raw[8]) ?? ""; } set { Raw[8] = value ?? ""; } }

        public int Col { get { int c, r; CellAddr.TryParse(Address, out c, out r); return c; } }
        public int Row { get { int c, r; CellAddr.TryParse(Address, out c, out r); return r; } }

        public string EnableText
        {
            get
            {
                var n = Enable as JsonNumber;
                if (n != null) return n.Value != 0 ? "" : "disabled";
                var s = Enable as string;
                return s != null ? "enabled-if " + s : "";
            }
        }

        public bool IsText { get { return Expression.StartsWith("'"); } }

        public bool IsError
        {
            get
            {
                var o = Result as JsonObject;
                return o != null && o.Str("$type") == "Error";
            }
        }

        public string ErrorMessage
        {
            get
            {
                var o = Result as JsonObject;
                return o != null && o.Str("$type") == "Error" ? o.Str("message") : null;
            }
        }

        public string ResultSummary(int maxLen = 60)
        {
            return Summarize(Result, maxLen);
        }

        public static string Summarize(object v, int maxLen = 60)
        {
            if (v == null) return "";
            var n = v as JsonNumber;
            if (n != null)
            {
                double d = n.Value;
                if (d == Math.Floor(d) && Math.Abs(d) < 1e12) return ((long)d).ToString(CultureInfo.InvariantCulture);
                return d.ToString("G6", CultureInfo.InvariantCulture);
            }
            var s = v as string;
            if (s != null) return "\"" + Clip(s, maxLen) + "\"";
            if (v is bool) return (bool)v ? "true" : "false";
            var o = v as JsonObject;
            if (o != null)
            {
                var t = o.Str("$type");
                if (t == null) return o.Count == 0 ? "" : "{...}";
                if (t == "Error") return "#ERR " + Clip(o.Str("message") ?? "", maxLen) + " (" + o.Str("status") + ")";
                if (t == "Image")
                {
                    var name = o.Str("name");
                    return "Image" + (string.IsNullOrEmpty(name) ? "" : " [" + System.IO.Path.GetFileName(name) + "]");
                }
                return "<" + t + ">";
            }
            var l = v as List<object>;
            if (l != null) return "[" + l.Count + " items]";
            return Clip(v.ToString(), maxLen);
        }

        public static string Clip(string s, int max)
        {
            if (s == null) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length <= max ? s : s.Substring(0, Math.Max(0, max - 1)) + "…";
        }

        /// <summary>The cell's state in one line. <paramref name="file"/> returns an archive file by id, so an Edge AI
        /// dataset kept in a file can be counted too (null: inline data only).</summary>
        public string StateSummary(Func<string, byte[]> file = null)
        {
            var st = State;
            if (st == null) return "";
            var o = st as JsonObject;
            if (o != null)
            {
                var t = o.Str("$type");
                if (t == "FileRef") return "model data: " + o.Str("id");
                if (t == "Byte[]") return "binary state (" + o.Str("sz") + " bytes)";
                // Edge AI samples: one line instead of hundreds of '<i>...' keys
                if (EdgeAiState.IsDataset(o)) return EdgeAiState.Summary(o, file);
                if (t == null && o.Count > 0)
                {
                    var parts = o.Select(kv => kv.Key + "=" + Summarize(kv.Value, 30));
                    return string.Join(", ", parts.ToArray());
                }
                return t == null ? "" : "<" + t + ">";
            }
            return Summarize(st, 40);
        }

        public IEnumerable<string> Functions()
        {
            return Formula.FunctionNames(Expression);
        }
    }

    public sealed class Sheet
    {
        public readonly JsonObject Root;

        public Sheet(JsonObject root)
        {
            Root = root;
            if (Root.Arr("cells") == null) Root["cells"] = new List<object>();
        }

        public List<object> RawCells { get { return Root.Arr("cells"); } }

        public IEnumerable<Cell> Cells
        {
            get
            {
                foreach (var o in RawCells)
                {
                    var l = o as List<object>;
                    if (l != null && l.Count > 1) yield return new Cell(l);
                }
            }
        }

        public Cell Get(string address)
        {
            var a = CellAddr.Normalize(address);
            return Cells.FirstOrDefault(c => string.Equals(c.Address, a, StringComparison.OrdinalIgnoreCase));
        }

        public bool Remove(string address)
        {
            var a = CellAddr.Normalize(address);
            int idx = RawCells.FindIndex(o =>
            {
                var l = o as List<object>;
                return l != null && string.Equals(Json.AsString(l[0]), a, StringComparison.OrdinalIgnoreCase);
            });
            if (idx < 0) return false;
            RawCells.RemoveAt(idx);
            return true;
        }

        /// <summary>Gets an existing cell or inserts a new blank one in row-major order.</summary>
        public Cell GetOrCreate(string address)
        {
            var existing = Get(address);
            if (existing != null) return existing;
            var cell = Cell.Create(CellAddr.Normalize(address), "");
            RawCells.Add(cell.Raw);
            SortRowMajor();
            return cell;
        }

        public void Clear() { RawCells.Clear(); }

        public void SortRowMajor()
        {
            var sorted = RawCells
                .Select(o => o as List<object>)
                .Where(l => l != null)
                .OrderBy(l => { int c, r; CellAddr.TryParse(Json.AsString(l[0]), out c, out r); return r; })
                .ThenBy(l => { int c, r; CellAddr.TryParse(Json.AsString(l[0]), out c, out r); return c; })
                .Cast<object>()
                .ToList();
            RawCells.Clear();
            RawCells.AddRange(sorted);
        }

        public string Summary()
        {
            var cells = Cells.ToList();
            var sb = new StringBuilder();
            sb.Append(cells.Count).Append(" cells");
            int errors = cells.Count(c => c.IsError);
            if (errors > 0) sb.Append(", ").Append(errors).Append(" with cached errors");
            foreach (var k in new[] { "passFailCell", "passFailCondition", "timeout", "processingCores", "outputs" })
            {
                if (!Root.Has(k)) continue;
                var v = Json.AsString(Root[k]);
                if (!string.IsNullOrEmpty(v)) sb.Append(", ").Append(k).Append('=').Append(v);
            }
            return sb.ToString();
        }
    }
}
