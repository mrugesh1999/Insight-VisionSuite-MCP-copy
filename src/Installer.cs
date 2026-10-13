using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace IsvsMcp
{
    /// <summary>
    /// Per-user install, built into the program so it needs no administrator rights, no PowerShell and no installer
    /// framework: copies itself to %LOCALAPPDATA%\Programs\insight-vision-suite-mcp, adds itself to the Claude desktop
    /// app (claude_desktop_config.json, with a backup), which loads it into Code-tab sessions and chats, then checks the
    /// PC. Claude Code in a terminal (claude mcp add --scope user) is added on request (--claude-code-cli), or instead when
    /// the desktop app is not installed. Double-clicking the downloaded setup file runs <see cref="Setup"/>.
    /// </summary>
    public static class Installer
    {
        public const string ServerName = "insight-vision-suite";

        public static string TargetDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "insight-vision-suite-mcp"); }
        }

        public static string TargetExe { get { return Path.Combine(TargetDir, "isvs-mcp.exe"); } }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool DeleteFile(string path);

        /// <summary>Removes the "downloaded from the internet" mark of a file the user chose to install - what the
        /// Unblock box in the file's Properties does. Company policies (AppLocker, Defender, WDAC) still apply.</summary>
        private static void Unblock(string path)
        {
            if (File.Exists(path)) DeleteFile(path + ":Zone.Identifier");
        }

        /// <summary>The same settings build.ps1 writes next to the program: long paths (OneDrive project folders get deep).
        /// The setup download is the program alone, so the installer writes them when there is no file to copy.</summary>
        private const string AppConfig =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" +
            "<configuration>\r\n" +
            "  <startup>\r\n" +
            "    <supportedRuntime version=\"v4.0\" sku=\".NETFramework,Version=v4.6.2\" />\r\n" +
            "  </startup>\r\n" +
            "  <runtime>\r\n" +
            "    <AppContextSwitchOverrides value=\"Switch.System.IO.UseLegacyPathHandling=false;Switch.System.IO.BlockLongPaths=false\" />\r\n" +
            "  </runtime>\r\n" +
            "</configuration>\r\n";

        /// <summary>
        /// What a double-click on the downloaded setup file does (a console window instead of Claude's pipes): says what
        /// will happen, waits for Enter, installs, and keeps the window open until the result has been read.
        /// </summary>
        public static int Setup()
        {
            try { Console.Title = "In-Sight Vision Suite connector for Claude"; } catch (Exception) { }
            Console.WriteLine("In-Sight Vision Suite connector for Claude " + Toolbox.ServerVersion);
            Console.WriteLine();
            Console.WriteLine("This adds the connector to Claude Code in the Claude desktop app, for " + Environment.UserName + " only.");
            Console.WriteLine("No administrator rights are needed. The program goes to " + TargetDir + ".");
            var installed = InstalledVersion();
            if (installed != null)
                Console.WriteLine(installed == Toolbox.ServerVersion ? "Version " + installed + " is already installed: this repairs it."
                                                                     : "Version " + installed + " is installed: this updates it to " + Toolbox.ServerVersion + ".");
            Console.WriteLine();
            Console.Write("Press Enter to install, or close this window to cancel. ");
            if (Console.ReadLine() == null) return 1;   // no one to ask
            Console.WriteLine();
            int code;
            try { code = Install(new string[0]); }
            catch (Exception ex) { Console.WriteLine("The install stopped: " + ex.Message); code = 1; }
            Console.WriteLine();
            Console.Write("Press Enter to close this window. ");
            Console.ReadLine();
            return code;
        }

        /// <summary>Version of the installed copy, or null when there is none (or it does not answer).</summary>
        private static string InstalledVersion()
        {
            if (!File.Exists(TargetExe)) return null;
            string output;
            return Run(TargetExe, "--version", "quiet", out output) == 0 && output.Trim().Length > 0 ? output.Trim() : null;
        }

        public static int Install(string[] args)
        {
            bool register = !args.Contains("--no-register");
            bool cli = args.Contains("--claude-code-cli");
            var self = Assembly.GetExecutingAssembly().Location;
            Console.WriteLine("In-Sight Vision Suite connector for Claude " + Toolbox.ServerVersion + " - installing for " + Environment.UserName + " (no administrator rights needed)");
            Directory.CreateDirectory(TargetDir);
            // copies left by earlier updates (see below) can go once nothing runs them
            foreach (var old in Directory.GetFiles(TargetDir, "isvs-mcp.exe.old-*")) { try { File.Delete(old); } catch (Exception) { } }
            bool restartNeeded = false;
            if (!string.Equals(Path.GetFullPath(self), Path.GetFullPath(TargetExe), StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    try { File.Copy(self, TargetExe, true); }
                    catch (IOException)
                    {
                        // Claude has the connector open: a running program can be renamed, not overwritten. The running copy
                        // keeps serving the open chats; Claude uses the new one after a restart.
                        File.Move(TargetExe, TargetExe + ".old-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                        File.Copy(self, TargetExe, true);
                        restartNeeded = true;
                    }
                    if (File.Exists(self + ".config")) File.Copy(self + ".config", TargetExe + ".config", true);
                    else File.WriteAllText(TargetExe + ".config", AppConfig, new UTF8Encoding(false));
                }
                catch (IOException)
                {
                    Console.WriteLine("The connector is running (Claude has it open). Quit the Claude desktop app from the system tray");
                    Console.WriteLine("(right-click the Claude icon > Quit), close any Claude Code terminal, and run the setup again.");
                    return 1;
                }
                catch (UnauthorizedAccessException ex)
                {
                    Console.WriteLine("Windows did not allow writing " + TargetDir + ": " + ex.Message);
                    Console.WriteLine("Ask IT to allow this program (see docs/it-deployment.md), or install it in another folder you own.");
                    return 1;
                }
            }
            Unblock(TargetExe);
            Unblock(TargetExe + ".config");
            Console.WriteLine("Installed: " + TargetExe + (restartNeeded ? "  (Claude has the old version open until the Claude desktop app restarts)" : ""));

            bool desktop = false, terminal = false;
            if (register)
            {
                Console.WriteLine();
                desktop = RegisterDesktop(TargetExe, true);
                // the Code tab takes the desktop app's entry; a terminal entry is only for people who use the 'claude' command
                if (cli || !desktop) terminal = RegisterClaudeCode(TargetExe, true);
                WarnOldExtension();
            }
            else Console.WriteLine("Claude registration skipped (--no-register).");

            if (!args.Contains("--no-check"))
            {
                Console.WriteLine();
                Console.WriteLine("Checking this PC:");
                Doctor(TargetExe);
            }
            Console.WriteLine();
            if (desktop || !register)
            {
                Console.WriteLine("Done. Next:");
                Console.WriteLine("  1. Quit the Claude desktop app: right-click the Claude icon in the system tray (next to the clock) > Quit.");
                Console.WriteLine("     Then open it again.");
                Console.WriteLine("  2. Open the Code tab and start a session in your projects folder (for example Documents\\Accounts).");
                Console.WriteLine("  3. Type:  quick start");
            }
            else
            {
                Console.WriteLine("Almost done: install the Claude desktop app from https://claude.ai/download, open it once,");
                Console.WriteLine("then run this setup again. Claude Code works best in the desktop app's Code tab.");
                if (terminal) Console.WriteLine("Meanwhile Claude Code in a terminal has it: run 'claude' in your projects folder and type:  quick start");
            }
            return 0;
        }

        /// <summary>The PC check, as the checklist lines a person reads (the rest of quick_start's text is for Claude).</summary>
        private static void Doctor(string exe)
        {
            string output;
            Run(exe, "--doctor", "quiet", out output);
            var lines = output.Replace("\r", "").Split('\n')
                .Where(l => l.StartsWith("[OK]") || l.StartsWith("[WARN]") || l.StartsWith("[FAIL]") || l.StartsWith("[TODO]") || l.StartsWith("[INFO]"))
                .ToList();
            if (lines.Count == 0) { Console.WriteLine("  (no answer from the check; Quick Start in Claude checks the PC again)"); return; }
            foreach (var l in lines) Console.WriteLine("  " + l);
        }

        /// <summary>The Claude Desktop extension (.mcpb) of versions up to 1.0.1 starts the same connector a second time in
        /// chats; the desktop app's own entry replaces it.</summary>
        private static void WarnOldExtension()
        {
            foreach (var config in ClaudeDesktopConfigPaths())
            {
                try
                {
                    var ext = Path.Combine(Path.GetDirectoryName(config), "Claude Extensions");
                    if (!Directory.Exists(ext)) continue;
                    if (!Directory.GetDirectories(ext).Any(d => Path.GetFileName(d).IndexOf("insight-vision-suite", StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                    Console.WriteLine("Note: the older Claude Desktop extension of this connector is also installed. Remove it so Claude does not");
                    Console.WriteLine("      start the connector twice: Claude > Settings > Extensions > In-Sight Vision Suite > Uninstall.");
                    return;
                }
                catch (Exception) { }
            }
        }

        public static int Uninstall()
        {
            RegisterDesktop(null, false);
            RegisterClaudeCode(null, false);
            var self = Assembly.GetExecutingAssembly().Location;
            if (Directory.Exists(TargetDir))
            {
                if (Path.GetFullPath(self).StartsWith(Path.GetFullPath(TargetDir), StringComparison.OrdinalIgnoreCase))
                {
                    // a running program cannot delete itself: remove the folder a moment after this process ends
                    Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + TargetDir + "\"")
                    { CreateNoWindow = true, UseShellExecute = false });
                    Console.WriteLine("Removing " + TargetDir);
                }
                else
                {
                    try { Directory.Delete(TargetDir, true); Console.WriteLine("Removed " + TargetDir); }
                    catch (Exception ex) { Console.WriteLine("Could not delete " + TargetDir + " (quit Claude Desktop first): " + ex.Message); }
                }
            }
            Console.WriteLine("Your jobs, designs, reports and settings (%APPDATA%\\ISVS-MCP\\config.json) were not touched.");
            Console.WriteLine("If you also installed the older Claude Desktop extension (.mcpb), remove it in Claude: Settings > Extensions.");
            return 0;
        }

        // ------------------------------------------------------------------ Claude desktop app (Code tab and chats)

        /// <summary>claude_desktop_config.json of the standard and the Microsoft Store builds of the Claude desktop app. Its
        /// Code tab loads the servers listed there into every local session.</summary>
        public static List<string> ClaudeDesktopConfigPaths()
        {
            var list = new List<string>();
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            list.Add(Path.Combine(appData, "Claude", "claude_desktop_config.json"));
            try
            {
                var pk = Path.Combine(local, "Packages");
                if (Directory.Exists(pk))
                    foreach (var d in Directory.GetDirectories(pk, "Claude_*"))
                        list.Add(Path.Combine(d, "LocalCache", "Roaming", "Claude", "claude_desktop_config.json"));
            }
            catch (Exception) { }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Adds (or removes) the connector in the Claude desktop app's configuration; false when the app is not
        /// installed (its folder appears when it first runs).</summary>
        public static bool RegisterDesktop(string exe, bool add)
        {
            var paths = ClaudeDesktopConfigPaths().Where(p => Directory.Exists(Path.GetDirectoryName(p))).ToList();
            if (paths.Count == 0)
            {
                if (add) Console.WriteLine("Claude desktop app: not found on this PC - skipped.");
                return false;
            }
            foreach (var path in paths)
            {
                // the standard and Store locations can be the same file (a link): re-read each and only change what differs
                JsonObject root = new JsonObject();
                bool exists = File.Exists(path);
                if (exists)
                {
                    var text = File.ReadAllText(path, Encoding.UTF8);
                    if (text.Trim().Length > 0)
                    {
                        root = Json.Parse(text) as JsonObject;
                        if (root == null) { Console.WriteLine("Claude desktop app: skipped " + path + " (not a JSON object)."); continue; }
                    }
                }
                var servers = root.Obj("mcpServers");
                var current = servers == null ? null : servers.Obj(ServerName);
                if (add && current != null && string.Equals(current.Str("command"), exe, StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine("Claude desktop app: already set up (" + path + ").");
                    continue;
                }
                if (!add && current == null) continue;
                if (exists) Backup(path);
                if (servers == null) { servers = new JsonObject(); root["mcpServers"] = servers; }
                if (add) servers[ServerName] = Json.Obj("command", exe, "args", new List<object>());
                else servers.Remove(ServerName);
                File.WriteAllText(path, Json.Write(root, true), new UTF8Encoding(false));
                Console.WriteLine("Claude desktop app: " + (add ? "added" : "removed") + " '" + ServerName + "' (" + path + ", backup kept).");
            }
            return true;
        }

        private static void Backup(string path)
        {
            var b = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            for (int n = 2; File.Exists(b); n++) b = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + n;
            File.Copy(path, b);
        }

        // ------------------------------------------------------------------ Claude Code in a terminal

        private static string FindOnPath(params string[] names)
        {
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                if (dir.Trim().Length == 0) continue;
                foreach (var n in names)
                {
                    try { var p = Path.Combine(dir.Trim(), n); if (File.Exists(p)) return p; } catch (ArgumentException) { }
                }
            }
            return null;
        }

        public static bool RegisterClaudeCode(string exe, bool add)
        {
            var claude = FindOnPath("claude.exe", "claude.cmd");
            if (claude == null)
            {
                if (add) Console.WriteLine("Claude Code (terminal): the 'claude' command is not installed - skipped.");
                return false;
            }
            string ignored;
            Run("cmd.exe", "/c \"\"" + claude + "\" mcp remove --scope user " + ServerName + "\"", "quiet", out ignored);
            if (!add) { Console.WriteLine("Claude Code (terminal): removed '" + ServerName + "' (if it was set up)."); return true; }
            var code = Run("cmd.exe", "/c \"\"" + claude + "\" mcp add --scope user " + ServerName + " -- \"" + exe + "\"\"", null, out ignored);
            Console.WriteLine(code == 0 ? "Claude Code (terminal): added '" + ServerName + "' for all your projects."
                                        : "Claude Code (terminal): could not add it automatically. Run:  claude mcp add --scope user " + ServerName + " -- \"" + exe + "\"");
            return code == 0;
        }

        /// <summary>Runs a program, echoing its output (unless quiet), and returns its exit code.</summary>
        private static int Run(string file, string arguments, string quiet, out string output)
        {
            output = "";
            var psi = new ProcessStartInfo(file, arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            psi.EnvironmentVariables.Remove("CLAUDECODE");   // 'claude' refuses to run nested inside a Claude Code session
            try
            {
                using (var p = Process.Start(psi))
                {
                    var err = p.StandardError.ReadToEndAsync();
                    output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(180000);
                    if (quiet == null)
                    {
                        if (output.Trim().Length > 0) Console.WriteLine(output.TrimEnd());
                        if (err.Result.Trim().Length > 0) Console.WriteLine(err.Result.TrimEnd());
                    }
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                if (quiet == null) Console.WriteLine("Could not run " + file + ": " + ex.Message);
                return -1;
            }
        }
    }
}
