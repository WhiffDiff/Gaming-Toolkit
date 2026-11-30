// The My PC page: PC details, the performance check and the storage view.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace GamingToolkit
{
    public partial class MainForm
    {
        enum PcView { Storage, Performance, Details }

        PcView pcView = PcView.Details;
        Label pcIntro;
        RoundButton[] pcTabs;           // in the same order as PcView
        RoundButton addFolderButton;
        FlowLayoutPanel pcButtons;
        ScrollArea perfArea, storeArea;
        readonly StackPanel perfStack = new StackPanel(), storeStack = new StackPanel();
        List<CheckResult> performance = new List<CheckResult>();

        // Replaced during testing.
        Func<IList<ScreenInfo>> screenSource = () => Hardware.Screens();
        Func<IList<MemoryStick>> memorySource = () => Hardware.Memory();
        Func<List<DriveFigures>> driveSource = StorageScan.Drives;
        Func<DriveFigures, List<string>, Action<int>, Func<bool>, bool> scanDrive = ScanReal;

        void BuildMyPcPage()
        {
            diagText = new LogView();
            perfArea = new ScrollArea(perfStack) { Tag = "page", Visible = false };
            storeArea = new ScrollArea(storeStack) { Tag = "page", Visible = false };
            var body = new Panel { Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 3) };
            diagText.Margin = Padding.Empty;
            body.Controls.Add(diagText); body.Controls.Add(perfArea); body.Controls.Add(storeArea);

            pcButtons = AddPage("My PC", "", body);
            pcIntro = (Label)((TableLayoutPanel)pcButtons.Parent).GetControlFromPosition(0, 1);
            AddButton(pcButtons, "Storage", () => { ShowPc(PcView.Storage); ShowDrives(); });
            AddButton(pcButtons, "Performance check", CheckPerformance);
            AddButton(pcButtons, "Check my PC", () => { ShowPc(PcView.Details); diagText.Clear(); Start("Reading PC details", () => WindowsSystem.Diagnostics(sys, t => Append(diagText, t), Progress)); });
            AddButton(pcButtons, "Copy", CopyShown);
            AddButton(pcButtons, "Add game folder...", BrowseGameFolder);
            var buttons = pcButtons.Controls.Cast<RoundButton>().ToArray();
            pcTabs = buttons.Take(3).ToArray();
            addFolderButton = buttons[4];
            buttons[3].Tag = "secondary";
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
            pcIntro.Text = view == PcView.Details ? "Information about your PC. Nothing is changed."
                : view == PcView.Performance ? "Looks for common settings that hold back performance. It only reports and changes nothing."
                : "Shows what is using space on each drive. Nothing is changed or deleted.";
            addFolderButton.Visible = view == PcView.Storage;
            for (int i = 0; i < pcTabs.Length; i++) pcTabs[i].Tag = i == (int)view ? "main" : "secondary";
            ThemeControls(pcButtons);
        }

        void CopyShown()
        {
            string text = pcView == PcView.Details ? diagText.Box.Text : pcView == PcView.Performance ? PerformanceText() : StorageText();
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
            stack.Show(cards);
            ThemeControls(stack);
        }

        // ---- Storage

        class ScanRun { public string Drive; public volatile bool Cancel; public int Percent; }

        ScanRun scan;                   // the scan in progress, if any
        readonly Dictionary<string, DriveFigures> scanned = new Dictionary<string, DriveFigures>();     // kept until the app closes

        static bool ScanReal(DriveFigures drive, List<string> added, Action<int> progress, Func<bool> cancelled)
        {
            var drives = StorageScan.Drives().Select(d => d.Name).ToList();
            return StorageScan.Scan(drive, drive.Name, StorageScan.GameFolders(drives).Concat(added), StorageScan.AppFolders(drives), StorageScan.Skipped(drive.Name), StorageScan.List, progress, cancelled);
        }

        List<DriveFigures> ShownDrives()
        {
            DriveFigures kept;
            return driveSource().Select(d => scanned.TryGetValue(d.Name, out kept) ? kept : d).ToList();
        }

        void ShowDrives()
        {
            var cards = new List<Control>();
            foreach (DriveFigures drive in ShownDrives())
            {
                var card = new DriveCard(drive);
                card.Pressed += () => { try { ScanPressed(card.Figures.Name); } catch (Exception e) { ShowError(e); } };
                cards.Add(card);
            }
            if (cards.Count == 0) cards.Add(new CheckCard(new CheckResult(CheckLevel.Unknown, "Drives", "Couldn't check", "No fixed drives were reported.")));
            foreach (string folder in settings.GameFolders)
            {
                string added = folder;
                var card = new CheckCard(new CheckResult(CheckLevel.None, "Added game folder", added, "Counted as games when its drive is scanned."));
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
            scan = run;
            UpdateDriveCards();
            if (!busy) status.Text = "Scanning " + name.TrimEnd('\\') + "...";
            // Runs alongside everything else, so the rest of the app can still be used.
            var thread = new Thread(() =>
            {
                bool finished = false;
                string problem = null;
                try { finished = scanDrive(drive, added, percent => Later(() => { run.Percent = percent; if (scan == run) UpdateDriveCards(); }), () => run.Cancel); }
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
            if (finished && !run.Cancel) scanned[drive.Name] = drive;
            string name = drive.Name.TrimEnd('\\');
            string message = problem != null ? "Storage scan of " + name + " failed: " + problem
                : "Storage scan of " + name + (finished && !run.Cancel ? " finished." : " cancelled.");
            if (problem != null) { try { kit.Log(message); } catch (IOException) { } }
            Say(message);
            if (!busy) status.Text = message;
            try { ShowDrives(); }
            catch (Exception e) { ShowError(e); }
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
            }
            return string.Join(Environment.NewLine, lines);
        }

        // Returns null on success, otherwise why the folder was not added.
        string AddGameFolder(string folder)
        {
            string tidy = StorageScan.Tidy(folder), windows = StorageScan.Tidy(WindowsFolder);
            if (string.IsNullOrEmpty(folder) || !Path.IsPathRooted(folder)) return "That folder cannot be used.";
            if (windows.Length > 0 && (tidy == windows || tidy.StartsWith(windows + Path.DirectorySeparatorChar))) return "The Windows folder cannot be added.";
            if (settings.GameFolders.Any(f => StorageScan.Tidy(f) == tidy)) return "That folder has already been added.";
            settings.GameFolders.Add(folder);
            SaveSettings();
            ShowDrives();
            status.Text = "Game folder added. Scan its drive to include it.";
            return null;
        }

        void RemoveGameFolder(string folder)
        {
            settings.GameFolders.Remove(folder);
            SaveSettings();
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
            if (pcView == PcView.Storage) ShowDrives();
        }
    }
}
