using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace IsvsMcp
{
    /// <summary>
    /// What Vision Suite computed, kept for the bench. A run that saves a copy per image (vision_suite_run_images
    /// record=true, or read='copy') keeps every cell's value of that copy here, by content hash (BenchSheet.Hashes), so a
    /// later bench run replays Cognex's own numbers for every cell whose formula and inputs are unchanged - wherever the
    /// cell sits - and works out only what changed. One file per job: Claude-Docs/&lt;Job&gt;/bench-recorded.json.
    ///
    /// The bench's predictions are kept next to it (bench-predicted.json), so the next Vision Suite run on the same design
    /// says how many images it decided the way the bench said.
    /// </summary>
    public static class BenchRecordings
    {
        public const string RecordedFile = "bench-recorded.json", PredictedFile = "bench-predicted.json";
        /// <summary>Values kept per image: the newest run's, plus older ones up to this many (older designs of the job).</summary>
        const int MaxValuesPerImage = 30000;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Folder(string jobFile)
        {
            return Path.Combine(Path.GetDirectoryName(jobFile) ?? "", "Claude-Docs", Path.GetFileNameWithoutExtension(jobFile));
        }

        /// <summary>The name an image is kept under: its file name without the extension.</summary>
        public static string Key(string image)
        {
            return Path.GetFileNameWithoutExtension(image ?? "") ?? "";
        }

        /// <summary>The values of a saved job's cells by content hash: numbers, texts and errors (structures are left out;
        /// the getters that read them are kept). A0, text cells and empty cells are left out.</summary>
        public static JsonObject Values(Sheet sheet)
        {
            var bs = new BenchSheet(sheet);
            var hashes = bs.Hashes;
            var values = new JsonObject();
            foreach (var c in bs.Cells)
            {
                if (c.IsText || c.Expression.Length == 0) continue;
                var a = Bench.Norm(c.Address);
                if (a == "A0") continue;
                string h;
                if (!hashes.TryGetValue(a, out h)) continue;
                object v = c.Result;
                var o = v as JsonObject;
                if (o != null)
                {
                    if (o.Str("$type") != "Error") continue;
                    v = Json.Obj("err", o.Str("message") ?? "error");
                }
                else if (v is bool) v = JsonNumber.From((bool)v ? 1L : 0L);
                else if (!(v is JsonNumber) && !(v is string)) continue;
                values[h] = v;
            }
            return values;
        }

        /// <summary>Keeps what one image's run computed (the saved copy's sheet). Returns the number of values kept.</summary>
        public static int Record(string jobFile, string image, Sheet sheet, string design, string set)
        {
            var dir = Folder(jobFile);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, RecordedFile);
            var all = Read(path) ?? new JsonObject();
            var key = Key(image);
            var fresh = Values(sheet);
            var before = all.Obj(key);
            var merged = new JsonObject();
            foreach (var kv in fresh) merged[kv.Key] = kv.Value;
            // values of an earlier design of the job stay too (same image, other content): they still match a design that
            // goes back to them
            var old = before == null ? null : before.Obj("values");
            if (old != null)
                foreach (var kv in old)
                {
                    if (merged.Count >= MaxValuesPerImage) break;
                    if (!merged.Has(kv.Key)) merged[kv.Key] = kv.Value;
                }
            all[key] = Json.Obj("at", DateTime.Now.ToString("s", Inv), "design", design, "set", set, "cells", fresh.Count, "values", merged);
            Write(path, all);
            return fresh.Count;
        }

        /// <summary>What Vision Suite recorded for a job, per image name, and one line on it (null when nothing is kept).</summary>
        public static Dictionary<string, Dictionary<string, BVal>> Load(string jobFile, out string info)
        {
            info = null;
            var res = new Dictionary<string, Dictionary<string, BVal>>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(jobFile)) return res;
            var all = Read(Path.Combine(Folder(jobFile), RecordedFile));
            if (all == null) return res;
            string newest = null;
            foreach (var kv in all)
            {
                var img = kv.Value as JsonObject;
                var vals = img == null ? null : img.Obj("values");
                if (vals == null) continue;
                var d = new Dictionary<string, BVal>(StringComparer.Ordinal);
                foreach (var v in vals) { var b = BVal.FromJson(v.Value); if (b != null) d[v.Key] = b; }
                res[kv.Key] = d;
                var at = img.Str("at");
                if (at != null && (newest == null || string.CompareOrdinal(at, newest) > 0)) newest = at;
            }
            if (res.Count > 0) info = res.Count + " image(s) recorded by Vision Suite" + (newest != null ? ", newest " + newest.Replace("T", " ") : "");
            return res;
        }

        static JsonObject Read(string path)
        {
            try { return File.Exists(path) ? Json.Parse(File.ReadAllText(path, Encoding.UTF8)) as JsonObject : null; }
            catch (Exception ex) { Log.Write("Could not read " + path + ": " + ex.Message); return null; }
        }

        static void Write(string path, JsonObject o)
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, Json.Write(o), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        // ------------------------------------------------------------------ predictions against Vision Suite runs

        // the newest predictions of this session by design hash: a design benched before its job folder exists (the first
        // build makes it) is still compared with its first Vision Suite run
        static readonly Dictionary<string, JsonObject> Recent = new Dictionary<string, JsonObject>(StringComparer.Ordinal);

        /// <summary>Keeps the bench's per-image results of a design (named Result_* values), for the next Vision Suite run:
        /// in this session, and next to the job when there is one.</summary>
        public static void SavePrediction(string jobFile, string design, Dictionary<string, Dictionary<string, BVal>> perImage, bool approximate)
        {
            if (string.IsNullOrEmpty(design)) return;
            var images = new JsonObject();
            foreach (var kv in perImage)
            {
                var vals = new JsonObject();
                foreach (var v in kv.Value) { var j = v.Value.ToJson(); if (j != null) vals[v.Key] = j; }
                images[Key(kv.Key)] = vals;
            }
            var pred = Json.Obj("design", design, "at", DateTime.Now.ToString("s", Inv), "approximate", approximate, "images", images);
            lock (Recent)
            {
                Recent[design] = pred;
                while (Recent.Count > 20) Recent.Remove(Recent.Keys.First());
            }
            if (string.IsNullOrEmpty(jobFile)) return;
            try
            {
                var dir = Folder(jobFile);
                Directory.CreateDirectory(dir);
                Write(Path.Combine(dir, PredictedFile), pred);
            }
            catch (Exception ex) { Log.Write("Could not keep the bench's prediction: " + ex.Message); }
        }

        /// <summary>
        /// After a Vision Suite run: how many of its images decided (Result_Pass and the other Result_* numbers) the way the
        /// bench predicted for the same design. Null when the bench has no prediction for that design or the run shares no
        /// image with it.
        /// </summary>
        public static string CompareWithPrediction(string jobFile, JsonObject runEvidence)
        {
            if (runEvidence == null) return null;
            var design = runEvidence.Str("design");
            if (design == null) return null;
            var pred = string.IsNullOrEmpty(jobFile) ? null : Read(Path.Combine(Folder(jobFile), PredictedFile));
            if (pred == null || pred.Str("design") != design) lock (Recent) Recent.TryGetValue(design, out pred);
            if (pred == null || pred.Str("design") != design) return null;
            var predicted = pred.Obj("images");
            if (predicted == null) return null;
            int same = 0, compared = 0;
            var differ = new List<string>();
            var valueDiffs = new List<string>();
            foreach (var img in (runEvidence.Arr("images") ?? new List<object>()).OfType<JsonObject>())
            {
                var p = predicted.Obj(Key(img.Str("name")));
                if (p == null) continue;
                var actual = img.Obj("values") ?? new JsonObject();
                double want = p["Result_Pass"] is JsonNumber ? ((JsonNumber)p["Result_Pass"]).Value : double.NaN;
                bool? got = img["pass"] is bool ? (bool)img["pass"] : (bool?)null;
                if (double.IsNaN(want) || got == null) continue;
                compared++;
                if ((want != 0) == got.Value) same++;
                else differ.Add(Key(img.Str("name")) + " (bench " + (want != 0 ? "PASS" : "FAIL") + ", Vision Suite " + (got.Value ? "PASS" : "FAIL") + ")");
                foreach (var kv in p)
                {
                    if (kv.Key == "Result_Pass" || !kv.Key.StartsWith("Result_", StringComparison.OrdinalIgnoreCase) || !(kv.Value is JsonNumber)) continue;
                    if (!(actual[kv.Key] is JsonNumber)) continue;
                    double a = ((JsonNumber)actual[kv.Key]).Value, b = ((JsonNumber)kv.Value).Value;
                    if (Math.Abs(a - b) > 1e-6 * Math.Max(1, Math.Abs(a)) + 5e-4 && valueDiffs.Count < 4)
                        valueDiffs.Add(Key(img.Str("name")) + " " + kv.Key.Substring(7) + " bench " + Bench.Fmt(b) + ", Vision Suite " + Bench.Fmt(a));
                }
            }
            if (compared == 0) return null;
            return "Bench check: Vision Suite decided " + same + " of " + compared + " image(s) the way the bench predicted for this design" +
                   (pred.Bool("approximate") ? " (the prediction was approximate: local measurements or stand-ins)" : "") + "." +
                   (differ.Count > 0 ? " Different: " + string.Join(", ", differ.Take(6).ToArray()) + (differ.Count > 6 ? " +" + (differ.Count - 6) : "") + "." : "") +
                   (valueDiffs.Count > 0 ? " Values that differ: " + string.Join("; ", valueDiffs.ToArray()) + "." : "") +
                   (differ.Count > 0 ? " Trust Vision Suite; record this run (record=true) so the bench replays its numbers." : "");
        }
    }
}
