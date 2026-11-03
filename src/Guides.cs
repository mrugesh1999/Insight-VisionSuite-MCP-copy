using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace IsvsMcp
{
    /// <summary>Server instructions, guides, prompts and reference resources exposed over MCP.</summary>
    public static class Guides
    {
        /// <summary>Claude Code (the desktop app's Code tab) cuts server instructions at about 2,000 characters, so they stay
        /// under this: safety and the In-Sight rules first, the full method in read_guide 'workflow' and the tool descriptions.</summary>
        public const int InstructionsLimit = 1900;

        // \n line breaks (not a verbatim string) so the length does not depend on the file's line endings
        public const string ServerInstructions =
            "Cognex In-Sight Vision Suite on this PC (In-Sight 26.2): design, build, test and document spreadsheet jobs (.jobx) with the user.\n\n" +
            "SAFETY: never write, edit or sign a .jobx file: only Vision Suite saves jobs. Never upload or copy the customer's images: the image tools " +
            "read them on this PC. Keep backups: never pass backup_current=false unless the user said so. " +
            "Ask the user not to touch Vision Suite while a tool drives it.\n\n" +
            "START: quick_start only in a fresh session or for a new project. In its panel the user picks camera, project folder, " +
            "job and images: do not ask in the chat; point to it in one sentence and end your turn. Within the same project, " +
            "or without a panel, use workspace_setup (choose, ready, switch_emulator). For a new project, recommend Quick Start.\n\n" +
            "DASHBOARD: with a browser pane (Code tab), open the LIVE DASHBOARD url from quick_start/workspace_setup once per session. " +
            "STOPPED = the user's Stop: end your turn and report, never retry.\n\n" +
            "IN-SIGHT RULES (violations fail with 'WebException: NotFound'): only Cognex In-Sight functions, syntax from lookup_function; cell names " +
            "use letters, digits and _ only, unique; GetJobTimeOutElapsed/GetJobTimeOutRemaining is the whole formula, on single cells or comma lists (no ranges); " +
            "plot an If/Choose text result from its own cell; no circular references; A0 stays AcquireImage(); result text inside the image, top-left; " +
            "interactive regions and controls, not X/Y numbers; names Setting_*, Result_*, Speed_*; always report Speed_TotalMs.\n\n" +
            "ORDER: study and label the images, solve it locally (analyze_image), job_plan start; each result's Plan: " +
            "line names the next step (dry_run, bench_design to tune, preview_sheet, import start_from='blank' with verify, run 'train', 'test' once, document_job). " +
            "job_memory keeps the user's facts. Connector bugs: report_issue, never edit its source.\n\n" +
            "Full method, layout template and rules: read_guide.";

        /// <summary>The full working method that does not fit in the server instructions (read_guide 'workflow').</summary>
        public const string WorkflowGuide =
@"# Building a job with the connector

The full working method. The server instructions carry only the short version, because hosts cut long instructions.

## Start

- quick_start is for a fresh session or a new project only. Call it once at the beginning of a conversation. In the Claude desktop app (Code tab or chat) it opens the Quick Start panel, where the user checks the PC, picks the camera model, the project folder, a new or existing job and the test images, and prepares Vision Suite with one button.
- While the panel is open, do not ask for any of these in the chat, do not open pickers and do not run workspace_setup yourself: point to the panel in one sentence and end your turn. The panel tells you when the user is done. Then it becomes a live dashboard of your steps (every tool call streams into it).
- Within the same project never reopen Quick Start: another camera, job, image folder or a fresh emulator is a workspace_setup call (choose, ready, switch_emulator) from the user's words, and the dashboard follows.
- When the user moves on to a new project (another customer or project folder), recommend Quick Start: say in one sentence that a fresh session (or the Quick Start panel, if they prefer to stay) checks the PC and sets up the new project cleanly, and call quick_start when they agree. Guide the user this way when they seem unsure how to begin or switch.
- Without a panel, or when the user asks in the chat, use workspace_setup.
- The live dashboard is also a local page (its address is the LIVE DASHBOARD line of quick_start and workspace_setup, http://127.0.0.1:47800/ or the next free port). In the Code tab of the Claude desktop app, open it once per session in your built-in browser pane (preview_start with that url): it is the one place for the session's work. Every step streams in, the picture each step returned shows large with your title and note, and the user has a Stop button there. No other panel opens per step.
- Stop: the user's Stop button ends the Vision Suite operation running now at once (its work is aborted if it does not end at its next step), and your next call to the connector returns STOPPED (once). Then end your turn: say in a sentence or two what was done and what was not, and wait. Never retry or work around a stop; check Vision Suite (vision_suite_status) before the next build, because a dialog or a half-finished edit can be left.
- Spreadsheet cameras: IS2802, 3800, 3900, 6900 controller, 8900 and L38. Advantage cameras are EasyBuilder-only.
- quick_start also shows whether the Edge AI USB licence key is plugged in, and warns when a different connector version is installed than the one running: then the user quits the Claude desktop app from the tray and opens it again.

## Images

- The connector reads images on this PC. Never upload or copy the customer's images into a chat sandbox.
- Look with contact_sheet (many numbered thumbnails at once) and view_image (one image, with a title and a note saying what you check: it shows large in the live dashboard so the user follows your reasoning). Measure with analyze_image.
- The project's images are all the images in its folder and sub-folders. Split them with image_sets: 80 % training, 20 % held-back test by default, adapted to the tools and the data. Edge AI tools learn from the labelled training images (every class in both sets, enough training images per class); rules-based tools are tuned on the training images, and with a large set a smaller training subset that covers every class and variation is enough to develop on. The test set measures the finished job once. Label every image.
- A new job gets its own folder <project>\<Name>-Claude-<MMdd-HHmm>; images are never copied.

## Know the hardware and the tools

Check that the documentation is current.

- camera_reference <model>: sensor, pixel size, lens and FOV tables, lights, I/O wiring, protocols, Edge AI licensing, accessories. optics_calculator: lens, working distance, field of view, mm per pixel, pixels per feature.
- camera_reference spreadsheet-playbook: expert recipes per application type (presence, orientation, counting, gauging, defects, OCR and codes, colour, assembly), regions, image filters, fixturing and speed. camera_reference function-catalog: every In-Sight 26.2 function by category.
- Exact syntax: lookup_function, search_help, read_help (the installed 26.2 help). Proven use: search_jobs over the user's own jobs.
- search_reference / read_reference: the user's own manuals, datasheets, catalogues and wiring guides (newest version first). For anything that may have changed, cross-check the latest documents on cognex.com and support.cognex.com.
- Rules first: a locator, edge and defect tools and a measurement make the most robust jobs. Do not reach for PatMax and a histogram every time: for each sub-problem compare the families of the function catalog (edge tools: FindLine, FindCircle, Caliper and InspectEdge calipers, edge pairs; blobs: DetectBlobs; image filters: Filter median or morphology; geometry: LineToLine, PointToLine; PatMax; histograms; Edge AI) on the images. Edge AI tools (EdgeAIClassify, EdgeAISegment, EdgeAIAnomalyDetect, EdgeAIRead) join as a hybrid, in a small region fixtured to the locator, only where the variation is too high for rules, for anomalies or to segment scratches, and the time they add is measured. In the PC emulator they need the USB licence key (quick_start shows whether it is plugged in). Without it they show errors: say so and offer a rule-based design.

## Building a job, in this order

1. Study the images and the application (requirements, speed budget, camera).
2. Solve it locally first with analyze_image, so every region and threshold has a reason. The job itself may only use Cognex In-Sight functions.
3. Label every image (image_sets labels) and confirm the labels with the user, then job_plan start with the user's goal: it picks the application graph and writes a starter design. From here each result's Plan: line names the next step (below). The first is the approach: per sub-problem, measure 2 or more tools from 2 or more families on the images (analyze_image; the starter's way is one candidate, not the answer), record it with job_plan complete approach=[{problem, candidates:[{tool, evidence}], choice, why}], explain it to the user in a few lines and end your turn. The user agrees it in the dashboard (Agree / Tweak / Comment) or in the chat; their dashboard answer comes with your next tool call (a DASHBOARD line). A Tweak means: revise, measure again and record it again. Nothing is built before the approach is agreed.
4. Design with the layout template (import_to_vision_suite 'layout'; read_guide 'design-files') using the right controls: interactive regions (type region / composite_region with add and subtract shapes; tools take the region cell) instead of X/Y numbers, a Show checkbox per region (automatic), a button to train each pattern, floats for scores, lists for named choices. Settings become Setting_*, results Result_*, timing Speed_*. Speed_TotalMs (total inspection time) is always reported: speed matters.
5. Wire the outputs (outputs block) by how the camera is wired, and only that: the I/O cable (reject valve, blower, PLC input card) is discrete (WriteDiscrete); a PLC over Ethernet (EtherNet/IP, PROFINET, SLMP, Modbus TCP) is plc (FormatOutputBuffer), not WriteDiscrete. Ask when it is not known, and what the line does (a blower that blows every part off until a good one comes wants a PASS line: an error keeps blowing). Keep the operator's controls few: only the settings someone will really change. Never put a password in the design. After the build, the user selects Result_Pass as the Job Pass/Fail cell.
6. dry_run=true, fix every error and warning. Then bench_design on the training images: it works the design out on this PC in seconds (see The bench, below). Tune here - thresholds with sweep, regions, the decision cells - until every labelled training image decides as labelled, with margin. preview_sheet and show it.
7. import_to_vision_suite start_from='blank', image=<a training image> (or frame=<filmstrip frame>), verify=... (one save, then the checks; the job file is put back if one fails). Two patterns that need different images train in the same build: then=[{press:'TrainTab', frame:'0096'}, {press:'TrainHinge', frame:'0041'}]. Long builds return a task id: call wait_for_task. An EdgeAIClassify cell is then trained with edge_ai_train (dry_run first): one class of the labelled training images at a time, then one save.
8. vision_suite_run_images images='train' to verify what the bench predicted (the result says how many images decided as predicted); the first run of a new tool configuration with record=true, so the bench replays Cognex's own results from then on. Between Vision Suite runs, tune on the bench, not by pasting edits; go back to Vision Suite with the finished change. images='test' once at the end. One job file, run in place: it steps through the Record/Playback filmstrip with its First/Next buttons, as a person does (the frames the user loaded are used when they match the set), and with the job's own CSV log (outputs.data storage 'local') it reads one line per image and saves nothing (without a log it reads the job's named result cells from the grid, also saving nothing) - no job copy per image, no Open Image per image, no re-opening the job. Keep the log in the job and untick its 'Log a line' box before the final save, instead of building a second job. Report PASS/FAIL per set and the inspection time.
9. When the job is final, prepare_delivery clears rows that only serve Claude's tests on the emulator (a TEST LOG of Output_Test* cells) and saves; the plan stays where it is. The report is written ONCE, when the job is final and every image has been run: document_job application={...} (customer requirements, findings, proposed camera, lens, light and working distance from optics_calculator, assessment) writes the job and application report as PDF and HTML in the Cognex style, design and .zip. The results are pictures, not tables: figures with the job's own measured marks on the test images (section 'Test results', a caption each), the test images in Vision Suite with descriptions={image: what it found}, then ONE Overall test results page whose results=[{title, text}] cards say honestly how the job did; how_it_works=['step in plain English', ...] for the How the job works page, maintenance and next steps, and the settings appendix always last; no spreadsheet pictures (the .jobx is the sheet). Builds and runs only record results; never write a report per iteration. Never invent customer facts: ask. Before it, look at the run screenshots: where the job's OK or NG is wrong (a pick on the wrong part, a missed defect), give reviewed={'<image>': 'NG: why'} so the report and the plan count it; descriptions={'<image>': 'what it found'} words the line under a picture. Tell the user where the PDF is and offer open_path.
10. At completion, clean up what the work left: document_job clean_up=true moves run and check copies, backups, screenshots no run refers to, designs of jobs that are gone and the playback folders to the Recycle Bin, and lists them. Put your own scratch files outside the project and remove them too.

## The bench (bench_design)

Vision Suite is the place to build, train and verify, not to try things: every paste and every filmstrip run takes seconds to minutes. The bench works the design out on this PC instead.

- What it works out: the decision layer exactly (math, logic, lookup, text, statistics, trigonometry, controls and their values, Region/Annulus/Circle/Point/Line/Fixture structures, PointToPoint and other geometry from numbers, the getters on them). Graphics only draw; timing and image latches are never run on the bench.
- What it benches is what gets pasted: the design is built as import_to_vision_suite builds it and gets the dry run's validation (argument counts against the documented signatures, communications codes, names), with the same design hash. Only In-Sight's operators work (+ - * /, = == <> != > < >= <=, ! && ||): % ^ & | << >> ~ are errors in the bench and in the build's validation, which names the function to use (Mod, Power, BitAnd, BitOr, Concatenate).
- Cognex's tools come from Vision Suite: one run of the built job with record=true saves a copy per image and keeps every cell's value, matched by content (the formula and everything it reads), so a moved row still matches. From then on the bench replays Cognex's numbers for every unchanged cell and works out only what changed. A changed tool, region or tool setting has no recording until the next record=true run.
- Without a recording the bench runs its own versions of the Cognex tools the user's jobs use most, with their In-Sight arguments: TrainPatMaxRedLine and FindPatMaxRedLine (a normalised-correlation template match trained on the design's training image, as the build trains it, over the angle range; positions are close to PatMax's, scores are its own and react differently to clutter and lighting), DetectBlobs and BoundingRectangle, FindLine (the region's arrow is its X axis) and FindCircle, Filter (every documented type: binarize, morphology, median, low and high pass, sharpen, stretch, gradients, fill holes, greyscale distance, median normalisation, optical density), ExtractHistogram and the Hist* getters, LineFromNPoints, CircleFromNPoints, LineToLine, LineToCircle, MidLineToMidLine and SegmentFromLines. Also Fixtures, SortBlobs (Sort By 4, distance from the fixture), GetPixelValue and, on colour images, ExtractColorHistogram with the Hist* getters' channel (0 R, 1 G, 2 B, 3 H, 4 S, 5 I). All of them are approximate: the result names the tools it ran and, where a recording exists, how close they came. A locator can also be stood in for (stand_ins): the ring finder (radius), the blob finder (threshold, dark, min_area) or positions measured with analyze_image ({""found"": [[x, y, angle, score]]}, per image or '*'). Edge AI, ID and OCR readers, InspectEdge, Caliper, bead and colour tools have no bench version: they are listed as Needs Vision Suite until a record=true run.
- Regions as In-Sight draws them: X, Y is the origin corner, angles turn clockwise on screen, a fixture moves and turns the shape (x = fx + X cos - Y sin, y = fy + X sin + Y cos). A Curve bends the region: its centre line, Width long, becomes an arc of Curve degrees with Height across it, the centre on the region's +Y side for a positive Curve; +/-360 is a full ring of centre-line radius Width / 2 pi (the user's ring cells are centred on their fixtures this way). EditRegion, EditCompositeRegion (Add and Subtract in list order) and EditPoint follow their fixture from their saved state; settings= can give an EditRegion {x, y, w, h, angle, curve} or an EditPoint {x, y}. FindLine in a bent region needs Vision Suite.
- Values kept between images run image after image in the order of the run, as the filmstrip plays them: Count, CountPassFail, Accumulate, ShiftRegister (GetValue 0 = this image, 1 = the previous one, and its statistics), ComputeStats, OneShot, Latch, ClockedSum, Maximum and Minimum (these three show the value before this image's), ClockedMax and ClockedMin (after the update, this image's included). Repeat and RepeatUntil run their range again per pass (Iterations + 1 passes; GetLoopCount from 0, GetLoopReset 1 in the first pass), and StoreData keeps each pass, newest at index 0. Each sweep combination keeps its own history; such cells are never replayed from a recording (Vision Suite's history is not the bench's). Order the images the way the line sees them when a result depends on the previous part.
- Events and communications as on the camera Online: $A$0 and Event(1) fire on every image, Event(35) before the first; discrete inputs, external events and Buttons fire where inputs= says ({""PartInPlace"": {""img_003"": 1}}). Output cells show what the camera would send per image, and nothing is sent: WriteDiscrete's lines, FormatOutputBuffer/CombineOutputBuffers fields as their types pack them (a fraction dropped by d, text cut by sN; WithErr 0 still sends the buffer when a value is #ERR, 1 makes it #ERR), WriteResultsBuffer's protocol and byte order, WriteImage and WriteData file names and folders, WriteDevice and WriteSerial strings with their terminator, the events SetEvent queues. ReadDiscrete, ReadUserDataBuffer (a list in its FormatInputBuffer's types, read with GetBufferData), ReadDevice and ReadSerial take inputs=. The emulator shows #ERR in these cells, so check them on the camera.
- settings={name: value} tries a value without changing the design; sweep={name: [values]} tries every combination (up to 3 settings, 60 runs) and names the values that decide every labelled image as labelled: take one from the middle of that range and record why (job_memory kind=decision). Then put it in the design and bench it again.
- The bench never runs the held-back test images, and its results never count as a run in the plan: they are predictions. Edge AI classifiers are still trained in Vision Suite (edge_ai_train); once trained, a record=true run lets the bench replay their classes and scores while the rules around them are tuned.
- Verify on Vision Suite when the design is finished: build it once, run the training images (the result compares them with the bench's prediction for that design), then the test images once. A real camera's timing and acquisition are checked on the camera.

## Verifying on a camera

- The emulator is where jobs are built, recorded and trained. A camera is where they are verified: its own acquisition (exposure, gain, the real light) and its own inspection times.
- workspace_setup action='connect' device='<the camera's name or IP address, as Vision Suite's Home page lists it>' connects the spreadsheet editor to the camera. Close the emulator's job tab first (the job stays on the PC).
- vision_suite_run_images then runs on the camera (results read from the grid as it runs) and says so: its inspection times are the camera's, and the plan holds them to the time budget. record=true is refused there: record on the emulator. Images the camera records can join the image sets (image_sets action='move').
- import_to_vision_suite refuses to build on a camera unless on_camera=true: that replaces the job the camera runs, so pass it only when the user asked to load the job onto that camera. edge_ai_train and prepare_delivery stay on the emulator.

## Application plans and memory

The application plan (job_plan) keeps these steps in order and checks each one from real tool results. Project memory (job_memory) keeps what the user said, in Claude-Memory.json in the project folder.

- Label every image (image_sets labels: forward / backward / none, good / bad, or the Edge AI class names; confirm proposed labels with the user), then call job_plan start with the user's words: the goal, the PASS/FAIL rule and the line rate. It routes the request to an application graph (or asks one question when the type is unclear) and writes a starter design.
- Follow the Plan: line at the end of each result. It names the step the plan is on, what passed or failed and what to do next. job_plan status shows the whole brief.
- Expect a calibration build for threshold types: the first training run is not counted as a refine; its Plan: line proposes the thresholds from the score gap between the labels.
- Never tune on the test set. The test set runs once, when the plan reaches it; a failed test goes back to the user, never into the refine loop.
- Remember only what the user said, with their own words (user_words). Record each value you set as a decision with param and why (job_memory remember kind=decision param=Setting_MinScore why=...). Open questions are kept too; the connector records attempts, thresholds that passed, test outcomes and camera checks itself.
- Simple first: a locator, edge and defect tools and a measurement make the most robust jobs; which ones is the researched approach the user agrees (job_plan complete approach=[...]), and the design check then asks for the agreed tools. Edge AI goes into a hybrid only where the variation is too high, for anomalies or to segment scratches, and its added time is measured.
- Event, register and timer logic (image sequences, previous against current result, counters, reject tracking, logging) comes from the add-on blocks (job_plan block) and camera_reference topic='events-registers' (one section per pattern, e.g. section='P06').

How the graphs work and how to add a type: read_guide 'application-graphs'.

## In-Sight rules

Vision Suite rejects a violation with 'WebException: NotFound'.

- Cell names use letters, digits and _ only (no dots) and are unique.
- GetJobTimeOutElapsed / GetJobTimeOutRemaining must be the whole formula and take single cells or comma lists (no ranges).
- A text result of If/Choose needs its own cell before it is plotted.
- ErrFree takes a cell or range, and a Get...() function reads its first argument from a cell: ErrFree(GetScore(...)) and GetClock(Now($A$0),...) are refused.
- No circular references.
- A0 stays AcquireImage().
- Result text goes inside the image at the top-left (PlotString font sizes are screen points: 24 for PASS/FAIL, 12 for details).

More in read_guide 'spreadsheet-primer'.

## Safety

- Only Vision Suite writes and signs .jobx files: never edit one any other way.
- Before the open job is replaced, the connector keeps a backup in Claude-Backups if it has changes that are not saved anywhere else. Never pass backup_current=false unless the user said so.
- Tell the user not to touch Vision Suite while a tool drives it.

## Issues

When a connector tool fails in a way that looks like a bug, call report_issue and carry on with a workaround. Do not try to find, clone or edit the connector's source code.
";

        /// <summary>The guides, as isvs://guide/{id} resources and through read_guide (for hosts that do not show resources):
        /// id, title, description, embedded docs file (null: <see cref="WorkflowGuide"/>).</summary>
        private static readonly string[][] GuideList =
        {
            new[] { "workflow", "Building a job: the workflow", "The full working method: start, images, hardware and reference sources, Edge AI, building a job step by step, In-Sight rules, safety and the report.", null },
            new[] { "design-files", "Design files and the layout template", "How to describe a job with the standard layout template (settings, steps, results, tables, {Name} references), verify it and reuse designs.", "design-files.md" },
            new[] { "application-graphs", "Application graphs", "How the application plans work: the shared steps, the checks, type overlays and starter fragments, the route index, add-on blocks and labels; how to add a type or a block.", "application-graphs.md" },
            new[] { "spreadsheet-primer", "In-Sight spreadsheet primer", "How In-Sight spreadsheet jobs are structured and the patterns used to build inspections.", "spreadsheet-primer.md" },
            new[] { "jobx-format", ".jobx / .cxdx file format", "On-disk layout of In-Sight Vision Suite job and snippet files as read by this connector.", "jobx-format.md" },
            new[] { "troubleshooting", "Troubleshooting", "Fixes for installing and starting the connector, controlling Vision Suite, the emulator and company networks.", "troubleshooting.md" }
        };

        /// <summary>Workflow notes that used to be in the server instructions, added to the tools they apply to: a tool's
        /// description reaches the model whole, long server instructions do not.</summary>
        private static readonly string[][] ToolNotes =
        {
            new[] { "import_to_vision_suite", "Before it: study the images and solve the inspection locally with analyze_image, so every region and threshold has a reason. " +
                    "Use the right controls: interactive regions (region / composite_region cells that the tools take) instead of X/Y numbers, a Train button per " +
                    "pattern, floats for scores, lists for named choices. Result text on the image: PlotString 24 for PASS/FAIL, 12 for details. Pass a " +
                    "training image as 'image'. The full order and the In-Sight rules: read_guide 'workflow'." },
            new[] { "image_sets", "Label every image (labels on create or move, or action 'label'), because the application plan checks the job's decisions against the labels." },
            new[] { "vision_suite_run_images", "In an application plan a training run is evaluated against the image labels, and its Plan: line says what to change. " +
                    "Run the test set once, when the plan reaches it; never tune on it: a failed test goes to the user." },
            new[] { "camera_reference", "Rules first: Edge AI tools (EdgeAIClassify, EdgeAISegment, EdgeAIAnomalyDetect, EdgeAIRead) join a rule-based job as a hybrid " +
                    "only where the variation is too high for rules, for anomalies or to segment scratches, with the time they add measured. The PC emulator needs the " +
                    "USB licence key for them (quick_start shows it): without it they show errors, so say so and offer a rule-based design. Exact syntax: " +
                    "lookup_function. Proven use: search_jobs." },
            new[] { "search_reference", "For anything that may have changed, cross-check the latest documents on cognex.com and support.cognex.com." },
            new[] { "document_job", "Fill application from what the user told you (requirements, findings, proposed camera, lens, light and working distance from " +
                    "optics_calculator, assessment). Never invent customer facts: ask. Tell the user where the PDF is and offer open_path." }
        };

        /// <summary>A guide's text by id, or null.</summary>
        public static string GuideText(string id)
        {
            var g = GuideList.FirstOrDefault(x => string.Equals(x[0], (id ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
            if (g == null) return null;
            return g[3] == null ? WorkflowGuide : Embedded(g[3]);
        }

        /// <summary>True for a guide whose text is in this file rather than an embedded docs page.</summary>
        public static bool GuideInCode(string id)
        {
            var g = GuideList.FirstOrDefault(x => string.Equals(x[0], (id ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
            return g != null && g[3] == null;
        }

        public static void Register(McpServer server, Toolbox tb)
        {
            if (ServerInstructions.Length > InstructionsLimit)
                Log.Write("server instructions are " + ServerInstructions.Length + " characters, over " + InstructionsLimit + ": Claude Code cuts them");
            foreach (var guide in GuideList)
            {
                var g = guide;
                server.Resources.Add(new ResourceDef
                {
                    Uri = "isvs://guide/" + g[0],
                    Name = g[1],
                    Description = g[2],
                    Read = () => GuideText(g[0])
                });
            }
            server.Tools.Add(new ToolDef
            {
                Name = "read_guide",
                Title = "Read a guide",
                Description = "The connector's guides as text (the isvs://guide/* resources, for hosts that do not show resources). 'workflow': the full " +
                              "working method (start, images, reference sources, Edge AI, building a job step by step, In-Sight rules, the report) - read it " +
                              "before building a job. 'design-files': the layout template. 'application-graphs': how the application plans (job_plan) " +
                              "are built and how to add a type. 'spreadsheet-primer': how In-Sight jobs are built. 'jobx-format': the job file format. " +
                              "'troubleshooting': install and Vision Suite problems. Without a name: the list. Reference cards (cameras, " +
                              "spreadsheet-playbook, function-catalog, events-registers) come from camera_reference.",
                InputSchema = S.Object(S.Props("name", S.Enum("The guide (default: the list).", GuideList.Select(g => g[0]).ToArray()))),
                Handler = ReadGuide
            });
            foreach (var note in ToolNotes)
            {
                var tool = server.Tools.FirstOrDefault(t => t.Name == note[0]);
                if (tool != null) tool.Description = tool.Description.TrimEnd() + " " + note[1];
            }

            foreach (var card in Reference.Cards)
            {
                var c = card;
                server.Resources.Add(new ResourceDef
                {
                    Uri = "isvs://reference/" + c.Id,
                    Name = c.Title,
                    Description = "Reference card: " + (c.Covers ?? c.Title),
                    Read = () => "# " + c.Title + "\n\n" + c.Text + (string.IsNullOrEmpty(c.Sources) ? "" : "\n\nSources: " + c.Sources)
                });
            }

            server.Prompts.Add(new PromptDef
            {
                Name = "quick_start",
                Title = "Quick start",
                Description = "Check this PC and get Vision Suite, the In-Sight 26.2 emulator and the project folder ready.",
                Render = a => "Open the Quick Start panel (quick_start). I will check the PC, choose the camera, project folder, job and images and prepare " +
                              "Vision Suite in the panel; wait for it to tell you I'm done."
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
                    "2. Study: camera_reference for the camera, contact_sheet over all images, view_image (with notes) on good and bad ones, analyze_image to measure parts, positions, brightness and variation. Split the images with image_sets (training and held-back test) and label every image.\n" +
                    "2b. job_plan start with the goal; follow the Plan: lines.\n" +
                    "3. Explain the strategy in plain language first (locate -> measure -> decide -> show -> report), with the Cognex functions you will use (spreadsheet-playbook, lookup_function each).\n" +
                    "4. Write the design with the layout template (interactive regions, Show checkboxes, Train buttons, results, speed), dry_run it, fix every issue, preview_sheet and show me.\n" +
                    "5. import_to_vision_suite from a blank job with a training image and a verify check; run images='train' while improving, then images='test' once.\n" +
                    "6. Report PASS/FAIL per set and the inspection time, and finish with the job and application report (document_job application={...}): tell me where the PDF is."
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

        private static ToolResult ReadGuide(JsonObject args)
        {
            var name = args.Str("name");
            if (string.IsNullOrWhiteSpace(name) || name.Trim() == "list")
                return new ToolResult().Text("Guides (read_guide name=...):\n" + string.Join("\n", GuideList.Select(g => "- " + g[0] + ": " + g[2]).ToArray()));
            var text = GuideText(name);
            if (text == null)
                throw new ToolException("No guide '" + name + "'. Guides: " + string.Join(", ", GuideList.Select(g => g[0]).ToArray()) +
                                        ". Reference cards (cameras, spreadsheet-playbook, function-catalog): camera_reference.");
            return new ToolResult().Text(text);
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
