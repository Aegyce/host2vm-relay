namespace Host2VMRelay;

internal sealed record DisplayRow(int Id, string Value, string Kind, string Time = "", Color? Tone = null, string? Source = null)
{
    public override string ToString() => $"{Time}  {Kind}  {Value}".Trim();
}

// A native list supplies focus, accessibility, keyboard navigation and multi-selection.
// Draw only visible rows, including when a large rule set or log is loaded.
internal sealed class RecordList : ListBox
{
    private readonly bool rules;
    private int hover = -1;
    private SlimScrollHost scroll = null!;
    public event EventHandler? Scrolled;
    public RecordList(bool rules)
    {
        this.rules = rules;
        AccessibleName = rules ? "转发目标列表" : "日志记录";
        Name = rules ? "ruleRows" : "logRows";
        ForeColor = UiTheme.Ink;
        BackColor = UiTheme.Surface;
        BorderStyle = BorderStyle.None;
        DrawMode = DrawMode.OwnerDrawFixed;
        IntegralHeight = false;
        SelectionMode = SelectionMode.MultiExtended;
        Font = UiLayout.TextFont(10.5F);
        UpdateHeight();
    }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); UpdateHeight(); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); UpdateHeight(); }
    private void UpdateHeight() => ItemHeight = Math.Max(Font.Height + UiTheme.Px(this, 8), UiTheme.Px(this, rules ? 43 : 37));
    public void ScrollTo(int index)
    {
        TopIndex = index;
        Scrolled?.Invoke(this, EventArgs.Empty);
    }
    protected override void WndProc(ref Message m)
    {
        if (rules && m.Msg == 0x0201)
        {
            var point = new Point((int)m.LParam);
            int index = IndexFromPoint(point);
            if (point.X < UiTheme.Px(this, 50) && index >= 0)
            {
                Focus();
                SetSelected(index, !GetSelected(index));
                return;
            }
        }
        base.WndProc(ref m);
        if (m.Msg is 0x0115 or 0x020A or 0x0101) Scrolled?.Invoke(this, EventArgs.Empty);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int next = IndexFromPoint(e.Location);
        HoverRow(next);
    }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); HoverRow(-1); }
    private void HoverRow(int next)
    {
        if (next == hover) return;
        if (hover >= 0 && hover < Items.Count) Invalidate(GetItemRectangle(hover));
        hover = next;
        if (hover >= 0) Invalidate(GetItemRectangle(hover));
    }
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count) return;
        var row = (DisplayRow)Items[e.Index];
        bool selected = e.State.HasFlag(DrawItemState.Selected);
        var fill = selected ? UiTheme.Info : e.Index == hover ? UiTheme.Hover : BackColor;
        using var brush = new SolidBrush(fill);
        e.Graphics.FillRectangle(brush, e.Bounds);
        PaintCells(e.Graphics, e.Bounds, row, selected);
        if (Focused && ShowFocusCues) e.DrawFocusRectangle();
    }

    private void PaintCells(Graphics g, Rectangle bounds, DisplayRow? row, bool selected)
    {
        int Px(int value) => UiTheme.Px(this, value);
        Color primary = selected && SystemInformation.HighContrast ? SystemColors.HighlightText : UiTheme.Ink;
        Color muted = selected && SystemInformation.HighContrast ? primary : UiTheme.Muted;
        int first = Px(rules ? 65 : 108), last = Px(rules ? 146 : 82);
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        void Cell(string text, int x, int width, Color color)
        {
            var rect = new Rectangle(x, bounds.Y, Math.Max(1, width), bounds.Height);
            TextRenderer.DrawText(g, text, Font, rect, color, flags);
        }
        if (rules)
        {
            if (row is null) Cell("选择", Px(9), first - Px(9), muted);
            else
            {
                int size = Px(17);
                var box = new Rectangle(Px(17), bounds.Y + (bounds.Height - size) / 2, size, size);
                using var outline = new Pen(selected ? UiTheme.Accent : UiTheme.Muted, Math.Max(1, Px(1)));
                using var path = UiTheme.Round(box, Px(4));
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                if (selected)
                {
                    using var accent = new SolidBrush(UiTheme.Accent);
                    g.FillPath(accent, path);
                    using var tick = new Pen(UiTheme.AccentText, Math.Max(1, Px(2)));
                    g.DrawLines(tick, new Point[] { new(box.X + size / 5, box.Y + size / 2),
                        new(box.X + size * 2 / 5, box.Y + size * 3 / 4), new(box.X + size * 4 / 5, box.Y + size / 4) });
                }
                else g.DrawPath(outline, path);
            }
            Cell(row?.Value ?? "转发目标", first, bounds.Width - first - last, row is null ? muted : primary);
            Cell(row?.Kind ?? "匹配类型", bounds.Width - last + Px(10), last - Px(12), row?.Tone ?? muted);
        }
        else
        {
            Cell(row?.Time ?? "时间", Px(12), first - Px(14), muted);
            if (row is null) Cell("级别", first, last, muted);
            else
            {
                int d = Math.Max(4, Px(7));
                using var dot = new SolidBrush(row.Tone ?? muted);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.FillEllipse(dot, first, bounds.Y + (bounds.Height - d) / 2, d, d);
                Cell(row.Kind, first + Px(14), last - Px(14), row.Tone ?? muted);
            }
            Cell(row?.Value ?? "事件", first + last, bounds.Width - first - last - Px(6), row is null ? muted : primary);
        }
        if (!rules && row is not null) return;
        using var line = new Pen(UiTheme.Separator);
        g.DrawLine(line, 0, bounds.Bottom - 1, bounds.Width, bounds.Bottom - 1);
    }

    public Label Empty { get; } = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = UiTheme.Muted, Font = UiLayout.TextFont(11), Margin = Padding.Empty };
    public Control BuildTable()
    {
        var group = new Panel { Height = UiTheme.Units(200), Margin = Padding.Empty, BackColor = UiTheme.Surface };
        var head = new Panel { Dock = DockStyle.Top, Height = UiTheme.Units(37), BackColor = UiTheme.Field };
        head.Paint += (_, e) => PaintCells(e.Graphics, new Rectangle(0, 0, ClientSize.Width, head.Height), null, false);
        ClientSizeChanged += (_, _) => head.Invalidate();
        scroll = new SlimScrollHost(this);
        void FitRows()
        {
            int available = group.ClientSize.Height - head.Height;
            int gap = available >= ItemHeight ? available % ItemHeight : 0;
            if (group.Padding.Bottom != gap) group.Padding = new Padding(0, 0, 0, gap);
        }
        group.ClientSizeChanged += (_, _) => FitRows();
        head.SizeChanged += (_, _) => FitRows();
        group.Controls.Add(scroll);
        group.Controls.Add(Empty);
        group.Controls.Add(head);
        Empty.Visible = false;
        return group;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint SendMessageW(nint window, uint message, nint count, nint bytes);

    public DisplayRow[] Selection => SelectedItems.Cast<DisplayRow>().ToArray();
    public void Replace(DisplayRow[] rows, string empty, bool follow = false, int discard = -1)
    {
        hover = -1;
        BeginUpdate();
        try
        {
            if (discard < 0) Items.Clear();
            else for (int i = 0; i < discard; i++) Items.RemoveAt(0);
            // Let the native list reserve its backing storage once for large drafts.
            if (rules && rows.Length >= 512)
            {
                scroll.Visible = true;
                if (IsHandleCreated)
                {
                    long chars = rows.Sum(row => (long)row.Value.Length + row.Kind.Length + 4);
                    SendMessageW(Handle, 0x01A8 /* LB_INITSTORAGE */, rows.Length, (int)Math.Min(chars * 2, int.MaxValue));
                }
            }
            Items.AddRange(rows);
            scroll.Visible = Items.Count > 0;
            Empty.Text = empty;
            Empty.Visible = Items.Count == 0;
            if (Items.Count > 0) TopIndex = follow ? Math.Max(0, Items.Count - Math.Max(1, ClientSize.Height / ItemHeight)) : 0;
        }
        finally { EndUpdate(); scroll.QueueFit(); }
    }
}
