// Automated checks for the toolkit's logic. They use a pretend Windows, so no real settings
// are changed. Run test.sh (Linux with Mono).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using GamingToolkit;

class Fake : ISystem
{
    public string plan = "11111111-2222-3333-4444-555555555555";
    public bool failPlan, failStop;
    public Dictionary<string, int> reg = new Dictionary<string, int> { { "AutoGameModeEnabled", 0 } };
    public Dictionary<string, string> svc = new Dictionary<string, string> { { "SysMain", "Running" }, { "A", "Running" }, { "WSearch", "Running" }, { "DoSvc", "Stopped" } };
    // Which services depend directly on which.
    public Dictionary<string, string[]> needs = new Dictionary<string, string[]> { { "SysMain", new[] { "A" } } };
    public Plan GetActivePlan() { return new Plan { Guid = plan, Name = "Custom" }; }
    public bool SetPlan(string g) { if (failPlan) return false; plan = g; return true; }
    public HashSet<string> unusual = new HashSet<string>();
    public bool GameBarValueIsUnusual(string n) { return unusual.Contains(n); }
    public int? GetGameBarValue(string n) { return reg.ContainsKey(n) ? (int?)reg[n] : null; }
    public void SetGameBarValue(string n, int v) { reg[n] = v; }
    public void DeleteGameBarValue(string n) { reg.Remove(n); }
    public HashSet<string> unreadable = new HashSet<string>();
    public string ServiceStatus(string n) { return unreadable.Contains(n) ? Toolkit.Unreadable : svc.ContainsKey(n) ? svc[n] : null; }
    public List<string> RunningDependents(string n) { return needs.ContainsKey(n) ? needs[n].Where(d => svc[d] == "Running").ToList() : new List<string>(); }
    public void StopService(string n) { if (failStop) throw new Exception("denied"); Stop(n, new HashSet<string>()); }
    void Stop(string n, HashSet<string> seen) { if (!seen.Add(n)) return; if (needs.ContainsKey(n)) foreach (string d in needs[n]) Stop(d, seen); svc[n] = "Stopped"; }
    public void StartService(string n) { svc[n] = "Running"; }
}

static class Tests
{
    static int failed, passed;
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (ok) passed++; else failed++; }
    static bool Throws<T>(Action a) where T : Exception { try { a(); } catch (T) { return true; } return false; }
    static void Link(string target, string link) { Process.Start("ln", "-s \"" + target + "\" \"" + link + "\"").WaitForExit(); }
    static void Write(string path) { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, "x"); }
    static void Age(string path) { File.SetLastWriteTime(path, DateTime.Now.AddDays(-30)); }

    static int Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "toolkit-tests-" + Guid.NewGuid().ToString("N"));
        try { Run(dir); }
        finally { try { Directory.Delete(dir, true); } catch { } }
        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    static void Run(string dir)
    {
        var f = new Fake(); var k = new Toolkit(f, Path.Combine(dir, "data"));
        int problems = 0; k.Failed = () => problems++;
        const string original = "11111111-2222-3333-4444-555555555555";

        // ---- Power plan
        f.failPlan = true; k.SetHighPerformance(); k.SetBalanced();
        Check("failed plan change leaves no backup", !k.LoadState().Pending);
        Check("failed plan change is reported", problems == 2);
        f.failPlan = false; problems = 0;
        k.SetHighPerformance(); k.SetHighPerformance();
        Check("original plan saved", k.LoadState().PowerPlan == original);
        k.RestorePowerPlan(); Check("original plan restored", f.plan == original && !k.LoadState().Pending);
        k.SetBalanced(); Check("Balanced also saves the original plan", f.plan == Toolkit.Balanced && k.LoadState().PowerPlan == original);
        k.SetHighPerformance(); Check("first original is kept", k.LoadState().PowerPlan == original);
        k.RestorePowerPlan(); Check("restore after two changes", f.plan == original);
        f.plan = Toolkit.Balanced; k.SetBalanced(); Check("already Balanced saves nothing", !k.LoadState().Pending);
        f.plan = Toolkit.HighPerf; k.SetBalanced(); k.SetHighPerformance();
        Check("returning to the original clears the backup", !k.LoadState().Pending);
        Check("successful changes report no problems", problems == 0);

        // ---- Game Mode
        k.EnableGameMode(); k.EnableGameMode();
        Check("game mode saved once", f.reg["AllowAutoGameMode"] == 1 && k.LoadState().Registry.Count == 2);
        k.RestoreRegistry();
        Check("game mode restored", f.reg["AutoGameModeEnabled"] == 0 && !f.reg.ContainsKey("AllowAutoGameMode") && !k.LoadState().Pending);
        problems = 0; f.unusual.Add("AutoGameModeEnabled"); k.EnableGameMode();
        Check("unexpected Game Mode value left alone", f.reg["AutoGameModeEnabled"] == 0 && f.reg["AllowAutoGameMode"] == 1 && problems == 1 && k.LoadState().Registry.Count == 1);
        k.RestoreRegistry(); f.unusual.Clear(); problems = 0;
        Check("only the changed value restored", f.reg["AutoGameModeEnabled"] == 0 && !f.reg.ContainsKey("AllowAutoGameMode") && !k.LoadState().Pending);

        // ---- Services
        k.StopService("SysMain"); k.StopService("SysMain");
        Check("service and dependent saved", string.Join(",", k.LoadState().Services) == "SysMain,A");
        k.RestoreServices(); Check("services restored", f.svc["SysMain"] == "Running" && f.svc["A"] == "Running" && !k.LoadState().Pending);
        f.svc["B"] = "Running"; f.svc["C"] = "Running";
        f.needs["A"] = new[] { "B" }; f.needs["B"] = new[] { "C", "SysMain" };       // three deep, with a loop
        k.StopService("SysMain");
        Check("dependents of dependents saved", string.Join(",", k.LoadState().Services) == "SysMain,A,B,C");
        k.RestoreServices(); Check("whole chain restored", new[] { "SysMain", "A", "B", "C" }.All(n => f.svc[n] == "Running"));
        problems = 0; f.failStop = true; k.StopService("SysMain"); f.failStop = false;
        Check("refused stop leaves no backup and is reported", !k.LoadState().Pending && problems == 1);
        problems = 0; f.unreadable.Add("WSearch"); k.StopService("WSearch"); f.unreadable.Clear();
        Check("service that cannot be checked is left alone", f.svc["WSearch"] == "Running" && !k.LoadState().Pending && problems == 1);
        problems = 0;

        // ---- Backup file
        File.WriteAllText(k.StateFile, "junk{");
        Check("damaged backup stops changes", Throws<InvalidDataException>(() => k.LoadState()));
        File.Delete(k.StateFile);

        // ---- Cleanup
        string root = Path.Combine(dir, "clean"), outside = Path.Combine(dir, "outside");
        Write(root + "/old/a"); Write(root + "/new/b"); Write(outside + "/k"); Age(root + "/old/a"); Age(outside + "/k");
        Directory.SetLastWriteTime(root + "/old", DateTime.Now.AddDays(-30));
        Link(outside, root + "/link");
        int deleted, skipped; long bytes;
        Cleaner.Delete(Cleaner.Scan(new CleanTarget { Path = root, Recurse = true, AgeHours = 24 }), out deleted, out skipped, out bytes);
        Check("only old files removed", deleted == 1 && !Directory.Exists(root + "/old") && File.Exists(root + "/new/b") && File.Exists(outside + "/k"));
        Check("linked folder not scanned", Cleaner.Scan(new CleanTarget { Path = root + "/link", Recurse = true }).Files.Count == 0);
        Check("relative path ignored", Cleaner.Scan(new CleanTarget { Path = "Temp", Recurse = true }).Files.Count == 0);

        // A folder or file swapped for a link AFTER scanning must not be followed.
        string swap = Path.Combine(dir, "swap"), victim = Path.Combine(dir, "victim");
        Write(swap + "/cache/deep/file"); Write(swap + "/plain"); Write(swap + "/stays/ok"); Write(victim + "/deep/file"); Write(victim + "/plain");
        var scan = Cleaner.Scan(new CleanTarget { Path = swap, Recurse = true });
        Directory.Move(swap + "/cache", swap + "/moved"); Link(victim, swap + "/cache");
        File.Delete(swap + "/plain"); Link(victim + "/plain", swap + "/plain");
        Cleaner.Delete(scan, out deleted, out skipped, out bytes);
        Check("swapped folder not followed", File.Exists(victim + "/deep/file"));
        Check("swapped file not followed", File.Exists(victim + "/plain") && skipped == 2);
        Check("other files still cleaned", deleted == 1 && !File.Exists(swap + "/stays/ok"));
        Write(dir + "/root2/x"); scan = Cleaner.Scan(new CleanTarget { Path = dir + "/root2", Recurse = true });
        Directory.Move(dir + "/root2", dir + "/root2old"); Link(victim, dir + "/root2"); Write(victim + "/x");
        Cleaner.Delete(scan, out deleted, out skipped, out bytes);
        Check("swapped top folder not followed", File.Exists(victim + "/x") && deleted == 0);
        Check("paths outside the scanned folder refused", !Cleaner.StillSafe(victim + "/x", new[] { swap }) && !Cleaner.StillSafe(swap + "/../victim/x", new[] { swap }) && !Cleaner.StillSafe(swap + "extra/x", new[] { swap }));

        // ---- FiveM
        string local = Path.Combine(dir, "local"), app = local + "/FiveM/FiveM.app", data = app + "/data";
        string[] gone = { "server-cache/files/a", "server-cache/b", "server-cache-priv/c", "cache/browser/d", "cache/subprocess/e" };
        string[] kept = { "server-cache/game/f", "cache/game/g", "game-storage/h", "cache/i", "j" };
        foreach (string p in gone.Concat(kept)) Write(data + "/" + p);
        Check("FiveM folder recognised", new[] { app, local + "/FiveM", data }.All(p => Path.GetFullPath(Cleaner.ResolveFiveM(p) ?? "/") == Path.GetFullPath(app)));
        Check("other folders refused", Cleaner.ResolveFiveM(dir) == null && Cleaner.ResolveFiveM(outside) == null && Cleaner.ResolveFiveM("FiveM.app") == null && Cleaner.ResolveFiveM(null) == null);
        System.Threading.Thread.Sleep(50);
        Cleaner.Delete(Cleaner.Scan(Cleaner.FiveMAt(app)), out deleted, out skipped, out bytes);
        Check("FiveM cache cleared", deleted == 5 && gone.All(p => !File.Exists(data + "/" + p)));
        Check("FiveM game files kept", kept.All(p => File.Exists(data + "/" + p)));
        Check("FiveM missing is harmless", Cleaner.Scan(Cleaner.FiveM(dir + "/none")).Files.Count == 0 && Cleaner.Scan(Cleaner.FiveMAt(null)).Files.Count == 0);

        // ---- Which programs may be closed
        const string win = @"C:\Windows";
        Check("normal program may be closed", ProcessRules.MayClose("Discord", @"C:\Users\a\AppData\Local\Discord\Discord.exe", win) && ProcessRules.MayClose("Spotify", @"C:\Program Files\WindowsApps\Spotify.exe", win));
        Check("Windows location refused whatever the name", !ProcessRules.MayClose("Discord", @"c:\windows\System32\Discord.exe", win));
        Check("security, anti-cheat and graphics refused", !ProcessRules.MayClose("thing", @"C:\Program Files\Windows Defender\thing.exe", win) && new[] { "vgtray", "EasyAntiCheat", "nvcontainer", "explorer", "MsMpEng" }.All(n => !ProcessRules.MayClose(n, @"C:\x\a.exe", win)));
        Check("unknown location refused", !ProcessRules.MayClose("Discord", null, win));
        Check("Intel graphics processes refused", new[] { "igfxEM", "IGCC", "IGCCTray", "IntelGraphicsSoftware", "IntelGraphicsSoftware.Service", "OneApp.IGCC.WinService", "IntelCpHDCPSvc", "IntelCpHeciSvc", "PresentMonService" }.All(n => !ProcessRules.MayClose(n, @"C:\Program Files\Intel\a.exe", win)));

        // ---- Program descriptions are remembered
        int reads = 0; var stamp = new DateTime(2026, 1, 1);
        var cache = new DescriptionCache(p => "read " + ++reads, p => stamp);
        Check("description read once", cache.Get("a.exe") == "read 1" && cache.Get("A.EXE") == "read 1" && reads == 1);
        stamp = stamp.AddDays(1);
        Check("read again after the file changes", cache.Get("a.exe") == "read 2");
        var blind = new DescriptionCache(p => "read " + ++reads, p => { throw new IOException(); });
        Check("not remembered if the file cannot be checked", blind.Get("b") == "read 3" && blind.Get("b") == "read 4");

        // ---- Open and background apps
        Func<int, string, bool, string, string, ProcInfo> pi = (id, n, window, path, description) => new ProcInfo { Id = id, Name = n, HasWindow = window, Path = path, Description = description };
        var list = new List<ProcInfo> {
            pi(1, "chrome", false, @"C:\Program Files\chrome.exe", "Google Chrome"), pi(2, "chrome", true, @"C:\Program Files\chrome.exe", "Google Chrome"),
            pi(3, "notepad", true, @"C:\Windows\notepad.exe", "Notepad"), pi(4, "tray", false, @"C:\Tools\tray.exe", "Tray Tool"),
            pi(5, "svc", false, @"C:\Windows\System32\svc.exe", "Svc"), pi(6, "msedgewebview2", false, @"C:\Program Files\w.exe", "WebView"),
            pi(7, "unknown", false, null, null), pi(8, "Discord", false, @"C:\d\Discord.exe", "Discord"), pi(9, "me", false, @"C:\me.exe", "Me") };
        var found = OpenApps.Find(list, p => p.Name == "Discord", new[] { "Discord" }, win, 9);
        Check("window apps found", string.Join(",", found.Where(a => !a.Background).Select(a => a.Name)) == "Google Chrome");
        Check("background apps found safely", string.Join(",", found.Where(a => a.Background).Select(a => a.Name)) == "Tray Tool");

        // ---- Programs with the same file name
        var twins = new List<ProcInfo> {
            pi(1, "launcher", true, @"C:\Games\Alpha\launcher.exe", "Launcher"), pi(2, "launcher", true, @"C:\Games\Beta\launcher.exe", "Launcher"),
            pi(3, "chat", false, @"C:\Users\a\Chat\app-1.0.5\chat.exe", "Chat") };
        var both = OpenApps.Find(twins, p => false, new string[0], win, 0);
        Check("same file name listed separately", both.Count == 3 && both.Count(a => a.Process == "launcher") == 2 && both.Select(a => a.Name).Distinct().Count() == 3);
        Check("each matches only its own folder", InstallPlace.Matches(twins[0], "launcher", @"C:\Games\Alpha") && !InstallPlace.Matches(twins[1], "launcher", @"C:\Games\Alpha"));
        Check("recognised after an update", InstallPlace.Matches(twins[2], "chat", @"C:\Users\a\Chat\app-1.0.4"));
        Check("Store and hashed folders ignore versions", InstallPlace.Key(@"C:\W\Music_1.2.3.0_x64__abc") == InstallPlace.Key(@"C:\W\Music_1.3.0.1_x64__abc") && InstallPlace.Key(@"C:\R\version-0a1b2c3d4e5f") == InstallPlace.Key(@"C:\R\version-ffff0000aaaa"));
        Func<CustomApp, List<ProcInfo>, bool, bool> learn = (entry, running, exists) => { var doubt = new List<string>(); InstallPlace.Learn(new[] { entry }, running, win, d => exists, doubt); return doubt.Count == 0; };
        var old = new CustomApp { Name = "Chat", Process = "chat" };
        Check("1.0.2 entry learns its folder", learn(old, twins, true) && old.Folder == @"C:\Users\a\Chat\app-1.0.5" && old.Description == "Chat");
        var vague = new CustomApp { Name = "Something", Process = "launcher" };
        Check("two possible programs: neither chosen", !learn(vague, twins, true) && vague.Folder == null);
        var shifted = new CustomApp { Name = "Chat", Process = "chat", Folder = @"D:\Old\Chat", Description = "Chat" };
        learn(shifted, twins, true); bool stayed = shifted.Folder == @"D:\Old\Chat";
        learn(shifted, twins, false);
        Check("followed only once the old folder has gone", stayed && shifted.Folder == @"C:\Users\a\Chat\app-1.0.5");
        var other = new CustomApp { Name = "Other", Process = "chat", Folder = @"D:\Other", Description = "Other tool" };
        learn(other, twins, false);
        Check("different program not adopted", other.Folder == @"D:\Other");

        // ---- Version-numbered folders
        Check("side by side copies stay separate", InstallPlace.Key(@"C:\P\Python\3.11") != InstallPlace.Key(@"C:\P\Python\3.12") && InstallPlace.Key(@"C:\J\jdk-17.0.2\bin") != InstallPlace.Key(@"C:\J\jdk-21.0.1\bin"));
        Check("self-updating folders still match", InstallPlace.Key(@"C:\U\Chat\app-1.0.4") == InstallPlace.Key(@"C:\U\Chat\app-1.0.5") && InstallPlace.Key(@"C:\U\Web\1.2.3.4") == InstallPlace.Key(@"C:\U\Web\1.2.4.0"));
        var jdkNow = new List<ProcInfo> { pi(1, "java", false, @"C:\J\jdk-21.0.1\bin\java.exe", "Java") };
        var jdk = new CustomApp { Name = "Java", Process = "java", Folder = @"C:\J\jdk-17.0.2\bin" };
        learn(jdk, jdkNow, true); bool unmoved = jdk.Folder.Contains("17");
        learn(jdk, jdkNow, false);
        Check("renumbered folder followed once the old one has gone", unmoved && jdk.Folder == @"C:\J\jdk-21.0.1\bin");

        // ---- Performance check
        Func<int, int, CheckLevel> rate = (now, most) => PerformanceChecks.Screen(new ScreenInfo { Current = now, Highest = most }, "Screen").State;
        Check("refresh rate judged", rate(165, 165) == CheckLevel.Good && rate(59, 60) == CheckLevel.Good && rate(60, 144) == CheckLevel.Warn && rate(1, 60) == CheckLevel.Unknown && rate(60, 0) == CheckLevel.Unknown);
        Check("no screens reported", PerformanceChecks.Screens(new List<ScreenInfo>()).Single().State == CheckLevel.Unknown);
        Func<int, int, CheckLevel> ram = (speed, type) => PerformanceChecks.Memory(new[] { new MemoryStick { Speed = speed, Type = type } }).State;
        Check("DDR4 speeds judged", ram(2133, 26) == CheckLevel.Warn && ram(2666, 26) == CheckLevel.Warn && ram(3200, 26) == CheckLevel.Good);
        Check("DDR5 speeds judged", ram(4800, 34) == CheckLevel.Warn && ram(6000, 34) == CheckLevel.Good);
        Check("unknown memory not judged", ram(0, 26) == CheckLevel.Unknown && ram(3200, 0) == CheckLevel.Unknown && ram(6400, 35) == CheckLevel.Unknown && PerformanceChecks.Memory(new MemoryStick[0]).State == CheckLevel.Unknown);
        Check("slowest module counts", PerformanceChecks.Memory(new[] { new MemoryStick { Speed = 3600, Type = 26 }, new MemoryStick { Speed = 2133, Type = 26 } }).State == CheckLevel.Warn);

        // ---- Storage
        Check("file types recognised", StorageScan.KindOf("a.JPG") == StoreKind.Photos && StorageScan.KindOf("a.b.mp4") == StoreKind.Videos && StorageScan.KindOf("a.docx") == StoreKind.Documents && StorageScan.KindOf("a.dll") == StoreKind.Other && StorageScan.KindOf("noextension") == StoreKind.Other);
        string disk = Path.Combine(dir, "disk");
        Action<string, int> put = (name, size) => { string p = Path.Combine(disk, name); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllBytes(p, new byte[size]); };
        put("pics/a.jpg", 10); put("films/b.mkv", 20); put("work/c.pdf", 30); put("apps/tool.exe", 40); put("apps/help.pdf", 1); put("apps/steam/common/game.pak", 50); put("apps/steam/common/intro.mp4", 2); put("win/wall.jpg", 70); put("misc/x.bin", 5);
        System.Diagnostics.Process.Start("ln", "-s \"" + Path.Combine(disk, "films") + "\" \"" + Path.Combine(disk, "shortcut") + "\"").WaitForExit();
        var figures = new DriveFigures { Name = "disk", Total = 1000, Free = 700 };
        Func<Func<bool>, bool> sweep = cancel => StorageScan.Scan(figures, disk, new[] { Path.Combine(disk, "apps/steam/common") }, new[] { Path.Combine(disk, "apps") },
            new[] { Path.Combine(disk, "win") }, StorageScan.List, p => { }, cancel);
        Check("cancelled scan gives nothing", !sweep(() => true) && figures.Bytes == null);
        Check("storage sorted into sections", sweep(() => false) && string.Join(",", figures.Bytes) == "52,41,20,10,30,147");
        Check("sections add up to used space", figures.Bytes.Sum() == figures.Used);
        Check("over-counted sections scaled down", StorageScan.Settle(new long[] { 150, 50, 0, 0, 0, 9 }, 100).SequenceEqual(new long[] { 75, 25, 0, 0, 0, 0 }));
        var libraries = StorageScan.SteamLibraries("\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Steam\"\n\t\t\"apps\"\n\t\t{\n\t\t\t\"228980\"\t\t\"123456\"\n\t\t}\n\t}\n\t\"1\"\t\t\"D:\\\\Games\\\\Lib\"\n}").ToList();
        Check("Steam libraries read", libraries.SequenceEqual(new[] { @"C:\Steam", @"D:\Games\Lib" }));
        Check("Epic manifest read", StorageScan.EpicFolder("{\"InstallLocation\":\"D:\\\\Epic\\\\Game\"}") == @"D:\Epic\Game" && StorageScan.EpicFolder("junk{") == null && StorageScan.EpicFolder("{}") == null);

        // ---- Space since a scan
        var old1 = new DriveFigures { Total = 100L << 30, Free = 40L << 30, ScannedUsed = 60L << 30, Bytes = new long[] { 20L << 30, 10L << 30, 0, 0, 0, 30L << 30 } };
        Check("fresh scan not marked", !old1.Changed && !new DriveFigures { Total = 5 }.Changed);
        old1.Free -= 1L << 29; bool small = old1.Changed; old1.Free -= 1L << 30;
        Check("scan marked after more than 1 GB", !small && old1.Changed);
        old1.Free = 40L << 30; old1.Outdated = true;
        Check("scan marked after folders change", old1.Changed);

        // ---- Largest games and apps
        string big = Path.Combine(dir, "big");
        Action<string, int> add = (name, size) => { string p = Path.Combine(big, name); Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllBytes(p, new byte[size]); };
        add("steamapps/common/Alpha/a.pak", 500); add("steamapps/common/Alpha/data/b.pak", 100); add("steamapps/common/Beta/b.exe", 300); add("steamapps/common/note.txt", 5);
        add("steamapps/workshop/mods/m", 40); add("Epic/Gamma/g.bin", 200); add("Mine/Delta/d.bin", 70); add("Mine/Epsilon/e.bin", 60); add("Solo/solo.exe", 80); add("Solo/bin/x.dll", 20);
        add("Pile/setup.exe", 1); add("Pile/Zeta/z", 9); add("Chosen/data/server-cache/f", 33);
        add("Program Files/Tool/t.dll", 90); add("Program Files/read.me", 2); add("AppData/Local/Tool/more", 30); add("AppData/Local/Programs/Editor/e", 50);
        add("AppData/Local/Chat/c", 25); add("Program Files/EA Games/Racer/r", 150); add("photo.jpg", 15);
        Func<string, string> at = p => Path.Combine(big, p);
        var detected = new List<string> { at("steamapps/common"), at("steamapps/workshop"), at("Epic/Gamma"), at("Program Files/EA Games"), at("Chosen") };
        var byHand = new List<string> { at("Mine"), at("Solo"), at("Pile"), at("Epic/Gamma") };
        var found2 = new DriveFigures { Name = big, Total = 100000, Free = 1000 };
        var where = new[] { at("Program Files"), at("AppData/Local"), at("AppData/Local/Programs") };
        StorageScan.Scan(found2, big, detected.Concat(byHand), where, new string[0], StorageScan.List, p => { }, () => false, StorageScan.Libraries(detected, byHand));
        Func<List<StoreItem>, string> told = items => string.Join(",", items.Select(i => i.Name + "=" + i.Size));
        Check("games listed largest first", told(found2.Games) == "Alpha=600,Beta=300,Gamma=200,Racer=150,Solo=100,Delta=70,Epsilon=60,Steam Workshop=40,Chosen=33,Zeta=9,Other files in common=5,Other files in Pile=1");
        Check("apps listed with parts put together", told(found2.Apps) == "Tool=120,Editor=50,Chat=25,Other files in Program Files=2");
        Check("folder is where most of it is", found2.Apps[0].Folder.EndsWith("Program Files" + Path.DirectorySeparatorChar + "Tool"));
        Check("lists add up to the sections", found2.Games.Sum(i => i.Size) == found2.Bytes[0] && found2.Apps.Sum(i => i.Size) == found2.Bytes[1]);
        var tight = new DriveFigures { Name = big, Total = 1000, Free = 215 };
        StorageScan.Scan(tight, big, detected.Concat(byHand), where, new string[0], StorageScan.List, p => { }, () => false, StorageScan.Libraries(detected, byHand));
        Check("lists scaled down with the sections", tight.Games.Sum(i => i.Size) <= tight.Bytes[0] && tight.Apps.Sum(i => i.Size) <= tight.Bytes[1] && tight.Games[0].Size < 600);
        Check("libraries recognised", new[] { @"D:\SteamLibrary\steamapps\common", @"C:\XboxGames", @"C:\Riot Games\", @"C:\Program Files\EA Games" }.All(StorageScan.IsLibrary)
            && !new[] { @"C:\common", @"D:\steamapps\workshop", @"D:\Epic\Game", "" }.Any(StorageScan.IsLibrary));
        var kinds = StorageScan.Libraries(new[] { @"D:\Epic\Game", @"C:\XboxGames" }, new[] { @"d:\epic\game", @"E:\Games", @"C:\Users\a\FiveM\FiveM.app" });
        Check("single games not treated as libraries", kinds.SequenceEqual(new[] { @"C:\XboxGames", @"E:\Games" }));

        // ---- Unusual launcher paths
        Check("recorded paths tidied", StorageScan.Clean("  \"C:\\Games\\One\"  ") == @"C:\Games\One" && StorageScan.Clean("bad\0path") == null && StorageScan.Clean(" \"\" ") == null && StorageScan.Clean(null) == null);
        Check("unusable paths ignored without failing", !StorageScan.UsableGameFolder("/a\0b", new string[0]) && !StorageScan.UsableGameFolder(null, new string[0]) && StorageScan.UsableGameFolder(" /games/x ", new string[0]));
        Check("folder matched to its drive", StorageScan.IsOn("/games/x", "/") && StorageScan.IsOn("/mnt/d/Games", "/mnt/d/") && !StorageScan.IsOn("/mnt/dd/Games", "/mnt/d") && !StorageScan.IsOn(@"\\server\share", "/mnt/d"));

        // ---- Long folder names
        Func<string, bool> twenty = t => t.Length <= 20;
        string shortened = Shorten.Middle(@"D:\A very long folder\another one\Final Game", twenty);
        Check("long path shortened in the middle", shortened.Length == 20 && shortened.StartsWith(@"D:\") && shortened.EndsWith("Final Game") && shortened.Contains("...") && Shorten.Middle("short", twenty) == "short");
        Check("nothing fits: still safe", Shorten.Middle("abcdef", t => false) == "...");
        Check("tooltip breaks between folders", Shorten.Lines(@"C:\aaaa\bbbb\cccc", 9) == "C:\\aaaa\\\nbbbb\\cccc");

        // ---- 1.1.2: Documents, unread folders, Store apps
        string ztree = Path.Combine(dir, "ztree");
        Action<string, int> zput = (name, size) => { string zf = Path.Combine(ztree, name); Directory.CreateDirectory(Path.GetDirectoryName(zf)); File.WriteAllBytes(zf, new byte[size]); };
        zput("Documents/notes.txt", 10); zput("Documents/backup.zip", 200); zput("Documents/Sub/data.bin", 30); zput("Documents/clip.mp4", 400); zput("Documents/pic.jpg", 5);
        zput("Elsewhere/backup.zip", 77); zput("Elsewhere/node_modules/a/pic.png", 66); zput("Elsewhere/.git/obj", 55); zput("Documents/node_modules/x.js", 44);
        zput("AppData/Local/Google/Chrome/User Data/Default/Cache/Cache_Data/f_1", 900); zput("AppData/Local/Google/Chrome/User Data/Default/Preferences", 8);
        zput("AppData/Local/Packages/SpotifyAB.SpotifyMusic_zpdnekdrzrea0/LocalState/c", 120); zput("AppData/Local/Packages/Microsoft.WindowsTerminal_8wekyb3d8bbwe/s", 40);
        zput("AppData/Local/Packages/Microsoft.Windows.Search_cw5n1h2txyewy/s", 500); zput("AppData/Local/Packages/MicrosoftWindows.Client.Core_cw5n1h2txyewy/s", 300);
        zput("AppData/Local/Packages/Microsoft.FlightSimulator_8wekyb3d8bbwe/LocalCache/Packages/big", 1000); zput("AppData/Local/Packages/Microsoft.MinecraftUWP_8wekyb3d8bbwe/games/w", 250);
        zput("AppData/Local/Packages/loose.txt", 3);
        zput("Hand/node_modules/lib/l", 15); zput("Hand/Game.exe", 100); zput("Hand/Cache_Data/c", 12);
        var ztf = new DriveFigures { Name = ztree, Total = 1000000, Free = 1000 };
        StorageScan.Scan(ztf, ztree, new[] { Path.Combine(ztree, "Hand") }, new[] { Path.Combine(ztree, "AppData/Local") }, new string[0], StorageScan.List, x => { }, () => false,
            new string[0], new[] { Path.Combine(ztree, "Documents") });
        Check("other file types in Documents count as documents", ztf.Bytes[(int)StoreKind.Documents] == 240);
        Check("videos and photos in Documents keep their sections", ztf.Bytes[(int)StoreKind.Videos] == 400 && ztf.Bytes[(int)StoreKind.Photos] == 5);
        Check("node_modules and .git not read outside games", ztf.Bytes[(int)StoreKind.Photos] == 5 && ztf.Bytes[(int)StoreKind.Documents] == 240);
        Check("everything is read inside a game folder", told(ztf.Games).EndsWith("Hand=127"));
        Check("browser caches not read", told(ztf.Apps).Contains("Google=8"));
        Check("Store apps listed one by one", told(ztf.Apps) == "SpotifyMusic=120,WindowsTerminal=40,Google=8,Other files in Packages=3");
        Check("Windows parts left in other", ztf.Bytes[(int)StoreKind.Apps] == 171);
        Check("Store game data counted as games", told(ztf.Games) == "Microsoft Flight Simulator=1000,Minecraft=250,Hand=127");
        Check("Store app names tidied", StorageScan.PackageName("SpotifyAB.SpotifyMusic_zpdnekdrzrea0") == "SpotifyMusic" && StorageScan.PackageName("5319275A.WhatsAppDesktop_cv1g1gvanyjgm") == "WhatsAppDesktop"
            && StorageScan.PackageName("Plain_abc") == "Plain" && StorageScan.PackageName("_x") == "_x");
        Check("Documents folders found", StorageScan.DocumentFolders().All(Path.IsPathRooted));

        // ---- 1.1.2: the saved scan
        string zfile = Path.Combine(dir, "zsaved", "scan.json"); Directory.CreateDirectory(Path.GetDirectoryName(zfile));
        ztf.ScannedUsed = ztf.Used; ztf.ScannedOn = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        SavedScans.Save(zfile, new[] { ztf, new DriveFigures { Name = "D:", Total = 5 } });
        var zback = SavedScans.Load(zfile);
        Check("saved scan comes back", zback.Count == 1 && zback[0].Name == ztree && zback[0].FromSaved && zback[0].Bytes.SequenceEqual(ztf.Bytes) && told(zback[0].Games) == told(ztf.Games)
            && told(zback[0].Apps) == told(ztf.Apps) && zback[0].Games[0].Folder == ztf.Games[0].Folder && zback[0].ScannedUsed == ztf.ScannedUsed && zback[0].ScannedOn == ztf.ScannedOn);
        Check("saved scan is marked old", zback[0].Changed && !ztf.Changed && zback[0].Note.StartsWith("Saved scan from ") && zback[0].Note.Contains("2026") && zback[0].ListNote.Contains("Scan again") && zback[0].Brief.StartsWith("Saved scan"));
        Check("fresh scan notes unchanged", new DriveFigures { Bytes = new long[6], Outdated = true }.Note.StartsWith("Changed since the scan"));
        Func<string, int> zload = text => { File.WriteAllText(zfile, text); return SavedScans.Load(zfile).Count; };
        Check("bad saved files ignored", zload("not json") == 0 && zload("") == 0 && zload("{}") == 0 && zload("{\"Version\":2,\"Drives\":[]}") == 0 && zload("[1,2]") == 0
            && zload("{\"Version\":1,\"Drives\":[{\"Name\":\"X\",\"Total\":10,\"ScannedUsed\":1,\"Bytes\":[1,2,3]}]}") == 0
            && zload("{\"Version\":1,\"Drives\":[null,{\"Name\":\"X\",\"Total\":10,\"ScannedUsed\":1,\"Bytes\":[1,2,3,4,5,-6]}]}") == 0
            && zload("{\"Version\":1,\"Drives\":[{\"Name\":\"X\",\"Total\":10,\"ScannedUsed\":1,\"Bytes\":[1,2,3,4,5,6],\"On\":\"nonsense\",\"Games\":[null,{\"Name\":\"\",\"Size\":5},{\"Name\":\"A\",\"Size\":1},{\"Name\":\"B\",\"Size\":9}]}]}") == 1);
        var zodd = SavedScans.Load(zfile)[0];
        Check("odd saved items cleaned", zodd.ScannedOn == default(DateTime) && zodd.Games.Count == 2 && zodd.Games[0].Name == "B" && zodd.Apps.Count == 0 && zodd.Note.StartsWith("Saved scan:"));
        File.Delete(zfile); Check("no saved file is fine", SavedScans.Load(zfile).Count == 0);
        var zbig = new DriveFigures { Name = "Z", Total = 100, Free = 10, ScannedUsed = 90, Bytes = new long[6],
            Games = Enumerable.Range(0, 3500).Select(i => new StoreItem { Name = "Game " + i, Folder = new string('x', 700), Size = 5000 - i }).ToList() };
        SavedScans.Save(zfile, new[] { zbig });
        var zlong = SavedScans.Load(zfile);
        Check("large saved scan kept to the biggest", zlong.Count == 1 && zlong[0].Games.Count == 3000 && zlong[0].Games[0].Name == "Game 0" && new FileInfo(zfile).Length > 2000000);

        // ---- 1.1.3: motherboard name
        Check("board named with its maker", Boards.Name("ASUSTeK COMPUTER INC.", "ROG STRIX B550-F GAMING") == "ASUSTeK COMPUTER INC. ROG STRIX B550-F GAMING");
        Check("maker not repeated", Boards.Name("Micro-Star International Co., Ltd.", "Micro-Star International Co., Ltd. MAG B550") == "Micro-Star International Co., Ltd. MAG B550" && Boards.Name("gigabyte", "GIGABYTE B550 AORUS") == "GIGABYTE B550 AORUS");
        Check("placeholder text ignored", Boards.Name("To be filled by O.E.M.", "To Be Filled By O.E.M.") == Boards.Unknown && Boards.Name("Default string", "Default string") == "Not reported by this PC" && Boards.Name("System manufacturer", "System Product Name") == Boards.Unknown);
        Check("half a name still shown", Boards.Name("Dell Inc.", "To be filled by O.E.M.") == "Dell Inc." && Boards.Name("", "B550M DS3H") == "B550M DS3H" && Boards.Name(null, null) == Boards.Unknown);
        Check("spaces tidied", Boards.Name("  ASRock  ", "B450M \t Pro4  ") == "ASRock B450M Pro4");

        // ---- 1.1.4: suggested apps to close
        Func<string, string, bool> suggested = (name, procs) => Suggestions.Suggested(name, procs.Split(','), false);
        Check("browsers, chat, cloud sync and Spotify suggested", suggested("Google Chrome", "chrome") && suggested("Microsoft Edge", "msedge") && suggested("Mozilla Firefox", "firefox") && suggested("Slack", "slack")
            && suggested("Microsoft Teams", "ms-teams") && suggested("Microsoft OneDrive", "OneDrive") && suggested("Dropbox", "Dropbox") && suggested("Spotify", "Spotify") && suggested("Adobe background apps", "Creative Cloud,CCXProcess"));
        Check("GoXLR and G HUB never suggested", !suggested("GoXLR App", "GoXLR App") && !suggested("GoXLR", "goxlr") && !suggested("GOXLR Control Panel", "GoXLR Control Panel") && !suggested("Logitech G HUB", "lghub")
            && !suggested("G HUB", "lghub_agent") && !suggested("Logitech Gaming Software", "LCore"));
        Check("other device software never suggested", new[] { "Razer Synapse|RazerCentralService", "Corsair iCUE|iCUE", "SteelSeries GG|SteelSeriesGG", "Elgato Wave Link|WaveLink", "Stream Deck|StreamDeck", "NZXT CAM|NZXT CAM", "Wootility|wootility" }.All(x => !suggested(x.Split('|')[0], x.Split('|')[1])));
        Check("launchers, Discord and unknown programs not suggested", new[] { "Steam|steam,steamwebhelper", "Epic Games Launcher|EpicGamesLauncher", "Discord|Discord", "EA app|EADesktop", "Battle.net|Battle.net", "My Tool|mytool" }.All(x => !suggested(x.Split('|')[0], x.Split('|')[1])));
        Check("a device name beats a suggested one", !suggested("Google Chrome", "chrome,lghub") && !Suggestions.Suggested("Spotify", new[] { "Spotify" }, true) && !Suggestions.Suggested(null, new string[] { null }, false));

        // ---- Colours
        Check("purple unchanged", Palette.Tint(Color.FromArgb(130, 80, 210), "Purple") == Color.FromArgb(130, 80, 210));
        Func<Color, Color, double> contrast = (a, b) => { double x = Palette.Brightness(a), y = Palette.Brightness(b); return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05); };
        bool readable = true;
        foreach (bool dark in new[] { false, true })
        {
            Palette.Dark = dark;
            foreach (string colour in Settings.BackColours)
            {
                Palette.Background = colour;
                readable &= contrast(Palette.Text, Palette.Page) > 7 && contrast(Palette.Heading, Palette.Soft) > 4.5 && contrast(Color.White, Palette.Accent) > 4.4 && contrast(Color.White, Palette.Header) > 7;
            }
        }
        Palette.Background = "Purple"; Palette.Dark = false;
        Check("every colour stays readable", readable);

        // ---- Settings
        string file = Path.Combine(dir, "settings.json");
        File.WriteAllText(file, "{\"Dark\":true,\"HighPerf\":false,\"Apps\":[\"Spotify\"]}");
        var s = Settings.Load(file);
        Check("1.0.1 dark choice kept", s.Theme == "Dark" && !s.HighPerf && s.Apps.Single() == "Spotify");
        Check("new settings get defaults", s.CheckUpdates && s.CloseAction == "Ask" && s.TempHours == 24 && s.FiveMFolder == null && s.WindowWidth == 0);
        File.WriteAllText(file, "{\"Dark\":false}");
        Check("otherwise the theme follows Windows", Settings.Load(file).Theme == "Windows");
        File.WriteAllText(file, "{\"Theme\":\"Light\",\"Dark\":true,\"CloseAction\":\"x\",\"TempHours\":1,\"FiveMFolder\":\"relative\",\"CheckUpdates\":false}");
        s = Settings.Load(file);
        Check("unexpected values replaced", s.Theme == "Light" && s.CloseAction == "Ask" && s.TempHours == 24 && s.FiveMFolder == null && !s.CheckUpdates);
        var apps = s.Apps; apps.Add("a"); s.Services.Add("b"); s.TempHours = 168; s.Reset();
        Check("reset clears and keeps the same lists", ReferenceEquals(apps, s.Apps) && apps.Count == 0 && s.Services.Count == 0 && s.TempHours == 24 && s.Theme == "Windows" && s.CheckUpdates);
        File.WriteAllText(file, "{\"AppSort\":\"x\",\"BackColour\":\"Pink\",\"BarColour\":null}");
        var odd = Settings.Load(file);
        Check("new choices checked", odd.AppSort == "Memory" && !odd.AppSortAscending && odd.BackColour == "Purple" && odd.BarColour == "Blue" && odd.BackgroundApps.Count == 0);
        odd.BackColour = "Teal"; odd.AppSort = "Name"; odd.BackgroundApps.Add("a"); odd.Save(file); var kept2 = Settings.Load(file);
        Check("colour and sorting remembered", kept2.BackColour == "Teal" && kept2.AppSort == "Name" && kept2.BackgroundApps.Single() == "a");
        kept2.Reset(); Check("reset restores colour and sorting", kept2.BackColour == "Purple" && kept2.AppSort == "Memory" && kept2.BackgroundApps.Count == 0);
        s.Save(file); Check("settings round trip", Settings.Load(file).Theme == "Windows");
        File.WriteAllText(file, "junk{");
        Check("damaged settings use defaults", Settings.Load(file).Apps.Count == 0 && Settings.Load(file).CheckUpdates && File.Exists(file + ".bad"));

        // ---- Window position
        var screen = new Rectangle(0, 0, 1920, 1040); var second = new Rectangle(1920, 0, 1920, 1080); var min = new Size(860, 640);
        Check("position on a second screen kept", WindowPlacement.Fit(new Rectangle(2100, 50, 1000, 700), new[] { screen, second }, screen, min) == new Rectangle(2100, 50, 1000, 700));
        var moved = WindowPlacement.Fit(new Rectangle(2100, 50, 1000, 700), new[] { screen }, screen, min);
        Check("unplugged screen: window centred", moved == new Rectangle(460, 170, 1000, 700));
        Check("title bar above the screen: centred", screen.Contains(WindowPlacement.Fit(new Rectangle(100, -500, 900, 700), new[] { screen }, screen, min)));
        Check("never smaller than the minimum", WindowPlacement.Fit(new Rectangle(10, 10, 100, 100), new[] { screen }, screen, min).Size == min);

        // ---- Scrollbar
        int length, top; ScrollMath.Thumb(100, 10, 10, 0, 20, out length, out top); Check("scrollbar hidden when text fits", length == 0);
        ScrollMath.Thumb(100, 40, 10, 30, 20, out length, out top); Check("handle at bottom", length == 25 && top == 75);
        Check("drag maps to lines", ScrollMath.FirstLine(100, 25, 75, 40, 10) == 30 && ScrollMath.FirstLine(100, 25, -5, 40, 10) == 0);

        // ---- Connection advice
        Func<int, long, PingStats> st = (n, ms) => { var p = new PingStats { Sent = 20 }; for (int i = 0; i < n; i++) p.Times.Add(ms); return p; };
        Func<PingStats, PingStats, string> v = (router, net) => Connection.Verdict(router, new List<PingStats> { net, net });
        Check("ping healthy", v(st(20, 1), st(20, 15)).StartsWith("No problems"));
        Check("ping local fault", v(st(15, 1), st(15, 15)).Contains("between this PC"));
        Check("ping beyond router", v(st(20, 1), st(17, 15)).Contains("Unstable"));
        Check("ping internet down", v(st(20, 1), st(0, 0)).StartsWith("Your router replies"));
        Check("ping all down", v(st(0, 0), st(0, 0)).StartsWith("No replies"));
        Check("ping high", v(st(20, 1), st(20, 150)).Contains("high"));
        Check("ping router silent", v(st(0, 0), st(20, 15)).Contains("ignored ping"));

        // ---- Windows commands have a time limit
        string output;
        Check("command output collected", WindowsSystem.Run("/bin/echo", "hello", out output) == 0 && output == "hello");
        var clock = Stopwatch.StartNew();
        Check("slow command stopped", Throws<System.TimeoutException>(() => WindowsSystem.Run("/bin/sleep", "20", out output, 500)) && clock.ElapsedMilliseconds < 8000);

        // ---- Updates
        Func<string, UpdateResult> up = tag => Updates.Compare("{\"tag_name\":\"" + tag + "\"}", "1.0.0");
        Check("newer release found", up("v1.0.1").Newer && up("1.1").Newer && up("v1.0.10").Newer);
        Check("same or older ignored", !up("v1.0.0").Newer && !up("v0.9.9").Newer && up("v1.0").Message.Contains("latest"));
        Check("bad tag handled", !up("banana").Newer && !Updates.Compare("{}", "1.0.0").Newer);
        string hash = "2d711642b726b04401627ca9fbac32f5c8530fb1903cc4db02258717921a4881";       // of the letter x
        Func<string, string, UpdateResult> asset = (url, digest) => Updates.Compare("{\"tag_name\":\"v9.0.0\",\"assets\":[{\"name\":\"other.zip\"},{\"name\":\"GamingToolkitApp.zip\",\"size\":1,\"browser_download_url\":\"" + url + "\",\"digest\":" + (digest == null ? "null" : "\"" + digest + "\"") + "}]}", "1.0.0");
        const string good = "https://github.com/WhiffDiff/Gaming-Toolkit/releases/download/v9.0.0/GamingToolkitApp.zip";
        Check("download offered", asset(good, "sha256:" + hash).CanDownload && asset(good, "sha256:" + hash).Version == "9.0.0");
        Check("no fingerprint, no download", !asset(good, null).CanDownload && !asset(good, "md5:abc").CanDownload && asset(good, null).Newer);
        Check("other addresses refused", new[] { good.Replace("https", "http"), good.Replace("github.com", "github.com.evil.test"), good.Replace("WhiffDiff", "someone"), good.Replace("v9.0.0/", "../../../../x/") }.All(u => !asset(u, "sha256:" + hash).CanDownload));
        string folder = Path.Combine(dir, "downloads");
        Func<string, string, string> save = (content, wanted) => Updates.SaveVerified(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(content)), folder, "GamingToolkitApp-9.0.0.zip", wanted, 1, null);
        string first = save("x", hash), again = save("x", hash.ToUpper());
        Check("matching download kept", File.ReadAllText(first) == "x");
        Check("existing file not overwritten", first != again && again.EndsWith("(2).zip"));
        Check("wrong download deleted", Throws<InvalidDataException>(() => save("y", hash)) && Directory.GetFiles(folder).Length == 2);
    }
}
