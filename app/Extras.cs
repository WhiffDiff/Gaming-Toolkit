// Game ready page, added apps, and the light and dark colours.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GamingToolkit
{
    public partial class MainForm
    {
        Settings settings;
        string settingsFile;
        bool loading;                       // true while the app itself is setting ticks
        Func<List<ProcInfo>> processSource = Snapshot;
        CheckBox highPerfBox, gameModeBox;
        ChipCard appCard, serviceCard;
        // Left out of "Get ready to game" until the toolkit is closed. Never saved.
        readonly HashSet<string> skippedApps = new HashSet<string>(), skippedServices = new HashSet<string>();
        Func<bool> windowsIsDark = WindowsSystem.AppsUseDarkTheme;

        void SaveSettings()
        {
            try { settings.Save(settingsFile); }
            catch (Exception e) { Say("Could not save your choices: " + e.Message); }
        }

        void Remember(TickList list, List<string> saved, Func<Row, string> key)
        {
            list.RowChecked += row =>
            {
                if (loading) return;
                Settings.Tick(saved, key(row), row.Checked);
                if (!row.Checked) skippedServices.Remove(key(row));
                SaveSettings();
            };
        }

        // ---- Game ready

        void BuildGamePage()
        {
            highPerfBox = new CardSwitch { Text = "High performance power plan", Dock = DockStyle.Fill, Height = 52, Checked = settings.HighPerf, Margin = new Padding(3, 0, 5, 6) };
            gameModeBox = new CardSwitch { Text = "Game Mode", Dock = DockStyle.Fill, Height = 52, Checked = settings.GameMode, Margin = new Padding(5, 0, 3, 6) };
            highPerfBox.CheckedChanged += (s, e) => { settings.HighPerf = highPerfBox.Checked; SaveSettings(); RefreshReady(); };
            gameModeBox.CheckedChanged += (s, e) => { settings.GameMode = gameModeBox.Checked; SaveSettings(); RefreshReady(); };
            appCard = new ChipCard("Apps to close") { Dock = DockStyle.Fill, Margin = new Padding(3, 3, 5, 3) };
            serviceCard = new ChipCard("Services to stop") { Dock = DockStyle.Fill, Margin = new Padding(5, 3, 3, 3) };
            appCard.Toggled += name => ToggleSkip(skippedApps, name);
            serviceCard.Toggled += name => ToggleSkip(skippedServices, name);
            var note = new Label { Text = "\u00d7 skips an item until you close the toolkit. + adds it back.\nUndo changes restores services, power plan and Game Mode. It does not reopen closed apps.", AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Tag = "muted", Margin = new Padding(3, 6, 3, 6) };
            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Margin = Padding.Empty };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            body.Controls.Add(highPerfBox, 0, 0);
            body.Controls.Add(gameModeBox, 1, 0);
            body.Controls.Add(appCard, 0, 1);
            body.Controls.Add(serviceCard, 1, 1);
            body.Controls.Add(note, 0, 2);
            body.SetColumnSpan(note, 2);
            var buttons = AddPage("Game ready", "Tick apps on Close apps and services on Services once. Your ticks are remembered.", body);
            AddButton(buttons, "Get ready to game", GetReady);
            AddButton(buttons, "Undo changes", () => Start("Restoring", RestoreAll));
        }

        List<AppEntry> ChosenApps() { return AllApps().Where(a => settings.Apps.Contains(a.Name)).ToList(); }
        List<ServiceEntry> ChosenServices() { return Services.Where(x => settings.Services.Contains(x.Name)).ToList(); }

        // Ticked and not skipped: what "Get ready to game" will act on.
        List<AppEntry> ActiveApps() { return ChosenApps().Where(a => !skippedApps.Contains(a.Name)).ToList(); }
        List<ServiceEntry> ActiveServices() { return ChosenServices().Where(x => !skippedServices.Contains(x.Name)).ToList(); }

        void ToggleSkip(HashSet<string> skipped, string key)
        {
            if (!skipped.Remove(key)) skipped.Add(key);
            RefreshReady();
        }

        string Plan()
        {
            var apps = ActiveApps(); var services = ActiveServices();
            var lines = new List<string> { "Apps to close (if running):" };
            lines.AddRange(apps.Count == 0 ? new[] { "  none" } : apps.Select(a => "  " + a.Name));
            lines.Add(""); lines.Add("Services to stop:");
            lines.AddRange(services.Count == 0 ? new[] { "  none" } : services.Select(x => "  " + x.Label));
            lines.Add(""); lines.Add("High performance: " + (settings.HighPerf ? "yes" : "no"));
            lines.Add("Game Mode: " + (settings.GameMode ? "turn on" : "leave as it is"));
            return string.Join(Environment.NewLine, lines);
        }

        void RefreshReady()
        {
            appCard.SetItems(ChosenApps().Select(a => new Chip { Key = a.Name, Label = a.Name, Skipped = skippedApps.Contains(a.Name) }));
            serviceCard.SetItems(ChosenServices().Select(x => new Chip { Key = x.Name, Label = x.Label, Skipped = skippedServices.Contains(x.Name) }));
        }

        void GetReady()
        {
            var apps = ActiveApps(); var services = ActiveServices();
            bool power = settings.HighPerf, mode = settings.GameMode;
            if (apps.Count == 0 && services.Count == 0 && !power && !mode) { status.Text = "Nothing is selected yet."; return; }
            if (!Confirm("Get ready to game?\n\n" + Plan().Replace("\r", ""))) return;
            Start("Getting ready", () => RunReady(apps, services, power, mode));
        }

        // One failed step is reported and does not stop the others.
        void RunReady(List<AppEntry> apps, List<ServiceEntry> services, bool power, bool mode)
        {
            var steps = new List<Action>();
            foreach (AppEntry app in apps) { AppEntry a = app; steps.Add(() => { if (Named(a).Count > 0) CloseOne(a); }); }
            foreach (ServiceEntry service in services) { string n = service.Name; steps.Add(() => kit.StopService(n)); }
            if (power) steps.Add(() => kit.SetHighPerformance());
            if (mode) steps.Add(() => kit.EnableGameMode());
            for (int i = 0; i < steps.Count; i++)
            {
                Progress(i, steps.Count);
                try { steps[i](); }
                catch (Exception e) { Failed(); kit.Log("Error: " + e.Message); Say("Step failed: " + e.Message); }
            }
            Say(failures == 0 ? "Finished. Check the messages above, then enjoy your game." : "Finished, but " + failures + " thing(s) did not work. See the messages above.");
        }

        // ---- Added apps

        List<AppEntry> AllApps()
        {
            return Apps.Concat(settings.Custom.Select(c => new AppEntry(c.Name, c.Auto ? "" : "Added by you", c.Process) { Custom = !c.Auto, Detected = c.Auto })).ToList();
        }

        // Returns null on success, otherwise the reason it was refused.
        string AddCustom(string process)
        {
            process = (process ?? "").Trim();
            if (ProcessRules.IsProtected(process)) return "That is a Windows, security or graphics process, so it cannot be added.";
            AppEntry existing = AllApps().FirstOrDefault(a => a.Processes.Contains(process, StringComparer.OrdinalIgnoreCase) || string.Equals(a.Name, process, StringComparison.OrdinalIgnoreCase));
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
            settings.Custom.Add(new CustomApp { Name = process, Process = process });
            Settings.Tick(settings.Apps, process, true);
            SaveSettings();
            return null;
        }

        static string[] RunningNames()
        {
            int session = Process.GetCurrentProcess().SessionId;
            return Process.GetProcesses()
                .Where(p => { try { return p.SessionId == session; } catch { return false; } })
                .Select(p => { try { return p.ProcessName; } catch { return null; } })
                .Where(n => !ProcessRules.IsProtected(n)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToArray();
        }

        void AddApp()
        {
            string chosen = null;
            using (var dialog = new Form { Text = "Add an app", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Font = Font, AutoScaleMode = AutoScaleMode.Dpi })
            {
                var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(12) };
                var list = new ListBox { Width = 320, Height = 240, BorderStyle = BorderStyle.FixedSingle };
                list.Items.AddRange(RunningNames());
                var row = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
                AddButton(row, "Add selected", () => { if (list.SelectedItem != null) { chosen = (string)list.SelectedItem; dialog.DialogResult = DialogResult.OK; } });
                AddButton(row, "Browse...", () =>
                {
                    using (var open = new OpenFileDialog { Filter = "Programs (*.exe)|*.exe", Title = "Choose a program" })
                    {
                        if (open.ShowDialog(dialog) != DialogResult.OK) return;
                        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + Path.DirectorySeparatorChar;
                        if (open.FileName.StartsWith(windows, StringComparison.OrdinalIgnoreCase)) { MessageBox.Show(dialog, "Programs in the Windows folder cannot be added."); return; }
                        chosen = Path.GetFileNameWithoutExtension(open.FileName); dialog.DialogResult = DialogResult.OK;
                    }
                });
                var cancel = new RoundButton { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(90, 36), Tag = "secondary" };
                row.Controls.Add(cancel); dialog.CancelButton = cancel;
                panel.Controls.Add(new Label { AutoSize = true, Text = "Pick a running program, or browse for its .exe file.\nOnly add programs you know are safe to close." });
                panel.Controls.Add(list); panel.Controls.Add(row);
                dialog.Controls.Add(panel);
                ThemeDialog(dialog);
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
            }
            string problem = AddCustom(chosen);
            if (problem != null) MessageBox.Show(this, problem, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshTab();
        }

        void RemoveApp()
        {
            AppEntry app = appList.Selected == null ? null : (AppEntry)appList.Selected.Tag;
            if (app == null || !settings.Custom.Any(c => c.Name == app.Name)) { status.Text = "Click the name of an app you added or ticked yourself, then Remove added app. Built-in apps can just be unticked."; return; }
            if (!Confirm("Remove " + app.Name + " from the list? The program itself is not affected.")) return;
            settings.Custom.RemoveAll(c => c.Name == app.Name);
            Settings.Tick(settings.Apps, app.Name, false);
            skippedApps.Remove(app.Name);
            SaveSettings();
            RefreshTab();
        }

        // ---- Light and dark mode

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        static bool OnWindows { get { return Environment.OSVersion.Platform == PlatformID.Win32NT; } }

        // Darkens Windows' own scrollbars and title bar where the version of Windows supports it.
        void NativeTheme(Control c)
        {
            if (!OnWindows || !c.IsHandleCreated) return;
            try
            {
                if (c is Form) { int on = Palette.Dark ? 1 : 0; DwmSetWindowAttribute(c.Handle, 20, ref on, 4); }
                else SetWindowTheme(c.Handle, Palette.Dark ? "DarkMode_Explorer" : "Explorer", null);
            }
            catch { }
        }

        void ThemeControls(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                string role = c.Tag as string;
                if (role == "header") continue;                 // the purple header looks the same in both modes
                if (role == "soft" || role == "card") c.BackColor = Palette.Soft;
                if (role == "page") c.BackColor = Palette.Page;
                if (role == "heading") c.ForeColor = Palette.Heading;
                if (role == "muted") c.ForeColor = Palette.Muted;
                var button = c as Button;
                if (button != null && (role == "main" || role == "secondary"))
                {
                    button.BackColor = role == "main" ? Palette.Accent : Palette.Page;
                    button.ForeColor = role == "main" ? Color.White : Palette.Heading;
                    button.FlatAppearance.BorderColor = Palette.Accent;
                }
                if (c is ListBox) { c.BackColor = Palette.Field; c.ForeColor = Palette.Text; NativeTheme(c); }
                var scroller = c as ScrollableControl;
                if (role == "scroll" && scroller != null) NativeTheme(scroller);
                var log = c as LogView;
                if (log != null) log.ApplyColors();
                else ThemeControls(c);
                c.Invalidate();
            }
        }

        void ThemeDialog(Form dialog)
        {
            dialog.BackColor = Palette.Page; dialog.ForeColor = Palette.Text;
            ThemeControls(dialog);
            dialog.HandleCreated += (s, e) => NativeTheme(dialog);
        }

        bool WantsDark() { return settings.Theme == "Dark" || (settings.Theme == "Windows" && windowsIsDark()); }

        void ApplyTheme()
        {
            settings.Dark = Palette.Dark = WantsDark();
            BackColor = Palette.Page; ForeColor = Palette.Text;
            ThemeControls(this);
            PaintMenu();
            NativeTheme(this);
        }

        // Follows Windows when its light or dark setting is changed while the app is open.
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            const int SettingChanged = 0x1A;
            if (m.Msg == SettingChanged && settings != null && settings.Theme == "Windows" && menuButtons.Count > 0 && WantsDark() != Palette.Dark) ApplyTheme();
        }
    }
}
