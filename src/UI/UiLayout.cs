using System.Runtime.CompilerServices;

namespace Host2VMRelay;

internal static class UiLayout
{
    public static readonly Size MinimumWindow = new(1100, 700);
    public static float BaseFontPoints => UiTheme.FontPoints;
    public static Font TextFont(float points, FontStyle style = FontStyle.Regular) =>
        new("Microsoft YaHei UI", points * BaseFontPoints / 9F, style, GraphicsUnit.Point);
    public static Font BodyFont() => new("Microsoft YaHei UI", BaseFontPoints, FontStyle.Regular, GraphicsUnit.Point);
    public static Font CodeFont() => new("Consolas", BaseFontPoints, FontStyle.Regular, GraphicsUnit.Point);
    private static readonly ConditionalWeakTable<Form, ExplicitFonts> fontTrackers = new();
    private sealed class ExplicitFonts
    {
        private readonly Form form;
        private readonly List<(Control Control, string Family, float Ratio, FontStyle Style)> specs = new();
        private readonly List<TextBox> singleLineInputs = new();
        private readonly Dictionary<Control, Font> owned = new();
        public ExplicitFonts(Form form)
        {
            this.form = form; Capture(form);
            form.Disposed += (_, _) => { foreach (var font in owned.Values) font.Dispose(); owned.Clear(); };
        }
        private void Capture(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                if (System.ComponentModel.TypeDescriptor.GetProperties(child)["Font"]?.ShouldSerializeValue(child) == true)
                    specs.Add((child, child.Font.FontFamily.Name, child.Font.SizeInPoints / form.Font.SizeInPoints, child.Font.Style));
                if (child is TextBox { Multiline: false } input) singleLineInputs.Add(input);
                Capture(child);
            }
        }
        public void Apply()
        {
            foreach (var spec in specs)
            {
                if (spec.Control.IsDisposed) continue;
                float points = form.Font.SizeInPoints * spec.Ratio;
                if (Math.Abs(spec.Control.Font.SizeInPoints - points) < .01F) continue;
                var next = new Font(spec.Family, points, spec.Style, GraphicsUnit.Point);
                spec.Control.Font = next;
                if (owned.Remove(spec.Control, out var previous)) previous.Dispose();
                owned[spec.Control] = next;
            }
            foreach (var input in singleLineInputs)
            {
                if (input.IsDisposed) continue;
                int height = TextRenderer.MeasureText("Ag国", input.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Height + 4;
                input.AutoSize = false; input.MinimumSize = new Size(0, height); input.Height = height;
            }
        }
    }
    public static ActionButton Button(string text, int minimumWidth = 100) => new() { Text = text, AccessibleName = text, MinimumSize = UiTheme.Size(minimumWidth, 42) };
    public static ActionButton Primary(string text, int minimumWidth = 140) { var button = Button(text, minimumWidth); button.Primary = true; return button; }
    // TableLayoutPanel measures an auto-sized, top-docked label against its
    // current column width. Do not set MaximumSize from a Layout event: column
    // widths can still describe the hidden page's previous layout, trapping
    // text in a narrow column and retaining an oversized card on first display.
    public static Label Help(string text) => new()
    {
        Text = text, Font = TextFont(10.5F), AutoSize = true, Dock = DockStyle.Top, ForeColor = UiTheme.Muted,
        Margin = UiTheme.Spacing(0, 3, 0, 10)
    };
    public static Label Heading(string text, float points = 14)
    {
        var label = Help(text); label.ForeColor = UiTheme.Ink;
        label.Font = new Font("Microsoft YaHei UI", points / 12F * BaseFontPoints, FontStyle.Bold, GraphicsUnit.Point);
        label.Margin = UiTheme.Spacing(0, 0, 0, 10); return label;
    }
    public static TableLayoutPanel Stack()
    {
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Margin = Padding.Empty };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); return table;
    }
    public static void Add(TableLayoutPanel table, Control control)
    {
        int row = table.RowCount++; table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        control.Dock = DockStyle.Top; table.Controls.Add(control, 0, row);
    }
    public static CardPanel Card(string title, string description, params Control[] controls)
    {
        var card = new CardPanel { AccessibleName = title, AccessibleRole = AccessibleRole.Grouping };
        Add(card, Heading(title, 16)); if (description.Length > 0) Add(card, Help(description));
        foreach (var control in controls) Add(card, control);
        return card;
    }
    public static Label Glyph(string glyph, float points)
    {
        return new Label { Text = glyph, AutoSize = true, Font = new Font("Segoe MDL2 Assets", points * BaseFontPoints / 9F),
            AccessibleRole = AccessibleRole.Graphic, Margin = Padding.Empty, Anchor = AnchorStyles.Left };
    }
    public static CardPanel Row(string title, Label detail, Control action, string? glyph = null, bool input = false, Label? titleLabel = null)
    {
        var row = new CardPanel { AccessibleName = title, AccessibleRole = AccessibleRole.Grouping,
            ColumnCount = 3, RowCount = 1, MinimumSize = UiTheme.Size(0, 76), Padding = UiTheme.Spacing(23, 16, 23, 16) };
        row.ColumnStyles[0] = new ColumnStyle(SizeType.AutoSize);
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        if (glyph is not null)
        {
            var icon = Glyph(glyph, 15);
            icon.Margin = UiTheme.Spacing(0, 0, 24, 0);
            row.Controls.Add(icon, 0, 0);
        }
        var labels = Stack();
        labels.Dock = DockStyle.None;
        labels.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        labels.Margin = UiTheme.Spacing(0, 0, 18, 0);
        var caption = titleLabel ?? Help(title);
        caption.Font = TextFont(12);
        caption.ForeColor = UiTheme.Ink;
        caption.Margin = Padding.Empty;
        detail.Margin = UiTheme.Spacing(0, 3, 0, 0);
        Add(labels, caption);
        Add(labels, detail);
        row.Controls.Add(labels, 1, 0);
        action.Margin = Padding.Empty;
        action.Dock = DockStyle.None;
        action.Anchor = AnchorStyles.Right;
        if (input)
        {
            row.ColumnStyles[1].Width = 54;
            row.ColumnStyles[2] = new ColumnStyle(SizeType.Percent, 46);
            action.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        }
        row.Controls.Add(action, 2, 0);
        return row;
    }
    public static CardPanel InputRow(string title, string hint, Control editor)
    {
        editor.AccessibleName = title;
        return Row(title, Help(hint), new EntryFrame(editor), input: true);
    }
    public static TableLayoutPanel Field(string title, Control control, string? hint = null, bool frame = true)
    {
        var field = Stack(); field.Margin = UiTheme.Spacing(0, 4, 0, 14);
        var caption = Help(title); caption.ForeColor = UiTheme.Ink; caption.Margin = UiTheme.Spacing(0, 0, 0, 7);
        control.AccessibleName = title; Add(field, caption); Add(field, frame ? new EntryFrame(control) : control);
        if (!string.IsNullOrEmpty(hint)) Add(field, Help(hint)); return field;
    }
    public static TableLayoutPanel Pair(Control left, Control right, float leftPercent = 50)
    {
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1, Margin = UiTheme.Spacing(0, 0, 0, 12) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, leftPercent)); table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100 - leftPercent));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize)); left.Dock = right.Dock = DockStyle.Top;
        left.Margin = UiTheme.Spacing(0, 0, 8, 0); right.Margin = UiTheme.Spacing(8, 0, 0, 0);
        table.Controls.Add(left, 0, 0); table.Controls.Add(right, 1, 0); return table;
    }
    public static TableLayoutPanel Tools(Control flexible, params Control[] actions)
    {
        var bar = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = actions.Length + 1, RowCount = 1, Margin = UiTheme.Spacing(0, 0, 0, 14) };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        flexible.Dock = DockStyle.None;
        flexible.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        flexible.Margin = UiTheme.Spacing(0, 0, 10, 0);
        bar.Controls.Add(flexible, 0, 0);
        foreach (var action in actions)
        {
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            action.Anchor = AnchorStyles.Right;
            action.Margin = UiTheme.Spacing(8, 0, 0, 0);
            bar.Controls.Add(action, bar.Controls.Count, 0);
        }
        return bar;
    }
    public static EntryFrame Search(TextBox input)
    {
        var frame = new EntryFrame(input);
        frame.ColumnCount = 2;
        frame.ColumnStyles.Insert(0, new ColumnStyle(SizeType.AutoSize));
        frame.SetColumn(input, 1);
        var icon = Glyph("\uE721", 10);
        icon.ForeColor = UiTheme.Muted;
        icon.Margin = UiTheme.Spacing(2, 0, 12, 0);
        icon.Click += (_, _) => input.Focus();
        frame.Controls.Add(icon, 0, 0);
        input.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { input.Clear(); e.SuppressKeyPress = true; }
        };
        return frame;
    }
    public static TableLayoutPanel RecordHeading(string title, params Control[] actions)
    {
        var heading = Heading(title, 21);
        var bar = Tools(heading, actions);
        bar.Margin = UiTheme.Spacing(0, 0, 0, 12);
        return bar;
    }
    // Auto-sized rows keep wrapped text and actions reachable on small screens.
    // Give the table everything left in the native scroll viewport.
    public static void FillRecords(TableLayoutPanel page, Control table)
    {
        var viewport = page.Parent!;
        void Fit()
        {
            if (!page.Visible || !table.Visible || viewport.IsDisposed) return;
            int other = page.Controls.Cast<Control>().Where(c => c.Visible && c != table)
                .Sum(c => c.Height + c.Margin.Vertical);
            int height = Math.Max(UiTheme.Px(page, 168), viewport.ClientSize.Height - other - table.Margin.Vertical);
            if (table.Height != height) table.Height = height;
        }
        page.Layout += (_, _) => Fit();
        viewport.ClientSizeChanged += (_, _) => Fit();
        page.VisibleChanged += (_, _) => Fit();
    }
    public static FlowLayoutPanel Actions(params Control[] controls)
    {
        var flow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = UiTheme.Spacing(0, 6, 0, 0) };
        foreach (var control in controls) flow.Controls.Add(control); return flow;
    }
    public static EntryFrame Editor(TextBox editor, int height = 240, bool readOnly = false)
    {
        editor.Multiline = true; editor.ReadOnly = readOnly; editor.AcceptsReturn = true;
        editor.WordWrap = false; editor.ScrollBars = ScrollBars.Both; editor.Font = CodeFont();
        editor.MinimumSize = UiTheme.Size(0, 96); editor.HideSelection = false;
        return new EntryFrame(editor, true, height);
    }
    public static void FitToScreen(Form form, Size logicalMinimum)
    {
        if (form.IsDisposed) return;
        fontTrackers.GetValue(form, f => new ExplicitFonts(f)).Apply();
        if (form.WindowState != FormWindowState.Normal) return;
        Rectangle area = Screen.FromHandle(form.Handle).WorkingArea;
        // Content and font scales are independent. Shrinking spacing must not
        // make the fixed sidebar shorter than its text-sized navigation buttons.
        double minimumScale = Math.Max(UiTheme.ContentScale, .8 * UiTheme.FontPoints / 9.0) * form.DeviceDpi / 96.0;
        form.MinimumSize = new Size(Math.Min((int)Math.Ceiling(logicalMinimum.Width * minimumScale), area.Width),
            Math.Min((int)Math.Ceiling(logicalMinimum.Height * minimumScale), area.Height));
        int width = Math.Min(form.Width, area.Width), height = Math.Min(form.Height, area.Height);
        form.Bounds = new Rectangle(Math.Clamp(form.Left, area.Left, area.Right - width), Math.Clamp(form.Top, area.Top, area.Bottom - height), width, height);
    }
}
