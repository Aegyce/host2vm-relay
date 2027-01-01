namespace Host2VMRelay;

// A parent visibility change normally propagates through every native child
// and remeasures every AutoSize table. Reuse the arranged subtree only when
// nothing changed while it was hidden. Real hide events still reset hover,
// focus and scrollbar state.
internal sealed class PageSurface : Panel
{
    private bool reuse, ready, tracked;
    private int dpi;
    private Size arranged;

    protected override void OnVisibleChanged(EventArgs e)
    {
        if (!reuse) base.OnVisibleChanged(e);
    }

    private void Changed(object? sender, EventArgs e)
    {
        if (!Visible) ready = false;
    }

    private void Track(Control control)
    {
        if (control is Label or Button) control.TextChanged += Changed;
        if (control is TableLayoutPanel or FlowLayoutPanel) control.Layout += Changed;
        if (control.HasChildren)
            foreach (Control child in control.Controls) Track(child);
    }

    internal void RememberLayout()
    {
        if (!Visible || !IsHandleCreated) return;
        if (!tracked) { Track(this); tracked = true; }
        arranged = Size;
        dpi = DeviceDpi;
        ready = true;
    }

    internal void Present(Rectangle bounds)
    {
        if (ready && IsHandleCreated && arranged == bounds.Size && Size == arranged && DeviceDpi == dpi)
        {
            reuse = true;
            try { Show(); }
            finally { reuse = false; }
            return;
        }

        var tables = new List<TableLayoutPanel>();
        void Suspend(Control parent)
        {
            if (parent is TableLayoutPanel table) { tables.Add(table); table.SuspendLayout(); }
            if (parent.HasChildren)
                foreach (Control child in parent.Controls) Suspend(child);
        }
        try
        {
            Suspend(this);
            Bounds = bounds;
            Show();
        }
        finally
        {
            for (int i = tables.Count - 1; i >= 0; i--) tables[i].ResumeLayout(true);
        }
        RememberLayout();
    }
}

internal sealed class PageHost : Panel
{
    private readonly List<PageSurface> pages = new();
    internal PageMotion Motion { get; } = new();
    public event Action<int, int>? Leaving;
    public event Action? PrepareMotion;
    internal bool AnimateSelection { get; private set; }
    private readonly System.Windows.Forms.Timer prepare = new() { Interval = 40 };
    private Func<int, int>? extraHeight;
    private int next;
    internal bool Preparing => prepare.Enabled;
    private int selectedIndex = -1;
    public IReadOnlyList<PageSurface> Pages => pages;
    public int PageCount => pages.Count;
    public event EventHandler? SelectedIndexChanged;
    public event EventHandler? Selecting;

    public PageHost()
    {
        Dock = DockStyle.Fill; Margin = Padding.Empty;
        BackColor = UiTheme.Canvas; TabStop = false;
        prepare.Tick += (_, _) => PrepareNext();
    }

    public void AddPage(PageSurface page)
    {
        page.Dock = DockStyle.Fill; page.Visible = false;
        pages.Add(page); Controls.Add(page);
        if (selectedIndex < 0) SelectedIndex = 0;
    }

    // Only prepare after the window opens, never on a tray-only launch.
    // Yield to input and paint between pages and during every transition.
    internal void Prepare(Func<int, int> height)
    {
        pages[selectedIndex].RememberLayout();
        extraHeight = height;
        UpdatePreparation();
    }

    internal void UpdatePreparation()
    {
        if (!IsDisposed && !Disposing)
            prepare.Enabled = extraHeight != null && Visible && FindForm()?.WindowState != FormWindowState.Minimized;
    }

    private void PrepareNext()
    {
        if (IsTransitioning || extraHeight == null) return;
        while (next < pages.Count && (next == selectedIndex || pages[next].IsHandleCreated)) next++;
        if (next == pages.Count) { prepare.Stop(); extraHeight = null; return; }
        int index = next++;
        var page = pages[index];
        SuspendLayout();
        try
        {
            page.SendToBack();
            page.Present(new Rectangle(0, 0, Width, Height + extraHeight(index)));
        }
        finally { page.Hide(); ResumeLayout(true); }
    }

    public int SelectedIndex
    {
        get => selectedIndex;
        set
        {
            if (value < 0 || value >= pages.Count) throw new ArgumentOutOfRangeException(nameof(value));
            if (value == selectedIndex) return;
            int previous = selectedIndex;
            AnimateSelection = previous >= 0 && Visible && IsHandleCreated && PageMotion.AnimationAllowed;
            Motion.Stop(settle: !AnimateSelection);
            if (AnimateSelection) Leaving?.Invoke(previous, value);
            SuspendLayout();
            try
            {
                selectedIndex = value;
                Selecting?.Invoke(this, EventArgs.Empty);
                pages[value].SendToBack();
                pages[value].Present(ClientRectangle);
                if (previous >= 0) pages[previous].Hide();
            }
            finally { ResumeLayout(true); }
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            if (AnimateSelection) PrepareMotion?.Invoke();
            AnimateSelection = false;
        }
    }

    internal bool IsTransitioning => Motion.IsRunning;

    protected override void OnVisibleChanged(EventArgs e)
    {
        if (!Visible) Motion.Stop();
        UpdatePreparation();
        base.OnVisibleChanged(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { prepare.Dispose(); Motion.Dispose(); }
        base.Dispose(disposing);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        if (!AnimateSelection) Motion.Stop();
        base.OnSizeChanged(e);
    }
}
