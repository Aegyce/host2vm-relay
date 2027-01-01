using System.Runtime.InteropServices;
using System.Text.Json;

namespace Host2VMRelay;

internal sealed class UiAcceptance
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public uint Size;
        public IntPtr Reserved, Desktop, Title;
        public uint X, Y, Width, Height, XChars, YChars, Fill, Flags;
        public ushort ShowWindow, ReservedLength;
        public IntPtr ReservedBytes, Input, Output, Error;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern void GetStartupInfoW(out StartupInfo info);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AreDpiAwarenessContextsEqual(IntPtr first, IntPtr second);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageW(IntPtr window, uint message, IntPtr wParam, ref NativeRect rect);
    private readonly string folder;
    private readonly List<object> stages = new();
    private readonly List<string> errors = new();
    private readonly List<string> checks = new();
    private readonly int percent;
    private readonly bool native;
    private string stage = "initialization";
    public int TargetDpi => percent * 96 / 100;
    public int AssertionCount { get; private set; }
    public bool Blocked { get; private set; }

    public UiAcceptance(string output, int percent, bool native)
    {
        folder = Path.GetDirectoryName(Path.GetFullPath(output))!;
        Directory.CreateDirectory(folder);
        this.percent = percent; this.native = native;
    }
    public void Check(bool condition, string message)
    {
        AssertionCount++;
        string item = stage + ": " + message;
        if (!condition) errors.Add(item); else checks.Add(item);
    }
    public bool CheckEnvironment(Form form)
    {
        int actual = checked((int)GetDpiForWindow(form.Handle));
        Check(AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(form.Handle), new IntPtr(-4)), "window is PerMonitorV2 aware");
        Check(actual > 0 && form.DeviceDpi == actual, "startup managed DPI matches the native window DPI");
        Check(form.Font.SizeInPoints >= UiLayout.BaseFontPoints - .1F, "readable base font at startup");
        stages.Add(new { Stage = stage, Method = "native-startup", NativeDpi = actual, ManagedDpi = form.DeviceDpi,
            Monitor = Screen.FromHandle(form.Handle).DeviceName, WorkArea = Screen.FromHandle(form.Handle).WorkingArea.ToString(),
            Windows = Environment.OSVersion.ToString(), Runtime = Environment.Version.ToString() });
        if (native && actual != TargetDpi)
        {
            Blocked = true;
            errors.Add($"Native acceptance requires {TargetDpi} DPI ({percent}%), but GetDpiForWindow returned {actual}. No system setting was changed and no synthetic message was sent.");
            return false;
        }
        form.Activate();
        Settle(form);
        GetStartupInfoW(out var startup);
        bool launchedHidden = (startup.Flags & 1) != 0 && startup.ShowWindow == 0;
        if (launchedHidden || !Environment.UserInteractive || !form.Visible || !form.ContainsFocus)
        {
            Blocked = true;
            errors.Add("Interactive desktop acceptance requires a visible window with keyboard focus. Hidden, locked or inaccessible desktops cannot certify screenshots or focus navigation.");
            return false;
        }
        return true;
    }
    // Parent-window message injection exercises WinForms scaling and our callbacks.
    // It does not change the OS DPI or reproduce the entire child-window notification sequence.
    public void ApplyDpi(Form form, int dpi)
    {
        if (native) { Check(GetDpiForWindow(form.Handle) == dpi, "native DPI matches requested DPI without injection"); return; }
        int previous = form.DeviceDpi;
        if (previous == dpi) return;
        int events = 0;
        DpiChangedEventHandler handler = (_, e) => { if (e.DeviceDpiNew == dpi) events++; };
        form.DpiChanged += handler;
        try
        {
            var rect = new NativeRect { Left = form.Left, Top = form.Top,
                Right = form.Left + (int)Math.Round(form.Width * (double)dpi / previous),
                Bottom = form.Top + (int)Math.Round(form.Height * (double)dpi / previous) };
            SendMessageW(form.Handle, 0x02E0, new IntPtr(dpi | (dpi << 16)), ref rect);
            Settle(form);
            Check(events == 1, $"DpiChanged delivered once: {previous} -> {dpi}");
            Check(form.DeviceDpi == dpi, $"WinForms DeviceDpi is {dpi} after notification");
        }
        finally { form.DpiChanged -= handler; }
    }
    internal sealed record FontSample(string Family, float Points, FontStyle Style);
    public static Dictionary<Control, FontSample> FontBaseline(Control root) => All(root).ToDictionary(c => c,
        c => new FontSample(c.Font.FontFamily.Name, c.Font.SizeInPoints, c.Font.Style));
    private static int GlyphHeight(Control control) => TextRenderer.MeasureText("Ag国", control.Font, Size.Empty,
        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Height;
    public void VerifyFontScaling(Dictionary<Control, FontSample> baseline, int startDpi, int targetDpi)
    {
        var failures = new List<string>();
        foreach (var pair in baseline)
        {
            Control control = pair.Key;
            if (control.IsDisposed || !(control is Form or Label or ButtonBase or TextBoxBase or ComboBox or NumericUpDown)) continue;
            var source = pair.Value;
            float points = source.Points * targetDpi / startDpi;
            // Geometry checks measure actual text fit separately. Constructing
            // an identical reference font and comparing glyphs added no coverage.
            if (Math.Abs(control.Font.SizeInPoints - points) > .15F || control.Font.Style != source.Style || control.Font.FontFamily.Name != source.Family)
                failures.Add($"{Identity(control)}: {control.Font.SizeInPoints:F2}/{points:F2} pt");
        }
        Check(failures.Count == 0, $"font scaling {startDpi} -> {targetDpi}" + (failures.Count == 0 ? "" : ": " + string.Join("; ", failures)));
    }
    public void Inspect(Form form, string name, Control? region = null)
    {
        stage = name;
        form.Activate(); form.BringToFront(); Settle(form);
        Rectangle area = Screen.FromHandle(form.Handle).WorkingArea;
        Check(area.Contains(form.Bounds), "window remains inside the monitor work area");
        Check(form.AutoScaleMode == AutoScaleMode.Dpi, "DPI automatic scaling remains enabled");
        Check(form.DeviceDpi == TargetDpi, "requested managed DPI is active");
        var visible = All(region ?? form).Where(c => c.Visible).ToArray();
        foreach (var host in visible.OfType<SlimScrollHost>())
            Check(host.NativeBarsClipped, "scroll host clips native bars: " + host.Controls[0].Controls[0].Name);
        var measurements = new List<object>();
        foreach (var c in visible)
        {
            if (!IsLeaf(c)) continue;
            int glyph = GlyphHeight(c);
            measurements.Add(new { Control = Identity(c), Bounds = c.Bounds.ToString(), Client = c.ClientSize.ToString(),
                FontPoints = c.Font.SizeInPoints, GlyphHeight = glyph, Dpi = c.DeviceDpi, Enabled = c.Enabled });
            Check(c.Width > 0 && c.Height > 0, "nonempty bounds: " + Identity(c));
            if (native) Check(c.DeviceDpi == TargetDpi, "native child DPI is correct: " + Identity(c));
            if (c is Label || c is ButtonBase)
            {
                Size preferred = c.GetPreferredSize(c is Label ? new Size(Math.Max(1, c.Width), 0) : Size.Empty);
                Check(c.Height + 2 >= preferred.Height, $"text height fits {Identity(c)}: {c.Height} >= {preferred.Height}");
                Check(c.Width + 2 >= preferred.Width, $"text width fits {Identity(c)}: {c.Width} >= {preferred.Width}");
            }
            if (c is TextBoxBase editor)
            {
                // ClientSize already excludes native scrollbars and borders.
                // Adding scrollbar height again incorrectly rejects a readable
                // short editor, especially with a large native DPI scrollbar.
                int minimum = glyph + 2;
                Check(c.ClientSize.Height + 2 >= minimum, $"editor has a readable line: {Identity(c)} ({c.ClientSize.Height} >= {minimum})");
            }
        }
        var overlaps = new List<string>();
        foreach (var parent in visible.Where(c => !IsLeaf(c)))
        {
            var children = parent.Controls.Cast<Control>().Where(c => c.Visible).ToArray();
            for (int i = 0; i < children.Length; i++)
                for (int j = i + 1; j < children.Length; j++)
                {
                    var overlap = Rectangle.Intersect(children[i].Bounds, children[j].Bounds);
                    if (overlap.Width > 1 && overlap.Height > 1) overlaps.Add(Identity(children[i]) + " / " + Identity(children[j]));
                }
        }
        Check(overlaps.Count == 0, "controls do not overlap" + (overlaps.Count == 0 ? "" : ": " + string.Join("; ", overlaps)));
        ResetScroll(form); Settle(form); Screenshot(form, name + "-top.png");
        foreach (var c in visible.Where(c => IsLeaf(c) && c is not Label))
        {
            Reveal(c);
            if (c.Enabled && c.CanSelect)
            {
                Check(c.Focus() || c.ContainsFocus, "keyboard focus reaches " + Identity(c));
                Settle(form);
            }
            Rectangle rect = c.RectangleToScreen(c.ClientRectangle);
            Rectangle clip = rect;
            for (Control? p = c.Parent; p is not null; p = p.Parent)
                clip = Rectangle.Intersect(clip, p.RectangleToScreen(p.ClientRectangle));
            if (c is ButtonBase)
                Check(clip.Width + 2 >= rect.Width && clip.Height + 2 >= rect.Height,
                    "whole action is reachable by scrolling: " + Identity(c));
            else
                Check(clip.Width >= Math.Min(80, rect.Width) && clip.Height >= Math.Min(GlyphHeight(c), rect.Height),
                    "input is reachable by scrolling: " + Identity(c));
        }
        if (All(form).OfType<ScrollableControl>().Any(c => c.Visible && c.AutoScroll && c.AutoScrollPosition != Point.Empty))
            Screenshot(form, name + "-scrolled.png");
        stages.Add(new { Stage = name, Method = native ? "native-monitor" : "injected-WM_DPICHANGED",
            ScreenshotMethod = "client-area-PrintWindow", NativeDpi = GetDpiForWindow(form.Handle), ManagedDpi = form.DeviceDpi,
            Window = form.Bounds.ToString(), WorkArea = area.ToString(), Controls = measurements });
    }
    private static void Reveal(Control control)
    {
        var parents = new List<ScrollableControl>();
        for (Control? p = control.Parent; p is not null; p = p.Parent)
        {
            if (p is PageScrollPanel page) page.Reveal(control);
            if (p is ScrollableControl { AutoScroll: true } scroll) parents.Add(scroll);
        }
        for (int pass = 0; pass < 2; pass++)
            foreach (var scroll in parents) scroll.ScrollControlIntoView(control);
        Application.DoEvents();
    }
    private static bool IsLeaf(Control c) => c is Label or ButtonBase or TextBoxBase or ComboBox or NumericUpDown or DateTimePicker;
    private static IEnumerable<Control> All(Control root)
    {
        yield return root;
        if (IsLeaf(root)) yield break;
        foreach (Control child in root.Controls)
            foreach (Control descendant in All(child)) yield return descendant;
    }
    private static string Identity(Control c)
    {
        string text = c is TextBoxBase ? c.Name : c.Text.Replace("\r", "").Replace("\n", " ");
        return c.GetType().Name + ":" + (text.Length > 50 ? text[..50] : text);
    }
    private static void ResetScroll(Control root)
    {
        foreach (var c in All(root).OfType<ScrollableControl>())
        {
            if (c is PageScrollPanel page) page.ResetScroll();
            if (c.AutoScroll) c.AutoScrollPosition = Point.Empty;
        }
    }
    public static void Settle(Control form)
    {
        for (int i = 0; i < 3; i++) { form.PerformLayout(); Application.DoEvents(); }
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (All(form).OfType<PageHost>().Any(host => host.IsTransitioning) && wait.ElapsedMilliseconds < 1000)
        {
            Application.DoEvents(); Thread.Sleep(5);
        }
        form.Refresh();
    }

    internal void RecordPageTransition(PageHost host)
    {
        var layer = host.Motion.Layer!;
        var pane = host.Parent!;
        var frames = new List<(Bitmap Image, long Milliseconds, float Progress)>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        void Capture()
        {
            if (layer.Active && frames.Count > 0 && layer.Progress - frames[^1].Progress < .19f) return;
            var bitmap = new Bitmap(pane.Width, pane.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using var graphics = Graphics.FromImage(bitmap);
            if (layer.Active) layer.Composite(graphics);
            else
            {
                var dc = graphics.GetHdc();
                try { Check(PrintWindow(pane.Handle, dc, 1), "final page captures successfully"); }
                finally { graphics.ReleaseHdc(dc); }
            }
            frames.Add((bitmap, clock.ElapsedMilliseconds, layer.Active ? layer.Progress : 1));
        }
        try
        {
            bool animate = layer.Active;
            layer.Presented += Capture;
            while (host.IsTransitioning && clock.ElapsedMilliseconds < 1500)
            {
                Application.DoEvents();
                Thread.Sleep(1);
            }
            layer.Presented -= Capture;
            Check(!host.IsTransitioning && !layer.Active, "recorded transition finishes");
            Capture();
            if (animate)
            {
                Check(frames.Any(f => f.Progress > 0 && f.Progress < 1), "recording includes an intermediate composite");
                var start = frames[0].Image;
                var end = frames[^1].Image;
                bool blended = false;
                foreach (var (image, _, progress) in frames.Where(f => f.Progress > 0 && f.Progress < 1))
                {
                    int changed = 0, remaining = 0;
                    for (int y = image.Height / 4; y < image.Height; y += 9)
                    for (int x = 0; x < image.Width; x += 9)
                    {
                        int tone = image.GetPixel(x, y).G;
                        if (Math.Abs(tone - start.GetPixel(x, y).G) > 8) changed++;
                        if (Math.Abs(tone - end.GetPixel(x, y).G) > 8) remaining++;
                    }
                    if (changed > 20 && remaining > 20) { blended = true; break; }
                }
                Check(blended, "the page body changes between the initial and final frames");
            }
            foreach (var (image, _, _) in frames)
            {
                int ink = 0;
                for (int y = image.Height / 4; y < image.Height; y += 6)
                for (int x = 0; x < image.Width; x += 6)
                    if (Math.Abs(image.GetPixel(x, y).G - UiTheme.Canvas.G) > 72) ink++;
                Check(ink >= 10, "the body below the heading stays visible throughout the transition");
            }
            for (int i = 0; i < frames.Count; i++) frames[i].Image.Save(Path.Combine(folder, $"page-motion-{i:D2}.png"));
            stages.Add(new { Stage = "page-motion", Method = "full-pane-composite",
                FrameTimesMilliseconds = frames.Select(frame => frame.Milliseconds).ToArray(),
                Progress = frames.Select(frame => frame.Progress).ToArray() });
        }
        finally { layer.Presented -= Capture; foreach (var frame in frames) frame.Image.Dispose(); }
    }
    public void InspectTrayMenu(Form owner, bool dark)
    {
        stage = dark ? "tray-dark" : "tray-light";
        using var menu = new TrayMenu(dark) { Font = owner.Font };
        menu.Items.Add("打开主窗口");
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("连接虚拟机");
        menu.Items.Add("断开连接").Enabled = false;
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出");
        menu.Show(owner, new Point(owner.ClientSize.Width / 3, owner.ClientSize.Height / 3));
        Settle(menu);
        Check(menu.Visible, "tray menu opens");
        Check(Screen.FromHandle(menu.Handle).WorkingArea.Contains(menu.Bounds), "tray menu fits monitor");
        if (!SystemInformation.HighContrast)
            Check((menu.BackColor.GetBrightness() < .5F) == dark, "requested menu palette is active");
        var actions = menu.Items.OfType<ToolStripMenuItem>().ToArray();
        int widestCaption = actions.Max(item => TextRenderer.MeasureText(item.Text, item.Font).Width + item.Padding.Horizontal);
        Check(menu.ClientSize.Width <= widestCaption + menu.Padding.Horizontal + 2, "menu width follows captions without a reserved blank column");
        foreach (var item in actions)
        {
            var text = TextRenderer.MeasureText(item.Text, item.Font);
            Check(item.Width >= text.Width + item.Padding.Horizontal, "menu caption fits: " + item.Text);
            Check(item.Height >= text.Height + item.Padding.Vertical - 2, "menu row has comfortable spacing: " + item.Text);
            Check(item.Width == menu.ClientSize.Width - menu.Padding.Horizontal, "menu action fills available width: " + item.Text);
        }
        actions[0].Select();
        menu.ProcessKeyForTest(Keys.Down);
        Settle(menu);
        Check(actions[1].Selected && !actions[2].Enabled, "selection and disabled actions retain native state");
        Screenshot(menu, stage + ".png");
        menu.ProcessKeyForTest(Keys.Down);
        Check(actions[3].Selected, "keyboard navigation skips disabled actions and separators");
        menu.ProcessKeyForTest(Keys.Escape);
        Check(!menu.Visible, "menu closes without executing an action");
    }

    private void Screenshot(Control form, string name)
    {
        form.Refresh(); Application.DoEvents(); Thread.Sleep(80);
        // DWM owns the invisible resize margin and visible window border.
        // PrintWindow does not reliably render those on an isolated desktop.
        // Capture the application client area explicitly instead of exporting
        // unpainted black frame pixels or retouching the rendered UI.
        bool clientOnly = form is Form;
        using var bitmap = new Bitmap(clientOnly ? form.ClientSize.Width : form.Width, clientOnly ? form.ClientSize.Height : form.Height);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            var dc = graphics.GetHdc();
            try { Check(PrintWindow(form.Handle, dc, clientOnly ? 3U : 2U), "window rendering capture succeeds"); }
            finally { graphics.ReleaseHdc(dc); }
        }
        var colors = new HashSet<int>();
        int stride = Math.Clamp(Math.Min(bitmap.Width, bitmap.Height) / 100, 1, 13);
        for (int y = 0; y < bitmap.Height; y += stride)
            for (int x = 0; x < bitmap.Width; x += stride) colors.Add(bitmap.GetPixel(x, y).ToArgb());
        Check(colors.Count > 8, "window capture contains rendered content");
        stages.Add(new { Stage = stage, CaptureFile = name, CaptureArea = clientOnly ? "client" : "window", BitmapSize = bitmap.Size.ToString() });
        bitmap.Save(Path.Combine(folder, name));
    }
    public void Finish(string output)
    {
        string status = Blocked ? "BLOCKED" : errors.Count == 0 ? "PASS" : "FAIL";
        File.WriteAllText(Path.ChangeExtension(output, ".json"), JsonSerializer.Serialize(new {
            Status = status, Mode = native ? "native-monitor" : "message-injection", TargetPercent = percent,
            TargetDpi, Assertions = AssertionCount, Errors = errors, Checks = checks, Stages = stages,
            Limitations = native ? "Single-monitor automated geometry/focus checks; physical multi-monitor movement and visual sharpness need operator review."
                : "No Windows scale setting was changed. Parent DPI-message injection is not native monitor or child-window DPI acceptance."
        }, new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.ChangeExtension(output, ".txt"), $"{status} DPI {percent}% ({TargetDpi}); mode={(native ? "native-monitor" : "message-injection")}; assertions={AssertionCount}; errors={errors.Count}\n" + string.Join("\n", errors));
        if (Blocked) Environment.ExitCode = 2; else if (errors.Count != 0) Environment.ExitCode = 1;
    }
}
