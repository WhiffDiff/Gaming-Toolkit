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
                case "Settings":
                    line(new float[] { 4, 7, 14, 7 }); line(new float[] { 18, 7, 20, 7 }); g.DrawEllipse(p, 14, 5, 4, 4);
                    line(new float[] { 4, 17, 6, 17 }); line(new float[] { 10, 17, 20, 17 }); g.DrawEllipse(p, 6, 15, 4, 4);
                    break;
                default: line(new float[] { 9, 7, 4, 12, 9, 17 }); line(new float[] { 4, 12, 14, 12 }); g.DrawArc(p, 10, 12, 8, 8, -90, 180); line(new float[] { 14, 20, 12, 20 }); break;
            }
        }
    }

    // A check box drawn as a card with an on/off switch. Space toggles it, as usual.
    public class CardSwitch : CheckBox
    {
        public string Note;                 // optional second line under the title
        public CardSwitch() { AutoSize = false; Cursor = Cursors.Hand; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Draw.Behind(this));
            Draw.Box(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Draw.Px(10), Palette.Soft, Focused && ShowFocusCues ? Palette.Hover : Palette.Line);
            int w = Draw.Px(40), h = Draw.Px(22), x = Width - w - Draw.Px(14), y = (Height - h) / 2, knob = h - Draw.Px(6);
            if (Note == null) Draw.Text(g, Text, Font, new Rectangle(Draw.Px(14), 0, x - Draw.Px(20), Height), Palette.Text);
            else
                using (var bold = new Font(Font.FontFamily, Font.Size - 0.5f, FontStyle.Bold))
                using (var small = new Font(Font.FontFamily, Font.Size - 1f))
                {
                    int half = Height / 2;
                    Draw.Text(g, Text, bold, new Rectangle(Draw.Px(12), Draw.Px(5), x - Draw.Px(18), half - Draw.Px(4)), Palette.Heading);
                    Draw.Text(g, Note, small, new Rectangle(Draw.Px(12), half, x - Draw.Px(18), half - Draw.Px(5)), Palette.Muted);
                }
            Draw.Box(g, new RectangleF(x, y, w, h), h / 2f, Checked ? Palette.Accent : Palette.ProgressTrack, null);
            g.FillEllipse(Brushes.White, Checked ? x + w - knob - Draw.Px(3) : x + Draw.Px(3), y + Draw.Px(3), knob, knob);
        }
    }

    public class Chip { public string Key, Label; public bool Skipped; }

    // One item on a ChipCard. Its round button skips the item, or adds it back.
    public class ChipButton : Control
    {
        public Chip Item;
        public event Action<ChipButton> Toggled;
        public ChipButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            SetStyle(ControlStyles.StandardDoubleClick, false);
            TabStop = true; AccessibleRole = AccessibleRole.PushButton;
        }
        public void Toggle() { if (Toggled != null) Toggled(this); }
        bool OnSymbol(int x) { return x >= Width - Draw.Px(30); }
        protected override void OnMouseMove(MouseEventArgs e) { Cursor = OnSymbol(e.X) ? Cursors.Hand : Cursors.Default; base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location) && OnSymbol(e.X)) Toggle(); }
        protected override bool IsInputKey(Keys key) { return key == Keys.Enter || key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || base.IsInputKey(key); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { e.Handled = true; Toggle(); } }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Draw.Behind(this));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var area = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color line = Focused && ShowFocusCues ? Palette.Hover : Palette.Line;
            Draw.Box(g, area, area.Height / 2f, Item.Skipped ? Draw.Behind(this) : Palette.Page, null);
            using (var pen = new Pen(line) { DashStyle = Item.Skipped ? DashStyle.Dash : DashStyle.Solid })
            using (var path = Draw.Round(area, area.Height / 2f)) g.DrawPath(pen, path);
            int size = Draw.Px(18), left = Width - size - Draw.Px(5), top = (Height - size) / 2;
            Draw.Text(g, Item.Label, Font, new Rectangle(Draw.Px(10), 0, left - Draw.Px(14), Height), Item.Skipped ? Palette.Muted : Palette.Text);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var fill = new SolidBrush(Item.Skipped ? Palette.Accent : Palette.Soft)) g.FillEllipse(fill, left, top, size, size);
            float cx = left + size / 2f, cy = top + size / 2f, r = size * 0.22f;
            using (var pen = new Pen(Item.Skipped ? Color.White : Palette.Heading, Draw.Px(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                if (Item.Skipped) { r *= 1.25f; g.DrawLine(pen, cx - r, cy, cx + r, cy); g.DrawLine(pen, cx, cy - r, cx, cy + r); }
                else { g.DrawLine(pen, cx - r, cy - r, cx + r, cy + r); g.DrawLine(pen, cx + r, cy - r, cx - r, cy + r); }
            }
        }
    }

    // A titled card showing a count and a set of chips, which scroll if they do not all fit.
    public class ChipCard : Panel
    {
        readonly string title;
        public readonly List<ChipButton> Chips = new List<ChipButton>();
        public event Action<string> Toggled;
        readonly ScrollThumb bar = new ScrollThumb();
        int first, rows;
        int[] rowOf = new int[0];

        public ChipCard(string cardTitle)
        {
            title = cardTitle;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Tag = "card";
            bar.Dock = DockStyle.None; bar.Back = () => Palette.Soft; bar.Visible = false;
            bar.Total = () => rows; bar.Shown = () => RowsShown; bar.First = () => first; bar.ScrollTo = ScrollTo;
            Controls.Add(bar);
        }

        public int Count { get { return Chips.Count(c => !c.Item.Skipped); } }

        public void SetItems(IEnumerable<Chip> values)
        {
            List<Chip> list = values.ToList();
            // Existing chips are updated in place, so keyboard focus stays where it is.
            if (!list.Select(c => c.Key + "\n" + c.Label).SequenceEqual(Chips.Select(c => c.Item.Key + "\n" + c.Item.Label)))
            {
                foreach (ChipButton old in Chips) { Controls.Remove(old); old.Dispose(); }
                Chips.Clear(); first = 0;
                foreach (Chip item in list)
                {
                    var chip = new ChipButton { Item = item, Font = Font };
                    chip.Toggled += c => { if (Toggled != null) Toggled(c.Item.Key); };
                    chip.KeyDown += Navigate;
                    chip.MouseWheel += bar.Wheel;
                    Chips.Add(chip); Controls.Add(chip);
                }
            }
            for (int i = 0; i < list.Count; i++)
            {
                Chips[i].Item = list[i];
                Chips[i].AccessibleName = (list[i].Skipped ? "Add back " : "Skip ") + list[i].Label;
                Chips[i].Invalidate();
            }
            AccessibleName = title + ": " + Count;
            Arrange(); Invalidate();
        }

        void Navigate(object sender, KeyEventArgs e)
        {
            int step = e.KeyCode == Keys.Left || e.KeyCode == Keys.Up ? -1 : e.KeyCode == Keys.Right || e.KeyCode == Keys.Down ? 1 : 0;
            int i = Chips.IndexOf((ChipButton)sender) + step;
            if (step == 0 || i < 0 || i >= Chips.Count) return;
            if (rowOf[i] < first) ScrollTo(rowOf[i]); else if (rowOf[i] >= first + RowsShown) ScrollTo(rowOf[i] - RowsShown + 1);
            Chips[i].Focus();
        }

        int ChipHeight { get { return Draw.Px(28); } }
        int Gap { get { return Draw.Px(7); } }
        int Top0 { get { return Draw.Px(42); } }
        int RowsShown { get { return Math.Max(1, (Height - Top0 - Draw.Px(6) + Gap) / (ChipHeight + Gap)); } }
        void ScrollTo(int row) { first = row; Arrange(); Invalidate(true); }

        void Arrange()
        {
            int pad = Draw.Px(12);
            var lefts = new int[Chips.Count]; var widths = new int[Chips.Count];
            Flow(Width - pad, lefts, widths);
            if (rows > RowsShown) Flow(Width - bar.Width - Draw.Px(8), lefts, widths);      // make room for the scrollbar
            first = Math.Max(0, Math.Min(first, rows - RowsShown));
            for (int i = 0; i < Chips.Count; i++)
            {
                bool inView = rowOf[i] >= first && rowOf[i] < first + RowsShown;
                Chips[i].SetBounds(lefts[i], Top0 + (rowOf[i] - first) * (ChipHeight + Gap), widths[i], ChipHeight);
                Chips[i].Visible = inView;
            }
            bar.SetBounds(Width - bar.Width - Draw.Px(4), Top0, bar.Width, Math.Max(0, Height - Top0 - Draw.Px(8)));
            bar.Visible = rows > RowsShown;
            bar.Invalidate();
        }

        // Places the chips in rows that end before "right".
        void Flow(int right, int[] lefts, int[] widths)
        {
            int pad = Draw.Px(12), x = pad, row = 0;
            rowOf = new int[Chips.Count];
            for (int i = 0; i < Chips.Count; i++)
            {
                int w = Math.Min(Math.Max(Draw.Px(60), right - pad), TextRenderer.MeasureText(Chips[i].Item.Label, Font).Width + Draw.Px(34));
                if (x > pad && x + w > right) { x = pad; row++; }
                rowOf[i] = row; lefts[i] = x; widths[i] = w;
                x += w + Gap;
            }
            rows = Chips.Count == 0 ? 0 : row + 1;
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(); }
        protected override void OnMouseWheel(MouseEventArgs e) { bar.Wheel(this, e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Draw.Behind(this));
            Draw.Box(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Draw.Px(10), Palette.Soft, Palette.Line);
            int pad = Draw.Px(12), h = Draw.Px(27);
            using (var bold = new Font(Font, FontStyle.Bold))
            {
                int w = TextRenderer.MeasureText(title, bold).Width;
                Draw.Text(g, title, bold, new Rectangle(pad, Draw.Px(8), w + 4, h), Palette.Heading);
                var badge = new Rectangle(pad + w + Draw.Px(8), Draw.Px(12), Draw.Px(28), Draw.Px(19));
                Draw.Box(g, badge, badge.Height / 2f, Palette.Accent, null);
                Draw.Text(g, Count.ToString(), Font, badge, Color.White, TextFormatFlags.HorizontalCenter);
            }
            if (Chips.Count == 0) Draw.Text(g, "None ticked", Font, new Rectangle(pad, Top0, Width - pad * 2, h), Palette.Muted);
        }
    }

    // The slim scrollbar shared by the logs and lists. The owner supplies the line counts.
    public class ScrollThumb : Control
    {
        public Func<int> Total = () => 0, Shown = () => 1, First = () => 0;
        public Action<int> ScrollTo = line => { };
        public Func<Color> Back = () => Palette.Field;      // the colour behind the scrollbar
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
            e.Graphics.Clear(Back());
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
        public bool Header;             // a section heading: title, then an optional hint
        public Row(params string[] cells) { Cells = cells; }
        public string Text { get { return Cells[0]; } }
        public bool Checked
        {
            get { return ticked; }
            set { if (Header || ticked == value) return; ticked = value; if (Owner != null) Owner.Changed(this); }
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
            int top = i > 0 && Rows[i - 1].Header ? i - 1 : i;          // keep its heading in view too
            if (i >= 0 && top < First) ScrollTo(top); else if (i >= First + Shown) ScrollTo(i - Shown + 1);
            Invalidate();
        }

        int RowAt(int y) { if (y < Top0) return -1; int i = First + (y - Top0) / RowHeight; return i < Rows.Count && i < First + Shown ? i : -1; }
        bool OnBox(int x) { return x < Padding.Left + Draw.Px(34); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            int i = RowAt(e.Y);
            if (i < 0 || e.Button != MouseButtons.Left || Rows[i].Header) return;
            Selected = Rows[i];
            if (OnBox(e.X)) Rows[i].Checked = !Rows[i].Checked;
            else if (e.Clicks == 2) Rows[i].Checked = !Rows[i].Checked;
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int i = RowAt(e.Y); if (i >= 0 && Rows[i].Header) i = -1; if (i != hover) { hover = i; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseWheel(MouseEventArgs e) { bar.Wheel(this, e); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); if (Selected == null) Selected = Rows.Skip(First).FirstOrDefault(r => !r.Header); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override bool IsInputKey(Keys key) { return key == Keys.Up || key == Keys.Down || key == Keys.Space || base.IsInputKey(key); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            List<Row> items = Rows.Where(r => !r.Header).ToList();
            if (items.Count == 0) return;
            int i = Math.Max(0, items.IndexOf(Selected));
            if (e.KeyCode == Keys.Up) Select(items[Math.Max(0, i - 1)]);
            else if (e.KeyCode == Keys.Down) Select(items[Math.Min(items.Count - 1, i + 1)]);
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
                if (row.Header)
                {
                    using (var bold = new Font(Font, FontStyle.Bold))
                    {
                        int w = TextRenderer.MeasureText(row.Text, bold).Width;
                        Draw.Text(g, row.Text, bold, new Rectangle(left + Draw.Px(8), y, w + 4, RowHeight), Palette.Heading);
                        if (row.Cells.Length > 1)
                            using (var small = new Font(Font.FontFamily, Font.Size - 1f))
                                Draw.Text(g, row.Cells[1], small, new Rectangle(left + w + Draw.Px(20), y, Math.Max(0, width - w - Draw.Px(24)), RowHeight), Palette.Muted);
                    }
                    using (var pen = new Pen(Palette.Line)) g.DrawLine(pen, left, y + RowHeight - 1, left + width, y + RowHeight - 1);
                    continue;
                }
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

    // A rounded card holding other controls, one under another.
    public class CardPanel : TableLayoutPanel
    {
        public CardPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            ColumnCount = 1; AutoSize = true; Dock = DockStyle.Fill; Tag = "card";
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Padding = new Padding(9, 5, 9, 5); Margin = new Padding(3, 0, 5, 6);
        }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Draw.Behind(this));
            Draw.Box(e.Graphics, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Draw.Px(10), Palette.Soft, Palette.Line);
        }
    }

    // A row of choices where exactly one is selected. Click, or use the arrow keys.
    public class Segmented : Control
    {
        readonly string[] options;
        int index;
        public event Action<int> Picked;        // only raised when the person chooses

        public Segmented(params string[] choices)
        {
            options = choices;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true; Height = 32; Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.Grouping;
        }

        public int Index { get { return index; } set { index = Math.Max(0, Math.Min(value, options.Length - 1)); Invalidate(); } }

        public void Pick(int choice)
        {
            if (choice < 0 || choice >= options.Length || choice == index) return;
            Index = choice;
            if (Picked != null) Picked(choice);
        }

        // Equal shares of the spare room, so a longer label gets a wider segment.
        int[] Edges()
        {
            var text = options.Select(o => TextRenderer.MeasureText(o, Font).Width).ToArray();
            int spare = Width - text.Sum();
            var edges = new int[options.Length + 1];
            for (int i = 0, sum = 0; i < options.Length; i++)
            {
                sum += text[i];
                edges[i + 1] = i == options.Length - 1 ? Width : Math.Max(0, Math.Min(Width, sum + spare * (i + 1) / options.Length));
            }
            return edges;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); Focus();
            if (e.Button != MouseButtons.Left) return;
            int[] edges = Edges();
            for (int i = 0; i < options.Length; i++) if (e.X >= edges[i] && e.X < edges[i + 1]) { Pick(i); return; }
        }
        protected override bool IsInputKey(Keys key) { return key == Keys.Left || key == Keys.Right || base.IsInputKey(key); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Left) Pick(index - 1); else if (e.KeyCode == Keys.Right) Pick(index + 1); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Draw.Behind(this));
            Draw.Box(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Draw.Px(9), Palette.Field, Focused && ShowFocusCues ? Palette.Hover : Palette.Line);
            int[] edges = Edges();
            for (int i = 0; i < options.Length; i++)
            {
                var part = new Rectangle(edges[i], 0, edges[i + 1] - edges[i], Height);
                if (i == index) Draw.Box(g, Rectangle.Inflate(part, -Draw.Px(3), -Draw.Px(3)), Draw.Px(7), Palette.Accent, null);
                Draw.Text(g, options[i], Font, part, i == index ? Color.White : Palette.Text, TextFormatFlags.HorizontalCenter);
            }
        }
    }

    // Shows a folder path, shortened in the middle if it is too long.
    public class PathBox : Control
    {
        public PathBox() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); SetStyle(ControlStyles.Selectable, false); Height = 28; }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); AccessibleName = Text; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Draw.Behind(this));
            Draw.Box(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Draw.Px(7), Palette.Field, Palette.Line);
            using (var mono = new Font("Consolas", 9f))
                TextRenderer.DrawText(g, Text, mono, new Rectangle(Draw.Px(8), 0, Width - Draw.Px(16), Height), Palette.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.PathEllipsis | TextFormatFlags.NoPrefix);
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
