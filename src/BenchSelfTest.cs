using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IsvsMcp
{
    /// <summary>
    /// --selftest bench: the bench's formula engine, its local measurements, content hashes, recordings and stand-ins,
    /// and the demo design benched on the demo images (no In-Sight needed). The demo images show the README's verdicts:
    /// 24 rings found, a gap fails the tray.
    /// </summary>
    /// <summary>Every cell of a sheet worked out with the demo's ring stand-in: what a saved copy would hold.</summary>
    sealed class BenchEvalAll
    {
        readonly BenchResult r;
        public BenchEvalAll(BenchSheet bs, string name, GrayImage g)
        {
            bs.StandIn(bs.Resolve("FindRings"), BenchStandIn.Parse(Json.Parse("{\"rings\": {\"radius\": 96}}")));
            r = bs.RunAll(name, g);
        }
        public BVal Value(string addr) { BVal v; return r.Values.TryGetValue(addr, out v) ? v : null; }
    }

    public static class BenchSelfTest
    {
        public static int Run(string demoFolder, Func<string, GrayImage> load)
        {
            var fails = new List<string>();
            int checks = 0;
            Action<bool, string> check = (ok, what) => { checks++; if (!ok) fails.Add(what); };
            try { Formulas(check); } catch (Exception ex) { fails.Add("formulas threw: " + ex); }
            try { Histograms(check); } catch (Exception ex) { fails.Add("histograms threw: " + ex); }
            try { HashesAndRecordings(check); } catch (Exception ex) { fails.Add("hashes and recordings threw: " + ex); }
            try { Demo(check, demoFolder, load); } catch (Exception ex) { fails.Add("demo threw: " + ex); }
            foreach (var f in fails) Console.WriteLine("FAIL " + f);
            Console.WriteLine("bench selftest: " + (checks - fails.Count) + " ok, " + fails.Count + " failed");
            return fails.Count == 0 ? 0 : 1;
        }

        static Sheet NewSheet(params string[] addrAndFormula)
        {
            var sh = new Sheet(new JsonObject());
            sh.GetOrCreate("A0").Expression = "AcquireImage()";
            for (int i = 0; i + 1 < addrAndFormula.Length; i += 2) sh.GetOrCreate(addrAndFormula[i]).Expression = addrAndFormula[i + 1];
            return sh;
        }

        static GrayImage Image(int w, int h, Func<int, int, int> level)
        {
            var g = new GrayImage { Width = w, Height = h, Px = new byte[w * h] };
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) g.Px[y * w + x] = (byte)level(x, y);
            return g;
        }

        static void Formulas(Action<bool, string> check)
        {
            var cases = new[]
            {
                new[] { "1+2*3", "7" }, new[] { "(1+2)*3", "9" }, new[] { "10/4", "2.5" }, new[] { "-3+5", "2" }, new[] { "2>-1", "1" },
                new[] { "!0", "1" }, new[] { "3==3&&2!=1", "1" }, new[] { "1<>1", "0" }, new[] { "1=1", "1" }, new[] { "0x10+1", "17" },
                new[] { "If(1>0,5,6)", "5" }, new[] { "If(0,5,6)", "6" }, new[] { "Choose(1,\"a\",\"b\")", "b" }, new[] { "InRange(5,10,1)", "1" },
                new[] { "Round(2.5)", "3" }, new[] { "Round(-2.5)", "-3" }, new[] { "Int(-1.5)", "-2" }, new[] { "Trunc(-1.5)", "-1" },
                new[] { "Mod(7,3)", "1" }, new[] { "Power(2,10)", "1024" }, new[] { "Max(1,5,3)", "5" }, new[] { "Min(B1:B3)", "2" },
                new[] { "Sum(B1:B3)", "15" }, new[] { "Mean(B1:B3)", "5" }, new[] { "MaxI(4,2,9)", "2" }, new[] { "Switch(2,0,1,10,2,20)", "20" },
                new[] { "Concatenate(\"a\",1,\"b\")", "a1b" }, new[] { "Stringf(\"%.2f|%d|%s|%05.1f\",3.14159,7.9,\"x\",2.26)", "3.14|7|x|002.3" },
                new[] { "FormatString(\"%.0f rings\",24)", "24 rings" }, new[] { "Len(\"abc\")", "3" }, new[] { "Mid(\"abcdef\",2,3)", "cde" },
                new[] { "Sin(90)", "1" }, new[] { "ATan2(1,1)", "45" }, new[] { "BitAnd(12,10)", "8" }, new[] { "Strtol(\"0x1F\")", "31" },
                new[] { "PointToPointDistance(0,0,3,4)", "5" }, new[] { "CountError(B4,B1)", "1" }, new[] { "Sum(ErrFree(B4))", "0" },
                new[] { "And(1,B1)", "1" }, new[] { "Or(0,0)", "0" }, new[] { "NthMax(1,4,2,9)", "4" }, new[] { "Abs(-2)", "2" },
                new[] { "GetX(B5)", "100" }, new[] { "GetY(B5)", "110" }, new[] { "GetAngle(B5)", "90" }, new[] { "GetWidth(B5)", "5" },
                new[] { "GetString(B7)", "On" }, new[] { "B6*2", "80" }, new[] { "B8+1", "2" }, new[] { "Token(\"a,b,c\",\",\",1)", "b" },
            };
            var sh = NewSheet("B1", "4", "B2", "2", "B3", "9", "B4", "1/0",
                              "B5", "Region($A$0,100,100,90,10,0,5,5,0,0,0)",
                              "B6", "EditInt(0,100)", "B7", "ListBox(\"Off\",\"On\")", "B8", "CheckBox(\"Show\")");
            sh.Get("B6").State = Json.Obj("max", JsonNumber.From(100L), "min", JsonNumber.From(0L), "value", JsonNumber.From(40L));
            sh.Get("B7").State = ControlStates.Bytes(ControlStates.ListBox(new[] { "Off", "On" }, 1));
            sh.Get("B8").State = ControlStates.Bytes(ControlStates.CheckBox("Show", true));
            int row = 20;
            foreach (var c in cases) sh.GetOrCreate("D" + (row++)).Expression = c[0];
            sh.GetOrCreate("E1").Expression = "1/0+1";
            sh.GetOrCreate("E2").Expression = "If(1,1,B4)";
            var off = sh.GetOrCreate("E3"); off.Expression = "5"; off.Enable = JsonNumber.From(0L);
            var en = sh.GetOrCreate("E4"); en.Expression = "5"; en.Enable = "$B$1>5";
            var en2 = sh.GetOrCreate("E5"); en2.Expression = "5"; en2.Enable = "B1";
            var bs = new BenchSheet(sh);
            var r = bs.Run("t", Image(8, 8, (x, y) => 0), null);
            row = 20;
            foreach (var c in cases)
            {
                var v = r.Values["D" + row++];
                check(!v.IsError && v.Show() == c[1], "formula " + c[0] + " = " + c[1] + ", got " + v.Show() + (v.IsError ? " (" + v.Text + ")" : ""));
            }
            check(r.Values["E1"].IsError, "an error spreads through arithmetic");
            check(r.Values["E2"].IsError, "#ERR spreads to every dependent cell, also through If");
            check(r.Values["E3"].IsError && r.Values["E3"].Text == "disabled", "a disabled cell is not worked out");
            check(r.Values["E4"].IsError, "an enable expression that is 0 disables the cell");
            check(!r.Values["E5"].IsError && r.Values["E5"].Num == 5, "an enable cell that is not 0 enables it");
            // an override is what the operator would type into the box
            bs.Override("B6", BVal.N(35));
            var r2 = bs.Run("t", Image(8, 8, (x, y) => 0), null);
            check(r2.Values["D" + (20 + Array.FindIndex(cases, c => c[0] == "B6*2"))].Num == 70, "a setting override is used");
            check(bs.Resolve("B6") == "B6" && bs.Resolve("$B$6") == "B6", "addresses resolve");
            check(Bench.Printf("%s=%c%c", new List<BVal> { BVal.T("q"), BVal.N(34), BVal.N(65) }).Text == "q=\"A", "Stringf %c of 34 is a double quote");
        }

        static void Histograms(Action<bool, string> check)
        {
            // left half 50, right half 200
            var g = Image(200, 100, (x, y) => x < 100 ? 50 : 200);
            var sh = NewSheet(
                "B1", "ExtractHistogram($A$0,0,0,0,0,0,100,100,0,0,0,0)",
                "B2", "ExtractHistogram($A$0,0,0,0,50,0,100,100,0,0,0,0)",
                "B3", "ExtractHistogram($A$0,150,10,90,0,0,20,20,0,0,0,0)",
                "B4", "Annulus($A$0,0,0,0,150,50,10,20,0)",
                "B5", "ExtractHistogram($A$0,0,0,0,0,0,0,0,0,0,B4,0)",
                "C1", "HistMean(B1,0,255)", "C2", "HistMean(B2,0,255)", "C3", "HistCount(B2,0,255)", "C4", "HistTailPercentage(B2,40)",
                "C5", "HistHeadPercentage(B2,40)", "C6", "HistThresh(B2,0,255)", "C7", "HistContrast(B2,0,255)", "C8", "HistMean(B3,0,255)",
                "C9", "GetArea(B1,0)", "C10", "HistMean(B5,0,255)", "C11", "HistSDev(B2)", "C12", "HistCount(B2,0,C6-1)");
            var bs = new BenchSheet(sh);
            var r = bs.Run("h", g, null);
            Func<string, double> n = a => r.Values[a].IsError ? double.NaN : r.Values[a].Num;
            check(n("C1") == 50, "histogram mean of the dark half: " + n("C1"));
            check(n("C2") == 125, "histogram mean across the edge: " + n("C2"));
            check(n("C3") == 10000, "a 100 x 100 region holds 10000 samples: " + n("C3"));
            check(n("C4") == 200 && n("C5") == 50, "tail and head percentages: " + n("C4") + " " + n("C5"));
            check(n("C6") > 50 && n("C6") <= 200 && n("C12") == 5000, "threshold between the levels, dark count below it: " + n("C6") + " " + n("C12"));
            check(n("C7") == 150, "contrast of the two levels: " + n("C7"));
            // fixture at (150, 10) turned 90 degrees clockwise: the region's X runs down the image, its Y to the left (x 130-150)
            check(n("C8") == 200, "a region turned 90 degrees clockwise lies left of its fixture: " + n("C8"));
            check(n("C9") == 10000, "GetArea of a histogram");
            check(n("C10") == 200, "an annulus as the external region: " + n("C10"));
            check(Math.Abs(n("C11") - 75) < 1e-9, "standard deviation of two equal halves: " + n("C11"));
            check(r.QualityOf("C1") == BenchSheet.Approx && r.LocalMeasured > 0, "local measurements are approximate");

            // regions the engineer dragged: an EditRegion and a composite (rectangle minus a circle) from their saved state,
            // following a fixture
            var rect = new ControlStates.Shape { Kind = "rect", X = 120, Y = 20, W = 40, H = 30 };
            var hole = new ControlStates.Shape { Kind = "circle", Add = false, X = 140, Y = 35, R = 5 };
            var reg = NewSheet(
                "B1", "EditRegion($A$0,0,0,0,1,1,1,0,\"Check\",0)",
                "B2", "EditRegion($A$0,10,0,0,1,1,1,0,\"Moved\",0)",
                "B3", "EditCompositeRegion($A$0,0,0,0,1,1,1,1,1,\"Ring\",0)",
                "C1", "GetX(B1)", "C2", "GetWidth(B1)", "C3", "GetX(B2)",
                "D1", "ExtractHistogram($A$0,0,0,0,0,0,0,0,0,0,B1,0)", "D2", "HistCount(D1,0,255)", "D3", "HistMean(D1,0,255)",
                "E1", "ExtractHistogram($A$0,0,0,0,0,0,0,0,0,0,B3,0)", "E2", "HistCount(E1,0,255)", "E3", "GetNSubregions(B3)");
            reg.Get("B1").State = ControlStates.Bytes(ControlStates.EditRegion(rect, rect, "Check"));
            reg.Get("B2").State = ControlStates.Bytes(ControlStates.EditRegion(rect, rect, "Moved"));
            reg.Get("B3").State = ControlStates.Bytes(ControlStates.EditCompositeRegion(new[] { rect, hole }, new[] { rect, hole }, "Ring"));
            var rr = new BenchSheet(reg).Run("r", g, null);
            Func<string, double> rn = a => rr.Values[a].IsError ? double.NaN : rr.Values[a].Num;
            check(rn("C1") == 120 && rn("C2") == 40 && rn("C3") == 130, "EditRegion from its saved state, moved by its fixture: " + rn("C1") + " " + rn("C2") + " " + rn("C3"));
            check(rn("D2") == 1200 && rn("D3") == 200, "a histogram in a dragged region: " + rn("D2") + " " + rn("D3"));
            check(rn("E3") == 2 && rn("E2") > 1100 && rn("E2") < 1200, "a composite region leaves out its subtracted circle: " + rn("E2"));

            // a blob stand-in: three bright squares on a dark image
            var blobs = Image(300, 100, (x, y) => (y > 30 && y < 60 && (x % 100) > 20 && (x % 100) < 60) ? 220 : 10);
            var bsh = NewSheet("B1", "DetectBlobs($A$0,0,0,0,0,0,300,100,0,0,0,1,50,0,1,1,0,100,100000000,0)", "C1", "GetNFound(B1)", "C2", "GetX(B1,0)");
            var bb = new BenchSheet(bsh);
            bb.StandIn("B1", BenchStandIn.Parse(Json.Parse("{\"blobs\": {\"threshold\": 128, \"min_area\": 100}}")));
            var br = bb.Run("b", blobs, null);
            check(!br.Values["C1"].IsError && br.Values["C1"].Num == 3 && br.QualityOf("C1") == BenchSheet.Approx, "a blob stand-in finds three parts: " + br.Values["C1"].Show());
        }

        static void HashesAndRecordings(Action<bool, string> check)
        {
            // a design: a locator the bench has no version of, getters, a threshold and the decision
            Func<Sheet> design = () =>
            {
                var s = NewSheet(
                    "B2", "EditInt(0,100)",
                    "B3", "FindPatMaxRedLine($A$0,0,0,0,0,0,640,480,0,0,0,B4,1,50,0,1,0,0,0,0,100,100,25,0,60,5000,0)",
                    "B4", "TrainPatMaxRedLine($A$0,0,0,0,0,0,440,320,0,0,0,0,0,1,1,4,1,20,0,0,0,0)",
                    "C3", "GetNFound(B3)", "D3", "GetScore(B3,0)", "E3", "GetX(B3,0)",
                    "F3", "If(C3>0,D3,0)", "G3", "F3>=B2", "H3", "PlotCircle($A$0,E3,100,10,\"\",0xFF0000,1)", "I3", "GetTrained(B4)");
                s.Get("I3").Name = "Model_Trained";
                s.Get("B2").State = Json.Obj("max", JsonNumber.From(100L), "min", JsonNumber.From(0L), "value", JsonNumber.From(60L));
                s.Get("G3").Name = "Result_Pass";
                return s;
            };
            var bsA = new BenchSheet(design());
            // the same job as Vision Suite might save it: other spacing and case, decimal colours, rows moved down by 5
            var saved = new Sheet(new JsonObject());
            saved.GetOrCreate("A0").Expression = "AcquireImage()";
            Action<string, string> put = (a, f) => saved.GetOrCreate(a).Expression = f;
            put("B7", "editint(0, 100)");
            put("B8", "findpatmaxredline($A$0, 0,0,0,0,0,640,480,0,0,0, B9 ,1,50,0,1,0,0,0,0,100,100,25,0,60,5000,0)");
            put("B9", "TrainPatMaxRedLine($A$0,0,0,0,0,0,440,320,0,0,0,0,0,1,1,4,1,20,0,0,0,0)");
            put("C8", "GetNFound( $B$8 )"); put("D8", "GetScore(B8, 0)"); put("E8", "GetX(B8,0)");
            put("F8", "If((C8>0),D8,0)"); put("G8", "F8 >= B7"); put("H8", "PlotCircle($A$0,E8,100,10,\"\",16711680,1)");
            saved.Get("B7").State = Json.Obj("max", JsonNumber.From(100L), "min", JsonNumber.From(0L), "value", JsonNumber.From(60L));
            var bsS = new BenchSheet(saved);
            foreach (var pair in new[] { new[] { "B3", "B8" }, new[] { "C3", "C8" }, new[] { "G3", "G8" }, new[] { "H3", "H8" }, new[] { "B2", "B7" } })
                check(bsA.Hashes[pair[0]] == bsS.Hashes[pair[1]], "content hash of " + pair[0] + " matches the saved, reformatted and moved " + pair[1]);
            check(bsA.Hashes["C3"] != bsA.Hashes["D3"], "different formulas hash differently");
            // what Vision Suite computed on two images, kept the way a saved copy holds it
            Action<string, double, double, double> results = (img, n, score, x) =>
            {
                saved.Get("C8").Result = JsonNumber.From(n);
                saved.Get("D8").Result = n > 0 ? (object)JsonNumber.From(score) : Json.Obj("$type", "Error", "message", "Index out of range");
                saved.Get("E8").Result = n > 0 ? (object)JsonNumber.From(x) : Json.Obj("$type", "Error", "message", "Index out of range");
                saved.Get("F8").Result = JsonNumber.From(n > 0 ? score : 0);
                saved.Get("G8").Result = JsonNumber.From(n > 0 && score >= 60 ? 1L : 0L);
                saved.Get("B8").Result = Json.Obj("$type", "Patterns");
            };
            var recorded = new Dictionary<string, Dictionary<string, BVal>>();
            foreach (var img in new[] { new object[] { "good", 1.0, 82.5, 320.0 }, new object[] { "weak", 1.0, 55.0, 300.0 }, new object[] { "none", 0.0, 0.0, 0.0 } })
            {
                results((string)img[0], (double)img[1], (double)img[2], (double)img[3]);
                var vals = BenchRecordings.Values(saved);
                check(!vals.Has(bsS.Hashes["B8"]), "a structure's value is not kept");
                recorded[(string)img[0]] = vals.ToDictionary(kv => kv.Key, kv => BVal.FromJson(kv.Value));
            }
            var g = Image(16, 16, (x, y) => 0);
            var good = bsA.Run("good", g, recorded["good"]);
            check(good.Values["G3"].Num == 1 && good.QualityOf("G3") == BenchSheet.Exact, "the decision from recorded tool values is exact: " + good.Values["G3"].Show() + " q" + good.QualityOf("G3"));
            check(good.Missing.Count == 0 && good.RecordedUsed >= 3, "nothing missing with a recording (" + good.RecordedUsed + " replayed)");
            check(good.Agreement.All(a => a.Same), "the decision layer agrees with Vision Suite: " + string.Join(", ", good.Agreement.Where(a => !a.Same).Select(a => a.Cell + " " + a.Local.Show() + "/" + a.Recorded.Show()).ToArray()));
            var none = bsA.Run("none", g, recorded["none"]);
            check(none.Values["G3"].Num == 0 && none.Values["D3"].IsError, "a part not found: the recorded error comes back, the decision is FAIL");
            // a threshold changed on the bench: only the decision is worked out again, from Cognex's own score
            bsA.Override("B2", BVal.N(50));
            var weak = bsA.Run("weak", g, recorded["weak"]);
            check(weak.Values["G3"].Num == 1 && weak.QualityOf("G3") == BenchSheet.Exact, "a lower threshold passes the weak part, exactly: " + weak.Values["G3"].Show());
            check(bsA.Hashes["G3"] != bsS.Hashes["G8"] && bsA.Hashes["C3"] == bsS.Hashes["C8"], "the override changes the decision's hash, not the tool's");
            // the locator's own setting changed: its recording no longer applies
            var moved = new BenchSheet(design());
            moved.Sheet.Get("B3").Expression = moved.Sheet.Get("B3").Expression.Replace(",1,50,", ",1,40,");
            var miss = new BenchSheet(moved.Sheet).Run("good", g, recorded["good"]);
            check(miss.Missing.ContainsKey("B3") && miss.QualityOf("G3") == 2, "a changed locator needs Vision Suite again");
            check(miss.Skipped.ContainsKey("I3") && miss.Skipped["I3"] == "training" && !miss.Missing.ContainsKey("I3"), "training is not on the bench, and not an image tool to record: " + string.Join(",", miss.Skipped.Values.ToArray()));
            check(!miss.Missing.ContainsKey("B4"), "the pattern is not needed while its finder cannot run");
            // a stand-in for the locator: given positions
            var si = new BenchSheet(design());
            si.StandIn("B3", BenchStandIn.Parse(Json.Parse("{\"found\": {\"good\": [[320, 100, 0, 90]], \"*\": []}}")));
            var s1 = si.Run("good", g, null);
            var s2 = si.Run("other", g, null);
            check(s1.Values["G3"].Num == 1 && s1.QualityOf("G3") == BenchSheet.Approx && s1.Values["E3"].Num == 320, "a stand-in feeds the getters, approximately");
            check(s2.Values["C3"].Num == 0 && s2.Values["G3"].Num == 0, "a stand-in with nothing found on another image");
            // predictions against a Vision Suite run of the same design
            var dir = Path.Combine(Path.GetTempPath(), "isvs-bench-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                var job = Path.Combine(dir, "T.jobx");
                var pred = new Dictionary<string, Dictionary<string, BVal>>
                {
                    { "good", new Dictionary<string, BVal> { { "Result_Pass", BVal.N(1) } } },
                    { "weak", new Dictionary<string, BVal> { { "Result_Pass", BVal.N(1) } } }
                };
                BenchRecordings.SavePrediction(job, "abc", pred, false);
                var ev = Json.Obj("design", "abc", "images", Json.Arr(Json.Obj("name", "good.png", "pass", true, "values", new JsonObject()),
                                                                     Json.Obj("name", "weak.png", "pass", false, "values", new JsonObject())));
                var line = BenchRecordings.CompareWithPrediction(job, ev);
                check(line != null && line.Contains("1 of 2") && line.Contains("weak"), "a Vision Suite run is compared with the prediction: " + line);
                check(BenchRecordings.CompareWithPrediction(job, Json.Obj("design", "other", "images", ev["images"])) == null, "another design is not compared");
                var n = BenchRecordings.Record(job, "good.png", saved, "abc", "train");
                string info;
                var back = BenchRecordings.Load(job, out info);
                check(n > 0 && back.ContainsKey("good") && back["good"].Count == n && info != null, "recordings round-trip through the file: " + n + " " + info);
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        static readonly Dictionary<string, int[]> DemoExpect = new Dictionary<string, int[]>
        {
            // image: pass, rings found, rings failed (examples/demo-ring-check/README.md)
            { "demo_01_good", new[] { 1, 24, 0 } }, { "demo_02_gap", new[] { 0, 24, 1 } }, { "demo_03_two_gaps", new[] { 0, 23, 2 } },
            { "demo_04_dim", new[] { 1, 24, 0 } }, { "demo_05_good_shifted", new[] { 1, 24, 0 } }, { "demo_06_good_bright", new[] { 1, 24, 0 } },
            { "demo_07_gap", new[] { 0, 24, 1 } }, { "demo_08_gap_bright", new[] { 0, 24, 1 } }, { "demo_09_gap_dim", new[] { 0, 24, 1 } },
            { "demo_10_good", new[] { 1, 24, 0 } },
        };

        static void Demo(Action<bool, string> check, string folder, Func<string, GrayImage> load)
        {
            if (folder == null)
                foreach (var cand in new[] { Path.Combine("examples", "demo-ring-check"), Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "examples", "demo-ring-check") })
                    if (File.Exists(Path.Combine(cand, "demo-ring-check.design.json"))) { folder = cand; break; }
            if (folder == null || load == null) { Console.WriteLine("bench selftest: demo design not found here, skipped"); return; }
            var design = (JsonObject)Json.Parse(File.ReadAllText(Path.Combine(folder, "demo-ring-check.design.json")));
            var images = Directory.GetFiles(Path.Combine(folder, "images"), "*.png").OrderBy(x => x).ToList();
            var first = load(images[0]);
            var notes = new List<string>();
            var expanded = JobLayout.ExpandDesign(design, first.Width, first.Height, notes);
            var sheet = JobBuilder.BuildBlank(Json.Obj("cells", expanded.Arr("cells"), "then", expanded.Arr("then")), null, null).Sheet;
            var bs = new BenchSheet(sheet);
            var find = bs.Resolve("FindRings");
            check(find != null && bs.TClass(find) == BenchSheet.Vision, "the demo's PatMax locator needs Vision Suite");
            bs.StandIn(find, BenchStandIn.Parse(Json.Parse("{\"rings\": {\"radius\": 96}}")));
            var pct = bs.Resolve("FailBelowPct");
            check(pct != null, "the demo's FailBelowPct setting resolves");
            int replayed = 0;
            foreach (var f in images)
            {
                var name = Path.GetFileNameWithoutExtension(f);
                int[] want;
                if (!DemoExpect.TryGetValue(name, out want)) continue;
                var img = load(f);
                var r = bs.Run(name, img, null);
                Func<string, string> v = n => { BVal x; var a = bs.Resolve(n); return a != null && r.Values.TryGetValue(a, out x) ? x.Show() : "?"; };
                var got = v("Result_Pass") + "/" + v("Result_RingsFound") + "/" + v("Result_RingsFail");
                check(got == want[0] + "/" + want[1] + "/" + want[2], "demo " + name + ": expected pass/found/failed " + want[0] + "/" + want[1] + "/" + want[2] + ", the bench says " + got);
                check(r.Missing.Count == 0, "demo " + name + ": nothing needs Vision Suite with the ring stand-in (" + string.Join(", ", r.Missing.Values.Distinct().ToArray()) + ")");
                if (replayed >= 3) continue;
                // the same image as if Vision Suite had run it and saved a copy: every cell's value kept by content; the
                // bench then needs no stand-in, and a changed threshold is worked out exactly from Cognex's numbers
                replayed++;
                var saved = new Sheet((JsonObject)Json.Parse(Json.Write(sheet.Root)));
                var probe = new BenchSheet(sheet);
                var full = new BenchEvalAll(probe, name, img);
                foreach (var c in saved.Cells)
                {
                    var cv = full.Value(Bench.Norm(c.Address));
                    c.Result = cv == null ? null : cv.ToJson();
                }
                var rec = BenchRecordings.Values(saved).ToDictionary(kv => kv.Key, kv => BVal.FromJson(kv.Value));
                var plain = new BenchSheet(sheet);
                foreach (var threshold in new[] { 40, 90 })
                {
                    plain.Override(pct, BVal.N(threshold));
                    var withRec = plain.Run(name, img, rec);
                    bs.Override(pct, BVal.N(threshold));
                    var direct = bs.Run(name, img, null);
                    Func<BenchResult, string, string> val = (res, n) => { BVal x; var a = plain.Resolve(n); return a != null && res.Values.TryGetValue(a, out x) ? x.Show() : "?"; };
                    check(val(withRec, "Result_Pass") == val(direct, "Result_Pass") && val(withRec, "Result_RingsFail") == val(direct, "Result_RingsFail"),
                          "demo " + name + " at FailBelowPct " + threshold + ": the replayed recording decides as the direct run (" + val(withRec, "Result_RingsFail") + " / " + val(direct, "Result_RingsFail") + ")");
                    check(withRec.Missing.Count == 0 && withRec.QualityOf(plain.Resolve("Result_Pass")) == BenchSheet.Exact,
                          "demo " + name + " at FailBelowPct " + threshold + ": exact from the recording, nothing missing (" + string.Join(", ", withRec.Missing.Select(kv => kv.Key + " " + kv.Value).ToArray()) + "; Result_Pass q" + withRec.QualityOf(plain.Resolve("Result_Pass")) + ")");
                }
                bs.Override(pct, BVal.N(40));
            }
        }
    }
}
