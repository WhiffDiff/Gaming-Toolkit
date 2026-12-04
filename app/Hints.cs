// The short descriptions shown when the pointer rests on something.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace GamingToolkit
{
    public partial class MainForm
    {
        // "Page|button or switch text"
        static readonly Dictionary<string, string> Hints = new Dictionary<string, string> {
            { "Game ready|High performance power plan", "Uses the High performance power plan while you play. Uses more power." },
            { "Game ready|Game Mode", "Turns on Windows Game Mode, which is built to help games run smoothly." },
            { "Game ready|Get ready to game", "Closes ticked apps, stops ticked services and applies your two switches. Asks first." },
            { "Game ready|Undo changes", "Puts back your power plan, services and Game Mode. Does not reopen apps." },
            { "Power|High performance", "Switches to the High performance power plan. Uses more power and may run warmer." },
            { "Power|Enable Game Mode", "Turns on Windows Game Mode, which is built to help games run smoothly." },
            { "Power|Balanced power plan", "Switches to the usual Windows plan, which saves power when your PC is idle." },
            { "Close apps|Close ticked apps", "Closes every ticked app that is running. Asks first." },
            { "Close apps|Tick suggested", "Ticks well-known apps that are usually safe to close, such as browsers and chat apps. Nothing is closed until you press Close ticked apps." },
            { "Close apps|Tick all", "Ticks every app shown in the list. Nothing is closed until you press Close ticked apps." },
            { "Close apps|Untick all", "Unticks every app shown in the list." },
            { "Close apps|Add app...", "Adds another program to this list." },
            { "Close apps|Remove added app", "Takes the selected app off the list. It does not uninstall anything." },
            { "Close apps|Refresh", "Updates the list and the memory figures." },
            { "Services|Stop ticked services", "Pauses the ticked services until you restore them or restart your PC. Asks first." },
            { "Services|Restore stopped services", "Starts the services this toolkit stopped." },
            { "Clean up|Scan sizes", "Shows how much space each item uses. Deletes nothing." },
            { "Clean up|Clean ticked", "Permanently deletes the ticked items. Asks first." },
            { "Clean up|Select all", "Ticks every item, including the Recycle Bin." },
            { "Clean up|Select none", "Removes every tick." },
            { "My PC|Check my PC", "Lists your PC's parts, free space and memory use. Changes nothing." },
            { "My PC|Copy", "Copies what is shown so you can paste it elsewhere, such as Discord." },
            { "My PC|Performance check", "Checks your screen refresh rate and memory speed. Changes nothing." },
            { "My PC|Storage", "Shows what is using space on each drive. Changes nothing." },
            { "My PC|Add game folder...", "Counts a folder as games, for any the scan misses." },
            { "My PC|Back to drives", "Returns to the storage view." },
            { "My PC|Games", "Lists the largest games on this drive." },
            { "My PC|Apps", "Lists the largest apps on this drive." },
            { "Network|Test connection", "Checks for lag or dropouts, at home or further out." },
            { "Network|Flush DNS cache", "Clears saved website addresses. Can help if a website will not load." },
            { "Network|Show configuration", "Shows your network details, such as your IP address. Changes nothing." },
            { "Network|Reset Winsock...", "Repairs Windows networking. Only for a broken connection. Needs a restart." },
            { "Undo changes|Restore everything", "Puts back your services, power plan and Game Mode." },
            { "Undo changes|Services", "Starts the services this toolkit stopped." },
            { "Undo changes|Power plan", "Goes back to the power plan you had before." },
            { "Undo changes|Game Mode", "Puts the Game Mode settings back as they were." },
            { "Undo changes|Open log folder", "Opens the folder holding the log and backups." },
            { "Settings|Check for updates on startup", "Looks on GitHub for a newer version each time the toolkit opens." },
            { "Settings|Browse...", "Choose your FiveM.app folder." },
            { "Settings|Reset to default", "Goes back to the usual FiveM folder." },
            { "Settings|Open log folder", "Opens the folder holding the log and backups." },
            { "Settings|Clear saved scan", "Deletes the saved storage scan, including the folder paths in it." },
            { "Settings|Clear log", "Deletes the history of changes. Restore backups are kept." },
            { "Settings|Reset settings", "Clears your choices, ticks and added apps. Restore backups are kept." },
            { "Settings|View on GitHub", "Opens the toolkit's web page." }
        };

        readonly ToolTip tips = new ToolTip { InitialDelay = 400, ReshowDelay = 150, AutoPopDelay = 20000, OwnerDraw = true };
        static readonly Font TipFont = new Font("Segoe UI", 9f);

        static void SetUpTips(ToolTip tip)
        {
            const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.NoPrefix;
            tip.Popup += (s, e) =>
            {
                Size text = TextRenderer.MeasureText(tip.GetToolTip(e.AssociatedControl), TipFont, Size.Empty, flags);
                e.ToolTipSize = new Size(text.Width + Draw.Px(16), text.Height + Draw.Px(12));
            };
            tip.Draw += (s, e) =>
            {
                using (var back = new SolidBrush(Palette.Soft)) e.Graphics.FillRectangle(back, e.Bounds);
                using (var line = new Pen(Palette.Accent)) e.Graphics.DrawRectangle(line, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
                TextRenderer.DrawText(e.Graphics, e.ToolTipText, TipFont, new Point(Draw.Px(8), Draw.Px(6)), Palette.Text, flags);
            };
        }

        // Breaks long descriptions over two or more lines.
        static string Wrap(string text, int width = 48)
        {
            var result = new StringBuilder();
            int length = 0;
            foreach (string word in text.Split(' '))
            {
                if (length > 0 && length + word.Length + 1 > width) { result.Append('\n'); length = 0; }
                else if (length > 0) { result.Append(' '); length++; }
                result.Append(word); length += word.Length;
            }
            return result.ToString();
        }

        void Hint(Control control, string text) { tips.SetToolTip(control, Wrap(text)); }

        static IEnumerable<Control> Inside(Control parent) { return parent.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Inside(c))); }

        void ApplyHints()
        {
            foreach (Panel page in pages)
                foreach (Control c in Inside(page).Where(c => c is ButtonBase))
                {
                    string text;
                    if (Hints.TryGetValue(page.Name + "|" + c.Text, out text)) Hint(c, text);
                }
        }
    }
}
