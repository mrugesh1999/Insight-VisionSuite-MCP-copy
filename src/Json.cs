using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace IsvsMcp
{
    /// <summary>A JSON number that keeps its original literal so unchanged values round-trip byte-for-byte.</summary>
    public sealed class JsonNumber
    {
        public readonly string Raw;

        public JsonNumber(string raw) { Raw = raw; }

        public double Value
        {
            get { return double.Parse(Raw, NumberStyles.Float, CultureInfo.InvariantCulture); }
        }

        public static JsonNumber From(long value)
        {
            return new JsonNumber(value.ToString(CultureInfo.InvariantCulture));
        }

        public static JsonNumber From(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return new JsonNumber("0");
            if (Math.Abs(value) < 1e15 && value == Math.Floor(value))
                return new JsonNumber(((long)value).ToString(CultureInfo.InvariantCulture) + ".0");
            return new JsonNumber(value.ToString("R", CultureInfo.InvariantCulture));
        }

        public override string ToString() { return Raw; }
    }

    /// <summary>Insertion-ordered JSON object.</summary>
    public sealed class JsonObject : IEnumerable<KeyValuePair<string, object>>
    {
        private readonly List<string> _keys = new List<string>();
        private readonly Dictionary<string, object> _map = new Dictionary<string, object>(StringComparer.Ordinal);

        public object this[string key]
        {
            get { object v; return _map.TryGetValue(key, out v) ? v : null; }
            set
            {
                if (!_map.ContainsKey(key)) _keys.Add(key);
                _map[key] = value;
            }
        }

        public int Count { get { return _keys.Count; } }
        public IList<string> Keys { get { return _keys; } }
        public bool Has(string key) { return _map.ContainsKey(key); }

        public void Remove(string key)
        {
            if (_map.Remove(key)) _keys.Remove(key);
        }

        public string Str(string key, string fallback = null)
        {
            var v = this[key];
            return v == null ? fallback : Json.AsString(v);
        }

        public double Num(string key, double fallback = 0)
        {
            var v = this[key];
            return v == null ? fallback : Json.AsDouble(v, fallback);
        }

        public bool Bool(string key, bool fallback = false)
        {
            var v = this[key];
            if (v is bool) return (bool)v;
            if (v is JsonNumber) return ((JsonNumber)v).Value != 0;
            return fallback;
        }

        public JsonObject Obj(string key) { return this[key] as JsonObject; }
        public List<object> Arr(string key) { return this[key] as List<object>; }

        public IEnumerator<KeyValuePair<string, object>> GetEnumerator()
        {
            foreach (var k in _keys) yield return new KeyValuePair<string, object>(k, _map[k]);
        }

        IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
    }

    public sealed class JsonException : Exception
    {
        public JsonException(string message) : base(message) { }
    }

    /// <summary>Minimal JSON reader/writer. Objects are JsonObject, arrays List&lt;object&gt;,
    /// numbers JsonNumber, strings string, booleans bool, null is null.</summary>
    public static class Json
    {
        // ---------------------------------------------------------------- parse

        public static object Parse(string text)
        {
            int i = 0;
            SkipWs(text, ref i);
            var v = ParseValue(text, ref i);
            SkipWs(text, ref i);
            if (i != text.Length) throw new JsonException("Unexpected trailing content at " + i);
            return v;
        }

        public static object Parse(byte[] utf8)
        {
            var s = Encoding.UTF8.GetString(utf8);
            if (s.Length > 0 && s[0] == '﻿') s = s.Substring(1);
            return Parse(s);
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
        }

        private static object ParseValue(string s, ref int i)
        {
            if (i >= s.Length) throw new JsonException("Unexpected end of JSON");
            char c = s[i];
            if (c == '{') return ParseObject(s, ref i);
            if (c == '[') return ParseArray(s, ref i);
            if (c == '"') return ParseString(s, ref i);
            if (c == 't' && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (c == 'f' && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (c == 'n' && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber(s, ref i);
            throw new JsonException("Unexpected character '" + c + "' at " + i);
        }

        private static JsonObject ParseObject(string s, ref int i)
        {
            var obj = new JsonObject();
            i++;
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return obj; }
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != '"') throw new JsonException("Expected property name at " + i);
                var key = ParseString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new JsonException("Expected ':' at " + i);
                i++;
                SkipWs(s, ref i);
                obj[key] = ParseValue(s, ref i);
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == '}') { i++; return obj; }
                throw new JsonException("Expected ',' or '}' at " + i);
            }
        }

        private static List<object> ParseArray(string s, ref int i)
        {
            var list = new List<object>();
            i++;
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return list; }
            while (true)
            {
                SkipWs(s, ref i);
                list.Add(ParseValue(s, ref i));
                SkipWs(s, ref i);
                if (i < s.Length && s[i] == ',') { i++; continue; }
                if (i < s.Length && s[i] == ']') { i++; return list; }
                throw new JsonException("Expected ',' or ']' at " + i);
            }
        }

        private static string ParseString(string s, ref int i)
        {
            i++; // opening quote
            var sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) break;
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new JsonException("Bad \\u escape");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: throw new JsonException("Bad escape \\" + e);
                }
            }
            throw new JsonException("Unterminated string");
        }

        private static JsonNumber ParseNumber(string s, ref int i)
        {
            int start = i;
            if (s[i] == '-') i++;
            while (i < s.Length)
            {
                char c = s[i];
                if ((c >= '0' && c <= '9') || c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-') i++;
                else break;
            }
            return new JsonNumber(s.Substring(start, i - start));
        }

        // ---------------------------------------------------------------- write

        public static string Write(object value, bool pretty = false)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value, pretty, 0);
            return sb.ToString();
        }

        private static void Indent(StringBuilder sb, int level)
        {
            sb.Append('\n');
            sb.Append(' ', level * 2);
        }

        private static void WriteValue(StringBuilder sb, object v, bool pretty, int level)
        {
            if (v == null) { sb.Append("null"); return; }
            var str = v as string;
            if (str != null) { WriteString(sb, str); return; }
            var num = v as JsonNumber;
            if (num != null) { sb.Append(num.Raw); return; }
            if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
            if (v is int || v is long || v is short || v is byte) { sb.Append(Convert.ToInt64(v).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is double || v is float || v is decimal) { sb.Append(JsonNumber.From(Convert.ToDouble(v)).Raw); return; }
            var obj = v as JsonObject;
            if (obj != null)
            {
                sb.Append('{');
                bool first = true;
                foreach (var kv in obj)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    if (pretty) Indent(sb, level + 1);
                    WriteString(sb, kv.Key);
                    sb.Append(pretty ? ": " : ":");
                    WriteValue(sb, kv.Value, pretty, level + 1);
                }
                if (pretty && obj.Count > 0) Indent(sb, level);
                sb.Append('}');
                return;
            }
            var list = v as IList;
            if (list != null)
            {
                sb.Append('[');
                for (int k = 0; k < list.Count; k++)
                {
                    if (k > 0) sb.Append(',');
                    if (pretty) Indent(sb, level + 1);
                    WriteValue(sb, list[k], pretty, level + 1);
                }
                if (pretty && list.Count > 0) Indent(sb, level);
                sb.Append(']');
                return;
            }
            var dict = v as IDictionary<string, object>;
            if (dict != null)
            {
                var o = new JsonObject();
                foreach (var kv in dict) o[kv.Key] = kv.Value;
                WriteValue(sb, o, pretty, level);
                return;
            }
            WriteString(sb, v.ToString());
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // ---------------------------------------------------------------- helpers

        public static string AsString(object v)
        {
            if (v == null) return null;
            var s = v as string;
            if (s != null) return s;
            var n = v as JsonNumber;
            if (n != null) return n.Raw;
            if (v is bool) return (bool)v ? "true" : "false";
            return Write(v);
        }

        public static double AsDouble(object v, double fallback = 0)
        {
            var n = v as JsonNumber;
            if (n != null) return n.Value;
            var s = v as string;
            double d;
            if (s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            if (v is bool) return (bool)v ? 1 : 0;
            if (v is int || v is long || v is double) return Convert.ToDouble(v);
            return fallback;
        }

        public static int AsInt(object v, int fallback = 0)
        {
            return (int)Math.Round(AsDouble(v, fallback));
        }

        public static JsonObject Obj(params object[] keyValues)
        {
            var o = new JsonObject();
            for (int k = 0; k + 1 < keyValues.Length; k += 2) o[(string)keyValues[k]] = keyValues[k + 1];
            return o;
        }

        public static List<object> Arr(params object[] items)
        {
            return new List<object>(items);
        }
    }
}
