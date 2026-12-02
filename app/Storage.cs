// Works out what is using space on a drive. Only reads names and sizes; opens, changes and deletes nothing.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace GamingToolkit
{
    public enum StoreKind { Games, Apps, Videos, Photos, Documents, Other }

    // One game or app found by a scan. Folder is where most of it is.
    public class StoreItem { public string Name, Folder; public long Size; }

    // One drive. Bytes is indexed by StoreKind and is only meaningful after a scan.
    public class DriveFigures
    {
        public string Name; public long Total, Free;
        public long[] Bytes;
        public List<StoreItem> Games, Apps;     // largest first
        public long ScannedUsed;                // the used space when it was scanned
        public bool Outdated;                   // the folders counted as games have changed since
        public DateTime ScannedOn;              // when the scan finished, in UTC
        public bool FromSaved;                  // read from the saved scan and not scanned since
        public long Used { get { return Math.Max(0, Total - Free); } }
        // Small changes happen all the time, so only more than 1 GB counts.
        public bool Changed { get { return Bytes != null && (FromSaved || Outdated || Math.Abs(Used - ScannedUsed) > 1L << 30); } }

        string When { get { return ScannedOn == default(DateTime) ? "" : " from " + ScannedOn.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture); } }
        // What to say about a scan that is out of date, on the drive card, above the list and in copied text.
        public string Note { get { return FromSaved ? "Saved scan" + When + ": press Scan again to update the sections." : "Changed since the scan: press Scan again to update the sections."; } }
        public string ListNote { get { return (FromSaved ? "Saved scan" + When + "." : "Changed since the scan.") + " Go back to the drives and press Scan again to update this list."; } }
        public string Brief { get { return FromSaved ? "Saved scan" + When + "." : "Changed since the scan."; } }
    }

    // One item in a folder. Size is the space it takes on this PC.
    public struct FolderItem { public string Name; public bool IsFolder, IsLink; public long Size; }

    public static class StorageScan
    {
        static readonly Dictionary<string, StoreKind> extensions = Extensions();

        static Dictionary<string, StoreKind> Extensions()
        {
            var map = new Dictionary<string, StoreKind>(StringComparer.OrdinalIgnoreCase);
            Action<StoreKind, string> add = (kind, list) => { foreach (string e in list.Split(' ')) map["." + e] = kind; };
            add(StoreKind.Photos, "jpg jpeg png gif bmp tif tiff heic heif webp avif raw cr2 cr3 nef arw dng orf rw2 psd");
            add(StoreKind.Videos, "mp4 mkv mov avi wmv webm flv m4v mpg mpeg m2ts mts 3gp");
            add(StoreKind.Documents, "pdf doc docx xls xlsx ppt pptx txt rtf odt ods odp csv md pages numbers epub");
            return map;
        }

        public static StoreKind KindOf(string fileName)
        {
            int dot = fileName.LastIndexOf('.');
            StoreKind kind;
            return dot >= 0 && extensions.TryGetValue(fileName.Substring(dot), out kind) ? kind : StoreKind.Other;
        }

        // A folder path in one standard form, for comparing.
        public static string Tidy(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string tidy = path.Trim().Trim('"').Replace('/', Path.DirectorySeparatorChar);
            if (Path.DirectorySeparatorChar == '\\') tidy = Regex.Replace(tidy, @"(?<!^)\\{2,}", "\\");
            return tidy.TrimEnd(Path.DirectorySeparatorChar).ToLowerInvariant();
        }

        // A folder waiting to be read, and the game or app its files belong to.
        class Place
        {
            public string Path; public StoreKind Kind;
            public StoreItem Item;
            public bool Several;        // each folder inside is a separate game or app
            public bool Docs;           // in a Documents folder, where other file types are documents
            public bool Packages;       // the folder of Microsoft Store apps, one folder for each
        }

        // Adds up the drive. Files in a game folder count as games, then files in an app folder as
        // apps, then by file type. Folders in "skip" and whatever cannot be read are left in
        // "Windows and other", which is the rest of the used space. "libraries" are the game folders
        // that hold many games; every other game folder is one game. Returns false if cancelled.
        public static bool Scan(DriveFigures drive, string root, IEnumerable<string> games, IEnumerable<string> apps, IEnumerable<string> skip,
            Func<string, IEnumerable<FolderItem>> list, Action<int> progress, Func<bool> cancelled, IEnumerable<string> libraries = null, IEnumerable<string> documents = null)
        {
            var gameSet = new HashSet<string>(games.Select(Tidy));
            var appSet = new HashSet<string>(apps.Select(Tidy));
            var skipSet = new HashSet<string>(skip.Select(Tidy));
            var librarySet = new HashSet<string>((libraries ?? new string[0]).Select(Tidy));
            var documentSet = new HashSet<string>((documents ?? new string[0]).Select(Tidy));
            var totals = new long[6];
            var parts = new List<KeyValuePair<StoreKind, StoreItem>>();
            Func<StoreKind, string, string, StoreItem> begin = (kind, name, folder) =>
            {
                var item = new StoreItem { Name = name, Folder = folder };
                parts.Add(new KeyValuePair<StoreKind, StoreItem>(kind, item));
                return item;
            };
            // What a folder counts as, given the folder it is in.
            Func<Place, string, string, Place> enter = (parent, path, name) =>
            {
                string tidy = Tidy(path);
                var place = new Place { Path = path, Kind = parent.Kind, Item = parent.Item, Docs = parent.Docs || documentSet.Contains(tidy) };
                bool gameRoot = gameSet.Contains(tidy), appRoot = appSet.Contains(tidy);
                if (gameRoot)
                {
                    place.Kind = StoreKind.Games; place.Several = librarySet.Contains(tidy);
                    place.Item = place.Several ? null : begin(StoreKind.Games, RootName(path), path);
                }
                else if (parent.Kind != StoreKind.Games && appRoot) { place.Kind = StoreKind.Apps; place.Several = true; place.Item = null; }
                else if (parent.Several && parent.Kind == StoreKind.Apps && IsPackages(path)) { place.Packages = true; place.Several = false; place.Item = null; }
                else if (parent.Packages)
                {
                    place.Kind = IsGamePackage(name) ? StoreKind.Games : StoreKind.Apps;
                    place.Item = begin(place.Kind, PackageName(name), path);
                }
                else if (parent.Several) place.Item = begin(parent.Kind, name, path);
                return place;
            };

            long seen = 0;
            var clock = Stopwatch.StartNew();
            var waiting = new Stack<Place>();
            waiting.Push(enter(new Place { Kind = StoreKind.Other }, root, RootName(root)));
            while (waiting.Count > 0)
            {
                if (cancelled()) return false;
                var folder = waiting.Pop();
                try
                {
                    IEnumerable<FolderItem> items = list(folder.Path);
                    // A folder added by hand with a program directly inside is one game, not many.
                    if (folder.Several && folder.Kind == StoreKind.Games && !IsLibrary(folder.Path))
                    {
                        var all = items.ToList();
                        if (all.Any(IsProgram)) { folder.Several = false; folder.Item = begin(StoreKind.Games, RootName(folder.Path), folder.Path); }
                        items = all;
                    }
                    StoreItem loose = null;
                    foreach (FolderItem item in items)
                    {
                        if (item.IsLink) continue;          // a shortcut to somewhere else, which would be counted twice
                        if (item.IsFolder)
                        {
                            string path = Join(folder.Path, item.Name);
                            if (skipSet.Contains(Tidy(path)) || IsNoise(item.Name, folder) || (folder.Packages && IsSystemPackage(item.Name))) continue;
                            waiting.Push(enter(folder, path, item.Name));
                        }
                        else
                        {
                            StoreKind sort = folder.Kind != StoreKind.Other ? folder.Kind : KindOf(item.Name);
                            if (sort == StoreKind.Other && folder.Docs) sort = StoreKind.Documents;
                            totals[(int)sort] += item.Size;
                            seen += item.Size;
                            if (folder.Kind == StoreKind.Other) continue;
                            StoreItem owner = folder.Item ?? loose ?? (loose = begin(folder.Kind, "Other files in " + RootName(folder.Path), folder.Path));
                            owner.Size += item.Size;
                        }
                    }
                }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
                catch (System.ComponentModel.Win32Exception) { }
                catch (ArgumentException) { }       // a name Windows itself cannot work with
                if (clock.ElapsedMilliseconds >= 200)
                {
                    clock.Restart();
                    progress((int)Math.Min(99, drive.Used > 0 ? seen * 100.0 / drive.Used : 0));
                }
            }
            double scale = Scale(totals, drive.Used);
            drive.Games = Ranked(parts, StoreKind.Games, scale);
            drive.Apps = Ranked(parts, StoreKind.Apps, scale);
            drive.Bytes = Settle(totals, drive.Used);
            return !cancelled();
        }

        // Folders full of small files that are never a game or app of their own. They are left in
        // "Windows and other" without being read, which is a lot faster. Inside a game folder,
        // including one you added, everything is read in full.
        static bool IsNoise(string name, Place inside)
        {
            switch (name.ToLowerInvariant())
            {
                case "node_modules": case ".git": return inside.Kind == StoreKind.Other;
                case "cache_data": case "cache2": case "code cache": case "gpucache": case "grshadercache": case "dawncache": case "shadercache": case "cachestorage":
                    return inside.Kind != StoreKind.Games;      // browser caches
                default: return false;
            }
        }

        // ---- Microsoft Store apps

        static bool IsPackages(string folder)
        {
            string[] steps = Steps(folder);
            return steps.Length > 2 && steps[steps.Length - 1] == "packages" && steps[steps.Length - 2] == "local" && steps[steps.Length - 3] == "appdata";
        }

        // Parts of Windows itself, which stay in "Windows and other".
        static bool IsSystemPackage(string folder)
        {
            string name = folder.ToLowerInvariant();
            return name.StartsWith("microsoft.windows.") || name.StartsWith("microsoftwindows.") || name.StartsWith("windows.");
        }

        static bool IsGamePackage(string folder)
        {
            string name = folder.ToLowerInvariant();
            return name.Contains("flightsimulator") || name.StartsWith("microsoft.minecraft");
        }

        // "SpotifyAB.SpotifyMusic_zpdnekdrzrea0" is shown as "SpotifyMusic".
        public static string PackageName(string folder)
        {
            string id = folder.Split('_')[0];
            string lower = id.ToLowerInvariant();
            if (lower.Contains("flightsimulator")) return "Microsoft Flight Simulator";
            if (lower.StartsWith("microsoft.minecraft")) return "Minecraft";
            int dot = id.IndexOf('.');
            return dot >= 0 && dot < id.Length - 1 ? id.Substring(dot + 1) : id.Length > 0 ? id : folder;
        }

        // Your Documents folders, wherever they have been moved to, such as into OneDrive.
        public static List<string> DocumentFolders()
        {
            var found = new List<string>();
            try { found.Add(Env(Environment.SpecialFolder.MyDocuments)); }
            catch (ArgumentException) { }
            foreach (string profile in Profiles())
            {
                found.Add(Path.Combine(profile, "Documents"));
                try { foreach (string cloud in Directory.GetDirectories(profile, "OneDrive*")) found.Add(Path.Combine(cloud, "Documents")); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return found.Select(Clean).Where(f => f != null && Path.IsPathRooted(f) && !Tidy(f).EndsWith(":")).GroupBy(Tidy).Select(g => g.First()).ToList();
        }

        // Not Path.Combine, which refuses some names that can exist on a drive.
        static string Join(string folder, string name) { return folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar + name; }

        static bool IsProgram(FolderItem item)
        {
            string name = item.Name.ToLowerInvariant();
            return !item.IsFolder && name.EndsWith(".exe") && !name.Contains("setup") && !name.StartsWith("install");
        }

        // Puts parts with the same name together, such as one app's files in two places.
        static List<StoreItem> Ranked(IEnumerable<KeyValuePair<StoreKind, StoreItem>> parts, StoreKind kind, double scale)
        {
            return parts.Where(p => p.Key == kind && p.Value.Size > 0).Select(p => p.Value)
                .GroupBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    StoreItem most = g.OrderByDescending(i => i.Size).First();
                    return new StoreItem { Name = most.Name, Folder = most.Folder, Size = (long)(g.Sum(i => i.Size) * scale) };
                })
                .OrderByDescending(i => i.Size).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static string[] Steps(string folder) { return Tidy(folder).Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries); }

        // A launcher's folder that holds one folder for each game.
        public static bool IsLibrary(string folder)
        {
            string[] steps = Steps(folder);
            if (steps.Length == 0) return false;
            string last = steps[steps.Length - 1];
            return new[] { "xboxgames", "riot games", "ea games", "origin games", "rockstar games" }.Contains(last)
                || (last == "common" && steps.Length > 1 && steps[steps.Length - 2] == "steamapps");
        }

        // Folders that are always one game, however they were added.
        static bool IsOneGame(string folder)
        {
            string[] steps = Steps(folder);
            return steps.Length > 0 && new[] { "fivem", "fivem.app", "server-cache", ".minecraft", "roblox" }.Contains(steps[steps.Length - 1]);
        }

        // Which game folders hold many games: launcher libraries, and folders added by hand
        // unless they are already known to be a single game.
        public static List<string> Libraries(IEnumerable<string> detected, IEnumerable<string> added)
        {
            var found = detected.ToList();
            var single = new HashSet<string>(found.Where(f => !IsLibrary(f)).Select(Tidy));
            return found.Where(IsLibrary).Concat(added.Where(a => !single.Contains(Tidy(a)) && !IsOneGame(a))).ToList();
        }

        // The name shown for a game folder.
        static string RootName(string folder)
        {
            string whole = folder.TrimEnd('\\', '/');
            string last = whole.Substring(whole.LastIndexOfAny(new[] { '\\', '/' }) + 1);
            string[] steps = Steps(folder);
            bool steam = steps.Length > 1 && steps[steps.Length - 2] == "steamapps";
            switch (last.ToLowerInvariant())
            {
                case "fivem": case "fivem.app": return "FiveM";
                case "server-cache": return "FiveM server cache";
                case ".minecraft": return "Minecraft";
                case "roblox": return "Roblox";
                case "workshop": return steam ? "Steam Workshop" : last;
                case "downloading": return steam ? "Steam downloads" : last;
                default: return last.Length > 0 ? last : folder;
            }
        }

        // How much the sorted files must be shrunk to fit in the used space, if at all.
        static double Scale(long[] totals, long used)
        {
            long known = totals.Sum() - totals[(int)StoreKind.Other];
            return known > used && known > 0 ? (double)used / known : 1;
        }

        // Makes the parts add up to the used space. Shared and compressed files can be counted
        // too high, in which case the parts are scaled down to fit.
        public static long[] Settle(long[] totals, long used)
        {
            var result = (long[])totals.Clone();
            int other = (int)StoreKind.Other;
            double scale = Scale(totals, used);
            if (scale < 1)
                for (int i = 0; i < result.Length; i++) result[i] = (long)(result[i] * scale);
            result[other] = 0;
            result[other] = Math.Max(0, used - result.Sum());
            return result;
        }

        // ---- Reading folders

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FindData
        {
            public int Attributes;
            public uint CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, WrittenLow, WrittenHigh;
            public uint SizeHigh, SizeLow, LinkType, Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFileExW(string name, int level, out FindData data, int search, IntPtr filter, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool FindNextFileW(IntPtr handle, out FindData data);
        [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern uint GetCompressedFileSizeW(string name, out uint high);

        public static IEnumerable<FolderItem> List(string folder)
        {
            return Environment.OSVersion.Platform == PlatformID.Win32NT ? ListWindows(folder) : ListOther(folder);
        }

        // Lets Windows open paths longer than 260 characters.
        static string Long(string path)
        {
            if (path.StartsWith(@"\\")) return path;
            return @"\\?\" + path;
        }

        static IEnumerable<FolderItem> ListWindows(string folder)
        {
            const int Folder = 0x10, Sparse = 0x200, Link = 0x400, Compressed = 0x800;
            const int Online = 0x1000 | 0x40000 | 0x400000;         // kept online only, so takes no space here
            const uint Junction = 0xA0000003, SymbolicLink = 0xA000000C;
            FindData data;
            IntPtr handle = FindFirstFileExW(Long(folder.TrimEnd('\\') + @"\*"), 1, out data, 0, IntPtr.Zero, 2);
            if (handle == new IntPtr(-1)) yield break;      // empty, or not allowed to look
            try
            {
                do
                {
                    if (data.Name == "." || data.Name == "..") continue;
                    bool isFolder = (data.Attributes & Folder) != 0;
                    var item = new FolderItem { Name = data.Name, IsFolder = isFolder,
                        // Cloud folders such as OneDrive also carry the link attribute, so the type is checked.
                        IsLink = (data.Attributes & Link) != 0 && (data.LinkType == Junction || data.LinkType == SymbolicLink) };
                    if (!isFolder && (data.Attributes & Online) == 0)
                    {
                        item.Size = ((long)data.SizeHigh << 32) | data.SizeLow;
                        if ((data.Attributes & (Sparse | Compressed)) != 0)
                        {
                            uint high, low = GetCompressedFileSizeW(Long(folder.TrimEnd('\\') + "\\" + data.Name), out high);
                            if (low != uint.MaxValue || Marshal.GetLastWin32Error() == 0) item.Size = ((long)high << 32) | low;
                        }
                    }
                    yield return item;
                }
                while (FindNextFileW(handle, out data));
            }
            finally { FindClose(handle); }
        }

        // Used only when testing away from Windows.
        static IEnumerable<FolderItem> ListOther(string folder)
        {
            foreach (FileSystemInfo entry in new DirectoryInfo(folder).GetFileSystemInfos())
            {
                var file = entry as FileInfo;
                bool link = (entry.Attributes & FileAttributes.ReparsePoint) != 0;
                yield return new FolderItem { Name = entry.Name, IsFolder = file == null, IsLink = link, Size = file == null || link ? 0 : file.Length };
            }
        }

        // ---- Where games and apps live

        // The library folders listed in Steam's libraryfolders.vdf, in the new and old layouts.
        public static IEnumerable<string> SteamLibraries(string vdf)
        {
            return Regex.Matches(vdf ?? "", "^\\s*\"(?:path|\\d+)\"\\s+\"((?:[^\"\\\\]|\\\\.)*[\\\\/](?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Multiline)
                .Cast<Match>().Select(m => m.Groups[1].Value.Replace("\\\\", "\\"));
        }

        // The install folder recorded in one of Epic's manifest files.
        public static string EpicFolder(string manifest)
        {
            try
            {
                var data = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(manifest) as Dictionary<string, object>;
                object place;
                return data != null && data.TryGetValue("InstallLocation", out place) ? place as string : null;
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        static string Env(Environment.SpecialFolder folder) { return Environment.GetFolderPath(folder); }

        // A recorded path without stray spaces or quotes, or null if it cannot name a folder.
        public static string Clean(string folder)
        {
            if (folder == null) return null;
            string clean = folder.Trim().Trim('"').Trim();
            return clean.Length == 0 || clean.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ? null : clean;
        }

        // A detected game folder is ignored if it is a whole drive or a shared system folder.
        public static bool UsableGameFolder(string folder, IEnumerable<string> shared)
        {
            string clean = Clean(folder);
            if (clean == null) return false;
            string tidy = Tidy(clean);
            if (tidy.Length == 0 || tidy.EndsWith(":") || !Path.IsPathRooted(clean)) return false;
            return !shared.Select(Tidy).Contains(tidy);
        }

        // Whether a folder is on the drive with this name.
        public static bool IsOn(string folder, string drive)
        {
            return (Tidy(folder) + Path.DirectorySeparatorChar).StartsWith(Tidy(drive) + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        }

        // Game folders from the launchers' own records and their usual locations. Some games can be missed.
        public static List<string> GameFolders(IEnumerable<string> drives)
        {
            var found = new List<string>();
            Action<Action> attempt = look => { try { look(); } catch (Exception) { } };      // a launcher's records may be missing or damaged
            Action<string> steam = library => { found.Add(Path.Combine(library, @"steamapps\common")); found.Add(Path.Combine(library, @"steamapps\workshop")); found.Add(Path.Combine(library, @"steamapps\downloading")); };

            attempt(() =>
            {
                var installs = new[] {
                    Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string,
                    Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string };
                foreach (string install in installs.Where(i => !string.IsNullOrEmpty(i)).Select(i => i.Replace('/', '\\')))
                {
                    attempt(() => steam(install));
                    attempt(() =>
                    {
                        string vdf = Path.Combine(install, @"steamapps\libraryfolders.vdf");
                        if (File.Exists(vdf)) foreach (string library in SteamLibraries(File.ReadAllText(vdf))) attempt(() => steam(library));
                    });
                }
            });
            attempt(() =>
            {
                string manifests = Path.Combine(Env(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
                if (Directory.Exists(manifests)) foreach (string file in Directory.GetFiles(manifests, "*.item")) attempt(() => found.Add(EpicFolder(File.ReadAllText(file))));
            });
            // GOG, Ubisoft and Blizzard record each game's folder in the registry.
            Action<string, string, Func<RegistryKey, bool>> registry = (path, value, wanted) => attempt(() =>
            {
                foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
                    using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (RegistryKey list = machine.OpenSubKey(path))
                    {
                        if (list == null) continue;
                        foreach (string name in list.GetSubKeyNames())
                            using (RegistryKey game = list.OpenSubKey(name))
                                if (game != null && wanted(game)) found.Add(game.GetValue(value) as string);
                    }
            });
            registry(@"SOFTWARE\GOG.com\Games", "path", k => true);
            registry(@"SOFTWARE\Ubisoft\Launcher\Installs", "InstallDir", k => true);
            registry(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", "InstallLocation", k =>
                Convert.ToString(k.GetValue("Publisher")) == "Blizzard Entertainment" && Convert.ToString(k.GetValue("DisplayName")) != "Battle.net");

            foreach (string drive in drives)
                foreach (string usual in new[] { "XboxGames", "Riot Games", @"SteamLibrary\steamapps\common", @"Program Files\EA Games", @"Program Files (x86)\Origin Games", @"Program Files\Rockstar Games" })
                    found.Add(Path.Combine(drive, usual));
            attempt(() =>
            {
                string local = Env(Environment.SpecialFolder.LocalApplicationData), roaming = Env(Environment.SpecialFolder.ApplicationData);
                found.Add(Path.Combine(local, "FiveM")); found.Add(Path.Combine(local, "Roblox")); found.Add(Path.Combine(roaming, ".minecraft"));
            });

            var shared = new[] { Env(Environment.SpecialFolder.Windows), Env(Environment.SpecialFolder.ProgramFiles), Env(Environment.SpecialFolder.ProgramFilesX86), Env(Environment.SpecialFolder.UserProfile) };
            return found.Select(Clean).Where(f => f != null && UsableGameFolder(f, shared)).ToList();
        }

        // Program Files on every drive, and each person's app data apart from temporary files.
        public static List<string> AppFolders(IEnumerable<string> drives)
        {
            var found = new List<string>();
            foreach (string drive in drives)
                foreach (string name in new[] { "Program Files", "Program Files (x86)" }) found.Add(Path.Combine(drive, name));
            foreach (string profile in Profiles())
                foreach (string name in new[] { "Local", @"Local\Programs", "LocalLow", "Roaming" }) found.Add(Path.Combine(profile, "AppData", name));
            return found;
        }

        static IEnumerable<string> Profiles()
        {
            try
            {
                string mine = Env(Environment.SpecialFolder.UserProfile);
                string all = string.IsNullOrEmpty(mine) ? null : Path.GetDirectoryName(mine);
                return all == null ? new string[0] : Directory.GetDirectories(all);
            }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }

        // Counted as "Windows and other" without being read.
        public static List<string> Skipped(string root)
        {
            var skip = new List<string> { Env(Environment.SpecialFolder.Windows), Path.Combine(root, "$Recycle.Bin"), Path.Combine(root, "System Volume Information"), Path.Combine(root, "Windows.old") };
            skip.AddRange(Profiles().Select(p => Path.Combine(p, "AppData", "Local", "Temp")));
            return skip;
        }

        public static List<DriveFigures> Drives()
        {
            var result = new List<DriveFigures>();
            foreach (DriveInfo d in DriveInfo.GetDrives())
                try { if (d.DriveType == DriveType.Fixed && d.IsReady && d.TotalSize > 0) result.Add(new DriveFigures { Name = d.Name, Total = d.TotalSize, Free = d.TotalFreeSpace }); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            return result;
        }
    }

    // The last scan of each drive, kept so it can be shown next time. It holds folder paths, so
    // Settings has a button to delete it.
    public static class SavedScans
    {
        public class SavedDrive
        {
            public string Name, On;
            public long Total, ScannedUsed;
            public bool Outdated;
            public long[] Bytes;
            public List<StoreItem> Games, Apps;
        }
        public class SavedFile { public int Version; public List<SavedDrive> Drives; }

        const int MostItems = 3000;
        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        static List<StoreItem> Top(List<StoreItem> items) { return (items ?? new List<StoreItem>()).Take(MostItems).ToList(); }

        public static void Save(string file, IEnumerable<DriveFigures> drives)
        {
            var data = new SavedFile
            {
                Version = 1,
                Drives = drives.Where(d => d.Bytes != null).Select(d => new SavedDrive
                {
                    Name = d.Name, Total = d.Total, ScannedUsed = d.ScannedUsed, Outdated = d.Outdated, Bytes = d.Bytes,
                    On = d.ScannedOn == default(DateTime) ? null : d.ScannedOn.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                    Games = Top(d.Games), Apps = Top(d.Apps)
                }).ToList()
            };
            string temp = file + ".tmp";
            File.WriteAllText(temp, Json().Serialize(data));
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }

        static List<StoreItem> Valid(List<StoreItem> items)
        {
            return (items ?? new List<StoreItem>()).Where(i => i != null && !string.IsNullOrEmpty(i.Name) && i.Size > 0).OrderByDescending(i => i.Size).ToList();
        }

        // Nothing wrong with the file can stop the app: whatever cannot be read is ignored.
        public static List<DriveFigures> Load(string file)
        {
            var result = new List<DriveFigures>();
            try
            {
                if (!File.Exists(file)) return result;
                SavedFile data = Json().Deserialize<SavedFile>(File.ReadAllText(file));
                if (data == null || data.Version != 1 || data.Drives == null) return result;
                int kinds = Enum.GetValues(typeof(StoreKind)).Length;
                foreach (SavedDrive d in data.Drives)
                {
                    if (d == null || string.IsNullOrEmpty(d.Name) || d.Total <= 0 || d.ScannedUsed < 0 || d.Bytes == null || d.Bytes.Length != kinds || d.Bytes.Any(b => b < 0)) continue;
                    var figures = new DriveFigures
                    {
                        Name = d.Name, Total = d.Total, Free = Math.Max(0, d.Total - d.ScannedUsed), ScannedUsed = d.ScannedUsed,
                        Outdated = d.Outdated, Bytes = d.Bytes, FromSaved = true, Games = Valid(d.Games), Apps = Valid(d.Apps)
                    };
                    DateTime when;
                    if (DateTime.TryParse(d.On, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out when)) figures.ScannedOn = when.ToUniversalTime();
                    result.Add(figures);
                }
            }
            catch (Exception) { return new List<DriveFigures>(); }
            return result;
        }
    }
}
