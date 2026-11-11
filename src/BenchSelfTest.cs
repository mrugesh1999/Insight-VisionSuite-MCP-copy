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
            try { Tools(check); } catch (Exception ex) { fails.Add("tools threw: " + ex); }
            try { History(check); } catch (Exception ex) { fails.Add("values kept between images threw: " + ex); }
            try { EventsAndComms(check); } catch (Exception ex) { fails.Add("events and comms threw: " + ex); }
            try { Loops(check); } catch (Exception ex) { fails.Add("loops threw: " + ex); }
            try { BentRegions(check); } catch (Exception ex) { fails.Add("bent regions threw: " + ex); }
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

            // only In-Sight's operators: the bench refuses what Vision Suite would not take, and the build's validation says so
            foreach (var bad in new[] { "7%3", "2^3", "B1&B2", "B1|B2", "1<<2", "~1" })
            {
                string msg = null;
                try { Bench.Parse(bad); } catch (ToolException ex) { msg = ex.Message; }
                check(msg != null && msg.Contains("not an In-Sight operator"), "the bench refuses " + bad + ": " + msg);
            }
            string modMsg = null;
            try { Bench.Parse("7%3"); } catch (ToolException ex) { modMsg = ex.Message; }
            check(modMsg != null && modMsg.Contains("Mod(A, B)"), "a % names Mod as the In-Sight function");
            foreach (var ok in new[] { "2>-1", "1<=-2", "!(1==2)", "3*-2", "1<>2", "1>=1&&!0||0" })
            {
                bool parsed = true;
                try { Bench.Parse(ok); } catch (ToolException) { parsed = false; }
                check(parsed, "In-Sight operators parse: " + ok);
            }
            var opSheet = NewSheet("B1", "4", "B2", "Mod(7,3)", "B3", "7%3", "B4", "B1>-1");
            var opIssues = Formula.OperatorIssues(opSheet, new[] { "B1", "B2", "B3", "B4" });
            check(opIssues.Count == 1 && opIssues[0].Cell == "B3" && opIssues[0].Severity == "error", "the build's validation flags 7%3 and only that: " +
                  string.Join("; ", opIssues.Select(i => i.ToString()).ToArray()));
            check(Formula.OperatorIssues(opSheet, new[] { "B1" }).Count == 0, "a job's own cells are not checked, only the cells a build writes");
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

        /// <summary>The bench's own versions of Cognex tools, on synthetic images with known answers.</summary>
        static void Tools(Action<bool, string> check)
        {
            Func<BenchResult, string, double> n = (r, a) => { BVal v; return r.Values.TryGetValue(a, out v) && !v.IsError ? Bench.Num(v) : double.NaN; };
            Func<BenchResult, string, string> why = (r, a) => { BVal v; return r.Values.TryGetValue(a, out v) ? (v.IsError ? "#ERR " + v.Text : v.Show()) : "?"; };
            Func<double, double, double, bool> near = (a, b, tol) => !double.IsNaN(a) && Math.Abs(a - b) <= tol;

            // ---- PatMax stand-in: an L-shaped mark trained upright, found again shifted and turned 20 degrees
            Func<double, double, double, Func<int, int, int>> mark = (cx, cy, deg) =>
            {
                double t = -deg * Math.PI / 180, c = Math.Cos(t), sn = Math.Sin(t);
                return (x, y) =>
                {
                    double u = (x + 0.5 - cx) * c - (y + 0.5 - cy) * sn, v = (x + 0.5 - cx) * sn + (y + 0.5 - cy) * c;
                    bool bar = (u >= -30 && u <= -10 && v >= -40 && v <= 40) || (u >= -30 && u <= 35 && v >= 20 && v <= 40);
                    return bar ? 220 : 40;
                };
            };
            var train = Image(400, 300, mark(150, 150, 0));
            var test = Image(400, 300, (x, y) => Math.Max(mark(250, 140, 20)(x, y), 0));
            var pm = NewSheet(
                "B1", "TrainPatMaxRedLine($A$0,0,0,0,90,90,120,120,0,0,0,0,0,1,1,4,1,20,1,0,0,0)",
                "B2", "FindPatMaxRedLine($A$0,0,0,0,0,0,400,300,0,0,0,B1,1,50,0,1,0,0,-30,30,100,100,70,0,60,5000,0)",
                "C1", "GetTrained(B1)", "C2", "GetNFound(B2)", "C3", "GetX(B2,0)", "C4", "GetY(B2,0)", "C5", "GetAngle(B2,0)", "C6", "GetScore(B2,0)");
            var pb = new BenchSheet(pm) { TrainingImage = train, TrainingImageName = "train" };
            var pr = pb.Run("test", test, null);
            check(n(pr, "C1") == 1 && n(pr, "C2") == 1, "the bench's PatMax trains and finds one mark: " + why(pr, "C2"));
            check(near(n(pr, "C3"), 250, 1.5) && near(n(pr, "C4"), 140, 1.5), "the mark is found where it is (250, 140): " + why(pr, "C3") + ", " + why(pr, "C4"));
            check(near(n(pr, "C5"), 20, 1.5) && n(pr, "C6") > 80, "turned 20 degrees, a high score: " + why(pr, "C5") + " / " + why(pr, "C6"));
            check(pr.QualityOf("C3") == BenchSheet.Approx, "the bench's PatMax is approximate");
            var none = pb.Run("blank", Image(400, 300, (x, y) => 40 + (x * 7 + y * 3) % 5), null);
            check(n(none, "C2") == 0, "nothing found on an image without the mark: " + why(none, "C2"));

            // ---- blobs: three bright squares (one with a hole, one at the border) on dark
            var bimg = Image(300, 200, (x, y) =>
            {
                if (x >= 20 && x < 60 && y >= 20 && y < 60) return 200;                                    // 40 x 40 = 1600
                if (x >= 100 && x < 160 && y >= 50 && y < 110) return (x >= 120 && x < 140 && y >= 70 && y < 90) ? 10 : 200;   // 3600 - 400 hole
                if (x >= 270 && y >= 150) return 200;                                                       // 30 x 50 at the corner
                return 10;
            });
            var bl = NewSheet(
                "B1", "DetectBlobs($A$0,0,0,0,0,0,300,200,0,0,0,0,-1,0,1,1,0,10,1000000,0)",
                "B2", "DetectBlobs($A$0,0,0,0,0,0,300,200,0,0,0,0,128,1,0,1,0,10,1000000,0)",
                "C1", "GetNFound(B1)", "C2", "GetArea(B1,0)", "C3", "GetHoles(B1,0)", "C4", "GetX(B1,0)", "C5", "GetY(B1,0)",
                "C6", "GetNFound(B2)", "C7", "GetArea(B2,0)", "C8", "GetThresh(B2)",
                "D1", "BoundingRectangle(B1,1,1,0,0,0,0)", "D2", "GetWidth(D1)", "D3", "GetHeight(D1)", "D4", "GetX(D1)",
                "E1", "DetectBlobs($A$0,0,0,0,0,0,300,200,0,0,0,0,128,0,1,0,1,10,1000000,0)", "E2", "GetNFound(E1)");
            var br = new BenchSheet(bl).Run("b", bimg, null);
            check(n(br, "C1") == 3 && n(br, "C2") == 3200 && n(br, "C3") == 1, "blobs: 3 found, the largest 3200 px with one hole: " + why(br, "C1") + " " + why(br, "C2") + " " + why(br, "C3"));
            check(near(n(br, "C4"), 130, 0.01) && near(n(br, "C5"), 80, 0.01), "the blob's centre of mass: " + why(br, "C4") + ", " + why(br, "C5"));
            check(n(br, "C6") == 2 && n(br, "C7") == 3600 && n(br, "C8") == 128, "boundary blobs left out, holes filled, the given threshold: " + why(br, "C6") + " " + why(br, "C7") + " " + why(br, "C8"));
            check(n(br, "D2") == 40 && n(br, "D3") == 40 && n(br, "D4") == 20, "BoundingRectangle around blob 1 in the image frame: " + why(br, "D2") + " x " + why(br, "D3") + " at " + why(br, "D4"));
            check(n(br, "E2") == 2, "dark blobs on a white background: the one connected background piece and the hole: " + why(br, "E2"));

            // ---- edges: a slanted dark-to-light edge (x = 150 + 0.1 y) and a bright disc
            var eimg = Image(300, 200, (x, y) => x + 0.5 < 150 + 0.1 * (y + 0.5) ? 30 : 200);
            var dimg = Image(300, 200, (x, y) => (x + 0.5 - 120) * (x + 0.5 - 120) + (y + 0.5 - 90) * (y + 0.5 - 90) <= 40 * 40 ? 210 : 30);
            var ed = NewSheet(
                "B1", "FindLine($A$0,0,0,0,100,20,120,160,0,0,0,0,25,0,10,1,0)",
                "C1", "GetX(B1,0)", "C2", "GetY(B1,0)", "C3", "GetX(B1,1)", "C4", "GetAngle(B1)", "C5", "GetScore(B1)",
                "B2", "FindLine($A$0,0,0,0,100,20,120,160,0,0,1,0,25,0,10,1,0)",
                "B3", "FindCircle($A$0,0,0,0,120,90,20,60,1,0,25,0,1,0)", "C6", "GetX(B3)", "C7", "GetY(B3)", "C8", "GetRadius(B3)");
            var er = new BenchSheet(ed).Run("e", eimg, null);
            check(near(n(er, "C1"), 152, 0.6) && near(n(er, "C2"), 20, 0.01) && near(n(er, "C3"), 168, 0.6), "FindLine follows the slanted edge (x 152 at y 20, 168 at y 180): " + why(er, "C1") + " " + why(er, "C3"));
            check(near(n(er, "C4"), 84.29, 0.5) && n(er, "C5") > 100, "the line runs along the region's Y axis, tilted: " + why(er, "C4") + ", score " + why(er, "C5"));
            check(er.Values["B2"].IsError, "a white-to-black search finds no edge on a dark-to-light one");
            var dr = new BenchSheet(ed).Run("d", dimg, null);
            check(near(n(dr, "C6"), 120, 0.5) && near(n(dr, "C7"), 90, 0.5) && near(n(dr, "C8"), 40, 0.75), "FindCircle finds the disc's edge: " + why(dr, "C6") + ", " + why(dr, "C7") + " r " + why(dr, "C8"));

            // ---- filters feed the tools after them
            var noisy = Image(100, 100, (x, y) => (x * 31 + y * 17) % 23 == 0 ? 255 : (x < 50 ? 60 : 160));
            var fl = NewSheet(
                "B1", "Filter($A$0,0,0,0,0,0,100,100,0,17,3,3,0,128,0,255,1,1,0)",
                "B2", "ExtractHistogram(B1,0,0,0,10,10,30,80,0,0,0,0)", "C2", "HistMax(B2,0,255)", "C3", "HistTail(B2,0,255)",
                "B3", "Filter($A$0,0,0,0,0,0,100,100,0,0,3,3,1,0,0,255,1,1,0)", "B4", "ExtractHistogram(B3,0,0,0,60,10,30,80,0,0,0,0)", "C4", "HistMean(B4,0,255)",
                "C5", "GetThresh(B3)", "B5", "Filter($A$0,0,0,0,0,0,100,100,0,15,3,3,0,0,0,255,1,1,0)", "B6", "ExtractHistogram(B5,0,0,0,10,10,30,80,0,0,0,0)",
                "C6", "HistMax(B6,0,255)", "B7", "Filter($A$0,0,0,0,0,0,100,100,0,8,3,3,0,0,0,255,1,1,0)");
            var fr = new BenchSheet(fl).Run("f", noisy, null);
            check(n(fr, "C2") == 60 && n(fr, "C3") == 60, "a 3 x 3 median removes the salt noise: " + why(fr, "C2") + " / " + why(fr, "C3"));
            check(n(fr, "C4") == 255 && n(fr, "C5") == 0, "an automatic binarize makes the bright side white, and GetThresh still reads the Threshold parameter: " + why(fr, "C4") + " at " + why(fr, "C5"));
            check(n(fr, "C6") == 195, "invert: " + why(fr, "C6"));
            check(fr.Values["B7"].Kind == BKind.Struct && fr.Missing.Count == 0, "every documented Filter type runs on the bench (Fill Dark Holes)");

            // ---- the remaining filter types: holes filled from the region's edge, distance from a level, background
            // removal, optical density, and no type 16
            var holes = Image(100, 100, (x, y) => x == 90 && y == 90 ? 141 : x >= 30 && x < 70 && y >= 30 && y < 70 ? (x >= 45 && x < 55 && y >= 45 && y < 55 ? 50 : 200) : 100);
            var lights = Image(100, 100, (x, y) => x >= 30 && x < 70 && y >= 30 && y < 70 ? (x >= 45 && x < 55 && y >= 45 && y < 55 ? 220 : 50) : 150);
            Func<string, string> px = (img) => "GetPixelValue(" + img + ",0,0,0,50,50)";
            Func<string, string> corner = (img) => "GetPixelValue(" + img + ",0,0,0,5,5)";
            Func<string, int, int, string> at = (img, x, y) => "GetPixelValue(" + img + ",0,0,0," + x + "," + y + ")";
            var ft = NewSheet(
                "B1", "Filter($A$0,0,0,0,0,0,100,100,0,8,3,3,0,0,0,255,1,1,0)", "C1", px("B1"), "D1", corner("B1"),
                "B2", "Filter($A$0,0,0,0,0,0,100,100,0,9,3,3,0,0,0,255,1,1,0)", "C2", px("B2"), "D2", corner("B2"),
                "B3", "Filter($A$0,0,0,0,0,0,100,100,0,13,3,3,0,120,0,255,1,1,0)", "C3", px("B3"), "D3", "GetThresh(B3)",
                "B4", "Filter($A$0,0,0,0,0,0,100,100,0,18,3,3,0,0,0,255,1,1,0)", "C4", corner("B4"),
                "B5", "Filter($A$0,0,0,0,0,0,100,100,0,22,3,3,0,0,0,255,1,1,0)", "C5", corner("B5"), "D5", px("B5"),
                "B6", "Filter($A$0,0,0,0,0,0,100,100,0,16,3,3,0,0,0,255,1,1,0)",
                "B7", "Filter($A$0,0,0,0,48,48,10,10,0,8,3,3,0,0,0,255,1,1,0)", "C7", px("B7"),
                "B8", "Filter($A$0,0,0,0,0,0,100,100,0,13,3,3,1,0,0,255,1,1,0)", "C8", "GetThresh(B8)", "D8", corner("B8"),
                "B9", "Filter($A$0,0,0,0,0,0,100,100,0,18,3,3,0,0,0,255,1,1,0)", "C9", "GetPixelValue(B9,0,0,0,90,90)",
                "B10", "Filter($A$0,0,0,0,0,0,100,100,0,5,3,3,0,0,0,255,1,1,0)", "C10", corner("B10"),
                "B11", "Filter($A$0,0,0,0,0,0,100,100,0,24,3,3,1,0,50,150,1,1,0)", "C11", corner("B11"),
                "B12", "Filter($A$0,0,0,0,0,0,100,100,0,25,3,3,0,0,60,180,1,1,0)", "C12", corner("B12"),
                "B13", "Filter($A$0,0,0,0,0,0,100,100,0,25,3,3,1,0,60,180,1,1,0)", "C13", corner("B13"), "D12", px("B12"), "E8", px("B8"),
                "B14", "Filter($A$0,0,0,0,0,0,100,100,0,25,3,3,0,0,180,60,1,1,0)", "C14", corner("B14"), "D14", px("B14"),
                "B15", "Filter($A$0,0,0,0,0,0,100,100,0,12,3,3,0,0,0,255,1,1,0)", "C15", at("B15", 30, 50), "D15", at("B15", 50, 30),
                "B16", "Filter($A$0,0,0,0,0,0,100,100,0,11,3,3,0,0,0,255,1,1,0)", "C16", at("B16", 30, 50), "D16", at("B16", 50, 30),
                "B17", "Filter($A$0,0,0,0,0,0,100,100,0,10,3,3,0,0,0,255,1,1,0)", "C17", at("B17", 30, 50), "D17", at("B17", 50, 30),
                "B18", "Filter($A$0,0,0,0,0,0,100,100,0,14,3,3,0,0,0,255,1,1,0)", "C18", at("B18", 90, 90), "D18", corner("B18"),
                "B19", "Filter($A$0,0,0,0,0,0,100,100,0,23,3,3,0,0,0,255,1,1,0)", "C19", at("B19", 89, 90), "D19", at("B19", 90, 90), "E19", at("B19", 88, 90),
                "B20", "Filter($A$0,0,0,0,0,0,100,100,0,23,3,3,0,0,0,255,1,2,0)", "C20", at("B20", 88, 90),
                "B21", "Filter($A$0,0,0,0,0,0,100,100,0,19,4,3,0,0,0,255,1,1,0)", "B22", "Filter($A$0,0,0,0,0,0,100,100,0,0,3,4,0,128,0,255,1,1,0)",
                "C22", "GetPixelValue($A$0,0,Point($A$0,0,0,0,5,5,0))", "D22", "GetPixelValue($A$0,10,20,0,40,30)");
            var hq = new BenchSheet(ft).Run("holes", holes, null);
            check(n(hq, "C1") == 200 && n(hq, "D1") == 100, "Fill Dark Holes fills a dark hole inside a part and keeps the background that reaches the edge: " + why(hq, "C1") + " " + why(hq, "D1"));
            check(n(hq, "C7") == 50, "a hole that reaches the filter region's edge is not a hole: " + why(hq, "C7"));
            check(n(hq, "C3") == 70 && hq.Values["D3"].IsError, "Greyscale Distance is the distance from the threshold level, and GetThresh does not read it: " + why(hq, "C3"));
            check(n(hq, "C4") == 128 && n(hq, "C9") == 148, "Local Median Normalization: (pixel - local median) shifted right by one, plus 128: " + why(hq, "C4") + ", a pixel 41 above its median " + why(hq, "C9"));
            check(n(hq, "C5") == Math.Round(100 * Math.Log10(255) - 100 * Math.Log10(100)) && n(hq, "D5") > n(hq, "C5"), "Optical Density is 100 log(255) - 100 log(pixel), as the help writes it: " + why(hq, "C5") + " " + why(hq, "D5"));
            check(n(hq, "C10") == 0, "Edge Magnitude is a dilation minus an erosion: nothing on a flat background: " + why(hq, "C10"));
            check(n(hq, "C11") == Math.Floor(255 * 50.0 / 100), "Stretch maps Min to Max onto 0 to 255, rounded down (Auto Threshold is not one of its parameters): " + why(hq, "C11"));
            check(n(hq, "C12") == 100 && n(hq, "D12") == 255 && n(hq, "C13") == 0, "Threshold Range keeps a pixel from Min to Max, turns the rest white, and the band black with Auto Threshold: " +
                  why(hq, "C12") + " " + why(hq, "D12") + " " + why(hq, "C13"));
            check(n(hq, "C14") == 100 && n(hq, "D14") == 0, "Threshold Range with Min above Max turns the rest black: " + why(hq, "C14") + " " + why(hq, "D14"));
            check(n(hq, "C15") == 100 && n(hq, "D15") == 0 && n(hq, "C16") == 0 && n(hq, "D16") == 100 && n(hq, "C17") == 100 && n(hq, "D17") == 100,
                  "Gradient Vertical is bright on vertical edges, Horizontal on horizontal ones, Full on both, each the step itself: " +
                  why(hq, "C15") + " " + why(hq, "D15") + " / " + why(hq, "C16") + " " + why(hq, "D16") + " / " + why(hq, "C17") + " " + why(hq, "D17"));
            check(n(hq, "C18") == 146 && n(hq, "D18") == 128, "High Pass: (pixel - local mean) shifted right by one, plus 128: " + why(hq, "C18") + " " + why(hq, "D18"));
            check(n(hq, "C19") == 96 && n(hq, "D19") == 159 && n(hq, "E19") == 100 && n(hq, "C20") == 99,
                  "Sharpen reaches one pixel at Smoothness 1 (1-6-1) and two at 2 (1-4-6-4-1), the smoothed copy rounded first: " +
                  why(hq, "C19") + " " + why(hq, "D19") + " " + why(hq, "E19") + " " + why(hq, "C20"));
            check(hq.Values["B21"].IsError && hq.Values["B21"].Text.Contains("Kernel Rows") && hq.Values["B22"].IsError && hq.Values["B22"].Text.Contains("Kernel Columns"),
                  "an even kernel is #ERR for every Filter type");
            check(hq.Values["C22"].IsError && n(hq, "D22") == 50, "GetPixelValue takes six arguments, the point in the fixture's coordinates: " + why(hq, "D22"));
            check(hq.Values["B6"].IsError && hq.Values["B6"].Text.Contains("no 16"), "there is no Filter type 16");
            check(hq.Values["C8"].IsError && n(hq, "D8") > 0 && n(hq, "D8") <= 100 && n(hq, "E8") - n(hq, "D8") == 50,
                  "Greyscale Distance with Auto Threshold measures from the automatic Binarize threshold, between the background and the part: corner " + why(hq, "D8") + ", hole " + why(hq, "E8"));
            var lr = new BenchSheet(ft).Run("lights", lights, null);
            check(n(lr, "C2") == 50 && n(lr, "D2") == 150, "Fill Light Holes fills a light hole inside a dark part: " + why(lr, "C2") + " " + why(lr, "D2"));

            // ---- fits and measures
            var fit = NewSheet(
                "B1", "LineFromNPoints($A$0,0,0,10,10,20,20,30,30,1)", "C1", "GetAngle(B1)", "C2", "GetChi2(B1)", "C3", "GetNPointUsed(B1)",
                "B2", "CircleFromNPoints($A$0,50,10,60,20,50,30,40,20,1)", "C4", "GetX(B2)", "C5", "GetY(B2)", "C6", "GetRadius(B2)", "C7", "GetSigma(B2)",
                "B3", "Line($A$0,0,0,0,0,50,100,50,0)", "B4", "Line($A$0,0,0,0,40,0,40,100,0)", "B5", "LineToLine($A$0,B3,B4,0)",
                "C8", "GetX(B5)", "C9", "GetY(B5)", "C10", "GetAngle(B5)",
                "B6", "LineToCircle($A$0,0,0,100,0,50,30,10,0)", "C11", "GetDistance(B6)",
                "B7", "MidLineToMidLine($A$0,B3,B4,0)", "C12", "GetDistance(B7)",
                "B8", "SegmentFromLines($A$0,B3,Line($A$0,0,0,0,0,70,100,70,0),0)", "C13", "GetY(B8,0)",
                "B9", "LineFromNPoints($A$0,0,0,B10,10,1)", "B10", "1/0");
            var fx = new BenchSheet(fit).Run("x", Image(8, 8, (x, y) => 0), null);
            check(near(n(fx, "C1"), 45, 1e-6) && near(n(fx, "C2"), 0, 1e-9) && n(fx, "C3") == 4, "LineFromNPoints through collinear points: " + why(fx, "C1") + " " + why(fx, "C2"));
            check(near(n(fx, "C4"), 50, 1e-6) && near(n(fx, "C5"), 20, 1e-6) && near(n(fx, "C6"), 10, 1e-6) && near(n(fx, "C7"), 0, 1e-6), "CircleFromNPoints: " + why(fx, "C4") + ", " + why(fx, "C5") + " r " + why(fx, "C6"));
            check(near(n(fx, "C8"), 40, 1e-9) && near(n(fx, "C9"), 50, 1e-9) && near(Math.Abs(n(fx, "C10")), 90, 1e-9), "LineToLine: the crossing and the right angle: " + why(fx, "C8") + ", " + why(fx, "C9") + " " + why(fx, "C10"));
            check(near(n(fx, "C11"), 20, 1e-9) && near(n(fx, "C12"), 10, 1e-9) && near(n(fx, "C13"), 60, 1e-9), "LineToCircle, MidLineToMidLine, SegmentFromLines: " + why(fx, "C11") + " " + why(fx, "C12") + " " + why(fx, "C13"));
            check(fx.Values["B9"].IsError, "one #ERR point makes the fit #ERR, as in Vision Suite");

            // ---- fixtures, sorted blobs, pixels
            var hx = NewSheet(
                "B1", "DetectBlobs($A$0,0,0,0,0,0,300,200,0,0,0,0,128,0,1,1,0,10,1000000,0)",
                "B2", "Point($A$0,0,0,0,290,190,0)", "B3", "SortBlobs(B1,10,4,290,190,0,0)", "C3", "GetX(B3,0)", "C4", "GetNFound(B3)",
                "B4", "SortBlobs(B1,10,1,290,190,0,0)", "D4", "GetX(B4,0)", "E4", "GetX(B4,1)", "F4", "GetX(B4,2)",
                "B12", "SortBlobs(B1,10,0,290,190,0,0)", "D12", "GetY(B12,0)", "E12", "GetY(B12,1)", "F12", "GetY(B12,2)",
                "B13", "SortBlobs(B1,2,7,290,190,0,0)", "C13", "GetNFound(B13)", "D13", "GetWidth(B13,0)", "E13", "GetWidth(B13,1)",
                "B14", "SortBlobs(B1,10,9,290,190,0,0)", "C14", "GetNFound(B14)", "B15", "SortBlobs(B1,0,4,290,190,0,0)", "C15", "GetNFound(B15)",
                "B16", "SortBlobs(B1,10,4,B2,0)", "B17", "SortBlobs(B1,10,1,290,190,90,0)", "D17", "GetY(B17,0)", "E17", "GetY(B17,1)", "F17", "GetY(B17,2)",
                "B5", "Fixtures(B1,B2)", "C5", "GetNFound(B5)", "C6", "GetX(B5,1)", "C7", "GetX(B5,0)",
                "C8", "GetPixelValue($A$0,0,0,0,130,80)", "C9", "GetPixelValue($A$0,0,0,0,30,30)");
            var hr = new BenchSheet(hx).Run("h", bimg, null);
            check(near(n(hr, "C3"), 285, 0.01) && n(hr, "C4") == 3, "SortBlobs by distance from the fixture: the corner blob first: " + why(hr, "C3"));
            check(n(hr, "D4") <= n(hr, "E4") && n(hr, "E4") <= n(hr, "F4") && n(hr, "D12") <= n(hr, "E12") && n(hr, "E12") <= n(hr, "F12"),
                  "SortBlobs Sort By 1 (X) and 0 (Y) from small to large: " + why(hr, "D4") + " " + why(hr, "E4") + " " + why(hr, "F4") + " / " + why(hr, "D12") + " " + why(hr, "E12") + " " + why(hr, "F12"));
            check(n(hr, "C13") == 2 && n(hr, "D13") >= n(hr, "E13"), "SortBlobs Sort By 7 (Width) from the largest, Number to Sort kept: " + why(hr, "C13") + " " + why(hr, "D13") + " " + why(hr, "E13"));
            check(!hr.Values["B14"].IsError && n(hr, "C14") == 0, "SortBlobs with a Sort By outside 0 to 8 gives no blobs: " + why(hr, "C14"));
            check(n(hr, "C15") == 1, "SortBlobs Number to Sort 0 gives one blob, as Vision Suite does: " + why(hr, "C15"));
            check(hr.Values["B16"].IsError, "SortBlobs takes its fixture as three numbers, not a Point cell");
            check(n(hr, "D17") >= n(hr, "E17") && n(hr, "E17") >= n(hr, "F17"), "a fixture turned 90 degrees has its X axis up the image: Sort By X runs from the bottom: " +
                  why(hr, "D17") + " " + why(hr, "E17") + " " + why(hr, "F17"));
            check(n(hr, "C5") == 2 && n(hr, "C6") == 290 && near(n(hr, "C7"), 130, 0.01), "Fixtures from a blob and a point: " + why(hr, "C5") + " " + why(hr, "C6") + " " + why(hr, "C7"));
            check(n(hr, "C8") == 10 && n(hr, "C9") == 200, "GetPixelValue: in the hole and on the square: " + why(hr, "C8") + " " + why(hr, "C9"));

            // ---- colour: red on the left, blue on the right
            var col = Image(100, 50, (x, y) => x < 50 ? 76 : 29);
            col.R = new byte[col.Px.Length]; col.G = new byte[col.Px.Length]; col.B = new byte[col.Px.Length];
            for (int k = 0; k < col.Px.Length; k++) { bool left = k % 100 < 50; col.R[k] = (byte)(left ? 255 : 0); col.B[k] = (byte)(left ? 0 : 255); }
            var cs = NewSheet(
                "B1", "ExtractColorHistogram($A$0,0,0,0,0,0,50,50,0,0,0,0)", "B2", "ExtractColorHistogram($A$0,0,0,0,50,0,50,50,0,0,0,0)",
                "C1", "HistMean(B1,0,255,0)", "C2", "HistMean(B1,0,255,2)", "C3", "HistMean(B1,0,255,3)",
                "C4", "HistMean(B2,0,255,3)", "C5", "HistMean(B2,0,255,4)", "C6", "HistMean(B2,0,255,5)", "C7", "HistCount(B2,0,255)");
            var cr = new BenchSheet(cs).Run("c", col, null);
            check(n(cr, "C1") == 255 && n(cr, "C2") == 0 && n(cr, "C3") == 0, "a red region: R 255, B 0, hue 0: " + why(cr, "C1") + " " + why(cr, "C2") + " " + why(cr, "C3"));
            check(n(cr, "C4") == 170 && n(cr, "C5") == 255 && n(cr, "C6") == 85 && n(cr, "C7") == 2500, "a blue region: hue 240 degrees = 170, saturation 255, intensity 85: " + why(cr, "C4") + " " + why(cr, "C5") + " " + why(cr, "C6"));
        }

        /// <summary>Counters, registers and statistics over a sequence of images (levels 10, 20, 30, 5).</summary>
        static void BentRegions(Action<bool, string> check)
        {
            // a ring of 200 between radius 15 and 25 around (100, 100), its left half 120, the rest 50
            Func<int, int, int> level = (x, y) =>
            {
                double d = Math.Sqrt(Math.Pow(x + 0.5 - 100, 2) + Math.Pow(y + 0.5 - 100, 2));
                return d >= 15 && d <= 25 ? (x + 0.5 < 100 ? 120 : 200) : 50;
            };
            var img = Image(200, 200, level);
            double w = 2 * Math.PI * 20;
            Func<double, string> f = d => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            var sh = NewSheet(
                // Curve 360: the centre line (Width long) closes into a ring of radius Width / 2 pi, its centre on the +Y side
                "B1", "ExtractHistogram($A$0,0,0,0,100,75," + f(w) + ",10,0,360,0,0)", "C1", "HistCount(B1,0,255)", "D1", "HistCount(B1,120,120)",
                // Curve -360: the centre on the -Y side
                "B2", "ExtractHistogram($A$0,0,0,0,100,115," + f(w) + ",10,0,-360,0,0)", "C2", "HistCount(B2,0,255)",
                // Curve 180 from the top of the ring: the right half
                "B3", "ExtractHistogram($A$0,0,0,0,100,75," + f(w / 2) + ",10,0,180,0,0)", "C3", "HistMean(B3,0,255)",
                // the same ring through a fixture turned 90 degrees: the origin is at (125, 100), the +Y side is -x
                "B4", "ExtractHistogram($A$0,100,100,90,0,-25," + f(w) + ",10,0,360,0,0)", "C4", "HistCount(B4,200,200)", "D4", "HistCount(B4,0,255)",
                "B5", "FindLine($A$0,0,0,0,100,75," + f(w) + ",10,0,360,0,0,10,0,0,1,0)",
                "B6", "DetectBlobs($A$0,0,0,0,100,75," + f(w) + ",10,0,360,0,0,150,0,1,1,0,10,100000,0)", "C6", "GetNFound(B6)", "D6", "GetX(B6,0)");
            var r = new BenchSheet(sh).Run("ring", img, null);
            Func<string, double> n = a => r.Values[a].IsError ? double.NaN : Bench.Num(r.Values[a]);
            double ringPx = Math.PI * (25 * 25 - 15 * 15);
            check(Math.Abs(n("C1") - ringPx) < 40 && n("D1") > 0.4 * ringPx, "Curve 360 closes the region into the ring around its +Y side: " + n("C1") + " px, " + n("D1") + " on the left");
            check(Math.Abs(n("C2") - n("C1")) < 3, "Curve -360 bends the other way: the same ring from below: " + n("C2"));
            check(n("C3") == 200, "Curve 180 from the top of the ring is its right half: mean " + n("C3"));
            check(Math.Abs(n("D4") - n("C1")) < 3 && n("C4") > 0.4 * ringPx, "a bent region follows its fixture: " + n("D4"));
            check(r.Missing.ContainsKey("B5"), "FindLine in a bent region needs Vision Suite: " + string.Join(", ", r.Missing.Values.ToArray()));
            check(n("C6") == 1 && n("D6") > 110, "DetectBlobs in a ring finds its bright right half: " + n("C6") + " blob(s) at x " + n("D6"));

            // the user's ring cell: ExtractHistogram($A$0,$B$8,$C$8,0,-5.334,-10.385,48,10,338.296,360,0,0) around each found
            // hole puts the ring's centre within 2 px of the hole (and InspectEdge's Curve -360 ring within 2 px of its part)
            double cx, cy, rad, dx, dy;
            int sign;
            Bench.CurvedFrame(new BStruct { Type = "Region", X = -5.334, Y = -10.385, W = 48, H = 10, Angle = 338.296, Curve = 360 }, out cx, out cy, out rad, out sign, out dx, out dy);
            check(Math.Sqrt(cx * cx + cy * cy) < 2, "the user's Curve 360 ring is centred on its fixture: " + Bench.Fmt(cx) + ", " + Bench.Fmt(cy));
            Bench.CurvedFrame(new BStruct { Type = "Region", X = -66.43, Y = 39.603, W = 546.675, H = 19.222, Angle = 57.97, Curve = -360 }, out cx, out cy, out rad, out sign, out dx, out dy);
            check(Math.Sqrt(cx * cx + cy * cy) < 2, "the user's Curve -360 caliper ring is centred on its fixture: " + Bench.Fmt(cx) + ", " + Bench.Fmt(cy));

            // ---- region controls as the playbook decodes them
            // the documented check: fixture (847.8, 784.4, -3.09) and relative X 164.3, Y -218.2, angle 176.4 give image
            // 1000.1, 557.6, 173.3
            var rel = new ControlStates.Shape { Kind = "rect", X = 164.3, Y = -218.2, W = 20, H = 10, Angle = 176.4 };
            var big = Image(1200, 900, (x, y) => 100);
            var ctl = NewSheet(
                "B1", "EditRegion($A$0,847.8,784.4,-3.09,1,1,1,0,\"R\",0)", "C1", "GetX(B1)", "D1", "GetY(B1)", "E1", "GetAngle(B1)",
                "B2", "EditCompositeRegion($A$0,0,0,0,1,1,1,1,1,\"Order\",0)", "C2", "ExtractHistogram($A$0,0,0,0,0,0,0,0,0,0,B2,0)", "D2", "HistCount(C2,0,255)",
                "B3", "EditPoint($A$0,10,20,0,1,\"P\",2)", "C3", "GetX(B3)", "D3", "GetY(B3)",
                "B4", "EditPoint($A$0,0,0,0,1,\"Other\",2)",
                "B5", "EditCompositeRegion($A$0,0,0,0,1,1,1,1,1,\"Poly\",0)", "C5", "ExtractHistogram($A$0,0,0,0,0,0,0,0,0,0,B5,0)",
                "B6", "EditRegion($A$0,100,100,90,1,1,1,0,\"S\",0)", "C6", "GetX(B6)", "D6", "GetY(B6)", "E6", "GetAngle(B6)",
                "F7", "Point", "B7", "EditPoint($A$0,0,0,0,1,$F$7,2)", "C7", "GetX(B7)", "D7", "GetY(B7)");
            ctl.Get("B1").State = ControlStates.Bytes(ControlStates.EditRegion(rel, rel, "R"));
            // Region Add, Circle Subtract, smaller Circle Add: the last shape that holds a pixel decides
            var order = new[]
            {
                new ControlStates.Shape { Kind = "rect", X = 100, Y = 100, W = 40, H = 30 },
                new ControlStates.Shape { Kind = "circle", Add = false, X = 120, Y = 115, R = 10 },
                new ControlStates.Shape { Kind = "circle", X = 120, Y = 115, R = 5 }
            };
            ctl.Get("B2").State = ControlStates.Bytes(ControlStates.EditCompositeRegion(order, order, "Order"));
            Func<string, float[], byte[]> point = (nm, yx) =>
            {
                var ms = new MemoryStream();
                var bw = new BinaryWriter(ms);
                foreach (var v in yx) bw.Write(v);
                var nb = System.Text.Encoding.UTF8.GetBytes(nm);
                bw.Write(nb.Length); bw.Write(nb); bw.Write(0);
                bw.Flush();
                return ms.ToArray();
            };
            ctl.Get("B3").State = ControlStates.Bytes(point("P", new[] { 50f, 60f, 70f, 70f }));
            ctl.Get("B4").State = ControlStates.Bytes(point("P", new[] { 50f, 60f, 50f, 60f }));
            ctl.Get("B5").State = ControlStates.Bytes(new byte[] { 1, 1, 2, 0, 0, 0, 0 });
            // a state from the user's jobs (Game-changer, N13): GetX 502.423, GetY 561.34 beside it
            ctl.Get("B7").State = ControlStates.Bytes(Convert.FromBase64String("u1UMRC02+0O7VQxELTb7QwUAAABQb2ludAAAAAA="));
            var cbs = new BenchSheet(ctl);
            cbs.Override("B6", BVal.S(new BStruct { Type = "Region", X = 10, Y = 0, W = 20, H = 10 }));
            var cr = cbs.Run("ctl", big, null);
            Func<string, double> cn = a => cr.Values[a].IsError ? double.NaN : Bench.Num(cr.Values[a]);
            check(Math.Abs(cn("C1") - 1000.1) < 0.15 && Math.Abs(cn("D1") - 557.6) < 0.15 && Math.Abs(cn("E1") - 173.3) < 0.05,
                  "EditRegion through its fixture gives the playbook's checked image values: " + Bench.Fmt(cn("C1")) + ", " + Bench.Fmt(cn("D1")) + ", " + Bench.Fmt(cn("E1")));
            double want = 1200 - Math.PI * 100 + Math.PI * 25;
            check(Math.Abs(cn("D2") - want) < 25, "a composite is built in list order (a circle added after a subtracted one comes back): " + cn("D2") + " of about " + Bench.Fmt(want));
            check(cn("C3") == 70 && cn("D3") == 70, "EditPoint read from its state (Y before X) and moved by its fixture");
            check(Math.Abs(cn("C7") - 502.423) < 0.001 && Math.Abs(cn("D7") - 561.34) < 0.001 && cr.QualityOf("C7") == BenchSheet.Exact,
                  "a real EditPoint state, its name from another cell, gives the GetX and GetY its job shows: " + cn("C7") + ", " + cn("D7"));
            check(cr.Missing.ContainsKey("B4"), "an EditPoint state that does not have the layout is not guessed: needs Vision Suite");
            check(cr.Missing.ContainsKey("B5") && cr.Missing["B5"].Contains("Polygon"), "a Polygon subregion is not decoded: " + (cr.Missing.ContainsKey("B5") ? cr.Missing["B5"] : ""));
            check(Math.Abs(cn("C6") - 100) < 1e-6 && Math.Abs(cn("D6") - 110) < 1e-6 && cn("E6") == 90, "a region given as a setting is placed by the control's fixture: " + cn("C6") + ", " + cn("D6"));
        }

        static void Loops(Action<bool, string> check)
        {
            var sh = NewSheet(
                "B1", "Repeat($A$0,4,C1:E3)",
                "C1", "GetLoopCount($B$1)", "C2", "C1*10", "C3", "StoreData($A$0,$C$2,100,GetLoopReset($B$1))",
                "D1", "GetLoopReset($B$1)", "D2", "Count($A$0,9999999,0,0)",
                "F1", "GetCount($C$3)", "F2", "GetValue($C$3,0)", "F3", "GetValue($C$3,4)", "F4", "GetSum($C$3)", "F5", "C2", "F6", "B1+0",
                "B5", "RepeatUntil($A$0,$C$6,100,C5:C6)", "C5", "GetLoopCount($B$5)", "C6", "C5>=3",
                "F7", "B5+0", "F8", "GetLoopCount($B$5)",
                "G2", "Count($A$0,9999999,0,0)", "G1", "ClockedSum($A$0,$G$2,0,0)", "G3", "Maximum($A$0,$G$2,0,-9999999)", "G4", "Minimum($A$0,$G$2,0,9999999)",
                "H7", "ClockedMax($A$0,$G$2,0,-9999999)", "H8", "ClockedMin($A$0,$G$2,0,9999999)", "H9", "7", "H10", "ClockedSum($A$0,$H$9,0,0)",
                "G5", "Repeat($A$0,5001,H1:H1)", "G6", "Repeat($A$0,2,G6:G7)", "H1", "1");
            var img = Image(8, 8, (x, y) => 0);
            var bs = new BenchSheet(sh);
            var runs = new[] { bs.Run("i1", img, null, true, "L"), bs.Run("i2", img, null, true, "L"), bs.Run("i3", img, null, true, "L") };
            Func<int, string, double> n = (k, a) => runs[k].Values[a].IsError ? double.NaN : Bench.Num(runs[k].Values[a]);
            check(n(0, "F6") == 5 && n(0, "F1") == 5, "Repeat with Iterations 4 runs its cells 5 times: " + n(0, "F6") + " passes, " + n(0, "F1") + " stored");
            check(n(0, "F2") == 40 && n(0, "F3") == 0 && n(0, "F4") == 100, "StoreData keeps each pass, newest at index 0: " + n(0, "F2") + " " + n(0, "F3") + " " + n(0, "F4"));
            check(n(0, "F5") == 40, "cells outside the loop read its last pass");
            check(n(1, "F1") == 5 && n(1, "F4") == 100, "GetLoopReset empties the StoreData at the first pass of every image");
            check(n(0, "D2") == 5 && n(1, "D2") == 10, "a counter inside the loop counts every pass: " + n(0, "D2") + " " + n(1, "D2"));
            check(n(0, "D1") == 0, "GetLoopReset is 0 after the first pass");
            check(n(0, "F7") == 4 && n(0, "F8") == 3, "RepeatUntil stops after the pass whose exit cell is not 0: " + n(0, "F7") + " passes, last index " + n(0, "F8"));
            // as Vision Suite ran them (2026-11-10): a counter at 5 gave ClockedSum 10, ClockedMax 4, ClockedMin 0, Maximum 5, Minimum 1
            check(n(0, "G1") == 0 && n(1, "G1") == 1 && n(2, "G1") == 3, "ClockedSum adds the value from before the update (a counter starts at its Preset): " + n(0, "G1") + " " + n(1, "G1") + " " + n(2, "G1"));
            check(n(0, "H10") == 7 && n(2, "H10") == 21, "ClockedSum of a constant adds it on every image: " + n(0, "H10") + " " + n(2, "H10"));
            check(n(0, "G3") == 1 && n(2, "G3") == 3 && n(0, "G4") == 1 && n(2, "G4") == 1, "Maximum and Minimum include this image's value: " + n(0, "G3") + " " + n(2, "G3") + " / " + n(0, "G4") + " " + n(2, "G4"));
            check(n(0, "H7") == 0 && n(2, "H7") == 2 && n(2, "H8") == 0, "ClockedMax and ClockedMin are one image behind: " +
                  n(0, "H7") + " " + n(2, "H7") + " " + n(2, "H8"));
            check(runs[0].Values["G5"].IsError && runs[0].Values["G5"].Text.Contains("0-5000"), "Repeat takes 0-5000 iterations");
            check(runs[0].Values["G6"].IsError && runs[0].Values["G6"].Text.Contains("own cell"), "a loop cannot repeat its own cell");
            check(bs.DependsOnState("C2"), "a cell that reads the loop index is never replayed from a recording");
        }

        static void EventsAndComms(Action<bool, string> check)
        {
            var sh = NewSheet(
                "B1", "Event(1)", "B2", "Event(35)", "B3", "Event(101)",
                "B4", "Count($B$2,9999999,0,0)", "B5", "Count($B$1,9999999,0,0)", "B6", "Count($B$3,9999999,0,0)",
                "C1", "5",
                "C2", "WriteDiscrete($A$0,0,4,$C$1)",
                "C3", "WriteDiscrete($B$3,0,1,1)",
                "C4", "FormatOutputBuffer(0,\"b:d:f:s4\",1,343.42,0.5,\"abcdef\")",
                "C5", "FormatOutputBuffer(0,\"\",0)",
                "C6", "CombineOutputBuffers($C$4:$C$5)",
                "C7", "WriteResultsBuffer($A$0,$A$0,$C$6,1,1,100)",
                "C8", "FormatOutputBuffer(0,\"d:d\",1)",
                "C9", "FormatInputBuffer(\"d:f\")",
                "C10", "ReadUserDataBuffer($A$0,$C$9,100,1,100)",
                "C11", "GetBufferData($C$10,1)", "C12", "GetBufferData($C$10,0)",
                "C13", "ReadDiscrete($A$0,1,3)",
                "C14", "TCPClient(\"10.0.0.5\",3000,0,1000,0,1024)",
                "C15", "FormatString(\"%d,%.2f\",$C$1,2.5)",
                "C16", "WriteDevice($A$0,$C$14,$C$15)",
                "C17", "WriteImage($A$0,$A$0,1,\"ftp.example\",\"u\",\"p\",\"imgs\",\"part1\",2,-1,0,1)",
                "C18", "WriteData($C$15,$A$0,1,\"ftp.example\",\"u\",\"p\",\"logs\",\"log\",3,1)",
                "C19", "SetEvent(200)",
                "C20", "WriteSerial($A$0,$C$15,0)",
                "C21", "TCPClient(\"\",3000,0,1000,0,1024)",
                "C22", "WriteDiscrete($A$0,0,4,1/0)",
                "C23", "Event(5)",
                "C24", "CountError($C$16)",
                "C25", "WriteResultsBuffer($A$0,$A$0,$C$4,0,7,100)",
                "C26", "WriteImage($A$0,$A$0,1,\"h\",\"u\",\"p\",\"imgs\",\"a:b\",2,-1,0,0)",
                "C27", "FormatOutputBuffer(0,\"d:d\",1,1/0)", "C28", "FormatOutputBuffer(1,\"d:d\",1,1/0)", "C29", "WriteDiscrete($A$0,0,4,-1)", "C30", "C2+0", "C31", "WriteDiscrete($A$0,0,2,4)",
                "C32", "TCPClient(\"10.0.0.5\",3001,4,1000,0,1024)", "C33", "WriteDevice($A$0,$C$32,$C$15)", "C34", "WriteDevice($A$0,$C$14,$C$27)");
            var img = Image(8, 8, (x, y) => 0);
            var bs = new BenchSheet(sh);
            var r1 = bs.Run("img1", img, null, true, "s");
            var r2 = bs.Run("img2", img, null, true, "s");
            Func<BenchResult, string, string> outp = (r, a) => { string o; return r.Outputs.TryGetValue(a, out o) ? o : ""; };
            Func<BenchResult, string, double> num = (r, a) => r.Values[a].IsError ? double.NaN : Bench.Num(r.Values[a]);
            check(num(r1, "B4") == 1 && num(r2, "B4") == 1, "Event(35) Job Load Complete fires once, before the first image: " + num(r1, "B4") + " " + num(r2, "B4"));
            check(num(r1, "B5") == 1 && num(r2, "B5") == 2, "Event(1) Job Complete fires on every image");
            check(num(r2, "B6") == 0, "a discrete input event does not fire without inputs=");
            check(outp(r1, "C2").Contains("OUT0=1 OUT1=0 OUT2=1 OUT3=0 (value 5)"), "WriteDiscrete writes the bits of its value: " + outp(r1, "C2"));
            check(outp(r1, "C3").EndsWith(": -"), "an output on an event that does not fire sends nothing: " + outp(r1, "C3"));
            var buf = r1.Values["C4"];
            check(buf.Kind == BKind.Struct && buf.Obj.Fields.Count == 4 && buf.Obj.Fields[1].Num == 343 && buf.Obj.Fields[1].Note.Contains("fraction") &&
                  buf.Obj.Fields[2].Offset == 5 && buf.Obj.Fields[3].Text == "abcd" && buf.Obj.Field("bytes", 0) == 13,
                  "FormatOutputBuffer packs each value as its type (d drops the fraction, s4 cuts the text, offsets follow the sizes)");
            check(outp(r1, "C7").Contains("to EtherNet/IP, result code 1, 13 bytes, little endian (EtherNet/IP default)") && outp(r1, "C7").Contains("1:d=343"),
                  "WriteResultsBuffer shows what the PLC receives: " + outp(r1, "C7"));
            check(r1.Values["C8"].IsError, "a format with more types than values is an argument error");
            check(r1.Values["C11"].IsError && r1.Skipped.ContainsKey("C10") && r1.Skipped["C10"].Contains("inputs="), "a read without inputs= is not worked out, and says how to give it");
            check(r1.Skipped.ContainsKey("C13"), "ReadDiscrete without an input is not worked out");
            check(outp(r1, "C16") == "WriteDevice: TCP client to 10.0.0.5:3000: \"5,2.50\" + CR+LF", "WriteDevice sends the string with the packet terminator: " + outp(r1, "C16"));
            check(outp(r1, "C17") == "WriteImage: part1.png to FTP ftp.example, folder imgs, graphics as an SVG file", "WriteImage's file, storage and overlay: " + outp(r1, "C17"));
            check(outp(r1, "C18") == "WriteData: appends \"5,2.50\" to log.csv on FTP ftp.example, folder logs", "WriteData's data, file and format: " + outp(r1, "C18"));
            check(outp(r1, "C19").Contains("queues External 0 (Event(200)) after this image"), "SetEvent queues its event after the job: " + outp(r1, "C19"));
            check(outp(r1, "C20").Contains("\"5,2.50\" + the output terminator (UTF-8)"), "WriteSerial: " + outp(r1, "C20"));
            check(r1.Values["C21"].IsError && r1.Values["C21"].Text.Contains("host is empty"), "TCPClient with an empty host is #ERR");
            check(r1.Values["C22"].IsError && outp(r1, "C22").Contains("nothing sent"), "an output whose value is #ERR sends nothing");
            check(r1.Values["C23"].IsError, "Event(5) is not an event code");
            check(num(r1, "C24") == 0, "an output that sends is not #ERR on the bench (the camera Online)");
            check(r1.Values["C25"].IsError && r1.Values["C25"].Text.Contains("protocol"), "WriteResultsBuffer protocol 7 is out of range");
            check(r1.Values["C26"].IsError && r1.Values["C26"].Text.Contains("file name"), "a ':' in WriteImage's file name is refused");
            check(r1.Values["C27"].Kind == BKind.Struct && r1.Values["C27"].Obj.Fields.Count == 2 && r1.Values["C28"].IsError,
                  "FormatOutputBuffer WithErr 0 still fills the buffer when a value is #ERR, WithErr 1 is #ERR (help)");
            check(r1.Values["C29"].IsError && num(r1, "C30") == 5, "WriteDiscrete holds the value it wrote and refuses a negative one");
            check(r1.Values["C31"].IsError, "WriteDiscrete refuses a value wider than its bits (#ERR for any invalid input, help 26.2)");
            check(outp(r1, "C33").Contains("nothing") && !r1.Values["C33"].IsError, "TCPClient with Packet Type 4 connects to nothing and sends nothing, without #ERR (measured): " + outp(r1, "C33"));
            check(outp(r1, "C34").Contains("CR+LF alone"), "a FormatOutputBuffer buffer written through a text Packet Type goes out as the terminator alone (measured): " + outp(r1, "C34"));

            // inputs=: the PLC's user data, the input bits, a discrete input edge on one image
            var before = bs.Hashes["C11"];
            bs.Input("C10", new Dictionary<string, BVal> { { "*", BVal.L(new List<BVal> { BVal.N(12.7), BVal.N(3.25) }) } });
            bs.Input("C13", new Dictionary<string, BVal> { { "*", BVal.N(5) } });
            bs.Input("B3", new Dictionary<string, BVal> { { "img2", BVal.N(1) } });
            check(bs.Hashes["C11"] != before, "an input changes the content hash of what reads it (a recording without it is not replayed)");
            bs.ResetState();
            var q1 = bs.Run("img1", img, null, true, "t");
            var q2 = bs.Run("img2", img, null, true, "t");
            check(num(q1, "C11") == 3.25 && num(q1, "C12") == 12, "GetBufferData reads the user data in the FormatInputBuffer's types: " + num(q1, "C11") + " " + num(q1, "C12"));
            check(num(q1, "C13") == 5, "ReadDiscrete takes its word from inputs=");
            check(num(q1, "B6") == 0 && num(q2, "B6") == 1 && outp(q1, "C3").EndsWith(": -") && outp(q2, "C3").Contains("OUT0=1"),
                  "an input edge on one image fires the cells on that event on that image only");
            bs.Input("C13", new Dictionary<string, BVal> { { "*", BVal.N(9) } });
            check(bs.Run("img3", img, null, true, "u").Values["C13"].IsError, "an input word wider than the bits read is refused");
        }

        static void History(Action<bool, string> check)
        {
            var sh = NewSheet(
                "B1", "ExtractHistogram($A$0,0,0,0,0,0,4,4,0,0,0,0)", "B2", "HistMean(B1,0,255)",
                "C1", "CountPassFail($A$0,B2>15,0)", "C2", "GetPassCount(C1)", "C3", "GetFailCount(C1)", "C4", "GetTotalCount(C1)",
                "D1", "ShiftRegister($A$0,B2,3,0)", "D2", "GetValue(D1,0)", "D3", "GetValue(D1,1)", "D4", "GetMean(D1)", "D5", "GetValue(D1,2)",
                "E1", "ComputeStats($A$0,B2,0)", "E2", "GetMean(E1)", "E3", "GetMax(E1)", "E4", "GetNumSamples(E1)",
                "F1", "OneShot(B2>15)", "G1", "Count($A$0,9999999,0,0)", "G2", "G1+0", "H1", "Accumulate($A$0,B2,0,0)",
                "I1", "B2>25", "I2", "Latch(I1,B2)", "J1", "CountPassFail($A$0,B4,0)", "J2", "GetErrorCount(J1)", "B4", "Abs(1/(B2-30))");
            var bs = new BenchSheet(sh);
            var levels = new[] { 10, 20, 30, 5 };
            var seen = new List<string>();
            BenchResult r = null;
            foreach (var lv in levels)
            {
                r = bs.Run("i" + lv, Image(4, 4, (x, y) => lv), null, true, "a");
                Func<string, string> v = a => { BVal x; return r.Values.TryGetValue(a, out x) ? (x.IsError ? "#ERR" : x.Show()) : "?"; };
                seen.Add(v("F1") + "/" + v("G2") + "/" + v("H1") + "/" + v("I2") + "/" + v("D3"));
            }
            Func<string, double> n = a => { BVal x; return r.Values.TryGetValue(a, out x) && !x.IsError ? Bench.Num(x) : double.NaN; };
            check(n("C2") == 2 && n("C3") == 2 && n("C4") == 4, "CountPassFail over 4 images: 2 pass, 2 fail: " + n("C2") + " " + n("C3") + " " + n("C4"));
            check(n("D2") == 5 && n("D3") == 30 && n("D5") == 20 && Math.Abs(n("D4") - 55.0 / 3) < 1e-9, "ShiftRegister keeps the last 3, newest first: " + n("D2") + " " + n("D3") + " " + n("D5") + " mean " + n("D4"));
            check(Math.Abs(n("E2") - 16.25) < 1e-9 && n("E3") == 30 && n("E4") == 4, "ComputeStats since the start: " + n("E2") + " " + n("E3") + " " + n("E4"));
            check(string.Join(" ", seen.ToArray()) == "0/1/10/0/10 1/2/30/0/10 0/3/60/30/20 0/4/65/30/30",
                  "OneShot, Count, Accumulate, Latch and the previous value, image by image: " + string.Join(" ", seen.ToArray()));
            check(n("J2") == 1, "an #ERR value counts as an error in CountPassFail: " + n("J2"));
            // the first image of the register fills every step
            var first = new BenchSheet(sh).Run("one", Image(4, 4, (x, y) => 7), null, true, "x");
            check(Bench.Num(first.Values["D5"]) == 7 && Bench.Num(first.Values["D3"]) == 7, "the first value fills every step of a ShiftRegister");
            // another sequence (a sweep combination) keeps its own history; a reset starts afresh
            var other = bs.Run("i10", Image(4, 4, (x, y) => 10), null, true, "b");
            check(Bench.Num(other.Values["G2"]) == 1, "each run sequence counts on its own: " + other.Values["G2"].Show());
            bs.ResetState();
            var again = bs.Run("i10", Image(4, 4, (x, y) => 10), null, true, "a");
            check(Bench.Num(again.Values["G2"]) == 1, "ResetState starts the counters afresh: " + again.Values["G2"].Show());
            // a recorded value of a counter is Vision Suite's history, not the bench's: never replayed
            var rec = new Dictionary<string, BVal> { { bs.Hashes["G1"], BVal.N(999) }, { bs.Hashes["H1"], BVal.N(999) } };
            var withRec = bs.Run("i20", Image(4, 4, (x, y) => 20), rec, true, "a");
            check(Bench.Num(withRec.Values["G2"]) == 2 && Bench.Num(withRec.Values["H1"]) == 30, "counters are worked out from the bench's own history, not replayed");
        }

        static void HashesAndRecordings(Action<bool, string> check)
        {
            // a design: a locator the bench has no version of, getters, a threshold and the decision
            Func<Sheet> design = () =>
            {
                var s = NewSheet(
                    "B2", "EditInt(0,100)",
                    "B3", "InspectEdge($A$0,0,0,0,0,0,640,480,0,0,0,5,5,0,50,3,0,0,20,B4)",
                    "B4", "TrainBead($A$0,0,0,0,0,0,440,320,0,0,0,0,0,1,1,4,1,20,0,0,0,0)",
                    "C3", "GetNFound(B3)", "D3", "GetScore(B3,0)", "E3", "GetX(B3,0)",
                    "F3", "If(C3>0,D3,0)", "G3", "F3>=B2", "H3", "PlotCircle($A$0,E3,100,10,\"\",0xFF0000,1)", "I3", "GetBeadTrained(B4)");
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
            put("B8", "inspectedge($A$0, 0,0,0,0,0,640,480,0,0,0,5,5,0,50,3,0,0,20, B9 )");
            put("B9", "TrainBead($A$0,0,0,0,0,0,440,320,0,0,0,0,0,1,1,4,1,20,0,0,0,0)");
            put("C8", "GetNFound( $B$8 )"); put("D8", "GetScore(B8, 0)"); put("E8", "GetX(B8,0)");
            put("F8", "If((C8>0),D8,0)"); put("G8", "F8 >= B7"); put("H8", "PlotCircle($A$0,E8,100,10,\"\",16711680,1)"); put("I8", "GetBeadTrained(B9)");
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
                saved.Get("I8").Result = JsonNumber.From(1L);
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
            moved.Sheet.Get("B3").Expression = moved.Sheet.Get("B3").Expression.Replace(",0,50,3,", ",0,40,3,");
            var miss = new BenchSheet(moved.Sheet).Run("good", g, recorded["good"]);
            check(miss.Missing.ContainsKey("B3") && miss.QualityOf("G3") == 2, "a changed tool the bench has no version of needs Vision Suite again");
            check(miss.Values["I3"].Num == 1 && miss.QualityOf("I3") == BenchSheet.Exact, "the training's state is replayed: its content did not change");
            check(!miss.Missing.ContainsKey("B4") || miss.Skipped.ContainsKey("B4"), "the training is not listed as an image tool while its reader cannot run");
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
            check(find != null && bs.TClass(find) == BenchSheet.Approx, "the demo's PatMax locator is worked out on the bench (approximate)");
            // the bench's own PatMax, trained on the training image as the build trains it: no stand-in at all
            var local = new BenchSheet(sheet) { TrainingImage = first, TrainingImageName = "demo_01_good.png" };
            foreach (var f in images)
            {
                var name = Path.GetFileNameWithoutExtension(f);
                int[] want;
                if (!DemoExpect.TryGetValue(name, out want)) continue;
                var r = local.Run(name, load(f), null);
                Func<string, string> v = n => { BVal x; var a = local.Resolve(n); return a != null && r.Values.TryGetValue(a, out x) ? (x.IsError ? "#ERR(" + x.Text + ")" : x.Show()) : "?"; };
                var got = v("Result_Pass") + "/" + v("Result_RingsFound") + "/" + v("Result_RingsFail");
                check(got == want[0] + "/" + want[1] + "/" + want[2], "demo " + name + " with the bench's PatMax: expected pass/found/failed " + want[0] + "/" + want[1] + "/" + want[2] + ", the bench says " + got);
                check(r.Missing.Count == 0, "demo " + name + " with the bench's PatMax: nothing needs Vision Suite (" + string.Join(", ", r.Missing.Values.Distinct().ToArray()) + ")");
            }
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
