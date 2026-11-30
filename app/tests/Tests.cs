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
    public int? GetGameBarValue(string n) { return reg.ContainsKey(n) ? (int?)reg[n] : null; }
    public void SetGameBarValue(string n, int v) { reg[n] = v; }
    public void DeleteGameBarValue(string n) { reg.Remove(n); }
    public string ServiceStatus(string n) { return svc.ContainsKey(n) ? svc[n] : null; }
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
