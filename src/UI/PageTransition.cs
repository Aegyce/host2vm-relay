using System.Runtime.InteropServices;

namespace Host2VMRelay;

// Covers the complete right pane, including the title, tables and action bars.
// The real destination owns focus and geometry throughout the transition.
internal sealed class PageTransition : Control, IMessageFilter
{
    private readonly Control pane;
    private BufferedGraphics? previous, destination;
    private int travel;
    internal float Progress { get; private set; }
    internal bool Active => previous != null;
    internal event Action? Presented;

    internal PageTransition(Control pane)
    {
        this.pane = pane;
        SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        SetStyle(ControlStyles.Selectable, false);
        Visible = TabStop = false;
        AccessibleRole = AccessibleRole.None;
        pane.SizeChanged += (_, _) => Clear();
    }

    internal void Hold(int distance)
    {
        if (!pane.Visible || !pane.IsHandleCreated || pane.Width <= 0 || pane.Height <= 0 ||
            (long)pane.Width * pane.Height > 8 * 1024 * 1024) { Clear(); return; }
        try
        {
            if (previous == null)
            {
                Bounds = pane.Bounds;
                using var source = pane.CreateGraphics();
                previous = BufferedGraphicsManager.Current.Allocate(source, pane.ClientRectangle);
                bool ok;
                using (var dc = new DeviceContext(previous.Graphics))
                using (var window = new DeviceContext(source))
                {
                    bool print = !BitBlt(dc.Handle, 0, 0, Width, Height, window.Handle, 0, 0, Copy) ||
                        GetPixel(dc.Handle, 2, 2) != ColorTranslator.ToWin32(pane.BackColor);
                    ok = !print || PrintWindow(pane.Handle, dc.Handle, 1);
                }
                if (!ok) { Clear(); return; }
                Application.AddMessageFilter(this);
            }
            else if (Progress > 0 && destination != null)
            {
                // Resume from what was on screen at the next click.
                using var source = CreateGraphics();
                bool ok;
                using (var dc = new DeviceContext(previous.Graphics))
                using (var window = new DeviceContext(source))
                    ok = BitBlt(dc.Handle, 0, 0, Width, Height, window.Handle, 0, 0, Copy);
                if (!ok) { Clear(); return; }
            }
            travel = Math.Clamp(distance, -pane.Padding.Bottom, pane.Padding.Top);
            Progress = 0;
            BringToFront();
            Show();
            Invalidate();
        }
        catch (Exception ex) when (ex is OutOfMemoryException or ExternalException or ArgumentException)
        {
            Clear();
        }
    }

    internal void Prepare()
    {
        if (!Active) return;
        try
        {
            using var source = pane.CreateGraphics();
            destination ??= BufferedGraphicsManager.Current.Allocate(source, pane.ClientRectangle);
            destination.Graphics.Clear(pane.BackColor);
            bool captured;
            using (var dc = new DeviceContext(destination.Graphics))
                captured = PrintWindow(pane.Handle, dc.Handle, 1);
            if (!captured) Clear();
        }
        catch (Exception ex) when (ex is OutOfMemoryException or ExternalException or ArgumentException)
        {
            Clear();
        }
    }

    internal void Advance(float progress)
    {
        if (previous == null) return;
        if (progress == Progress) return;
        Progress = progress;
        Invalidate();
    }

    internal void Composite(Graphics graphics)
    {
        if (previous == null) return;
        using var target = new DeviceContext(graphics);
        using var old = new DeviceContext(previous.Graphics);
        if (destination == null || Progress == 0)
        {
            BitBlt(target.Handle, 0, 0, Width, Height, old.Handle, 0, 0, Copy);
            return;
        }
        using var next = new DeviceContext(destination.Graphics);
        // The incoming page moves as a unit, with a short ease-out. Keep the
        // reveal inside the existing padding, with no uncovered edge pixels.
        int y = (int)MathF.Round(travel * (1 - Progress) * (1 - Progress));
        BitBlt(target.Handle, 0, y, Width, Height, next.Handle, 0, 0, Copy);
        if (y != 0)
        {
            int edge = y > 0 ? 0 : Height + y;
            BitBlt(target.Handle, 0, edge, Width, Math.Abs(y), next.Handle, 0, edge, Copy);
        }
        // A slight stagger limits the time both pages' text occupies the
        // same line. One clock drives all bands, with no per-control layout.
        if (Progress >= .72f) return;
        int step = Math.Max(1, Height / 96);
        for (int top = 0; top < Height; top += step)
        {
            int height = Math.Min(step, Height - top);
            float rank = (top + .5f * height) / Height;
            float phase = Math.Clamp((Progress - .30f * rank) / .42f, 0, 1);
            uint alpha = (uint)MathF.Round(255 * (1 - phase * phase * (3 - 2 * phase)));
            if (alpha == 0) continue;
            if (alpha == 255)
            {
                BitBlt(target.Handle, 0, top, Width, Height - top, old.Handle, 0, top, Copy);
                break;
            }
            AlphaBlend(target.Handle, 0, top, Width, height, old.Handle, 0, top, Width, height, alpha << 16);
        }
    }

    internal void Clear()
    {
        if (!Active) return;
        Application.RemoveMessageFilter(this);
        Hide();
        previous?.Dispose();
        destination?.Dispose();
        previous = destination = null;
        Progress = 1;
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg is >= 0x100 and <= 0x109 or >= 0x201 and <= 0x20E &&
            Control.FromChildHandle(m.HWnd) is { } target && (target == this || target == pane || pane.Contains(target)))
            Clear();
        return false;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84) { m.Result = -1; return; } // HTTRANSPARENT
        base.WndProc(ref m);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Composite(e.Graphics);
        Presented?.Invoke();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Clear();
        base.Dispose(disposing);
    }

    private readonly struct DeviceContext(Graphics graphics) : IDisposable
    {
        internal nint Handle { get; } = graphics.GetHdc();
        public void Dispose() => graphics.ReleaseHdc(Handle);
    }

    private const int Copy = 0x00CC0020;
    [DllImport("gdi32.dll")] private static extern int GetPixel(nint dc, int x, int y);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint destination, int x, int y, int width, int height,
        nint source, int sx, int sy, uint flags);
    [DllImport("msimg32.dll")] private static extern bool AlphaBlend(nint destination, int x, int y, int width, int height,
        nint source, int sx, int sy, int sw, int sh, uint blend);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
}
