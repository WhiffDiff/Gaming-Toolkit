// Core logic: backups, restore, cleanup and logging. No window code in this file.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace GamingToolkit
{
    public class RegBackup
    {
        public string Path { get; set; }
        public string Name { get; set; }
        public bool Existed { get; set; }
        public int? Value { get; set; }
    }

    public class State
    {
        public string PowerPlan { get; set; }
        public List<RegBackup> Registry { get; set; }
        public List<string> Services { get; set; }
        public State() { Registry = new List<RegBackup>(); Services = new List<string>(); }
        public bool Pending { get { return !string.IsNullOrEmpty(PowerPlan) || Registry.Count > 0 || Services.Count > 0; } }
    }

    public class Plan { public string Guid; public string Name; }

    // Everything that touches Windows settings, so it can be replaced during testing.
    public interface ISystem
    {
        Plan GetActivePlan();
        bool SetPlan(string guid);
        int? GetGameBarValue(string name);
        bool GameBarValueIsUnusual(string name);        // present, but not stored as the usual number
        void SetGameBarValue(string name, int value);
        void DeleteGameBarValue(string name);
        string ServiceStatus(string name);              // null if the service does not exist
        List<string> RunningDependents(string name);
        void StopService(string name);                  // also stops dependent services
        void StartService(string name);
    }

    public class Toolkit
    {
        public const string HighPerf = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        public const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
        public const string GameBarPath = @"HKCU:\Software\Microsoft\GameBar";
        public const string Unreadable = "Couldn't check";    // a service whose state cannot be read

        private readonly ISystem sys;
        public readonly string DataDir;
        public readonly string StateFile;
        public readonly string LogFile;
        public Action<string> Output = delegate { };

        public Toolkit(ISystem system, string dataDir)
        {
            sys = system;
            DataDir = dataDir;
            StateFile = System.IO.Path.Combine(dataDir, "state.json");
            LogFile = System.IO.Path.Combine(dataDir, "toolkit.log");
            Directory.CreateDirectory(dataDir);
        }

        public void Log(string message)
        {
            File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine);
        }

        public Action Failed = delegate { };        // called once for each thing that did not work

        private void Report(string message) { Log(message); Output(message); }
        private void Fail(string message) { Failed(); Report(message); }

        // ---- Saved state. Originals are saved BEFORE a change and kept until restored.

        public State LoadState()
        {
            if (!File.Exists(StateFile)) return new State();
            try
            {
                State s = new JavaScriptSerializer().Deserialize<State>(File.ReadAllText(StateFile));
                if (s == null) throw new InvalidDataException("The file is empty.");
                if (s.Registry == null) s.Registry = new List<RegBackup>();
                if (s.Services == null) s.Services = new List<string>();
                return s;
            }
            catch (Exception e)
            {
                throw new InvalidDataException("Cannot read the backup file " + StateFile + ". No changes made. " + e.Message);
            }
        }

        public void SaveState(State s)
        {
            string temp = StateFile + ".tmp";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(new { s.PowerPlan, s.Registry, s.Services }), Encoding.UTF8);
            if (File.Exists(StateFile)) File.Replace(temp, StateFile, null);
            else File.Move(temp, StateFile);
        }

        // ---- Power plan and Game Mode

        public void SetHighPerformance() { ChangePlan(HighPerf, "High performance"); }

        public void SetBalanced() { ChangePlan(Balanced, "Balanced"); }

        // The plan in use before the first change is saved until it is back in use.
        private void ChangePlan(string guid, string label)
        {
            Plan current = sys.GetActivePlan();
            if (string.Equals(current.Guid, guid, StringComparison.OrdinalIgnoreCase)) { Output(label + " is already active."); return; }
            State s = LoadState();
            bool first = string.IsNullOrEmpty(s.PowerPlan);
            if (first) { s.PowerPlan = current.Guid; SaveState(s); }
            if (!sys.SetPlan(guid))
            {
                if (first) { s.PowerPlan = null; SaveState(s); }
                Fail(label + " is not available on this PC. Your plan was not changed.");
                return;
            }
            // Nothing needs restoring if this change returned to the original plan.
            if (string.Equals(s.PowerPlan, guid, StringComparison.OrdinalIgnoreCase)) { s.PowerPlan = null; SaveState(s); }
            Report("Power plan changed from '" + current.Name + "' (" + current.Guid + ") to " + label + ".");
        }

        public void EnableGameMode()
        {
            bool changed = false, skipped = false;
            foreach (string name in new[] { "AutoGameModeEnabled", "AllowAutoGameMode" })
            {
                if (sys.GameBarValueIsUnusual(name))
                {
                    Fail("Game Mode: " + name + " is stored in an unexpected format, so it was left unchanged.");
                    skipped = true;
                    continue;
                }
                int? old = sys.GetGameBarValue(name);
                if (old == 1) continue;
                State s = LoadState();
                if (!s.Registry.Any(r => r.Path == GameBarPath && r.Name == name))
                {
                    s.Registry.Add(new RegBackup { Path = GameBarPath, Name = name, Existed = old.HasValue, Value = old });
                    SaveState(s);
                }
                sys.SetGameBarValue(name, 1);
                Report("Game Mode: " + name + " changed from " + (old.HasValue ? old.ToString() : "not set") + " to 1.");
                changed = true;
            }
            if (!changed && !skipped) Output("Game Mode is already enabled.");
        }

        // ---- Services

        public void StopService(string name)
        {
            string state = sys.ServiceStatus(name);
            if (state == Unreadable) { Fail("Could not check " + name + ", so it was left alone."); return; }
            if (state != "Running") { Output(name + " is not running."); return; }
            List<string> dependents = AllDependents(name);
            State s = LoadState();
            var added = new List<string>();
            foreach (string n in new[] { name }.Concat(dependents))
                if (!s.Services.Contains(n)) { s.Services.Add(n); added.Add(n); }
            SaveState(s);
            try
            {
                sys.StopService(name);
                Report("Stopped service: " + name + (dependents.Count > 0 ? " (also " + string.Join(", ", dependents) + ")" : ""));
            }
            catch (Exception e)
            {
                Fail("Could not stop " + name + ": " + e.Message);
                // Forget only the services that are in fact still running.
                s.Services.RemoveAll(n => added.Contains(n) && sys.ServiceStatus(n) == "Running");
                SaveState(s);
            }
        }

        // Everything running that depends on the service, directly or through another service.
        private List<string> AllDependents(string name)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name };
            var found = new List<string>();
            var queue = new Queue<string>(new[] { name });
            while (queue.Count > 0)
                foreach (string dependent in sys.RunningDependents(queue.Dequeue()))
                    if (seen.Add(dependent)) { found.Add(dependent); queue.Enqueue(dependent); }
            return found;
        }

        // ---- Restore

        public void RestoreServices(Action<int, int> progress = null)
        {
            State s = LoadState();
            if (s.Services.Count == 0) { Output("No services to restore."); return; }
            var failed = new List<string>();
            for (int i = 0; i < s.Services.Count; i++)
            {
                string name = s.Services[i];
                if (progress != null) progress(i, s.Services.Count);
                try { sys.StartService(name); Report("Restored service: " + name + "."); }
                catch (Exception e)
                {
                    failed.Add(name);
                    Fail("Could not start " + name + " (" + e.Message + "). It stays on the restore list; a restart should also bring it back.");
                }
            }
            s.Services = failed;
            SaveState(s);
        }

        public void RestorePowerPlan()
        {
            State s = LoadState();
            if (string.IsNullOrEmpty(s.PowerPlan)) { Output("No power plan to restore."); return; }
            if (!sys.SetPlan(s.PowerPlan)) { Fail("Could not restore the saved power plan. Choose one in Control Panel > Power Options."); return; }
            Report("Restored power plan " + s.PowerPlan + ".");
            s.PowerPlan = null;
            SaveState(s);
        }

        public void RestoreRegistry()
        {
            State s = LoadState();
            if (s.Registry.Count == 0) { Output("No Game Mode settings to restore."); return; }
            var failed = new List<RegBackup>();
            foreach (RegBackup r in s.Registry)
            {
                try
                {
                    if (r.Path != GameBarPath) throw new InvalidDataException("Unexpected registry location in backup.");
                    if (r.Existed) sys.SetGameBarValue(r.Name, r.Value.Value);
                    else if (sys.GetGameBarValue(r.Name).HasValue) sys.DeleteGameBarValue(r.Name);
                    Report("Restored setting " + r.Name + ".");
                }
                catch (Exception e) { failed.Add(r); Fail("Could not restore " + r.Name + ": " + e.Message); }
            }
            s.Registry = failed;
            SaveState(s);
        }
    }

    // ---- Connection test

    public class PingStats
    {
        public int Sent;
        public List<long> Times = new List<long>();     // replies only, in milliseconds
        public int LossPercent { get { return Sent == 0 ? 0 : (int)Math.Round(100.0 * (Sent - Times.Count) / Sent); } }
        public bool NoReplies { get { return Times.Count == 0; } }
        public double Average { get { return NoReplies ? 0 : Times.Average(); } }
        // Typical change between one reply and the next.
        public double Jitter { get { return Times.Count < 2 ? 0 : Enumerable.Range(1, Times.Count - 1).Average(i => (double)Math.Abs(Times[i] - Times[i - 1])); } }

        public string Summary()
        {
            if (NoReplies) return "no replies (" + Sent + " sent)";
            return "loss " + LossPercent + "%, ping " + Times.Min() + " / " + Average.ToString("N0") + " / " + Times.Max() + " ms (min / avg / max), jitter " + Jitter.ToString("N0") + " ms";
        }
    }

    public static class Connection
    {
        // Rule-of-thumb advice. "router" is null if no router address was found.
        public static string Verdict(PingStats router, IList<PingStats> internet)
        {
            // Judge by the better internet target, so one slow server does not cause a false alarm.
            PingStats best = internet.OrderBy(p => p.LossPercent).ThenBy(p => p.Average).First();
            bool routerBad = router != null && !router.NoReplies && (router.LossPercent > 0 || router.Average > 20);
            if (best.NoReplies)
            {
                if (router != null && !router.NoReplies)
                    return "Your router replies but the internet test addresses do not. Check the router and your provider. A VPN or firewall blocking ping can also cause this.";
                return "No replies at all. Check the cable or Wi-Fi. A VPN or firewall blocking ping can also cause this.";
            }
            if (routerBad)
                return "Delay or loss between this PC and your router. Check the cable or Wi-Fi signal, or try a wired connection.";
            if (best.LossPercent > 0 || best.Jitter > 15)
                return "Unstable connection to the internet" + (router != null && !router.NoReplies ? ", while the link to your router looks fine. Restart the router; if it continues, contact your provider." : ".") + " Pause downloads and streams, then test again.";
            if (best.Average > 80)
                return "Stable, but ping is high. Check for downloads or a VPN.";
            string note = router == null ? " (No router address was found to test.)" : router.NoReplies ? " (Your router ignored ping, so that link was not measured.)" : "";
            return "No problems found in this test." + note;
        }
    }

    // ---- Cleanup

    public class CleanTarget
    {
        public string Name; public string Path; public string Prefix; public string Suffix; public bool Recurse; public int AgeHours;
        public string[] MorePaths;      // further folders cleaned as part of the same item
        public string KeepFolder;       // subfolders with this name are never touched
    }

    public class ScanResult
    {
        public List<FileInfo> Files = new List<FileInfo>();
        public List<string> Folders = new List<string>();
        public List<string> Roots = new List<string>();     // the folders that were scanned
        public long Bytes;
    }

    public static class Cleaner
    {
        private static bool IsLink(FileSystemInfo i) { return (i.Attributes & FileAttributes.ReparsePoint) != 0; }

        // Lists files without ever following junctions or symbolic links.
        public static ScanResult Scan(CleanTarget t, Action<int> progress = null)
        {
            var result = new ScanResult();
            DateTime cutoff = DateTime.Now.AddHours(-t.AgeHours);
            var queue = new Queue<DirectoryInfo>();
            foreach (string path in new[] { t.Path }.Concat(t.MorePaths ?? new string[0]))
            {
                if (string.IsNullOrEmpty(path) || !System.IO.Path.IsPathRooted(path)) continue;
                var root = new DirectoryInfo(path);
                if (root.Exists && !IsLink(root)) { queue.Enqueue(root); result.Roots.Add(root.FullName); }
            }
            int seen = 0;
            while (queue.Count > 0)
            {
                FileSystemInfo[] children;
                try { children = queue.Dequeue().GetFileSystemInfos(); } catch { continue; }
                foreach (FileSystemInfo child in children)
                {
                    try
                    {
                        if (IsLink(child)) continue;
                        var dir = child as DirectoryInfo;
                        if (dir != null)
                        {
                            if (!t.Recurse) continue;
                            if (string.Equals(dir.Name, t.KeepFolder, StringComparison.OrdinalIgnoreCase)) continue;
                            queue.Enqueue(dir);
                            if (dir.LastWriteTime <= cutoff) result.Folders.Add(dir.FullName);
                            continue;
                        }
                        var file = (FileInfo)child;
                        if (++seen % 200 == 0 && progress != null) progress(seen);
                        if (t.Prefix != null && !file.Name.StartsWith(t.Prefix, StringComparison.OrdinalIgnoreCase)) continue;
                        if (t.Suffix != null && !file.Name.EndsWith(t.Suffix, StringComparison.OrdinalIgnoreCase)) continue;
                        if (file.LastWriteTime > cutoff) continue;
                        long length = file.Length;
                        result.Files.Add(file);
                        result.Bytes += length;
                    }
                    catch { }
                }
            }
            return result;
        }

        // FiveM's default install location. "game" and "game-storage" folders are left alone.
        public static CleanTarget FiveM(string localAppData)
        {
            if (string.IsNullOrEmpty(localAppData)) return new CleanTarget { Name = "FiveM cache" };
            return FiveMAt(new[] { "FiveM", "FiveM.app" }.Aggregate(localAppData, System.IO.Path.Combine));
        }

        // The same, for a "FiveM.app" folder chosen on the Settings page.
        public static CleanTarget FiveMAt(string appFolder)
        {
            if (string.IsNullOrEmpty(appFolder)) return new CleanTarget { Name = "FiveM cache" };
            string data = System.IO.Path.Combine(appFolder, "data");
            Func<string, string> under = child => System.IO.Path.Combine(data, child);
            return new CleanTarget {
                Name = "FiveM cache", Recurse = true, KeepFolder = "game", Path = under("server-cache"),
                MorePaths = new[] { under("server-cache-priv"), System.IO.Path.Combine(under("cache"), "browser"), System.IO.Path.Combine(under("cache"), "subprocess") }
            };
        }

        // Accepts the "FiveM.app" folder, the folder holding it, or its "data" folder.
        // Returns the "FiveM.app" folder, or null if this does not look like FiveM.
        public static string ResolveFiveM(string chosen)
        {
            if (string.IsNullOrEmpty(chosen) || !System.IO.Path.IsPathRooted(chosen)) return null;
            string trimmed = chosen.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            var candidates = new List<string> { chosen, System.IO.Path.Combine(chosen, "FiveM.app") };
            if (string.Equals(System.IO.Path.GetFileName(trimmed), "data", StringComparison.OrdinalIgnoreCase)) candidates.Add(System.IO.Path.GetDirectoryName(trimmed));
            foreach (string folder in candidates)
            {
                if (string.IsNullOrEmpty(folder)) continue;
                string data = System.IO.Path.Combine(folder, "data");
                if (!Directory.Exists(data)) continue;
                bool named = string.Equals(new DirectoryInfo(folder).Name, "FiveM.app", StringComparison.OrdinalIgnoreCase);
                if (named || Directory.Exists(System.IO.Path.Combine(data, "server-cache")) || Directory.Exists(System.IO.Path.Combine(data, "server-cache-priv")))
                    return folder;
            }
            return null;
        }

        // True only if the path is still inside one of the scanned folders and neither it nor
        // any folder leading to it has since been replaced by a junction or symbolic link.
        public static bool StillSafe(string path, IEnumerable<string> roots)
        {
            char slash = System.IO.Path.DirectorySeparatorChar;
            string full = System.IO.Path.GetFullPath(path);
            foreach (string r in roots)
            {
                string root = System.IO.Path.GetFullPath(r).TrimEnd(slash);
                if (!full.StartsWith(root + slash, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    // Every part of the path, right up to the drive.
                    for (string part = full; !string.IsNullOrEmpty(part); part = System.IO.Path.GetDirectoryName(part))
                    {
                        // A linked folder above the scanned one (a moved user profile) was there already.
                        if (part.Length < root.Length) break;
                        if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0) return false;
                    }
                    return true;
                }
                catch (IOException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
            return false;
        }

        public static void Delete(ScanResult scan, out int deleted, out int skipped, out long bytes, Action<int, int> progress = null)
        {
            deleted = 0; skipped = 0; bytes = 0;
            for (int i = 0; i < scan.Files.Count; i++)
            {
                if (i % 50 == 0 && progress != null) progress(i, scan.Files.Count);
                FileInfo f = scan.Files[i];
                try
                {
                    f.Refresh();
                    long length = f.Length;
                    if (!StillSafe(f.FullName, scan.Roots) || !SafeDelete.File(f.FullName, scan.Roots)) { skipped++; continue; }
                    deleted++; bytes += length;
                }
                catch { skipped++; }
            }
            // Deepest folders first. Only empty folders are removed.
            foreach (string folder in scan.Folders.OrderByDescending(p => p.Length))
                try { if (StillSafe(folder, scan.Roots)) SafeDelete.Folder(folder, scan.Roots); } catch { }
        }

        public static string Size(double b)
        {
            if (b >= 1073741824) return (b / 1073741824).ToString("N2") + " GB";
            if (b >= 1048576) return (b / 1048576).ToString("N1") + " MB";
            return (b / 1024).ToString("N0") + " KB";
        }
    }
}
