// The Settings page (with the About section), and remembering where the window was.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace GamingToolkit
{
    public partial class MainForm
    {
        const string DefaultFiveM = @"%LOCALAPPDATA%\FiveM\FiveM.app";
        static readonly string[] Themes = { "Windows", "Light", "Dark" };
        static readonly string[] CloseActions = { "Ask", "Restore", "Leave" };
        static readonly int[] Ages = { 24, 72, 168 };

        Segmented themeChoice, closeChoice, ageChoice;
        CardSwitch updateSwitch;
        PathBox fiveMBox;

        void BuildSettingsPage()
        {
            themeChoice = new Segmented("Match Windows", "Light", "Dark") { AccessibleName = "Theme" };
            themeChoice.Picked += i => { settings.Theme = Themes[i]; ApplyTheme(); SaveSettings(); };

            updateSwitch = new CardSwitch { Text = "Check for updates on startup", Note = "Tells you when there's a new version", Height = 52, Dock = DockStyle.Fill, Margin = new Padding(3, 0, 5, 6) };
            updateSwitch.CheckedChanged += (s, e) => { if (loading) return; settings.CheckUpdates = updateSwitch.Checked; SaveSettings(); };

            closeChoice = new Segmented("Ask", "Restore", "Leave them") { AccessibleName = "When closing with changes active" };
            closeChoice.Picked += i => { settings.CloseAction = CloseActions[i]; restoreFailed = false; SaveSettings(); };

            ageChoice = new Segmented("24 hours", "3 days", "7 days") { AccessibleName = "Delete temp files older than" };
            ageChoice.Picked += i => { settings.TempHours = Ages[i]; SaveSettings(); };

            fiveMBox = new PathBox { Dock = DockStyle.Fill, Margin = new Padding(3, 0, 3, 3) };
            var fiveMButtons = ButtonRow();
            AddSmallButton(fiveMButtons, "Browse...", BrowseFiveM);
            AddSmallButton(fiveMButtons, "Reset to default", () => { settings.FiveMFolder = null; SaveSettings(); RefreshSettings(); });

            var dataButtons = ButtonRow();
            AddSmallButton(dataButtons, "Open log folder", OpenLogFolder);
            AddSmallButton(dataButtons, "Clear log", ClearLog);
            AddSmallButton(dataButtons, "Reset settings", ResetSettings);

            var left = Column(Card("Theme", themeChoice), updateSwitch, Card("When closing with changes active", closeChoice));
            var right = Column(Card("Delete temp files older than", ageChoice), Card("FiveM folder", fiveMBox, fiveMButtons), Card("Data", dataButtons));

            var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(left, 0, 0);
            table.Controls.Add(right, 1, 0);
            var about = AboutCard();
            table.Controls.Add(about, 0, 1);
            table.SetColumnSpan(about, 2);

            // Scrolls if the window is too short to show everything.
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty, Tag = "scroll" };
            scroll.Controls.Add(table);
            AddPage("Settings", null, scroll);
        }

        static TableLayoutPanel Column(params Control[] items)
        {
            var column = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, RowCount = items.Length, Margin = Padding.Empty };
            column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < items.Length; i++)
            {
                column.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                column.Controls.Add(items[i], 0, i);
            }
            return column;
        }

        static Label CardTitle(string text) { return new Label { Text = text, AutoSize = true, Tag = "heading", Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 3) }; }

        static CardPanel Card(string title, params Control[] content)
        {
            var card = new CardPanel();
            card.Controls.Add(CardTitle(title));
            foreach (Control c in content) { c.Dock = DockStyle.Fill; card.Controls.Add(c); }
            return card;
        }

        static FlowLayoutPanel ButtonRow() { return new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(3, 0, 0, 0), Font = new Font("Segoe UI", 9.5f) }; }

        static void AddSmallButton(FlowLayoutPanel panel, string text, Action click)
        {
            AddButton(panel, text, click);
            var button = (Button)panel.Controls[panel.Controls.Count - 1];
            button.Tag = "secondary";
            int words = (int)Math.Ceiling(TextRenderer.MeasureText(text, panel.Font).Width * 96.0 / Draw.Px(96));     // at normal scaling
            button.AutoSize = false;
            button.MinimumSize = Size.Empty;
            button.Padding = Padding.Empty;
            button.Size = new Size(words + 14, 29);
            button.Margin = new Padding(0, 1, 4, 1);
        }

        Control AboutCard()
        {
            var card = new CardPanel { ColumnCount = 3, Margin = new Padding(3, 0, 3, 3) };
            card.ColumnStyles.Clear();
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 66));
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            card.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var picture = new PictureBox { Size = new Size(52, 52), SizeMode = PictureBoxSizeMode.Zoom, Image = LoadPicture(), Anchor = AnchorStyles.Left, Margin = new Padding(0) };
            var words = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Anchor = AnchorStyles.Left, Margin = Padding.Empty };
            words.Controls.Add(CardTitle("About"));
            words.Controls.Add(new Label { Text = "Gaming Optimisation Toolkit  ·  v" + Updates.Current, AutoSize = true, Font = new Font("Segoe UI", 10f, FontStyle.Bold), Margin = Padding.Empty });
            words.Controls.Add(new Label { Text = Credit, AutoSize = true, Margin = new Padding(0, 1, 0, 0) });
            var buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, Margin = Padding.Empty, Font = new Font("Segoe UI", 10f) };
            AddSmallButton(buttons, "View on GitHub", () => OpenPage(Updates.ProjectPage));
            card.Controls.Add(picture, 0, 0);
            card.Controls.Add(words, 1, 0);
            card.Controls.Add(buttons, 2, 0);
            return card;
        }

        void RefreshSettings()
        {
            bool before = loading;
            loading = true;
            themeChoice.Index = Array.IndexOf(Themes, settings.Theme);
            updateSwitch.Checked = settings.CheckUpdates;
            closeChoice.Index = Array.IndexOf(CloseActions, settings.CloseAction);
            ageChoice.Index = Array.IndexOf(Ages, settings.TempHours);
            fiveMBox.Text = settings.FiveMFolder ?? DefaultFiveM;
            loading = before;
        }

        // Returns null on success, otherwise why the folder was refused.
        string SetFiveMFolder(string chosen)
        {
            string folder = Cleaner.ResolveFiveM(chosen);
            if (folder == null) return "That does not look like a FiveM folder. Choose the folder called FiveM.app.";
            settings.FiveMFolder = folder;
            SaveSettings();
            RefreshSettings();
            return null;
        }

        void BrowseFiveM()
        {
            using (var dialog = new FolderBrowserDialog { Description = "Choose your FiveM.app folder", ShowNewFolderButton = false })
            {
                if (settings.FiveMFolder != null && Directory.Exists(settings.FiveMFolder)) dialog.SelectedPath = settings.FiveMFolder;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                string problem = SetFiveMFolder(dialog.SelectedPath);
                if (problem != null) MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        void ClearLog()
        {
            if (Confirm("Clear the log? The history of changes will be deleted. Your restore backups are kept.")) EraseLog();
        }

        void EraseLog()
        {
            File.WriteAllText(kit.LogFile, "");
            output.Clear();
            status.Text = "Log cleared.";
        }

        void ResetSettings()
        {
            if (Confirm("Reset all settings?\n\nYour ticks and added apps will be cleared. Restore backups are kept, so Undo changes still works.")) RestoreDefaults();
        }

        void RestoreDefaults()
        {
            settings.Reset();
            skippedApps.Clear(); skippedServices.Clear();
            restoreFailed = false;
            bool before = loading;
            loading = true;
            highPerfBox.Checked = settings.HighPerf; gameModeBox.Checked = settings.GameMode;
            foreach (Row row in serviceList.Rows.Concat(cleanList.Rows).Concat(appList.Rows)) row.Checked = false;
            loading = before;
            SaveSettings();
            ApplyTheme();
            RefreshTab();
            status.Text = "Settings reset.";
        }

        // ---- Window size and position

        bool maximised;                 // whether it was maximised before being minimised

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState != FormWindowState.Minimized) maximised = WindowState == FormWindowState.Maximized;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (settings.WindowWidth <= 0 || settings.WindowHeight <= 0) return;      // first run: centred
            var saved = new Rectangle(settings.WindowX, settings.WindowY, settings.WindowWidth, settings.WindowHeight);
            bool full = settings.Maximised;
            Bounds = WindowPlacement.Fit(saved, Screen.AllScreens.Select(s => s.WorkingArea), Screen.PrimaryScreen.WorkingArea, MinimumSize);
            if (full) WindowState = FormWindowState.Maximized;
        }

        void SaveWindow()
        {
            Rectangle place = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            if (place.Width <= 0 || place.Height <= 0) return;
            settings.WindowX = place.X; settings.WindowY = place.Y;
            settings.WindowWidth = place.Width; settings.WindowHeight = place.Height;
            settings.Maximised = maximised;
            SaveSettings();
        }
    }
}
