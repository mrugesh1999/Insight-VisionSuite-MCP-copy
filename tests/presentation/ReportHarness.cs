// Exercises the production report writer against in-memory synthetic data.
// Does not create, import, sign, or modify a .jobx file or drive Vision Suite.
using System;
using System.Collections.Generic;
using System.IO;
using IsvsMcp;

namespace IsvsMcp
{
    public sealed class ToolException : Exception { public ToolException(string message) : base(message) { } }
    public sealed class JobArchive
    {
        public Dictionary<string, Sheet> Sheets = new Dictionary<string, Sheet>();
        public JsonObject Manifest = Json.Obj("AcqSettings", Json.Obj("imageWidth", 4096));
        public bool HasSignature { get { return false; } }
        public static JobArchive Load(string unused)
        {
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
    static JobDocument.ImageRun Run(string name, string pass, string time, string found, string gaps)
    {
        var r = new JobDocument.ImageRun { Name = name };
        if (pass != null) r.Results["Result_Pass"] = pass;
        if (time != null) r.Results["Speed_TotalMs"] = time;
        r.Results["Speed_FindMs"] = "18"; r.Results["Speed_InspectMs"] = "22"; r.Results["Speed_LimitMs"] = "100";
        r.Results["Result_Found"] = found; r.Results["Result_Gaps"] = gaps;
        return r;
    }
    static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    public static int Main(string[] args)
    {
        var dest = Path.GetFullPath(args.Length > 0 ? args[0] : "artifacts/presentation"); Directory.CreateDirectory(dest);
        var fixture = Path.Combine(dest, "synthetic-input.txt"); File.WriteAllText(fixture, "Synthetic report input; not a Vision Suite job.");
        var runs = new List<JobDocument.ImageRun> {
            Run("demo_01_good.png", "1", "42", "24", "0"), Run("demo_02_gap.png", "0", "45", "24", "1"),
            Run("demo_03_two_gaps.png", "0", "48", "23", "2"), Run("demo_04_dim.png", "1", "44", "24", "0") };
        var path = Path.Combine(dest, "demo-report.html");
        JobDocument.Write(fixture, "Demo-Ring-Check / synthetic fixture", path, "Ring integrity inspection",
            "Design preview with synthetic data and illustrative timings.\n\nInspect a tray of 24 rings. Reject the tray if a ring is missing or its rim has a gap.",
            "- Adjust inspection settings in Vision Suite.\n- Re-run all test images after changing lighting or camera position.\n- Keep the report package with the job.",
            runs, f => f == "FindPatterns" ? "Locate trained ring patterns in the inspection image." : "Standard In-Sight spreadsheet function.",
            "Demo-Ring-Check.design.json", null, null,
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
        var incomplete = new List<JobDocument.ImageRun> { Run("<img src=x onerror=alert(1)>", null, null, "", ""), Run("known", "1", "42", "24", "0") };
        var edge = Path.Combine(dest, "edge-report.html");
        JobDocument.Write(fixture, "<script>bad</script>", edge, "<script>bad</script>", "A & B", "", incomplete, f => "<unsafe>", null, null, null);
        html = File.ReadAllText(edge);
        Require(html.Contains("Not reported"), "Unknown result displayed as a failure");
        Require(!html.Contains("<script>bad</script>") && !html.Contains("<img src=x"), "Unescaped user content");
        Require(html.Contains("&lt;unsafe&gt;") && html.Contains("A &amp; B"), "Escaping regression");
        var empty = Path.Combine(dest, "empty-report.html");
        JobDocument.Write(fixture, "demo", empty, "Untested job", "", "", null, null, null, null, null);
        Require(File.ReadAllText(empty).Contains("No test runs recorded"), "Missing empty state");
        Console.WriteLine("Report renderer: embedded branding, tables, metrics, unknown/empty states and escaping passed.");
        return 0;
    }
}
