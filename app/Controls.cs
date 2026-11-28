// The app's own drawn controls: buttons, menu, switches, cards, lists, scrollbar and progress bar.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace GamingToolkit
{
    public static class Palette
    {
        public static bool Dark;
        static Color Pick(int dark, int light) { return Color.FromArgb(255, Color.FromArgb(Dark ? dark : light)); }
        public static Color Header { get { return Color.FromArgb(42, 24, 74); } }
        public static Color Page { get { return Pick(0x1c1824, 0xffffff); } }
        public static Color Soft { get { return Pick(0x282136, 0xf4f1fa); } }
        public static Color Field { get { return Pick(0x241f2f, 0xffffff); } }
        public static Color Line { get { return Pick(0x4a3d66, 0xd9cfee); } }
        public static Color Text { get { return Pick(0xe8e4f0, 0x1e142d); } }
        public static Color Muted { get { return Pick(0xa59db5, 0x6b6378); } }
        public static Color Heading { get { return Pick(0xbea0ff, 0x6534ac); } }
        public static Color Accent { get { return Pick(0x8250d2, 0x6534ac); } }
        public static Color Hover { get { return Pick(0xb991ff, 0x8a52dc); } }
        public static Color Track { get { return Pick(0x332b46, 0xebe5f6); } }
        public static Color ProgressTrack { get { return Pick(0x332b46, 0xdcd8e6); } }
        public static readonly Color ProgressStart = Color.FromArgb(0xB4, 0xE5, 0xFF);
        public static readonly Color ProgressEnd = Color.FromArgb(0x1E, 0x7B, 0xE8);
    }

    public static class Draw
    {
        static float scale;
        // Pixels at the current Windows display scaling.
        public static int Px(int value)
        {
            if (scale == 0) using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            return (int)Math.Round(value * scale);
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void Box(Graphics g, RectangleF r, float radius, Color fill, Color? border)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Round(r, radius))
            {
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                if (border.HasValue) using (var pen = new Pen(border.Value)) g.DrawPath(pen, path);
            }
        }

        public static void Text(Graphics g, string text, Font font, Rectangle area, Color color, TextFormatFlags extra = TextFormatFlags.Left)
        {
            TextRenderer.DrawText(g, text, font, area, color, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | extra);
        }

        public static Color Behind(Control c) { return c.Parent == null ? Palette.Page : c.Parent.BackColor; }

    }

    public class RoundButton : Button
    {
        bool over;
        public int Radius = 9;
        public RoundButton() { FlatStyle = FlatStyle.Flat; Cursor = Cursors.Hand; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Draw.Behind(this));
            Color fill = BackColor, text = ForeColor, line = FlatAppearance.BorderColor;
            if (over && Enabled) fill = ControlPaint.Light(fill, Palette.Dark ? 0.15f : 0.08f);
            if (!Enabled) { fill = Palette.Track; text = Palette.Muted; line = Palette.Line; }
            var area = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Draw.Box(e.Graphics, area, Draw.Px(Radius), fill, line);
            Draw.Text(e.Graphics, Text, Font, ClientRectangle, text, TextFormatFlags.HorizontalCenter);
            if (Focused && ShowFocusCues)
                using (var pen = new Pen(text) { DashStyle = DashStyle.Dot })
                using (var path = Draw.Round(RectangleF.Inflate(area, -3, -3), Draw.Px(Radius - 3))) e.Graphics.DrawPath(pen, path);
        }
    }

    // A menu entry with a small line icon.
    public class NavButton : RoundButton
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Draw.Behind(this));
            bool selected = BackColor.ToArgb() == Palette.Accent.ToArgb();
            if (selected) Draw.Box(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), Draw.Px(9), BackColor, null);
            int size = Draw.Px(19), left = Draw.Px(11);
            GraphicsState state = e.Graphics.Save();
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.TranslateTransform(left, (Height - size) / 2f);
            e.Graphics.ScaleTransform(size / 24f, size / 24f);
            using (var pen = new Pen(ForeColor, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) Icon(e.Graphics, pen, Text);
            e.Graphics.Restore(state);
            int x = left + size + Draw.Px(11);
            Draw.Text(e.Graphics, Text, Font, new Rectangle(x, 0, Width - x, Height), ForeColor);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -3, -3));
        }

        static void Icon(Graphics g, Pen p, string page)
        {
            Action<float[]> line = v => g.DrawLines(p, Enumerable.Range(0, v.Length / 2).Select(i => new PointF(v[i * 2], v[i * 2 + 1])).ToArray());
            switch (page)
            {
                case "Game ready": line(new float[] { 13, 3, 5, 14, 11, 14, 10, 21, 19, 9, 13, 9, 13, 3 }); break;
                case "Power": line(new float[] { 12, 3, 12, 11 }); g.DrawArc(p, 4, 4.5f, 16, 16, -52, 284); break;
                case "Close apps": using (var r = Draw.Round(new RectangleF(3, 4, 18, 16), 3)) g.DrawPath(p, r); line(new float[] { 9, 9, 15, 15 }); line(new float[] { 15, 9, 9, 15 }); break;
                case "Services":
                    g.DrawEllipse(p, 9, 9, 6, 6);
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4;
                        g.DrawLine(p, 12 + 6 * (float)Math.Cos(a), 12 + 6 * (float)Math.Sin(a), 12 + 9 * (float)Math.Cos(a), 12 + 9 * (float)Math.Sin(a));
                    }
                    break;
                case "Clean up": line(new float[] { 4, 7, 20, 7 }); line(new float[] { 9, 7, 9, 4, 15, 4, 15, 7 }); line(new float[] { 6, 7, 7, 20, 17, 20, 18, 7 }); line(new float[] { 10, 11, 10, 16 }); line(new float[] { 14, 11, 14, 16 }); break;
                case "My PC": using (var r = Draw.Round(new RectangleF(3, 4, 18, 12), 2)) g.DrawPath(p, r); line(new float[] { 8, 20, 16, 20 }); line(new float[] { 12, 16, 12, 20 }); break;
                case "Network": g.DrawArc(p, 1, 6, 22, 22, 232, 76); g.DrawArc(p, 5, 10.5f, 14, 14, 230, 80); g.DrawArc(p, 8.5f, 14.5f, 7, 7, 230, 80); g.DrawEllipse(p, 11.4f, 19.4f, 1.2f, 1.2f); break;
                default: line(new float[] { 9, 7, 4, 12, 9, 17 }); line(new float[] { 4, 12, 14, 12 }); g.DrawArc(p, 10, 12, 8, 8, -90, 180); line(new float[] { 14, 20, 12, 20 }); break;
            }
        }
    }

    // A check box drawn as a card with an on/off switch. Space toggles it, as usual.
    public class CardSwitch : CheckBox
    {
        public CardSwitch() { AutoSize = false; Cursor = Cursors.Hand; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Draw.Behind(this));
            Draw.Box(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Draw.Px(10), Palette.Soft, Focused && ShowFocusCues ? Palette.Hover : Palette.Line);
            int w = Draw.Px(40), h = Draw.Px(22), x = Width - w - Draw.Px(14), y = (Height - h) / 2, knob = h - Draw.Px(6);
            Draw.Text(g, Text, Font, new Rectangle(Draw.Px(14), 0, x - Draw.Px(20), Height), Palette.Text);
            Draw.Box(g, new RectangleF(x, y, w, h), h / 2f, Checked ? Palette.Accent : Palette.ProgressTrack, null);
            g.FillEllipse(Brushes.White, Checked ? x + w - knob - Draw.Px(3) : x + Draw.Px(3), y + Draw.Px(3), knob, knob);
        }
    }

    // A titled card showing a count and a set of labels.
    public class ChipCard : Control
    {
        readonly string title;
        List<string> items = new List<string>();
        public ChipCard(string cardTitle) { title = cardTitle; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); SetStyle(ControlStyles.Selectable, false); }
        public void SetItems(IEnumerable<string> values) { items = values.ToList(); AccessibleName = title + ": " + (items.Count == 0 ? "none" : string.Join(", ", items)); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Draw.Behind(this));
            Draw.Box(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Draw.Px(10), Palette.Soft, Palette.Line);
            int pad = Draw.Px(14), h = Draw.Px(27), gap = Draw.Px(6);
            using (var bold = new Font(Font, FontStyle.Bold))
            {
                int w = TextRenderer.MeasureText(title, bold).Width;
                Draw.Text(g, title, bold, new Rectangle(pad, Draw.Px(8), w + 4, h), Palette.Heading);
                var badge = new Rectangle(pad + w + Draw.Px(8), Draw.Px(12), Draw.Px(28), Draw.Px(19));
                Draw.Box(g, badge, badge.Height / 2f, Palette.Accent, null);
                Draw.Text(g, items.Count.ToString(), Font, badge, Color.White, TextFormatFlags.HorizontalCenter);
            }
            int x = pad, y = Draw.Px(42);
            if (items.Count == 0) { Draw.Text(g, "None ticked", Font, new Rectangle(pad, y, Width - pad * 2, h), Palette.Muted); return; }
            for (int i = 0; i < items.Count; i++)
            {
                int w = Math.Min(Width - pad * 2, TextRenderer.MeasureText(items[i], Font).Width + Draw.Px(18));
                if (x + w > Width - pad) { x = pad; y += h + gap; }
                bool lastRow = y + h * 2 + gap > Height - gap;
                // Keep room to say how many did not fit.
                if (y + h > Height - gap || (lastRow && i < items.Count - 1 && x + w + Draw.Px(80) > Width - pad))
                {
                    Draw.Text(g, "+" + (items.Count - i) + " more", Font, new Rectangle(x, Math.Min(y, Height - h - gap), Draw.Px(90), h), Palette.Muted);
                    return;
                }
                var chip = new Rectangle(x, y, w, h);
                Draw.Box(g, chip, h / 2f, Palette.Page, Palette.Line);
                Draw.Text(g, items[i], Font, chip, Palette.Text, TextFormatFlags.HorizontalCenter);
                x += w + gap;
            }
        }
    }

    // The slim scrollbar shared by the logs and lists. The owner supplies the line counts.
    public class ScrollThumb : Control
    {
        public Func<int> Total = () => 0, Shown = () => 1, First = () => 0;
        public Action<int> ScrollTo = line => { };
        bool over, dragging;
        int grab, wheel;

        public ScrollThumb()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Dock = DockStyle.Right; Width = 18; Cursor = Cursors.Hand;
        }

        int Minimum { get { return Width + 8; } }
        void Measure(out int length, out int top) { ScrollMath.Thumb(Height, Total(), Shown(), First(), Minimum, out length, out top); }

        public void Wheel(object sender, MouseEventArgs e)
        {
            var handled = e as HandledMouseEventArgs;
            if (handled != null) handled.Handled = true;            // stops a second scroll
            int perNotch = SystemInformation.MouseWheelScrollLines;
            if (perNotch < 0) perNotch = Shown();
            wheel += e.Delta * perNotch;                            // touchpads send small amounts
            int lines = wheel / 120;
            if (lines == 0) return;
            wheel -= lines * 120;
            ScrollTo(First() - lines);
        }

        protected override void OnMouseWheel(MouseEventArgs e) { Wheel(this, e); }
        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture) { dragging = false; Invalidate(); } base.OnMouseCaptureChanged(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int length, top; Measure(out length, out top);
            if (length == 0) return;
            if (e.Y >= top && e.Y < top + length) { dragging = true; grab = e.Y - top; Invalidate(); }
            else ScrollTo(First() + (e.Y < top ? -Shown() : Shown()));      // click on the track: one page
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            int length, top; Measure(out length, out top);
            ScrollTo(ScrollMath.FirstLine(Height, length, e.Y - grab, Total(), Shown()));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Palette.Field);
            int length, top; Measure(out length, out top);
            if (length == 0) return;                                // everything fits, so show nothing
            float width = Width * 10f / 18, x = (Width - width) / 2;
            Draw.Box(e.Graphics, new RectangleF(x, 0, width, Height - 1), width / 2, Palette.Track, null);
            Draw.Box(e.Graphics, new RectangleF(x, top, width, length - 1), width / 2, over || dragging ? Palette.Hover : Palette.Accent, null);
        }
    }

    public class Row
    {
        internal TickList Owner;
        bool ticked;
        public string[] Cells; public object Tag;
        public Row(params string[] cells) { Cells = cells; }
        public string Text { get { return Cells[0]; } }
        public bool Checked
        {
            get { return ticked; }
            set { if (ticked == value) return; ticked = value; if (Owner != null) Owner.Changed(this); }
        }
    }

    // A rounded list with tick boxes. Click a box (or double-click a row) to tick; arrows and Space also work.
    public class TickList : Control
    {
        public readonly List<Row> Rows = new List<Row>();
        public event Action<Row> RowChecked;
        public Row Selected { get; private set; }
        readonly string[] columns;
        readonly ScrollThumb bar = new ScrollThumb();
        int first, hover = -1;

        public TickList(params string[] headings)
        {
            columns = headings;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Dock = DockStyle.Fill; TabStop = true;
            Padding = new Padding(6, 6, 4, 6);
            bar.Total = () => Rows.Count; bar.Shown = () => Shown; bar.First = () => First; bar.ScrollTo = ScrollTo;
            bar.Dock = DockStyle.None;
            Controls.Add(bar);
        }

        // Keeps the scrollbar inside the rounded border.
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            bar.SetBounds(Width - Padding.Right - bar.Width, Padding.Top, bar.Width, Math.Max(0, Height - Padding.Vertical));
        }

        int RowHeight { get { return Draw.Px(34); } }
        int Top0 { get { return Padding.Top + RowHeight; } }
        public int Shown { get { return Math.Max(1, (Height - Top0 - Padding.Bottom) / RowHeight); } }
        public int First { get { return Math.Max(0, Math.Min(first, Rows.Count - Shown)); } }
        public void ScrollTo(int row) { first = Math.Max(0, Math.Min(row, Rows.Count - Shown)); Invalidate(true); }

        public void Add(Row row) { row.Owner = this; Rows.Add(row); Invalidate(true); }
        public void Clear() { Rows.Clear(); Selected = null; Invalidate(true); }
        public void SetCell(int row, int column, string text) { Rows[row].Cells[column] = text; Invalidate(); }
        public List<Row> Ticked { get { return Rows.Where(r => r.Checked).ToList(); } }
        internal void Changed(Row row) { Invalidate(); if (RowChecked != null) RowChecked(row); }

        public void Select(Row row)
        {
            Selected = row;
            int i = Rows.IndexOf(row);
            if (i >= 0 && i < First) ScrollTo(i); else if (i >= First + Shown) ScrollTo(i - Shown + 1);
            Invalidate();
        }

        int RowAt(int y) { if (y < Top0) return -1; int i = First + (y - Top0) / RowHeight; return i < Rows.Count && i < First + Shown ? i : -1; }
        bool OnBox(int x) { return x < Padding.Left + Draw.Px(34); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            int i = RowAt(e.Y);
            if (i < 0 || e.Button != MouseButtons.Left) return;
            Selected = Rows[i];
            if (OnBox(e.X)) Rows[i].Checked = !Rows[i].Checked;
            else if (e.Clicks == 2) Rows[i].Checked = !Rows[i].Checked;
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int i = RowAt(e.Y); if (i != hover) { hover = i; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseWheel(MouseEventArgs e) { bar.Wheel(this, e); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); if (Selected == null && Rows.Count > 0) Selected = Rows[First]; Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override bool IsInputKey(Keys key) { return key == Keys.Up || key == Keys.Down || key == Keys.Space || base.IsInputKey(key); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Rows.Count == 0) return;
            int i = Math.Max(0, Rows.IndexOf(Selected));
            if (e.KeyCode == Keys.Up) Select(Rows[Math.Max(0, i - 1)]);
            else if (e.KeyCode == Keys.Down) Select(Rows[Math.Min(Rows.Count - 1, i + 1)]);
            else if (e.KeyCode == Keys.Space && Selected != null) Selected.Checked = !Selected.Checked;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Draw.Behind(this));
            Draw.Box(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Draw.Px(10), Palette.Field, Palette.Line);
            int left = Padding.Left, box = Draw.Px(34), width = Width - Padding.Horizontal - bar.Width - Draw.Px(4);
            int[] widths = { (width - box) * 32 / 100, (width - box) * 16 / 100, 0 };
            widths[2] = width - box - widths[0] - widths[1];
            using (var bold = new Font(Font, FontStyle.Bold))
                for (int c = 0, x = left + box; c < columns.Length; x += widths[c], c++)
                    Draw.Text(g, columns[c], bold, new Rectangle(x, Padding.Top, widths[c], RowHeight), Palette.Heading);
            using (var pen = new Pen(Palette.Line)) g.DrawLine(pen, left, Top0 - 1, left + width, Top0 - 1);
            for (int i = First, y = Top0; i < Rows.Count && i < First + Shown; i++, y += RowHeight)
            {
                Row row = Rows[i];
                bool selected = row == Selected && Focused;
                if (i % 2 == 1 || i == hover || selected)
                    Draw.Box(g, new RectangleF(left, y + 1, width, RowHeight - 2), Draw.Px(7), i == hover ? Palette.Track : Palette.Soft, selected ? Palette.Hover : (Color?)null);
                var tick = new Rectangle(left + Draw.Px(8), y + (RowHeight - Draw.Px(18)) / 2, Draw.Px(18), Draw.Px(18));
                Draw.Box(g, tick, Draw.Px(5), row.Checked ? Palette.Accent : Palette.Field, Palette.Accent);
                if (row.Checked)
                    using (var pen = new Pen(Color.White, Draw.Px(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawLines(pen, new[] { new PointF(tick.X + tick.Width * .25f, tick.Y + tick.Height * .52f), new PointF(tick.X + tick.Width * .43f, tick.Y + tick.Height * .70f), new PointF(tick.X + tick.Width * .76f, tick.Y + tick.Height * .32f) });
                for (int c = 0, x = left + box; c < columns.Length; x += widths[c], c++)
                    Draw.Text(g, row.Cells[c], Font, new Rectangle(x, y, widths[c], RowHeight), Palette.Text);
            }
            bar.Invalidate();
        }
    }

    // Blue gradient progress bar. It is only visible while something is happening.
    public class ProgressView : Control
    {
        readonly Timer animate = new Timer { Interval = 30 };
        readonly Timer hide = new Timer { Interval = 1200 };
        int value, maximum = 1, step;
        bool marquee;

        public ProgressView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            Visible = false;
            animate.Tick += (s, e) => { step = (step + 1) % 100; Invalidate(); };
            hide.Tick += (s, e) => { hide.Stop(); Visible = false; };
        }

        public int Value { get { return value; } }
        public bool Marquee { get { return marquee; } }

        // Moving block, for work whose length is not known.
        public void Busy() { hide.Stop(); marquee = true; Visible = true; animate.Start(); Invalidate(); }
        public void Show(int done, int total) { hide.Stop(); animate.Stop(); marquee = false; maximum = Math.Max(1, total); value = Math.Max(0, Math.Min(done, maximum)); Visible = true; Invalidate(); }
        // Shows a full bar briefly, then hides. A failed task hides at once.
        public void Finish(bool success) { Show(1, 1); if (success) hide.Start(); else Visible = false; }

        protected override void Dispose(bool disposing) { if (disposing) { animate.Dispose(); hide.Dispose(); } base.Dispose(disposing); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Draw.Behind(this));
            int h = Math.Min(Height, Draw.Px(9)), y = (Height - h) / 2;
            Draw.Box(g, new RectangleF(0, y, Width - 1, h), h / 2f, Palette.ProgressTrack, null);
            float width = marquee ? Width * .3f : (Width - 1) * (float)value / maximum;
            float x = marquee ? (Width + width) * step / 100f - width : 0;
            if (width < 1) return;
            var area = new RectangleF(x, y, width, h);
            using (var path = Draw.Round(area, h / 2f))
            using (var brush = new LinearGradientBrush(new RectangleF(x - 1, y, width + 2, h), Palette.ProgressStart, Palette.ProgressEnd, LinearGradientMode.Horizontal))
                g.FillPath(brush, path);
        }
    }
}
