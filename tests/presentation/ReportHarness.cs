// Exercises the production report writer against in-memory synthetic data.
// Does not create, import, sign, or modify a .jobx file or drive Vision Suite.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using IsvsMcp;

namespace IsvsMcp
{
    public sealed class ToolException : Exception { public ToolException(string message) : base(message) { } }
    public sealed class JobArchive
    {
        public Dictionary<string, Sheet> Sheets = new Dictionary<string, Sheet>();
        public JsonObject Manifest = Json.Obj("AcqSettings", Json.Obj("imageWidth", 4096));
        public bool HasSignature { get { return false; } }
        public static JobArchive Load(string path)
        {
            if (path.Contains("many-steps")) return ManySteps();
            var archive = new JobArchive();
            var sheet = new Sheet(new JsonObject());
            Add(sheet, "A0", "'STEP 1 - Inspection settings", "", "", true);
            Add(sheet, "B1", "'Expected rings", "", "", false);
            Add(sheet, "C1", "EditInt(24,0,100)", "Setting_Expected", "24", false);
            sheet.Get("C1").State = Json.Obj("value", 24, "min", 0, "max", 100);
            Add(sheet, "A4", "'STEP 2 - Locate and inspect", "", "", true);
            Add(sheet, "B5", "'Find rings", "", "", false); sheet.Get("B5").Style = "font-weight:bold";
            Add(sheet, "C5", "FindPatterns(A0)", "Model_Rings", "24", false);
            Add(sheet, "B6", "'Rings found", "", "", false);
            Add(sheet, "C6", "Count(C5)", "Result_Found", "24", false);
            Add(sheet, "B7", "'Gaps", "", "", false);
            Add(sheet, "C7", "Count(C5)", "Result_Gaps", "0", false);
            Add(sheet, "B8", "'Inspection result", "", "", false);
            Add(sheet, "C8", "C6=24", "Result_Pass", "1", false);
            Add(sheet, "B9", "'Total time", "", "", false);
            Add(sheet, "C9", "GetJobTimeOutElapsed()", "Speed_TotalMs", "42", false);
            archive.Sheets["Inspection"] = sheet;
            return archive;
        }

        /// <summary>A synthetic tray-pick job with many sections: 12 steps of labelled tools on the left and 10 tables
        /// (one row per part) on the right, about the size of a real pick job. Its walkthrough does not fit on one page.</summary>
        static JobArchive ManySteps()
        {
            var archive = new JobArchive();
            var sheet = new Sheet(new JsonObject());
            string[] steps = { "Inspection settings", "Acquire and calibrate", "Clean the image", "Find the tray", "Find the parts", "Measure the heights",
                               "Choose the top layer", "Pick the part", "Check the gripper clearance", "Results", "Show the result on the image", "Outputs to the robot" };
            string[] tools = { "FindPatterns", "ExtractBlobs", "FindLine", "Filter", "FindEdges", "ExtractHistogram", "CalibrateGrid", "PointToPoint" };
            int row = 0;
            for (int s = 0; s < steps.Length; s++)
            {
                Add(sheet, "B" + row, "'STEP " + (s + 1) + "  -  " + steps[s].ToUpperInvariant(), "", "", true);
                row++;
                for (int k = 0; k < 6; k++, row++)
                {
                    Add(sheet, "B" + row, "'" + steps[s] + ": tool " + (k + 1), "", "", false); sheet.Get("B" + row).Style = "font-weight:bold";
                    Add(sheet, "D" + row, tools[(s + k) % tools.Length] + "(A0)", "", "", false);
                    Add(sheet, "F" + row, "'Looks at the region the step before found; the setting in STEP 1 sets how strict it is.", "", "", false);
                }
                row++;
            }
            // the results the runs record, under STEP 10
            string[,] results = { { "Pick side", "Result_Side", "" }, { "Pick X", "Result_PickX", "mm" }, { "Pick Y", "Result_PickY", "mm" }, { "Pick angle", "Result_Angle", "deg" },
                                  { "Pick height", "Result_Height", "mm" }, { "Parts on the top layer", "Result_TopCount", "" }, { "Part to pick", "Result_Pass", "" }, { "Total time", "Speed_TotalMs", "ms" } };
            for (int k = 0; k < results.GetLength(0); k++, row++)
            {
                Add(sheet, "B" + row, "'" + results[k, 0], "", "", false);
                Add(sheet, "C" + row, "Count(A0)", results[k, 1], "1", false);
                if (results[k, 2].Length > 0) Add(sheet, "D" + row, "'" + results[k, 2], "", "", false);
            }
            // ten tables on the right, one row per part
            int trow = 0;
            for (int t = 0; t < 10; t++)
            {
                Add(sheet, "M" + trow, "'TABLE " + (t + 1) + "  -  PARTS SEEN BY TOOL " + (t + 1), "", "", true);
                trow++;
                for (int c = 0; c < 12; c++)
                {
                    var head = sheet.GetOrCreate(CellAddr.Format(12 + c, trow));
                    head.Expression = "'Column " + (c + 1) + (c % 3 == 0 ? " (mm)" : "");
                    head.Style = "font-weight:bold;color:rgba(255,255,255,1);background-color:rgba(64,64,64,1)";
                }
                trow++;
                for (int r = 0; r < 12; r++, trow++)
                    for (int c = 0; c < 12; c++) Add(sheet, CellAddr.Format(12 + c, trow), "GetX(A0," + r + ")", "", "", false);
                trow++;
            }
            archive.Sheets["Inspection"] = sheet;
            return archive;
        }

        static void Add(Sheet sh, string address, string expression, string name, string value, bool section)
        {
            var c = sh.GetOrCreate(address); c.Expression = expression; c.Name = name;
            if (value != "") c.Result = new JsonNumber(value);
            if (section) c.Style = "font-weight:bold;background-color:rgba(255,204,0,1)";
        }
    }
}

public static class ReportHarness
{
    // synthetic demo images from examples/demo-ring-check (no customer data); the run screenshots of the sample reports
    static readonly string Images = Path.GetFullPath(Path.Combine("examples", "demo-ring-check", "images"));
    static string Shot(string name) { var p = Path.Combine(Images, name); return File.Exists(p) ? p : null; }

    static JobDocument.ImageRun Run(string name, string pass, string time, string found, string gaps)
    {
        var r = new JobDocument.ImageRun { Name = name, ScreenshotPath = Shot(name) };
        if (pass != null) r.Results["Result_Pass"] = pass;
        if (time != null) r.Results["Speed_TotalMs"] = time;
        r.Results["Speed_FindMs"] = "18"; r.Results["Speed_InspectMs"] = "22"; r.Results["Speed_LimitMs"] = "100";
        r.Results["Result_Found"] = found; r.Results["Result_Gaps"] = gaps;
        return r;
    }
    static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    static int Count(string html, string what) { return Regex.Matches(html, Regex.Escape(what)).Count; }

    public static int Main(string[] args)
    {
        var dest = Path.GetFullPath(args.Length > 0 ? args[0] : "artifacts/presentation"); Directory.CreateDirectory(dest);
        var fixture = Path.Combine(dest, "synthetic-input.txt"); File.WriteAllText(fixture, "Synthetic report input; not a Vision Suite job.");
        // the connector draws report images with System.Drawing; here the synthetic PNGs go in as they are
        JobDocument.RenderImage = (file, figure, size) => File.ReadAllBytes(file);
        var runs = new List<JobDocument.ImageRun> {
            Run("demo_01_good.png", "1", "42", "24", "0"), Run("demo_02_gap.png", "0", "45", "24", "1"),
            Run("demo_03_two_gaps.png", "0", "48", "23", "2"), Run("demo_04_dim.png", "1", "44", "24", "0") };
        runs[0].Set = "train"; runs[1].Set = "train"; runs[0].Label = "good"; runs[1].Label = "bad";
        runs[2].Set = "test"; runs[3].Set = "test"; runs[2].Label = "bad"; runs[3].Label = "good";
        runs[3].Reviewed = "NG: ring 7 sits on its edge; the brightness check passed it";
        runs[2].Description = "Two rings with a gap, one ring missing";
        var path = Path.Combine(dest, "demo-report.html");
        JobDocument.Write(fixture, "Demo-Ring-Check / synthetic fixture", path, "Ring integrity inspection",
            "Design preview with synthetic data and illustrative timings.\n\nInspect a tray of 24 rings. Reject the tray if a ring is missing or its rim has a gap.",
            "- Adjust inspection settings in Vision Suite.\n- Re-run all test images after changing lighting or camera position.\n- Keep the report package with the job.",
            runs, f => f == "FindPatterns" ? "Locate trained ring patterns in the inspection image." : "Standard In-Sight spreadsheet function.",
            "Demo-Ring-Check.design.json", null, "Green circle: a complete ring. Red circle: a ring with a gap.",
            (JsonObject)Json.Parse("{\"title\":\"Ring integrity inspection\",\"subtitle\":\"Demo ring check\",\"prepared_for\":\"Synthetic demo (no customer data)\"," +
                "\"goal\":\"Reject a tray when any of its 24 rings is missing or has a gap in the rim.\",\"assessment\":\"feasible\"," +
                "\"findings\":[{\"title\":\"Gaps read by brightness\",\"text\":\"Eight slices around each ring compare the dimmest with the brightest; a gap drops below 40 %.\"}," +
                "{\"title\":\"Whole tray, one camera\",\"text\":\"A 12 MP sensor covers all 24 rings at about 0.08 mm per pixel.\"},{\"title\":\"Inside 50 ms\",\"text\":\"Illustrative timings stay under the 50 ms budget.\"}]," +
                "\"requirements\":{\"Product and part\":[[\"Part\",\"Rings, 24 per tray\"],[\"Defect\",\"Gap in the rim\"]],\"Operation and integration\":[[\"Budget\",\"50 ms per tray\"],[\"Output\",\"Pass bit to the PLC\"]]}," +
                "\"proposed_system\":{\"camera\":\"IS3812M\",\"lens\":\"16 mm C-mount\",\"light\":\"red ring light\",\"working_distance_mm\":400}," +
                "\"next_steps\":[\"Confirm the light position on the machine\",\"Run the held-back test images\"]}"),
            new JobDocument.ReportCamera { Model = "IS3812M", Family = "In-Sight 3800", Width = 4096, Height = 3000, PixelUm = 3.45, SensorW = 14.13, SensorH = 10.35 });
        var html = File.ReadAllText(path);
        Require(html.Contains("<svg") && html.Contains("aria-label=\"Cognex\""), "Cognex wordmark not embedded");
        Require(!html.Contains("https://"), "Report must not load anything from the network");
        Require(html.Contains("48 ms") && html.Contains("45 ms"), "Timing summary incorrect");
        Require(html.Contains("<thead>") && html.Contains("class=\"slide cover\"") && html.Contains("Assessment"), "Report structure missing");
        // results: the held-back test images large with their description (the training images here are all as their labels
        // say, so none is shown), then ONE overall test results page with a statistics card per set; no per-image table
        Require(Count(html, "<figure class=\"shot\"") == 2 && Count(html, "data:image/png;base64,") >= 2, "Every test image needs its own large picture");
        Require(html.Contains(">Test images<") && !html.Contains("Training images to look at"), "Test image pages missing");
        Require(!html.Contains("Results per image") && !html.Contains("All test images") && !html.Contains("Inspection evidence"), "The per-image table and the old picture pages are gone");
        Require(html.Contains("Rings found 24, Gaps 0") && html.Contains("Two rings with a gap, one ring missing"), "Descriptions from the results and from Claude");
        Require(html.Contains(">Overall test results<") && Count(html, "<div class=\"stat\" data-kind=") == 3 && html.Contains("on 4 images, 42 to 48 ms"), "One statistics card per set and the step timing card, on the overall page");
        Require(html.IndexOf(">Test images<") < html.IndexOf(">Overall test results<") && html.IndexOf(">Overall test results<") < html.IndexOf(">How the job works<"), "Results, then the overall page, then the steps");
        Require(html.Contains("Green circle: a complete ring"), "Legend missing");
        // a reviewed verdict replaces the job's own OK in every count and says so
        Require(html.Contains("Result after review") && html.Contains("1 OK / 3 NG") && html.Contains("The job&#39;s own result") && html.Contains("2 OK / 2 NG"), "Cover counts after review");
        Require(html.Contains("Reviewed NG:") && html.Contains("(the job returned OK)") && html.Contains("NG on review (the job returned OK)"), "Reviewed verdict on the image and the card");
        // pages that run on are titled by what they hold, never "(continued)"; the cards pack into the columns
        Require(!html.Contains("(continued)") && html.Contains("data-pack=\"Overall test results\""), "Run-on pages titled by their content");
        // the job's steps in plain English, the appendix (settings) the last pages; no spreadsheet picture, named outputs or functions
        Require(html.Contains("<ol class=\"howto cols\"") && html.Contains("Locate and inspect") && html.IndexOf(">How the job works<") < html.IndexOf(">Maintenance and next steps<") &&
                html.IndexOf(">Maintenance and next steps<") < html.IndexOf(">Appendix: settings<"), "Plain steps, the appendix the last pages");
        Require(!html.Contains("Appendix: Cognex functions") && !html.Contains("Appendix: named outputs") && !html.Contains("class=\"sheetpic\""), "Spreadsheet detail pages must be left out");

        var incomplete = new List<JobDocument.ImageRun> { Run("<img src=x onerror=alert(1)>", null, null, "", ""), Run("known", "1", "42", "24", "0") };
        var edge = Path.Combine(dest, "edge-report.html");
        JobDocument.Write(fixture, "<script>bad</script>", edge, "<script>bad</script>", "A & B", "", incomplete, f => "<unsafe>", null, null, null);
        html = File.ReadAllText(edge);
        Require(html.Contains("Not reported"), "Unknown result displayed as a failure");
        Require(html.Contains("No screenshot recorded"), "A run without a screenshot still gets its place");
        Require(!html.Contains("<script>bad</script>") && !html.Contains("<img src=x"), "Unescaped user content");
        Require(html.Contains("&lt;script&gt;bad&lt;/script&gt;") && html.Contains("A &amp; B"), "Escaping regression");
        var empty = Path.Combine(dest, "empty-report.html");
        JobDocument.Write(fixture, "demo", empty, "Untested job", "", "", null, null, null, null, null);
        Require(File.ReadAllText(empty).Contains("No test runs recorded"), "Missing empty state");

        // a large job: 12 steps and 10 tables (the walkthrough continues on more pages), 32 training images (four per
        // page) and 12 held-back test images (two per page) of a synthetic tray-pick job, two of them reviewed
        var pick = new List<JobDocument.ImageRun>();
        var demo = Directory.Exists(Images) ? Directory.GetFiles(Images, "*.png").OrderBy(f => f).ToList() : new List<string>();
        for (int i = 0; i < 44; i++)
        {
            var r = new JobDocument.ImageRun { Name = "Tray_" + (i + 1).ToString("0000"), Set = i < 32 ? "train" : "test", Label = i % 7 == 3 ? "bad" : "good",
                                               ScreenshotPath = demo.Count > 0 ? demo[i % demo.Count] : null };
            bool part = i % 7 != 3 || i == 38;
            r.Results["Result_Pass"] = part ? "1" : "0";
            r.Results["Result_Side"] = i % 3 == 0 ? "DOWN" : "UP";
            r.Results["Result_PickX"] = (120.5 + i * 1.7).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            r.Results["Result_PickY"] = (80.25 - i * 0.9).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            r.Results["Result_Angle"] = (i * 7 % 90 - 45).ToString(System.Globalization.CultureInfo.InvariantCulture);
            r.Results["Result_Height"] = part ? (42 + i % 5 * 0.4).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "#ERR";
            r.Results["Result_TopCount"] = (3 + i % 4).ToString(System.Globalization.CultureInfo.InvariantCulture);
            r.Results["Speed_TotalMs"] = (61 + i % 9 * 3.5).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            r.Results["Speed_LimitMs"] = "85";
            pick.Add(r);
        }
        pick[33].Reviewed = "NG: wrong pick - the job chose a lower part; the taller part beside it was in shadow and not found";
        pick[35].Reviewed = "OK: right part, right side";
        pick[34].Description = "PICK UP, left plane, 5 on the top layer";
        var big = Path.Combine(dest, "big-report.html");
        JobDocument.Write(Path.Combine(dest, "many-steps.jobx"), "Demo-Tray-Pick / synthetic fixture", big, "Tray pick demo", "Synthetic many-section job: pick the top part of a tray.",
                          "", pick, f => "Standard In-Sight spreadsheet function.", null, null, "Green: the part to pick. Blue: the parts on the top layer.",
                          (JsonObject)Json.Parse("{\"title\":\"Tray pick demo\",\"assessment\":\"feasible_with_conditions\",\"prepared_for\":\"Synthetic demo (no customer data)\"}"), null);
        html = File.ReadAllText(big);
        // the 12 steps in plain English over two pages, the second titled by its steps; the 10 working tables stay out
        Require(Count(html, "<ol class=\"howto cols\"") == 2 && Regex.Matches(html, "<ol class=\"howto cols\"[^>]*>(.*?)</ol>").Cast<Match>().Sum(m => Count(m.Value, "<li>")) == 12 && html.Contains("How the job works: steps 10") &&
                !html.Contains("Parts seen by tool") && !html.Contains("(continued)"), "12 plain steps on two pages, no working tables");
        // 12 test images two per page; of the 32 training images the 10 worth a look (#ERR in a result, over the time limit)
        Require(Count(html, "<section class=\"slide shots-page pictures\">") == 6 + 5 && html.Contains("Training images to look at"), "12 test images and 10 training images to look at, two per page");
        Require(html.Contains("PICK UP, left plane, 5 on the top layer") && html.Contains("Pick side UP, Pick X ") && html.Contains("UP 8") && html.Contains("DOWN 4"), "Descriptions and text results in the statistics");
        Require(html.Contains("#ERR in a result:") && html.Contains("Over the 85 ms limit:") && html.Contains("Against the label:"), "Flagged images");
        Require(!html.Contains("data-kind=\"Inspection time\"") && html.Contains("(limit 85 ms)"), "No timing card without step times: the metrics carry the time");
        Console.WriteLine("Report renderer: embedded branding, test pictures with descriptions, reviewed verdicts, the overall results page, plain steps, the appendix last, unknown/empty states and escaping passed.");
        return 0;
    }
}
