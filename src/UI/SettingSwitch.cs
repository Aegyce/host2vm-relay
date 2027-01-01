using System.Drawing.Drawing2D;

namespace Host2VMRelay;

// Preserve CheckBox keyboard, accessibility and checked-state semantics.
internal sealed class SettingSwitch : CheckBox
{
    public SettingSwitch()
    {
        AutoSize = true;
        Cursor = Cursors.Hand;
        Font = UiLayout.TextFont(10.5F);
        Margin = UiTheme.Spacing(0, 6, 0, 6);
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        if (SystemInformation.HighContrast) return base.GetPreferredSize(proposedSize);
        var label = TextRenderer.MeasureText(Text + "开", Font);
        return new Size(label.Width + UiTheme.Px(this, 90), Math.Max(label.Height + 6, UiTheme.Px(this, 42)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
        var g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = UiTheme.Px(this, 52), h = UiTheme.Px(this, 26);
        var bounds = new Rectangle(Width - w - 3, (Height - h) / 2, w, h);
        using var path = UiTheme.Round(bounds, h / 2F);
        using var fill = new SolidBrush(!Enabled ? UiTheme.Hover : Checked ? UiTheme.Accent : BackColor);
        using var line = new Pen(Enabled && Checked ? UiTheme.Accent : UiTheme.Muted);
        using var thumb = new SolidBrush(Enabled && Checked ? UiTheme.AccentText : UiTheme.Muted);
        g.FillPath(fill, path);
        g.DrawPath(line, path);
        int d = UiTheme.Px(this, 15), inset = (h - d) / 2;
        g.FillEllipse(thumb, Checked ? bounds.Right - d - inset : bounds.Left + inset, bounds.Y + inset, d, d);
        var area = new Rectangle(0, 0, bounds.Left - UiTheme.Px(this, 12), Height);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        var color = Enabled ? UiTheme.Ink : UiTheme.Muted;
        TextRenderer.DrawText(g, Text, Font, area, color, flags);
        TextRenderer.DrawText(g, Checked ? "开" : "关", Font, area, color, flags | TextFormatFlags.Right);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle, color, BackColor);
    }
}
