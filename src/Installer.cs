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
    /// framework: copies itself to %LOCALAPPDATA%\Programs\insight-vision-suite-mcp, adds itself to Claude Desktop
    /// (claude_desktop_config.json, with a backup) and Claude Code (claude mcp add --scope user), then checks the PC.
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

        public static int Install(string[] args)
        {
            bool register = !args.Contains("--no-register");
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
                }
                catch (IOException)
                {
                    Console.WriteLine("The connector is running (Claude has it open). Quit Claude Desktop from the system tray (right-click the Claude icon > Quit),");
                    Console.WriteLine("close Claude Code, and run the installer again.");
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
            Console.WriteLine("Installed: " + TargetExe + (restartNeeded ? "  (Claude had the old version open: it keeps running until Claude Desktop restarts)" : ""));

            if (register)
            {
                Console.WriteLine();
                RegisterDesktop(TargetExe, true);
                RegisterClaudeCode(TargetExe, true);
            }
            else Console.WriteLine("Claude registration skipped (--no-register).");

            if (!args.Contains("--no-check"))
            {
                Console.WriteLine();
                Console.WriteLine("Checking this PC:");
                Run(TargetExe, "--doctor", null);
            }
            Console.WriteLine();
            Console.WriteLine("Done. Next: quit Claude Desktop from the system tray and open it again, start a new chat and type:  quick start");
            return 0;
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
            Console.WriteLine("If you installed the Claude Desktop extension (.mcpb), remove it in Claude Desktop: Settings > Extensions.");
            return 0;
        }

        // ------------------------------------------------------------------ Claude Desktop

        /// <summary>claude_desktop_config.json of the standard and the Microsoft Store builds of Claude Desktop.</summary>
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

        public static void RegisterDesktop(string exe, bool add)
        {
            // only Claude Desktop installs that exist (their folder is created when Claude Desktop first runs)
            var paths = ClaudeDesktopConfigPaths().Where(p => Directory.Exists(Path.GetDirectoryName(p))).ToList();
            if (paths.Count == 0)
            {
                Console.WriteLine("Claude Desktop: not found (install it and start it once, then run this again) - skipped.");
                return;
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
                        if (root == null) { Console.WriteLine("Claude Desktop: skipped " + path + " (not a JSON object)."); continue; }
                    }
                }
                var servers = root.Obj("mcpServers");
                var current = servers == null ? null : servers.Obj(ServerName);
                if (add && current != null && string.Equals(current.Str("command"), exe, StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine("Claude Desktop: already set up (" + path + ").");
                    continue;
                }
                if (!add && current == null) continue;
                if (exists) Backup(path);
                if (servers == null) { servers = new JsonObject(); root["mcpServers"] = servers; }
                if (add) servers[ServerName] = Json.Obj("command", exe, "args", new List<object>());
                else servers.Remove(ServerName);
                File.WriteAllText(path, Json.Write(root, true), new UTF8Encoding(false));
                Console.WriteLine("Claude Desktop: " + (add ? "added" : "removed") + " '" + ServerName + "' (" + path + ", backup kept).");
            }
        }

        private static void Backup(string path)
        {
            var b = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            for (int n = 2; File.Exists(b); n++) b = path + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + n;
            File.Copy(path, b);
        }

        // ------------------------------------------------------------------ Claude Code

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

        public static void RegisterClaudeCode(string exe, bool add)
        {
            var claude = FindOnPath("claude.exe", "claude.cmd");
            if (claude == null) { Console.WriteLine("Claude Code: the 'claude' command is not installed - skipped (Claude Desktop is enough)."); return; }
            Run("cmd.exe", "/c \"\"" + claude + "\" mcp remove --scope user " + ServerName + "\"", "quiet");
            if (!add) { Console.WriteLine("Claude Code: removed '" + ServerName + "' (if it was set up)."); return; }
            var code = Run("cmd.exe", "/c \"\"" + claude + "\" mcp add --scope user " + ServerName + " -- \"" + exe + "\"\"", null);
            Console.WriteLine(code == 0 ? "Claude Code: added '" + ServerName + "' for all your projects."
                                        : "Claude Code: could not add it automatically. Run:  claude mcp add --scope user " + ServerName + " -- \"" + exe + "\"");
        }

        /// <summary>Runs a program, echoing its output (unless quiet), and returns its exit code.</summary>
        private static int Run(string file, string arguments, string quiet)
        {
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
                    var output = p.StandardOutput.ReadToEnd();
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
