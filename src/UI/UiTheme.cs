using System.Drawing.Drawing2D;

namespace Host2VMRelay;

internal static class UiTheme
{
    public static float ContentScale { get; private set; } = 0.8F;
    public static float SpacingScale => 0.75F * ContentScale;
    public static float FontPoints { get; private set; } = 9F;
    public static bool Dark { get; private set; }
    public static void Configure(Settings settings, bool? dark = null)
    {
        Dark = !SystemInformation.HighContrast && (dark ?? TrayMenu.UsesDarkTheme());
        ContentScale = 0.8F * settings.UiScalePercent / 100F;
        FontPoints = (float)settings.FontSizePoints;
    }
    public static int Units(int logical) => (int)Math.Round(logical * ContentScale, MidpointRounding.AwayFromZero);
    public static System.Drawing.Size Size(int width, int height) => new(Units(width), Units(height));
    public static Padding Spacing(params int[] values)
    {
        int S(int n) => (int)Math.Round(n * SpacingScale, MidpointRounding.AwayFromZero);
        return values.Length switch
        {
            1 => new Padding(S(values[0])),
            4 => new Padding(S(values[0]), S(values[1]), S(values[2]), S(values[3])),
            _ => throw new ArgumentException("Spacing needs one or four values.")
        };
    }
    private static Color Tone(int light, int dark, Color contrast) =>
        SystemInformation.HighContrast ? contrast : Color.FromArgb(unchecked((int)0xff000000) | (Dark ? dark : light));
    internal static Color Blend(Color from, Color to, float t)
    {
        if (t <= 0) return from;
        if (t >= 1) return to;
        int Channel(int a, int b) => (int)MathF.Round(a + (b - a) * t);
        return Color.FromArgb(Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
    }
    public static Color Canvas => Tone(0xf5f7fb, 0x1e1f26, SystemColors.Window);
    public static Color Sidebar => Tone(0xeceff7, 0x2c2e3a, SystemColors.Window);
    public static Color Surface => Tone(0xffffff, 0x272934, SystemColors.Window);
    public static Color Field => Tone(0xffffff, 0x303340, SystemColors.Window);
    public static Color Ink => Tone(0x20263a, 0xf1f3fb, SystemColors.WindowText);
    public static Color Muted => Tone(0x59647a, 0xb6bdd1, SystemColors.WindowText);
    public static Color Line => Tone(0xdde3ef, 0x343744, SystemColors.WindowText);
    public static Color Outline => Tone(0xc9d1e0, 0x4e5467, SystemColors.WindowText);
    public static Color Accent => Tone(0x305fc8, 0x8daeff, SystemColors.Highlight);
    public static Color AccentText => Tone(0xffffff, 0x000000, SystemColors.HighlightText);
    public static Color Hover => Tone(0xe6ecfa, 0x363a4a, SystemColors.Control);
    public static Color Selection => Tone(0xd8e4ff, 0x384e7e, SystemColors.Highlight);
    public static Color Info => Tone(0xdce8ff, 0x314365, SystemColors.Highlight);
    public static Color Separator => Tone(0xe9edf6, 0x343744, SystemColors.WindowText);
    public static Color Success => Tone(0x107c41, 0x6ccb86, SystemColors.WindowText);
    public static Color Warning => Tone(0x915300, 0xffc36b, SystemColors.WindowText);
    public static Color Failure => Tone(0xb42318, 0xff9999, SystemColors.WindowText);

    public static void ApplyCaption(Form form)
    {
        if (!SystemInformation.HighContrast)
        {
            int dark = Dark ? 1 : 0;
            DwmSetWindowAttribute(form.Handle, 20, ref dark, sizeof(int));
            int color = Canvas.R | (Canvas.G << 8) | (Canvas.B << 16);
            DwmSetWindowAttribute(form.Handle, 35, ref color, sizeof(int));
        }
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    public static int Px(Control control, int logical) => (int)Math.Round(logical * ContentScale * (control.FindForm()?.DeviceDpi ?? control.DeviceDpi) / 96.0);
    public static GraphicsPath Round(RectangleF rectangle, float radius)
    {
        var path = new GraphicsPath();
        float diameter = Math.Min(radius * 2, Math.Min(rectangle.Width, rectangle.Height));
        if (diameter <= 0) { path.AddRectangle(rectangle); return path; }
        path.AddArc(rectangle.Left, rectangle.Top, diameter, diameter, 180, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Top, diameter, diameter, 270, 90);
        path.AddArc(rectangle.Right - diameter, rectangle.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rectangle.Left, rectangle.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure(); return path;
    }
}

internal class CardPanel : TableLayoutPanel
{
    private System.Windows.Forms.Timer? pulse;
    private int brightness, target;
    private long lastTick;
    private bool active, hovered;

    protected override void OnEnter(EventArgs e) { base.OnEnter(e); active = true; UpdateEdge(); }
    protected override void OnLeave(EventArgs e) { base.OnLeave(e); active = false; UpdateEdge(); }
    internal void HoverAction(bool value) { hovered = value; UpdateEdge(); }

    private void UpdateEdge()
    {
        int level = active ? 150 : hovered ? 82 : 0;
        if (level == target || IsDisposed || Disposing) return;
        target = level;
        if (!Visible || !IsHandleCreated || !PageMotion.AnimationAllowed)
        {
            pulse?.Stop();
            brightness = target;
            Invalidate();
            return;
        }
        if (pulse == null)
        {
            pulse = new() { Interval = 15 };
            pulse.Tick += (_, _) =>
            {
                long now = Environment.TickCount64;
                int step = (int)Math.Clamp((now - lastTick) * 2, 1, 150);
                lastTick = now;
                brightness += Math.Clamp(target - brightness, -step, step);
                if (brightness == target) pulse.Stop();
                Invalidate();
            };
        }
        lastTick = Environment.TickCount64;
        pulse.Start();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) return;
        pulse?.Stop();
        hovered = active = false;
        brightness = target = 0;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) pulse?.Dispose();
        base.Dispose(disposing);
    }

    public CardPanel()
    {
        DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true);
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Dock = DockStyle.Top;
        ColumnCount = 1; ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Padding = UiTheme.Spacing(28, 24, 28, 24); Margin = UiTheme.Spacing(0, 0, 0, 17);
        BackColor = UiTheme.Surface; ForeColor = UiTheme.Ink;
    }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? UiTheme.Canvas); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var shape = UiTheme.Round(new RectangleF(.5F, .5F, Math.Max(0, Width - 1F), Math.Max(0, Height - 1F)), UiTheme.Px(this, 9));
        using var fill = new SolidBrush(BackColor); using var border = new Pen(UiTheme.Line);
        e.Graphics.FillPath(fill, shape); e.Graphics.DrawPath(border, shape);
        if (brightness == 0 || SystemInformation.HighContrast) return;
        using var edge = new Pen(Color.FromArgb(brightness, UiTheme.Accent), Math.Max(1, UiTheme.Px(this, 1)));
        e.Graphics.DrawPath(edge, shape);
    }
}

internal sealed class EntryFrame : TableLayoutPanel
{
    private readonly Control editor;
    public EntryFrame(Control editor, bool multiline = false, int editorHeight = 240)
    {
        this.editor = editor; DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true);
        ColumnCount = 1; RowCount = 1; ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        RowStyles.Add(new RowStyle(multiline ? SizeType.Percent : SizeType.AutoSize, 100));
        Dock = DockStyle.Top; Margin = Padding.Empty; Padding = UiTheme.Spacing(12, 10, 12, 10);
        BackColor = UiTheme.Field; AutoSize = !multiline;
        if (multiline) { Height = UiTheme.Units(editorHeight); MinimumSize = UiTheme.Size(0, editorHeight); }
        else { AutoSizeMode = AutoSizeMode.GrowAndShrink; MinimumSize = UiTheme.Size(0, 44); }
        editor.Margin = Padding.Empty; editor.BackColor = UiTheme.Field; editor.ForeColor = UiTheme.Ink;
        if (editor is TextBox text)
        {
            text.BorderStyle = BorderStyle.None;
        }
        if (multiline) Controls.Add(new SlimScrollHost(editor), 0, 0);
        else { editor.Dock = DockStyle.Top; Controls.Add(editor, 0, 0); }
        if (editor is NumericUpDown number)
        {
            number.BorderStyle = BorderStyle.None;
            if (!SystemInformation.HighContrast)
            {
                // Preserve the native editor, range checks and keyboard handling.
                var input = number.Controls.OfType<TextBoxBase>().Single();
                var clip = new Panel { Margin = Padding.Empty, Dock = DockStyle.Fill, BackColor = BackColor };
                number.Dock = DockStyle.None;
                clip.Controls.Add(number);
                Controls.Add(clip, 0, 0);
                // Clip only the native spinner. The numeric editor keeps its
                // own validation, selection and keyboard behaviour.
                void Fit()
                {
                    number.Width = clip.ClientSize.Width + Math.Max(0, number.Width - input.Right);
                    number.Top = Math.Max(0, (clip.Height - number.Height) / 2);
                }
                clip.ClientSizeChanged += (_, _) => Fit();
                number.HandleCreated += (_, _) => Fit();
                AddAction("−", "减少", number.DownButton);
                AddAction("+", "增加", number.UpButton);
            }
        }
        if (editor is DateTimeField clock) clock.AddActions(this);
        editor.Enter += (_, _) => Invalidate(); editor.Leave += (_, _) => Invalidate(); editor.EnabledChanged += (_, _) => Invalidate();
        AccessibleRole = AccessibleRole.Grouping;
    }

    internal void AddAction(string text, string label, Action action)
    {
        AutoSize = false;
        Height = UiTheme.Units(46);
        Padding = UiTheme.Spacing(14, 4, 6, 4);
        editor.Dock = DockStyle.None;
        RowStyles[0] = new RowStyle(SizeType.Percent, 100);
        if (editor.Parent == this) editor.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        var button = UiLayout.Button(text, 38);
        button.AccessibleName = editor.AccessibleName + " " + label;
        button.AutoSize = false;
        button.Dock = DockStyle.Fill;
        button.MinimumSize = Size.Empty;
        button.Margin = UiTheme.Spacing(6, 0, 0, 0);
        button.Padding = UiTheme.Spacing(6, 1, 6, 1);
        button.TabStop = false;
        button.Enabled = editor.Enabled;
        editor.EnabledChanged += (_, _) => button.Enabled = editor.Enabled;
        button.Click += (_, _) => { editor.Focus(); action(); };
        ColumnCount++;
        ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, UiTheme.Units(text.Length == 1 ? 44 : 68)));
        Controls.Add(button, ColumnCount - 1, 0);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? UiTheme.Surface); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float inset = Math.Max(1, UiTheme.Px(this, 1));
        using var shape = UiTheme.Round(new RectangleF(inset, inset, Math.Max(0, Width - 2 * inset - 1), Math.Max(0, Height - 2 * inset - 1)), UiTheme.Px(this, 5));
        using var fill = new SolidBrush(BackColor);
        using var border = new Pen(editor.ContainsFocus ? UiTheme.Accent : UiTheme.Outline, editor.ContainsFocus ? inset * 1.5F : 1);
        e.Graphics.FillPath(fill, shape); e.Graphics.DrawPath(border, shape);
    }
}

internal class ActionButton : Button
{
    internal int PaintCount { get; private set; }
    protected bool Hot { get; private set; }
    private bool pressed, primary;
    private readonly System.Windows.Forms.Timer feedbackTimer = new() { Interval = 3000 };
    private string? originalCaption;
    public bool Emphasized { get; set; }
    public void ShowFeedback(string caption)
    {
        originalCaption ??= Text;
        Text = caption; Invalidate();
        feedbackTimer.Stop(); feedbackTimer.Start();
    }
    public void ClearFeedback()
    {
        feedbackTimer.Stop();
        if (originalCaption is null) return;
        Text = originalCaption; originalCaption = null; Invalidate();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) feedbackTimer.Dispose();
        base.Dispose(disposing);
    }
    public bool Primary { get => primary; set { primary = value; Invalidate(); } }
    public ActionButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        feedbackTimer.Tick += (_, _) => ClearFeedback();
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        MinimumSize = UiTheme.Size(100, 42); Padding = UiTheme.Spacing(16, 8, 16, 8); Margin = UiTheme.Spacing(0, 6, 15, 6); Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false; BackColor = UiTheme.Surface; ForeColor = UiTheme.Ink;
    }
    public override Size GetPreferredSize(Size proposedSize)
    {
        Size text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix);
        return new Size(Math.Max(MinimumSize.Width, text.Width + Padding.Horizontal + 2), Math.Max(MinimumSize.Height, text.Height + Padding.Vertical + 2));
    }
    private void SetHot(bool value)
    {
        Hot = value;
        for (var owner = Parent; owner != null; owner = owner.Parent)
            if (owner is CardPanel card) { card.HoverAction(value); break; }
        Invalidate();
    }
    protected override void OnMouseEnter(EventArgs e) { SetHot(true); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { pressed = false; SetHot(false); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) pressed = true; Invalidate(); base.OnKeyDown(e); }
    protected override void OnKeyUp(KeyEventArgs e) { pressed = false; Invalidate(); base.OnKeyUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { pressed = false; Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected virtual Color FillColor => !Enabled ? UiTheme.Hover : originalCaption is not null || Emphasized ? UiTheme.Selection
        : Primary ? (pressed ? ControlPaint.Dark(UiTheme.Accent) : Hot ? ControlPaint.Light(UiTheme.Accent, .15F) : UiTheme.Accent)
        : pressed ? UiTheme.Selection : Hot ? UiTheme.Hover : UiTheme.Field;
    protected virtual Color TextColor => !Enabled ? UiTheme.Muted : originalCaption is not null || Emphasized ? UiTheme.Accent : Primary ? UiTheme.AccentText : UiTheme.Ink;
    protected virtual Color BorderColor => Enabled && (originalCaption is not null || Emphasized) ? UiTheme.Accent : Primary && Enabled ? FillColor : UiTheme.Outline;
    protected override void OnPaint(PaintEventArgs e)
    {
        PaintCount++;
        if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
        e.Graphics.Clear(Parent?.BackColor ?? UiTheme.Surface); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var shape = UiTheme.Round(new RectangleF(1, 1, Math.Max(0, Width - 3), Math.Max(0, Height - 3)), UiTheme.Px(this, 7));
        using var fill = new SolidBrush(FillColor); using var border = new Pen(BorderColor);
        e.Graphics.FillPath(fill, shape); e.Graphics.DrawPath(border, shape); PaintCaption(e.Graphics);
        if (Focused && ShowFocusCues)
        {
            Rectangle focus = ClientRectangle; focus.Inflate(-UiTheme.Px(this, 5), -UiTheme.Px(this, 5));
            ControlPaint.DrawFocusRectangle(e.Graphics, focus, TextColor, FillColor);
        }
    }
    protected virtual void PaintCaption(Graphics graphics) => TextRenderer.DrawText(graphics, Text, Font, ClientRectangle, TextColor,
        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | (Text.Contains('\n') ? 0 : TextFormatFlags.SingleLine) | (ShowKeyboardCues ? 0 : TextFormatFlags.HidePrefix));
}

internal sealed class NavigationButton : ActionButton
{
    private bool selected;
    private float highlight;
    internal float Highlight
    {
        get => highlight;
        set { if (highlight != value) { highlight = value; Invalidate(); } }
    }

    public int PageIndex { get; init; }
    public bool Selected
    {
        get => selected;
        set
        {
            if (selected == value && AccessibleDescription is not null) return;
            selected = value; AccessibleDescription = value ? "当前页面" : "切换页面";
            if (SystemInformation.HighContrast) { BackColor = value ? SystemColors.Highlight : SystemColors.Control; ForeColor = value ? SystemColors.HighlightText : SystemColors.ControlText; }
            Invalidate();
        }
    }
    public bool Compact { get; set; }
    public required string Glyph { get; init; }
    public NavigationButton()
    {
        AutoSize = false;
        MinimumSize = Size.Empty;
        Font = UiLayout.TextFont(12);
        Padding = UiTheme.Spacing(0, 6, 0, 6);
    }
    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.SingleLine);
        return new Size(Compact ? UiTheme.Px(this, 34) : text.Width + UiTheme.Px(this, 72),
            Math.Max(MinimumSize.Height, text.Height + Padding.Vertical));
    }
    protected override Color FillColor => UiTheme.Blend(Hot ? UiTheme.Hover : UiTheme.Sidebar, UiTheme.Selection, highlight);
    protected override Color BorderColor => FillColor;
    protected override Color TextColor => UiTheme.Dark ? UiTheme.Ink : UiTheme.Blend(UiTheme.Ink, UiTheme.Accent, highlight);
    protected override void PaintCaption(Graphics graphics)
    {
        int left = UiTheme.Px(this, 60);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        using var icon = new Font("Segoe MDL2 Assets", Font.SizeInPoints * 1.08F);
        if (Compact) TextRenderer.DrawText(graphics, Glyph, icon, ClientRectangle, TextColor, flags | TextFormatFlags.HorizontalCenter);
        else TextRenderer.DrawText(graphics, Glyph, icon, new Rectangle(UiTheme.Px(this, 19), 0, left, Height), TextColor, flags);
        if (!Compact) TextRenderer.DrawText(graphics, Text, Font, new Rectangle(left, 0, Width - left, Height), TextColor, flags);
        if (highlight == 0) return;
        int w = Math.Max(2, UiTheme.Px(this, 4));
        float h = UiTheme.Px(this, 22) * (.62f + .38f * highlight);
        using var indicator = UiTheme.Round(new RectangleF(1, (Height - h) / 2, w, h), w / 2F);
        using var brush = new SolidBrush(Color.FromArgb((int)(255 * highlight), UiTheme.Accent));
        graphics.FillPath(brush, indicator);
    }
}
