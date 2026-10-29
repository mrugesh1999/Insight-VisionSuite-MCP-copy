using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace IsvsMcp
{
    /// <summary>
    /// Keeps what the connector leaves on a PC small, cheaply (a few folder listings, no file read): copies of the program
    /// an update left that nothing runs any more, temp folders of self-tests and plan replays, and playback folders not
    /// used for two weeks. The server does it in the background when it starts; the installer and the tests call their part.
    /// Logs are pruned by <see cref="Log"/> (14 days).
    /// </summary>
    public static class Housekeeping
    {
        /// <summary>Days a playback folder is kept after it was last made or used.</summary>
        public const int PlaybackDays = 14;

        /// <summary>
        /// %TEMP%\ISVS-MCP\playback: a folder Vision Suite sees as the connector does. Started by the Microsoft Store build
        /// of Claude, the connector runs in the app's container, where what it writes under %LOCALAPPDATA% goes to the
        /// app's private copy (Packages\Claude_...\LocalCache): a Vision Suite the user started from the Start menu found
        /// no such folder ("Path does not exist", or the folder dialog never took it). %TEMP% is shared.
        /// </summary>
        public static string PlaybackRoot
        {
            get { return Path.Combine(Path.GetTempPath(), "ISVS-MCP", "playback"); }
        }

        /// <summary>Where playback folders were made before 1.2.10 (private to the app's container under the Store build).</summary>
        public static string OldPlaybackRoot
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ISVS-MCP", "playback"); }
        }

        /// <summary>The server's start: everything below on a background thread, so Claude never waits for it.</summary>
        public static void AtServerStart()
        {
            var th = new Thread(() =>
            {
                try
                {
                    int copies = 0;
                    var here = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                    foreach (var dir in new[] { here, Installer.TargetDir }.Distinct(StringComparer.OrdinalIgnoreCase)) copies += PruneOldCopies(dir);
                    int temp = PruneTemp();
                    // the old root's folders are never used again: they all go (hard links, the images stay)
                    int playback = PrunePlayback(PlaybackDays) + PrunePlayback(0, null, OldPlaybackRoot);
                    if (copies + temp + playback > 0)
                        Log.Write("Housekeeping: removed " + copies + " old program copy(ies), " + temp + " test temp folder(s), " + playback + " playback folder(s) unused for " + PlaybackDays + " days");
                }
                catch (Exception ex) { Log.Write("Housekeeping: " + ex.Message); }
            });
            th.IsBackground = true;
            th.Priority = ThreadPriority.BelowNormal;
            th.Name = "housekeeping";
            th.Start();
        }

        /// <summary>
        /// Deletes the copies an update left (isvs-mcp.exe.old-*: a running program can be renamed, not overwritten) that
        /// nothing runs any more. Windows refuses to delete a program that is running, so a copy still in use stays until the
        /// next install or start. Returns the number deleted.
        /// </summary>
        public static int PruneOldCopies(string dir)
        {
            int n = 0;
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
                foreach (var old in Directory.GetFiles(dir, "isvs-mcp.exe.old-*"))
                {
                    try { File.Delete(old); n++; }
                    catch (IOException) { }                    // still running
                    catch (UnauthorizedAccessException) { }    // still running (or not ours to delete)
                }
            }
            catch (Exception ex) { Log.Write("Housekeeping: old program copies: " + ex.Message); }
            return n;
        }

        /// <summary>%TEMP%\isvs-plan-* (self-test and plan replay folders, the self-test's config) older than a day: left by
        /// tests that stopped half-way. A test running now has a newer one. <paramref name="temp"/>: another folder (tests).
        /// Returns the number removed.</summary>
        public static int PruneTemp(string temp = null)
        {
            int n = 0;
            try
            {
                var limit = DateTime.Now.AddDays(-1);
                foreach (var e in Directory.GetFileSystemEntries(temp ?? Path.GetTempPath(), "isvs-plan-*"))
                {
                    try
                    {
                        bool dir = Directory.Exists(e);
                        var at = dir ? Max(Directory.GetCreationTime(e), Directory.GetLastWriteTime(e)) : Max(File.GetCreationTime(e), File.GetLastWriteTime(e));
                        if (at > limit) continue;
                        if (dir) Directory.Delete(e, true); else File.Delete(e);
                        n++;
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception ex) { Log.Write("Housekeeping: temp folders: " + ex.Message); }
            return n;
        }

        /// <summary>Removes a temp folder a test made, whatever its result (ISVS_MCP_KEEP_TEMP=1 keeps it to look at).</summary>
        public static void RemoveTemp(string dir)
        {
            if (KeepTemp || string.IsNullOrEmpty(dir)) return;
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); else if (File.Exists(dir)) File.Delete(dir); }
            catch (Exception) { }
        }

        /// <summary>True when ISVS_MCP_KEEP_TEMP=1: tests keep their temp folders for a look afterwards.</summary>
        public static bool KeepTemp
        {
            get { return Environment.GetEnvironmentVariable("ISVS_MCP_KEEP_TEMP") == "1"; }
        }

        /// <summary>
        /// Playback folders (%TEMP%\ISVS-MCP\playback\&lt;job&gt;-&lt;set&gt;) not made or used for
        /// <paramref name="days"/> days. They hold hard links (second names of the images), so the images themselves stay.
        /// <paramref name="except"/>: a folder in use now; <paramref name="root"/>: another playback root (tests). Returns the
        /// number removed.
        /// </summary>
        public static int PrunePlayback(int days, string except = null, string root = null)
        {
            int n = 0;
            try
            {
                root = root ?? PlaybackRoot;
                if (!Directory.Exists(root)) return 0;
                var limit = DateTime.Now.AddDays(-days);
                foreach (var d in Directory.GetDirectories(root))
                {
                    if (except != null && string.Equals(Path.GetFullPath(d), Path.GetFullPath(except), StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        if (Directory.GetLastWriteTime(d) > limit) continue;
                        Directory.Delete(d, true);
                        n++;
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception ex) { Log.Write("Housekeeping: playback folders: " + ex.Message); }
            return n;
        }

        private static DateTime Max(DateTime a, DateTime b) { return a > b ? a : b; }
    }
}
