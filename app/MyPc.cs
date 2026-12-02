// The My PC page: PC details, the performance check and the storage view.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace GamingToolkit
{
    public partial class MainForm
    {
        enum PcView { Storage, Performance, Details, Largest }      // the first three have a button each

        PcView pcView = PcView.Details;
        Label pcIntro;
        RoundButton[] pcTabs;           // in the same order as PcView
        RoundButton addFolderButton, backButton;
        Panel largestPanel;
        FlowLayoutPanel largestTabs;
        ScrollArea largestArea;
        Label largestWarning;
        readonly StackPanel largestStack = new StackPanel();
        string largestDrive;
        bool savedLoaded;
        StoreKind largestKind;
        FlowLayoutPanel pcButtons;
        ScrollArea perfArea, storeArea;
        readonly StackPanel perfStack = new StackPanel(), storeStack = new StackPanel();
        List<CheckResult> performance = new List<CheckResult>();

        // Replaced during testing.
        Func<IList<ScreenInfo>> screenSource = () => Hardware.Screens();
        Func<IList<MemoryStick>> memorySource = () => Hardware.Memory();
        Func<List<DriveFigures>> driveSource = StorageScan.Drives;
        Func<DriveFigures, List<string>, string, Action<int>, Func<bool>, bool> scanDrive = ScanReal;
        Action<string> openFolder = folder => Process.Start("explorer.exe", "\"" + folder + "\"");

        void BuildMyPcPage()
        {
            diagText = new LogView();
            perfArea = new ScrollArea(perfStack) { Tag = "page", Visible = false };
            storeArea = new ScrollArea(storeStack) { Tag = "page", Visible = false };
            var body = new Panel { Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 3) };
            diagText.Margin = Padding.Empty;
            largestArea = new ScrollArea(largestStack) { Tag = "page" };
            largestTabs = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            AddButton(largestTabs, "Games", () => ListLargest(largestDrive, StoreKind.Games));
            AddButton(largestTabs, "Apps", () => ListLargest(largestDrive, StoreKind.Apps));
            largestPanel = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Visible = false };
            largestWarning = new Label { Dock = DockStyle.Bottom, Height = 26, AutoSize = false, TextAlign = ContentAlignment.BottomLeft, Font = new Font("Segoe UI", 9f), Tag = "muted", Margin = Padding.Empty };
            // The last added is docked first: the warning takes the bottom and the tabs the top, and the list gets the rest.
            largestPanel.Controls.Add(largestArea); largestPanel.Controls.Add(largestTabs); largestPanel.Controls.Add(largestWarning);
            body.Controls.Add(diagText); body.Controls.Add(perfArea); body.Controls.Add(storeArea); body.Controls.Add(largestPanel);

            pcButtons = AddPage("My PC", "", body);
            pcIntro = (Label)((TableLayoutPanel)pcButtons.Parent).GetControlFromPosition(0, 1);
            AddButton(pcButtons, "Storage", () => { ShowPc(PcView.Storage); ShowDrives(); });
            AddButton(pcButtons, "Performance check", CheckPerformance);
            AddButton(pcButtons, "Check my PC", () => { ShowPc(PcView.Details); diagText.Clear(); Start("Reading PC details", () => WindowsSystem.Diagnostics(sys, t => Append(diagText, t), Progress)); });
            AddButton(pcButtons, "Copy", CopyShown);
            AddButton(pcButtons, "Add game folder...", BrowseGameFolder);
            AddButton(pcButtons, "Back to drives", () => { ShowPc(PcView.Storage); ShowDrives(); if (!busy) status.Text = "Ready"; });
            var buttons = pcButtons.Controls.Cast<RoundButton>().ToArray();
            pcTabs = buttons.Take(3).ToArray();
            addFolderButton = buttons[4];
            backButton = buttons[5];
            buttons[3].Tag = "secondary";
            pcButtons.Controls.SetChildIndex(backButton, 0);        // so it comes before Copy
            ShowPc(PcView.Details);
            FormClosed += (s, e) => CancelScan();
        }

        // Switches between the three views. The button for the one on show is filled in.
        void ShowPc(PcView view)
        {
            pcView = view;
            diagText.Visible = view == PcView.Details;
            perfArea.Visible = view == PcView.Performance;
            storeArea.Visible = view == PcView.Storage;
            largestPanel.Visible = backButton.Visible = view == PcView.Largest;
            pcIntro.Text = view == PcView.Largest ? DriveCard.Label(largestKind) + " on the " + (largestDrive ?? "").TrimEnd('\\') + " drive, largest first. Nothing is changed or deleted."
                : view == PcView.Details ? "Information about your PC. Nothing is changed."
                : view == PcView.Performance ? "Looks for common settings that hold back performance. It only reports and changes nothing."
                : "Shows what is using space on each drive. Nothing is changed or deleted.";
            addFolderButton.Visible = view == PcView.Storage;
            for (int i = 0; i < pcTabs.Length; i++) { pcTabs[i].Tag = i == (int)view ? "main" : "secondary"; pcTabs[i].Visible = view != PcView.Largest; }
            ThemeControls(pcButtons);
        }

        void CopyShown()
        {
            string text = pcView == PcView.Details ? diagText.Box.Text : pcView == PcView.Performance ? PerformanceText()
                : pcView == PcView.Largest ? LargestText() : StorageText();
            if (text.Length > 0) Clipboard.SetText(text);
        }

        // ---- Performance check

        void CheckPerformance()
        {
            ShowPc(PcView.Performance);
            var results = new List<CheckResult>();
            performance = new List<CheckResult>();
            perfStack.Show(new Control[0]);
            Start("Performance check", () =>
            {
                try { results.AddRange(PerformanceChecks.Screens(screenSource())); }
                catch (Exception e) { results.Add(new CheckResult(CheckLevel.Unknown, "Screen refresh rate", "Couldn't check", e.Message)); }
                Progress(1, 2);
                try { results.Add(PerformanceChecks.Memory(memorySource())); }
                catch (Exception e) { results.Add(new CheckResult(CheckLevel.Unknown, "Memory speed", "Couldn't check", e.Message)); }
            }, () =>
            {
                performance = results;
                ShowCards(perfStack, results.Select(r =>
                {
                    var card = new CheckCard(r);
                    if (r.OffersDisplaySettings) card.AddButton("Open display settings", () => OpenPage("ms-settings:display"), ShowError);
                    return (Control)card;
                }));
                int warnings = results.Count(r => r.State == CheckLevel.Warn), unknown = results.Count(r => r.State == CheckLevel.Unknown);
                status.Text = "Performance check: " + (warnings > 0 ? warnings + (warnings == 1 ? " thing" : " things") + " to look at"
                    : unknown > 0 ? "finished, but not everything could be checked" : "all looks good");
            });
        }

        string PerformanceText()
        {
            return string.Join(Environment.NewLine + Environment.NewLine, performance.Select(r => r.Title + ": " + r.Head + Environment.NewLine + r.Text));
        }

        void ShowCards(StackPanel stack, IEnumerable<Control> cards)
        {
            foreach (Control old in Inside(stack)) tips.SetToolTip(old, null);
            stack.Show(cards);
            ThemeControls(stack);
        }

        // ---- Storage

        class ScanRun { public string Drive; public volatile bool Cancel; public int Percent; public bool Stale; }

        ScanRun scan;                   // the scan in progress, if any
        readonly Dictionary<string, DriveFigures> scanned = new Dictionary<string, DriveFigures>();     // kept until the app closes

        static bool ScanReal(DriveFigures drive, List<string> added, string fiveM, Action<int> progress, Func<bool> cancelled)
        {
            var drives = StorageScan.Drives().Select(d => d.Name).ToList();
            var detected = StorageScan.GameFolders(drives);
            if (fiveM != null) detected.Add(fiveM);      // chosen in Settings, so it counts as a game
            return StorageScan.Scan(drive, drive.Name, detected.Concat(added), StorageScan.AppFolders(drives), StorageScan.Skipped(drive.Name), StorageScan.List, progress, cancelled, StorageScan.Libraries(detected, added), StorageScan.DocumentFolders());
        }

        // The drives with their space as it is now, and the sections from this session's scans.
        List<DriveFigures> ShownDrives() { LoadSaved(); return driveSource().Select(Latest).ToList(); }

        // ---- The saved scan

        string SavedFile { get { return Path.Combine(kit.DataDir, "storage-scan.json"); } }

        // Brings back the last scan, once. It is shown as old until the drive is scanned again.
        void LoadSaved()
        {
            if (savedLoaded) return;
            savedLoaded = true;
            foreach (DriveFigures drive in SavedScans.Load(SavedFile))
                if (!scanned.ContainsKey(drive.Name)) scanned[drive.Name] = drive;
        }

        void SaveScans()
        {
            try { SavedScans.Save(SavedFile, scanned.Values); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidOperationException) { }
        }

        void ClearSavedScan()
        {
            bool had = scanned.Count > 0 || File.Exists(SavedFile);
            ForgetStorage();
            status.Text = had ? "Saved scan cleared." : "There is no saved scan.";
        }

        DriveFigures Latest(DriveFigures now)
        {
            DriveFigures kept;
            if (!scanned.TryGetValue(now.Name, out kept)) return now;
            if (kept.Total != now.Total) { scanned.Remove(now.Name); return now; }      // a different drive has taken the letter
            kept.Free = now.Free;
            return kept;
        }

        // Updates the space figures in place, for when you come back from deleting something.
        void RefreshSpace()
        {
            var now = ShownDrives();
            var cards = storeStack.Controls.OfType<DriveCard>().ToList();
            // A drive that has appeared, gone or been swapped needs new cards.
            if (now.Count != cards.Count || now.Where((d, i) => d.Name != cards[i].Figures.Name || d.Total != cards[i].Figures.Total).Any()) { ShowDrives(); return; }
            for (int i = 0; i < now.Count; i++) cards[i].Figures.Free = now[i].Free;
            UpdateDriveCards();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (storeArea == null || currentPage != "My PC" || pcView != PcView.Storage) return;
            try { RefreshSpace(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        void ShowDrives()
        {
            var cards = new List<Control>();
            var drives = ShownDrives();
            foreach (DriveFigures drive in drives)
            {
                var card = new DriveCard(drive);
                card.Pressed += () => { try { ScanPressed(card.Figures.Name); } catch (Exception e) { ShowError(e); } };
                card.Listed += kind => { try { OpenLargest(card.Figures.Name, kind); } catch (Exception e) { ShowError(e); } };
                Hint(card.GamesButton, "Lists the largest games on this drive.");
                Hint(card.AppsButton, "Lists the largest apps on this drive.");
                cards.Add(card);
            }
            if (cards.Count == 0) cards.Add(new CheckCard(new CheckResult(CheckLevel.Unknown, "Drives", "Couldn't check", "No fixed drives were reported.")));
            foreach (string folder in settings.GameFolders)
            {
                string added = folder;
                var card = new CheckCard(new CheckResult(CheckLevel.None, "Added game folder", added,
                    drives.Any(d => StorageScan.IsOn(added, d.Name)) ? "Counted as games when its drive is scanned." : "Not on a scanned drive, so it isn't counted.")) { OneLineHead = true };
                tips.SetToolTip(card, Shorten.Lines(added));
                // Done afterwards, because removing it also removes this button.
                card.AddButton("Remove", () => BeginInvoke((Action)(() => RemoveGameFolder(added))), ShowError);
                cards.Add(card);
            }
            ShowCards(storeStack, cards);
            UpdateDriveCards();
        }

        void UpdateDriveCards()
        {
            foreach (DriveCard card in storeStack.Controls.OfType<DriveCard>())
            {
                bool mine = scan != null && scan.Drive == card.Figures.Name;
                card.SetState(mine, mine ? scan.Percent : 0, mine && scan.Cancel, scan == null || mine);
            }
            storeArea.Fit();
            storeStack.PerformLayout();
        }

        // The button on a drive starts a scan, or cancels the one running on that drive.
        void ScanPressed(string name)
        {
            if (scan != null)
            {
                if (scan.Drive == name) { CancelScan(); UpdateDriveCards(); }
                return;
            }
            DriveFigures drive = driveSource().FirstOrDefault(d => d.Name == name);
            if (drive == null) { ShowDrives(); return; }
            var run = new ScanRun { Drive = name };
            var added = settings.GameFolders.ToList();
            string fiveM = settings.FiveMFolder;
            scan = run;
            UpdateDriveCards();
            if (!busy) status.Text = "Scanning " + name.TrimEnd('\\') + "...";
            // Runs alongside everything else, so the rest of the app can still be used.
            var thread = new Thread(() =>
            {
                bool finished = false;
                string problem = null;
                try { finished = scanDrive(drive, added, fiveM, percent => Later(() => { run.Percent = percent; if (scan == run) UpdateDriveCards(); }), () => run.Cancel); }
                catch (Exception e) { problem = e.Message; }
                Later(() => ScanEnded(run, drive, finished, problem));
            });
            thread.IsBackground = true;
            thread.Priority = ThreadPriority.BelowNormal;
            thread.Start();
        }

        void ScanEnded(ScanRun run, DriveFigures drive, bool finished, string problem)
        {
            if (scan != run) return;
            scan = null;
            if (finished && !run.Cancel)
            {
                drive.ScannedUsed = drive.Used;
                drive.ScannedOn = DateTime.UtcNow;
                drive.Outdated = run.Stale;
                scanned[drive.Name] = drive;
                SaveScans();
            }
            string name = drive.Name.TrimEnd('\\');
            string message = problem != null ? "Storage scan of " + name + " failed: " + problem
                : "Storage scan of " + name + (finished && !run.Cancel ? " finished." : " cancelled.");
            if (problem != null) { try { kit.Log(message); } catch (IOException) { } }
            Say(message);
            if (!busy) status.Text = message;
            try { ShowDrives(); }
            catch (Exception e) { ShowError(e); }
        }

        // Marks scans that no longer match the folders counted as games.
        void StorageOutdated(params string[] folders)
        {
            var changed = folders.Where(f => f != null).ToList();
            bool any = false;
            foreach (DriveFigures drive in scanned.Values)
                if (changed.Any(f => StorageScan.IsOn(f, drive.Name))) { drive.Outdated = true; any = true; }
            if (any) SaveScans();
            if (scan != null && changed.Any(f => StorageScan.IsOn(f, scan.Drive))) scan.Stale = true;
        }

        // ---- The largest games and apps

        void OpenLargest(string drive, StoreKind kind)
        {
            largestDrive = drive;
            ListLargest(drive, kind);
        }

        void ListLargest(string drive, StoreKind kind)
        {
            largestKind = kind;
            largestArea.Offset = 0;
            ShowLargest();
            if (pcView == PcView.Largest && !busy) status.Text = "Showing the largest " + DriveCard.Label(kind).ToLowerInvariant() + " on " + drive.TrimEnd('\\');
        }

        // Falls back to the drives if there is no longer a scan to list.
        void ShowLargest()
        {
            DriveFigures drive = ShownDrives().FirstOrDefault(d => d.Name == largestDrive && d.Bytes != null);
            if (drive == null) { ShowPc(PcView.Storage); ShowDrives(); return; }
            ShowPc(PcView.Largest);
            var tabs = largestTabs.Controls.Cast<RoundButton>().ToArray();
            var kinds = new[] { StoreKind.Games, StoreKind.Apps };
            for (int i = 0; i < tabs.Length; i++)
            {
                tabs[i].Text = DriveCard.Label(kinds[i]) + ": " + DriveCard.Amount(drive.Bytes[(int)kinds[i]]);
                tabs[i].Tag = kinds[i] == largestKind ? "main" : "secondary";
            }
            ThemeControls(largestTabs);
            largestWarning.Text = largestKind == StoreKind.Games
                ? "Delete at your own risk. It's safer to uninstall a game through its launcher or Windows."
                : "Delete at your own risk. It's safer to uninstall an app through Windows Settings.";
            var list = new ItemList(Items(drive), largestKind, drive.Changed ? drive.ListNote : null,
                item => OpenItem(item.Folder), ShowError);
            ShowCards(largestStack, new Control[] { list });
            for (int i = 0; i < list.Buttons.Count; i++) tips.SetToolTip(list.Buttons[i], Shorten.Lines(list.Shown[i].Folder));
        }

        List<StoreItem> Items(DriveFigures drive) { return (largestKind == StoreKind.Games ? drive.Games : drive.Apps) ?? new List<StoreItem>(); }

        void OpenItem(string folder)
        {
            if (Directory.Exists(folder)) openFolder(folder);
            else Tell("That folder no longer exists. Scan the drive again.");
        }

        // Names and sizes only: folder paths can include your Windows user name.
        string LargestText()
        {
            DriveFigures drive = ShownDrives().FirstOrDefault(d => d.Name == largestDrive);
            if (drive == null) return "";
            var items = Items(drive);
            var lines = new List<string> { DriveCard.Label(largestKind) + " on " + drive.Name.TrimEnd('\\') + ", largest first" };
            if (drive.Changed) lines.Add(drive.Brief);
            lines.AddRange(items.Take(ItemList.Most).Select(i => i.Name + ": " + DriveCard.Amount(i.Size)));
            if (items.Count > ItemList.Most) lines.Add((items.Count - ItemList.Most) + " more, " + DriveCard.Amount(items.Skip(ItemList.Most).Sum(i => i.Size)));
            if (items.Count == 0) lines.Add("None found.");
            return string.Join(Environment.NewLine, lines);
        }

        // Runs something on the window's thread, unless the window has gone.
        void Later(Action action)
        {
            try { BeginInvoke(action); }
            catch (InvalidOperationException) { }
        }

        void CancelScan() { if (scan != null) scan.Cancel = true; }

        string StorageText()
        {
            var lines = new List<string>();
            foreach (DriveFigures d in ShownDrives())
            {
                lines.Add(d.Name.TrimEnd('\\') + "  " + DriveCard.Amount(d.Used) + " used of " + DriveCard.Amount(d.Total));
                if (d.Bytes == null) continue;
                foreach (StoreKind kind in DriveCard.Order) lines.Add("  " + DriveCard.Label(kind) + ": " + DriveCard.Amount(d.Bytes[(int)kind]));
                lines.Add("  Free space: " + DriveCard.Amount(d.Free));
                if (d.Changed) lines.Add("  " + d.Brief);
            }
            return string.Join(Environment.NewLine, lines);
        }

        // Returns null on success, otherwise why the folder was not added.
        string AddGameFolder(string folder)
        {
            folder = StorageScan.Clean(folder);
            string tidy = StorageScan.Tidy(folder), windows = StorageScan.Tidy(WindowsFolder);
            if (string.IsNullOrEmpty(folder) || !Path.IsPathRooted(folder)) return "That folder cannot be used.";
            if (windows.Length > 0 && (tidy == windows || tidy.StartsWith(windows + Path.DirectorySeparatorChar))) return "The Windows folder cannot be added.";
            if (settings.GameFolders.Any(f => StorageScan.Tidy(f) == tidy)) return "That folder has already been added.";
            if (!driveSource().Any(d => StorageScan.IsOn(folder, d.Name)))
                return "Only folders on this PC's fixed drives can be added. Network drives and removable drives, such as USB sticks, are not scanned.";
            settings.GameFolders.Add(folder);
            SaveSettings();
            StorageOutdated(folder);
            ShowDrives();
            status.Text = "Game folder added. Scan its drive to include it.";
            return null;
        }

        void RemoveGameFolder(string folder)
        {
            settings.GameFolders.Remove(folder);
            SaveSettings();
            StorageOutdated(folder);
            ShowDrives();
            status.Text = "Game folder removed. Scan its drive again to update the figures.";
        }

        void BrowseGameFolder()
        {
            using (var dialog = new FolderBrowserDialog { Description = "Choose a folder that contains games", ShowNewFolderButton = false })
            {
                if (WhileAsking(() => dialog.ShowDialog(this)) != DialogResult.OK) return;
                string problem = AddGameFolder(dialog.SelectedPath);
                if (problem != null) Tell(problem);
            }
        }

        void ForgetStorage()
        {
            CancelScan();
            scanned.Clear();
            try { File.Delete(SavedFile); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (pcView == PcView.Largest) ShowPc(PcView.Storage);
            if (pcView == PcView.Storage) ShowDrives();
        }
    }
}
