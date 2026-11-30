// Scrolling areas and lists that use the app's own scrollbar.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace GamingToolkit
{
    // Something whose height depends on how wide it is.
    public interface IFitsWidth { int HeightFor(int width); }

    // Shows one control, and scrolls it with the app's scrollbar if it is too tall to fit.
    public class ScrollArea : Panel
    {
        public readonly Control Content;
        public readonly ScrollThumb Bar = new ScrollThumb();
        public event Action<int> WidthChanged;      // the width left for the content
        int offset, height;
        bool fitting;

        public ScrollArea(Control content)
        {
            Content = content;
            Dock = DockStyle.Fill; Margin = Padding.Empty;
            content.Dock = DockStyle.None; content.AutoSize = false;
            Bar.Dock = DockStyle.None; Bar.Visible = false;
            Bar.Back = () => BackColor;
            Bar.Total = () => (height + Step - 1) / Step;
            Bar.Shown = () => Math.Max(1, ClientSize.Height / Step);
            Bar.First = () => offset >= Most ? Math.Max(0, Bar.Total() - Bar.Shown()) : offset / Step;
            Bar.ScrollTo = line => Offset = line >= Bar.Total() - Bar.Shown() ? Most : line * Step;
            Controls.Add(content);
            Controls.Add(Bar);
            Follow(content);
        }

        static int Step { get { return Draw.Px(14); } }
        int Most { get { return Math.Max(0, height - ClientSize.Height); } }

        // How far down the content has been scrolled, in pixels.
        public int Offset
        {
            get { return offset; }
            set { offset = Math.Max(0, Math.Min(value, Most)); Content.Top = -offset; Bar.Invalidate(); }
        }

        int Measure(int width)
        {
            var fits = Content as IFitsWidth;
            return fits != null ? fits.HeightFor(width) : Content.GetPreferredSize(new Size(width, 0)).Height;
        }

        // Sizes the content to the space available. Called again whenever either changes.
        public void Fit()
        {
            if (fitting || ClientSize.Width <= 0) return;
            fitting = true;
            try
            {
                int width = ClientSize.Width;
                height = Measure(width);
                bool needed = height > ClientSize.Height;
                if (needed) { width = Math.Max(1, width - Bar.Width); height = Measure(width); }
                if (WidthChanged != null) WidthChanged(width);
                offset = Math.Max(0, Math.Min(offset, Most));
                Content.SetBounds(0, -offset, width, Math.Max(1, height));      // never zero: an empty view must be able to grow again
                Bar.SetBounds(ClientSize.Width - Bar.Width, 0, Bar.Width, ClientSize.Height);
                Bar.Visible = needed;
                Bar.Invalidate();
            }
            finally { fitting = false; }
        }

        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); Fit(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Fit(); }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) Fit(); }
        // Turning the wheel over anything inside arrives here.
        protected override void OnMouseWheel(MouseEventArgs e) { if (height > ClientSize.Height) Bar.Wheel(this, e); else base.OnMouseWheel(e); }

        // Keeps whatever the keyboard has moved to in view.
        void Follow(Control control)
        {
            control.Enter += (s, e) => { if (MouseButtons == MouseButtons.None) BringIntoView((Control)s); };
            control.ControlAdded += (s, e) => Follow(e.Control);
            foreach (Control child in control.Controls) Follow(child);
        }

        public void BringIntoView(Control control)
        {
            int top = 0;
            for (Control c = control; c != null && c != Content; c = c.Parent) top += c.Top;
            if (top < offset) Offset = top;
            else if (top + control.Height > offset + ClientSize.Height) Offset = Math.Min(top, top + control.Height - ClientSize.Height);
        }
    }

    // Controls placed one under another, each as wide as the panel.
    public class StackPanel : Panel, IFitsWidth
    {
        public StackPanel() { Margin = Padding.Empty; }

        public int HeightFor(int width) { return Arrange(width, false); }

        int Arrange(int width, bool move)
        {
            int y = 0;
            foreach (Control c in Controls)
            {
                var fits = c as IFitsWidth;
                int h = fits != null ? fits.HeightFor(width) : c.Height;
                if (move) c.SetBounds(0, y, width, h);
                y += h + Draw.Px(8);
            }
            return Math.Max(0, y - Draw.Px(8));
        }

        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); Arrange(Width, true); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Arrange(Width, true); }

        // Replaces everything shown.
        public void Show(IEnumerable<Control> items)
        {
            var old = Controls.Cast<Control>().ToList();
            SuspendLayout();
            Controls.Clear();
            Controls.AddRange(items.ToArray());
            ResumeLayout();
            foreach (Control c in old.Where(c => !Controls.Contains(c))) c.Dispose();
            var area = Parent as ScrollArea;
            if (area != null) area.Fit();
            Arrange(Width, true);
        }
    }

    // A plain list to pick one item from. Arrows, typing a first letter and double-click work.
    public class PickList : Control
    {
        public readonly List<object> Items = new List<object>();
        public event Action Accepted;
        readonly ScrollThumb bar = new ScrollThumb();
        int first, selected = -1, hover = -1;

        public PickList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true; AccessibleRole = AccessibleRole.List;
            Padding = new Padding(5, 5, 3, 5);
            bar.Dock = DockStyle.None;
            bar.Total = () => Items.Count; bar.Shown = () => Shown; bar.First = () => First; bar.ScrollTo = ScrollTo;
            Controls.Add(bar);
        }

        int RowHeight { get { return Draw.Px(28); } }
        public int Shown { get { return Math.Max(1, (Height - Padding.Vertical) / RowHeight); } }
        public int First { get { return Math.Max(0, Math.Min(first, Items.Count - Shown)); } }
        public void ScrollTo(int row) { first = Math.Max(0, Math.Min(row, Items.Count - Shown)); Invalidate(true); }
        public object SelectedItem { get { return selected < 0 || selected >= Items.Count ? null : Items[selected]; } }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (Items.Count == 0) return;
                selected = Math.Max(0, Math.Min(value, Items.Count - 1));
                if (selected < First) first = selected; else if (selected >= First + Shown) first = selected - Shown + 1;
                AccessibleName = Items[selected].ToString();
                Invalidate(true);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            bar.SetBounds(Width - Padding.Right - bar.Width, Padding.Top, bar.Width, Math.Max(0, Height - Padding.Vertical));
        }
        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); OnResize(e); }

        int RowAt(int y)
        {
            if (y < Padding.Top) return -1;
            int row = First + (y - Padding.Top) / RowHeight;
            return row < Items.Count && row < First + Shown ? row : -1;
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); int row = RowAt(e.Y); if (e.Button == MouseButtons.Left && row >= 0) SelectedIndex = row; }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); if (e.Button == MouseButtons.Left && RowAt(e.Y) >= 0 && Accepted != null) Accepted(); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int row = RowAt(e.Y); if (row != hover) { hover = row; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { bar.Wheel(this, e); }
        protected override bool IsInputKey(Keys key) { return key == Keys.Up || key == Keys.Down || key == Keys.PageUp || key == Keys.PageDown || key == Keys.Home || key == Keys.End || base.IsInputKey(key); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Up: SelectedIndex = selected - 1; break;
                case Keys.Down: SelectedIndex = selected + 1; break;
                case Keys.PageUp: SelectedIndex = selected - Shown; break;
                case Keys.PageDown: SelectedIndex = selected + Shown; break;
                case Keys.Home: SelectedIndex = 0; break;
                case Keys.End: SelectedIndex = Items.Count - 1; break;
                default: return;
            }
            e.Handled = true;
        }

        // Jumps to the next item starting with the letter typed.
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!char.IsLetterOrDigit(e.KeyChar)) return;
            for (int n = 1; n <= Items.Count; n++)
            {
                int i = (Math.Max(-1, selected) + n) % Items.Count;
                if (Items[i].ToString().StartsWith(e.KeyChar.ToString(), StringComparison.CurrentCultureIgnoreCase)) { SelectedIndex = i; break; }
            }
            e.Handled = true;
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Draw.Behind(this));
            Draw.Box(g, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Draw.Px(10), Palette.Field, Focused ? Palette.Hover : Palette.Line);
            int right = Width - Padding.Right - (Items.Count > Shown ? bar.Width : 0);
            for (int i = First; i < Math.Min(Items.Count, First + Shown); i++)
            {
                var area = new Rectangle(Padding.Left, Padding.Top + (i - First) * RowHeight, right - Padding.Left, RowHeight);
                if (i == selected || i == hover) Draw.Box(g, new RectangleF(area.X, area.Y + 1, area.Width - 1, area.Height - 2), Draw.Px(7), i == selected ? Palette.Accent : Palette.Track, null);
                Draw.Text(g, Items[i].ToString(), Font, Rectangle.Inflate(area, -Draw.Px(8), 0), i == selected ? Color.White : Palette.Text);
            }
        }
    }
}
