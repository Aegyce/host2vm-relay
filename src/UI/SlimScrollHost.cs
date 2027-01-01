using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace Host2VMRelay;

/// <summary>
/// Clip the standard non-client bars but keep the native viewport in charge of
/// scrolling, caret visibility and focus. Only the thin margins are owner drawn.
/// </summary>
internal sealed partial class SlimScrollHost : Panel
{
    private readonly Control view;
    private readonly Panel clip = new() { Margin = Padding.Empty, TabStop = false };
    private readonly System.Windows.Forms.Timer idle = new() { Interval = 1100 };
    private readonly bool editor;
    private bool sizing, showing, forwardingWheel, pendingFit;
    private Axis hover, drag;
    private int grab;
    private int opacity;
    private enum Axis { None, Vertical, Horizontal }

    public SlimScrollHost(Control view)
    {
        this.view = view;
        editor = view is TextBox;
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        BackColor = view.BackColor;
        DoubleBuffered = true;
        TabStop = false;
        Controls.Add(clip);
        view.Dock = DockStyle.None;
        clip.Controls.Add(view);
        view.ClientSizeChanged += (_, _) => FitView();
        view.HandleCreated += (_, _) => FitView();
        if (view is RecordList list) list.Scrolled += (_, _) => Reveal();
        if (view is ScrollEditor text) text.Scrolled += (_, _) => Reveal();
        if (view is ScrollableControl panel)
        {
            panel.Layout += (_, _) => { InvalidateBars(); QueueFit(); };
            panel.Scroll += (_, _) => Reveal();
            panel.MouseWheel += (_, _) => Reveal();
        }
        idle.Tick += (_, _) =>
        {
            opacity = PageMotion.AnimationAllowed ? Math.Max(0, opacity - 24) : 0;
            if (opacity == 0) { idle.Stop(); showing = false; }
            else idle.Interval = 20;
            InvalidateBars();
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) idle.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        FitView();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
        {
            idle.Stop();
            showing = false;
            hover = drag = Axis.None;
        }
        else FitView();
    }

    private int Gutter => Math.Max(8, UiTheme.Px(this, 15));

    // Native scrollbar changes can finish after the client-size callback.
    // Reconcile once after the layout pass, including when a filter changes
    // the number of rows without resizing the host.
    internal void QueueFit()
    {
        if (pendingFit || !Visible || !IsHandleCreated || sizing || IsDisposed || Disposing) return;
        pendingFit = true;
        BeginInvoke(() =>
        {
            pendingFit = false;
            if (!IsDisposed && Visible && view.ClientSize != clip.Size) FitView();
        });
    }

    private void FitView()
    {
        if (sizing || view is null || IsDisposed || Disposing || view.IsDisposed) return;
        sizing = true;
        try
        {
            int gutter = SystemInformation.HighContrast ? 0 : Gutter;
            clip.Size = new Size(Math.Max(1, Width - gutter), Math.Max(1, Height - (editor ? gutter : 0)));
            if (gutter == 0) view.Size = clip.Size;
            else
            {
                // A resize can introduce/remove the native vertical bar. Recheck
                // its actual width after layout instead of assuming a system DPI.
                for (int i = 0; i < 4 && view.ClientSize != clip.Size; i++)
                    view.Size = clip.Size + (view.Size - view.ClientSize);
            }
            InvalidateBars();
        }
        finally { sizing = false; }
    }

    // A thumb changing opacity should not allocate a viewport-sized back buffer.
    private void InvalidateBars()
    {
        if (clip.Right < Width) Invalidate(new Rectangle(clip.Right, 0, Width - clip.Right, Height));
        if (editor && clip.Bottom < Height) Invalidate(new Rectangle(0, clip.Bottom, Width, Height - clip.Bottom));
    }

    private void Reveal()
    {
        if (!Visible || IsDisposed || Disposing || SystemInformation.HighContrast) return;
        showing = true;
        opacity = 172;
        idle.Stop();
        idle.Interval = 1000;
        idle.Start();
        InvalidateBars();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScrollInfo
    {
        public int Size, Mask, Min, Max, Page, Position, Track;
        public readonly int Range => Page <= 0 ? 0 : Math.Max(0, Max - Min + 1 - Page);
    }
    [DllImport("user32.dll")]
    private static extern bool GetScrollInfo(IntPtr hwnd, int bar, ref ScrollInfo info);
    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    private ScrollInfo Read(Axis axis)
    {
        if (!view.IsHandleCreated || axis == Axis.None || SystemInformation.HighContrast) return default;
        if (view is RecordList list)
            return new ScrollInfo { Page = Math.Max(1, list.ClientSize.Height / list.ItemHeight), Max = list.Items.Count - 1, Position = list.TopIndex };
        if (view is ScrollableControl panel)
        {
            if (axis != Axis.Vertical || !panel.VerticalScroll.Visible) return default;
            return new ScrollInfo { Page = panel.ClientSize.Height, Max = panel.DisplayRectangle.Height - 1,
                Position = -panel.AutoScrollPosition.Y };
        }
        var info = new ScrollInfo { Size = Marshal.SizeOf<ScrollInfo>(), Mask = 7 };
        return GetScrollInfo(view.Handle, axis == Axis.Vertical ? 1 : 0, ref info) ? info : default;
    }

    private (int start, int length, int travel) Thumb(Axis axis, ScrollInfo info)
    {
        int extent = axis == Axis.Vertical ? clip.Height : clip.Width;
        int length = Math.Min(extent, Math.Max(UiTheme.Px(this, 30),
            (int)Math.Round(extent * (double)info.Page / Math.Max(1, info.Page + info.Range))));
        int travel = extent - length;
        return ((int)Math.Round(travel * (double)info.Position / Math.Max(1, info.Range)), length, travel);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Draw(Axis.Vertical);
        if (editor) Draw(Axis.Horizontal);
        void Draw(Axis axis)
        {
            bool hot = hover == axis || drag == axis;
            if (!showing && !hot) return;
            var info = Read(axis);
            if (info.Range == 0) return;
            var (start, length, _) = Thumb(axis, info);
            int width = Math.Max(2, (int)Math.Round(Gutter * (hot ? .5 : 1.0 / 6)));
            int inset = (Gutter - width) / 2;
            var rect = axis == Axis.Vertical ? new Rectangle(clip.Right + inset, start, width, length)
                : new Rectangle(start, clip.Bottom + inset, length, width);
            using var shape = UiTheme.Round(rect, width / 2F);
            var color = drag == axis ? UiTheme.Accent : UiTheme.Muted;
            using var brush = new SolidBrush(Color.FromArgb(hot ? 255 : opacity, color));
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.FillPath(brush, shape);
        }
    }

    private Axis Hit(Point p) => p.X >= clip.Right && p.Y < clip.Bottom ? Axis.Vertical :
        editor && p.Y >= clip.Bottom && p.X < clip.Right ? Axis.Horizontal : Axis.None;

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hover = Axis.None;
        InvalidateBars();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var axis = Hit(e.Location);
        var info = Read(axis);
        if (info.Range == 0) return;
        var (start, length, _) = Thumb(axis, info);
        int offset = (axis == Axis.Vertical ? e.Y : e.X) - start;
        if (offset < 0 || offset >= length)
            MoveTo(axis, info, info.Position + (offset < 0 ? -info.Page : info.Page));
        else
        {
            grab = offset;
            drag = axis;
            Capture = true;
            Reveal();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = Hit(e.Location);
        if (hover != hit) { hover = hit; InvalidateBars(); }
        if (drag == Axis.None) return;
        var info = Read(drag);
        int travel = Thumb(drag, info).travel;
        if (travel == 0) return;
        int start = (drag == Axis.Vertical ? e.Y : e.X) - grab;
        MoveTo(drag, info, (int)Math.Round(Math.Clamp(start, 0, travel) * (double)info.Range / travel));
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) { drag = Axis.None; InvalidateBars(); }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (forwardingWheel || !view.IsHandleCreated) return;
        forwardingWheel = true;
        try { SendMessageW(view.Handle, 0x020A /* WM_MOUSEWHEEL */, e.Delta << 16, 0); }
        finally { forwardingWheel = false; }
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
    }

    private void MoveTo(Axis axis, ScrollInfo info, int target)
    {
        target = Math.Clamp(target, 0, info.Range);
        if (view is RecordList list) list.ScrollTo(target);
        else if (view is ScrollableControl panel) panel.AutoScrollPosition = new Point(0, target);
        else if (axis == Axis.Vertical)
            SendMessageW(view.Handle, 0x00B6 /* EM_LINESCROLL */, 0, target - info.Position);
        else
            SendMessageW(view.Handle, 0x0114 /* WM_HSCROLL */, (target << 16) | 4 /* SB_THUMBPOSITION */, 0);
        Reveal();
    }
}

internal sealed class ScrollEditor : TextBox
{
    public event EventHandler? Scrolled;
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        // Native keyboard, caret and wheel scrolling can all move the viewport.
        if (m.Msg is 0x0114 or 0x0115 or 0x020A or 0x0101 or 0x00B7)
            Scrolled?.Invoke(this, EventArgs.Empty);
    }
}
