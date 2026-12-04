// The Close apps page: listing, adding and closing programs.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace GamingToolkit
{
    class AppEntry
    {
        public string Name, Note; public string[] Processes; public bool Custom, Detected, Background;
        public string Folder, Description;      // where it is installed; null means any program with these file names
        public bool Unsure;                     // two programs could be meant, so neither is touched
        public AppEntry(string name, string note, params string[] processes) { Name = name; Note = note; Processes = processes; }
        public bool Includes(ProcInfo p) { return !Unsure && Processes.Any(n => InstallPlace.Matches(p, n, Folder)); }
    }

    // Program descriptions already read. Safe to use from any thread.
    public class DescriptionCache
    {
        readonly Func<string, string> read;
        readonly Func<string, DateTime> changed;
        readonly ConcurrentDictionary<string, Tuple<DateTime, string>> known = new ConcurrentDictionary<string, Tuple<DateTime, string>>(StringComparer.OrdinalIgnoreCase);

        public DescriptionCache(Func<string, string> read, Func<string, DateTime> changed) { this.read = read; this.changed = changed; }

        public string Get(string path)
        {
            DateTime stamp;
            try { stamp = changed(path); }
            catch (Exception) { return read(path); }        // cannot tell whether it changed, so nothing is kept
            Tuple<DateTime, string> entry;
            if (!known.TryGetValue(path, out entry) || entry.Item1 != stamp) known[path] = entry = Tuple.Create(stamp, read(path));
            return entry.Item2;
        }
    }

    // Which apps Tick suggested ticks. Only well-known apps are ever suggested, so a program that is not
    // recognised is left for you to choose.
    public static class Suggestions
    {
        // Process names, as Windows lists them without .exe.
        static readonly string[] Wanted = {
            "chrome", "msedge", "firefox", "brave", "opera", "vivaldi",                                         // browsers
            "teams", "ms-teams", "slack", "zoom", "skype", "whatsapp", "whatsapp.root", "telegram", "signal",   // chat and meetings
            "onedrive", "dropbox", "googledrivefs",                                                             // cloud sync
            "spotify", "creative cloud" };

        // Software for microphones, mice, keyboards and similar. Closing it can switch a device off or reset its settings.
        static readonly string[] Devices = { "goxlr", "lghub", "g hub", "logitech", "razer", "synapse", "icue", "corsair", "steelseries", "elgato", "stream deck", "wave link", "nzxt", "wootility" };

        public static bool Suggested(string name, IEnumerable<string> processes, bool unsure)
        {
            if (unsure) return false;
            var names = processes.Select(p => (p ?? "").ToLowerInvariant()).Concat(new[] { (name ?? "").ToLowerInvariant() }).ToList();
            if (names.Any(n => Devices.Any(d => n.Contains(d)))) return false;
            return names.Any(n => Wanted.Contains(n)) || names.Contains("adobe background apps");
        }
    }

    public partial class MainForm
    {
        static readonly AppEntry[] Apps = {
            new AppEntry("Spotify", "", "Spotify"),
            new AppEntry("Discord", "Optional: ends voice chat", "Discord"),
            new AppEntry("Epic Games Launcher", "Keep for Epic games", "EpicGamesLauncher", "EpicWebHelper"),
            new AppEntry("Steam", "Keep for Steam games", "steam", "steamwebhelper"),
            new AppEntry("Adobe background apps", "Pauses Adobe file sync", "Creative Cloud", "Adobe Desktop Service", "CCXProcess", "CCLibrary", "CoreSync", "AdobeIPCBroker", "Adobe CEF Helper", "AdobeNotificationClient"),
            new AppEntry("EA app", "Keep for EA games", "EADesktop"),
            new AppEntry("Ubisoft Connect", "Keep for Ubisoft games", "upc", "UbisoftConnect", "UbisoftWebCore"),
            new AppEntry("Battle.net", "Keep for Blizzard games", "Battle.net"),
            new AppEntry("GOG Galaxy", "Keep for GOG games", "GalaxyClient")
        };

        readonly HashSet<string> unsure = new HashSet<string>();
        Label tickedLabel;
        bool bulk;                  // ticking many at once, so the list is saved once at the end

        static string WindowsFolder { get { return Environment.GetFolderPath(Environment.SpecialFolder.Windows); } }

        List<AppEntry> AllApps()
        {
            return Apps.Concat(settings.Custom.Select(c => new AppEntry(c.Name,
                unsure.Contains(c.Name) ? "Two programs share this name: " + (c.Auto ? "untick, then tick one" : "remove and re-add") : c.Auto ? "" : "Added by you", c.Process)
                { Custom = !c.Auto, Detected = c.Auto, Folder = c.Folder, Description = c.Description, Unsure = unsure.Contains(c.Name) })).ToList();
        }

        // Notes where saved apps are installed and whether each running app has a window.
        void Observe(IList<ProcInfo> snapshot)
        {
            unsure.Clear();
            bool changed = InstallPlace.Learn(settings.Custom, snapshot, WindowsFolder, Directory.Exists, unsure);
            foreach (AppEntry app in AllApps())
            {
                var mine = snapshot.Where(app.Includes).ToList();
                if (mine.Count == 0) continue;
                bool background = !mine.Any(p => p.HasWindow);
                if (background == settings.BackgroundApps.Contains(app.Name)) continue;
                Settings.Tick(settings.BackgroundApps, app.Name, background);
                changed = true;
            }
            if (changed) SaveSettings();
        }

        // ---- The list

        // This user's processes belonging to the app, whether or not they may be closed.
        static List<Process> Named(AppEntry app)
        {
            if (app.Unsure) return new List<Process>();
            int session = Process.GetCurrentProcess().SessionId;
            string wanted = InstallPlace.Key(app.Folder);
            return app.Processes.SelectMany(n => Process.GetProcessesByName(n)).Where(p =>
            {
                try
                {
                    if (p.SessionId != session) return false;
                    if (wanted == null) return true;
                    // One whose location cannot be read is kept, so it is reported as left alone.
                    string path = WindowsSystem.ProcessPath(p);
                    return path == null || InstallPlace.Key(InstallPlace.Folder(path)) == wanted;
                }
                catch { return false; }
            }).ToList();
        }

        // Those that may be closed, judged by where each program file actually is.
        static List<Process> Running(AppEntry app) { return Named(app).Where(Allowed).ToList(); }

        static bool Allowed(Process p)
        {
            try { return ProcessRules.MayClose(p.ProcessName, WindowsSystem.ProcessPath(p), WindowsFolder); }
            catch { return false; }
        }

        static bool Gone(Process p) { try { return p.HasExited; } catch { return false; } }

        void RefreshApps()
        {
            var snapshot = processSource();
            Observe(snapshot);
            var listed = AllApps();
            var found = OpenApps.Find(snapshot, p => listed.Any(a => a.Includes(p)), listed.Select(a => a.Name), WindowsFolder, Process.GetCurrentProcess().Id);
            listed.AddRange(found.Select(o => new AppEntry(o.Name, "", o.Process) { Detected = true, Background = o.Background, Folder = o.Folder, Description = o.Description }));
            var rows = listed.Select(app =>
            {
                var mine = snapshot.Where(app.Includes).ToList();
                bool open = mine.Count > 0;
                // A closed app stays in the section it was last seen in.
                app.Background = open ? !mine.Any(p => p.HasWindow) : settings.BackgroundApps.Contains(app.Name);
                return new { app, open, memory = mine.Sum(p => p.Memory) };
            })
            // Closed apps are only shown if you ticked them or added them yourself.
            .Where(x => x.open || settings.Apps.Contains(x.app.Name) || x.app.Custom).ToList();

            bool byName = settings.AppSort == "Name", up = settings.AppSortAscending;
            var names = StringComparer.CurrentCultureIgnoreCase;
            if (byName) rows = (up ? rows.OrderBy(x => x.app.Name, names) : rows.OrderByDescending(x => x.app.Name, names)).ToList();
            // By memory, apps that are not running always go last.
            else rows = rows.OrderByDescending(x => x.open).ThenBy(x => up ? x.memory : -x.memory).ThenBy(x => x.app.Name, names).ToList();

            appList.Clear();
            appList.SortColumn = byName ? 0 : 1;
            appList.SortAscending = up;
            foreach (bool background in new[] { false, true })
            {
                var section = rows.Where(x => x.app.Background == background).ToList();
                if (section.Count == 0) continue;
                appList.Add(background ? new Row("Background apps", "No open window, includes system tray apps") { Header = true } : new Row("Apps") { Header = true });
                foreach (var row in section)
                {
                    var item = new Row(row.app.Name, row.open ? Cleaner.Size(row.memory) : "Not running", row.app.Note) { Tag = row.app, Memory = row.open ? row.memory : -1 };
                    appList.Add(item);
                    item.Checked = settings.Apps.Contains(row.app.Name);
                }
            }
            UpdateTicked();
        }

        void SortApps(int column)
        {
            string wanted = column == 0 ? "Name" : "Memory";
            // A second click turns the order round. Names start A to Z, memory starts largest first.
            settings.AppSortAscending = settings.AppSort == wanted ? !settings.AppSortAscending : column == 0;
            settings.AppSort = wanted;
            SaveSettings();
            RefreshTab();
        }

        void UpdateTicked()
        {
            var ticked = appList.Ticked;
            var running = ticked.Where(r => r.Memory >= 0).ToList();
            int off = ticked.Count - running.Count;
            string count = ticked.Count + (ticked.Count == 1 ? " app ticked" : " apps ticked");
            tickedLabel.Text = ticked.Count == 0 ? "No apps ticked" : running.Count == 0 ? count + ", not running"
                : count + ", using about " + Cleaner.Size(running.Sum(r => r.Memory)) + (off > 0 ? " (" + off + " not running)" : "");
        }

        // ---- Ticking several at once

        // Ticks or unticks the apps on show, so a search narrows what these buttons touch.
        // Programs that share a name are never ticked this way, as they would only be left alone.
        void SetTicks(Func<AppEntry, bool> chosen, bool value, Func<int, int, string> report)
        {
            var rows = appList.View.Where(r => !r.Header && r.Tag is AppEntry).ToList();
            var matching = rows.Where(r => chosen((AppEntry)r.Tag) && (!value || !((AppEntry)r.Tag).Unsure)).ToList();
            int changed = 0;
            bulk = true;
            try
            {
                foreach (Row row in matching)
                    if (row.Checked != value) { row.Checked = value; changed++; }
            }
            finally { bulk = false; }
            if (changed > 0) SaveSettings();
            UpdateTicked();
            // Programs that share a name can be listed separately once they are unticked.
            if (!value && IsHandleCreated && matching.Any(r => ((AppEntry)r.Tag).Unsure)) BeginInvoke((Action)RefreshTab);
            if (!busy) status.Text = report(matching.Count, changed);
        }

        static string Apps_(int n) { return n + (n == 1 ? " app" : " apps"); }

        void TickSuggested()
        {
            SetTicks(a => Suggestions.Suggested(a.Name, a.Processes, a.Unsure), true, (found, changed) =>
                found == 0 ? "None of the apps shown are on the suggested list."
                : changed == 0 ? "The suggested apps are already ticked."
                : "Ticked " + Apps_(changed) + ". Check the list, then press Close ticked apps.");
        }

        void TickAll()
        {
            SetTicks(a => true, true, (found, changed) => changed == 0 ? "Everything shown is already ticked." : "Ticked " + Apps_(changed) + ".");
        }

        void UntickAll()
        {
            SetTicks(a => true, false, (found, changed) => changed == 0 ? "No apps were ticked." : "Unticked " + Apps_(changed) + ".");
        }

        // Kept between refreshes. A description is read again only if the program file changes.
        static readonly DescriptionCache descriptions = new DescriptionCache(Describing, File.GetLastWriteTimeUtc);

        // Every program running for this user, read once per refresh.
        static List<ProcInfo> Snapshot()
        {
            int session = Process.GetCurrentProcess().SessionId;
            var result = new List<ProcInfo>();
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.SessionId != session) continue;
                    var info = new ProcInfo { Id = p.Id, Name = p.ProcessName, Memory = p.WorkingSet64, HasWindow = p.MainWindowHandle != IntPtr.Zero };
                    info.Path = WindowsSystem.ProcessPath(p);
                    if (info.Path != null) info.Description = descriptions.Get(info.Path);
                    result.Add(info);
                }
                catch { }       // the process ended or cannot be read
            }
            return result;
        }

        static string Describing(string path)
        {
            try { return FileVersionInfo.GetVersionInfo(path).FileDescription; }
            catch { return null; }
        }

        // Remembers an open app when it is ticked, so it can be closed next time too.
        void AppTicked(Row row)
        {
            if (loading) return;
            var app = (AppEntry)row.Tag;
            if (app.Detected && row.Checked && !settings.Custom.Any(c => c.Name == app.Name))
                settings.Custom.Add(new CustomApp { Name = app.Name, Process = app.Processes[0], Auto = true, Folder = app.Folder, Description = app.Description });
            if (row.Checked) Settings.Tick(settings.BackgroundApps, app.Name, app.Background);
            else { settings.Custom.RemoveAll(c => c.Auto && c.Name == app.Name); skippedApps.Remove(app.Name); }
            Settings.Tick(settings.Apps, app.Name, row.Checked);
            if (bulk) return;
            SaveSettings();
            UpdateTicked();
            // The two programs can now be listed separately. Done afterwards, as the list is still busy with this row.
            if (app.Unsure && !row.Checked && IsHandleCreated) BeginInvoke((Action)RefreshTab);
        }

        // ---- Closing

        void CloseApps()
        {
            Observe(processSource());
            var all = AllApps();
            // Includes ticked apps that a search is hiding.
            var chosen = appList.Ticked.Select(i => (AppEntry)i.Tag).Select(t => all.FirstOrDefault(a => a.Name == t.Name) ?? t).Where(x => Named(x).Count > 0).ToList();
            if (chosen.Count == 0) { status.Text = "Tick at least one running application."; return; }
            if (!Confirm(chosen.Count == 1 ? "Close " + chosen[0].Name + "?" : "Close these apps?\n\n" + Bullets(chosen.Select(x => x.Name)))) return;
            Start("Closing applications", () => CloseMany(chosen, Progress));
        }

        static string Bullets(IEnumerable<string> items) { return string.Join("\n", items.Select(i => "•  " + i)); }

        class CloseJob
        {
            public AppEntry App;
            public bool Asked;              // whether any window could be asked to close
            public readonly HashSet<int> Tried = new HashSet<int>();
            public readonly Dictionary<int, string> Errors = new Dictionary<int, string>();
        }

        // One app that fails is reported and does not stop the others.
        void Safely(AppEntry app, Action step)
        {
            try { step(); }
            catch (Exception e) { Failed(); kit.Log("Error closing " + app.Name + ": " + e.Message); Say("Could not close " + app.Name + ": " + e.Message); }
        }

        // Runs in the background. Asks every app to close, then asks once about any still running.
        void CloseMany(IList<AppEntry> apps, Action<int, int> progress)
        {
            var jobs = new List<CloseJob>();
            for (int i = 0; i < apps.Count; i++)
            {
                if (progress != null) progress(i * 50 / apps.Count, 100);
                AppEntry app = apps[i];
                Safely(app, () =>
                {
                    if (app.Unsure)
                    {
                        string doubt = "Left alone: " + app.Name + ", because two programs share its name. Choose one on Close apps.";
                        Failed(); kit.Log(doubt); Say(doubt);
                        return;
                    }
                    var named = Named(app);
                    var procs = named.Where(Allowed).ToList();
                    // A process that has just exited has no location to read, so it is not counted.
                    int refused = named.Count(p => !procs.Contains(p) && !Gone(p));
                    if (refused > 0)
                    {
                        string notice = "Left alone: " + refused + " process(es) for " + app.Name + " that belong to Windows or whose location could not be checked.";
                        Failed(); kit.Log(notice); Say(notice);
                    }
                    if (procs.Count == 0) return;
                    var job = new CloseJob { App = app };
                    foreach (var p in procs) try { if (p.MainWindowHandle != IntPtr.Zero) { p.CloseMainWindow(); job.Asked = true; } } catch { }
                    jobs.Add(job);
                });
            }
            if (jobs.Count == 0) return;
            if (progress != null) progress(50, 100);
            for (int t = 0; t < 20 && jobs.Any(j => j.Asked && Running(j.App).Count > 0); t++) Thread.Sleep(250);

            var left = jobs.Where(j => Running(j.App).Count > 0).ToList();
            if (left.Count > 0)
            {
                bool one = left.Count == 1;
                string question = (one ? "This app is still running:" : "These apps are still running:") + "\n\n"
                    + Bullets(left.Select(j => j.App.Name + (j.Asked ? " (may have minimised to the tray)" : " (in the background, so it cannot be asked to close)")))
                    + "\n\nForce close " + (one ? "it" : "them all") + "? Unsaved work will be lost.";
                if (Confirm(question))
                    foreach (CloseJob job in left) { CloseJob j = job; Safely(j.App, () => ForceClose(() => Running(j.App), j.Tried, j.Errors)); }
                else
                    foreach (CloseJob job in left) { Failed(); kit.Log(job.App.Name + " left running."); Say(job.App.Name + " left running."); jobs.Remove(job); }
            }
            if (jobs.Count == 0) return;
            if (progress != null) progress(70, 100);
            Thread.Sleep(3000);             // some launchers start themselves again after a moment
            for (int k = 0; k < jobs.Count; k++)
            {
                if (progress != null) progress(75 + k * 25 / jobs.Count, 100);
                CloseJob j = jobs[k];
                Safely(j.App, () =>
                {
                    var remaining = Running(j.App);
                    string result = remaining.Count == 0 ? "Closed application: " + j.App.Name + "."
                        : "Could not fully close: " + j.App.Name + ". " + Describe(remaining, j.Tried, j.Errors) + " Try Exit on its icon near the clock.";
                    if (remaining.Count > 0) Failed();
                    kit.Log(result); Say(result);
                });
            }
        }

        // Several passes, because helper processes can appear while others are being closed.
        static void ForceClose(Func<List<Process>> running, HashSet<int> tried, Dictionary<int, string> errors)
        {
            for (int pass = 0; pass < 5; pass++)
            {
                var now = running();
                if (now.Count == 0) return;
                foreach (var p in now)
                {
                    try { tried.Add(p.Id); p.Kill(); }
                    catch (Exception e) { errors[p.Id] = e.Message; }
                }
                foreach (var p in now) try { p.WaitForExit(2000); } catch { }
                Thread.Sleep(500);
            }
        }

        // Says which processes are left, and whether they are new ones or refused to close.
        static string Describe(List<Process> remaining, HashSet<int> tried, Dictionary<int, string> errors)
        {
            var parts = remaining.Select(p =>
            {
                string name;
                try { name = p.ProcessName; } catch { name = "A process"; }
                string why = !tried.Contains(p.Id) ? "started again" : errors.ContainsKey(p.Id) ? "would not close: " + errors[p.Id] : "did not exit";
                return new { name, why };
            });
            return "Still running: " + string.Join("; ", parts.GroupBy(x => x.name + " (" + x.why + ")").Select(g => g.Key + " x" + g.Count())) + ".";
        }

        // ---- Added apps

        // Returns null on success, otherwise the reason it was refused.
        string AddCustom(string process, string folder, string description)
        {
            process = (process ?? "").Trim();
            if (ProcessRules.IsProtected(process)) return "That is a Windows, security or graphics process, so it cannot be added.";
            var all = AllApps();
            AppEntry existing = all.FirstOrDefault(a => a.Processes.Contains(process, StringComparer.OrdinalIgnoreCase)
                    && (a.Folder == null || folder == null || InstallPlace.Key(a.Folder) == InstallPlace.Key(folder)))
                ?? (folder == null ? all.FirstOrDefault(a => string.Equals(a.Name, process, StringComparison.OrdinalIgnoreCase)) : null);
            if (existing != null)
            {
                // A built-in app that is closed and unticked is hidden, so ticking it brings it into view.
                if (settings.Apps.Contains(existing.Name)) return existing.Name + " is already ticked.";
                var remembered = settings.Custom.FirstOrDefault(c => c.Name == existing.Name);
                if (remembered != null) return existing.Name + " is already in the list.";
                Settings.Tick(settings.Apps, existing.Name, true);
                SaveSettings();
                return null;
            }
            string name = process;
            for (int n = 1; all.Any(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)); n++)
                name = process + " (" + InstallPlace.Label(folder) + (n > 1 ? " " + n : "") + ")";
            settings.Custom.Add(new CustomApp { Name = name, Process = process, Folder = folder, Description = description });
            Settings.Tick(settings.Apps, name, true);
            SaveSettings();
            return null;
        }

        class Choice
        {
            public string Process, Folder, Description, Label;
            public override string ToString() { return Label; }
        }

        // Running programs that could be added. The folder is shown where two share a name.
        static Choice[] Choices(IList<ProcInfo> processes)
        {
            var found = processes.Where(p => !ProcessRules.IsProtected(p.Name) && !string.IsNullOrEmpty(p.Path) && !ProcessRules.IsSystemPath(p.Path, WindowsFolder))
                .GroupBy(p => p.Name.ToLowerInvariant() + "|" + InstallPlace.Key(InstallPlace.Folder(p.Path))).Select(g => g.First())
                .Select(p => new Choice { Process = p.Name, Folder = InstallPlace.Folder(p.Path), Description = p.Description, Label = p.Name }).ToList();
            foreach (var shared in found.GroupBy(c => c.Process, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                foreach (Choice c in shared) c.Label = c.Process + "  (" + InstallPlace.Label(c.Folder) + ")";
            return found.OrderBy(c => c.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        void AddApp()
        {
            Choice chosen = null;
            using (var dialog = new Form { Text = "Add an app", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Font = Font, AutoScaleMode = AutoScaleMode.Dpi })
            {
                var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(12) };
                var list = new PickList { Width = 360, Height = 240, Font = Font };
                list.Items.AddRange(Choices(processSource()));
                var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
                Action accept = () => { if (list.SelectedItem != null) { chosen = (Choice)list.SelectedItem; dialog.DialogResult = DialogResult.OK; } };
                list.Accepted += accept;
                AddButton(row, "Add selected", accept);
                AddButton(row, "Browse...", () =>
                {
                    using (var open = new OpenFileDialog { Filter = "Programs (*.exe)|*.exe", Title = "Choose a program" })
                    {
                        if (WhileAsking(() => open.ShowDialog(dialog)) != DialogResult.OK) return;
                        if (open.FileName.StartsWith(WindowsFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) { WhileAsking(() => MessageBox.Show(dialog, "Programs in the Windows folder cannot be added.")); return; }
                        chosen = new Choice { Process = Path.GetFileNameWithoutExtension(open.FileName), Folder = InstallPlace.Folder(open.FileName), Description = Describing(open.FileName) };
                        dialog.DialogResult = DialogResult.OK;
                    }
                });
                var cancel = new RoundButton { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(100, 38), Tag = "secondary" };
                row.Controls.Add(cancel); dialog.CancelButton = cancel;
                panel.Controls.Add(new Label { AutoSize = true, Text = "Pick a running program, or browse for its .exe file.\nOnly add programs you know are safe to close." });
                panel.Controls.Add(list); panel.Controls.Add(row);
                dialog.Controls.Add(panel);
                ThemeDialog(dialog);
                if (WhileAsking(() => dialog.ShowDialog(this)) != DialogResult.OK) return;
            }
            string problem = AddCustom(chosen.Process, chosen.Folder, chosen.Description);
            if (problem != null) Tell(problem);
            RefreshTab();
        }

        void RemoveApp()
        {
            AppEntry app = appList.Selected == null ? null : (AppEntry)appList.Selected.Tag;
            if (app == null || !settings.Custom.Any(c => c.Name == app.Name)) { status.Text = "Click the name of an app you added or ticked yourself, then Remove added app. Built-in apps can just be unticked."; return; }
            if (!Confirm("Remove " + app.Name + " from the list? The program itself is not affected.")) return;
            settings.Custom.RemoveAll(c => c.Name == app.Name);
            Settings.Tick(settings.Apps, app.Name, false);
            Settings.Tick(settings.BackgroundApps, app.Name, false);
            skippedApps.Remove(app.Name);
            SaveSettings();
            RefreshTab();
        }
    }
}
