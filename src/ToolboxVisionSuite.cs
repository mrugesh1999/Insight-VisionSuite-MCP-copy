using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace IsvsMcp
{
    /// <summary>Tools that drive the running In-Sight Vision Suite (status, one-call import, snapshots).</summary>
    public sealed partial class Toolbox
    {
        private void RegisterVisionSuiteTools(McpServer server, JsonObject cellItem)
        {
            server.Tools.Add(new ToolDef
            {
                Name = "vision_suite_status",
                Title = "Vision Suite status",
                Description = "Reports whether In-Sight Vision Suite is running, which job is open, Online/Offline and the last run time; optionally returns a screenshot of the image, spreadsheet or whole window.",
                InputSchema = S.Object(S.Props(
                    "screenshot", S.Enum("Include a screenshot (default none).", "none", "image", "sheet", "display", "window"),
                    "max_size", S.Int("Longest side of the screenshot in pixels (default 1600).", 200, 4096))),
                Handler = VisionSuiteStatus
            });
            server.Tools.Add(new ToolDef
            {
                Name = "import_to_vision_suite",
                Title = "Build job in Vision Suite",
                ReadOnly = false,
                Description =
                    "Turns a Claude design into a real, signed .jobx in one call, with no manual steps. Describe the job with 'layout' (the standard layout " +
                    "template: title, notes, settings, steps of Cognex tools, results, per-part tables; see isvs://guide/design-files) and/or exact 'cells'. " +
                    "Through Windows UI Automation it: (1) backs up the job open in Vision Suite if the build replaces it and it holds unsaved work, (2) starts from a NEW BLANK JOB (start_from='blank': only " +
                    "A0 = AcquireImage exists; the design places every tool, including training its own PatMax pattern), opens base_job, or edits the open job " +
                    "(start_from='open'), (3) loads 'image' (the training image), (4) pastes the cells (a large block in row bands, Edge AI tools one by one after it), (5) runs the 'then' steps (e.g. a Train setting back " +
                    "to 0), (6) Save Job As save_as, the build's one save (Vision Suite signs it), (7) checks the saved job on the image ('verify') - if a check " +
                    "fails the job file is put back as it was, (8) re-reads the saved file, reports every named Result_*/Speed_* value (Speed_TotalMs = total inspection time) and keeps the design in " +
                    "Claude-Designs (the report is written once, by document_job, when the job is final). ALWAYS run dry_run=true and preview_sheet first. Needs Vision Suite connected " +
                    "and Offline (quick_start); tell the user not to touch Vision Suite meanwhile. A long build returns a task id: then call wait_for_task. " +
                    "'WebException: NotFound' from Vision Suite means it rejected a cell (name, timer function or syntax rule), never the size.",
                InputSchema = S.Object(S.Props(
                    "spec_file", S.Str("JSON file holding the whole design (all other fields); fields passed directly override it."),
                    "start_from", S.Enum("'blank' = File > New Job (recommended: the job is built from scratch); 'open' = change only the listed cells of the job open in Vision Suite (base_job = its file); omit to start from base_job.", "blank", "open"),
                    "layout", S.FreeObject("The job in the standard layout template (see isvs://guide/design-files): {title, notes[], settings[{name,label,min,max,value,unit,after_build}], " +
                                           "results[{name,label,formula,pass,unit,decimals}], steps[{title,rows[{name,label,formula|formulas[],note,timed}]}], banner{details,rotated_setting}, " +
                                           "tables[{name,title,rows,timed,columns[{head,formula|text,enable,decimals,style}]}], speed{time_limit_ms}}. Formulas refer to items as {Name}; " +
                                           "tables use {i} {r} {c:Head} {first:Head} {last:Head}; {cell:Table/Head/N} is row N (from 0) of a table column anywhere. " +
                                           "An 'enable' may be an expression (a helper cell is added). Settings become Setting_*, results Result_*, timing Speed_*."),
                    "about", S.Str("Plain-English summary of what the job does and how (goes into the job report)."),
                    "maintenance", S.Str("What to look after / how to adjust it (job report). Lines starting with '- ' become bullets."),
                    "legend", S.Str("What the colours on the image mean (job report), e.g. 'Green = PASS, red = FAIL'."),
                    "application", S.FreeObject(ApplicationSchemaHelp),
                    "base_job", S.Str("Existing signed .jobx to start from instead of a blank job (keeps its cells outside 'range')."),
                    "save_as", S.Str("Output .jobx. A bare file name goes into the project folder (blank start) or next to base_job. Never overwritten unless overwrite=true. " +
                                     "start_from 'open' without save_as saves over base_job (with overwrite=true)."),
                    "image", S.Str("Image file to load (Vision Suite Open Image) before pasting - the image a pattern is trained on. Preferred over 'frame'."),
                    "frame", S.Str("Filmstrip frame to show before pasting: its label, e.g. '0012', or its position, e.g. '#12' (less reliable than 'image')."),
                    "verify", S.FreeObject("Checks of the saved job on the loaded image (if one fails, the job file is put back as it was and the failed build is kept as " +
                                           "Claude-Runs/<Job>__check.jobx; with save=false the job is saved only as that copy, to be checked): {max_errors:0 (cells allowed to show #ERR; " +
                                           "communications cells with no PLC/FTP/TCP partner on the PC, e.g. WriteResultsBuffer, WriteDiscrete, TCPClient, WriteImage to FTP, " +
                                           "and cells fed by them are reported separately and not counted; files on local storage (Storage 0) and 'input argument' errors count), " +
                                           "trained_cell:'D22' (must be 1), expect:{'Result_PartsFound':[10,200], 'Model_Trained':1}}. Ring-shaped parts can also be compared with " +
                                           "locally detected rings: {x_cells:'D29:D208', y_cells:'E29:E208', ring_radius:87, region:[l,t,r,b], band:280, max_offset:20, min_precision:0.9, min_recall:0.8}."),
                    "range", S.Str("Paste block, e.g. 'B0:X385'. Every cell in it is replaced: listed cells are written, the rest cleared. Default: bounding box of 'cells'; " +
                                   "start_from 'open': the listed cells in blocks, one paste each, the job's unchanged cells between them kept as they are. Must not include A0."),
                    "cells", S.Array(cellItem, "Cells to write."),
                    "then", S.Array(S.Object(S.Props(
                        "note", S.Str("What this step does, e.g. 'stop training'."),
                        "cells", S.Array(cellItem, "Cells to paste in this step."),
                        "press", S.Str("A button setting with build_trigger (e.g. 'TrainHinge') to press with this step's frame or image shown, so each pattern trains on its own image; the first paste leaves it unpressed. " +
                                       "Works in layout designs and in edits of a job a layout built (start_from='open' / base_job: its switch Setting_<Name>OnBuild is found by name), e.g. to retrain a pattern."),
                        "frame", S.Str("Filmstrip frame to show after this step's cells (the job runs on it): a label, e.g. '0041', or a position, e.g. '#41'."),
                        "image", S.Str("Or an image file to open after this step's cells."),
                        "wait_ms", S.Int("Wait after the step (default 1500).", 0, 60000))), "Steps after the main paste, in order (e.g. a training trigger set back to 0, or press: 'TrainHinge' with frame: '0041')."),
                    "sheet", S.Str("Sheet name (default 'Inspection')."),
                    "overwrite", S.Bool("Allow replacing an existing save_as file (default false)."),
                    "job_status", S.FreeObject("The job's Pass/Fail cell (Sensor > Job Status Settings), set before the save: {cell:'T5' or a cell's name or '{Pass}', fail_on:['err','lt0','eq0','gt0']}. " +
                                               "Default: a blank build sets the design's pass result (a cell named Result_Pass or Job.Pass) with err, lt0, eq0; a job that has one keeps it. {leave:true} = leave it as it is. " +
                                               "With save_as and no cells it is set on the open job (cell: an address) before it is saved."),
                    "custom_view", S.FreeObject("The operator view on the HMI (Sensor > Custom View Settings), set before the save: {range:'B20:I27', name:'Operator view', show_image:true, show_graphics:true, show_by_default:true}. " +
                                                "A layout's custom_view block (a table of values with Lowest / Highest boxes and OK / OUT lights) sets it by itself. " +
                                                "With save_as and no cells it is set on the open job before it is saved; the cells must be on the screen."),
                    "on_camera", S.Bool("Build on the camera Vision Suite is connected to (replaces the job open on it; default false: builds go to the emulator). Only when the user asked to load the job onto that camera."),
                    "save", S.Bool("start_from 'open' only. false = change the open job in Vision Suite without saving it: quick edits while training (a Collect Samples switch, a threshold); " +
                                   "save once at the end (an edit with save_as and no cells only saves, and needs no base_job: e.g. a build whose save timed out). " +
                                   "Every save runs the job again and moves the filmstrip to its first frame. Default true."),
                    "backup_current", S.Bool("Before a blank or base_job build replaces the job open in Vision Suite, keep it in <save_as folder>/Claude-Backups when it holds unsaved work (default true; an edit of the open job replaces nothing and needs none). Only set false if the user said the open job can be discarded."),
                    "allow_errors", S.Bool("Continue even if static validation finds errors (default false)."),
                    "dry_run", S.Bool("Validate and show the plan without touching Vision Suite (default false)."))),
                Handler = ImportToVisionSuite
            });
            server.Tools.Add(new ToolDef
            {
                Name = "preview_sheet",
                Title = "Preview spreadsheet layout",
                Description = "Renders a design as the In-Sight spreadsheet will show it (fills, fonts, number formats, text running into empty " +
                              "neighbours, EditInt boxes) WITHOUT touching Vision Suite - show it to the user and fix the layout before import_to_vision_suite. " +
                              "Takes the same design as import_to_vision_suite (layout and/or cells, inline or spec_file). Formulas show the function they call.",
                InputSchema = S.Object(S.Props(
                    "spec_file", S.Str("JSON file holding the import design."),
                    "start_from", S.Enum("'blank' or omit to use base_job.", "blank"),
                    "base_job", S.Str("Existing .jobx the design is pasted onto."),
                    "layout", S.FreeObject("Layout template (as for import_to_vision_suite)."),
                    "image", S.Str("Training image (its size places the result text)."),
                    "cells", S.Array(cellItem, "Cells (as for import_to_vision_suite)."),
                    "rows", S.Str("Rows to show, e.g. '0-40' (default 0-45)."),
                    "cols", S.Str("Columns to show, e.g. 'A-X' (default A-X)."),
                    "max_width", S.Int("Width of the returned image in pixels (default 1800).", 400, 4000))),
                Handler = PreviewSheet
            });
            server.Tools.Add(new ToolDef
            {
                Name = "vision_suite_run_images",
                Title = "Run job on test images",
                ReadOnly = false,
                Description = "Runs the job that is open in Vision Suite on test images and reports, per image, every named result cell " +
                              "(Claude-built jobs name them Result_* and Speed_*; Speed_TotalMs is the total inspection time in ms), the #ERR count and screenshots. " +
                              "images='train' while developing (fast), images='test' once at the end to measure the job on images it was never tuned on " +
                              "(the image sets come from image_sets). playback=true loads the images' own folder into Vision Suite's Record/Playback filmstrip (its " +
                              "Select directory button, the engineer's own way to play images back) and steps First/Next through the frames of these images; the " +
                              "filmstrip stays loaded for the user to press Play. " +
                              "Fastest with a job that logs a CSV line per image on the camera's storage (layout outputs.data with storage 'local'): on the emulator " +
                              "each image's line is read as it runs, nothing is saved and the job stays open as it is. Otherwise each image's results are read from " +
                              "the job's named result cells in the spreadsheet as it runs (read='grid', the default): again nothing is saved and no dialog opens. " +
                              "Results and one screenshot per image are recorded for the report, which document_job writes once when the job is final. Only read='copy' " +
                              "saves a copy per image (unsaved changes are first saved over the job file, with a backup, or the run stops so the user saves them). Always " +
                              "report PASS/FAIL counts per set and the inspection time. Takes about 3-15 s per image; a long run returns a task id (call wait_for_task). " +
                              "Tune on the bench (bench_design) and come here to verify: after a run of a design the bench predicted, the result says how many images decided as predicted.",
                InputSchema = S.Object(S.Props(
                    "images", S.StrArray("'train', 'test' or 'all' (the job's image sets), or image files / a folder."),
                    "playback", S.Bool("Show the images from the Record/Playback filmstrip, stepped with its First/Next buttons (default true; a filmstrip that already holds them is used as it is). false = File > Open Image per image."),
                    "read", S.Enum("Where each image's results come from when the job keeps no CSV log: 'grid' (default) reads the job's named result cells from the spreadsheet as it runs - nothing is saved, no dialog opens, the job stays open and the user can keep working on the PC; 'copy' saves a copy of the job per image (slower, opens Save As each time) and records every cell for the bench.", "grid", "copy"),
                    "record", S.Bool("Record every cell's value on each image for bench_design (a saved copy per image, about 13 s each, also for a job that keeps a CSV log). Once per tool configuration: afterwards bench_design replays Cognex's own tool results and works out only what changed, on this PC."),
                    "frames", S.StrArray("Filmstrip frames to run instead: labels, e.g. ['0012','0013'], or positions, e.g. ['#12'] (the 12th frame; labels repeat when two files share a number). Default: every frame in the filmstrip. Frames that hold every training image (by file name) count as images='train' for the plan."),
                    "job_file", S.Str("The .jobx that is open in Vision Suite (default: found by the open job's name in the workspace)."),
                    "screenshots", S.Enum("Screenshots returned in the chat (all are kept in the report): all, fails (default for more than 8 images: the first image plus every FAIL/#ERR), none.", "all", "fails", "none"),
                    "max_size", S.Int("Longest side of each screenshot (default 1200).", 200, 4096))),
                Handler = VisionSuiteRunImages
            });
            server.Tools.Add(new ToolDef
            {
                Name = "vision_suite_snapshot",
                Title = "Run on image & capture",
                Description = "Shows what Vision Suite shows, big, in the live dashboard: optionally loads an image file (or a filmstrip frame) so the job runs on it, " +
                              "then returns a screenshot of the In-Sight image with its graphics (or the sheet / whole display). Add a 'note' saying what to look at.",
                InputSchema = S.Object(S.Props(
                    "image", S.Str("Image file to load first (Open Image), e.g. 'images/part_07.bmp' in the project folder."),
                    "title", S.Str("Short title shown above the screenshot in the dashboard."),
                    "note", S.Str("What the user should look at - shown with the screenshot in the dashboard."),
                    "frame", S.Str("Filmstrip frame: its label, e.g. '0013', or its position, e.g. '#13' (labels repeat when two files share a number). Omit both to capture the current image."),
                    "part", S.Enum("What to capture (default image).", "image", "sheet", "display", "window"),
                    "max_size", S.Int("Longest side in pixels (default 1600).", 200, 4096)))
                ,
                Handler = VisionSuiteSnapshot
            });
            server.Tools.Add(new ToolDef
            {
                Name = "document_job",
                Title = "Job report & package",
                ReadOnly = false,
                Description = "Writes (or refreshes) the job package next to a job: the job and application report in the Cognex feasibility-deck style as " +
                              "HTML and PDF (cover, assessment and findings, system overview and requirements, camera / optics / lighting with field of view and " +
                              "resolution from the reference data; results as pictures - the figures, then the held-back test images large with the job's own graphics " +
                              "and a line on what each found, the training images worth a look - then ONE overall test results page (OK/NG per set after review, the " +
                              "time, application.results cards, a statistics card per set, where the time goes), never a table per image; how the job works as " +
                              "the steps in plain English (application.how_it_works, else the sheet's 'How it works:' note); maintenance and next steps; the " +
                              "settings appendix always last. Every page is laid out to fill it and a page that runs on is titled by what it holds. No " +
                              "spreadsheet pictures: the .jobx is the sheet), the design file and a .zip of everything " +
                              "incl. the signed .jobx. Builds and runs only record results (runs.json, one screenshot per image); the report is written here, ONCE, " +
                              "when the job is final and every image has been run - not after each build or run. Give it the application content (application: " +
                              "customer requirements, findings, proposed system, assessment) and the wording. Look at the run screenshots first: where the job's " +
                              "OK or NG is wrong (a robot pick on the wrong part, a missed defect, a false reject), give reviewed={'<image>': 'NG: why'} - the " +
                              "report counts the reviewed verdict and the plan scores the test set with it. clean_up=true at completion moves what the builds and " +
                              "runs left (run and check copies, backups, stale screenshots, old designs, playback folders) to the Recycle Bin. open=true opens the PDF.",
                InputSchema = S.Object(S.Props(
                    "job", S.Str("The .jobx (absolute or workspace-relative)."),
                    "title", S.Str("Report title (default: the layout title or job name)."),
                    "about", S.Str("Overview in plain English (default: the design's 'about')."),
                    "maintenance", S.Str("How to look after the job; '- ' lines become bullets (default: the design's 'maintenance')."),
                    "legend", S.Str("What the colours on the image mean (shown on the first results page)."),
                    "reviewed", S.StrMap("A person's verdict per recorded image, after looking at its result: {'Image_0016': 'NG: wrong pick - the taller part was not found'}. " +
                                         "Start with OK or NG, in the sense of the job's own OK/NG (a good part or a right pick; a bad part, a wrong pick or none), then why. " +
                                         "It replaces the job's OK/NG in the report's counts (cover, the image's page, statistics) and shows the job's own result beside it; " +
                                         "the plan counts a held-back test image whose verdict differs from the job's as decided wrong. Kept in runs.json while the image " +
                                         "runs on the same design; '' removes one."),
                    "descriptions", S.StrMap("One line per image on what the job found, shown under its picture: {'Image_0016': 'PICK UP, left plane, 5 on the top layer'}. " +
                                             "Default: the job's details line when it is a recorded Result_*Details cell, else its key results with labels and units. '' removes one."),
                    "application", S.FreeObject(ApplicationSchemaHelp),
                    "clean_up", S.Bool("At completion (the job and this report are final): move the run and check copies, backups, screenshots no run refers to, " +
                                       "designs of jobs that are gone, a duplicate spec file and the playback folders to the Recycle Bin, and list them (default false)."),
                    "open", S.Bool("Open the report (PDF if it was made) on the user's PC (default false).")), "job"),
                Handler = DocumentJob
            });
        }

        /// <summary>What the report's application pages read (the design's "application" block).</summary>
        public const string ApplicationSchemaHelp =
            "The application this job solves, for the feasibility / demo report (all optional): {title: 'Cap orientation', subtitle: 'Capping line', " +
            "prepared_for: 'customer and contact', prepared_by: 'name, role', goal: 'what to automate and why', summary: 'assessment paragraph', " +
            "assessment: 'feasible' | 'feasible_with_conditions' | 'not_feasible' | 'in_progress', findings: [{title, text}] (3 is ideal), " +
            "requirements: {'Product and part': [['Part', 'PP caps, clear and grey'], ...], 'Operation and integration': [['Line speed', '600 ppm'], ['Processing budget', '50 ms'], ['Trigger', 'PLC, 24 V PNP'], ...]}, " +
            "proposed_system: {camera: 'IS3905M', lens: '25 mm C-mount', light: 'red bar light, low angle', filter: '635 nm bandpass', working_distance_mm: 250, " +
            "fov_mm: [72, 60], mounting, io, communication, summary}, lighting_notes, mounting_notes, limits, next_steps: ['...']}, " +
            "figures: [{image: 'C:/.../Frame_0001.bmp', title: 'Gray part: what the job measures', caption: '...', crop: {x,y,w,h}, stretch: false, " +
            "overlays: [{type: 'annulus', x, y, r, r2, color: 'cyan', label: 'glue ring'}, {type: 'circle'|'rect'|'line'|'point', ...}]}] - " +
            "'How the job measures' pages: an image with the job's regions drawn on it (as in view_image), one figure per part type or variation " +
            "(e.g. a gray and a black part), two per page. key_results: ['Result_PickZ', 'Result_Angle'] - the results the statistics card " +
            "summarises (default: the job's Result_* cells in sheet order, 6 at most); images_per_page: 1, 2 (default) or 4 on the results pages. " +
            "Give a figure section: 'Test results' to show the test images with the job's own measured marks drawn on them, a caption saying " +
            "what the job found and picked. results: [{eyebrow, title, text}] (3 at most) - the first cards of the Overall test results page: " +
            "what the test set was, how the job did against the labels, anything honest to say (re-runs, limits). " +
            "how_it_works: ['PatMax finds every part.', {title: 'NO GLUE', text: 'Under 8 % glue in the band.'}] - the How the job works page: " +
            "the job's steps in plain English for the customer, short, in the order the job runs them, no cell names or helper tables " +
            "(default: the sheet's 'How it works:' note, one sentence a step). " +
            "Use optics_calculator and camera_reference for the proposed system; never invent customer facts - ask the user.";

        private ToolResult DocumentJob(JsonObject args)
        {
            var job = Cfg.Resolve(args.Str("job"));
            if (!job.EndsWith(".jobx", StringComparison.OrdinalIgnoreCase)) throw new ToolException("job must be a .jobx file.");
            // a person's verdicts and descriptions go with the recorded runs (runs.json), checked before anything is written
            var reviews = args.Has("reviewed") || args.Has("descriptions") ? JobPackage.Annotate(job, args.Obj("reviewed"), args.Obj("descriptions")) : null;
            if (args.Has("about") || args.Has("maintenance") || args.Has("legend") || args.Has("title") || args.Has("application"))
            {
                // keep the wording with the design so later refreshes reuse it; application fields merge into what is there
                var dp = JobPackage.DesignPath(job);
                var design = File.Exists(dp) ? Json.Parse(File.ReadAllText(dp, Encoding.UTF8)) as JsonObject ?? new JsonObject() : new JsonObject();
                foreach (var k in new[] { "title", "about", "maintenance", "legend" }) if (args.Has(k)) design[k] = args[k];
                var app = args.Obj("application");
                if (app != null)
                {
                    var merged = design.Obj("application") ?? new JsonObject();
                    foreach (var kv in app) merged[kv.Key] = kv.Value;
                    design["application"] = merged;
                }
                // the design file keeps the hash of the last build, so later runs still name the design they ran on
                JobPackage.SaveDesign(job, design, JobPackage.BuiltDesign(job));
            }
            // clean up first, so the final package (its .zip) holds only the screenshots of the recorded runs
            var removed = args.Bool("clean_up") ? JobPackage.CleanUp(job, p => Cfg.Display(p)) : null;
            var pkg = JobPackage.Build(this, job, null, null, null);
            Session.LastPackage = job;
            Session.Touch();
            var r = new ToolResult().Text("Job package for " + Cfg.Display(job) + " is ready.");
            if (reviews != null && reviews.Count > 0) r.Text("Recorded with the runs (runs.json):\n- " + string.Join("\n- ", reviews.ToArray()));
            JobPackage.Describe(this, pkg, r, true);
            // for the application plan: the report has the application pages when the design holds an application block,
            // and the reviewed held-back test images count in the test result
            JsonObject saved = null;
            try { if (File.Exists(JobPackage.DesignPath(job))) saved = Json.Parse(File.ReadAllText(JobPackage.DesignPath(job), Encoding.UTF8)) as JsonObject; }
            catch (Exception) { }
            var application = saved == null ? null : saved.Obj("application");
            r.Evidence = Json.Obj("application", application != null && application.Count > 0);
            var testReviews = JobPackage.TestReviews(job);
            if (testReviews.Count > 0) r.Evidence["reviews"] = testReviews;
            if (removed != null)
            {
                r.Text(removed.Count == 0 ? "Clean-up: nothing to remove; the folder holds only the job, its design, the image sets and this report."
                       : "Clean-up: moved " + removed.Count + " item(s) the builds and runs left to the Recycle Bin (restore from there if one is still needed):\n- " +
                         string.Join("\n- ", removed.ToArray()));
                Session.Note("clean", "Cleaned up " + removed.Count + " leftover item(s)");
            }
            if (args.Bool("open")) { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Json.AsString(pkg["pdf"] ?? pkg["report"])) { UseShellExecute = true }); r.Text("Opened the report on the user's PC."); }
            return r;
        }

        /// <summary>
        /// Expands a design's "layout" (the standard layout template) into cells, merges the hand-placed "cells"
        /// (they win at the same address) and resolves {Name} references. Designs without a layout pass through.
        /// </summary>
        private JsonObject ExpandDesign(JsonObject args, List<string> notes)
        {
            var layout = args.Obj("layout");
            if (layout == null) return args;
            int w = 0, h = 0;
            if (args.Has("image")) { try { var set = Setup.Images(ResolveInProject(args.Str("image"))); w = set.Width; h = set.Height; } catch (ToolException) { } }
            return JobLayout.ExpandDesign(args, w, h, notes);
        }

        /// <summary>
        /// then.press in a design without a layout, e.g. an edit of a job a layout built that retrains its pattern: the
        /// button's build switch (Setting_&lt;Name&gt;OnBuild) is found by name in base_job and pressed the layout's way -
        /// 0 in the first paste, 1 with the step's image shown, then back to 0. Such a press used to be dropped without a
        /// word ("press Train part ... (0 cell(s))"): the image was shown with the switch at 0 and the retrained pattern
        /// stayed untrained (#ERR, the trained cell 0). A job whose button has no build switch is refused with what to do.
        /// </summary>
        private JsonObject PressByName(JsonObject args)
        {
            var steps = (args.Arr("then") ?? new List<object>()).OfType<JsonObject>().ToList();
            if (args.Has("layout") || !steps.Any(st => st.Has("press"))) return args;
            if (!args.Has("base_job"))
                throw new ToolException("then.press needs the layout that made the button, or base_job: the job whose button setting has a build switch (Setting_<Name>OnBuild).");
            var baseJob = Cfg.Resolve(args.Str("base_job"));
            var archive = JobArchive.Load(baseJob);
            Sheet sh;
            if (!archive.Sheets.TryGetValue(args.Str("sheet") ?? "Inspection", out sh)) sh = archive.Sheets.Values.First();
            var cells = (args.Arr("cells") ?? new List<object>()).OfType<JsonObject>().ToList();
            var then = new List<object>();
            foreach (var st in steps)
            {
                var press = st.Str("press");
                if (press == null) { then.Add(st); continue; }
                if (press.StartsWith("Setting_", StringComparison.OrdinalIgnoreCase)) press = press.Substring(8);
                var sw = sh.Cells.FirstOrDefault(c => string.Equals(c.Name, "Setting_" + press + "OnBuild", StringComparison.OrdinalIgnoreCase));
                if (sw == null)
                    throw new ToolException("then.press '" + press + "': " + Path.GetFileName(baseJob) + " has no build switch Setting_" + press + "OnBuild (a layout button setting " +
                                            "with \"build_trigger\": true makes one), so nothing can press that button in a build. Ask the user to press it in Vision Suite " +
                                            "with the training image shown, then save the open job (start_from='open' with save_as and no cells).");
                if (!st.Has("frame") && !st.Has("image"))
                    throw new ToolException("then.press '" + press + "' needs the image to train on: \"frame\" (a Record/Playback frame) or \"image\" (an image file).");
                Func<long, JsonObject> at = val => Json.Obj("cell", sw.Address, "formula", sw.Expression, "name", sw.Name, "style", sw.Style,
                                                            "state", Json.Obj("max", JsonNumber.From(1L), "min", JsonNumber.From(0L), "value", JsonNumber.From(val)));
                // the first paste leaves the switch at 0 (one listed at 1 would train on whatever image is shown then)
                var listed = cells.FirstOrDefault(c => string.Equals(CellAddr.Normalize(c.Str("cell")), sw.Address, StringComparison.OrdinalIgnoreCase));
                if (listed != null) listed["state"] = at(0).Obj("state");
                var st2 = new JsonObject();
                foreach (var kv in st) if (kv.Key != "press") st2[kv.Key] = kv.Value;
                var stc = (st.Arr("cells") ?? new List<object>()).Where(c => !(c is JsonObject) || !string.Equals(CellAddr.Normalize(((JsonObject)c).Str("cell")), sw.Address, StringComparison.OrdinalIgnoreCase)).ToList();
                stc.Add(at(1));
                st2["cells"] = stc;
                if (!st2.Has("note")) st2["note"] = "press " + press + " on " + (st.Str("frame") != null ? "frame " + st.Str("frame") : Path.GetFileName(st.Str("image")));
                then.Add(st2);
                then.Add(Json.Obj("note", "release " + press, "cells", new List<object> { at(0) }, "wait_ms", 300));
            }
            var copy = new JsonObject();
            foreach (var kv in args) copy[kv.Key] = kv.Value;
            copy["then"] = then;
            return copy;
        }

        /// <summary>A path given by the user: absolute, relative to the project folder chosen in quick_start, or
        /// relative to a workspace folder.</summary>
        public string ResolveInProject(string p, bool mustExist = true)
        {
            if (string.IsNullOrWhiteSpace(p)) throw new ToolException("A path is required.");
            p = Environment.ExpandEnvironmentVariables(p.Trim().Trim('"'));
            if (!Path.IsPathRooted(p) && !string.IsNullOrEmpty(Cfg.DefaultProject) && Directory.Exists(Cfg.DefaultProject))
            {
                var inProject = Path.GetFullPath(Path.Combine(Cfg.DefaultProject, p.Replace('/', '\\')));
                if ((File.Exists(inProject) || Directory.Exists(inProject)) && Cfg.IsInsideRoots(inProject)) return inProject;
            }
            return Cfg.Resolve(p, mustExist);
        }

        /// <summary>Loads a design from spec_file (if given); fields passed directly override the file.</summary>
        private JsonObject WithSpecFile(JsonObject args)
        {
            var f = args.Str("spec_file");
            if (string.IsNullOrEmpty(f)) return args;
            // a design in Claude's scratchpad is read where it is (reading is harmless; writes stay in the workspace folders)
            var spec = Json.Parse(File.ReadAllText(Config.ScratchDesign(f) ?? ResolveInProject(f), Encoding.UTF8)) as JsonObject;
            if (spec == null) throw new ToolException("spec_file is not a JSON object.");
            foreach (var kv in args) if (kv.Key != "spec_file") spec[kv.Key] = kv.Value;
            return spec;
        }

        private ToolResult PreviewSheet(JsonObject args)
        {
            args = WithSpecFile(args);
            var layoutNotes = new List<string>();
            string designHash;
            List<Issue> issues;
            // as the build does: a blank job, or base_job with the paste block cleared, then the cells and the 'then' cells
            var sheet = DesignSheet(args, layoutNotes, out designHash, out issues);
            var lastRow = sheet.Cells.Select(c => c.Row).DefaultIfEmpty(0).Max();
            var rows = (args.Str("rows") ?? ("0-" + Math.Min(lastRow, 45))).Split('-');
            var cols = (args.Str("cols") ?? "A-X").Split('-');
            int r0 = int.Parse(rows[0]), r1 = int.Parse(rows[rows.Length - 1]);
            int c0 = char.ToUpperInvariant(cols[0][0]) - 'A', c1 = char.ToUpperInvariant(cols[cols.Length - 1][0]) - 'A';
            var png = SheetPreview.Render(sheet, r0, r1, c0, c1, Json.AsInt(args["max_width"] ?? 1800, 1800));
            var r = new ToolResult().Text("Layout preview, rows " + r0 + "-" + r1 + ", columns " + (char)('A' + c0) + "-" + (char)('A' + c1) +
                                          " (" + sheet.Cells.Count() + " cells in the design, last row " + lastRow + "; formulas show the function they call - values appear once the job runs)." +
                                          (layoutNotes.Count > 0 ? "\n" + string.Join("\n", layoutNotes.ToArray()) : "") +
                                          "\nDesign hash " + designHash + " (a dry run and a build of this design give the same hash); validation: " +
                                          issues.Count(i => i.Severity == "error") + " error(s), " + issues.Count(i => i.Severity == "warning") + " warning(s)" +
                                          string.Concat(issues.Where(i => i.Severity == "error").Take(5).Select(i => "\n  " + i).ToArray()))
                                    .Image(png, "image/png");
            r.Evidence = Json.Obj("design", designHash);
            return r;
        }

        private ToolResult VisionSuiteRunImages(JsonObject args)
        {
            var main = VisionSuiteUi.MainWindow();
            VisionSuiteUi.ShowEditorTab(main);
            var status = VisionSuiteUi.Status();
            var notOffline = VisionSuiteUi.NotOfflineReason(status);
            if (notOffline != null) throw new ToolException(notOffline);
            var title = VisionSuiteImport.CurrentJobTitle(main) ?? "";
            var jobName = title.Split('@')[0];
            string jobFile = args.Has("job_file") ? ResolveInProject(args.Str("job_file")) : FindJobFile(jobName);
            if (jobFile == null) throw new ToolException("Could not find '" + jobName + ".jobx' in the workspace folders; pass job_file (the file that is open in Vision Suite).");
            // Images by file (Vision Suite's Open Image, or the filmstrip loaded from a folder) are reliable; frames already
            // in the filmstrip are the fallback. 'train' / 'test' / 'all' name the job folder's image sets (images.json).
            var images = new List<string>();
            var sets = JobFolders.Load(Cfg.JobFolder != null && Setup.IsInside(jobFile, Cfg.JobFolder) ? Cfg.JobFolder : Path.GetDirectoryName(jobFile));
            string setName = null;
            foreach (var x in args.Arr("images") ?? new List<object>())
            {
                var s = Json.AsString(x);
                var named = sets == null ? null : sets.Get(s);
                if (named != null)
                {
                    images.AddRange(named);
                    var which = s.ToLowerInvariant();
                    which = which == "training" ? "train" : which == "testing" || which == "validation" ? "test" : which;
                    setName = setName == null ? which : "mixed";
                    continue;
                }
                if (sets == null && (s == "train" || s == "test" || s == "all")) throw new ToolException("There are no image sets for this job yet: create them with image_sets (training set + held-back test set).");
                var pth = ResolveInProject(s);
                if (Directory.Exists(pth)) images.AddRange(Directory.GetFiles(pth).Where(ImageTools.IsImage).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
                else images.Add(pth);
            }
            images = images.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            // the filmstrip is the default way to show images (the engineer's way): Open Image per image only when asked
            bool playback = (args.Has("playback") ? args.Bool("playback") : true) && images.Count > 0;
            // the filmstrip the user loaded may already hold these images (frame "0096" = Image_0096_...bmp): then the run
            // steps through it with the Record/Playback buttons, as a person would, instead of opening every file
            // a filmstrip that already holds the images is used as it is (loading it again opens the folder dialog for nothing);
            // its frames are taken by position, as labels repeat (two files numbered 0008). The images' own folder - the
            // one the user loads with Select directory - may hold more images than the run plays (the training set of a
            // project folder): its frames are matched to all of its files
            List<string> folderFiles;
            var realFolder = JobFolders.RealFolder(images, out folderFiles);
            List<string> filmFiles = null, filmFrames = null;
            if (images.Count > 0)
            {
                try
                {
                    var labels = VisionSuiteImport.FrameNames(main);
                    var positions = (realFolder != null ? VisionSuiteImport.PositionsInFolder(labels, folderFiles, images) : null) ?? VisionSuiteImport.PositionsOfFiles(labels, images);
                    if (positions != null) InFilmOrder(images, positions, out filmFiles, out filmFrames);
                }
                catch (Exception ex) { Log.Write("Could not match the filmstrip to the images: " + ex.Message); }
            }
            // every frame of the filmstrip by its position (#1, #2, ...): two recordings with the same frame number both run
            var frames = images.Count > 0 ? images : args.Arr("frames") != null ? args.Arr("frames").Select(Json.AsString).ToList()
                         : VisionSuiteImport.FrameNames(main).Select((l, i) => "#" + (i + 1)).ToList();
            if (frames.Count == 0) throw new ToolException("No images: pass images ('train', 'test', a folder or files) or load images into the Record/Playback filmstrip.");
            // only a run without the job's own log needs copies (made in Claude-Runs on the way)
            var runDir = Path.Combine(Path.GetDirectoryName(jobFile), "Claude-Runs");
            string shotMode = args["screenshots"] is bool ? ((bool)args["screenshots"] ? "all" : "none") : (args.Str("screenshots") ?? (frames.Count <= 8 ? "all" : "fails"));
            int maxSize = Json.AsInt(args["max_size"] ?? 1200, 1200);
            // a file found by the job's name only may be another job of the same name: it is never saved over, unless it
            // is the job Claude works on
            bool chosenFile = args.Has("job_file") || string.Equals(jobFile, Cfg.DefaultJob, StringComparison.OrdinalIgnoreCase) ||
                              Setup.IsInside(jobFile, Cfg.JobFolder);
            // a job that logs a CSV line per image on the emulator's storage is run the engineer's way: show each image,
            // read its line; nothing is saved and the job is never re-opened
            // read='grid' given by name reads the grid, log or not
            bool gridAsked = string.Equals(args.Str("read"), "grid", StringComparison.OrdinalIgnoreCase);
            var log = !gridAsked && string.Equals(jobName.Trim(), Path.GetFileNameWithoutExtension(jobFile), StringComparison.OrdinalIgnoreCase) ? FindJobLog(jobFile, title) : null;
            // a camera verifies: its results are read from the grid as it runs; a recording (a saved copy per image) is made
            // on the emulator, where Save As writes to this PC
            if ((args.Bool("record") || string.Equals(args.Str("read"), "copy", StringComparison.OrdinalIgnoreCase)) && !OnEmulator(title))
                throw new ToolException("Vision Suite runs this job on " + DeviceOf(title) + ", a camera. Record on the emulator (record=true saves a copy of the job per image): " +
                                        "connect it (workspace_setup action='connect'), run the training images with record=true there, then verify on the camera without record.");
            return Tasks.Run("vision_suite_run_images", say =>
            {
                var list = frames;
                bool byFile = images.Count > 0;
                List<string> playedFiles = playback ? images : null;
                if (filmFrames != null) { list = filmFrames; byFile = false; playedFiles = filmFiles; say("Using the " + filmFrames.Count + " matching frames of the Record/Playback filmstrip"); }
                else if (playback)
                {
                    // the engineer's way: the images' own folder into the filmstrip (Select directory), then First/Next
                    // through the frames of these images. A folder of the images alone (hard links in %TEMP%) only when
                    // they lie in several folders, or Vision Suite took too few of the folder's frames to hold them all
                    List<string> labels = null, positions = null;
                    if (realFolder != null)
                    {
                        labels = VisionSuiteImport.LoadFilmstripFolder(main, realFolder, say);
                        positions = VisionSuiteImport.PositionsInFolder(labels, folderFiles, images);
                        if (positions == null)
                            say("The filmstrip took " + labels.Count + " of the " + folderFiles.Count + " images in " + Path.GetFileName(realFolder) +
                                ", not all " + images.Count + " to run: loading a folder of those images only");
                        else if (folderFiles.Count > images.Count)
                            say("Stepping " + images.Count + " of the folder's " + folderFiles.Count + " frames (" + (setName ?? "these images") + "); the job runs on the frames in between as the filmstrip passes them");
                    }
                    if (positions == null)
                    {
                        var folder = JobFolders.PlaybackFolder(Path.GetFileNameWithoutExtension(jobFile) + "-" + (setName ?? "images"), images);
                        labels = VisionSuiteImport.LoadFilmstripFolder(main, folder, say);
                        // each image's own frame, found by its file name: the filmstrip's order need not be the images' order
                        positions = VisionSuiteImport.PositionsOfFiles(labels, images);
                    }
                    if (positions != null)
                    {
                        // in filmstrip order, so the run moves through it one way
                        InFilmOrder(images, positions, out playedFiles, out list);
                        byFile = false;
                    }
                    else say("The filmstrip shows " + labels.Count + " frame(s) that do not match the " + images.Count + " image file(s) by name; opening the images one by one instead");
                }
                // frames named by the user: each frame's image file where its label is one image of the job's sets, so a run
                // of the whole training set by frames counts as the training run
                FrameMatch matched = null;
                if (images.Count == 0 && sets != null)
                {
                    try { matched = MatchFrames(list, VisionSuiteImport.FrameNames(main), sets); playedFiles = matched.Files; }
                    catch (Exception ex) { Log.Write("Could not match the frames to the image sets: " + ex.Message); }
                }
                bool emulator = OnEmulator(title);
                // the images are recorded for the report once the run is through, and never when the emulator lost its licence
                var records = new RunRecords();
                ToolResult done;
                try
                {
                    // a recording for the bench needs every cell of every image: a saved copy each, even for a job with a log
                    bool record = args.Bool("record") || string.Equals(args.Str("read"), "copy", StringComparison.OrdinalIgnoreCase);
                    if (log != null && !record) done = RunImagesLogged(main, jobFile, log, list, byFile, shotMode, maxSize, say, sets, setName, !byFile ? playedFiles : null, emulator, records);
                    // no log: read each image's results from the spreadsheet as the job runs (nothing saved, no dialogs, no focus
                    // needed); a saved copy per image only when asked
                    else if (!record)
                        done = RunImagesGrid(main, jobFile, list, byFile, shotMode, maxSize, say, sets, setName, !byFile ? playedFiles : null, emulator, records);
                    else
                    {
                        // the run re-opens the job file at the end: unsaved work in Vision Suite is saved (or the run stops) first
                        Directory.CreateDirectory(runDir);
                        var saved = SaveUnsavedWork(main, jobFile, runDir, title, chosenFile, say);
                        done = RunImages(main, jobFile, list, byFile, runDir, shotMode, maxSize, say, sets, setName, !byFile ? playedFiles : null, saved, emulator, records);
                    }
                }
                catch (ToolException ex)
                {
                    if (ex.Message.IndexOf("spreadsheet editor is not open", StringComparison.OrdinalIgnoreCase) < 0) throw;
                    Log.Write("The editor went away during a run on " + title + ": " + VisionSuiteUi.TabsNow(main));
                    throw new ToolException("The spreadsheet editor's job tab closed during the run (" + VisionSuiteUi.TabsNow(main) + "). The images already run are kept. " +
                                            (emulator ? "The job is still on the emulator: workspace_setup action='connect' opens it again (unsaved changes are in it), then run the rest."
                                                      : "The job is still on the camera: open it again in Vision Suite, then run the rest."));
                }
                finally { records.Flush(); }
                if (matched != null && done != null && done.Evidence != null) TagFrameSets(done, matched, sets);
                // where the times come from: the emulator on this PC times nothing a camera does, so the plan only reports them
                if (done != null && done.Evidence != null) { done.Evidence["emulator"] = emulator; done.Evidence["device"] = DeviceOf(title); }
                if (done != null && !emulator)
                    done.Text("Ran on " + DeviceOf(title) + ", a camera: the inspection times above are the camera's, and the plan holds them to the time budget. " +
                              "Acquisition (exposure, gain, lighting) is the camera's own here; images it records can join the image sets (image_sets action='move').");
                // what the bench predicted for this design, against what Vision Suite decided
                if (done != null && done.Evidence != null)
                {
                    try { var cmp = BenchRecordings.CompareWithPrediction(jobFile, done.Evidence); if (cmp != null) done.Text(cmp); }
                    catch (Exception ex) { Log.Write("Could not compare the run with the bench: " + ex.Message); }
                }
                return done;
            });
        }

        /// <summary>The images and their frame positions ("#7"), sorted by position: the run moves through the filmstrip one
        /// way, one Next per frame.</summary>
        internal static void InFilmOrder(List<string> images, List<string> positions, out List<string> files, out List<string> frames)
        {
            var order = Enumerable.Range(0, images.Count).OrderBy(i => int.Parse(positions[i].Substring(1))).ToList();
            files = order.Select(i => images[i]).ToList();
            frames = order.Select(i => positions[i]).ToList();
        }

        /// <summary>True when the job open in Vision Suite runs on the emulator of this PC ("Job@&lt;this PC's name&gt;"), not on a
        /// camera ("Job@IS2802M-..."): its inspection times then say nothing about the camera's.</summary>
        /// <summary>The device a job tab runs on ("Cap@IS3805-01" -> "IS3805-01"); "this PC's emulator" for the emulator.</summary>
        internal static string DeviceOf(string title)
        {
            if (OnEmulator(title)) return "this PC's emulator";
            int at = (title ?? "").LastIndexOf('@');
            var d = at < 0 ? "" : title.Substring(at + 1).Trim();
            return d.Length > 0 ? d : "the device";
        }

        internal static bool OnEmulator(string title)
        {
            int at = (title ?? "").LastIndexOf('@');
            var device = at < 0 ? "" : title.Substring(at + 1).Trim();
            int sp = device.IndexOf(' ');
            if (sp > 0) device = device.Substring(0, sp);
            return device.Length == 0 || string.Equals(device, Environment.MachineName, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The job's own CSV log on this PC and the names of its columns.</summary>
        internal sealed class JobLog
        {
            public string File;
            public readonly List<string> Columns = new List<string>();
            /// <summary>Per column: text that may hold a comma (printed with %s, not a time stamp); null when the format does
            /// not print one cell per comma-separated field.</summary>
            public List<bool> Text;
            /// <summary>The log file's own header line (column names), when it starts with one.</summary>
            public List<string> Header;
        }

        /// <summary>
        /// The CSV log a job keeps on the camera's storage (WriteData, Storage 0), when the camera is the emulator on this
        /// PC: the emulator keeps that storage in a folder here (InSightSheets --controllerRoot). The columns are the
        /// names of the cells its Stringf (or FormatString) line prints. Null otherwise (a real camera keeps the file on the
        /// camera).
        /// </summary>
        internal static JobLog FindJobLog(string jobFile, string title)
        {
            try
            {
                var device = (title ?? "").Contains("@") ? title.Substring(title.IndexOf('@') + 1).Trim() : "";
                if (!string.Equals(device, Environment.MachineName, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(device, System.Net.Dns.GetHostName(), StringComparison.OrdinalIgnoreCase)) return null;
                var root = Setup.RunningEmulators().Select(e => e.Root).FirstOrDefault(r => !string.IsNullOrEmpty(r) && Directory.Exists(r));
                if (root == null) return null;
                var a = JobArchive.Load(jobFile);
                Sheet sh;
                if (!a.Sheets.TryGetValue("Inspection", out sh)) sh = a.Sheets.Values.First();
                foreach (var c in sh.Cells)
                    foreach (var call in Formula.CallArguments(c.Expression))
                    {
                        // WriteData(Data, Event, Storage, Server, User, Password, File Path, File Name, Format, Append)
                        if (!string.Equals(call.Key, "WriteData", StringComparison.OrdinalIgnoreCase) || call.Value.Count != 10 || call.Value[2].Trim() != "0") continue;
                        // a log switched off in the job (its 'Log a line' box unticked for delivery: the cell that enables
                        // WriteData saved as 0) writes no line: the run reads the grid instead
                        if (c.Enable is JsonNumber && ((JsonNumber)c.Enable).Value == 0) return null;
                        var gate = c.Enable as string;
                        if (gate != null)
                        {
                            var on = CellAt(sh, gate);
                            if (on != null && on.Result is JsonNumber && ((JsonNumber)on.Result).Value == 0) return null;
                        }
                        var file = TextValue(sh, call.Value[7]);
                        if (string.IsNullOrEmpty(file)) continue;
                        var folder = (TextValue(sh, call.Value[6]) ?? "").Replace('/', '\\').Trim('\\');
                        var log = new JobLog { File = Path.Combine(Path.Combine(root, folder), file + ".csv") };
                        var data = CellAt(sh, call.Value[0]);
                        var fs = data == null ? default(KeyValuePair<string, List<string>>) :
                                 Formula.CallArguments(data.Expression).FirstOrDefault(k => string.Equals(k.Key, "Stringf", StringComparison.OrdinalIgnoreCase) ||
                                                                                             string.Equals(k.Key, "FormatString", StringComparison.OrdinalIgnoreCase));
                        if (fs.Value != null)
                        {
                            // a text result is logged in quotes, Concatenate(quote, cell, quote): the column is that cell's
                            var printed = fs.Value.Skip(1).Select(Unquoted).ToList();
                            foreach (var arg in printed)
                            {
                                var src = CellAt(sh, arg);
                                log.Columns.Add(src != null && src.Name.Length > 0 ? src.Name : arg.Trim());
                            }
                            log.Text = TextColumns(fs.Value.Count > 0 ? TextValue(sh, fs.Value[0]) : null,
                                                   printed.Select(arg => { var src = CellAt(sh, arg); return src != null ? src.Expression : arg; }).ToList());
                        }
                        return log;
                    }
            }
            catch (Exception ex) { Log.Write("Could not look for the job's CSV log: " + ex.Message); }
            return null;
        }

        /// <summary>The cell a log argument prints: X of Concatenate(Stringf("%c",34),X,Stringf("%c",34)) (a text result
        /// in quotes, JobLayout.LogQuote), else the argument itself.</summary>
        internal static string Unquoted(string arg)
        {
            var call = Formula.CallArguments(arg ?? "").FirstOrDefault();
            if (call.Value != null && string.Equals(call.Key, "Concatenate", StringComparison.OrdinalIgnoreCase) && call.Value.Count == 3 &&
                call.Value[0].Replace(" ", "") == JobLayout.LogQuote && call.Value[2].Replace(" ", "") == JobLayout.LogQuote)
                return call.Value[1].Trim();
            return arg;
        }

        private static Cell CellAt(Sheet sh, string reference)
        {
            int col, row;
            return CellAddr.TryParse((reference ?? "").Replace("$", "").Trim(), out col, out row) ? sh.Get(CellAddr.Format(col, row)) : null;
        }

        /// <summary>A text argument: a quoted literal, or the text a cell holds (an EditString box).</summary>
        private static string TextValue(Sheet sh, string arg)
        {
            arg = (arg ?? "").Trim();
            if (arg.Length >= 2 && arg[0] == '"' && arg[arg.Length - 1] == '"') return arg.Substring(1, arg.Length - 2).Replace("\"\"", "\"");
            var c = CellAt(sh, arg);
            if (c == null) return null;
            if (c.Result is string) return (string)c.Result;
            var st = c.State as JsonObject;
            return st != null ? st.Str("value") : null;
        }

        private static long FileLength(string file)
        {
            try { return File.Exists(file) ? new FileInfo(file).Length : 0; } catch (IOException) { return 0; }
        }

        /// <summary>Waits for the log to grow past <paramref name="offset"/> and returns the last complete line written
        /// since (a line without its line break counts once the file stops growing). Null on timeout.</summary>
        private static string WaitForLogLine(string file, long offset, int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long seen = -1; int still = 0;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                System.Threading.Thread.Sleep(100);
                string text = null;
                try
                {
                    using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        if (fs.Length <= offset) continue;
                        fs.Seek(offset, SeekOrigin.Begin);
                        using (var r = new StreamReader(fs, Encoding.UTF8)) text = r.ReadToEnd();
                    }
                }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                var lines = text.Replace("\r", "").Split('\n');
                bool complete = text.EndsWith("\n", StringComparison.Ordinal);
                still = text.Length == seen ? still + 1 : 0;
                seen = text.Length;
                if (!complete && still < 3) continue;
                var last = lines.Where(l => l.Trim().Length > 0).LastOrDefault();
                if (last != null) return last.Trim();
            }
            return null;
        }

        // a Stringf conversion: group 1 is set when it prints an argument (%s, %.1f, %d ...); %%, and %H, %I, %M, %N, %T,
        // %V (host name, IP, MAC, serial number, model, firmware) print none
        static readonly Regex StringfConversionRx = new Regex(@"%(?:%|[-+ #0]*\d*(?:\.\d+)?([cdeEfgGiosuxX])|[HIMNTV]\d?)", RegexOptions.CultureInvariant);
        static readonly Regex TimeStampRx = new Regex(@"^\s*=?\s*(GetClock|Now)\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Which logged columns are text that may hold a comma, from the log line's Stringf format and the formulas it
        /// prints: one entry per argument, true for a %s field that is not a time stamp (GetClock or Now prints none).
        /// Null when the format does not print exactly one argument per comma-separated field.
        /// </summary>
        internal static List<bool> TextColumns(string format, IList<string> argFormulas)
        {
            if (format == null || argFormulas == null) return null;
            // the line break at the end (\r\n, written as escapes) is no field of its own
            var pieces = Regex.Replace(format, @"(\\[rn])+$", "").Split(',');
            if (pieces.Length != argFormulas.Count) return null;
            var text = new List<bool>();
            for (int k = 0; k < pieces.Length; k++)
            {
                var printed = StringfConversionRx.Matches(pieces[k]).Cast<Match>().Where(m => m.Groups[1].Success).ToList();
                if (printed.Count != 1) return null;
                text.Add(printed[0].Groups[1].Value == "s" && !TimeStampRx.IsMatch(argFormulas[k] ?? ""));
            }
            return text;
        }

        /// <summary>
        /// One CSV line split into its fields. A field in double quotes keeps its commas ("" inside it is one quote), and a
        /// quote that is not followed by a comma or the end of the line is part of the text, so a text result holding a
        /// quote still reads. Fields without quotes are trimmed.
        /// </summary>
        internal static List<string> CsvFields(string line)
        {
            var fields = new List<string>();
            line = line ?? "";
            int i = 0, n = line.Length;
            while (true)
            {
                int start = i;
                while (i < n && line[i] == ' ') i++;
                if (i < n && line[i] == '"')
                {
                    var sb = new StringBuilder();
                    i++;
                    while (i < n)
                    {
                        if (line[i] == '"')
                        {
                            if (i + 1 < n && line[i + 1] == '"') { sb.Append('"'); i += 2; continue; }
                            int j = i + 1;
                            while (j < n && line[j] == ' ') j++;
                            if (j >= n || line[j] == ',') { i = j; break; }
                        }
                        sb.Append(line[i]);
                        i++;
                    }
                    fields.Add(sb.ToString());
                }
                else
                {
                    int comma = line.IndexOf(',', start);
                    fields.Add((comma < 0 ? line.Substring(start) : line.Substring(start, comma - start)).Trim());
                    i = comma < 0 ? n : comma;
                }
                if (i >= n) break;
                i++;   // past the comma: a comma at the very end leaves an empty last field
                if (i >= n) { fields.Add(""); break; }
            }
            return fields;
        }

        /// <summary>A logged column's short name, as the layout's note and a header line write it ("Result_Pass" -> "Pass").</summary>
        static string ShortColumn(string name)
        {
            return Regex.Replace(name ?? "", "^(Result|Setting|Speed|Output)_", "", RegexOptions.IgnoreCase);
        }

        /// <summary>The job's column a header name stands for (by its cell name or short name), or null.</summary>
        static string ColumnOfHeader(JobLog log, string header)
        {
            return log.Columns.FirstOrDefault(c => string.Equals(c, header, StringComparison.OrdinalIgnoreCase) ||
                                                   string.Equals(ShortColumn(c), header, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The log file's first line when it is a header naming the columns (no number in it, and a name of the
        /// job's columns, or only names when the job's columns are not known), else null.</summary>
        internal static List<string> LogHeader(JobLog log, string firstLine)
        {
            if (string.IsNullOrWhiteSpace(firstLine)) return null;
            var fields = CsvFields(firstLine.Trim());
            double d;
            if (fields.Count < 2 || fields.Any(f => f.Length == 0 || double.TryParse(f, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)))
                return null;
            // a data line starts with its time stamp (20261020_142301_123): no letter in it
            if (!fields[0].Any(char.IsLetter)) return null;
            bool known = log.Columns.Count > 0 ? fields.Any(f => ColumnOfHeader(log, f) != null)
                                               : fields.All(f => Regex.IsMatch(f, @"^[A-Za-z][A-Za-z0-9_ .%()-]*$"));
            return known ? fields : null;
        }

        /// <summary>The first line of the log file (null when there is none or it cannot be read now).</summary>
        static string FirstLogLine(string file)
        {
            try
            {
                if (!File.Exists(file)) return null;
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs, Encoding.UTF8)) return r.ReadLine();
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>
        /// The logged values of one line by column name (Output_* columns left out). The job's own Stringf columns name the
        /// fields when the line has as many; else the log's header line when it has as many; else, for a log that writes
        /// text without quotes (a job built before they were quoted), the commas in its one text column are put back into
        /// that text: the columns before it are read from the start of the line, the ones after it from the end.
        /// <paramref name="unread"/> counts the columns that could not be told apart (commas in more than one text column);
        /// <paramref name="rejoined"/> names the text column whose commas were put back.
        /// </summary>
        internal static Dictionary<string, string> LogValues(List<string> fields, JobLog log, out int unread, out string rejoined)
        {
            unread = 0;
            rejoined = null;
            var pairs = new List<KeyValuePair<string, string>>();
            var cols = log.Columns;
            Action<string, string> add = (name, value) => pairs.Add(new KeyValuePair<string, string>(name, value));
            if (cols.Count > 0 && cols.Count == fields.Count)
                for (int k = 0; k < fields.Count; k++) add(cols[k], fields[k]);
            else if (log.Header != null && log.Header.Count == fields.Count)
                for (int k = 0; k < fields.Count; k++)
                    add(ColumnOfHeader(log, log.Header[k]) ?? (Regex.IsMatch(log.Header[k], @"^(date ?)?time( ?stamp)?$", RegexOptions.IgnoreCase) ? "Output_Time" : log.Header[k]), fields[k]);
            else if (fields.Count > cols.Count && log.Text != null && log.Text.Count == cols.Count && log.Text.Contains(true))
            {
                int first = log.Text.IndexOf(true), last = log.Text.LastIndexOf(true), extra = fields.Count - cols.Count;
                for (int k = 0; k < first; k++) add(cols[k], fields[k]);
                if (first == last) { add(cols[first], string.Join(",", fields.Skip(first).Take(extra + 1).ToArray())); rejoined = cols[first]; }
                else unread = last - first + 1;
                for (int k = last + 1; k < cols.Count; k++) add(cols[k], fields[k + extra]);
            }
            else
            {
                // the first field is the time stamp when the columns do not name it; the others are the logged cells, in order
                int k0 = cols.Count == fields.Count ? 0 : 1;
                for (int k = k0; k < fields.Count; k++) add(k - k0 < cols.Count ? cols[k - k0] : "Column" + k, fields[k]);
            }
            var named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in pairs)
                if (!kv.Key.StartsWith("Output_", StringComparison.OrdinalIgnoreCase)) named[kv.Key] = kv.Value;
            return named;
        }

        // ------------------------------------------------------------------ the emulator's tool licence

        /// <summary>What In-Sight shows in a tool's cell when the emulator has lost its licence ("Licenses not found."). Only
        /// that message: a job's own text ("no license plate") is no sign of it.</summary>
        internal static readonly Regex LicenceRx = new Regex(@"\blicen[cs]es?\s+not\s+found\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>A whole job that runs vision tools takes longer than this on the emulator: an image that took less and
        /// did not pass may not have run its tools at all.</summary>
        internal const double ToollessMs = 3.0;

        // a vision tool that reads the camera image itself: Filter($A$0,...), FindPatMaxRedLine($A$0,...), TrainPatMaxRedLine($A$0,...)
        static readonly Regex ImageToolRx = new Regex(@"^\s*=?\s*(?!Write|Get|Set|Plot)[A-Za-z]\w*\s*\(\s*\$?A\$?0\s*[,)]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The first text that shows the licence message, or null.</summary>
        internal static string LicenceText(IEnumerable<string> texts)
        {
            foreach (var t in texts ?? new string[0])
                if (!string.IsNullOrEmpty(t) && LicenceRx.IsMatch(t)) return t.Trim().Length > 80 ? t.Trim().Substring(0, 80) + "..." : t.Trim();
            return null;
        }

        /// <summary>The time in the status bar's "Total: 2.1 ms" (a job without Speed_TotalMs), NaN when there is none.</summary>
        internal static double StatusMs(string statusTotal)
        {
            var m = Regex.Match(statusTotal ?? "", @"([0-9]+(?:\.[0-9]+)?)\s*ms\b", RegexOptions.IgnoreCase);
            double v;
            return m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : double.NaN;
        }

        /// <summary>An image that looks as if its tools did not run: no PASS, and the whole job took under 3 ms.</summary>
        internal static bool LooksToolless(bool? pass, double totalMs)
        {
            return pass != true && !double.IsNaN(totalMs) && totalMs < ToollessMs;
        }

        /// <summary>The job's vision tools that read the camera image itself, top to bottom (at most six): when the emulator
        /// loses its licence they show 'Licenses not found', and every tool after them 'Error in input arguments'.
        /// Communications cells (#ERR on a PC without partners anyway) are left out.</summary>
        internal static List<string> ImageToolCells(Sheet sh)
        {
            var expected = Formula.ExpectedErrors(sh);
            return sh.Cells.Where(c => !string.Equals(c.Address, "A0", StringComparison.OrdinalIgnoreCase) && !expected.Contains(c.Address) &&
                                       ImageToolRx.IsMatch(c.Expression ?? ""))
                           .OrderBy(c => c.Row).ThenBy(c => c.Col).Select(c => c.Address).Take(6).ToList();
        }

        /// <summary>
        /// Why a run's results are not real because the emulator has lost its tool licence, or null: a cell or result shows
        /// the licence message, or the image ran too fast for its tools and every image tool that could be read shows #ERR.
        /// </summary>
        internal static string LicenceLost(string message, bool toolless, int toolsRead, int toolErrors)
        {
            if (message != null) return "a cell shows '" + message + "'";
            if (toolless && toolsRead > 0 && toolErrors == toolsRead)
                return toolsRead == 1 ? "the image tool's cell shows #ERR" : "all " + toolsRead + " image tool cells show #ERR";
            return null;
        }

        /// <summary>The run's stop when the emulator has lost its licence (<paramref name="where"/>: "image 3 of 17"): nothing
        /// of the run is a result.</summary>
        internal static string LicenceLostMessage(string why, string where)
        {
            return "The emulator has lost its tool licence: " + why + " (" + where + "). Its tools return errors, so this run is not a " +
                   "result: nothing was recorded for the report or the application plan, and it does not count as the test set's run. Restart the emulator " +
                   "(workspace_setup action='switch_emulator' restarts it, after backing up the open job), open the job again (workspace_setup " +
                   "action='open_job'), then run the images again.";
        }

        /// <summary>The cells next to <paramref name="addresses"/> that are empty: selecting one brings the cell into view
        /// without selecting a formula cell (a selected plot cell draws its hidden graphic).</summary>
        static Dictionary<string, string> EmptyNeighbours(Sheet sh, IEnumerable<string> addresses)
        {
            var occupied = new HashSet<string>(sh.Cells.Select(c => c.Address), StringComparer.OrdinalIgnoreCase);
            var via = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in addresses)
            {
                int col, row;
                if (!CellAddr.TryParse(a, out col, out row)) continue;
                for (int d = 1; d <= 4 && !via.ContainsKey(a); d++)
                    foreach (var c in new[] { col - d, col + d })
                        if (c >= 0 && !via.ContainsKey(a) && !occupied.Contains(CellAddr.Format(c, row))) via[a] = CellAddr.Format(c, row);
            }
            return via;
        }

        /// <summary>
        /// Reads the image tools' cells from the grid: the value it shows and the help text, which carries an error's
        /// message. Returns the licence message when one shows, else null; <paramref name="read"/> and
        /// <paramref name="errors"/> count the cells read and those in error.
        /// </summary>
        static string ProbeToolCells(System.Windows.Automation.AutomationElement main, List<string> tools, IDictionary<string, string> scrollVia, out int read, out int errors, bool gridHidden = false)
        {
            read = errors = 0;
            if (tools == null || tools.Count == 0) return null;
            var texts = new List<string>();
            try
            {
                var vals = VisionSuiteUi.ReadCells(main, tools, scrollVia, gridHidden);
                var display = VisionSuiteUi.Display(main);
                foreach (var a in tools)
                {
                    string v;
                    if (!vals.TryGetValue(CellAddr.Normalize(a), out v)) continue;
                    string help = "";
                    try { help = VisionSuiteUi.CellText(display, a) ?? ""; } catch (Exception) { }
                    read++;
                    texts.Add(v);
                    texts.Add(help);
                    if (v.StartsWith("#ERR", StringComparison.OrdinalIgnoreCase) || help.IndexOf("#ERR", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        help.IndexOf("(Error)", StringComparison.OrdinalIgnoreCase) >= 0) errors++;
                }
            }
            catch (Exception ex) { Log.Write("Could not read the image tools' cells: " + ex.Message); }
            Log.Write("Licence check: " + read + " image tool cell(s) read, " + errors + " in error" + (texts.Count > 0 ? ": " + string.Join(" | ", texts.Where(t => t.Length > 0).Take(6).ToArray()) : ""));
            return LicenceText(texts);
        }

        /// <summary>
        /// What a run records for the report (runs.json and one screenshot per image), held back until the run ends: a run
        /// on an emulator that has lost its tool licence (Void) records nothing, so its errors never replace an image's
        /// real results. A run that stops for another reason records the images it ran, as before.
        /// </summary>
        internal sealed class RunRecords
        {
            readonly List<Action> pending = new List<Action>();
            public bool Void;
            public void Add(Action record) { pending.Add(record); }
            public void Flush()
            {
                if (!Void)
                    foreach (var record in pending)
                        try { record(); } catch (Exception ex) { Log.Write("Could not record the run: " + ex.Message); }
                pending.Clear();
            }
        }

        // ------------------------------------------------------------------ frames that are the training set

        /// <summary>Filmstrip frames matched to the job's image sets, one entry per frame of the run.</summary>
        internal sealed class FrameMatch
        {
            /// <summary>The frame's image file when it is known for sure, else null.</summary>
            public readonly List<string> Files = new List<string>();
            /// <summary>The frame's set and label: also known for a frame whose number fits several images when they are all
            /// in one set with one label (two recordings of the same frame number).</summary>
            public readonly List<string> Sets = new List<string>(), Labels = new List<string>();
            /// <summary>Every training image is among the frames, and every frame is a training image.</summary>
            public bool CoversTrain;
        }

        /// <summary>
        /// Matches the frames of a run (labels such as "0012", or positions such as "#12") to the job's image sets. A frame
        /// loaded from a folder is labelled with its file name; a recorded frame with a number that the file names hold.
        /// Two images whose names hold the same number are told apart only by their set and label: when those agree, the
        /// frames with that number cover both images (one each), without saying which frame is which.
        /// </summary>
        internal static FrameMatch MatchFrames(List<string> frames, List<string> labels, JobFolders.ImageSets sets)
        {
            var m = new FrameMatch();
            var all = sets.Train.Concat(sets.Test).ToList();
            Func<string, List<string>> candidates = l =>
            {
                if (string.IsNullOrEmpty(l)) return new List<string>();
                var byName = all.Where(f => string.Equals(Path.GetFileNameWithoutExtension(f), l, StringComparison.OrdinalIgnoreCase) ||
                                            string.Equals(Path.GetFileName(f), l, StringComparison.OrdinalIgnoreCase)).ToList();
                if (byName.Count > 0 || !Regex.IsMatch(l, "^[0-9]+$")) return byName;
                return all.Where(f => Regex.IsMatch(Path.GetFileNameWithoutExtension(f), "(?<![0-9])" + Regex.Escape(l) + "(?![0-9])")).ToList();
            };
            var frameLabels = frames.Select(f =>
            {
                if (f != null && f.StartsWith("#")) { int i = VisionSuiteImport.FrameIndex(labels ?? new List<string>(), f); return i >= 0 ? labels[i] : null; }
                return f;
            }).ToList();
            var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool allTrain = frames.Count > 0;
            foreach (var group in frameLabels.Select((l, i) => new { l, i }).GroupBy(x => x.l ?? "", StringComparer.OrdinalIgnoreCase))
            {
                var c = candidates(group.Key).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                var setOf = c.Select(sets.SetOf).Distinct().ToList();
                var labelOf = c.Select(f => sets.LabelOf(f) ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                bool alike = c.Count > 0 && setOf.Count == 1 && labelOf.Count == 1;
                foreach (var x in group)
                {
                    while (m.Files.Count <= x.i) { m.Files.Add(null); m.Sets.Add(null); m.Labels.Add(null); }
                    if (c.Count == 1) m.Files[x.i] = c[0];
                    if (alike) { m.Sets[x.i] = setOf[0]; m.Labels[x.i] = labelOf[0].Length > 0 ? labelOf[0] : null; }
                }
                if (!alike || setOf[0] != "train") { allTrain = false; continue; }
                // as many frames as images of that number: each image is one of them
                if (group.Count() >= c.Count) foreach (var f in c) covered.Add(f);
            }
            m.CoversTrain = allTrain && sets.Train.Count > 0 && sets.Train.All(covered.Contains);
            return m;
        }

        /// <summary>A frames run's evidence for the plan: the set and label of the frames whose file is one of several alike,
        /// and the run as the training run when its frames are the whole training set.</summary>
        static void TagFrameSets(ToolResult done, FrameMatch m, JobFolders.ImageSets sets)
        {
            var imgs = (done.Evidence.Arr("images") ?? new List<object>()).OfType<JsonObject>().ToList();
            for (int k = 0; k < imgs.Count && k < m.Sets.Count; k++)
            {
                if (imgs[k].Str("set") == null && m.Sets[k] != null) imgs[k]["set"] = m.Sets[k];
                if (imgs[k].Str("label") == null && m.Labels[k] != null) imgs[k]["label"] = m.Labels[k];
            }
            int test = imgs.Count(i => i.Str("set") == "test");
            done.Evidence["test_images"] = test;
            if (done.Evidence.Str("set") == null && test > 0 && test == imgs.Count) done.Evidence["set"] = "test";
            if (done.Evidence.Str("set") == null && m.CoversTrain && imgs.Count == m.Sets.Count)
            {
                done.Evidence["set"] = "train";
                done.Evidence["covers"] = "train";
                done.Text("These " + imgs.Count + " frames hold every training image (" + sets.Train.Count + ", matched by file name): the application plan counts this run as the training run.");
            }
        }

        /// <summary>
        /// Runs images the way an engineer does with a job that logs its results: show the image (a filmstrip frame or
        /// File > Open Image), read the line the job wrote for it, look at the screen. The grid is hidden once for the
        /// whole run and shown again at the end; nothing is saved and the job stays open as it is.
        /// </summary>
        private ToolResult RunImagesLogged(System.Windows.Automation.AutomationElement main, string jobFile, JobLog log, List<string> frames, bool byFile, string shotMode, int maxSize,
                                           Action<string> say, JobFolders.ImageSets sets, string setName, List<string> frameFiles, bool emulator, RunRecords records)
        {
            var sb = new StringBuilder();
            var result = new ToolResult();
            sb.AppendLine("Job: " + Cfg.Display(jobFile) + " - " + frames.Count + " image(s)" + (setName != null ? " (" + setName + " set)" : "") +
                          (byFile ? ", each opened with File > Open Image" : ", shown from the Record/Playback filmstrip") +
                          ". Results are the job's own CSV log lines (" + log.File + "), from the job as it is open in Vision Suite; nothing was saved.");
            var swAll = System.Diagnostics.Stopwatch.StartNew();
            int idx = 0, passes = 0, fails = 0, shotsSent = 0, resultErrors = 0;
            var times = new List<double>();
            // the per-image results the application plan judges (against the labels) and the report shows
            var perImage = new List<object>();
            var design = JobPackage.BuiltDesign(jobFile);
            // frames are shown with the Record/Playback buttons in filmstrip order (one pass); each press runs the job once
            // and the job writes one line, which is also the sign that it has finished
            int filmPos = -1;
            string lastLine = null;
            long before = 0;
            Func<string, bool> press = which =>
            {
                long off = FileLength(log.File);
                before = VisionSuiteImport.ImageFingerprint();
                VisionSuiteImport.PressFilmstrip(main, which);
                lastLine = WaitForLogLine(log.File, off, 20000);
                return lastLine != null;
            };
            // a log that starts with a header line names its columns
            if (log.Header == null) log.Header = LogHeader(log, FirstLogLine(log.File));
            string rejoinedText = null;
            int toolless = 0, unreadCols = 0;
            using (VisionSuiteUi.ImageOnlyView())
            {
                for (int i = 0; i < frames.Count; i++)
                {
                    var f = frames[i];
                    var file = byFile ? f : frameFiles != null && i < frameFiles.Count ? frameFiles[i] : null;
                    var label = file != null ? Path.GetFileNameWithoutExtension(file) : f;
                    say("Image " + (++idx) + " of " + frames.Count + ": " + label);
                    if (VisionSuiteUi.ShowEditorTab(main)) say("Vision Suite had gone to its Home page: the job tab is back in front");
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    lastLine = null;
                    try
                    {
                        if (byFile)
                        {
                            long off = FileLength(log.File);
                            before = VisionSuiteImport.ImageFingerprint();
                            VisionSuiteImport.OpenImage(main, f);
                            lastLine = WaitForLogLine(log.File, off, 20000);
                        }
                        else VisionSuiteImport.GoToFrame(main, f, ref filmPos, press);
                    }
                    catch (ToolException) { if (lastLine == null && byFile) throw; }
                    var line = lastLine;
                    if (line == null)
                        throw new ToolException("No new line in " + log.File + " within 20 s of showing " + label + ". Is the log switched on in the job " +
                                                "(e.g. 'Log a line' ticked), and is " + Path.GetFileName(jobFile) + " the job open in Vision Suite? " + (idx - 1) + " image(s) were run.");
                    // quoted CSV: a text result in double quotes keeps its commas; the columns are named by the job's
                    // Stringf (or the log's header line)
                    int unread;
                    string rejoined;
                    var fields = CsvFields(line);
                    var named = LogValues(fields, log, out unread, out rejoined);
                    unreadCols = Math.Max(unreadCols, unread);
                    if (rejoined != null) rejoinedText = rejoined;
                    string total, passVal;
                    if (named.TryGetValue("Speed_TotalMs", out total)) times.Add(Json.AsDouble(total, double.NaN));
                    bool? pass = named.TryGetValue("Result_Pass", out passVal) ? Json.AsDouble(passVal, 0) != 0 : (bool?)null;
                    if (pass == true) passes++; else if (pass == false) fails++;
                    // the emulator's tool licence: a logged value with its message stops the run; an image that ran too fast
                    // for its tools has the tools' cells looked at once the run is through (the grid is hidden now)
                    var lostText = LicenceText(fields);
                    if (lostText != null) { records.Void = true; throw new ToolException(LicenceLostMessage(LicenceLost(lostText, false, 0, 0), "image " + idx + " of " + frames.Count)); }
                    if (emulator && LooksToolless(pass, total == null ? double.NaN : Json.AsDouble(total, double.NaN))) toolless++;
                    var set = sets == null || file == null ? null : sets.SetOf(file);
                    sb.AppendLine();
                    sb.AppendLine(label + (set != null ? " [" + set + "]" : "") + ": " + (pass.HasValue ? (pass.Value ? "PASS" : "FAIL") + ", " : "") +
                                  (total != null ? "total inspection time " + Json.AsDouble(total, 0).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " ms, " : "") +
                                  "line after " + sw.ElapsedMilliseconds + " ms");
                    sb.AppendLine("  " + string.Join(", ", named.Select(kv => kv.Key + "=" + kv.Value).ToArray()));
                    // a screenshot once the image and its graphics are drawn
                    byte[] png = null;
                    bool send = shotMode == "all" || (shotMode == "fails" && (pass == false || idx == 1));
                    if (shotMode != "none")
                    {
                        VisionSuiteImport.WaitForNewImage(before, 4000);
                        using (var bmp = VisionSuiteUi.CaptureImageOnly()) png = VisionSuiteUi.ToPng(bmp, Math.Max(maxSize, 1600));
                    }
                    if (send && png != null && shotsSent < 12) { result.Image(maxSize < 1600 ? Rescale(png, maxSize) : png, "image/png"); shotsSent++; }
                    records.Add(() => JobPackage.RecordRun(jobFile, label, named, png, set));
                    var values = new JsonObject();
                    int resErrs = 0;
                    foreach (var kv in named)
                    {
                        double v;
                        if (double.TryParse(kv.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) values[kv.Key] = JsonNumber.From(v);
                        else if (kv.Key.StartsWith("Result_", StringComparison.OrdinalIgnoreCase) && kv.Value.IndexOf("ERR", StringComparison.OrdinalIgnoreCase) >= 0) resErrs++;
                    }
                    resultErrors += resErrs;
                    double ms = total == null ? double.NaN : Json.AsDouble(total, double.NaN);
                    perImage.Add(Json.Obj("name", file != null ? Path.GetFileName(file) : label, "label", sets == null || file == null ? null : sets.LabelOf(file),
                                          "set", set ?? (sets == null ? null : sets.SetOfName(label)),
                                          "pass", pass.HasValue ? (object)pass.Value : null, "ms", double.IsNaN(ms) ? null : (object)Math.Round(ms, 1), "errs", 0,
                                          "result_errs", resErrs, "values", values));
                }
            }
            if (toolless > 0)
            {
                // images that ran too fast for their tools: the tools' cells say whether the emulator still has its licence
                var js = JobArchive.Load(jobFile);
                Sheet sh;
                if (!js.Sheets.TryGetValue("Inspection", out sh)) sh = js.Sheets.Values.First();
                var tools = ImageToolCells(sh);
                int read, errors;
                var message = ProbeToolCells(main, tools, EmptyNeighbours(sh, tools), out read, out errors);
                var why = LicenceLost(message, true, read, errors);
                if (why != null) { records.Void = true; throw new ToolException(LicenceLostMessage(why, toolless + " of " + frames.Count + " image(s) ran in under " + ToollessMs.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " ms without a PASS")); }
            }
            sb.AppendLine();
            if (rejoinedText != null)
                sb.AppendLine("This job's log writes text without quotes: the commas in " + rejoinedText + " were put back into that text. A new build of the layout quotes text results.");
            if (unreadCols > 0)
                sb.AppendLine(unreadCols + " logged column(s) could not be told apart: more than one text result holds commas and this job's log writes text without quotes. " +
                              "A new build of the layout quotes text results.");
            times = times.Where(t => !double.IsNaN(t)).ToList();
            if (passes + fails > 0) sb.AppendLine("Results: " + passes + " PASS, " + fails + " FAIL of " + frames.Count + (setName != null ? " " + setName : "") + " image(s).");
            if (times.Count > 0)
                sb.AppendLine("Total inspection time: slowest " + times.Max().ToString("0") + " ms, average " + times.Average().ToString("0") + " ms over " + times.Count + " image(s) (emulator on this PC; time it on the camera).");
            if (shotMode == "fails" && frames.Count > 1) sb.AppendLine("Screenshots: the first image and every FAIL image (all of them are in the job report).");
            sb.AppendLine("Vision Suite still has the job open as it was. Tool time: " + (swAll.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s.");
            result.Content.Insert(0, Json.Obj("type", "text", "text", sb.ToString().TrimEnd()));
            Session.LastRun = Json.Obj("job", Path.GetFileName(jobFile), "set", setName, "images", frames.Count, "pass", passes, "fail", fails,
                                       "avgMs", times.Count > 0 ? (object)Math.Round(times.Average(), 1) : null, "maxMs", times.Count > 0 ? (object)Math.Round(times.Max(), 1) : null,
                                       "at", DateTime.Now.ToString("HH:mm"));
            Session.Note("run", "Ran " + frames.Count + (setName != null ? " " + setName : "") + " image(s): " + passes + " PASS, " + fails + " FAIL" +
                         (times.Count > 0 ? ", avg " + times.Average().ToString("0") + " ms" : ""));
            // the plan judges this run like any other: the CSV log path gave it no per-image results before ("0 train image(s)")
            int testImages = perImage.OfType<JsonObject>().Count(i => i.Str("set") == "test");
            var evSet = setName;
            if ((evSet == null || evSet == "mixed") && testImages > 0 && testImages == perImage.Count) evSet = "test";
            result.Evidence = Json.Obj("set", evSet, "test_images", testImages, "design", design, "n", frames.Count, "pass", passes, "fail", fails, "errors", 0,
                                       "result_errors", resultErrors,
                                       "max_ms", times.Count > 0 ? (object)Math.Round(times.Max(), 1) : null, "avg_ms", times.Count > 0 ? (object)Math.Round(times.Average(), 1) : null,
                                       "images", perImage);
            // results and screenshots are recorded for the report; the report itself is written once, by document_job, when the job is final
            result.Text("Recorded for the report: " + frames.Count + " image(s). The report is written once, with document_job, when the job is final.");
            return result;
        }

        /// <summary>
        /// A run saves a copy of the job per image and re-opens the job file at the end, which drops anything not saved
        /// (for example Edge AI samples labelled since the last save). So before the first image the open job is saved
        /// to Claude-Runs/&lt;Job&gt;__check.jobx (one Save As) and its cells compared with the job file: formulas, names,
        /// enables and the state that is work (controls, settings, trained patterns, Edge AI samples and labels), not the
        /// last output some functions keep in their state:
        /// - the same: the check copy is deleted and the run goes on (returns null);
        /// - different, and the open job is this job file inside the job folder or project: the file is copied to
        ///   Claude-Backups and the open job saved over it (Vision Suite signs it); returns a note saying so;
        /// - different otherwise: the check copy is moved to Claude-Backups and the run stops.
        /// <paramref name="chosenFile"/> is false when the job file was only found by the job's name (another job of that
        /// name may be open): then it is never saved over, the run stops instead.
        /// </summary>
        private string SaveUnsavedWork(System.Windows.Automation.AutomationElement main, string jobFile, string runDir, string title, bool chosenFile, Action<string> say)
        {
            var name = Path.GetFileNameWithoutExtension(jobFile);
            var check = Path.Combine(runDir, name + "__check.jobx");
            say("Checking the open job for unsaved changes");
            // without the old copy Windows does not ask "already exists, replace?"
            try { if (File.Exists(check)) File.Delete(check); } catch (Exception) { }
            VisionSuiteImport.SaveJobAs(main, check, true, s => { });
            bool same, blank = false;
            // work only: a job that merely ran on other images (FormatString text, counters, Now) is not "changed"
            try
            {
                var open = JobArchive.Load(check);
                blank = VisionSuiteImport.IsBlank(open);
                same = VisionSuiteImport.SameCells(open, JobArchive.Load(jobFile), true);
            }
            catch (Exception ex) { Log.Write("Could not compare the open job with " + jobFile + ": " + ex.Message); same = false; }
            var action = UnsavedWorkAction(same, title, jobFile, chosenFile ? Cfg.JobFolder : null, chosenFile ? Cfg.DefaultProject : null);
            if (action == "same")
            {
                try { File.Delete(check); } catch (Exception) { }
                return null;
            }
            if (action == "other" && blank)
            {
                // nothing to keep, but the run would test an empty job
                try { File.Delete(check); } catch (Exception) { }
                throw new ToolException("Vision Suite has a blank job open, not " + Path.GetFileName(jobFile) + ", so nothing was run. Open " + Path.GetFileName(jobFile) +
                                        " in Vision Suite (File > Open Job), then run again.");
            }
            var backups = Path.Combine(Path.GetDirectoryName(jobFile), "Claude-Backups");
            Directory.CreateDirectory(backups);
            var openName = (title ?? "").Split('@')[0].Trim().Trim('[', ']');
            // another job's copy is named after that job, so it is not taken for (or pruned with) this job's backups
            var backup = Path.Combine(backups, (action == "other" ? VisionSuiteImport.BaseJobName(title) : name) + "_backup_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".jobx");
            if (action == "save")
            {
                File.Copy(jobFile, backup, false);
                // a copy keeps the file's old date, and backups are pruned by date: date it now so it is the newest one
                File.SetLastWriteTimeUtc(backup, DateTime.UtcNow);
                say("Saving the unsaved changes to " + Path.GetFileName(jobFile));
                try { VisionSuiteImport.SaveJobAs(main, jobFile, true, s => { }); }
                catch (Exception ex)
                {
                    throw new ToolException("Could not save the unsaved changes over " + Path.GetFileName(jobFile) + ": " + ex.Message + " Nothing was run. They are in " +
                                            Cfg.Display(check) + "; the previous " + Path.GetFileName(jobFile) + " is in Claude-Backups (" + Path.GetFileName(backup) + ").");
                }
                try { File.Delete(check); } catch (Exception) { }
                JobFolders.PruneBackups(backups, 5);
                return "Saved your unsaved changes to " + Path.GetFileName(jobFile) + " first; the previous file is in Claude-Backups (" + Path.GetFileName(backup) + ").";
            }
            File.Move(check, backup);
            JobFolders.PruneBackups(backups, 5);
            bool other = action == "other";
            throw new ToolException((other ? "Vision Suite has '" + (openName.Length > 0 ? openName : "another job") + "' open, which differs from " + Path.GetFileName(jobFile) + "."
                                           : "The job open in Vision Suite has changes that are not saved in " + Path.GetFileName(jobFile) + ".") +
                                    " A run re-opens " + Path.GetFileName(jobFile) + " at the end, which would drop that work, so nothing was run. A copy of the open job is in " +
                                    Cfg.Display(backup) + ". Save the job in Vision Suite first (File > Save Job As: it now shows as " + name + "__check, the check copy), " +
                                    "then run again" + (other || !chosenFile ? " with job_file set to the job you saved." : "."));
        }

        /// <summary>
        /// The run guard's decision once the open job is compared with the job file: "same" (nothing to save), "save" (the
        /// open job is this job file, inside the job folder or project: save it over the file after a backup), "stop" (the
        /// same job, kept elsewhere: the user saves it) or "other" (another job, or a never-saved one, is open).
        /// </summary>
        internal static string UnsavedWorkAction(bool sameCells, string title, string jobFile, string jobFolder, string project)
        {
            if (sameCells) return "same";
            var name = Path.GetFileNameWithoutExtension(jobFile);
            var openName = (title ?? "").Split('@')[0].Trim().TrimEnd('*').Trim().Trim('[', ']');
            // "Cap__check" / "Cap__run" / "Cap__run2" (the connector's copies, left by a stopped run) are still the job Cap;
            // "[Unsaved Job]", an opened backup ("Cap_backup_...") or another job ("Cap__v2") is not the job file
            bool sameJob = openName.Length > 0 && (string.Equals(openName, name, StringComparison.OrdinalIgnoreCase) ||
                                                   string.Equals(openName, name + "__check", StringComparison.OrdinalIgnoreCase) ||
                                                   string.Equals(openName, name + "__run", StringComparison.OrdinalIgnoreCase) ||
                                                   string.Equals(openName, name + "__run2", StringComparison.OrdinalIgnoreCase));
            if (!sameJob) return "other";
            return Setup.IsInside(jobFile, jobFolder) || Setup.IsInside(jobFile, project) ? "save" : "stop";
        }

        /// <summary>The copy image <paramref name="n"/> (1-based) of a run is saved to: Job__run for odd images, Job__run2
        /// for even ones, so a Save As never targets the job that is open (the previous image's copy).</summary>
        internal static string RunCopy(string jobFile, string runDir, int n)
        {
            return Path.Combine(runDir, Path.GetFileNameWithoutExtension(jobFile) + (n % 2 == 1 ? "__run" : "__run2") + ".jobx");
        }

        /// <summary>
        /// Runs the job that is open in Vision Suite on each image and reads each image's results from the spreadsheet itself,
        /// as an engineer watching the grid does: step the Record/Playback filmstrip (or open the image), wait until the job
        /// has run (the status bar's total time changes), read the job's named result cells (Result_*, Speed_*, Model_*)
        /// through UI Automation. Nothing is saved, no file dialog opens, the job stays open as it is, and nothing needs the
        /// keyboard focus or the mouse, so the user can keep working while it runs.
        /// </summary>
        private ToolResult RunImagesGrid(System.Windows.Automation.AutomationElement main, string jobFile, List<string> frames, bool byFile, string shotMode, int maxSize,
                                         Action<string> say, JobFolders.ImageSets sets, string setName, List<string> frameFiles, bool emulator, RunRecords records)
        {
            var sb = new StringBuilder();
            var result = new ToolResult();
            sb.AppendLine("Job: " + Cfg.Display(jobFile) + " - " + frames.Count + " image(s)" + (setName != null ? " (" + setName + " set)" : "") +
                          (byFile ? ", each opened with File > Open Image" : ", shown from the Record/Playback filmstrip") +
                          ". Results are read from the spreadsheet as the job ran on each image: nothing was saved, no dialog was opened, the job stays open as it is.");
            var ja = JobArchive.Load(jobFile);
            Sheet js;
            if (!ja.Sheets.TryGetValue("Inspection", out js)) js = ja.Sheets.Values.First();
            var cells = js.Cells.Where(c => c.Name.StartsWith("Result_", StringComparison.OrdinalIgnoreCase) || c.Name.StartsWith("Speed_", StringComparison.OrdinalIgnoreCase) ||
                                            c.Name.StartsWith("Model_", StringComparison.OrdinalIgnoreCase))
                                .OrderBy(c => c.Row).ThenBy(c => c.Col).ToList();
            if (cells.Count == 0) throw new ToolException("The job has no named result cells (Result_*, Speed_*) to read; run with read='copy' instead.");
            var addresses = cells.Select(c => c.Address).ToList();
            var swAll = System.Diagnostics.Stopwatch.StartNew();
            int idx = 0, passes = 0, fails = 0, shotsSent = 0, withErrors = 0, resultErrors = 0;
            var times = new List<double>();
            var design = JobPackage.BuiltDesign(jobFile);
            var perImage = new List<object>();
            int filmPos = -1;
            var lastTotal = VisionSuiteUi.StatusTotal(main);
            // Vision Suite draws a hidden plot (Show = 0, e.g. a red dot that is off) while its cell is selected, and a
            // selected formula cell can open its editor (which stops the filmstrip): a blank cell next to the results is
            // clicked once the grid shows them, so the screenshots show only what the job shows
            var occupied = new HashSet<string>(js.Cells.Select(c => c.Address), StringComparer.OrdinalIgnoreCase);
            string blank = null;
            for (int col = cells[0].Col - 1; col >= 0 && blank == null; col--)
                if (!occupied.Contains(CellAddr.Format(col, cells[0].Row))) blank = CellAddr.Format(col, cells[0].Row);
            // a result cell out of view is brought into view by selecting an empty cell next to it, never the cell itself
            var scrollVia = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in cells)
                for (int d = 1; d <= 4 && !scrollVia.ContainsKey(c.Address); d++)
                    foreach (var col in new[] { c.Col - d, c.Col + d })
                        if (col >= 0 && !scrollVia.ContainsKey(c.Address) && !occupied.Contains(CellAddr.Format(col, c.Row))) scrollVia[c.Address] = CellAddr.Format(col, c.Row);
            // the image tools' cells, looked at when an image ran too fast for its tools (the emulator may have lost its licence)
            var tools = ImageToolCells(js);
            foreach (var kv in EmptyNeighbours(js, tools)) if (!scrollVia.ContainsKey(kv.Key)) scrollVia[kv.Key] = kv.Value;
            int probes = 0;
            // the whole image in the pane, with the image toolbar's Zoom to Fit; the grid over the image and hidden for the
            // whole run: its cells still give their values, so nothing changes per image (a run on a 1752-cell job lost its
            // editor twice on 2026-10-22, when the view changed for every image), and the view is put back once at the end
            VisionSuiteUi.ZoomToFit(main);
            using (VisionSuiteUi.OverlaySplit())
            using (VisionSuiteUi.ImageOnlyView())
            foreach (var f in frames)
            {
                var file = byFile ? f : frameFiles != null && idx < frameFiles.Count ? frameFiles[idx] : null;
                var label = file != null ? Path.GetFileNameWithoutExtension(file) : f;
                say("Image " + (++idx) + " of " + frames.Count + ": " + label);
                if (VisionSuiteUi.ShowEditorTab(main)) say("Vision Suite had gone to its Home page: the job tab is back in front");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var note = byFile ? VisionSuiteImport.OpenImage(main, f) : VisionSuiteImport.GoToFrame(main, f, ref filmPos);
                // the job has run on the new image when the status bar's total time changes (rarely the same twice)
                lastTotal = VisionSuiteUi.WaitForNewTotal(main, lastTotal, 6000);
                var vals = VisionSuiteUi.ReadCells(main, addresses, scrollVia, true);
                var named = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in cells)
                {
                    string v;
                    if (vals.TryGetValue(c.Address, out v)) named[c.Name] = v.Trim();
                }
                if (named.Count == 0) throw new ToolException("Could not read the result cells from the spreadsheet (is the grid shown in Vision Suite?). " + (idx - 1) + " image(s) were run.");
                Func<string, bool> isErr = v => v.StartsWith("#ERR", StringComparison.OrdinalIgnoreCase);
                int errs = named.Count(kv => isErr(kv.Value));
                int resErrs = named.Count(kv => isErr(kv.Value) && kv.Key.StartsWith("Result_", StringComparison.OrdinalIgnoreCase));
                string total, passVal;
                if (named.TryGetValue("Speed_TotalMs", out total)) times.Add(Json.AsDouble(total, double.NaN));
                bool? pass = named.TryGetValue("Result_Pass", out passVal) && !isErr(passVal) ? Json.AsDouble(passVal, 0) != 0 : (bool?)null;
                if (pass == true) passes++; else if (pass == false) fails++;
                // the emulator's tool licence: a result showing its message, or an image that ran too fast for its tools and
                // whose image tools all show #ERR (looked at twice per run at most), stops the run before anything is recorded
                double totalMs = total == null || isErr(total) ? StatusMs(lastTotal) : Json.AsDouble(total, double.NaN);
                var lostWhy = LicenceLost(LicenceText(named.Values), false, 0, 0);
                if (lostWhy == null && emulator && probes < 2 && LooksToolless(pass, totalMs))
                {
                    probes++;
                    int read, errors;
                    var message = ProbeToolCells(main, tools, scrollVia, out read, out errors, true);
                    lostWhy = LicenceLost(message, true, read, errors);
                }
                if (lostWhy != null)
                {
                    records.Void = true;
                    throw new ToolException(LicenceLostMessage(lostWhy, "image " + idx + " of " + frames.Count + (double.IsNaN(totalMs) ? "" : ", which ran in " +
                                            totalMs.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " ms" + (pass == true ? "" : " without a PASS"))));
                }
                var set = sets == null || file == null ? null : sets.SetOf(file);
                sb.AppendLine();
                sb.AppendLine(label + (set != null ? " [" + set + "]" : "") + ": " + (pass.HasValue ? (pass.Value ? "PASS" : "FAIL") + ", " : "") +
                              (total != null && !isErr(total) ? "total inspection time " + Json.AsDouble(total, 0).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " ms, " : "") +
                              note + ", results read after " + sw.ElapsedMilliseconds + " ms");
                sb.AppendLine("  " + string.Join(", ", named.Select(kv => kv.Key + "=" + kv.Value).ToArray()) + (errs > 0 ? "   #ERR result cells: " + errs : ""));
                // the grid now holds the result cells: a blank one next to them is selected, as a person clicks an empty cell
                // (selected, not clicked: a click here would land on the image over the hidden grid)
                if (idx == 1 && blank != null)
                {
                    try { VisionSuiteUi.SelectCell(VisionSuiteUi.Display(main), blank); }
                    catch (ToolException) { }
                    catch (System.Windows.Automation.ElementNotAvailableException) { }
                }
                // one screenshot per image, always: the report shows every image full size, so the grid stays hidden (cutting
                // the image pane out of the split or overlay view gave a small picture or a sliver of the sheet)
                byte[] png = null;
                VisionSuiteUi.ZoomToFit(main);
                using (var bmp = VisionSuiteUi.CaptureImageOnly()) png = VisionSuiteUi.ToPng(bmp, Math.Max(maxSize, 1600));
                bool send = shotMode == "all" || (shotMode == "fails" && (pass == false || errs > 0 || idx == 1));
                if (send && png != null && shotsSent < 12) { result.Image(png.Length > 0 && maxSize < 1600 ? Rescale(png, maxSize) : png, "image/png"); shotsSent++; }
                records.Add(() => JobPackage.RecordRun(jobFile, label, named, png, set, design));
                if (errs > 0) withErrors++;
                if (resErrs > 0) resultErrors++;
                var values = new JsonObject();
                foreach (var kv in named)
                {
                    double v;
                    if ((kv.Key.StartsWith("Result_", StringComparison.OrdinalIgnoreCase) || string.Equals(kv.Key, "Speed_TotalMs", StringComparison.OrdinalIgnoreCase)) &&
                        double.TryParse(kv.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v))
                        values[kv.Key] = JsonNumber.From(v);
                }
                double ms = total == null ? double.NaN : Json.AsDouble(total, double.NaN);
                perImage.Add(Json.Obj("name", file != null ? Path.GetFileName(file) : label, "label", sets == null || file == null ? null : sets.LabelOf(file),
                                      "set", set ?? (sets == null ? null : sets.SetOfName(label)),
                                      "pass", pass.HasValue ? (object)pass.Value : null, "ms", double.IsNaN(ms) ? null : (object)Math.Round(ms, 1), "errs", errs,
                                      "result_errs", resErrs, "values", values));
            }
            sb.AppendLine();
            times = times.Where(t => !double.IsNaN(t)).ToList();
            if (passes + fails > 0) sb.AppendLine("Results: " + passes + " PASS, " + fails + " FAIL of " + frames.Count + (setName != null ? " " + setName : "") + " image(s).");
            if (times.Count > 0)
                sb.AppendLine("Total inspection time: slowest " + times.Max().ToString("0") + " ms, average " + times.Average().ToString("0") + " ms over " + times.Count + " image(s).");
            if (probes > 0) sb.AppendLine("Some images ran in under " + ToollessMs.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " ms without a PASS; the image tools' cells showed no licence error, so the results count.");
            if (shotMode == "fails" && frames.Count > 1) sb.AppendLine("Screenshots: the first image and every FAIL/#ERR image (all of them are recorded for the report).");
            sb.AppendLine("Vision Suite still has the job open as it was. Tool time: " + (swAll.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s.");
            result.Content.Insert(0, Json.Obj("type", "text", "text", sb.ToString().TrimEnd()));
            Session.LastRun = Json.Obj("job", Path.GetFileName(jobFile), "set", setName, "images", frames.Count, "pass", passes, "fail", fails,
                                       "avgMs", times.Count > 0 ? (object)Math.Round(times.Average(), 1) : null, "maxMs", times.Count > 0 ? (object)Math.Round(times.Max(), 1) : null,
                                       "at", DateTime.Now.ToString("HH:mm"));
            Session.Note("run", "Ran " + frames.Count + (setName != null ? " " + setName : "") + " image(s): " + passes + " PASS, " + fails + " FAIL" +
                         (times.Count > 0 ? ", avg " + times.Average().ToString("0") + " ms" : ""));
            int testImages = perImage.OfType<JsonObject>().Count(i => i.Str("set") == "test");
            var evSet = setName;
            if ((evSet == null || evSet == "mixed") && testImages > 0 && testImages == perImage.Count) evSet = "test";
            result.Evidence = Json.Obj("set", evSet, "test_images", testImages, "design", design, "n", frames.Count, "pass", passes, "fail", fails, "errors", withErrors,
                                       "result_errors", resultErrors,
                                       "max_ms", times.Count > 0 ? (object)Math.Round(times.Max(), 1) : null, "avg_ms", times.Count > 0 ? (object)Math.Round(times.Average(), 1) : null,
                                       "images", perImage);
            result.Text("Recorded for the report: " + frames.Count + " image(s). The report is written once, with document_job, when the job is final.");
            return result;
        }

        private ToolResult RunImages(System.Windows.Automation.AutomationElement main, string jobFile, List<string> frames, bool byFile, string runDir, string shotMode, int maxSize,
                                     Action<string> say, JobFolders.ImageSets sets, string setName, List<string> frameFiles, string savedNote, bool emulator, RunRecords records)
        {
            var sb = new StringBuilder();
            var result = new ToolResult();
            if (savedNote != null) sb.AppendLine(savedNote);
            sb.AppendLine("Job: " + Cfg.Display(jobFile) + " - " + frames.Count + " image(s)" + (setName != null ? " (" + setName + " set)" : "") +
                          (frameFiles != null ? ", played back from the Record/Playback filmstrip" : "") + ". Each image's results are read from a copy Vision Suite saves after running on it (deleted afterwards); every cell's value is recorded for the bench (bench_design).");
            var swAll = System.Diagnostics.Stopwatch.StartNew();
            int idx = 0, passes = 0, fails = 0, shotsSent = 0, withErrors = 0, resultErrors = 0;
            var times = new List<double>();
            // the design the open job was built from, and per image what the plan's gates read (Result_* and Speed_TotalMs)
            var design = JobPackage.BuiltDesign(jobFile);
            var perImage = new List<object>();
            int filmPos = -1;
            // results come from the saved copies, so the grid can stay hidden for the whole run (screenshots need no clicks)
            using (VisionSuiteUi.ImageOnlyView())
            foreach (var f in frames)
            {
                var file = byFile ? f : frameFiles != null && idx < frameFiles.Count ? frameFiles[idx] : null;
                var label = file != null ? Path.GetFileNameWithoutExtension(file) : f;
                say("Image " + (++idx) + " of " + frames.Count + ": " + label);
                if (VisionSuiteUi.ShowEditorTab(main)) say("Vision Suite had gone to its Home page: the job tab is back in front");
                var note = byFile ? VisionSuiteImport.OpenImage(main, f) : VisionSuiteImport.GoToFrame(main, f, ref filmPos);
                // after a Save As the open job IS that copy, and Vision Suite never rewrites the open job's own file on a
                // second Save As: the copies alternate, so every image is saved to a file that is not open
                var copy = RunCopy(jobFile, runDir, idx);
                // without the old copy Windows does not ask "already exists, replace?" (about 13 s per image)
                try { if (File.Exists(copy)) File.Delete(copy); } catch (Exception) { }
                VisionSuiteImport.SaveJobAs(main, copy, true, s2 => { });
                var a = JobArchive.Load(copy);
                Sheet sh;
                if (!a.Sheets.TryGetValue("Inspection", out sh)) sh = a.Sheets.Values.First();
                // communications cells with no PLC/FTP/TCP partner on the PC are counted apart
                var commsErrs = Formula.ExpectedErrors(sh);
                var errs = sh.Cells.Count(c => c.IsError && !commsErrs.Contains(c.Address));
                // #ERR in a result is a broken decision; in a working cell (a getter on a part that is not there) it is
                // what field jobs show on a missing part, absorbed by ErrFree before the decision
                var resErrs = sh.Cells.Count(c => c.IsError && !commsErrs.Contains(c.Address) && c.Name.StartsWith("Result_", StringComparison.OrdinalIgnoreCase));
                sb.AppendLine();
                var a0 = sh.Get("A0");
                var shown = a0 != null && a0.Result is JsonObject ? Path.GetFileName(((JsonObject)a0.Result).Str("name") ?? "") : "?";
                if (!byFile && shown != "?" && shown.Length > 0) label = Path.GetFileNameWithoutExtension(shown);
                var named = NamedResultValues(sh);
                string total, passVal;
                if (named.TryGetValue("Speed_TotalMs", out total)) times.Add(Json.AsDouble(total, double.NaN));
                bool? pass = named.TryGetValue("Result_Pass", out passVal) ? passVal == "1" : (bool?)null;
                if (pass == true) passes++; else if (pass == false) fails++;
                // the emulator's tool licence: the saved copy keeps each cell's error message
                var tools = ImageToolCells(sh);
                var lostWhy = LicenceLost(LicenceText(sh.Cells.Where(c => c.IsError).Select(c => c.ErrorMessage)), emulator && LooksToolless(pass, total == null ? double.NaN : Json.AsDouble(total, double.NaN)),
                                          tools.Count, tools.Count(t => sh.Get(t) != null && sh.Get(t).IsError));
                if (lostWhy != null)
                {
                    records.Void = true;
                    throw new ToolException(LicenceLostMessage(lostWhy, "image " + idx + " of " + frames.Count) + " Vision Suite has the run copy " + Path.GetFileName(copy) + " open.");
                }
                var set = sets == null || file == null ? null : sets.SetOf(file);
                sb.AppendLine(label + (set != null ? " [" + set + "]" : "") + ": " + (pass.HasValue ? (pass.Value ? "PASS" : "FAIL") + ", " : "") +
                              (total != null ? "total inspection time " + Json.AsDouble(total, 0).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " ms, " : "") +
                              note + "  [Vision Suite ran on: " + shown + "]");
                sb.AppendLine("  " + NamedResults(sh) + (errs > 0 ? "   #ERR cells: " + errs : "") +
                              (commsErrs.Count > 0 ? "   #ERR expected without a PLC/FTP/TCP partner on the PC: " + commsErrs.Count : ""));
                byte[] png = null;
                using (var bmp = VisionSuiteUi.CaptureImageOnly()) png = VisionSuiteUi.ToPng(bmp, Math.Max(maxSize, 1600));
                bool send = shotMode == "all" || (shotMode == "fails" && (pass == false || errs > 0 || idx == 1));
                if (send && shotsSent < 12) { result.Image(png.Length > 0 && maxSize < 1600 ? Rescale(png, maxSize) : png, "image/png"); shotsSent++; }
                records.Add(() => JobPackage.RecordRun(jobFile, label, named, png, set, design));
                // every cell's value on this image, by content, for the bench to replay
                records.Add(() => BenchRecordings.Record(jobFile, label, sh, design, set));
                if (errs > 0) withErrors++;
                if (resErrs > 0) resultErrors++;
                var values = new JsonObject();
                foreach (var kv in named)
                {
                    double v;
                    if ((kv.Key.StartsWith("Result_", StringComparison.OrdinalIgnoreCase) || string.Equals(kv.Key, "Speed_TotalMs", StringComparison.OrdinalIgnoreCase)) &&
                        double.TryParse(kv.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v))
                        values[kv.Key] = JsonNumber.From(v);
                }
                double ms = total == null ? double.NaN : Json.AsDouble(total, double.NaN);
                perImage.Add(Json.Obj("name", file != null ? Path.GetFileName(file) : label, "label", sets == null || file == null ? null : sets.LabelOf(file),
                                      "set", set ?? (sets == null ? null : sets.SetOfName(label)),
                                      "pass", pass.HasValue ? (object)pass.Value : null, "ms", double.IsNaN(ms) ? null : (object)Math.Round(ms, 1), "errs", errs,
                                      "result_errs", resErrs, "values", values));
            }
            foreach (var copy in new[] { RunCopy(jobFile, runDir, 1), RunCopy(jobFile, runDir, 2) })
                try { File.Delete(copy); } catch (Exception) { }
            // Leave Vision Suite on the user's own job file, not on the result copy.
            say("Re-opening " + Path.GetFileName(jobFile));
            VisionSuiteImport.OpenJob(main, jobFile, true, s2 => { });
            sb.AppendLine();
            times = times.Where(t => !double.IsNaN(t)).ToList();
            if (passes + fails > 0) sb.AppendLine("Results: " + passes + " PASS, " + fails + " FAIL of " + frames.Count + (setName != null ? " " + setName : "") + " image(s).");
            if (times.Count > 0)
                sb.AppendLine("Total inspection time: slowest " + times.Max().ToString("0") + " ms, average " + times.Average().ToString("0") + " ms over " + times.Count + " image(s).");
            if (shotMode == "fails" && frames.Count > 1) sb.AppendLine("Screenshots: the first image and every FAIL/#ERR image (all of them are in the job report).");
            sb.AppendLine("Re-opened " + Cfg.Display(jobFile) + " in Vision Suite. Tool time: " + (swAll.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s.");
            result.Content.Insert(0, Json.Obj("type", "text", "text", sb.ToString().TrimEnd()));
            Session.LastRun = Json.Obj("job", Path.GetFileName(jobFile), "set", setName, "images", frames.Count, "pass", passes, "fail", fails,
                                       "avgMs", times.Count > 0 ? (object)Math.Round(times.Average(), 1) : null, "maxMs", times.Count > 0 ? (object)Math.Round(times.Max(), 1) : null,
                                       "at", DateTime.Now.ToString("HH:mm"));
            Session.Note("run", "Ran " + frames.Count + (setName != null ? " " + setName : "") + " image(s): " + passes + " PASS, " + fails + " FAIL" +
                         (times.Count > 0 ? ", avg " + times.Average().ToString("0") + " ms" : ""));
            // the plan judges this run against the image labels; the per-image values are used then and never kept. Every
            // held-back test image counts, whatever the set was called: a run of test images only is the test run
            int testImages = perImage.OfType<JsonObject>().Count(i => i.Str("set") == "test");
            var evSet = setName;
            if ((evSet == null || evSet == "mixed") && testImages > 0 && testImages == perImage.Count) evSet = "test";
            result.Evidence = Json.Obj("set", evSet, "test_images", testImages, "design", design, "n", frames.Count, "pass", passes, "fail", fails, "errors", withErrors,
                                       "result_errors", resultErrors,
                                       "max_ms", times.Count > 0 ? (object)Math.Round(times.Max(), 1) : null, "avg_ms", times.Count > 0 ? (object)Math.Round(times.Average(), 1) : null,
                                       "images", perImage);
            // results and screenshots are recorded for the report; the report itself is written once, by document_job, when the job is final
            result.Text("Recorded for the report: " + frames.Count + " image(s). The report is written once, with document_job, when the job is final.");
            return result;
        }

        private static byte[] Rescale(byte[] png, int maxSize)
        {
            using (var ms = new MemoryStream(png))
            using (var bmp = new System.Drawing.Bitmap(ms)) return VisionSuiteUi.ToPng(bmp, maxSize);
        }

        private string FindJobFile(string jobName)
        {
            if (string.IsNullOrEmpty(jobName)) return null;
            // the job Claude is working on first (cheap), then the whole workspace
            foreach (var guess in new[] { Cfg.DefaultJob, Cfg.JobFolder != null ? Path.Combine(Cfg.JobFolder, jobName + ".jobx") : null })
                if (guess != null && guess != NewJobChoice && string.Equals(Path.GetFileNameWithoutExtension(guess), jobName, StringComparison.OrdinalIgnoreCase) && File.Exists(guess)) return guess;
            // the connector's own copies ("Job__check", "Job__image") live in Claude-Runs
            bool runCopy = jobName.Contains("__");
            return Cfg.Roots.SelectMany(r => JobLibrary.SafeEnumerate(r.Path))
                .Where(p => string.Equals(Path.GetFileName(p), jobName + ".jobx", StringComparison.OrdinalIgnoreCase) && (runCopy || p.IndexOf("Claude-Runs", StringComparison.OrdinalIgnoreCase) < 0))
                .OrderByDescending(p => File.GetLastWriteTimeUtc(p)).FirstOrDefault();
        }

        private ToolResult VisionSuiteStatus(JsonObject args)
        {
            var o = VisionSuiteUi.Status();
            if (o.Str("visionSuite") == "running")
            {
                try { o["job"] = VisionSuiteImport.CurrentJobTitle(VisionSuiteUi.MainWindow()); } catch (Exception) { }
                o["dialogs"] = VisionSuiteUi.Dialogs().Select(d => (object)d.Current.Name).ToList();
            }
            var r = new ToolResult().Text(Json.Write(o, true));
            var shot = args.Str("screenshot") ?? "none";
            if (shot != "none" && o.Str("visionSuite") == "running")
                using (var bmp = VisionSuiteUi.Capture(shot)) r.Image(VisionSuiteUi.ToPng(bmp, Json.AsInt(args["max_size"] ?? 1600, 1600)), "image/png");
            return r;
        }

        private ToolResult VisionSuiteSnapshot(JsonObject args)
        {
            var main = VisionSuiteUi.MainWindow();
            var sb = new StringBuilder();
            var frame = args.Str("frame");
            if (args.Has("image")) sb.AppendLine(VisionSuiteImport.OpenImage(main, ResolveInProject(args.Str("image"))));
            else if (!string.IsNullOrEmpty(frame)) sb.AppendLine(VisionSuiteImport.RunFrame(main, frame));
            sb.AppendLine("Job: " + VisionSuiteImport.CurrentJobTitle(main));
            var part = args.Str("part") ?? "image";
            var r = new ToolResult().Text(sb.ToString().TrimEnd());
            using (var bmp = VisionSuiteUi.Capture(part)) r.Image(VisionSuiteUi.ToPng(bmp, Json.AsInt(args["max_size"] ?? 1600, 1600)), "image/png");
            r.Structured = Json.Obj("kind", "snapshot", "title", args.Str("title"), "note", args.Str("note"), "name", args.Has("image") ? Path.GetFileName(args.Str("image")) : frame, "part", part);
            return r;
        }

        private ToolResult ImportToVisionSuite(JsonObject args)
        {
            args = WithSpecFile(args);
            var designArgs = args;   // what is saved to Claude-Designs (layout kept as written)
            var layoutNotes = new List<string>();
            args = PressByName(ExpandDesign(args, layoutNotes));
            bool patchOpen = args.Str("start_from") == "open";   // edit the job already open in Vision Suite (base_job = its file)
            var cells = args.Arr("cells");
            bool noSave = patchOpen && args.Has("save") && !args.Bool("save");
            // nothing to paste: only save the open job. No base_job needed: a build whose save timed out is open in Vision
            // Suite with no file of its own yet
            if (patchOpen && (cells == null || cells.Count == 0) && !noSave && args.Has("save_as"))
                return SaveOpenJob(args);
            if (patchOpen && !args.Has("base_job"))
                throw new ToolException("start_from 'open' needs base_job = the .jobx that is open in Vision Suite (used to validate the edit). To only save the open job, give save_as and no cells.");
            // only the listed cells change: they are pasted in rectangles (EditBlocks) with the job's own cells between them
            // as they are, never a cleared block. The range stays the first cell for the checks below; the rectangles
            // replace it once the job's cells are known
            bool autoBlocks = patchOpen && !args.Has("range");
            if (autoBlocks)
            {
                var firstCell = (args.Arr("cells") ?? new List<object>()).OfType<JsonObject>().Select(c => CellAddr.Normalize(c.Str("cell"))).FirstOrDefault();
                if (firstCell != null) args["range"] = firstCell + ":" + firstCell;
            }
            bool blank = !patchOpen && (args.Str("start_from") == "blank" || !args.Has("base_job"));
            string baseJob = null;
            if (!blank)
            {
                baseJob = Cfg.Resolve(args.Str("base_job"));
                if (!baseJob.EndsWith(".jobx", StringComparison.OrdinalIgnoreCase)) throw new ToolException("base_job must be a .jobx file.");
            }
            if (cells == null || cells.Count == 0) throw new ToolException("cells is required.");

            // Output path (an edit that is not saved still validates against the job file; an edit without save_as saves
            // over base_job)
            var outArg = SaveAsArg(args.Str("save_as"), patchOpen, baseJob);
            bool bare = outArg.IndexOfAny(new[] { '\\', '/' }) < 0 && !Path.IsPathRooted(outArg);
            // a new job from scratch with a bare name goes into its own folder in the project chosen in Quick Start:
            // <project>\<Name>-Claude-<MMdd-HHmm>, created on the first real build and reused while Claude improves it
            string newJobFolder = null, jobDir = null;
            if (bare && blank)
            {
                if (string.IsNullOrEmpty(Cfg.DefaultProject) || !Session.ProjectConfirmed)
                    throw new ToolException("The project folder is not chosen yet: the user picks it in the Quick Start panel (or call workspace_setup action='choose' " +
                                            "project_folder=<the folder the user named>). Or give save_as a full path, e.g. 'Accounts/Acme/Cap-Check/" + outArg + "'.");
                jobDir = Cfg.JobFolder;
                if (jobDir == null || !Directory.Exists(jobDir) || !Setup.IsInside(jobDir, Cfg.DefaultProject))
                    jobDir = newJobFolder = Path.Combine(Cfg.DefaultProject, JobFolders.Slug(Path.GetFileNameWithoutExtension(outArg)) + JobFolders.Marker + DateTime.Now.ToString("MMdd-HHmm"));
            }
            var output = Path.GetFullPath(bare ? Path.Combine(blank ? jobDir : Path.GetDirectoryName(baseJob), outArg) : Cfg.Resolve(outArg, false));
            if (!Cfg.IsInsideRoots(output)) throw new ToolException("save_as must be inside a workspace root: " + output);
            if (baseJob != null && !patchOpen && string.Equals(output, baseJob, StringComparison.OrdinalIgnoreCase)) throw new ToolException("save_as must differ from base_job.");
            bool overwrite = args.Bool("overwrite");
            if (File.Exists(output) && !overwrite && !noSave)
                throw new ToolException("Already exists: " + Cfg.Display(output) + (patchOpen && !args.Has("save_as")
                    ? " (an edit of the open job without save_as saves over base_job: pass overwrite=true, or give save_as another name)."
                    : " (choose another name or pass overwrite=true)."));

            // Paste range
            var addrs = new List<int[]>();
            foreach (var o in cells.OfType<JsonObject>())
            {
                int c, r;
                if (!CellAddr.TryParse(o.Str("cell"), out c, out r)) throw new ToolException("Bad cell address '" + o.Str("cell") + "'.");
                addrs.Add(new[] { c, r });
            }
            var range = args.Str("range");
            if (string.IsNullOrEmpty(range))
                range = CellAddr.Format(addrs.Min(a => a[0]), addrs.Min(a => a[1])) + ":" + CellAddr.Format(addrs.Max(a => a[0]), addrs.Max(a => a[1]));
            var rb = range.Split(':');
            int c0, r0, c1, r1;
            if (rb.Length != 2 || !CellAddr.TryParse(rb[0], out c0, out r0) || !CellAddr.TryParse(rb[1], out c1, out r1) || c1 < c0 || r1 < r0)
                throw new ToolException("range must look like 'B0:Z90' (top-left:bottom-right).");
            range = CellAddr.Format(c0, r0) + ":" + CellAddr.Format(c1, r1);
            if (c0 == 0 && r0 == 0) throw new ToolException("range must not include A0 (the image acquisition cell).");
            // Cells outside the block (e.g. A9 next to a B0:X383 block) are pasted one at a time.
            var extraAddrs = addrs.Where(a => a[0] < c0 || a[0] > c1 || a[1] < r0 || a[1] > r1).Select(a => CellAddr.Format(a[0], a[1])).Distinct().ToList();
            if (extraAddrs.Contains("A0")) throw new ToolException("A0 (the image acquisition cell) cannot be replaced by an import.");

            // Static build + validation: exactly what the job will contain once every step has run
            var thenSteps = (args.Arr("then") ?? new List<object>()).OfType<JsonObject>().ToList();
            var spec = new JsonObject();
            spec["cells"] = cells;
            JobBuildResult res;
            Sheet baseSheet;
            string sheetName;
            if (blank)
            {
                spec["then"] = thenSteps.Cast<object>().ToList();
                res = JobBuilder.BuildBlank(spec, IsKnownFunction, Library.ObservedArity, DocumentedSignature, Cfg.DefaultModel);
                sheetName = res.SheetName;
                baseSheet = new Sheet(new JsonObject());
            }
            else
            {
                var baseArchive = JobArchive.Load(baseJob);
                sheetName = args.Str("sheet") ?? (baseArchive.Sheets.ContainsKey("Inspection") ? "Inspection" : baseArchive.Sheets.Keys.First());
                baseSheet = baseArchive.Sheets[sheetName];
                var retrained = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var refusal = KeepTrainedData(baseArchive, baseSheet, cells, thenSteps, range, extraAddrs, layoutNotes, retrained);
                if (refusal != null) throw new ToolException(refusal);
                spec["sheet"] = sheetName;
                spec["delete"] = range;
                var allCells = new List<object>(cells);
                foreach (var st in thenSteps) allCells.AddRange(st.Arr("cells") ?? new List<object>());
                spec["cells"] = allCells;
                res = JobBuilder.Build(baseJob, spec, IsKnownFunction, Library.ObservedArity, DocumentedSignature, Cfg.DefaultModel);
                // a retrained cell outside the paste block keeps its old pattern in the build when its formula is the same;
                // the paste cannot carry that pattern, so the cell is pasted untrained (Vision Suite trains it again)
                foreach (var a in retrained)
                {
                    var rc = res.Sheet.Get(a);
                    if (rc != null && JobBuilder.HoldsTrainedData(rc) && Json.Write(rc.State) == Json.Write(baseSheet.Get(a).State)) rc.State = null;
                }
            }
            var sheet = res.Sheet;
            // for the application plan: the design hash (the same in the dry run, the preview and the build) and what the design holds
            var designHash = DesignHashOf(sheet, cells, thenSteps);
            var facts = Plans.DesignFacts(sheet, designArgs.Obj("layout"));
            var evidence = ImportEvidence(args.Bool("dry_run"), designHash, res.Issues, facts);
            evidence["job"] = Path.GetFileNameWithoutExtension(output);   // the plan follows one job; another job's import is only recorded
            // What gets pasted first: the design's own cells (a 'then' step may later change some of them).
            var firstPass = blank ? JobBuilder.BuildBlank(Json.Obj("cells", cells), null, null).Sheet : sheet;
            var block = firstPass.Cells.Where(c => CellAddr.InRange(c.Address, range)).ToList();
            var extras = extraAddrs.Select(a => firstPass.Get(a)).Where(c => c != null).ToList();
            // an edit of the open job: the listed cells in rectangles, each one paste (the largest is the block, the others
            // follow it), the job's unchanged cells inside pasted as they are; cells holding trained data and A0 stay out
            var editBlocks = new List<int[]>();
            int unchanged = 0;
            if (autoBlocks && !blank)
            {
                var listed = cells.OfType<JsonObject>().Select(c => CellAddr.Normalize(c.Str("cell"))).ToList();
                var listedSet = new HashSet<string>(listed, StringComparer.OrdinalIgnoreCase);
                // a cell only a 'then' step sets (a training switch) is set there, with its image, never earlier by a block;
                // a control the user sets (a threshold, a ticked box, a dragged region) is never pasted back from the file,
                // where its value may be older than in the open job
                var thenOnly = thenSteps.SelectMany(st => (st.Arr("cells") ?? new List<object>()).OfType<JsonObject>())
                                        .Select(c => CellAddr.Normalize(c.Str("cell"))).Where(a => !listedSet.Contains(a));
                var keepOut = baseSheet.Cells.Where(c => !listedSet.Contains(c.Address) && (JobBuilder.HoldsTrainedData(c) || VisionSuiteImport.IsControl(c)))
                                       .Select(c => c.Address).Concat(thenOnly).Concat(new[] { "A0" }).ToList();
                editBlocks = VisionSuiteImport.EditBlocks(listed, keepOut);
                if (editBlocks.Count > 0)
                {
                    var m = editBlocks[0];
                    c0 = m[0]; r0 = m[1]; c1 = m[2]; r1 = m[3];
                    range = CellAddr.Format(c0, r0) + ":" + CellAddr.Format(c1, r1);
                    block = firstPass.Cells.Where(c => CellAddr.InRange(c.Address, range)).ToList();
                    extras = editBlocks.Skip(1).SelectMany(b => firstPass.Cells.Where(c => c.Col >= b[0] && c.Col <= b[2] && c.Row >= b[1] && c.Row <= b[3]))
                                       .GroupBy(c => c.Address).Select(g => g.First()).ToList();
                    extraAddrs = extras.Select(c => c.Address).ToList();
                    unchanged = block.Concat(extras).Count(c => !listedSet.Contains(c.Address));
                }
            }
            var badState = block.Concat(extras).Where(JobBuilder.HoldsTrainedData).Select(c => c.Address).ToList();
            if (badState.Count > 0) throw new ToolException("These cells would be pasted with trained or labelled data in their state, which a paste cannot carry (patterns, samples, labels, models): " +
                                                            string.Join(", ", badState.ToArray()) + ". Leave them out of the design, or give them no 'state' so they are trained in Vision Suite.");
            var errors = res.Issues.Where(i => i.Severity == "error").ToList();
            var warnings = res.Issues.Where(i => i.Severity == "warning").ToList();
            var chunks = VisionSuiteImport.SplitIntoChunks(block, c0, r0, c1, r1);
            // Edge AI tool cells are pasted one by one after the block (Vision Suite creates the tool while it pastes)
            var singles = VisionSuiteImport.SinglesOf(block.Concat(extras));

            var sb = new StringBuilder();
            sb.AppendLine(blank ? "Start: a new blank job (only A0 = AcquireImage), every tool placed by this design." : patchOpen ? "Edit: only the listed cells of the job open in Vision Suite (" + Cfg.Display(baseJob) + ")." : "Base job: " + Cfg.Display(baseJob));
            foreach (var n in layoutNotes) sb.AppendLine(n);
            if (args.Has("frame")) sb.AppendLine("Image: filmstrip frame " + args.Str("frame") + " is shown before pasting (training image).");
            foreach (var st in thenSteps) sb.AppendLine("Then: " + (st.Str("note") ?? "step") + " (" + (st.Arr("cells") ?? new List<object>()).Count + " cell(s)" +
                                                        (st.Has("image") ? ", then image " + Path.GetFileName(st.Str("image")) : st.Has("frame") ? ", then frame " + st.Str("frame") : "") + ")");
            if (editBlocks.Count > 0)
                sb.AppendLine("Paste: the " + cells.Count + " listed cell(s) in " + editBlocks.Count + " block(s), one paste each: " +
                              string.Join(", ", editBlocks.Take(12).Select(b => CellAddr.Format(b[0], b[1]) + ":" + CellAddr.Format(b[2], b[3])).ToArray()) +
                              (editBlocks.Count > 12 ? " ..." : "") + " on sheet \"" + sheetName + "\"" +
                              (unchanged > 0 ? "; " + unchanged + " unchanged cell(s) of the job between them are pasted as they are" : "") + ".");
            else
                sb.AppendLine("Paste block: " + range + " on sheet \"" + sheetName + "\" — " + block.Count + " cells written, the rest of the block cleared (" +
                              baseSheet.Cells.Count(c => CellAddr.InRange(c.Address, range)) + " base cells in the block replaced)" +
                              (extras.Count > 0 ? "; plus single cells " + string.Join(", ", extras.Select(c => c.Address).ToArray()) : "") + ".");
            var bandReason = VisionSuiteImport.BandReason(block);
            sb.AppendLine("Pasted in " + chunks.Count + " part(s) of at most " + (VisionSuiteImport.ChunkBytesFor(block) / 1000) + " KB each (" +
                          (chunks.Sum(k => (long)Json.Write(k.Value).Length) / 1024) + " KB in total" + (bandReason.Length > 0 ? "; " + bandReason : "") + ")" +
                          (editBlocks.Count > 1 ? ", then the other " + (editBlocks.Count - 1) + " block(s), one paste each" : "") +
                          (singles.Count > 0 ? ", then the Edge AI tool cell(s) " + string.Join(", ", singles.Select(s => s.Key).ToArray()) + " one by one, " +
                                               (VisionSuiteImport.SingleWaitMs / 1000) + " s apart" : "") + ".");
            List<string> failOn;
            var statusCell = JobStatusCell(args, designArgs, sheet, baseSheet, noSave, out failOn);
            if (statusCell != null) sb.AppendLine("Job Pass/Fail cell: " + statusCell.Address + (statusCell.Name.Length > 0 ? " (" + statusCell.Name + ")" : "") + ", failing on " + string.Join(", ", failOn.ToArray()) + " (Sensor > Job Status Settings, before the save).");
            var customView = CustomViewOf(args);
            if (customView != null) sb.AppendLine("Custom view: '" + customView.Str("name") + "' " + customView.Str("range") + (customView.Bool("show_image") ? ", over the image" : "") +
                                                  " (Sensor > Custom View Settings, before the save; the operator view on the HMI).");
            sb.AppendLine(noSave ? "Not saved: the change stays in the job open in Vision Suite (save: false)." : "Save as: " + Cfg.Display(output) + (newJobFolder != null ? "  (new job folder, created on the real build)" : ""));
            sb.AppendLine("Validation" + (string.IsNullOrEmpty(Cfg.DefaultModel) ? "" : " for an " + Cfg.DefaultModel) + ": " + errors.Count + " error(s), " + warnings.Count + " warning(s)");
            foreach (var i in errors.Concat(warnings).Take(60)) sb.AppendLine("  " + i);
            sb.AppendLine(DesignLine(designHash, facts));
            if (errors.Count > 0 && !args.Bool("allow_errors"))
            {
                var refused = ToolResult.Error(sb.AppendLine("Not imported because of validation errors (fix them or pass allow_errors=true).").ToString().TrimEnd());
                refused.Evidence = evidence;
                return refused;
            }
            if (args.Bool("dry_run"))
            {
                var dry = new ToolResult().Text(sb.AppendLine("DRY RUN — Vision Suite was not touched.").ToString().TrimEnd());
                dry.Evidence = evidence;
                return dry;
            }
            // the application plan: nothing is built before the user agreed the researched approach (an unsaved edit of
            // the open job is no build)
            if (!noSave)
            {
                var hold = Plans.BuildHold(Path.GetFileNameWithoutExtension(output));
                if (hold != null) throw new ToolException(hold);
            }
            if (newJobFolder != null)
            {
                Directory.CreateDirectory(newJobFolder);
                Cfg.JobFolder = newJobFolder;
                try { Cfg.Save(); } catch (Exception) { }
                Session.Note("folder", "New job folder " + Cfg.Display(newJobFolder));
            }

            // Live import
            string how;
            var editorDir = VisionSuiteBridge.ResolveEditorDir(Install, out how);
            if (editorDir == null) throw new ToolException("No In-Sight spreadsheet editor is installed.");
            // the paste is seen to land by a cell that shows text or a number (an image cell in B2 never seemed to land)
            // (an edit's blocks also hold unchanged cells, which show their text before the paste: a listed cell is looked at)
            var changed = new HashSet<string>(cells.OfType<JsonObject>().Select(c => CellAddr.Normalize(c.Str("cell"))), StringComparer.OrdinalIgnoreCase);
            var probe = editBlocks.Count > 0 ? VisionSuiteImport.LandProbe(block.Concat(extras).Where(c => changed.Contains(c.Address)))
                                             : VisionSuiteImport.LandProbe(block) ?? VisionSuiteImport.LandProbe(extras);
            var plan = new VisionSuiteImport.Plan
            {
                BaseJob = patchOpen ? null : baseJob,
                StartBlank = blank,
                Frame = args.Str("frame"),
                SaveAs = noSave ? null : output,
                Overwrite = overwrite,
                FirstCell = probe == null ? null : probe.Address,
                EditorDir = editorDir,
                BlockCells = block.Concat(extras).ToList(),
                JobStatusCell = statusCell,
                JobStatusFailOn = failOn,
                CustomView = customView
            };
            plan.Chunks.AddRange(chunks);
            if (editBlocks.Count > 0)
            {
                // the edit's other rectangles, one paste each (in row bands when large), after the largest
                foreach (var b in editBlocks.Skip(1))
                    plan.Extras.AddRange(VisionSuiteImport.SplitIntoChunks(firstPass.Cells.Where(c => c.Col >= b[0] && c.Col <= b[2] && c.Row >= b[1] && c.Row <= b[3]).ToList(),
                                                                           b[0], b[1], b[2], b[3]));
            }
            else
                foreach (var x in extras.Where(c => !VisionSuiteImport.HoldOut(c)))
                    plan.Extras.Add(new KeyValuePair<string, JsonObject>(x.Address, VisionSuiteBridge.BuildCopyBuffer(new List<Cell> { x }, x.Address)));
            plan.Singles.AddRange(singles);
            // the saved file is checked for every cell of the design before the build's checks: missing ones are pasted again
            var finalCells = FinalCells(sheet, range, extraAddrs, thenSteps);
            plan.Missing = saved => MissingCells(saved, sheetName, finalCells);
            foreach (var st in thenSteps)
            {
                var stepSheet = JobBuilder.BuildBlank(Json.Obj("cells", st.Arr("cells") ?? new List<object>()), null, null).Sheet;
                var parts = stepSheet.Cells.Where(c => c.Address != "A0")
                    .Select(c => new KeyValuePair<string, JsonObject>(c.Address, VisionSuiteBridge.BuildCopyBuffer(new List<Cell> { c }, c.Address))).ToList();
                plan.Then.Add(new VisionSuiteImport.ThenStep { Note = st.Str("note") ?? "step", Cells = parts, WaitMs = Json.AsInt(st["wait_ms"] ?? 1500, 1500),
                                                               Frame = st.Str("frame"), ImagePath = st.Has("image") ? ResolveInProject(st.Str("image")) : null });
            }
            if (args.Has("image")) plan.ImagePath = ResolveInProject(args.Str("image"));
            var verify = args.Obj("verify");
            plan.CheckPath = VisionSuiteImport.CheckCopyPath(output);
            if (verify != null)
                plan.Verify = (saved, say) =>
                {
                    var why = VerifyJob(saved, sheetName, plan.ImagePath, verify, say);
                    evidence["verify"] = why == null ? "passed" : "failed";
                    return why;
                };
            plan.DiscardCurrent = args.Has("backup_current") && !args.Bool("backup_current");
            plan.FindJobFile = FindJobFile;
            // an edit of the open job replaces nothing (its unsaved work stays in it and is saved with the edit): no backup
            // check, which would cost a save of its own. The backup is named after the open job when it is made (in the
            // background task: nothing here waits on Vision Suite, so the task id comes back in time)
            if (!plan.DiscardCurrent && !patchOpen)
                plan.BackupPath = Path.Combine(Path.GetDirectoryName(output), "Claude-Backups", "job_backup_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".jobx");
            // keep the full design even if the build stops half way (a later small patch then merges into it)
            // (the job on disk is still the last build until this one saves, so its design hash stays)
            if (!patchOpen && !output.Contains("\\Claude-Runs\\"))
            {
                try { JobPackage.SaveDesign(output, designArgs, File.Exists(output) ? JobPackage.BuiltDesign(output) : null); }
                catch (Exception ex) { Log.Write("Could not save the design: " + ex.Message); }
            }
            var baseForDesign = baseJob;
            // a build replaces the job open in Vision Suite: on a camera that is the job the line runs, so only on purpose
            string openTitle = null;
            try { openTitle = VisionSuiteImport.CurrentJobTitle(VisionSuiteUi.MainWindow()); } catch (Exception) { }
            if (!string.IsNullOrEmpty(openTitle) && openTitle.Contains("@") && !OnEmulator(openTitle) && !args.Bool("on_camera"))
                throw new ToolException("Vision Suite's spreadsheet editor is connected to " + DeviceOf(openTitle) + ", a camera: this build would replace the job on the camera. " +
                                        "Build on the emulator (close the camera's job tab in Vision Suite, then workspace_setup action='connect'), or, when the user asked to " +
                                        "load the job onto this camera, pass on_camera=true (it stops at the backup while the camera's own Save Job window opens: nothing is changed then).");
            return Tasks.Run("import_to_vision_suite", say =>
            {
                plan.OnStep = say;
                return RunImport(plan, sb, output, sheetName, sheet, range, extraAddrs, thenSteps, patchOpen, designArgs, baseForDesign, evidence);
            });
        }

        /// <summary>Saves the job open in Vision Suite (File > Save Job As) without pasting anything: the one save at the end of
        /// a series of unsaved edits.</summary>
        private ToolResult SaveOpenJob(JsonObject args)
        {
            var name = SaveAsArg(args.Str("save_as"), false, null);
            // a bare file name goes into the job folder (where a build that was not saved belongs), else as for any path
            bool bare = name.IndexOfAny(new[] { '\\', '/' }) < 0 && !Path.IsPathRooted(name);
            var output = Path.GetFullPath(bare && Cfg.JobFolder != null && Directory.Exists(Cfg.JobFolder) ? Path.Combine(Cfg.JobFolder, name) : Cfg.Resolve(name, false));
            if (!Cfg.IsInsideRoots(output)) throw new ToolException("save_as must be inside a workspace root: " + output);
            if (File.Exists(output) && !args.Bool("overwrite")) throw new ToolException("Already exists: " + Cfg.Display(output) + " (pass overwrite=true to save over it).");
            var status = args.Obj("job_status");
            int col, row;
            if (status != null && !CellAddr.TryParse(status.Str("cell"), out col, out row))
                throw new ToolException("job_status.cell must be a cell address here (the open job's names are not known without its file): '" + status.Str("cell") + "'.");
            var view = CustomViewOf(args);
            if (args.Bool("dry_run"))
                return new ToolResult().Text("Save only: the job open in Vision Suite would be saved to " + Cfg.Display(output) + " (nothing pasted" + (status != null ? ", Job Pass/Fail cell " + status.Str("cell") : "") +
                                             (view != null ? ", custom view '" + view.Str("name") + "' " + view.Str("range") : "") + ").\nDRY RUN — Vision Suite was not touched.");
            return Tasks.Run("import_to_vision_suite", say =>
            {
                var main = VisionSuiteUi.MainWindow();
                VisionSuiteUi.ShowEditorTab(main);
                var notOffline = VisionSuiteUi.NotOfflineReason(VisionSuiteUi.Status());
                if (notOffline != null) throw new ToolException(notOffline);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                if (status != null) say(VisionSuiteImport.SetJobStatus(main, CellAddr.Normalize(status.Str("cell")), null, FailOnOf(status)));
                if (view != null) say(VisionSuiteImport.ApplyCustomView(main, view));
                VisionSuiteImport.SaveJobAs(main, output, true, say);
                var savedViews = view == null ? null : SavedViewsLine(output);
                return new ToolResult().Text("Saved the open job (" + VisionSuiteImport.CurrentJobTitle(main) + ") to " + Cfg.Display(output) + " in " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0") + " s. Nothing was pasted." +
                                             (savedViews != null ? "\n" + savedViews : ""));
            });
        }

        private ToolResult RunImport(VisionSuiteImport.Plan plan, StringBuilder sb, string output, string sheetName, Sheet sheet, string range,
            List<string> extraAddrs, List<JsonObject> thenSteps, bool patchOpen, JsonObject designArgs, string baseJob, JsonObject evidence)
        {
            var log = new StringBuilder();
            try { VisionSuiteImport.Run(plan, log); }
            catch (ToolException ex)
            {
                sb.AppendLine().AppendLine("Steps:").Append(log);
                var stopped = ToolResult.Error(sb.AppendLine("STOPPED: " + ex.Message).ToString().TrimEnd());
                stopped.Evidence = evidence;
                return stopped;
            }
            sb.AppendLine().AppendLine("Steps:").Append(log);
            if (plan.SaveAs == null) return new ToolResult().Text(sb.AppendLine("Not saved: the change is in Vision Suite only. Save once at the end of the work.").ToString().TrimEnd());

            // Verify the file Vision Suite wrote
            var saved = JobArchive.Load(output);
            Sheet savedSheet;
            if (!saved.Sheets.TryGetValue(sheetName, out savedSheet)) throw new ToolException("Saved job has no sheet '" + sheetName + "'.");
            if (plan.CustomView != null)
            {
                var views = VisionSuiteImport.SavedCustomViews(saved.Manifest);
                var want = plan.CustomView.Str("range");
                sb.AppendLine(views.Any(v => v.IndexOf(" " + want, StringComparison.OrdinalIgnoreCase) >= 0)
                    ? "Custom view in the saved job: " + string.Join(", ", views.ToArray()) + "."
                    : "The saved job has no custom view on " + want + (views.Count > 0 ? " (it has " + string.Join(", ", views.ToArray()) + ")" : "") +
                      ": set it in Sensor > Custom View Settings (Add Custom View, pick the cells, Size To Contents, OK) and save.");
            }
            int ok = 0;
            var problems = new List<string>();
            var finalCells = FinalCells(sheet, range, extraAddrs, thenSteps);
            var savedCells = new Dictionary<string, Cell>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in savedSheet.Cells) if (!savedCells.ContainsKey(c.Address)) savedCells[c.Address] = c;
            var finalAddrs = new HashSet<string>(finalCells.Select(c => c.Address), StringComparer.OrdinalIgnoreCase);
            foreach (var want in finalCells)
            {
                Cell got;
                savedCells.TryGetValue(want.Address, out got);
                if (got == null) { if (want.Expression.Length > 0) problems.Add(want.Address + ": missing"); continue; }
                if (got.Expression != want.Expression) problems.Add(want.Address + ": expression is '" + Cell.Clip(got.Expression, 60) + "'");
                else if (Json.Write(got.Enable) != Json.Write(want.Enable)) problems.Add(want.Address + ": enable is " + Json.Write(got.Enable));
                else ok++;
            }
            var stray = savedSheet.Cells.Where(c => CellAddr.InRange(c.Address, range) && c.Expression.Length > 0 && !finalAddrs.Contains(c.Address)).Select(c => c.Address).ToList();
            if (stray.Count > 0) problems.Add("not cleared: " + string.Join(", ", stray.Take(20).ToArray()));
            var expectedErrors = Formula.ExpectedErrors(savedSheet);
            var cachedErrors = savedSheet.Cells.Where(c => c.IsError && !expectedErrors.Contains(c.Address)).ToList();
            sb.AppendLine();
            sb.AppendLine("Verification of the saved file: signature " + (saved.HasSignature ? "present (written by Vision Suite)" : "MISSING") +
                          "; " + ok + "/" + finalCells.Count + " cells match the design" + (problems.Count > 0 ? "; PROBLEMS: " + string.Join("; ", problems.Take(20).ToArray()) : "") + ".");
            if (cachedErrors.Count > 0)
            {
                sb.AppendLine("Cells showing #ERR on the image Vision Suite had loaded (" + cachedErrors.Count + "):");
                foreach (var g in cachedErrors.GroupBy(c => c.ErrorMessage ?? "error").Take(8))
                    sb.AppendLine("  " + g.Key + ": " + string.Join(", ", g.Select(c => c.Address).Take(15).ToArray()) + (g.Count() > 15 ? " …" : ""));
            }
            else sb.AppendLine("No " + (expectedErrors.Count > 0 ? "other " : "") + "cell shows #ERR on the image Vision Suite had loaded.");
            var licence = LicenceErrors(savedSheet);
            if (licence.Count > 0)
                sb.AppendLine("LICENCE: " + licence.Count + " cell(s) show 'Licenses not found' (" + string.Join(", ", licence.Take(12).Select(c => c.Address).ToArray()) + "): " + LicenceLostBuild);
            if (expectedErrors.Count > 0)
                sb.AppendLine("#ERR expected without a PLC/FTP/TCP partner on the PC (" + expectedErrors.Count + ": communications, Online-only and cells fed by them; " +
                              "check them on the camera): " + ErrorGroups(savedSheet.Cells.Where(c => expectedErrors.Contains(c.Address))));
            var kpis = NamedResults(savedSheet);
            if (kpis.Length > 0) sb.AppendLine("Named results on that image: " + kpis);
            var passStep = problems.Any() ? null : PassFailStep(savedSheet, designArgs, plan.JobStatusCell);
            var result = new ToolResult().Text(sb.ToString().TrimEnd());
            result.Evidence = evidence;
            // a build is a spreadsheet step: its picture is the sheet it wrote (runs and image steps show the picture instead)
            try { using (var bmp = VisionSuiteUi.Capture("sheet")) result.Image(VisionSuiteUi.ToPng(bmp, 1600), "image/png"); }
            catch (Exception) { }
            if (problems.Count > 0) result.IsError = true;
            // the design and the job package travel with the job; quick start now points at it
            try { if (!problems.Any()) { Cfg.DefaultJob = output; Cfg.Save(); } } catch (Exception) { }
            Session.Note(problems.Any() ? "error" : "built", (problems.Any() ? "Built with problems: " : "Built ") + Path.GetFileName(output) + " (" + ok + " cells" +
                         (cachedErrors.Count > 0 ? ", " + cachedErrors.Count + " #ERR" : "") + (expectedErrors.Count > 0 ? ", " + expectedErrors.Count + " comms #ERR expected on the PC" : "") + ")");
            // a check copy left by an earlier failed build is out of date now
            try { var chk = VisionSuiteImport.CheckCopyPath(output); if (!problems.Any() && File.Exists(chk)) File.Delete(chk); } catch (Exception) { }
            // scratch and diagnostic copies in Claude-Runs get no design or package of their own
            if (output.IndexOf("\\Claude-Runs\\", StringComparison.OrdinalIgnoreCase) >= 0) return result;
            try
            {
                // the design file keeps the hash of this build, so runs on the job name the design they ran on
                var built = problems.Any() ? null : evidence.Str("design");
                if (patchOpen) JobPackage.MergePatch(output, designArgs, baseJob, built);
                else JobPackage.SaveDesign(output, designArgs, built);
                JobPackage.ClearRuns(output);
                // no report here: it is written once, by document_job, when the job is final
                result.Text("Next: run the job on the training images while improving it (vision_suite_run_images images='train'), then once on the held-back test images (images='test') to measure it. " +
                            "Each run records results, speed and one screenshot per image; when the job is final, document_job writes the report once (clean_up=true removes the leftovers).");
            }
            catch (Exception ex) { result.Text("(Could not write the job package: " + ex.Message + ")"); }
            if (passStep != null) result.Text(passStep);
            return result;
        }

        /// <summary>The cell that decides the job: the design's pass result (layout results, pass: true), else a cell named
        /// Result_Pass or Job.Pass; null when there is none.</summary>
        private static Cell PassCellOf(Sheet sheet, JsonObject design)
        {
            Cell pass = null;
            var layout = design == null ? null : design.Obj("layout");
            var pr = layout == null ? null : (layout.Arr("results") ?? new List<object>()).OfType<JsonObject>().FirstOrDefault(r => r.Bool("pass"));
            if (pr != null && !string.IsNullOrEmpty(pr.Str("name")))
                pass = sheet.Cells.FirstOrDefault(x => string.Equals(x.Name, "Result_" + pr.Str("name"), StringComparison.OrdinalIgnoreCase));
            return pass ?? Formula.PassCell(sheet);
        }

        /// <summary>The check boxes of a design's job_status (fail_on), Vision Suite's own defaults when it names none.</summary>
        private static List<string> FailOnOf(JsonObject status)
        {
            var words = status == null ? null : status.Arr("fail_on");
            if (words == null) return VisionSuiteImport.JobStatusDefault.ToList();
            var list = words.Select(w => (Json.AsString(w) ?? "").Trim().ToLowerInvariant()).Distinct().ToList();
            var bad = list.Where(w => !VisionSuiteImport.JobStatusBoxes.Any(b => b.Key == w)).ToList();
            if (bad.Count > 0) throw new ToolException("job_status.fail_on takes err, lt0, eq0 and gt0, not " + string.Join(", ", bad.ToArray()) + ".");
            return list;
        }

        /// <summary>
        /// The Job Pass/Fail cell this build sets, or null when it leaves the setting alone. job_status names it (a cell's
        /// address or name), {leave: true} leaves it; without it the job's pass cell is set when the job has none: a blank build
        /// starts without one, and an edit keeps the one the user chose. An unsaved edit sets only what the design names.
        /// </summary>
        /// <summary>What custom views a saved job holds, as one line (null when it cannot be read).</summary>
        internal static string SavedViewsLine(string jobPath)
        {
            try
            {
                var views = VisionSuiteImport.SavedCustomViews(JobArchive.Load(jobPath).Manifest);
                return views.Count == 0 ? "The saved job has no custom view." : "Custom view in the saved job: " + string.Join(", ", views.ToArray()) + ".";
            }
            catch (Exception) { return null; }
        }

        /// <summary>The design's custom_view, checked: {range (a block like B20:I27), name, show_image, show_graphics}, or
        /// null when it has none.</summary>
        internal static JsonObject CustomViewOf(JsonObject args)
        {
            if (!args.Has("custom_view")) return null;
            var cv = args.Obj("custom_view");
            if (cv == null) throw new ToolException("custom_view must be an object: {range:'B20:I27', name:'Operator view', show_image:true, show_graphics:true}.");
            var range = (cv.Str("range") ?? "").Replace("$", "").Trim().ToUpperInvariant();
            var p = range.Split(':');
            int c0, r0, c1, r1;
            if (p.Length != 2 || !CellAddr.TryParse(p[0], out c0, out r0) || !CellAddr.TryParse(p[1], out c1, out r1) || c1 < c0 || r1 < r0)
                throw new ToolException("custom_view.range must be a block of cells like 'B20:I27', not '" + cv.Str("range") + "'.");
            var name = (cv.Str("name") ?? "Operator view").Trim();
            if (name.Length == 0 || name.Length > 60) throw new ToolException("custom_view.name must be 1 to 60 characters.");
            return Json.Obj("range", range, "name", name,
                            "show_image", !cv.Has("show_image") || cv.Bool("show_image"),
                            "show_graphics", !cv.Has("show_graphics") || cv.Bool("show_graphics"),
                            "show_by_default", !cv.Has("show_by_default") || cv.Bool("show_by_default"));
        }

        internal static Cell JobStatusCell(JsonObject args, JsonObject design, Sheet sheet, Sheet baseSheet, bool noSave, out List<string> failOn)
        {
            var status = args.Obj("job_status");
            failOn = FailOnOf(status);
            if (args.Has("job_status") && (status == null || status.Bool("leave"))) return null;
            var named = status == null ? null : status.Str("cell");
            if (!string.IsNullOrEmpty(named))
            {
                int col, row;
                var c = CellAddr.TryParse(named.Replace("$", ""), out col, out row) ? sheet.Get(CellAddr.Normalize(named.Replace("$", "")))
                                                                                   : sheet.Cells.FirstOrDefault(x => string.Equals(x.Name, named, StringComparison.OrdinalIgnoreCase));
                if (c == null) throw new ToolException("job_status.cell: the job has no cell '" + named + "' (an address or a cell's name, or '{Pass}' for a layout's result).");
                return c;
            }
            if (noSave) return null;
            var kept = (baseSheet.Root.Has("passFailCell") ? Json.AsString(baseSheet.Root["passFailCell"]) : null) ?? "";
            return kept.Length > 0 ? null : PassCellOf(sheet, design);
        }

        /// <summary>
        /// The step the user does by hand after a build: the Job Pass/Fail cell is a job setting a paste cannot set, and
        /// the build sets it (<see cref="VisionSuiteImport.SetJobStatus"/>); this names what is left when that did not
        /// happen: the cell the build was to set (<paramref name="wanted"/>), else the job's pass cell. Null when the saved
        /// job has that cell.
        /// </summary>
        private static string PassFailStep(Sheet sheet, JsonObject design, Cell wanted)
        {
            var pass = wanted ?? PassCellOf(sheet, design);
            var pf = (sheet.Root.Has("passFailCell") ? Json.AsString(sheet.Root["passFailCell"]) : null) ?? "";
            if (pass != null && string.Equals(pf.Replace("$", ""), pass.Address, StringComparison.OrdinalIgnoreCase)) return null;
            return "Next step for the user, by hand (the build could not set it): " +
                   (pass != null ? "set the Job Pass/Fail cell to " + pass.Address + " (" + pass.Name + ")" : "choose the cell that decides the job as the Job Pass/Fail cell") +
                   " " + Formula.PassFailWhere + ", then save the job." + (pf.Length > 0 ? " It is " + pf + " now." : "") +
                   " A rebuild from a blank job clears it, so do this after the last build.";
        }

        /// <summary>
        /// Checks the job Vision Suite has just saved (the build's one save) on the image it ran on: the image A0 ran on,
        /// #ERR cells (max_errors), a trained flag (trained_cell), expected named values (expect: {name: value or
        /// [min,max]}) and, for ring-shaped parts, found positions against rings detected locally in the same image.
        /// Returns null when everything agrees, otherwise the reason (the import then puts the job file back).
        /// </summary>
        private string VerifyJob(string saved, string sheetName, string expectedImage, JsonObject v, Action<string> log)
        {
            var a = JobArchive.Load(saved);
            Sheet sh;
            if (!a.Sheets.TryGetValue(sheetName, out sh)) sh = a.Sheets.Values.First();
            // a lost tool licence fails the tools whatever the design does, and the reasons below then mislead ("Error.",
            // "the pattern did not train", input argument errors in every find): name the cause first
            var licence = LicenceErrors(sh);
            if (licence.Count > 0)
                return licence.Count + " cell(s) show 'Licenses not found' (" + string.Join(", ", licence.Take(12).Select(c => c.Address).ToArray()) + "): " + LicenceLostBuild;
            var a0 = sh.Get("A0");
            var img = a0 != null && a0.Result is JsonObject ? ((JsonObject)a0.Result).Str("name") : null;
            if (string.IsNullOrEmpty(img)) return "could not tell which image Vision Suite had loaded (A0 has no image name).";
            if (expectedImage != null && !string.Equals(Path.GetFileName(img), Path.GetFileName(expectedImage), StringComparison.OrdinalIgnoreCase))
                return "Vision Suite had " + Path.GetFileName(img) + " loaded, not " + Path.GetFileName(expectedImage) + ".";
            var tc = v.Str("trained_cell");
            if (!string.IsNullOrEmpty(tc))
            {
                var t = sh.Get(tc.Replace("$", ""));
                if (t == null || Json.AsDouble(t.Result, 0) != 1) return "the pattern did not train (" + tc + " = " + (t == null ? "missing" : t.ResultSummary(20)) + ").";
            }
            if (v.Has("max_errors"))
            {
                // communications cells cannot reach a PLC/FTP/TCP partner (or run Online) on the PC: not counted
                var comms = Formula.ExpectedErrors(sh);
                if (comms.Count > 0) log("Not counted: " + comms.Count + " cell(s) with #ERR expected without a PLC/FTP/TCP partner on the PC - " +
                                         ErrorGroups(sh.Cells.Where(c => comms.Contains(c.Address))));
                var errs = sh.Cells.Where(c => c.IsError && !comms.Contains(c.Address)).ToList();
                if (errs.Count > Json.AsInt(v["max_errors"]))
                    return errs.Count + " cell(s) show #ERR on " + Path.GetFileName(img) + " (allowed " + Json.AsInt(v["max_errors"]) + "): " +
                           string.Join(", ", errs.Take(12).Select(c => c.Address + (c.ErrorMessage != null ? " (" + c.ErrorMessage + ")" : "")).ToArray()) + ".";
            }
            var expect = v.Obj("expect");
            if (expect != null)
                foreach (var kv in expect)
                {
                    var cell = sh.Cells.FirstOrDefault(c => string.Equals(c.Name, kv.Key, StringComparison.OrdinalIgnoreCase)) ?? sh.Get(kv.Key.Replace("$", ""));
                    if (cell == null) return "verify.expect names '" + kv.Key + "', which is not a cell name or address in the job.";
                    double got = Json.AsDouble(cell.Result, double.NaN);
                    var range = kv.Value as List<object>;
                    double lo = range != null ? Json.AsDouble(range[0]) : Json.AsDouble(kv.Value), hi = range != null ? Json.AsDouble(range[range.Count - 1]) : lo;
                    if (double.IsNaN(got) || got < lo || got > hi)
                        return kv.Key + " = " + cell.ResultSummary(20) + " on " + Path.GetFileName(img) + ", expected " + (lo == hi ? lo.ToString(System.Globalization.CultureInfo.InvariantCulture) : lo + " to " + hi) + ".";
                    log("Check: " + kv.Key + " = " + cell.ResultSummary(20) + " (expected " + (lo == hi ? lo.ToString(System.Globalization.CultureInfo.InvariantCulture) : lo + " to " + hi) + ")");
                }
            if (!v.Has("x_cells") || !v.Has("y_cells")) return null;
            var xs = CellAddr.Expand(v.Str("x_cells")); var ys = CellAddr.Expand(v.Str("y_cells"));
            var found = new List<double[]>();
            for (int i = 0; i < Math.Min(xs.Count, ys.Count); i++)
            {
                var cx = sh.Get(xs[i]); var cy = sh.Get(ys[i]);
                if (cx == null || cy == null || !(cx.Result is JsonNumber) || !(cy.Result is JsonNumber)) continue;
                found.Add(new[] { Json.AsDouble(cx.Result), Json.AsDouble(cy.Result) });
            }
            var imgPath = File.Exists(img) ? img : expectedImage;
            if (imgPath == null || !File.Exists(imgPath)) return "the loaded image file " + img + " is not accessible for the local check.";
            double r = v.Num("ring_radius", 87), maxOff = v.Num("max_offset", 20);
            var rings = ImageTools.FindRings(Gray(imgPath), r, v.Num("min_spacing", 180), v.Num("min_score", 0.3));
            var reg = v.Arr("region");
            double left = reg != null ? Json.AsDouble(reg[0]) : 0, top = reg != null ? Json.AsDouble(reg[1]) : 0;
            double right = reg != null ? Json.AsDouble(reg[2]) : 1e9, bottom = reg != null ? Json.AsDouble(reg[3]) : 1e9;
            // judge only the zone that matters: inside the region by 'band' (the job's edge band), else by one ring radius
            double band = v.Num("band", r);
            Func<double[], bool> inZone = q => q[0] >= left + band && q[0] <= right - band && q[1] >= top + band && q[1] <= bottom - band;
            var expected = rings.Where(inZone).ToList();
            found = found.Where(inZone).ToList();
            Func<double[], double[], double> d = (p, q) => Math.Sqrt((p[0] - q[0]) * (p[0] - q[0]) + (p[1] - q[1]) * (p[1] - q[1]));
            int good = found.Count(f => rings.Any(q => d(f, q) <= maxOff));
            int hit = expected.Count(q => found.Any(f => d(f, q) <= maxOff));
            double precision = found.Count == 0 ? 0 : (double)good / found.Count, recall = expected.Count == 0 ? 1 : (double)hit / expected.Count;
            log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Check on {0}: Vision Suite found {1} parts, {2} on a locally detected ring (within {3:0} px) = {4:0%}; {5} of {6} local rings found = {7:0%}.",
                Path.GetFileName(img), found.Count, good, maxOff, precision, hit, expected.Count, recall));
            if (precision < v.Num("min_precision", 0.9) || recall < v.Num("min_recall", 0.8))
            {
                var off = found.Where(f => !rings.Any(q => d(f, q) <= maxOff)).Take(5)
                    .Select(f => string.Format(System.Globalization.CultureInfo.InvariantCulture, "({0:0},{1:0})", f[0], f[1])).ToArray();
                return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "found positions do not match the cans: {0:0%} on a can (need {1:0%}), {2:0%} of cans found (need {3:0%}). Off-can examples: {4}.",
                    precision, v.Num("min_precision", 0.9), recall, v.Num("min_recall", 0.8), string.Join(" ", off));
            }
            return null;
        }

        /// <summary>The cells whose #ERR says the tool has no licence ("Licenses not found."), in row order. On the emulator the
        /// tool licence (PatMax RedLine, Filter) can be lost after some time or several builds (2026-10-20 and 21): those
        /// tools fail, every cell fed by them shows "Error in input arguments", whatever the design.</summary>
        internal static List<Cell> LicenceErrors(Sheet sh)
        {
            return sh.Cells.Where(c => c.IsError && LicenceRx.IsMatch(c.ErrorMessage ?? "")).OrderBy(c => c.Row).ThenBy(c => c.Col).ToList();
        }

        /// <summary>The cause and the way out when cells show "Licenses not found".</summary>
        internal const string LicenceLostBuild =
            "the emulator has lost its tool licence (it happens after some time or several builds), so these tools and every cell fed by them fail and the other " +
            "checks say nothing about the design. Restart the emulator (workspace_setup action='switch_emulator'), check that the CodeMeter key is plugged in " +
            "(CodeMeter Control Center lists it), then build again.";

        /// <summary>
        /// The save_as a build uses: as given, else for an edit of the open job (start_from 'open') base_job, the job's own
        /// file; ".jobx" is added when missing. A name with no file name in it is refused: an edit without save_as once saved
        /// the job as ".jobx" and its design as ".design.json" next to it (2026-10-21).
        /// </summary>
        internal static string SaveAsArg(string saveAs, bool patchOpen, string baseJob)
        {
            var outArg = (saveAs ?? (patchOpen ? baseJob : null) ?? "").Trim().Trim('"').Trim();
            if (!outArg.EndsWith(".jobx", StringComparison.OrdinalIgnoreCase)) outArg += ".jobx";
            int cut = Math.Max(outArg.LastIndexOf('\\'), outArg.LastIndexOf('/'));
            if (outArg.Substring(cut + 1, outArg.Length - cut - 1 - ".jobx".Length).Trim().Length == 0)
                throw new ToolException(string.IsNullOrWhiteSpace(saveAs)
                    ? "save_as is required: the job's file name, e.g. 'Cap-Check.jobx' (start_from 'open' saves over base_job when save_as is left out)."
                    : "save_as '" + saveAs + "' has no file name: give one, e.g. 'Cap-Check.jobx'.");
            return outArg;
        }

        /// <summary>The design's cells as the finished job holds them: the paste block, the single cells outside it and the
        /// cells of the 'then' steps (at their last value).</summary>
        private static List<Cell> FinalCells(Sheet sheet, string range, List<string> extraAddrs, List<JsonObject> thenSteps)
        {
            var thenAddrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var x in thenSteps.SelectMany(st => (st.Arr("cells") ?? new List<object>()).OfType<JsonObject>()))
            {
                int col, row;
                if (CellAddr.TryParse(x.Str("cell"), out col, out row)) thenAddrs.Add(CellAddr.Format(col, row));
            }
            return sheet.Cells.Where(c => CellAddr.InRange(c.Address, range) || extraAddrs.Contains(c.Address) || thenAddrs.Contains(c.Address)).ToList();
        }

        /// <summary>The cells of the design a saved job lacks: a formula or text where the saved cell is absent or empty. The
        /// build pastes them again (a row band lost while Vision Suite was still busy creating an Edge AI tool).</summary>
        private static List<Cell> MissingCells(string savedFile, string sheetName, List<Cell> finalCells)
        {
            var archive = JobArchive.Load(savedFile);
            Sheet sh;
            if (!archive.Sheets.TryGetValue(sheetName, out sh)) return new List<Cell>();
            var have = new HashSet<string>(sh.Cells.Where(c => c.Expression.Length > 0).Select(c => c.Address), StringComparer.OrdinalIgnoreCase);
            return finalCells.Where(c => c.Expression.Length > 0 && !have.Contains(c.Address)).ToList();
        }

        /// <summary>#ERR cells grouped by message, e.g. "Discrete output functions cannot run offline.: Y67, Y68; Error.: B39".</summary>
        private static string ErrorGroups(IEnumerable<Cell> cells)
        {
            return string.Join("; ", cells.OrderBy(c => c.Row).ThenBy(c => c.Col).GroupBy(c => c.ErrorMessage ?? "error").Take(8)
                .Select(g => g.Key + ": " + string.Join(", ", g.Select(c => c.Address).Take(15).ToArray()) + (g.Count() > 15 ? " …" : "")).ToArray());
        }

        /// <summary>"Name=value" for every named, non-control cell — by convention Claude-built jobs name their
        /// results (Result.*) and timing (Speed.*) cells so every run can report them.</summary>
        private static Dictionary<string, string> NamedResultValues(Sheet sheet)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in sheet.Cells.Where(c => c.Name.Length > 0 && !c.Name.StartsWith("Setting", StringComparison.OrdinalIgnoreCase)))
                d[c.Name] = c.Result is JsonNumber ? ((JsonNumber)c.Result).Raw : c.ResultSummary(40);
            return d;
        }

        private static string NamedResults(Sheet sheet)
        {
            return string.Join(", ", sheet.Cells
                .Where(c => c.Name.Length > 0 && !c.Name.StartsWith("Setting", StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Name + "=" + c.ResultSummary(24)).ToArray());
        }

        private static readonly Regex RetrainRx = new Regex(@"^\s*=?\s*(Train\w*|LatchImage)\s*\(", RegexOptions.IgnoreCase);

        /// <summary>
        /// Trained or labelled data (a PatMax pattern, a latched image, Edge AI samples, labels and model) lives in its
        /// cell's state, which a paste cannot carry: pasting over the cell deletes it. A design may only paste over such a
        /// cell of the job it changes when it puts a training function back (Train* or LatchImage: the cell then retrains);
        /// an Edge AI, ViDi EL or OneVision cell is never pasted over, cleared or re-pasted. Returns the refusal, or null
        /// (retrained cells are added to <paramref name="notes"/> and <paramref name="retrained"/>).
        /// </summary>
        private static string KeepTrainedData(JobArchive baseArchive, Sheet baseSheet, List<object> cells, List<JsonObject> thenSteps, string range,
                                              List<string> extraAddrs, List<string> notes, HashSet<string> retrained)
        {
            var main = cells.OfType<JsonObject>().ToList();
            var later = thenSteps.SelectMany(st => (st.Arr("cells") ?? new List<object>()).OfType<JsonObject>()).ToList();
            Func<JsonObject, string> addr = c => { int col, row; return CellAddr.TryParse(c.Str("cell"), out col, out row) ? CellAddr.Format(col, row) : ""; };
            var listed = new HashSet<string>(main.Select(addr), StringComparer.OrdinalIgnoreCase);
            var thenAddrs = new HashSet<string>(later.Select(addr), StringComparer.OrdinalIgnoreCase);
            // retrained: every cell the design pastes at that address is a training function
            var retrain = new HashSet<string>(main.Concat(later).Where(c => RetrainRx.IsMatch(c.Str("formula") ?? "")).Select(addr), StringComparer.OrdinalIgnoreCase);
            retrain.ExceptWith(main.Concat(later).Where(c => !RetrainRx.IsMatch(c.Str("formula") ?? "")).Select(addr));
            var refused = new List<string>();
            bool learned = false;
            foreach (var c in baseSheet.Cells)
            {
                bool touched = CellAddr.InRange(c.Address, range) || extraAddrs.Contains(c.Address) || thenAddrs.Contains(c.Address);
                if (!touched || !JobBuilder.HoldsTrainedData(c)) continue;
                bool isLearned = EdgeAiState.IsLearnedTool(c.Expression);
                if (!isLearned && retrain.Contains(c.Address)) { notes.Add("Cell " + c.Address + " is retrained: its old model is replaced."); retrained.Add(c.Address); continue; }
                learned |= isLearned;
                var how = listed.Contains(c.Address) ? "the design pastes over it" : thenAddrs.Contains(c.Address) ? "a 'then' step pastes over it" : "the paste block " + range + " clears it";
                refused.Add(c.Address + " holds " + EdgeAiState.Holds(c, baseArchive.FileData) + " (" + how + ")");
            }
            if (refused.Count == 0) return null;
            return "Refused: this design would change, clear or re-paste cells of " + Path.GetFileName(baseArchive.SourcePath) +
                   " that hold trained or labelled data. A paste cannot carry that data, so it would be deleted.\n- " + string.Join("\n- ", refused.ToArray()) + "\n" +
                   (learned ? "Change an Edge AI, ViDi EL or OneVision cell in Vision Suite's property sheet (its region on the General tab, its samples and labels on the Train tab), " +
                              "or put a new tool in an empty cell outside the paste. "
                            : "") +
                   "Leave these cells out of 'cells', 'range' and 'then'" + (learned ? "" : ", or put the training function back in the cell (it then retrains with its Train button or build trigger)") +
                   ". Nothing was changed.";
        }

        // ================================================================= evidence for the application plan

        /// <summary>The design hash: the cells a build pastes (the design's cells and its 'then' cells, never A0) as the
        /// built sheet holds them. The dry run, the preview and the build compute it the same way.</summary>
        private static string DesignHashOf(Sheet built, IEnumerable<object> cells, IEnumerable<JsonObject> thenSteps)
        {
            var addrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in cells.Concat(thenSteps.SelectMany(st => st.Arr("cells") ?? new List<object>())).OfType<JsonObject>())
            {
                int col, row;
                if (CellAddr.TryParse(c.Str("cell"), out col, out row)) addrs.Add(CellAddr.Format(col, row));
            }
            addrs.Remove("A0");
            return Plans.DesignHash(built.Cells.Where(c => addrs.Contains(c.Address)));
        }

        /// <summary>The block a build clears and pastes: 'range', else the cells' bounding box (start_from 'open': its
        /// first cell, as import_to_vision_suite does); null without cells.</summary>
        private static string PasteRange(JsonObject args, List<object> cells)
        {
            if (!string.IsNullOrEmpty(args.Str("range"))) return args.Str("range");
            var addrs = new List<int[]>();
            foreach (var o in cells.OfType<JsonObject>())
            {
                int c, r;
                if (CellAddr.TryParse(o.Str("cell"), out c, out r)) addrs.Add(new[] { c, r });
            }
            if (addrs.Count == 0) return null;
            if (args.Str("start_from") == "open") return CellAddr.Format(addrs[0][0], addrs[0][1]) + ":" + CellAddr.Format(addrs[0][0], addrs[0][1]);
            return CellAddr.Format(addrs.Min(a => a[0]), addrs.Min(a => a[1])) + ":" + CellAddr.Format(addrs.Max(a => a[0]), addrs.Max(a => a[1]));
        }

        private static readonly Regex SyntaxIssueRx = new Regex(@"^(Unmatched|Missing|Trailing comma|Reference \S+ is outside|Unterminated|Unexpected)", RegexOptions.CultureInvariant);

        /// <summary>Short codes for the validator's findings ("error:arity", "warning:empty_ref"), for the plan's ledger:
        /// what kind of problem, never the cell text.</summary>
        private static List<object> IssueCodes(IEnumerable<Issue> issues)
        {
            var codes = new List<string>();
            foreach (var i in issues.OrderBy(x => x.Severity == "error" ? 0 : 1))
            {
                var m = i.Message ?? "";
                var first = Regex.Match(m, @"^[A-Za-z]+").Value;
                string code =
                    m.IndexOf("argument(s)", StringComparison.Ordinal) >= 0 ? "arity" :
                    m.StartsWith("Function '", StringComparison.Ordinal) ? "unknown_function" :
                    m.StartsWith("References empty", StringComparison.Ordinal) ? "empty_ref" :
                    m.StartsWith("Cell references itself", StringComparison.Ordinal) ? "self_ref" :
                    m.StartsWith("Circular reference", StringComparison.Ordinal) ? "circular" :
                    m.IndexOf("is already used by", StringComparison.Ordinal) >= 0 ? "duplicate_name" :
                    m.StartsWith("Cell name", StringComparison.Ordinal) ? "cell_name" :
                    m.IndexOf("name before firmware", StringComparison.Ordinal) >= 0 ? "legacy_name" :
                    m.StartsWith("The Job Pass/Fail cell", StringComparison.Ordinal) || m.StartsWith("The result queue", StringComparison.Ordinal) ? "pass_cell" :
                    m.StartsWith("Job-timer", StringComparison.Ordinal) || m.StartsWith("GetJobTimeOut", StringComparison.Ordinal) || m.StartsWith("CountError", StringComparison.Ordinal) ? "paste_rule" :
                    SyntaxIssueRx.IsMatch(m) ? "syntax" :
                    Formula.CommsFunctions.Contains(first) || first.EndsWith("Buffer", StringComparison.Ordinal) ? "comms" : "other";
                var c = (i.Severity ?? "warning") + ":" + code;
                if (!codes.Contains(c)) codes.Add(c);
            }
            return codes.Cast<object>().ToList();
        }

        /// <summary>import_to_vision_suite's evidence: {kind, design, errors, warnings, codes, facts, verify}.</summary>
        private static JsonObject ImportEvidence(bool dryRun, string hash, List<Issue> issues, JsonObject facts)
        {
            return Json.Obj("kind", dryRun ? "dry_run" : "build", "design", hash,
                            "errors", issues.Count(i => i.Severity == "error"), "warnings", issues.Count(i => i.Severity == "warning"),
                            "codes", IssueCodes(issues), "facts", facts, "verify", "none");
        }

        /// <summary>"Design hash a41c09e2b7: 9 function(s) (FindPatMaxRedLine 1, ...); 4 result(s); 6 setting(s); every vision
        /// step timed; check Online on the camera: none."</summary>
        private static string DesignLine(string hash, JsonObject facts)
        {
            var fns = facts.Obj("functions") ?? new JsonObject();
            var untimed = (facts.Arr("untimed") ?? new List<object>()).Select(Json.AsString).ToList();
            var online = (facts.Arr("online_only") ?? new List<object>()).Select(Json.AsString).ToList();
            return "Design hash " + hash + ": " +
                   fns.Count + " function(s) (" + string.Join(", ", fns.Take(12).Select(kv => kv.Key + " " + Json.AsString(kv.Value)).ToArray()) + (fns.Count > 12 ? ", ..." : "") + "); " +
                   (facts.Arr("results") ?? new List<object>()).Count + " result(s); " + (facts.Arr("settings") ?? new List<object>()).Count + " setting(s); " +
                   (facts.Bool("timed") ? "every vision step timed" : "not timed: " + string.Join(", ", untimed.Take(4).ToArray())) + "; check Online on the camera: " +
                   (online.Count > 0 ? string.Join(", ", online.ToArray()) + " (camera checks go to project memory)" : "none") + ".";
        }
    }
}
