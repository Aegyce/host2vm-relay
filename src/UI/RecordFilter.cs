namespace Host2VMRelay;

internal sealed class RecordFilter : ActionButton
{
    private readonly TrayMenu menu = new(UiTheme.Dark);
    private readonly string[] choices;
    private int selected;
    public event EventHandler? SelectedIndexChanged;
    public int SelectedIndex
    {
        get => selected;
        set
        {
            if (selected == value) return;
            selected = value;
            UpdateCaption();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }
    public RecordFilter(string name, string label, params string[] choices)
    {
        this.choices = choices;
        Name = name;
        AccessibleName = label;
        AccessibleRole = AccessibleRole.ButtonDropDown;
        MinimumSize = UiTheme.Size(130, 42);
        foreach (string choice in choices)
        {
            int index = menu.Items.Count;
            menu.Items.Add(choice, null, (_, _) => SelectedIndex = index);
        }
        UpdateCaption();
    }
    private void UpdateCaption()
    {
        Text = choices[selected];
        AccessibleDescription = Text;
        for (int i = 0; i < choices.Length; i++)
            menu.Items[i].Text = (i == selected ? "✓  " : "    ") + choices[i];
    }
    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        menu.Font = Font;
        menu.Show(this, new Point(0, Height));
        menu.Items[selected].Select();
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Down or Keys.F4) { e.SuppressKeyPress = true; PerformClick(); }
        else base.OnKeyDown(e);
    }
    protected override void PaintCaption(Graphics graphics)
    {
        int gap = UiTheme.Px(this, 12);
        TextRenderer.DrawText(graphics, Text, Font, new Rectangle(gap, 0, Width - gap * 3, Height), TextColor,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        using var pen = new Pen(TextColor, Math.Max(1, UiTheme.Px(this, 2)));
        int x = Width - gap * 2, y = Height / 2, r = gap / 2;
        graphics.DrawLines(pen, new Point[] { new(x - r, y - r / 2), new(x, y + r / 2), new(x + r, y - r / 2) });
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) menu.Dispose();
        base.Dispose(disposing);
    }
}
