using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Host2VMRelay;

// Animate only painted details. Editors, rows and hit targets stay in place.
// The timer runs for six intervals and never queues catch-up paints.
internal sealed class PageMotion : IDisposable
{
    // Two Windows timer ticks at the common 15.6 ms resolution. Keep a single
    // periodic timer instead of repeatedly arming one-shot timers.
    internal const int FrameMs = 31;
    internal const int DurationMs = FrameMs * 6;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = FrameMs };
    private readonly Stopwatch clock = new();
    private readonly List<(PageHeading Heading, int Distance, int Delay)> headings = new();
    private NavigationButton? selected;
    private int direction;
    internal Action<float>? Detail { get; set; }
    internal bool IsRunning => selected != null;

    internal static bool AnimationAllowed => !SystemInformation.HighContrast &&
        SystemParametersInfo(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, out bool enabled, 0) && enabled;

    public PageMotion() => timer.Tick += (_, _) =>
    {
        double ms = clock.Elapsed.TotalMilliseconds;
        if (ms >= DurationMs - 5) { Stop(); return; }
        Draw(ms);
    };

    internal void Add(PageHeading heading, int distance, int delay = 0)
    {
        // Wrapped and tightly fitted headings stay still throughout.
        int pixels = UiTheme.Px(heading, distance);
        if (heading.Width >= heading.GetPreferredSize(Size.Empty).Width + pixels)
            headings.Add((heading, pixels, delay));
    }

    internal void Start(NavigationButton button, int sign)
    {
        selected = button;
        direction = sign;
        Draw(0);
        clock.Restart();
        timer.Start();
    }

    private void Draw(double ms)
    {
        static float Remaining(double t) => (float)Math.Pow(1 - Math.Clamp(t, 0, 1), 1.5);
        float remaining = Remaining(ms / DurationMs);
        selected!.Entrance = direction * remaining;
        Detail?.Invoke(remaining);
        foreach (var (heading, distance, delay) in headings)
            heading.Offset = (int)Math.Ceiling(distance * Remaining((ms - delay) / (DurationMs - delay)));
    }

    internal void Stop()
    {
        if (selected == null) return;
        timer.Stop();
        clock.Reset();
        Draw(DurationMs);
        Detail = null;
        selected = null;
        headings.Clear();
    }

    public void Dispose() { Stop(); timer.Dispose(); }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter,
        [MarshalAs(UnmanagedType.Bool)] out bool value, uint flags);
}

// Shift the text inside its existing bounds, never the layout or a native HWND.
internal sealed class PageHeading : Label
{
    private int offset;
    internal int Offset
    {
        get => offset;
        set { if (offset != value) { offset = value; Invalidate(); } }
    }

    internal event Action? Painted;
    protected override void OnPaint(PaintEventArgs e)
    {
        if (offset == 0 || Width <= offset)
            base.OnPaint(e);
        else
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(offset, 0, Width - offset, Height),
                ForeColor, TextFormatFlags.HidePrefix | TextFormatFlags.TextBoxControl);
        Painted?.Invoke();
    }
}
