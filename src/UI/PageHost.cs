namespace Host2VMRelay;

/// <summary>
/// Owns the persistent application pages. Navigation lives in the shell, so a
/// native tab window (and its hidden header/display-rectangle bookkeeping) is
/// unnecessary. Switching visibility preserves each page's input and scroll.
/// </summary>
internal sealed class PageHost : Panel
{
    private readonly List<Panel> pages = new();
    private readonly PageFade fade = new();
    private int selectedIndex = -1;
    public IReadOnlyList<Panel> Pages => pages;
    public int PageCount => pages.Count;
    public event EventHandler? SelectedIndexChanged;
    public event EventHandler? Selecting;

    // Showing a parent raises visibility changes throughout its subtree. Batch
    // auto-size calculations from the innermost tables out to the page.
    private void ShowPage(Panel page)
    {
        var tables = new List<TableLayoutPanel>();
        void Suspend(Control control)
        {
            if (control is TableLayoutPanel table) { tables.Add(table); table.SuspendLayout(); }
            if (!control.HasChildren) return;
            foreach (Control child in control.Controls) Suspend(child);
        }
        try
        {
            Suspend(page);
            page.Bounds = ClientRectangle;
            page.Show();
        }
        finally
        {
            for (int i = tables.Count - 1; i >= 0; i--) tables[i].ResumeLayout(true);
        }
    }

    public PageHost()
    {
        Dock = DockStyle.Fill; Margin = Padding.Empty;
        BackColor = UiTheme.Canvas; TabStop = false;
        Controls.Add(fade);
    }

    public void AddPage(Panel page)
    {
        page.Dock = DockStyle.Fill; page.Visible = false;
        pages.Add(page); Controls.Add(page);
        if (selectedIndex < 0) SelectedIndex = 0;
    }

    public int SelectedIndex
    {
        get => selectedIndex;
        set
        {
            if (value < 0 || value >= pages.Count) throw new ArgumentOutOfRangeException(nameof(value));
            if (value == selectedIndex) return;
            bool animate = selectedIndex >= 0 && Visible && IsHandleCreated && PageFade.AnimationAllowed;
            int direction = Math.Sign(value - selectedIndex);
            fade.Stop();
            SuspendLayout();
            try
            {
                if (selectedIndex >= 0) pages[selectedIndex].Hide();
                selectedIndex = value;
                // Set the title and footer before sizing the destination.
                Selecting?.Invoke(this, EventArgs.Empty);
                ShowPage(pages[value]);
            }
            finally { ResumeLayout(true); }
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            if (animate) fade.Start(pages[value], direction);
        }
    }

    internal bool IsTransitioning => fade.IsRunning;

    protected override void OnVisibleChanged(EventArgs e)
    {
        if (!Visible) fade.Stop();
        base.OnVisibleChanged(e);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        fade.Stop();
        base.OnSizeChanged(e);
    }
}
