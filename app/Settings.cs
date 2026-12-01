// Remembered choices, and rules about which programs may be closed.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace GamingToolkit
{
    // Auto means it was remembered because it was ticked while open; unticking forgets it.
    // Folder and Description tell it apart from other programs with the same file name.
    public class CustomApp { public string Name { get; set; } public string Process { get; set; } public bool Auto { get; set; } public string Folder { get; set; } public string Description { get; set; } }

    public class ProcInfo { public int Id; public string Name; public bool HasWindow; public string Path; public string Description; public long Memory; }

    public class OpenApp { public string Name; public string Process; public bool Background; public string Folder; public string Description; }

    // Where programs are installed.
    public static class InstallPlace
    {
        public static string Folder(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            int cut = path.LastIndexOfAny(new[] { '\\', '/' });
            return cut < 0 ? null : path.Substring(0, cut);
        }

        // The folder with the version numbers that self-updating apps use removed: "app-1.2.3",
        // "version-0a1b2c3d", four-part numbers and Store package folders. Other numbers are kept,
        // so two copies installed side by side (such as 3.11 and 3.12) stay separate.
        public static string Key(string folder)
        {
            return Reduce(folder, part => Regex.Replace(Regex.Replace(Regex.Replace(Regex.Replace(part,
                "^(version-)[0-9a-f]{8,}$", "$1*", RegexOptions.IgnoreCase),
                @"^(app-)\d+(\.\d+)+$", "$1*", RegexOptions.IgnoreCase),
                @"^\d+(\.\d+){3}$", "*"),
                @"_\d+(\.\d+){3}_(?=(x64|x86|arm|arm64|neutral)_)", "_*_", RegexOptions.IgnoreCase));
        }

        // Every version number removed. Only used to follow an app whose old folder has gone.
        public static string LooseKey(string folder)
        {
            return Reduce(Key(folder), part => Regex.Replace(part, @"\d+(\.\d+)+", "*"));
        }

        static string Reduce(string folder, Func<string, string> change)
        {
            if (string.IsNullOrEmpty(folder)) return null;
            return string.Join("\\", folder.Replace('/', '\\').TrimEnd('\\').Split('\\').Select(change)).ToLowerInvariant();
        }

        // A short name for the folder, to tell two programs apart in the list.
        public static string Label(string folder)
        {
            var plain = new[] { "bin", "app", "application", "x64", "x86", "win64", "win32" };
            return (folder ?? "").Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries).Reverse()
                .FirstOrDefault(p => !p.Contains(":") && !plain.Contains(p, StringComparer.OrdinalIgnoreCase) && Key(p) != null && !Key(p).Contains("*")) ?? "another folder";
        }

        // Whether a running program is the one with this file name in this folder.
        // A folder of null means only the file name is known.
        public static bool Matches(ProcInfo p, string name, string folder)
        {
            return string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) && (folder == null || Key(Folder(p.Path)) == Key(folder));
        }

        // Fills in or updates where saved apps are installed. Returns true if anything changed.
        // An entry that could be either of two programs is added to "unsure".
        public static bool Learn(IEnumerable<CustomApp> saved, IList<ProcInfo> processes, string windowsFolder, Func<string, bool> folderExists, ICollection<string> unsure)
        {
            bool changed = false;
            foreach (CustomApp app in saved)
            {
                var places = processes.Where(p => Matches(p, app.Process, null) && !string.IsNullOrEmpty(p.Path) && !ProcessRules.IsSystemPath(p.Path, windowsFolder))
                    .GroupBy(p => Key(Folder(p.Path))).ToList();
                if (places.Count == 0) continue;
                var same = places.FirstOrDefault(g => g.Key == Key(app.Folder));
                if (same == null)
                {
                    var described = places.Where(g => g.Any(p => { string d = (p.Description ?? "").Trim(); return d.Length > 0 && d == (app.Description ?? app.Name); })).ToList();
                    if (app.Folder == null)
                    {
                        same = places.Count == 1 ? places[0] : described.Count == 1 ? described[0] : null;
                        if (same == null) { unsure.Add(app.Name); continue; }
                    }
                    // Moved by an update: only followed if the old folder has gone and there is one clear match.
                    else
                    {
                        if (folderExists(app.Folder)) continue;
                        var renumbered = places.Where(g => LooseKey(g.Key) == LooseKey(app.Folder)).ToList();
                        if (renumbered.Count == 1) same = renumbered[0];
                        else if (!string.IsNullOrEmpty(app.Description) && described.Count == 1) same = described[0];
                        else continue;
                    }
                }
                ProcInfo first = same.First();
                string folder = Folder(first.Path), description = (first.Description ?? "").Trim();
                if (app.Folder != folder) { app.Folder = folder; changed = true; }
                if (description.Length > 0 && app.Description != description) { app.Description = description; changed = true; }
            }
            return changed;
        }
    }

    public static class OpenApps
    {
        // Parts of Windows and shared components that are not useful to offer as background apps.
        private static readonly HashSet<string> NotOffered = new HashSet<string>(new[] {
            "widgets", "widgetservice", "phoneexperiencehost", "gamebar", "gamebarftserver", "gameinputsvc", "crossdeviceservice" }, StringComparer.OrdinalIgnoreCase);

        // Apps that are not already listed: first those with a window, then those running in the
        // background. Windows' own programs, and any whose location cannot be checked, are left out.
        // Programs with the same file name in different folders are listed separately.
        public static List<OpenApp> Find(IList<ProcInfo> processes, Func<ProcInfo, bool> isListed, IEnumerable<string> listedNames, string windowsFolder, int ownId)
        {
            var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(listedNames, StringComparer.OrdinalIgnoreCase);
            string windows = (windowsFolder ?? "").TrimEnd('\\', '/');
            var own = new HashSet<string>(processes.Where(p => p.Id == ownId).Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
            var found = new List<OpenApp>();
            foreach (bool background in new[] { false, true })
                foreach (ProcInfo p in processes)
                {
                    if (p.HasWindow == background || p.Id == ownId || ProcessRules.IsProtected(p.Name) || isListed(p)) continue;
                    if (background && (own.Contains(p.Name) || NotOffered.Contains(p.Name))) continue;
                    if (string.IsNullOrEmpty(p.Path) || ProcessRules.IsSystemPath(p.Path, windows)) continue;
                    string folder = InstallPlace.Folder(p.Path), key = p.Name + "|" + InstallPlace.Key(folder);
                    if (claimed.Contains(key)) continue;
                    string described = (p.Description ?? "").Trim();
                    string first = described.Length == 0 ? p.Name : described;
                    string name = !names.Contains(first) ? first : !names.Contains(p.Name) ? p.Name : first + " (" + InstallPlace.Label(folder) + ")";
                    for (int n = 2; names.Contains(name); n++) name = first + " (" + InstallPlace.Label(folder) + " " + n + ")";
                    claimed.Add(key); names.Add(name);
                    found.Add(new OpenApp { Name = name, Process = p.Name, Background = background, Folder = folder, Description = described });
                }
            return found;
        }
    }

    public class Settings
    {
        public bool Dark { get; set; }              // whether the dark colours are in use
        public string Theme { get; set; }           // "Windows", "Light" or "Dark"
        public bool CheckUpdates { get; set; }
        public string CloseAction { get; set; }     // "Ask", "Restore" or "Leave"
        public int TempHours { get; set; }          // temporary files must be older than this
        public string FiveMFolder { get; set; }     // null means the default location
        public int WindowX { get; set; }
        public int WindowY { get; set; }
        public int WindowWidth { get; set; }        // 0 until the window has been closed once
        public int WindowHeight { get; set; }
        public bool Maximised { get; set; }
        public bool HighPerf { get; set; }
        public bool GameMode { get; set; }
        public List<string> Apps { get; set; }
        public List<string> Services { get; set; }
        public List<string> Cleanup { get; set; }
        public List<CustomApp> Custom { get; set; }
        public List<string> BackgroundApps { get; set; }    // apps last seen running without a window
        public string AppSort { get; set; }         // "Memory" or "Name"
        public bool AppSortAscending { get; set; }
        public string BackColour { get; set; }
        public string BarColour { get; set; }
        public List<string> GameFolders { get; set; }       // added by hand for the storage view

        public static readonly string[] BackColours = { "Purple", "Blue", "Teal", "Green", "Red", "Grey" };
        public static readonly string[] BarColours = { "Blue", "Purple", "Green", "Pink", "Orange", "Red" };

        public Settings()
        {
            HighPerf = true; GameMode = true; CheckUpdates = true; CloseAction = "Ask"; TempHours = 24;
            BackgroundApps = new List<string>(); AppSort = "Memory"; BackColour = "Purple"; BarColour = "Blue";
            Apps = new List<string>(); GameFolders = new List<string>(); Services = new List<string>(); Cleanup = new List<string>(); Custom = new List<CustomApp>();
        }

        // Replaces anything missing or unexpected. Version 1.0.1 only saved Dark, so a dark
        // choice made there is kept; otherwise the theme follows Windows.
        public Settings Normalise()
        {
            if (Theme != "Windows" && Theme != "Light" && Theme != "Dark") Theme = Dark ? "Dark" : "Windows";
            if (CloseAction != "Ask" && CloseAction != "Restore" && CloseAction != "Leave") CloseAction = "Ask";
            if (TempHours != 24 && TempHours != 72 && TempHours != 168) TempHours = 24;
            if (string.IsNullOrWhiteSpace(FiveMFolder) || FiveMFolder.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Path.IsPathRooted(FiveMFolder)) FiveMFolder = null;
            if (AppSort != "Memory" && AppSort != "Name") { AppSort = "Memory"; AppSortAscending = false; }
            if (!BackColours.Contains(BackColour)) BackColour = "Purple";
            if (!BarColours.Contains(BarColour)) BarColour = "Blue";
            GameFolders = (GameFolders ?? new List<string>()).Where(f => !string.IsNullOrWhiteSpace(f) && f.IndexOfAny(Path.GetInvalidPathChars()) < 0 && Path.IsPathRooted(f)).ToList();
            return this;
        }

        // Back to how a new install starts. The lists are emptied rather than replaced, because
        // the window holds on to them. Restore backups are stored elsewhere and are not touched.
        public void Reset()
        {
            var fresh = new Settings();
            HighPerf = fresh.HighPerf; GameMode = fresh.GameMode; CheckUpdates = fresh.CheckUpdates;
            CloseAction = fresh.CloseAction; TempHours = fresh.TempHours; FiveMFolder = null;
            Theme = "Windows"; Maximised = false; WindowX = WindowY = WindowWidth = WindowHeight = 0;
            Apps.Clear(); Services.Clear(); Cleanup.Clear(); Custom.Clear(); BackgroundApps.Clear(); GameFolders.Clear();
            AppSort = fresh.AppSort; AppSortAscending = false; BackColour = fresh.BackColour; BarColour = fresh.BarColour;
        }

        // Unreadable settings fall back to defaults; a copy of the bad file is kept.
        public static Settings Load(string file)
        {
            if (!File.Exists(file)) return new Settings().Normalise();
            try
            {
                Settings s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(file)) ?? new Settings();
                if (s.Apps == null) s.Apps = new List<string>();
                if (s.Services == null) s.Services = new List<string>();
                if (s.Cleanup == null) s.Cleanup = new List<string>();
                if (s.BackgroundApps == null) s.BackgroundApps = new List<string>();
                s.Custom = (s.Custom ?? new List<CustomApp>()).Where(c => c != null && !string.IsNullOrEmpty(c.Name) && !ProcessRules.IsProtected(c.Process)).ToList();
                return s.Normalise();
            }
            catch
            {
                try { File.Copy(file, file + ".bad", true); } catch { }
                return new Settings().Normalise();
            }
        }

        public void Save(string file)
        {
            string temp = file + ".tmp";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(this));
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }

        public static void Tick(List<string> list, string key, bool ticked)
        {
            if (!ticked) list.RemoveAll(x => x == key);
            else if (!list.Contains(key)) list.Add(key);
        }
    }

    // Decides where the window opens, given where it was last time.
    public static class WindowPlacement
    {
        public static Rectangle Fit(Rectangle saved, IEnumerable<Rectangle> screens, Rectangle primary, Size minimum)
        {
            int width = Math.Max(minimum.Width, saved.Width), height = Math.Max(minimum.Height, saved.Height);
            var wanted = new Rectangle(saved.X, saved.Y, width, height);
            var titleBar = new Rectangle(wanted.X, wanted.Y, width, 30);
            // Enough of the title bar must be on a screen to be able to drag the window.
            bool reachable = screens.Any(s => { var part = Rectangle.Intersect(s, titleBar); return part.Width >= 100 && part.Height >= 15; });
            if (reachable) return wanted;
            width = Math.Max(minimum.Width, Math.Min(width, primary.Width));
            height = Math.Max(minimum.Height, Math.Min(height, primary.Height));
            return new Rectangle(primary.X + Math.Max(0, (primary.Width - width) / 2), primary.Y + Math.Max(0, (primary.Height - height) / 2), width, height);
        }
    }

    // Windows, security, anti-cheat and graphics processes can never be added to Close apps.
    public static class ProcessRules
    {
        private static readonly HashSet<string> Blocked = new HashSet<string>((
            "system|idle|registry|memory compression|secure system|smss|csrss|wininit|winlogon|logonui|services|lsass|lsaiso|svchost|" +
            "explorer|dwm|fontdrvhost|sihost|taskhostw|ctfmon|conhost|dllhost|runtimebroker|shellexperiencehost|startmenuexperiencehost|" +
            "searchhost|searchapp|searchindexer|textinputhost|applicationframehost|systemsettings|audiodg|spoolsv|wmiprvse|wudfhost|" +
            "msmpeng|nissrv|mpdefendercoreservice|securityhealthservice|securityhealthsystray|smartscreen|trustedinstaller|tiworker|" +
            "nvcontainer|nvdisplay.container|atiesrxx|atieclxx|amdrsserv|radeonsoftware|gamingtoolkit|msedgewebview2|" +
            "oneapp.igcc.winservice|intelcphdcpsvc|intelcphecisvc|presentmonservice|" +
            "vgtray|vgc|easyanticheat|easyanticheat_eos|beservice|faceitservice|avastui|avgui|avp|avpui|egui|ekrn|mbam|mbamtray|bdagent").Split('|'), StringComparer.OrdinalIgnoreCase);

        // NVIDIA's programs, and Intel's graphics drivers and control panels.
        private static readonly string[] GraphicsNames = { "NVIDIA", "igfx", "igcc", "IntelGraphics" };

        // Whether a program file belongs to Windows or its built-in security.
        public static bool IsSystemPath(string path, string windowsFolder)
        {
            if (path.IndexOf("\\Windows Defender", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            string windows = (windowsFolder ?? "").TrimEnd('\\', '/');
            return windows.Length > 0 && path.StartsWith(windows, StringComparison.OrdinalIgnoreCase) && path.Length > windows.Length && (path[windows.Length] == '\\' || path[windows.Length] == '/');
        }

        // Checked immediately before closing: the name alone is not trusted. A program whose
        // file location cannot be read is left alone.
        public static bool MayClose(string process, string path, string windowsFolder)
        {
            return !IsProtected(process) && !string.IsNullOrEmpty(path) && !IsSystemPath(path, windowsFolder);
        }

        public static bool IsProtected(string process)
        {
            if (string.IsNullOrWhiteSpace(process)) return true;
            string name = process.Trim();
            return Blocked.Contains(name) || GraphicsNames.Any(start => name.StartsWith(start, StringComparison.OrdinalIgnoreCase));
        }
    }
}
