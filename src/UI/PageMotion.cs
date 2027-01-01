using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Host2VMRelay;

internal sealed class PageMotion : IDisposable
{
    private const int DurationMs = 220;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 15 };
    private readonly Stopwatch clock = new();
    private int generation;
    internal PageTransition? Layer { get; set; }
    private readonly List<(NavigationButton Button, float From, float To)> highlights = new();
    internal bool IsRunning => timer.Enabled;

    internal static bool AnimationAllowed => !SystemInformation.HighContrast &&
        SystemParametersInfo(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, out bool enabled, 0) && enabled;

    public PageMotion() => timer.Tick += (_, _) =>
    {
        if (!clock.IsRunning) return;
        double ms = clock.Elapsed.TotalMilliseconds;
        if (ms >= DurationMs) Stop();
        else Draw(ms);
    };

    internal void Start(List<NavigationButton> buttons)
    {
        foreach (var button in buttons)
        {
            float target = button.Selected ? 1 : 0;
            if (button.Highlight != target) highlights.Add((button, button.Highlight, target));
        }
        Draw(0);
        timer.Start();
        if (Layer?.Active != true) { clock.Start(); return; }
        // Paint the newly arranged pane once after navigation unwinds.
        // Ignore requests superseded by a faster click or a resize.
        int id = ++generation;
        Layer.BeginInvoke(() =>
        {
            if (!IsRunning || id != generation) return;
            Layer.Prepare();
            if (IsRunning && id == generation) clock.Start();
        });
    }

    private void Draw(double ms)
    {
        static float Ease(double t)
        {
            float x = (float)Math.Clamp(t, 0, 1);
            return x * x * (3 - 2 * x);
        }
        float progress = Ease(ms / DurationMs);
        foreach (var (button, from, to) in highlights)
            button.Highlight = from + (to - from) * progress;
        Layer?.Advance((float)(ms / DurationMs));
    }

    internal void Stop(bool settle = true)
    {
        if (settle) Layer?.Clear();
        if (!IsRunning) return;
        generation++;
        timer.Stop();
        clock.Reset();
        // A new selection starts at the colours that were actually visible.
        if (settle) Draw(DurationMs);
        highlights.Clear();
    }

    public void Dispose() { Stop(); timer.Dispose(); }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter,
        [MarshalAs(UnmanagedType.Bool)] out bool value, uint flags);
}

internal sealed class PageHeading : Label
{
    public PageHeading() => DoubleBuffered = true;
}
