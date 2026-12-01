// A log box with its own slim scrollbar. Text can still be selected and copied.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GamingToolkit
{
    public static class ScrollMath
    {
        // Size and position of the handle along a track, in pixels.
        public static void Thumb(int track, int total, int visible, int first, int minimum, out int length, out int top)
        {
            if (total <= visible || track <= 0) { length = 0; top = 0; return; }
            length = Math.Min(track, Math.Max(minimum, (int)((long)track * visible / total)));
            int max = total - visible;
            top = (int)Math.Round((double)(track - length) * Math.Max(0, Math.Min(first, max)) / max);
        }

        // The first line to show when the handle has been dragged to "top".
        public static int FirstLine(int track, int length, int top, int total, int visible)
        {
            int max = Math.Max(0, total - visible), room = track - length;
            if (room <= 0) return 0;
            return Math.Max(0, Math.Min(max, (int)Math.Round((double)top * max / room)));
        }
    }

    public class LogView : Panel
    {
        private const int LineScroll = 0xB6, LineCount = 0xBA, FirstVisible = 0xCE;
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
        private static readonly bool Native = Environment.OSVersion.Platform == PlatformID.Win32NT;

        public readonly TextBox Box = new TextBox { Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.None, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f) };
        private readonly ScrollThumb bar = new ScrollThumb();
        private readonly Timer watch = new Timer { Interval = 80 };
        private int fallbackFirst, lastTotal = -1, lastVisible = -1, lastFirst = -1;

        public LogView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Fill;
            Padding = new Padding(10, 7, 5, 7);
            bar.Total = () => TotalLines; bar.Shown = () => VisibleLines; bar.First = () => FirstShown; bar.ScrollTo = ScrollTo;
            Controls.Add(Box);
            Controls.Add(bar);
            Box.MouseWheel += bar.Wheel;
            // New text and resizing are reported as they happen. Keys and text selection are not,
            // so the position is watched only while the box is being used (never while minimised).
            watch.Tick += (s, e) => Sync();
            Box.GotFocus += (s, e) => watch.Start();
            Box.LostFocus += (s, e) => { watch.Stop(); Sync(); };
            Box.TextChanged += (s, e) => Sync();
            Box.SizeChanged += (s, e) => Sync();
            Box.MouseWheel += (s, e) => Sync();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            lastTotal = -1;
            Sync();
        }

        public bool Watching { get { return watch.Enabled; } }

        protected override void Dispose(bool disposing) { if (disposing) watch.Dispose(); base.Dispose(disposing); }

        public void ApplyColors()
        {
            Box.BackColor = Palette.Field; Box.ForeColor = Palette.Text;
            Invalidate(true);
        }

        // ---- Text

        public void AddLine(string text)
        {
            Box.AppendText(text + Environment.NewLine);
            ScrollTo(int.MaxValue);
        }

        public void Clear() { Box.Clear(); fallbackFirst = 0; }

        public void SetLines(string[] lines)
        {
            Box.Lines = lines;
            Box.Select(0, 0);
            ScrollTo(0);
        }

        // ---- Scrolling

        public int TotalLines { get { return Native && Box.IsHandleCreated ? (int)SendMessage(Box.Handle, LineCount, IntPtr.Zero, IntPtr.Zero) : Box.Lines.Length; } }
        public int FirstShown { get { return Native && Box.IsHandleCreated ? (int)SendMessage(Box.Handle, FirstVisible, IntPtr.Zero, IntPtr.Zero) : fallbackFirst; } }
        public int VisibleLines { get { return Math.Max(1, Box.ClientSize.Height / Math.Max(1, TextRenderer.MeasureText("Ag", Box.Font).Height)); } }

        public void ScrollTo(int line)
        {
            int total = TotalLines;
            line = Math.Max(0, Math.Min(line, total - VisibleLines));
            if (Native && Box.IsHandleCreated) SendMessage(Box.Handle, LineScroll, IntPtr.Zero, (IntPtr)(line - FirstShown));
            else
            {
                // Used only when testing away from Windows.
                fallbackFirst = line;
                string[] lines = Box.Lines;
                int index = 0, target = Math.Min(lines.Length - 1, line > 0 ? line + VisibleLines - 1 : 0);
                for (int i = 0; i < target; i++) index += lines[i].Length + Environment.NewLine.Length;
                Box.Select(Math.Min(index, Box.TextLength), 0);
                Box.ScrollToCaret();
            }
            Sync();
        }

        private void Sync()
        {
            if (!Box.IsHandleCreated || !Visible) return;
            int total = TotalLines, visible = VisibleLines, first = FirstShown;
            if (total == lastTotal && visible == lastVisible && first == lastFirst) return;
            lastTotal = total; lastVisible = visible; lastFirst = first;
            bar.Invalidate();
        }

        // ---- Drawing

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Draw.Behind(this));
            Draw.Box(e.Graphics, new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Draw.Px(10), Palette.Field, Palette.Line);
        }
    }
}
