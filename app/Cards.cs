// The cards on the My PC page.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace GamingToolkit
{
    // Shortens long folder paths without losing either end.
    public static class Shorten
    {
        // Takes characters out of the middle until the text fits.
        public static string Middle(string text, Func<string, bool> fits)
        {
            if (fits(text)) return text;
            int least = 0, most = text.Length - 1;      // how many characters can be kept
            while (least < most)
            {
                int half = (least + most + 1) / 2;
                if (fits(Cut(text, half))) least = half; else most = half - 1;
            }
            return Cut(text, least);
        }

        static string Cut(string text, int keep)
        {
            int front = keep / 3, back = text.Length - (keep - front);      // the end says the most
            if (front > 0 && char.IsHighSurrogate(text[front - 1])) front--;
            if (back < text.Length && char.IsLowSurrogate(text[back])) back++;
            return text.Substring(0, front) + "..." + text.Substring(back);
        }

        // A whole path over several lines, broken between folder names.
        public static string Lines(string path, int width = 60)
        {
            var result = new StringBuilder();
            int length = 0;
            foreach (string step in Regex.Split(path, @"(?<=[\\/])"))
            {
                if (length > 0 && length + step.Length > width) { result.Append('\n'); length = 0; }
                result.Append(step); length += step.Length;
            }
            return result.ToString();
        }
    }

    // One result: a coloured mark, a heading, the finding and some advice, with room for a button.
    public class CheckCard : Control, IFitsWidth
    {
        public readonly CheckResult Result;
        public RoundButton Button { get; private set; }
        public bool OneLineHead;            // for folder paths, which are shortened in the middle

        public CheckCard(CheckResult result)
        {
            Result = result;
            Tag = "card"; Margin = Padding.Empty;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            AccessibleName = result.Title + ": " + result.Head + ". " + result.Text;
        }

        public void AddButton(string text, Action click, Action<Exception> failed)
        {
            Button = new RoundButton { Text = text, Tag = "secondary", Font = new Font("Segoe UI", 9.5f) };
            Button.Click += (s, e) => { try { click(); } catch (Exception ex) { failed(ex); } };
            Controls.Add(Button);
        }

        int Left0 { get { return Draw.Px(Result.State == CheckLevel.None ? 14 : 58); } }
        Size ButtonSize { get { return Button == null ? Size.Empty : new Size(TextRenderer.MeasureText(Button.Text, Button.Font).Width + Draw.Px(24), Draw.Px(32)); } }
        int TextWidth(int width) { return Math.Max(Draw.Px(60), width - Left0 - Draw.Px(14) - (Button == null ? 0 : ButtonSize.Width + Draw.Px(12))); }
        const TextFormatFlags Wrapped = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

        const TextFormatFlags Single = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        static int Tall(string text, Font font, int width) { return TextRenderer.MeasureText(text, font, new Size(width, int.MaxValue), Wrapped).Height; }
        static Size Across(string text, Font font) { return TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), Single); }
        int HeadTall(Font font, int width) { return OneLineHead ? Across(Result.Head, font).Height : Tall(Result.Head, font, width); }

        // The heading as it appears at this width.
        public string HeadShown(int width)
        {
            if (!OneLineHead) return Result.Head;
            using (var font = new Font("Segoe UI", 10.5f, FontStyle.Bold))
                return Shorten.Middle(Result.Head, s => Across(s, font).Width <= TextWidth(width));
        }

        void Fonts(Action<Font, Font, Font> use)
        {
            using (var title = new Font("Segoe UI", 9.5f, FontStyle.Bold))
            using (var head = new Font("Segoe UI", 10.5f, FontStyle.Bold))
            using (var text = new Font("Segoe UI", 9.5f))
                use(title, head, text);
        }

        public int HeightFor(int width)
        {
            int height = 0, w = TextWidth(width);
            Fonts((title, head, text) => height = Draw.Px(9) + Tall(Result.Title, title, w) + HeadTall(head, w) + Draw.Px(2) + Tall(Result.Text, text, w) + Draw.Px(10));
            return height;
        }

        void PlaceButton()
        {
            if (Button == null) return;
            Size size = ButtonSize;
            Button.SetBounds(Width - size.Width - Draw.Px(14), (Height - size.Height) / 2, size.Width, size.Height);
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceButton(); }
        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); PlaceButton(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Draw.Behind(this));
            Draw.Box(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Draw.Px(10), Palette.Soft, Palette.Line);
            if (Result.State != CheckLevel.None)
            {
                int size = Draw.Px(30), x = Draw.Px(14), y = (Height - size) / 2;
                Color colour = Result.State == CheckLevel.Good ? Color.FromArgb(99, 212, 137) : Result.State == CheckLevel.Warn ? Color.FromArgb(255, 193, 92) : Color.FromArgb(160, 164, 180);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var fill = new SolidBrush(colour)) g.FillEllipse(fill, x, y, size, size);
                string mark = Result.State == CheckLevel.Good ? "✓" : Result.State == CheckLevel.Warn ? "!" : "?";
                using (var font = new Font("Segoe UI", 13f, FontStyle.Bold))
                    Draw.Text(g, mark, font, new Rectangle(x, y, size + 1, size), Color.FromArgb(28, 24, 36), TextFormatFlags.HorizontalCenter);
            }
            int w = TextWidth(Width);
            Fonts((title, head, text) =>
            {
                int y = Draw.Px(9);
                foreach (var line in new[] { Tuple.Create(Result.Title, title, Palette.Heading), Tuple.Create(Result.Head, head, Palette.Text), Tuple.Create(Result.Text, text, Palette.Muted) })
                {
                    bool single = OneLineHead && line.Item2 == head;
                    int tall = single ? HeadTall(head, w) : Tall(line.Item1, line.Item2, w);
                    TextRenderer.DrawText(g, single ? HeadShown(Width) : line.Item1, line.Item2, new Rectangle(Left0, y, w, tall), line.Item3, single ? Single : Wrapped);
                    y += tall + (line.Item2 == head ? Draw.Px(2) : 0);
                }
            });
        }
    }

    // One drive, with a bar split by what is using the space.
    public class DriveCard : Control, IFitsWidth
    {
        public static readonly StoreKind[] Order = { StoreKind.Games, StoreKind.Apps, StoreKind.Videos, StoreKind.Photos, StoreKind.Documents, StoreKind.Other };
        public static string Label(StoreKind kind) { return kind == StoreKind.Other ? "Windows and other" : kind.ToString(); }

        // The same whichever colours are chosen in Settings, so the sections are always told apart.
        public static Color Shade(StoreKind kind)
        {
            int[] shades = { 0x9B6BFF, 0x3D9DF2, 0xFF6B9A, 0xFFC15C, 0x4FD1A5, 0x8B93A7 };       // in the same order as Order
            return Color.FromArgb(255, Color.FromArgb(shades[Array.IndexOf(Order, kind)]));
        }

        public readonly DriveFigures Figures;
        static readonly Font ButtonFont = new Font("Segoe UI", 9.5f);
        public readonly RoundButton Button = new RoundButton { Tag = "secondary", Font = ButtonFont };
        // These list what was found, once the drive has been scanned.
        public readonly RoundButton GamesButton = new RoundButton { Text = "Games", Tag = "secondary", Font = ButtonFont };
        public readonly RoundButton AppsButton = new RoundButton { Text = "Apps", Tag = "secondary", Font = ButtonFont };
        public const string ChangedNote = "Changed since the scan: press Scan again to update the sections.";
        public event Action Pressed;
        public event Action<StoreKind> Listed;
        public bool CanList { get { return Figures.Bytes != null && !Scanning; } }
        public bool Scanning { get; private set; }
        public int Percent { get; private set; }

        public DriveCard(DriveFigures figures)
        {
            Figures = figures;
            Tag = "card"; Margin = Padding.Empty;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Button.Click += (s, e) => { if (Pressed != null) Pressed(); };
            GamesButton.Click += (s, e) => { if (Listed != null) Listed(StoreKind.Games); };
            AppsButton.Click += (s, e) => { if (Listed != null) Listed(StoreKind.Apps); };
            GamesButton.AccessibleName = "Largest games on " + figures.Name;
            AppsButton.AccessibleName = "Largest apps on " + figures.Name;
            Controls.Add(GamesButton); Controls.Add(AppsButton); Controls.Add(Button);
            SetState(false, 0, false, true);
        }

        public void SetState(bool scanning, int percent, bool cancelling, bool allowed)
        {
            Scanning = scanning; Percent = percent;
            Button.Text = cancelling ? "Cancelling..." : scanning ? "Cancel" : Figures.Bytes == null ? "Scan storage" : "Scan again";
            Button.AccessibleName = Button.Text + " " + Figures.Name;
            Button.Enabled = allowed && !cancelling;
            GamesButton.Visible = AppsButton.Visible = CanList;
            AccessibleName = "Drive " + Figures.Name + " " + Summary() + (Figures.Changed && !Scanning ? ". " + ChangedNote : "");
            PlaceButton();
            Invalidate();
        }

        string Summary() { return Scanning ? "Scanning... " + Percent + "%" : Amount(Figures.Used) + " used of " + Amount(Figures.Total); }

        // Whole gigabytes are easiest to compare; small amounts keep a decimal place.
        public static string Amount(long bytes)
        {
            double gb = bytes / 1073741824.0;
            return gb >= 10 ? gb.ToString("N0") + " GB" : gb >= 1 ? gb.ToString("N1") + " GB" : Cleaner.Size(bytes);
        }

        // Four columns if the longest entry fits in a quarter of the card, otherwise three or two.
        int Columns(int width)
        {
            if (Figures.Bytes == null) return 4;
            int widest = 0;
            using (var font = new Font("Segoe UI", 9.5f))
            using (var bold = new Font("Segoe UI", 9.5f, FontStyle.Bold))
                for (int i = 0; i <= Order.Length; i++)
                    widest = Math.Max(widest, TextRenderer.MeasureText(KeyName(i), font).Width + TextRenderer.MeasureText(KeySize(i), bold).Width + Draw.Px(18));
            int columns = 4;
            while (columns > 2 && (width - Draw.Px(28) - Draw.Px(18) * (columns - 1)) / columns < widest) columns--;
            return columns;
        }

        static string KeyName(int i) { return i == Order.Length ? "Free space" : Label(Order[i]); }
        string KeySize(int i) { return Amount(i == Order.Length ? Figures.Free : Figures.Bytes[(int)Order[i]]); }

        public int HeightFor(int width)
        {
            if (Scanning) return Draw.Px(92);
            if (Figures.Bytes == null) return Draw.Px(86);
            int rows = (Order.Length + 1 + Columns(width) - 1) / Columns(width);
            return Draw.Px(86) + rows * Draw.Px(22) + Draw.Px(4) + (Figures.Changed ? NoteHeight(width) : 0);
        }

        static int NoteHeight(int width)
        {
            using (var small = new Font("Segoe UI", 9.5f))
                return TextRenderer.MeasureText(ChangedNote, small, new Size(Math.Max(60, width - Draw.Px(28)), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + Draw.Px(4);
        }

        // The buttons sit at the top right, in the order Games, Apps, Scan.
        void PlaceButton()
        {
            int right = Width - Draw.Px(14);
            foreach (RoundButton b in new[] { Button, AppsButton, GamesButton })
            {
                int w = TextRenderer.MeasureText(b.Text, b.Font).Width + Draw.Px(24);
                b.SetBounds(right - w, Draw.Px(13), w, Draw.Px(32));
                right -= w + Draw.Px(6);
            }
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceButton(); }
        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); PlaceButton(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Draw.Behind(this));
            Draw.Box(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Draw.Px(10), Palette.Soft, Palette.Line);
            int left = Draw.Px(14), width = Width - left * 2;
            using (var title = new Font("Segoe UI", 9.5f, FontStyle.Bold))
            using (var head = new Font("Segoe UI", 10.5f, FontStyle.Bold))
            {
                int room = (CanList ? GamesButton : Button).Left - left - Draw.Px(8);
                Draw.Text(g, Figures.Name.TrimEnd('\\') + " drive", title, new Rectangle(left, Draw.Px(8), room, Draw.Px(20)), Palette.Heading);
                Draw.Text(g, Summary(), head, new Rectangle(left, Draw.Px(28), room, Draw.Px(22)), Palette.Text);
            }
            if (Scanning) { DrawProgress(g, new Rectangle(left, Draw.Px(55), width, Draw.Px(9))); return; }
            DrawBar(g, new Rectangle(left, Draw.Px(56), width, Draw.Px(20)));
            if (Figures.Bytes == null) return;
            DrawKey(g, left, Draw.Px(84), width);
            if (!Figures.Changed) return;
            int note = NoteHeight(Width);
            using (var small = new Font("Segoe UI", 9.5f))
                TextRenderer.DrawText(g, ChangedNote, small, new Rectangle(left, Height - note - Draw.Px(4), width, note), Palette.Heading, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }

        void DrawProgress(Graphics g, Rectangle area)
        {
            Draw.Box(g, area, area.Height / 2f, Palette.ProgressTrack, null);
            float done = area.Width * Percent / 100f;
            if (done >= 1)
                using (var path = Draw.Round(new RectangleF(area.X, area.Y, done, area.Height), area.Height / 2f))
                using (var brush = new LinearGradientBrush(new RectangleF(area.X - 1, area.Y, done + 2, area.Height), Palette.ProgressStart, Palette.ProgressEnd, LinearGradientMode.Horizontal))
                    g.FillPath(brush, path);
            using (var small = new Font("Segoe UI", 9.5f))
                Draw.Text(g, "Large or older drives can take several minutes.", small, new Rectangle(area.X, area.Bottom + Draw.Px(5), area.Width, Draw.Px(20)), Palette.Muted);
        }

        // The sections to draw. Space used since the scan is grey, and if less is used
        // now the scanned sections are shrunk to fit.
        public Tuple<long, Color>[] Sections()
        {
            Color unsorted = Color.FromArgb(125, 115, 150);
            if (Figures.Bytes == null) return new[] { Tuple.Create(Figures.Used, unsorted) };
            long sorted = Figures.Bytes.Sum();
            double scale = sorted > Figures.Used && sorted > 0 ? (double)Figures.Used / sorted : 1;
            var parts = Order.Select(k => Tuple.Create((long)(Figures.Bytes[(int)k] * scale), Shade(k))).ToList();
            if (Figures.Used > sorted) parts.Add(Tuple.Create(Figures.Used - sorted, unsorted));
            return parts.ToArray();
        }

        void DrawBar(Graphics g, Rectangle area)
        {
            Draw.Box(g, area, area.Height / 2f, Palette.ProgressTrack, null);
            var parts = Sections();
            GraphicsState state = g.Save();
            using (var path = Draw.Round(area, area.Height / 2f))
            {
                g.SetClip(path);
                double total = Math.Max(1, Figures.Total), sofar = 0;
                foreach (var part in parts)
                {
                    if (part.Item1 <= 0) continue;
                    float x = area.X + (float)(sofar / total * area.Width);
                    sofar += part.Item1;
                    float end = area.X + (float)(sofar / total * area.Width);
                    // A thin gap separates neighbouring sections.
                    using (var brush = new SolidBrush(part.Item2)) g.FillRectangle(brush, x, area.Y, Math.Max(2, end - x - Draw.Px(2)), area.Height);
                }
            }
            g.Restore(state);
        }

        void DrawKey(Graphics g, int left, int top, int width)
        {
            int columns = Columns(Width), gap = Draw.Px(18), each = (width - gap * (columns - 1)) / columns, row = Draw.Px(22), square = Draw.Px(11);
            using (var font = new Font("Segoe UI", 9.5f))
            using (var bold = new Font("Segoe UI", 9.5f, FontStyle.Bold))
                for (int i = 0; i <= Order.Length; i++)
                {
                    bool free = i == Order.Length;
                    int x = left + (i % columns) * (each + gap), y = top + (i / columns) * row;
                    Draw.Box(g, new RectangleF(x, y + (row - square) / 2, square, square), Draw.Px(3), free ? Palette.ProgressTrack : Shade(Order[i]), free ? Palette.Muted : (Color?)null);
                    string size = KeySize(i);
                    int sizeWidth = TextRenderer.MeasureText(size, bold).Width;
                    Draw.Text(g, size, bold, new Rectangle(x + each - sizeWidth, y, sizeWidth, row), Palette.Text);
                    Draw.Text(g, KeyName(i), font, new Rectangle(x + square + Draw.Px(5), y, each - sizeWidth - square - Draw.Px(7), row), Palette.Text);
                }
        }
    }

    // The games or apps on a drive, largest first, each with a bar and a button.
    public class ItemList : Control, IFitsWidth
    {
        public const int Most = 50;
        static readonly Font ButtonFont = new Font("Segoe UI", 9f);     // shared by every row's button
        public readonly List<StoreItem> Shown;
        public readonly List<RoundButton> Buttons = new List<RoundButton>();
        public readonly string Note, Rest;          // a line above and below the list, or null
        readonly string empty;
        readonly Color colour;

        public ItemList(IList<StoreItem> items, StoreKind kind, string note, Action<StoreItem> open, Action<Exception> failed)
        {
            Shown = items.Take(Most).ToList();
            Note = note;
            empty = "No " + DriveCard.Label(kind).ToLowerInvariant() + " were found on this drive.";
            if (items.Count > Most) Rest = (items.Count - Most) + " more, " + DriveCard.Amount(items.Skip(Most).Sum(i => i.Size));
            colour = DriveCard.Shade(kind);
            Tag = "card"; Margin = Padding.Empty;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.List;
            AccessibleName = Shown.Count == 0 ? empty : string.Join(". ", Shown.Select(i => i.Name + " " + DriveCard.Amount(i.Size)));
            foreach (StoreItem each in Shown)
            {
                StoreItem item = each;
                var button = new RoundButton { Text = "Open folder", Tag = "secondary", Font = ButtonFont, AccessibleName = "Open folder " + item.Name };
                button.Click += (s, e) => { try { open(item); } catch (Exception ex) { failed(ex); } };
                Buttons.Add(button);
            }
            Controls.AddRange(Buttons.ToArray());
        }

        static int Row { get { return Draw.Px(36); } }
        static int Line { get { return Draw.Px(28); } }
        int Top0 { get { return Draw.Px(4) + (Note == null ? 0 : NoteHeight(Width)); } }

        int NoteHeight(int width)
        {
            using (var font = new Font("Segoe UI", 9.5f))
                return TextRenderer.MeasureText(Note, font, new Size(Math.Max(60, width - Draw.Px(28)), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + Draw.Px(8);
        }

        public int HeightFor(int width)
        {
            return Draw.Px(8) + (Note == null ? 0 : NoteHeight(width)) + (Shown.Count == 0 ? Line : Shown.Count * Row) + (Rest == null ? 0 : Line);
        }

        static int ButtonWidth { get { return TextRenderer.MeasureText("Open folder", ButtonFont).Width + Draw.Px(22); } }

        void PlaceButtons()
        {
            int w = ButtonWidth, h = Draw.Px(26);
            for (int i = 0; i < Buttons.Count; i++) Buttons[i].SetBounds(Width - w - Draw.Px(14), Top0 + i * Row + (Row - h) / 2, w, h);
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceButtons(); }
        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); PlaceButtons(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Draw.Behind(this));
            Draw.Box(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Draw.Px(10), Palette.Soft, Palette.Line);
            int left = Draw.Px(14), width = Width - left * 2, gap = Draw.Px(14);
            using (var font = new Font("Segoe UI", 9.5f))
            using (var bold = new Font("Segoe UI", 9.5f, FontStyle.Bold))
            {
                if (Note != null)
                    TextRenderer.DrawText(g, Note, font, new Rectangle(left, Draw.Px(8), width, NoteHeight(Width)), Palette.Heading, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                if (Shown.Count == 0) { Draw.Text(g, empty, font, new Rectangle(left, Top0, width, Line), Palette.Text); return; }
                int sizeWidth = Shown.Max(i => TextRenderer.MeasureText(DriveCard.Amount(i.Size), bold).Width) + Draw.Px(4);
                int sizeLeft = Width - left - ButtonWidth - gap - sizeWidth;
                int nameWidth = Math.Max(Draw.Px(80), Math.Min(Draw.Px(240), width * 3 / 10));
                int meterLeft = left + nameWidth + gap, meterWidth = sizeLeft - gap - meterLeft;
                if (meterWidth < Draw.Px(40)) { meterWidth = 0; nameWidth = Math.Max(Draw.Px(40), sizeLeft - gap - left); }
                long largest = Math.Max(1, Shown[0].Size);
                for (int i = 0; i < Shown.Count; i++)
                {
                    int y = Top0 + i * Row;
                    if (y + Row < e.ClipRectangle.Top || y > e.ClipRectangle.Bottom) continue;
                    if (i > 0) using (var pen = new Pen(Palette.Track)) g.DrawLine(pen, left, y, Width - left, y);
                    string name = Shorten.Middle(Shown[i].Name, s => TextRenderer.MeasureText(s, font, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width <= nameWidth);
                    Draw.Text(g, name, font, new Rectangle(left, y, nameWidth, Row), Palette.Text);
                    if (meterWidth > 0)
                    {
                        var track = new RectangleF(meterLeft, y + Row / 2 - Draw.Px(4), meterWidth, Draw.Px(9));
                        Draw.Box(g, track, track.Height / 2, Palette.ProgressTrack, null);
                        float filled = Math.Max(track.Height, (float)((double)Shown[i].Size / largest * meterWidth));
                        Draw.Box(g, new RectangleF(track.X, track.Y, filled, track.Height), track.Height / 2, colour, null);
                    }
                    Draw.Text(g, DriveCard.Amount(Shown[i].Size), bold, new Rectangle(sizeLeft, y, sizeWidth, Row), Palette.Text, TextFormatFlags.Right);
                }
                if (Rest != null) Draw.Text(g, Rest, font, new Rectangle(left, Top0 + Shown.Count * Row, width, Line), Palette.Muted);
            }
        }
    }
}
