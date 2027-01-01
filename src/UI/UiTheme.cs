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
    public CardPanel()
    {
        DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true);
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Dock = DockStyle.Top;
        ColumnCount = 1; ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Padding = UiTheme.Spacing(21); Margin = UiTheme.Spacing(0, 0, 0, 10);
        BackColor = UiTheme.Surface; ForeColor = UiTheme.Ink;
    }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? UiTheme.Canvas); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var shape = UiTheme.Round(new RectangleF(.5F, .5F, Math.Max(0, Width - 1F), Math.Max(0, Height - 1F)), UiTheme.Px(this, 5));
        using var fill = new SolidBrush(BackColor); using var border = new Pen(UiTheme.Line);
        e.Graphics.FillPath(fill, shape); e.Graphics.DrawPath(border, shape);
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
        if (editor is NumericUpDown number) number.BorderStyle = BorderStyle.None;
        if (editor is ComboBox combo) combo.FlatStyle = FlatStyle.Flat;
        if (multiline) Controls.Add(new SlimScrollHost(editor), 0, 0);
        else { editor.Dock = DockStyle.Top; Controls.Add(editor, 0, 0); }
        editor.Enter += (_, _) => Invalidate(); editor.Leave += (_, _) => Invalidate(); editor.EnabledChanged += (_, _) => Invalidate();
        AccessibleRole = AccessibleRole.Grouping;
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
        MinimumSize = UiTheme.Size(100, 42); Padding = UiTheme.Spacing(16, 8, 16, 8); Margin = UiTheme.Spacing(0, 4, 10, 4); Cursor = Cursors.Hand;
        UseVisualStyleBackColor = false; BackColor = UiTheme.Surface; ForeColor = UiTheme.Ink;
    }
    public override Size GetPreferredSize(Size proposedSize)
    {
        Size text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.SingleLine);
        return new Size(Math.Max(MinimumSize.Width, text.Width + Padding.Horizontal + 2), Math.Max(MinimumSize.Height, text.Height + Padding.Vertical + 2));
    }
    protected override void OnMouseEnter(EventArgs e) { Hot = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { Hot = pressed = false; Invalidate(); base.OnMouseLeave(e); }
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
        using var shape = UiTheme.Round(new RectangleF(1, 1, Math.Max(0, Width - 3), Math.Max(0, Height - 3)), UiTheme.Px(this, 5));
        using var fill = new SolidBrush(FillColor); using var border = new Pen(BorderColor);
        e.Graphics.FillPath(fill, shape); e.Graphics.DrawPath(border, shape); PaintCaption(e.Graphics);
        if (Focused && ShowFocusCues)
        {
            Rectangle focus = ClientRectangle; focus.Inflate(-UiTheme.Px(this, 5), -UiTheme.Px(this, 5));
            ControlPaint.DrawFocusRectangle(e.Graphics, focus, TextColor, FillColor);
        }
    }
    protected virtual void PaintCaption(Graphics graphics) => TextRenderer.DrawText(graphics, Text, Font, ClientRectangle, TextColor,
        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | (ShowKeyboardCues ? 0 : TextFormatFlags.HidePrefix));
}

internal sealed class NavigationButton : ActionButton
{
    private bool selected;
    public int PageIndex { get; init; }
    public bool Selected
    {
        get => selected;
        set
        {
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
    protected override Color FillColor => Selected ? UiTheme.Selection : Hot ? UiTheme.Hover : UiTheme.Sidebar;
    protected override Color BorderColor => FillColor;
    protected override Color TextColor => Selected && !UiTheme.Dark ? UiTheme.Accent : UiTheme.Ink;
    protected override void PaintCaption(Graphics graphics)
    {
        int left = UiTheme.Px(this, 60);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        using var icon = new Font("Segoe MDL2 Assets", Font.SizeInPoints * 1.08F);
        if (Compact) TextRenderer.DrawText(graphics, Glyph, icon, ClientRectangle, TextColor, flags | TextFormatFlags.HorizontalCenter);
        else TextRenderer.DrawText(graphics, Glyph, icon, new Rectangle(UiTheme.Px(this, 19), 0, left, Height), TextColor, flags);
        if (!Compact) TextRenderer.DrawText(graphics, Text, Font, new Rectangle(left, 0, Width - left, Height), TextColor, flags);
        if (!Selected) return;
        int h = UiTheme.Px(this, 22), w = Math.Max(2, UiTheme.Px(this, 4));
        using var indicator = UiTheme.Round(new RectangleF(1, (Height - h) / 2F, w, h), w / 2F);
        using var brush = new SolidBrush(UiTheme.Accent);
        graphics.FillPath(brush, indicator);
    }
}
