# Troubleshooting

Start with the built-in check, in a chat or in a command prompt:

- In Claude, type **quick start**. You get a checklist of what is ready and what isn't, and buttons to fix it.
- Or run `"%LOCALAPPDATA%\Programs\insight-vision-suite-mcp\isvs-mcp.exe" --doctor` in a command prompt.

## Installing and starting

**Claude doesn't show the In-Sight tools, or the connector isn't listed.**
Quit the Claude desktop app completely: right-click the Claude icon in the system tray (next to the clock) and choose
Quit. Then open it again, open the **Code** tab and start a new session. Type `/mcp`: **insight-vision-suite** should
be listed and connected. If it isn't, run the setup again (`insight-vision-suite-setup.exe`, or `install.cmd` from the
zip) and read what it prints. If it says the Claude desktop app was not found, open the app once (it creates its
settings folder on first start), quit it from the tray and run the setup again.

**The setup warns about the older Claude Desktop extension, or the connector runs twice.**
Versions 1.0.x installed a Claude Desktop extension (`.mcpb`). The setup now adds the connector to the Claude desktop
app directly, so remove the extension: in Claude, *Settings > Extensions > In-Sight Vision Suite > Uninstall*. Then
quit the app from the tray and open it again.

**The installer says "The connector is running".**
Claude has the program open. Quit the Claude desktop app from the tray, close any Claude Code terminal, and run the
setup (or `install.cmd`) again.

**Windows or IT blocks the program, or it "is not allowed to run".**
Your company's security policy (AppLocker, Windows Defender Application Control, an antivirus) decides what may run.
Don't try to get around it: send IT the [IT guide](it-deployment.md). The usual fixes are allowing the program by its
signature (sign it with the company certificate) or by its SHA-256 checksum, which is published with every release.

**Vision Suite can't be controlled (clicks do nothing, controls "not found").**
Windows doesn't let a normal program drive one that runs as administrator. Start Vision Suite normally (not "Run as
administrator"), or run both Claude and Vision Suite the same way.

**The browser or the company network blocks the `.exe` download.**
Use the [Windows zip](https://github.com/fpresta0607/insight-vision-suite-mcp/releases/latest/download/insight-vision-suite-mcp-windows.zip)
instead. It holds the same program: unzip it and double-click `install.cmd`.

**GitHub is blocked on the company network.**
Download the files elsewhere, or have a colleague put the setup file or the zip on a company share or in Teams. Check
them against `SHA256SUMS.txt` from the release. The connector itself never uses the network.

**"Windows protected your PC" (SmartScreen), or the browser warns about the setup file.**
The program isn't code-signed. If the browser warns about the download, choose *Keep*. When Windows shows "Windows
protected your PC", choose *More info > Run anyway*. IT can sign the program with the company certificate and allow
it for everyone (see the [IT guide](it-deployment.md)). You can also build it yourself from the source (`build.ps1`,
which uses the C# compiler that ships with Windows).

**The Quick Start panel doesn't appear in the chat.**
The Claude desktop app shows it, in the **Code** tab and in chats. Claude Code in a terminal shows the same checklist
as text, and everything works the same way. If the desktop app shows only text, update the Claude desktop app.

## Vision Suite and the emulator

**"In-Sight Vision Suite is not installed", or the 26.2 editor or emulator is missing.**
Install In-Sight Vision Suite 3.1 or later and the In-Sight 26.2 package for Vision Suite (spreadsheet editor and
emulator) from cognex.com, then run the check again.

**"... cannot run spreadsheet jobs".**
Of the 2800 series only the IS2802 runs spreadsheet jobs; the other 2800 models and Advantage cameras are
EasyBuilder-only. Choose an IS2802, 3800, 3900, 6900 Controller, 8900 or L38 model; it should match the customer's
camera (the Quick Start panel suggests models whose sensor matches the image size).

**"An ... emulator is running, but the camera chosen is ..."**
Press **Switch to ... and prepare** in the Quick Start panel (or ask Claude to switch the emulator). It keeps a backup
of the open job if it has unsaved changes, stops the running emulator and starts the chosen model. To do it by hand:
save your job, then in Vision Suite open *Home*, click the gear (Settings), choose *Emulator*, press *Stop*, then run quick
start again.

On a camera's job tab, switching closes that tab (the job stays on the camera, nothing is backed up on the PC). If Vision
Suite asks whether to save the job on the camera, the question is yours: answer it and switch again.

**"The Vision Suite spreadsheet editor is not open" while the job tab is there.**
The editor's controls can only be read while its tab is in front. The connector brings the job tab forward itself when
it needs it, and a status check says *the Home page is in front of the job tab*. With several job tabs open it leaves the
choice to you: click the one to work on.

**The emulator started but the spreadsheet doesn't connect.**
Vision Suite takes a few seconds to list a new emulator. The connector waits up to 90 s and refreshes the device
list. If a Vision Suite message is open, answer it and run quick start again.

**Vision Suite is "Online".**
Editing needs Offline. Switch it in Vision Suite (*Sensor > Online/Offline*, or the Online button on the toolbar).

## Building and testing jobs

**"WebException: NotFound" from Vision Suite.**
Vision Suite rejected a cell; the size of the paste is never the cause. The usual culprits:

- a cell name with a dot
- `GetJobTimeOutElapsed` used with a range or inside arithmetic
- text from `If`/`Choose` passed straight into `PlotString`

See [spreadsheet-primer.md](spreadsheet-primer.md). The connector resets Vision Suite to a clean job, and nothing is
saved.

**"Vision Suite is busy with ... (task ...)".**
A long operation is still running. Claude collects it with `wait_for_task`. Don't touch Vision Suite until it
finishes.

**Claude Desktop stops waiting after about a minute.**
That's expected: long work keeps running in the background and Claude gets a task id to wait on. Ask Claude to keep
waiting.

**"Verification failed, the job was NOT saved".**
The job ran on the training image but a check failed: the pattern didn't train, a count was out of range, or a cell
showed #ERR. Ask Claude to look at the details. The job file was put back exactly as it was; the failed build is in
`Claude-Runs/<Job>__check.jobx` if you want to open it.

**"... cell(s) show 'Licenses not found'".**
The emulator has lost its tool licence (PatMax RedLine, Filter), which can happen after some time or several builds.
Every tool that needs it fails, and so does every cell fed by it, whatever the design. Restart the emulator (ask Claude
to switch the emulator, or press **Switch to ... and prepare** in Quick Start), check that the CodeMeter key is plugged
in, then build again.

**"Timed out waiting for Vision Suite to save ...".**
The build is still open in Vision Suite, complete but not saved. Ask Claude to save the open job (an edit with
`save_as` and no cells only saves), or use *File > Save Job As* in Vision Suite. The wait grows with the job's run time
and goes on while Vision Suite shows that it is saving.

**"The paste did not appear ... the paste was only slow to show (timing)".**
Vision Suite named no cell, the paste was tried twice, and each part of the design pasted fine on its own. Build again.
Large designs are pasted in row bands; a smaller `ISVS_MCP_PASTE_BYTES` (e.g. 15000) makes the bands smaller.

**"The emulator has lost its tool licence" during a run.**
After a while, or after several builds, the emulator can lose the licence for its vision tools: a Filter or PatMax
cell shows *Licenses not found*, every tool after it *Error in input arguments*, and every image fails in about 2 ms.
The run stops and records nothing, so these errors never count as results (nor as the test set's one run). Ask
Claude to restart the emulator (`workspace_setup` action `switch_emulator`, which backs up the open job and restarts
the same model too), open the job again and run the images again.

**"Error opening job" when opening a `.jobx`.**
The file was changed by something other than Vision Suite, so its signature no longer matches. Rebuild it from its
design: `Claude-Designs/<Job>.design.json`.

**The result text is at the wrong corner of the image.**
Your Vision Suite shows the image rotated 180°. Set the job's *Image shown rotated 180 deg in Vision Suite?* setting to
1.

**Screenshots are black or show the wrong part.**
A minimised Vision Suite window can't be captured, so the connector restores it without stealing focus. If the image
and the sheet overlap, *Change Split* (Shift+F7) on Vision Suite's image toolbar switches between side-by-side,
stacked and overlay views. Screenshots work in all three.

## Files and folders

**"... is outside the configured workspace folders".**
The connector only reads and writes inside the folders you chose. Pick the project folder in quick start (*Browse*):
it is added automatically. You can also edit `%APPDATA%\ISVS-MCP\config.json`.

**Where are the job report and package?**
In `Claude-Docs/<Job>/`, next to the job. Ask Claude to *open the job report* or *show the job package*, or use the
report button in the dashboard's top corner.

**How do I stop Claude in the middle of a build or run?**
Press **Stop** next to the running step in the dashboard (the chat panel or the browser pane). The Vision Suite step
ends at once and Claude's next step is refused, so Claude stops and tells you what was done. Stopping Claude's turn in
the chat alone does not end a Vision Suite operation that is already running in the connector.

**The dashboard in the browser pane says the connector is not answering.**
The Claude app restarted the connector. The page reconnects by itself when it is back (same address); the steps of the
old connector are gone. If it stays offline, ask Claude for the dashboard address again (another connector process may
have taken the port).

## Logs

The connector writes its own log, one file per day, kept for 14 days:
`%LOCALAPPDATA%\ISVS-MCP\logs\isvs-mcp-YYYYMMDD.log`. Problems Claude recorded with `report_issue` are in
`%LOCALAPPDATA%\ISVS-MCP\issues.md`.

With the Microsoft Store build of the Claude app the connector runs in the app's container, and Windows keeps what it
writes under `%LOCALAPPDATA%` in the app's own copy: open
`%LOCALAPPDATA%\Packages\Claude_<id>\LocalCache\Local\ISVS-MCP` in File Explorer (the plain path above does not exist
outside the app). That is also why the folders Vision Suite must open (Record/Playback) live in `%TEMP%\ISVS-MCP\playback`.

**"The Record/Playback folder dialog did not take ...\ISVS-MCP\playback\..." or "Path does not exist".**
Before 1.2.10 the connector loaded copies of the images from `%LOCALAPPDATA%\ISVS-MCP\playback`, which a Vision Suite
started from the Start menu cannot see (see above). Runs now load the images' own folder, and the few copies left
(images from several folders, or more than the filmstrip holds) are made in `%TEMP%`.

Look there first: the Claude desktop app may not keep a separate log for the connector. Both files are plain text and
can contain folder and job names, so read them before you share them.

Set the environment variable `ISVS_MCP_DEBUG=1` for extra screenshot diagnostics in the same log.
