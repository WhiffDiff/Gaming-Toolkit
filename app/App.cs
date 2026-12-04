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
[assembly: AssemblyVersion("1.1.4.0")]

namespace GamingToolkit
{
    class ServiceEntry
    {
        public string Name, Label, Note, Tip;
        public ServiceEntry(string name, string label, string note, string tip) { Name = name; Label = label; Note = note; Tip = tip; }
    }

    public partial class MainForm : Form
    {
        static readonly ServiceEntry[] Services = {
            new ServiceEntry("WSearch", "Windows Search", "Start menu and file search will be slower", "Indexes your files so searches are quick. Stopping it makes Start menu and file searches slower."),
            new ServiceEntry("SysMain", "SysMain", "Little benefit on an SSD", "Preloads things you use often. Stopping it makes little difference on an SSD."),
            new ServiceEntry("DoSvc", "Delivery Optimisation", "Pauses some downloads; may restart itself", "Helps download Windows and Store updates. Stopping it can pause downloads."),
            new ServiceEntry("XblAuthManager", "Xbox Live Auth", "OPTIONAL: breaks Xbox / Game Pass sign-in", "Signs you in to Xbox services. Leave it running if you play Xbox or Game Pass games."),
            new ServiceEntry("XblGameSave", "Xbox Live Game Save", "OPTIONAL: stops Xbox cloud saves", "Syncs Xbox cloud saves. Leave it running if you use them."),
            new ServiceEntry("XboxNetApiSvc", "Xbox Live Networking", "OPTIONAL: affects Xbox multiplayer", "Handles Xbox online connections. Leave it running for Xbox multiplayer."),
            new ServiceEntry("XboxGipSvc", "Xbox Accessories", "OPTIONAL: may affect Xbox controllers", "Supports Xbox accessories. Leave it running if you use an Xbox controller.")
        };

        readonly Toolkit kit;
        readonly ISystem sys;
        TableLayoutPanel banner;
        FlowLayoutPanel header;
        Label subtitle;
        RoundButton updateButton;
        readonly Panel host = new Panel { Dock = DockStyle.Fill };
        readonly FlowLayoutPanel menu = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty, Padding = new Padding(8) };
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

            header = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Palette.Header, Margin = Padding.Empty, Padding = new Padding(16, 10, 16, 0) };
            header.Controls.Add(new Label { Text = "Gaming Optimisation Toolkit", AutoSize = true, ForeColor = Color.White, Font = new Font("Segoe UI", 17f, FontStyle.Bold) });
            subtitle = new Label { Text = "Get your PC ready to play, then put everything back afterwards.  \u00b7  v" + Updates.Current, AutoSize = true };
            header.Controls.Add(subtitle);

            updateButton = new RoundButton { OnHeader = true, Text = "Check for updates", Radius = 18, AutoSize = true, MinimumSize = new Size(140, 36), ForeColor = Color.White, BackColor = Palette.Header, Anchor = AnchorStyles.Right, Margin = new Padding(0, 0, 16, 0) };
            updateButton.Click += (s, e) => { try { CheckForUpdates(); } catch (Exception ex) { ShowError(ex); } };
            banner = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Palette.Header, ForeColor = Color.White, Margin = Padding.Empty, Tag = "header" };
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
            var menuArea = new ScrollArea(menu) { Tag = "soft" };
            // The buttons narrow a little if the scrollbar is needed.
            menuArea.WidthChanged += width => { foreach (NavButton b in menuButtons) b.Width = width - menu.Padding.Horizontal; };
            layout.Controls.Add(menuArea, 0, 1);
            layout.Controls.Add(host, 1, 1);
            layout.Controls.Add(bottom, 0, 2);
            layout.SetColumnSpan(bottom, 2);
            Controls.Add(layout);
            SetUpTips(tips);
            ApplyHints();
            Hint(updateButton, "Checks GitHub for a newer version.");
            offerTimer.Tick += (s, e) => OfferWaitingUpdate();
            ApplyTheme();
            ResumeLayout(false);
            PerformLayout();

            Shown += (s, e) => { ApplyTheme(); ShowPage(0); WarnIfOtherAccount(); StartupCheck(); };
            FormClosing += OnClosingForm;
            FormClosed += (s, e) => { offerTimer.Stop(); SaveWindow(); };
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
        void AddButton(FlowLayoutPanel panel, string text, Action click)
        {
            bool main = panel.Controls.Count == 0;
            var b = new RoundButton { Text = text, AutoSize = true, MinimumSize = new Size(100, 38), Padding = new Padding(10, 2, 10, 2), Tag = main ? "main" : "secondary", BackColor = main ? Palette.Accent : Palette.Page, ForeColor = main ? Color.White : Palette.Heading };
            b.FlatAppearance.BorderColor = Palette.Accent;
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
            appList.Sortable = 2;
            appList.EnableSearch("Search apps...");
            appList.Tips = tips;
            appList.RowChecked += AppTicked;
            appList.HeadingClicked += SortApps;
            tickedLabel = new Label { AutoSize = true, Tag = "muted", Margin = new Padding(3, 4, 3, 0), Text = "No apps ticked" };
            var appBody = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            appBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            appBody.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            appBody.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            appList.Margin = new Padding(3, 3, 3, 0);
            appBody.Controls.Add(appList, 0, 0);
            appBody.Controls.Add(tickedLabel, 0, 1);
            var a = AddPage("Close apps", "Tick apps to close while gaming; ticked apps stay listed. Click Application or Memory to sort.", appBody);
            AddButton(a, "Close ticked apps", CloseApps);
            AddButton(a, "Tick suggested", TickSuggested);
            AddButton(a, "Tick all", TickAll);
            AddButton(a, "Untick all", UntickAll);
            AddButton(a, "Add app...", AddApp);
            AddButton(a, "Remove added app", RemoveApp);
            AddButton(a, "Refresh", RefreshTab);

            serviceList = MakeList("Service", "Status", "Note");
            serviceList.Tips = tips;
            Remember(serviceList, settings.Services, i => ((ServiceEntry)i.Tag).Name);
            var s = AddPage("Services", "Optional. Tick Windows services to pause for now. If unsure, leave them running.", serviceList);
            AddButton(s, "Stop ticked services", StopServices);
            AddButton(s, "Restore stopped services", () => Start("Restoring services", () => kit.RestoreServices(Progress)));

            cleanList = MakeList("Item", "Size", "Note");
            cleanList.Tips = tips;
            Remember(cleanList, settings.Cleanup, i => i.Text);
            foreach (var row in new[] {
                new[] { "Windows temporary files", "", AgeNote() },
                new[] { "User temporary files", "", AgeNote() },
                new[] { "DirectX shader cache", "", "May cause brief stutter while rebuilding" },
                new[] { "Thumbnail cache", "", "Files in use are skipped" },
                new[] { "FiveM cache", "", "Close FiveM first; server files download again" },
                new[] { "Recycle Bin", "", "All drives; asks again first" } })
                cleanList.Add(new Row(row));
            string[] about = {
                "Leftover files that Windows and installers no longer need.",
                "Leftover files that your apps have created.",
                "Saved graphics data. It is rebuilt, so games may stutter briefly at first.",
                "Saved picture previews. Windows makes them again.",
                "Downloaded server files. Joining a server downloads them again.",
                "Permanently deletes everything in the Recycle Bin." };
            for (int i = 0; i < about.Length; i++) cleanList.Rows[i].Tip = Wrap(about[i]);
            var c = AddPage("Clean up", "Tick as many as you like. Deleted files cannot be recovered. NVIDIA caches are left alone.", cleanList);
            AddButton(c, "Scan sizes", ScanSizes);
            AddButton(c, "Clean ticked", Clean);
            AddButton(c, "Select all", () => { foreach (Row i in cleanList.Rows) i.Checked = true; });
            AddButton(c, "Select none", () => { foreach (Row i in cleanList.Rows) i.Checked = false; });

            BuildMyPcPage();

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
            busy = true; host.Enabled = menu.Enabled = updateButton.Enabled = false; status.Text = title + "..."; bar.Busy();
            var thread = new Thread(() =>
            {
                Exception error = null;
                try { work(); } catch (Exception e) { error = e; }
                BeginInvoke((Action)(() =>
                {
                    busy = false; host.Enabled = menu.Enabled = updateButton.Enabled = true;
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

        int asking;                     // how many questions or messages are on screen
        Func<string, bool> askYesNo, offerYesNo;        // replaced during testing

        // Everything that waits for an answer goes through here, so nothing else pops up over it.
        T WhileAsking<T>(Func<T> show)
        {
            asking++;
            try { return show(); }
            finally { asking--; }
        }

        static void Fatal(Exception e) { MessageBox.Show(e.Message, "Gaming Optimisation Toolkit", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        void ShowError(Exception e) { WhileAsking(() => MessageBox.Show(e.Message, "Gaming Optimisation Toolkit", MessageBoxButtons.OK, MessageBoxIcon.Error)); }
        void Tell(string message, MessageBoxIcon icon = MessageBoxIcon.Information) { WhileAsking(() => MessageBox.Show(this, message, Text, MessageBoxButtons.OK, icon)); }

        bool Confirm(string question)
        {
            bool yes = false;
            Ui(() => yes = WhileAsking(() => askYesNo != null ? askYesNo(question)
                : MessageBox.Show(this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes));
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
                    case "My PC": if (pcView == PcView.Storage) ShowDrives(); else if (pcView == PcView.Largest) ShowLargest(); break;
                }
            }
            catch (Exception e) { Say(e.Message); }
            finally { loading = before; }
        }

        // ---- Services

        void RefreshServices()
        {
            serviceList.Clear();
            foreach (ServiceEntry e in Services)
            {
                var item = new Row(e.Label, sys.ServiceStatus(e.Name) ?? "Not found", e.Note) { Tag = e, Tip = Wrap(e.Tip) };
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

        // Null if there is a FiveM folder to clean, otherwise what to tell the person.
        string FiveMProblem()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string folder = settings.FiveMFolder ?? (string.IsNullOrEmpty(local) ? null : Path.Combine(Path.Combine(local, "FiveM"), "FiveM.app"));
            if (Cleaner.ResolveFiveM(folder) != null) return null;
            return settings.FiveMFolder != null ? "FiveM cache: the folder chosen in Settings could not be found, so nothing was cleaned."
                : "FiveM cache: FiveM could not be found. If it is installed somewhere else, choose its folder in Settings.";
        }

        const int FiveMRow = 4;
        void ForgetFiveMSize() { cleanList.SetCell(FiveMRow, 1, ""); }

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
                    int row = i;
                    string problem = i == FiveMRow ? FiveMProblem() : null;
                    if (problem != null) { Say(problem); kit.Log(problem); Ui(() => cleanList.SetCell(row, 1, "Not found")); continue; }
                    var scan = ScanOne(targets[i]);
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
            int fiveM = FiveMRow;
            string missing = files.Contains(fiveM) ? FiveMProblem() : null;
            if (missing != null)
            {
                files.Remove(fiveM);
                cleanList.SetCell(fiveM, 1, "Not found");
                Say(missing); kit.Log(missing);
                status.Text = "FiveM was not found. See the message below.";
            }
            if (files.Contains(fiveM) && FiveMRunning())
            {
                files.Remove(fiveM);
                Tell("FiveM is running, so its cache will not be cleaned. Close FiveM and try again.");
            }
            if (files.Count > 0 && !Confirm("Permanently delete:\n\n" + string.Join("\n", files.Select(i => targets[i].Name)) + "?")) files.Clear();
            bool bin = chosen.Contains(targets.Length) && Confirm("PERMANENTLY empty the Recycle Bin on all drives?\n\nThis cannot be undone.");
            if (files.Count == 0 && !bin) return;
            Start("Cleaning", () =>
            {
                if (missing != null && settings.FiveMFolder != null) Failed();      // otherwise they may simply not have FiveM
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
            if (busy) return;               // a waiting offer is kept
            UpdateResult result = null;
            waitingUpdate = null;
            Start("Checking for updates", () => result = updateCheck(), () =>
            {
                RefreshTab();
                if (result == null) return;
                Say(result.Message);
                if (!result.Newer) { Tell(result.Message); return; }
                OfferUpdate(result);
            });
        }

        UpdateResult waitingUpdate;     // found at startup, waiting for a quiet moment
        readonly System.Windows.Forms.Timer offerTimer = new System.Windows.Forms.Timer { Interval = 500 };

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
                        Say(result.Message);
                        waitingUpdate = result;
                        offerTimer.Start();
                        OfferWaitingUpdate();
                    }));
                }
                catch (InvalidOperationException) { }       // the window closed first
            });
            thread.IsBackground = true;
            thread.Start();
        }

        // Waits until no task is running and no other question is open.
        void OfferWaitingUpdate()
        {
            if (waitingUpdate == null) { offerTimer.Stop(); return; }
            if (busy || asking > 0 || !Visible) return;
            UpdateResult update = waitingUpdate;
            waitingUpdate = null;
            offerTimer.Stop();
            try { OfferUpdate(update); }
            catch (Exception e) { ShowError(e); }
        }

        bool Ask(string question)
        {
            return WhileAsking(() => offerYesNo != null ? offerYesNo(question) : MessageBox.Show(this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes);
        }

        // Warns when an administrator password for a different account was used to open the toolkit.
        Func<string> otherAccount = WindowsSystem.OtherAccount;

        void WarnIfOtherAccount()
        {
            string signedIn = otherAccount();
            if (signedIn == null) return;
            string warning = "The toolkit is running as a different account (" + Environment.UserName + ") from the one signed in to Windows (" + signedIn + ").\n\n"
                + "Game Mode, user temporary files, shader and thumbnail caches, FiveM, the Recycle Bin, downloads and saved settings will apply to " + Environment.UserName + ", not to " + signedIn + ".";
            Say("Warning: " + warning.Replace("\n\n", " "));
            kit.Log("Running as " + Environment.UserName + " while " + signedIn + " is signed in.");
            Tell(warning, MessageBoxIcon.Warning);
        }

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
                Tell("Version " + update.Version + " is in your Downloads folder.\n\nTo update: close the toolkit, extract the zip, and replace your old files with the new ones. Your settings are kept.");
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
                if (WhileAsking(() => dialog.ShowDialog(this)) != DialogResult.OK) return;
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
                : WhileAsking(() => MessageBox.Show(this, "Restore your original settings before closing?\n\nChoose No if you are about to play. You can restore later.", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question));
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
                catch (Exception e) { Fatal(e); }
            }
        }
    }
}
