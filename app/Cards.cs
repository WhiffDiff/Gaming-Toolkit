// The cards on the My PC page.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace GamingToolkit
{
    // One result: a coloured mark, a heading, the finding and some advice, with room for a button.
    public class CheckCard : Control, IFitsWidth
    {
        public readonly CheckResult Result;
        public RoundButton Button { get; private set; }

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

        static int Tall(string text, Font font, int width) { return TextRenderer.MeasureText(text, font, new Size(width, int.MaxValue), Wrapped).Height; }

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
            Fonts((title, head, text) => height = Draw.Px(9) + Tall(Result.Title, title, w) + Tall(Result.Head, head, w) + Draw.Px(2) + Tall(Result.Text, text, w) + Draw.Px(10));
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
                    int tall = Tall(line.Item1, line.Item2, w);
                    TextRenderer.DrawText(g, line.Item1, line.Item2, new Rectangle(Left0, y, w, tall), line.Item3, Wrapped);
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
        static Color Shade(StoreKind kind)
        {
            int[] shades = { 0x9B6BFF, 0x3D9DF2, 0xFF6B9A, 0xFFC15C, 0x4FD1A5, 0x8B93A7 };       // in the same order as Order
            return Color.FromArgb(255, Color.FromArgb(shades[Array.IndexOf(Order, kind)]));
        }

        public readonly DriveFigures Figures;
        public readonly RoundButton Button = new RoundButton { Tag = "secondary", Font = new Font("Segoe UI", 9.5f) };
        public event Action Pressed;
        public bool Scanning { get; private set; }
        public int Percent { get; private set; }

        public DriveCard(DriveFigures figures)
        {
            Figures = figures;
            Tag = "card"; Margin = Padding.Empty;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Button.Click += (s, e) => { if (Pressed != null) Pressed(); };
            Controls.Add(Button);
            SetState(false, 0, false, true);
        }

        public void SetState(bool scanning, int percent, bool cancelling, bool allowed)
        {
            Scanning = scanning; Percent = percent;
            Button.Text = cancelling ? "Cancelling..." : scanning ? "Cancel" : Figures.Bytes == null ? "Scan storage" : "Scan again";
            Button.AccessibleName = Button.Text + " " + Figures.Name;
            Button.Enabled = allowed && !cancelling;
            AccessibleName = "Drive " + Figures.Name + " " + Summary();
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
            return Draw.Px(86) + rows * Draw.Px(22) + Draw.Px(4);
        }

        void PlaceButton()
        {
            int w = TextRenderer.MeasureText(Button.Text, Button.Font).Width + Draw.Px(24);
            Button.SetBounds(Width - w - Draw.Px(14), Draw.Px(13), w, Draw.Px(32));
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
                int room = Button.Left - left - Draw.Px(8);
                Draw.Text(g, Figures.Name.TrimEnd('\\') + " drive", title, new Rectangle(left, Draw.Px(8), room, Draw.Px(20)), Palette.Heading);
                Draw.Text(g, Summary(), head, new Rectangle(left, Draw.Px(28), room, Draw.Px(22)), Palette.Text);
            }
            if (Scanning) { DrawProgress(g, new Rectangle(left, Draw.Px(55), width, Draw.Px(9))); return; }
            DrawBar(g, new Rectangle(left, Draw.Px(56), width, Draw.Px(20)));
            if (Figures.Bytes != null) DrawKey(g, left, Draw.Px(84), width);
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

        void DrawBar(Graphics g, Rectangle area)
        {
            Draw.Box(g, area, area.Height / 2f, Palette.ProgressTrack, null);
            var parts = Figures.Bytes == null ? new[] { Tuple.Create(Figures.Used, Color.FromArgb(125, 115, 150)) }
                : Order.Select(k => Tuple.Create(Figures.Bytes[(int)k], Shade(k))).ToArray();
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
}
