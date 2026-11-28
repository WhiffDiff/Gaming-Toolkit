// The window.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Gaming Optimisation Toolkit")]
[assembly: AssemblyProduct("Gaming Optimisation Toolkit")]
[assembly: AssemblyVersion("1.0.2.0")]

namespace GamingToolkit
{
    class AppEntry
    {
        public string Name, Note; public string[] Processes; public bool Custom, Detected, Background;
        public AppEntry(string name, string note, params string[] processes) { Name = name; Note = note; Processes = processes; }
    }

    class ServiceEntry
    {
        public string Name, Label, Note;
        public ServiceEntry(string name, string label, string note) { Name = name; Label = label; Note = note; }
    }

    public partial class MainForm : Form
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

        static readonly ServiceEntry[] Services = {
            new ServiceEntry("WSearch", "Windows Search", "Start menu and file search will be slower"),
            new ServiceEntry("SysMain", "SysMain", "Little benefit on an SSD"),
            new ServiceEntry("DoSvc", "Delivery Optimisation", "Pauses some downloads; may restart itself"),
            new ServiceEntry("XblAuthManager", "Xbox Live Auth", "OPTIONAL: breaks Xbox / Game Pass sign-in"),
            new ServiceEntry("XblGameSave", "Xbox Live Game Save", "OPTIONAL: stops Xbox cloud saves"),
            new ServiceEntry("XboxNetApiSvc", "Xbox Live Networking", "OPTIONAL: affects Xbox multiplayer"),
            new ServiceEntry("XboxGipSvc", "Xbox Accessories", "OPTIONAL: may affect Xbox controllers")
        };

        readonly Toolkit kit;
        readonly ISystem sys;
        static readonly Color Accent = Color.FromArgb(101, 52, 172);
        static readonly Color Dark = Color.FromArgb(42, 24, 74);
        readonly Panel host = new Panel { Dock = DockStyle.Fill };
        readonly FlowLayoutPanel menu = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Margin = Padding.Empty, Padding = new Padding(8) };
        readonly List<Panel> pages = new List<Panel>();
        readonly List<NavButton> menuButtons = new List<NavButton>();
        string currentPage;
        readonly ProgressView bar = new ProgressView { Dock = DockStyle.Fill, Height = 18, Margin = Padding.Empty };
        readonly Label status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Text = "Ready" };
        readonly LogView output = new LogView { Margin = new Padding(0, 4, 0, 0) };
        TickList appList, serviceList, cleanList;
        LogView diagText, netText, restoreText;
        Label powerLabel;
        bool busy, closing, restoreFailed;
        const string Credit = "Made by WhiffDiff";

        public MainForm(Toolkit toolkit, ISystem system)
        {
            kit = toolkit; sys = system;
            kit.Output = Say;
            kit.Failed = Failed;
            settingsFile = Path.Combine(kit.DataDir, "settings.json");
            settings = Settings.Load(settingsFile);
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Gaming Optimisation Toolkit";
            Font = new Font("Segoe UI", 10f);
            using (Stream icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                if (icon != null) Icon = new Icon(icon, SystemInformation.IconSize);
            BackColor = Color.White;
            ClientSize = new Size(940, 660);
            MinimumSize = new Size(860, 640);
            StartPosition = settings.WindowWidth > 0 ? FormStartPosition.Manual : FormStartPosition.CenterScreen;

            BuildPages();

            var header = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Dark, Margin = Padding.Empty, Padding = new Padding(16, 10, 16, 0) };
            header.Controls.Add(new Label { Text = "Gaming Optimisation Toolkit", AutoSize = true, ForeColor = Color.White, Font = new Font("Segoe UI", 17f, FontStyle.Bold) });
            header.Controls.Add(new Label { Text = "Get your PC ready to play, then put everything back afterwards.  \u00b7  v" + Updates.Current, AutoSize = true, ForeColor = Color.FromArgb(214, 200, 240) });

            var updateButton = new RoundButton { Text = "Check for updates", Radius = 18, AutoSize = true, MinimumSize = new Size(140, 36), ForeColor = Color.White, BackColor = Dark, Anchor = AnchorStyles.Right, Margin = new Padding(0, 0, 16, 0) };
            updateButton.FlatAppearance.BorderColor = Color.FromArgb(214, 200, 240);
            updateButton.Click += (s, e) => { try { CheckForUpdates(); } catch (Exception ex) { ShowError(ex); } };
            var banner = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Dark, ForeColor = Color.White, Margin = Padding.Empty, Tag = "header" };
            banner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            banner.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            banner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            banner.Controls.Add(header, 0, 0);
            banner.Controls.Add(updateButton, 1, 0);

            var activity = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            activity.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            activity.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            activity.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // collapses while the bar is hidden
            activity.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            activity.Controls.Add(status, 0, 0);
            activity.Controls.Add(bar, 0, 1);
            activity.Controls.Add(output, 0, 2);

            var picture = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, Image = LoadPicture(), Margin = new Padding(10, 0, 0, 0) };

            var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, Padding = new Padding(12, 6, 10, 6), Tag = "soft" };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
            bottom.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bottom.Controls.Add(activity, 0, 0);
            var credit = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            credit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            credit.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            credit.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            credit.Controls.Add(picture, 0, 0);
            credit.Controls.Add(new Label { Text = Credit, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Margin = new Padding(10, 0, 0, 0), Tag = "heading", Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) }, 0, 1);
            bottom.Controls.Add(credit, 1, 0);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Margin = Padding.Empty };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 166));
            host.Margin = Padding.Empty;
            layout.Controls.Add(banner, 0, 0);
            layout.SetColumnSpan(banner, 2);
            menu.Tag = "soft"; host.Tag = "page";
            layout.Controls.Add(menu, 0, 1);
            layout.Controls.Add(host, 1, 1);
            layout.Controls.Add(bottom, 0, 2);
            layout.SetColumnSpan(bottom, 2);
            Controls.Add(layout);
            ApplyTheme();
            ResumeLayout(false);
            PerformLayout();

            Shown += (s, e) => { ApplyTheme(); ShowPage(0); StartupCheck(); };
            FormClosing += OnClosingForm;
            FormClosed += (s, e) => SaveWindow();
        }

        // ---- Layout helpers

        FlowLayoutPanel AddPage(string title, string intro, Control body)
        {
            var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 10, 14, 8), Visible = false, Name = title };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var heading = new Label { Text = title, AutoSize = true, Tag = "heading", Font = new Font("Segoe UI", 14f, FontStyle.Bold) };
            var label = new Label { Text = intro, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(3, 3, 3, 8), Visible = intro != null };
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            layout.Controls.Add(heading, 0, 0);
            layout.Controls.Add(label, 0, 1);
            if (body != null) layout.Controls.Add(body, 0, 2);
            layout.Controls.Add(buttons, 0, 3);
            page.Controls.Add(layout);
            pages.Add(page);
            host.Controls.Add(page);

            int index = pages.Count - 1;
            var nav = new NavButton { Text = title, Size = new Size(164, 36), Margin = new Padding(0, 0, 0, 1) };
            nav.Click += (s, e) => ShowPage(index);
            menuButtons.Add(nav);
            menu.Controls.Add(nav);
            return buttons;
        }

        void ShowPage(int index)
        {
            loading = true;
            currentPage = pages[index].Name;
            for (int i = 0; i < pages.Count; i++) pages[i].Visible = i == index;
            PaintMenu();
            RefreshTab();
            loading = false;
        }

        void PaintMenu()
        {
            for (int i = 0; i < pages.Count; i++)
            {
                bool selected = pages[i].Name == currentPage;
                menuButtons[i].BackColor = selected ? Palette.Accent : Palette.Soft;
                menuButtons[i].ForeColor = selected ? Color.White : Palette.Text;
                menuButtons[i].Invalidate();
            }
        }

        // The first button on each page is the main action and is filled in.
        static void AddButton(FlowLayoutPanel panel, string text, Action click)
        {
            bool main = panel.Controls.Count == 0;
            var b = new RoundButton { Text = text, AutoSize = true, MinimumSize = new Size(100, 38), Padding = new Padding(10, 2, 10, 2), Tag = main ? "main" : "secondary", BackColor = main ? Accent : Color.White, ForeColor = main ? Color.White : Accent };
            b.FlatAppearance.BorderColor = Accent;
            b.Click += (s, e) => { try { click(); } catch (Exception ex) { ShowError(ex); } };
            panel.Controls.Add(b);
        }

        // The creator's picture is built into the app and cannot be swapped by adding a file.
        static Image LoadPicture()
        {
            Stream built = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png");
            return built == null ? null : new Bitmap(built);
        }

        static TickList MakeList(params string[] columns) { return new TickList(columns); }

        void BuildPages()
        {
            BuildGamePage();

            powerLabel = new Label { AutoSize = true, Margin = new Padding(3, 10, 3, 3) };
            var p = AddPage("Power", "Your original settings are saved first. Use Undo changes to put them back.", powerLabel);
            AddButton(p, "High performance", () => Start("Changing power plan", () => kit.SetHighPerformance()));
            AddButton(p, "Enable Game Mode", () => Start("Enabling Game Mode", () => kit.EnableGameMode()));
            AddButton(p, "Balanced power plan", () => Start("Changing power plan", () => kit.SetBalanced()));

            appList = MakeList("Application", "Memory", "Note");
            appList.RowChecked += AppTicked;
            var a = AddPage("Close apps", "Open apps are listed first. Tick any to close while gaming; ticked apps stay listed after they close.", appList);
            AddButton(a, "Close ticked apps", CloseApps);
            AddButton(a, "Add app...", AddApp);
            AddButton(a, "Remove added app", RemoveApp);
            AddButton(a, "Refresh", RefreshTab);

            serviceList = MakeList("Service", "Status", "Note");
            Remember(serviceList, settings.Services, i => ((ServiceEntry)i.Tag).Name);
            var s = AddPage("Services", "Optional. Tick Windows services to pause for now. If unsure, leave them running.", serviceList);
            AddButton(s, "Stop ticked services", StopServices);
            AddButton(s, "Restore stopped services", () => Start("Restoring services", () => kit.RestoreServices(Progress)));

            cleanList = MakeList("Item", "Size", "Note");
            Remember(cleanList, settings.Cleanup, i => i.Text);
            foreach (var row in new[] {
                new[] { "Windows temporary files", "", AgeNote() },
                new[] { "User temporary files", "", AgeNote() },
                new[] { "DirectX shader cache", "", "May cause brief stutter while rebuilding" },
                new[] { "Thumbnail cache", "", "Files in use are skipped" },
                new[] { "FiveM cache", "", "Close FiveM first; server files download again" },
                new[] { "Recycle Bin", "", "All drives; asks again first" } })
                cleanList.Add(new Row(row));
            var c = AddPage("Clean up", "Tick as many as you like. Deleted files cannot be recovered. NVIDIA caches are left alone.", cleanList);
            AddButton(c, "Scan sizes", ScanSizes);
            AddButton(c, "Clean ticked", Clean);
            AddButton(c, "Select all", () => { foreach (Row i in cleanList.Rows) i.Checked = true; });
            AddButton(c, "Select none", () => { foreach (Row i in cleanList.Rows) i.Checked = false; });

            diagText = new LogView();
            var d = AddPage("My PC", "Information about your PC. Nothing is changed.", diagText);
            AddButton(d, "Check my PC", () => { diagText.Clear(); Start("Reading PC details", () => WindowsSystem.Diagnostics(sys, t => Append(diagText, t), Progress)); });
            AddButton(d, "Copy", () => { if (diagText.Box.TextLength > 0) Clipboard.SetText(diagText.Box.Text); });

            netText = new LogView();
            var n = AddPage("Network", "Start with Test connection to check for lag at home or beyond. None of these boost FPS.", netText);
            AddButton(n, "Test connection", TestConnection);
            AddButton(n, "Flush DNS cache", () => Network("Flushing DNS", "ipconfig.exe", "/flushdns"));
            AddButton(n, "Show configuration", () => Network("Reading configuration", "ipconfig.exe", "/all"));
            AddButton(n, "Reset Winsock...", ResetWinsock);

            restoreText = new LogView();
            var r = AddPage("Undo changes", "Undo power plan, service and Game Mode changes. Closed apps, deleted files and Winsock resets cannot be undone.", restoreText);
            AddButton(r, "Restore everything", () => Start("Restoring", RestoreAll));
            AddButton(r, "Services", () => Start("Restoring services", () => kit.RestoreServices(Progress)));
            AddButton(r, "Power plan", () => Start("Restoring power plan", () => kit.RestorePowerPlan()));
            AddButton(r, "Game Mode", () => Start("Restoring Game Mode", () => kit.RestoreRegistry()));
            AddButton(r, "Open log folder", OpenLogFolder);

            BuildSettingsPage();
        }

        void OpenLogFolder() { Process.Start("explorer.exe", "\"" + kit.DataDir + "\""); }

        // ---- Background work

        void Ui(Action a) { if (InvokeRequired) Invoke(a); else a(); }
        static void Append(LogView box, string text) { box.Invoke((Action)(() => box.AddLine(text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine)))); }
        void Say(string text) { Ui(() => output.AddLine(text)); }

        void Progress(int done, int total)
        {
            Ui(() => bar.Show(done, total));
        }

        int failures;                   // things that did not work during the current task
        void Failed() { Interlocked.Increment(ref failures); }

        void Start(string title, Action work, Action after = null)
        {
            if (busy) return;
            failures = 0;
            busy = true; host.Enabled = menu.Enabled = false; status.Text = title + "..."; bar.Busy();
            var thread = new Thread(() =>
            {
                Exception error = null;
                try { work(); } catch (Exception e) { error = e; }
                BeginInvoke((Action)(() =>
                {
                    busy = false; host.Enabled = menu.Enabled = true;
                    bar.Finish(error == null && failures == 0);
                    status.Text = title + (error != null ? ": failed" : failures > 0 ? ": finished with problems, see the messages below" : ": finished");
                    if (error != null) { try { kit.Log("Error: " + error.Message); } catch { } ShowError(error); }
                    try { if (after != null) after(); else RefreshTab(); } catch (Exception e) { ShowError(e); }
                }));
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        static void ShowError(Exception e) { MessageBox.Show(e.Message, "Gaming Optimisation Toolkit", MessageBoxButtons.OK, MessageBoxIcon.Error); }

        bool Confirm(string question)
        {
            bool yes = false;
            Ui(() => yes = MessageBox.Show(this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes);
            return yes;
        }

        void RefreshTab()
        {
            bool before = loading;
            loading = true;
            try
            {
                switch (currentPage)
                {
                    case "Game ready": RefreshReady(); break;
                    case "Clean up": RefreshCleanup(); break;
                    case "Settings": RefreshSettings(); break;
                    case "Power": powerLabel.Text = "Active power plan: " + sys.GetActivePlan().Name; break;
                    case "Close apps": RefreshApps(); break;
                    case "Services": RefreshServices(); break;
                    case "Undo changes": RefreshRestore(); break;
                }
            }
            catch (Exception e) { Say(e.Message); }
            finally { loading = before; }
        }

        // ---- Apps

        // This user's processes with the app's names, whether or not they may be closed.
        static List<Process> Named(AppEntry app)
        {
            int session = Process.GetCurrentProcess().SessionId;
            return app.Processes.SelectMany(n => Process.GetProcessesByName(n)).Where(p => { try { return p.SessionId == session; } catch { return false; } }).ToList();
        }

        // Those that may be closed, judged by where each program file actually is.
        static List<Process> Running(AppEntry app) { return Named(app).Where(Allowed).ToList(); }

        static bool Allowed(Process p)
        {
            try { return ProcessRules.MayClose(p.ProcessName, WindowsSystem.ProcessPath(p), Environment.GetFolderPath(Environment.SpecialFolder.Windows)); }
            catch { return false; }
        }

        static bool Gone(Process p) { try { return p.HasExited; } catch { return false; } }

        void RefreshApps()
        {
            appList.Clear();
            var snapshot = processSource();
            var listed = AllApps();
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            listed.AddRange(OpenApps.Find(snapshot, listed.SelectMany(a => a.Processes), listed.Select(a => a.Name), windows, Process.GetCurrentProcess().Id)
                .Select(o => new AppEntry(o.Name, "", o.Process) { Detected = true, Background = o.Background }));
            var rows = listed.Select(app =>
            {
                var mine = snapshot.Where(p => app.Processes.Contains(p.Name, StringComparer.OrdinalIgnoreCase)).ToList();
                return new { app, open = mine.Count > 0, memory = mine.Sum(p => p.Memory) };
            })
            // Closed apps are only shown if you ticked them or added them yourself.
            .Where(x => x.open || settings.Apps.Contains(x.app.Name) || x.app.Custom)
            .OrderByDescending(x => x.open).ThenByDescending(x => x.memory).ThenBy(x => x.app.Name).ToList();
            foreach (bool background in new[] { false, true })
            {
                var section = rows.Where(x => x.app.Background == background).ToList();
                if (section.Count == 0) continue;
                appList.Add(background ? new Row("Background apps", "No open window, includes system tray apps") { Header = true } : new Row("Apps") { Header = true });
                foreach (var row in section)
                {
                    var item = new Row(row.app.Name, row.open ? Cleaner.Size(row.memory) : "Not running", row.app.Note) { Tag = row.app };
                    appList.Add(item);
                    item.Checked = settings.Apps.Contains(row.app.Name);
                }
            }
        }

        // Every program running for this user, read once per refresh.
        static List<ProcInfo> Snapshot()
        {
            var descriptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int session = Process.GetCurrentProcess().SessionId;
            var result = new List<ProcInfo>();
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.SessionId != session) continue;
                    var info = new ProcInfo { Id = p.Id, Name = p.ProcessName, Memory = p.WorkingSet64, HasWindow = p.MainWindowHandle != IntPtr.Zero };
                    info.Path = WindowsSystem.ProcessPath(p);
                    if (info.Path != null)
                    {
                        string description;
                        if (!descriptions.TryGetValue(info.Path, out description))
                        {
                            try { description = FileVersionInfo.GetVersionInfo(info.Path).FileDescription; } catch { }
                            descriptions[info.Path] = description;
                        }
                        info.Description = description;
                    }
                    result.Add(info);
                }
                catch { }       // the process ended or cannot be read
            }
            return result;
        }

        // Remembers an open app when it is ticked, so it can be closed next time too.
        void AppTicked(Row row)
        {
            if (loading) return;
            var app = (AppEntry)row.Tag;
            if (app.Detected && row.Checked && !settings.Custom.Any(c => c.Name == app.Name))
                settings.Custom.Add(new CustomApp { Name = app.Name, Process = app.Processes[0], Auto = true });
            if (!row.Checked) { settings.Custom.RemoveAll(c => c.Auto && c.Name == app.Name); skippedApps.Remove(app.Name); }
            Settings.Tick(settings.Apps, app.Name, row.Checked);
            SaveSettings();
        }

        void CloseApps()
        {
            var chosen = appList.Ticked.Select(i => (AppEntry)i.Tag).Where(x => Named(x).Count > 0).ToList();
            if (chosen.Count == 0) { status.Text = "Tick at least one running application."; return; }
            if (!Confirm("Close: " + string.Join(", ", chosen.Select(x => x.Name)) + "?")) return;
            Start("Closing applications", () =>
            {
                for (int i = 0; i < chosen.Count; i++)
                {
                    Progress(i, chosen.Count);
                    CloseOne(chosen[i]);
                }
            });
        }

        // Runs in the background. Asks before force closing.
        void CloseOne(AppEntry app)
        {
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
            bool asked = false;             // whether any window could be asked to close
            foreach (var p in procs) try { if (p.MainWindowHandle != IntPtr.Zero) { p.CloseMainWindow(); asked = true; } } catch { }
            for (int t = 0; asked && t < 20 && Running(app).Count > 0; t++) Thread.Sleep(250);
            var left = Running(app);
            var tried = new HashSet<int>();
            var errors = new Dictionary<int, string>();
            if (left.Count > 0)
            {
                string why = asked ? " is still running (it may have minimised to the tray)." : " is running in the background, so it cannot be asked to close.";
                if (!Confirm(app.Name + why + "\n\nForce close it? Unsaved work will be lost.")) { Failed(); Say(app.Name + " left running."); return; }
                ForceClose(() => Running(app), tried, errors);
            }
            Thread.Sleep(3000);             // some launchers start themselves again after a moment
            var remaining = Running(app);
            string result = remaining.Count == 0 ? "Closed application: " + app.Name + "."
                : "Could not fully close: " + app.Name + ". " + Describe(remaining, tried, errors)
                  + " Try Exit on its icon near the clock.";
            if (remaining.Count > 0) Failed();
            kit.Log(result); Say(result);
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

        // ---- Services

        void RefreshServices()
        {
            serviceList.Clear();
            foreach (ServiceEntry e in Services)
            {
                var item = new Row(e.Label, sys.ServiceStatus(e.Name) ?? "Not found", e.Note) { Tag = e };
                serviceList.Add(item);
                item.Checked = settings.Services.Contains(e.Name);
            }
        }

        void StopServices()
        {
            var chosen = serviceList.Ticked.Select(i => (ServiceEntry)i.Tag).ToList();
            if (chosen.Count == 0) { status.Text = "Tick at least one service."; return; }
            if (!Confirm("Stop: " + string.Join(", ", chosen.Select(x => x.Label)) + "?")) return;
            Start("Stopping services", () => { for (int i = 0; i < chosen.Count; i++) { Progress(i, chosen.Count); kit.StopService(chosen[i].Name); } });
        }

        // ---- Cleanup

        CleanTarget[] Targets()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            Func<string, string, string> join = (root, child) => string.IsNullOrEmpty(root) ? null : Path.Combine(root, child);
            return new[] {
                new CleanTarget { Name = "Windows temporary files", Path = join(win, "Temp"), Recurse = true, AgeHours = settings.TempHours },
                new CleanTarget { Name = "User temporary files", Path = join(local, "Temp"), Recurse = true, AgeHours = settings.TempHours },
                new CleanTarget { Name = "DirectX shader cache", Path = join(local, "D3DSCache"), Recurse = true },
                new CleanTarget { Name = "Thumbnail cache", Path = join(local, @"Microsoft\Windows\Explorer"), Prefix = "thumbcache_", Suffix = ".db" },
                settings.FiveMFolder == null ? Cleaner.FiveM(local) : Cleaner.FiveMAt(Cleaner.ResolveFiveM(settings.FiveMFolder))
            };
        }

        string AgeNote() { return "Over " + (settings.TempHours == 24 ? "24 hours" : settings.TempHours / 24 + " days") + " old"; }

        void RefreshCleanup()
        {
            for (int i = 0; i < 2; i++)
                if (cleanList.Rows[i].Cells[2] != AgeNote()) { cleanList.SetCell(i, 2, AgeNote()); cleanList.SetCell(i, 1, ""); }
            foreach (Row i in cleanList.Rows) i.Checked = settings.Cleanup.Contains(i.Text);
        }

        // Covers FiveM itself and its helper processes, such as the in-game process.
        static bool FiveMRunning()
        {
            return Process.GetProcesses().Any(p => { try { return p.ProcessName.StartsWith("FiveM", StringComparison.OrdinalIgnoreCase); } catch { return false; } });
        }

        ScanResult ScanOne(CleanTarget t)
        {
            Ui(() => { status.Text = "Scanning " + t.Name + "..."; bar.Busy(); });
            return Cleaner.Scan(t, n => Ui(() => status.Text = "Scanning " + t.Name + ": " + n + " files"));
        }

        void ScanSizes()
        {
            var targets = Targets();
            Start("Scanning", () =>
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    int row = i; var scan = ScanOne(targets[i]);
                    Ui(() => cleanList.SetCell(row, 1, Cleaner.Size(scan.Bytes)));
                }
            });
        }

        void Clean()
        {
            var chosen = Enumerable.Range(0, cleanList.Rows.Count).Where(i => cleanList.Rows[i].Checked).ToList();
            if (chosen.Count == 0) { status.Text = "Tick at least one item."; return; }
            var targets = Targets();
            var files = chosen.Where(i => i < targets.Length).ToList();
            int fiveM = Array.FindIndex(targets, t => t.Name == "FiveM cache");
            if (files.Contains(fiveM) && FiveMRunning())
            {
                files.Remove(fiveM);
                MessageBox.Show(this, "FiveM is running, so its cache will not be cleaned. Close FiveM and try again.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            if (files.Count > 0 && !Confirm("Permanently delete:\n\n" + string.Join("\n", files.Select(i => targets[i].Name)) + "?")) files.Clear();
            bool bin = chosen.Contains(targets.Length) && Confirm("PERMANENTLY empty the Recycle Bin on all drives?\n\nThis cannot be undone.");
            if (files.Count == 0 && !bin) return;
            Start("Cleaning", () =>
            {
                foreach (int index in files)
                {
                    CleanTarget t = targets[index];
                    if (index == fiveM && FiveMRunning()) { Failed(); Say("FiveM cache skipped because FiveM is running."); continue; }
                    ScanResult scan = ScanOne(t);
                    int deleted, skipped; long bytes;
                    Ui(() => status.Text = "Cleaning " + t.Name + "...");
                    Cleaner.Delete(scan, out deleted, out skipped, out bytes, Progress);
                    string message = t.Name + ": deleted " + deleted + " files (" + Cleaner.Size(bytes) + "), skipped " + skipped + " in use or protected.";
                    kit.Log(message); Say(message);
                    int row = index; Ui(() => cleanList.SetCell(row, 1, ""));
                }
                if (bin)
                {
                    Ui(() => { status.Text = "Emptying Recycle Bin..."; bar.Busy(); });
                    int code = WindowsSystem.EmptyRecycleBin();
                    if (code != 0 && code != unchecked((int)0x8000FFFF)) Failed();      // that code usually means already empty
                    string message = code == 0 ? "Recycle Bin emptied." : "Recycle Bin not emptied (it may already be empty). Code 0x" + code.ToString("X8");
                    kit.Log(message); Say(message);
                }
            });
        }

        // ---- Network

        void Network(string title, string exe, string args)
        {
            netText.Clear();
            Start(title, () =>
            {
                string text; int code = WindowsSystem.Run(WindowsSystem.System32(exe), args, out text);
                Append(netText, text);
                if (code != 0) Failed();
                kit.Log(exe + " " + args + " (exit code " + code + ").");
            });
        }

        void TestConnection()
        {
            netText.Clear();
            Start("Testing connection", () =>
            {
                WindowsSystem.ConnectionTest(t => { Append(netText, t); if (t.StartsWith("Result:")) kit.Log("Connection test. " + t); }, Progress);
            });
        }

        Func<UpdateResult> updateCheck = Updates.Check;

        void CheckForUpdates()
        {
            UpdateResult result = null;
            Start("Checking for updates", () => result = updateCheck(), () =>
            {
                RefreshTab();
                if (result == null) return;
                Say(result.Message);
                if (!result.Newer) { MessageBox.Show(this, result.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                OfferUpdate(result);
            });
        }

        // Quietly looks for a new version when the app opens. Nothing is said unless there is one.
        void StartupCheck()
        {
            if (!settings.CheckUpdates) return;
            var thread = new Thread(() =>
            {
                try
                {
                    UpdateResult result = updateCheck();
                    if (!result.Newer) return;
                    BeginInvoke((Action)(() =>
                    {
                        try
                        {
                            Say(result.Message);
                            // Do not interrupt a task that has already been started.
                            if (busy) Say("Use Check for updates when this task has finished.");
                            else OfferUpdate(result);
                        }
                        catch (Exception e) { ShowError(e); }
                    }));
                }
                catch (InvalidOperationException) { }       // the window closed first
            });
            thread.IsBackground = true;
            thread.Start();
        }

        bool Ask(string question) { return MessageBox.Show(this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes; }

        void OfferUpdate(UpdateResult update)
        {
            if (!update.CanDownload) { if (Ask(update.Message + "\n\nOpen the download page?")) OpenPage(Updates.DownloadPage); return; }
            if (Ask(update.Message + "\n\nDownload it to your Downloads folder now?")) DownloadUpdate(update);
        }

        void DownloadUpdate(UpdateResult update)
        {
            string saved = null, problem = null;
            Start("Downloading version " + update.Version, () =>
            {
                try { saved = Updates.Download(update, WindowsSystem.DownloadsFolder(), Progress); }
                catch (Exception e) { problem = e.Message; }
            }, () =>
            {
                RefreshTab();
                if (saved == null)
                {
                    bar.Finish(false); status.Text = "The update was not downloaded.";
                    kit.Log("Update download failed: " + problem); Say("Update download failed: " + problem);
                    if (Ask("The update could not be downloaded.\n" + problem + "\n\nOpen the download page instead?")) OpenPage(Updates.DownloadPage);
                    return;
                }
                kit.Log("Downloaded version " + update.Version + " to " + saved); Say("Downloaded and checked: " + saved);
                MessageBox.Show(this, "Version " + update.Version + " is in your Downloads folder.\n\nTo update: close the toolkit, extract the zip, and replace your old files with the new ones. Your settings are kept.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                Process.Start("explorer.exe", "/select,\"" + saved + "\"");
            });
        }

        // Opens the browser or a folder through Explorer, so it does not run as administrator.
        static void OpenPage(string address) { Process.Start("explorer.exe", address); }

        void ResetWinsock()
        {
            using (var dialog = new Form { Text = "Reset Winsock", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Font = Font, AutoScaleMode = AutoScaleMode.Dpi })
            {
                var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(12) };
                var box = new TextBox { Width = 200 };
                var go = new RoundButton { Text = "Reset", DialogResult = DialogResult.OK, Enabled = false, AutoSize = true, MinimumSize = new Size(90, 36), Tag = "main" };
                var cancel = new RoundButton { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(90, 36), Tag = "secondary" };
                box.TextChanged += (s, e) => go.Enabled = box.Text == "RESET";
                panel.Controls.Add(new Label { AutoSize = true, Text = "This resets Windows network sockets and needs a restart.\nVPN, firewall or antivirus software may need repairing afterwards.\nThis app CANNOT undo it.\n\nType RESET to continue:" });
                panel.Controls.Add(box); panel.Controls.Add(go); panel.Controls.Add(cancel);
                dialog.Controls.Add(panel); dialog.CancelButton = cancel;
                ThemeDialog(dialog);
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
            }
            netText.Clear();
            Start("Resetting Winsock", () =>
            {
                string netsh = WindowsSystem.System32("netsh.exe"), before, after;
                WindowsSystem.Run(netsh, "winsock show catalog", out before);
                string record = Path.Combine(kit.DataDir, "winsock-before-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
                File.WriteAllText(record, before);
                int code = WindowsSystem.Run(netsh, "winsock reset", out after);
                if (code != 0) Failed();
                Append(netText, after + (code == 0 ? "\nRestart your PC to finish." : ""));
                kit.Log("Winsock reset (exit code " + code + "). Previous catalogue listed in " + record);
            });
        }

        // ---- Restore and closing

        void RestoreAll() { kit.RestoreServices(Progress); kit.RestorePowerPlan(); kit.RestoreRegistry(); }

        void RefreshRestore()
        {
            State s = kit.LoadState();
            var lines = new List<string> {
                "Saved power plan : " + (string.IsNullOrEmpty(s.PowerPlan) ? "nothing saved" : s.PowerPlan),
                "Stopped services : " + (s.Services.Count == 0 ? "none" : string.Join(", ", s.Services)),
                "Setting backups  : " + (s.Registry.Count == 0 ? "none" : string.Join(", ", s.Registry.Select(r => r.Name))),
                "", "Recent changes:" };
            if (File.Exists(kit.LogFile)) { var log = File.ReadAllLines(kit.LogFile); lines.AddRange(log.Skip(Math.Max(0, log.Length - 40))); }
            restoreText.SetLines(lines.ToArray());
        }

        void OnClosingForm(object sender, FormClosingEventArgs e)
        {
            if (busy) { e.Cancel = true; status.Text = "Please wait for the current task to finish."; return; }
            if (closing || e.CloseReason != CloseReason.UserClosing) return;
            bool pending;
            try { pending = kit.LoadState().Pending; } catch (Exception ex) { ShowError(ex); return; }
            if (!pending || settings.CloseAction == "Leave") return;
            // If restoring automatically has already failed once, ask instead of trying for ever.
            var answer = settings.CloseAction == "Restore" && !restoreFailed ? DialogResult.Yes
                : MessageBox.Show(this, "Restore your original settings before closing?\n\nChoose No if you are about to play. You can restore later.", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.No) return;
            e.Cancel = true;
            if (answer == DialogResult.Yes)
                Start("Restoring", RestoreAll, () =>
                {
                    // Stay open if anything could not be restored, so the message can be read.
                    if (!kit.LoadState().Pending) { closing = true; Close(); }
                    else { restoreFailed = true; Say("Not everything could be restored. Close again to choose what to do."); }
                });
        }

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (new Mutex(true, "GamingOptimisationToolkit", out first))
            {
                if (!first) { MessageBox.Show("The toolkit is already open.", "Gaming Optimisation Toolkit"); return; }
                try
                {
                    var system = new WindowsSystem();
                    string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GamingToolkit");
                    Application.Run(new MainForm(new Toolkit(system, data), system));
                }
                catch (Exception e) { ShowError(e); }
            }
        }
    }
}
