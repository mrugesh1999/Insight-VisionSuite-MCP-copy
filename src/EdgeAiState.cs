using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace IsvsMcp
{
    /// <summary>
    /// A short, read-only look at what an Edge AI (or ViDi EL / OneVision) cell keeps in its state: the training
    /// samples, their labels and the model. A classifier keeps one '&lt;i&gt;id' / '&lt;i&gt;data' group per sample plus
    /// num_images; its labels are in classification_dataset_bv and its unlabelled samples in common_dataset_bv (small
    /// protobuf messages, inline as Byte[] or in an archive file). Segment and anomaly tools keep an 'images' list.
    /// Anything that cannot be read is left out of the summary rather than guessed.
    /// </summary>
    public static class EdgeAiState
    {
        // Toolchain: the OneVision toolchain function (same state as OneVision: the downloaded toolchain archive)
        private static readonly Regex LearnedToolRx = new Regex(@"^\s*=?\s*((EdgeAI|ViDiEL|OneVision)\w*|Toolchain)\s*\(", RegexOptions.IgnoreCase);
        private static readonly Regex SampleIdRx = new Regex(@"^\d+id$");

        /// <summary>An Edge AI, ViDi EL or OneVision tool: its samples, labels and model live in the cell's state.</summary>
        public static bool IsLearnedTool(string expression)
        {
            return LearnedToolRx.IsMatch(expression ?? "");
        }

        /// <summary>A state that holds Edge AI samples ('&lt;i&gt;id' keys, num_images or images).</summary>
        public static bool IsDataset(JsonObject o)
        {
            return o != null && o.Str("$type") == null && (o.Has("num_images") || o.Arr("images") != null || o.Keys.Any(k => SampleIdRx.IsMatch(k)));
        }

        /// <summary>
        /// One line for read_job, e.g. "Edge AI state: 46 samples (36 labelled: NG 20, OK 16; 10 unlabelled), 282x211 px
        /// each, model data, fails on NG". <paramref name="file"/> returns an archive file by id (null: inline data only).
        /// </summary>
        public static string Summary(JsonObject o, Func<string, byte[]> file)
        {
            var sb = new StringBuilder("Edge AI state: ").Append(Counts(o, file));
            int w = Json.AsInt(o["0width"], 0), h = Json.AsInt(o["0height"], 0);
            if (w > 0 && h > 0) sb.Append(", ").Append(w).Append('x').Append(h).Append(" px each");
            sb.Append(HasModel(o) ? ", model data" : ", no trained model");
            var failing = FailingClasses(o);
            if (failing.Count > 0) sb.Append(", fails on ").Append(string.Join(", ", failing.ToArray()));
            return sb.ToString();
        }

        /// <summary>
        /// What a cell that holds trained or labelled data holds, for a refusal message, e.g. "an Edge AI classifier with
        /// 46 samples (36 labelled: NG 20, OK 16; 10 unlabelled) and its trained model" or "a trained pattern
        /// (TrainPatMaxPattern)".
        /// </summary>
        public static string Holds(Cell c, Func<string, byte[]> file)
        {
            var fn = Regex.Match(c.Expression ?? "", @"^\s*=?\s*(\w+)\s*\(").Groups[1].Value;
            var o = c.State as JsonObject;
            if (IsLearnedTool(c.Expression))
            {
                if (fn.StartsWith("OneVision", StringComparison.OrdinalIgnoreCase) || fn.Equals("Toolchain", StringComparison.OrdinalIgnoreCase))
                    return "a OneVision toolchain and its trained models (" + fn + ")";
                string kind = fn.IndexOf("Classify", StringComparison.OrdinalIgnoreCase) >= 0 ? "classifier"
                    : fn.IndexOf("Segment", StringComparison.OrdinalIgnoreCase) >= 0 ? "segmenter"
                    : fn.IndexOf("Anomaly", StringComparison.OrdinalIgnoreCase) >= 0 ? "anomaly detector"
                    : fn.IndexOf("Read", StringComparison.OrdinalIgnoreCase) >= 0 ? "reader" : "tool";
                string tool = fn.StartsWith("ViDiEL", StringComparison.OrdinalIgnoreCase) ? "a ViDi EL " + kind : "an Edge AI " + kind;
                if (o == null || !IsDataset(o)) return tool + " with its training data (" + fn + ")";
                return tool + " with " + Counts(o, file) + (HasModel(o) ? " and its trained model" : " (not trained yet)");
            }
            if (Regex.IsMatch(fn, @"^LatchImage$", RegexOptions.IgnoreCase)) return "a latched image (LatchImage)";
            if (Regex.IsMatch(fn, @"^Train", RegexOptions.IgnoreCase)) return "a trained pattern or model (" + fn + ")";
            if (Regex.IsMatch(fn, @"^Script$", RegexOptions.IgnoreCase)) return "a script (its code is stored with the job)";
            if (o != null && IsDataset(o)) return "Edge AI samples: " + Counts(o, file);
            return "data stored with the job" + (fn.Length > 0 ? " (" + fn + ")" : "");
        }

        /// <summary>A classifier's classes with their labelled samples, in the tool's order, and its unlabelled samples
        /// (<paramref name="unlabelled"/>, null when that cannot be read); null when the labels cannot be read (no state,
        /// an untouched tool).</summary>
        public static List<KeyValuePair<string, int>> ClassCounts(JsonObject o, Func<string, byte[]> file, out int? unlabelled)
        {
            unlabelled = null;
            if (o == null) return null;
            unlabelled = Unlabelled(o, file);
            return Labels(o, file);
        }

        /// <summary>How many samples a tool's state holds (0 for no state).</summary>
        public static int SampleCount(JsonObject o)
        {
            return o == null ? 0 : Samples(o);
        }

        /// <summary>"46 samples (36 labelled: NG 20, OK 16; 10 unlabelled)", or just "46 samples" when the labels cannot be read.</summary>
        public static string Counts(JsonObject o, Func<string, byte[]> file)
        {
            int n = Samples(o);
            var text = n + (n == 1 ? " sample" : " samples");
            var labels = Labels(o, file);
            int? unlabelled = Unlabelled(o, file);
            if (labels != null)
            {
                int labelled = labels.Sum(kv => kv.Value);
                if (!unlabelled.HasValue) unlabelled = Math.Max(0, n - labelled);
                return text + " (" + labelled + " labelled" + (labels.Count > 0 ? ": " + string.Join(", ", labels.Select(kv => kv.Key + " " + kv.Value).ToArray()) : "") +
                       "; " + unlabelled.Value + " unlabelled)";
            }
            if (unlabelled.HasValue && unlabelled.Value <= n) return text + " (" + (n - unlabelled.Value) + " labelled, " + unlabelled.Value + " unlabelled)";
            return text;
        }

        private static int Samples(JsonObject o)
        {
            if (o.Has("num_images")) return Json.AsInt(o["num_images"], 0);
            var images = o.Arr("images");
            if (images != null) return images.Count;
            return o.Keys.Count(k => SampleIdRx.IsMatch(k));
        }

        private static bool HasModel(JsonObject o)
        {
            return o.Has("training_artifact") || o.Has("training_result_bv");
        }

        private static List<string> FailingClasses(JsonObject o)
        {
            var v = o["tool_failing_classes"];
            var l = v as List<object>;
            if (l != null) return l.Select(Json.AsString).Where(s => !string.IsNullOrEmpty(s)).ToList();
            var s1 = v as string;
            return string.IsNullOrEmpty(s1) ? new List<string>() : new List<string> { s1 };
        }

        /// <summary>Samples per label, in the order of the tool's classes (a class with no sample shows 0); null when the labels cannot be read.</summary>
        private static List<KeyValuePair<string, int>> Labels(JsonObject o, Func<string, byte[]> file)
        {
            // anomaly tools: 'labels' lines up with 'images', 0 = OK and 1 = NG
            var flags = o.Arr("labels");
            if (flags != null && o.Arr("images") != null)
            {
                int ok = flags.Count(x => Json.AsInt(x, -1) == 0), ng = flags.Count(x => Json.AsInt(x, -1) == 1);
                return new List<KeyValuePair<string, int>> { new KeyValuePair<string, int>("OK", ok), new KeyValuePair<string, int>("NG", ng) };
            }
            var data = Blob(o["classification_dataset_bv"], file);
            if (data == null) return null;
            try
            {
                var classes = new List<string>();
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                var seen = new List<string>();
                foreach (var f in Fields(data))
                {
                    var body = f.Value as byte[];
                    if (body == null) continue;
                    if (f.Key == 10)
                    {
                        // Class { 1: name }
                        var name = Text(First(body, 1));
                        if (!string.IsNullOrEmpty(name) && !classes.Contains(name)) classes.Add(name);
                    }
                    else if (f.Key == 1)
                    {
                        // Entry { 1: id, 2: View { 1: id, 2: label } }
                        var view = First(body, 2);
                        var label = view == null ? null : Text(First(view, 2));
                        if (string.IsNullOrEmpty(label)) label = "(no label)";
                        int n;
                        counts.TryGetValue(label, out n);
                        counts[label] = n + 1;
                        if (!seen.Contains(label)) seen.Add(label);
                    }
                }
                var result = new List<KeyValuePair<string, int>>();
                foreach (var c in classes) { int n; counts.TryGetValue(c, out n); result.Add(new KeyValuePair<string, int>(c, n)); }
                foreach (var l in seen.Where(x => !classes.Contains(x))) result.Add(new KeyValuePair<string, int>(l, counts[l]));
                return result;
            }
            catch (FormatException) { return null; }
        }

        /// <summary>Unlabelled samples of a classifier (entries of common_dataset_bv); null when that cannot be read.</summary>
        private static int? Unlabelled(JsonObject o, Func<string, byte[]> file)
        {
            var data = Blob(o["common_dataset_bv"], file);
            if (data == null) return null;
            try { return Fields(data).Count(f => f.Key == 1 && f.Value is byte[]); }
            catch (FormatException) { return null; }
        }

        /// <summary>The bytes of an inline Byte[] value, or of a FileRef through <paramref name="file"/>; null otherwise.</summary>
        private static byte[] Blob(object v, Func<string, byte[]> file)
        {
            var o = v as JsonObject;
            if (o == null) return null;
            var t = o.Str("$type");
            if (t == "Byte[]")
            {
                try { return Convert.FromBase64String(o.Str("base64") ?? ""); }
                catch (FormatException) { return null; }
            }
            if (t == "FileRef" && file != null && !string.IsNullOrEmpty(o.Str("id")))
            {
                try { return file(o.Str("id")); }
                catch (Exception) { return null; }
            }
            return null;
        }

        // ------------------------------------------------------------------ protobuf wire format (just enough to count)

        /// <summary>Top-level fields of a protobuf message: length-delimited ones keep their bytes, numbers their value.
        /// Throws FormatException on anything malformed.</summary>
        private static List<KeyValuePair<int, object>> Fields(byte[] b)
        {
            var list = new List<KeyValuePair<int, object>>();
            int i = 0;
            while (i < b.Length)
            {
                ulong tag = Varint(b, ref i);
                int field = (int)(tag >> 3), wire = (int)(tag & 7);
                if (field <= 0) throw new FormatException("bad field number");
                switch (wire)
                {
                    case 0: list.Add(new KeyValuePair<int, object>(field, Varint(b, ref i))); break;
                    case 1: Skip(b, ref i, 8); break;
                    case 5: Skip(b, ref i, 4); break;
                    case 2:
                        {
                            ulong len = Varint(b, ref i);
                            if (len > (ulong)(b.Length - i)) throw new FormatException("length past the end");
                            var sub = new byte[(int)len];
                            Buffer.BlockCopy(b, i, sub, 0, sub.Length);
                            i += sub.Length;
                            list.Add(new KeyValuePair<int, object>(field, sub));
                            break;
                        }
                    default: throw new FormatException("unsupported wire type " + wire);
                }
            }
            return list;
        }

        private static byte[] First(byte[] message, int field)
        {
            foreach (var f in Fields(message)) if (f.Key == field && f.Value is byte[]) return (byte[])f.Value;
            return null;
        }

        private static string Text(byte[] b)
        {
            return b == null ? null : Encoding.UTF8.GetString(b);
        }

        private static ulong Varint(byte[] b, ref int i)
        {
            ulong v = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                if (i >= b.Length) throw new FormatException("varint past the end");
                byte x = b[i++];
                v |= (ulong)(x & 0x7F) << shift;
                if ((x & 0x80) == 0) return v;
            }
            throw new FormatException("varint too long");
        }

        private static void Skip(byte[] b, ref int i, int n)
        {
            if (n > b.Length - i) throw new FormatException("fixed field past the end");
            i += n;
        }
    }
}
