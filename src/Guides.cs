using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace IsvsMcp
{
    /// <summary>Server instructions, prompts and reference resources exposed over MCP.</summary>
    public static class Guides
    {
        public const string ServerInstructions =
@"Connector for Cognex In-Sight Vision Suite on this PC (In-Sight 26.2): Claude designs, builds, tests and documents In-Sight spreadsheet jobs (.jobx) with the user.

START every conversation with quick_start (action 'check'). In Claude Desktop it shows a Quick Start panel in the chat. If something is missing, offer quick_start action='ready': it starts Vision Suite, starts the 26.2 emulator for the camera model, connects the spreadsheet editor, opens the job and loads a test image. Ask for the camera model and the PROJECT FOLDER (one folder holding the customer's job and images) if unknown; browse_folders lists folders, choose_path opens a Windows picker. Spreadsheet jobs need a 3800, 3900, 6900 Controller, 8900 or L38 camera; the 2800 and Advantage are EasyBuilder-only.

BUILDING A JOB - always in this order:
1. Study: list_files / read_job on the project's jobs; view_image and analyze_image on the customer's images (blobs, bands, radial, sectors, rings, ring_inspection).
2. Solve it locally first: measure positions, sizes, brightness and expected counts with analyze_image so every region and threshold has a reason. The job itself may only use Cognex In-Sight functions: lookup_function and search_jobs give exact syntax and proven use.
3. Design with the layout template: import_to_vision_suite 'layout' (title, notes, settings, steps of tools, results, tables; guide isvs://guide/design-files). Settings become Setting_*, results Result_*, timing Speed_*; Speed_TotalMs (total inspection time) is always reported - speed matters.
4. dry_run=true, fix every error and warning; preview_sheet and show the picture to the user.
5. import_to_vision_suite with start_from='blank', image=<training image>, verify=... (nothing is saved unless the checks pass). Long builds return a task id: call wait_for_task.
6. vision_suite_run_images on all test images; report PASS/FAIL and the total inspection time per image; improve and re-import until it is right.
7. Every build and run refreshes the job package next to the job (Claude-Docs: report .html, sheet picture, design file, .zip incl. the signed job). In Claude Desktop the report appears in the chat. Tell the user where it is, offer open_path, and attach the files if your app can.

IN-SIGHT RULES (Vision Suite rejects violations with 'WebException: NotFound'): cell names use letters, digits and _ only (no dots), unique; GetJobTimeOutElapsed/GetJobTimeOutRemaining must be the whole formula and take single cells or comma lists (no ranges); a text result of If/Choose needs its own cell before it is plotted; no circular references; A0 stays AcquireImage(); result text goes inside the image at the top-left (PlotString font sizes are screen points: 24 for PASS/FAIL, 12 for details). More in isvs://guide/spreadsheet-primer.

SAFETY: only Vision Suite writes and signs .jobx files - never edit one any other way. The job open in Vision Suite is backed up (Claude-Backups) before any change; never pass backup_current=false unless the user said so. Tell the user not to touch Vision Suite while a tool drives it.";

        public static void Register(McpServer server, Toolbox tb)
        {
            server.Resources.Add(new ResourceDef
            {
                Uri = "isvs://guide/spreadsheet-primer",
                Name = "In-Sight spreadsheet primer",
                Description = "How In-Sight spreadsheet jobs are structured and the patterns used to build inspections.",
                Read = () => Embedded("spreadsheet-primer.md")
            });
            server.Resources.Add(new ResourceDef
            {
                Uri = "isvs://guide/design-files",
                Name = "Design files and the layout template",
                Description = "How to describe a job with the standard layout template (settings, steps, results, tables, {Name} references), verify it and reuse designs.",
                Read = () => Embedded("design-files.md")
            });
            server.Resources.Add(new ResourceDef
            {
                Uri = "isvs://guide/jobx-format",
                Name = ".jobx / .cxdx file format",
                Description = "On-disk layout of In-Sight Vision Suite job and snippet files as read by this connector.",
                Read = () => Embedded("jobx-format.md")
            });

            server.Prompts.Add(new PromptDef
            {
                Name = "quick_start",
                Title = "Quick start",
                Description = "Check this PC and get Vision Suite, the In-Sight 26.2 emulator and the project folder ready.",
                Render = a => "Run quick_start (action 'check') and walk me through anything that is not ready. If Vision Suite, the emulator or the spreadsheet " +
                              "editor is missing, offer to do it with quick_start action='ready'. Ask me for the camera model and the project folder if they are not set."
            });
            server.Prompts.Add(new PromptDef
            {
                Name = "design_inspection_job",
                Title = "Design and build an inspection job",
                Description = "Study a project's images and jobs, solve the inspection locally, then build, test and document a new In-Sight job in Vision Suite.",
                Arguments =
                {
                    Json.Obj("name", "project", "description", "Project folder (the customer's job and images), e.g. 'Accounts/Acme/Cap-Check'", "required", true),
                    Json.Obj("name", "goal", "description", "What the job must detect or measure, and the PASS/FAIL rule", "required", true)
                },
                Render = a =>
                    "Project folder: " + (a.Str("project") ?? "?") + "\nGoal: " + (a.Str("goal") ?? "?") + "\n\n" +
                    "Using the insight-vision-suite tools:\n" +
                    "1. quick_start with project_folder set; make sure Vision Suite and the 26.2 emulator are ready.\n" +
                    "2. Study: read_job on existing jobs, view_image on good and bad images, analyze_image to measure parts, positions, brightness and variation.\n" +
                    "3. Explain the strategy in plain language first (locate -> measure -> decide -> show -> report), with the Cognex functions you will use (lookup_function each).\n" +
                    "4. Write the design with the layout template (title, notes, settings, steps, results, tables), dry_run it, fix every issue, preview_sheet and show me.\n" +
                    "5. import_to_vision_suite from a blank job with the training image and a verify check; then vision_suite_run_images on all test images.\n" +
                    "6. Report PASS/FAIL and the total inspection time per image, improve until right, and finish with the job report (document_job) - tell me where the package is."
            });
            server.Prompts.Add(new PromptDef
            {
                Name = "review_job",
                Title = "Review a job",
                Description = "Explain an existing In-Sight job cell-by-cell and point out errors, fragile logic and improvements.",
                Arguments = { Json.Obj("name", "path", "description", "Path to the .jobx", "required", true) },
                Render = a =>
                    "Review the In-Sight job at " + (a.Str("path") ?? "?") + ".\n" +
                    "1. read_job (sections overview, acquisition, cells, errors) and validate_job.\n" +
                    "2. Explain the inspection flow block by block (acquire, locate/fixture, tools, measurements, decisions, graphics, outputs).\n" +
                    "3. List problems: cached errors and their likely cause, regions that do not do what their name says, hard-coded values that should be controls, missing fixturing, fragile thresholds (e.g. absolute brightness under vignetting).\n" +
                    "4. Use lookup_function to confirm argument meanings before making claims. Propose concrete cell changes."
            });
        }

        public static string Embedded(string name)
        {
            var asm = Assembly.GetExecutingAssembly();
            var res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(name, StringComparison.OrdinalIgnoreCase));
            if (res != null)
                using (var s = asm.GetManifestResourceStream(res))
                using (var r = new StreamReader(s, Encoding.UTF8))
                    return r.ReadToEnd();
            var disk = Path.Combine(Path.GetDirectoryName(asm.Location), "..", "docs", name);
            return File.Exists(disk) ? File.ReadAllText(disk, Encoding.UTF8) : "(missing " + name + ")";
        }
    }
}
