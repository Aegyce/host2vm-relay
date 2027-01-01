namespace Host2VMRelay;

public sealed partial class MainForm
{
    private readonly List<NavigationButton> navigationButtons = new();
    private TableLayoutPanel? shellBody, sidebar, contentArea;
    private FlowLayoutPanel? navigation;
    private NavigationButton? aboutButton;
    private PageHeading? pageTitle;
    private bool changingShell;
    private bool shellLayoutReady;
    private int SidebarWidth => CompactNavigation ? 86 : 222;
    private bool CompactNavigation => ClientSize.Width < UiTheme.Px(this, 1030) && !SystemInformation.HighContrast;
    private const int OverviewPage = 0, ConnectionPage = 1, RulesPage = 2, ClashPage = 3,
        LogPage = 4, SettingsPage = 5, AboutPageIndex = 6;
    private readonly string[] PageTitles = { "概览", "虚拟机配置", "转发规则", "Clash 接入", "运行日志", "设置", "关于" };
    private static readonly string[] PageGlyphs = { "\uE80F", "\uE968", "\uE8FD", "\uE774", "\uE9D9", "\uE713", "\uE946" };

    private void BuildShell()
    {
        shellBody = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        shellBody.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, UiTheme.Units(222)));
        shellBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        shellBody.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sidebar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty,
            Padding = UiTheme.Spacing(7, 24, 7, 24), BackColor = UiTheme.Sidebar };
        sidebar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sidebar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sidebar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sidebar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        sidebar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        navigation = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, Margin = Padding.Empty, BackColor = UiTheme.Sidebar };
        sidebar.Controls.Add(new SlimScrollHost(navigation), 0, 0);
        modeButton.Name = "switchMode";
        modeButton.AccessibleName = $"当前为{ModeName}，切换模式";
        modeButton.Dock = DockStyle.Fill;
        modeButton.Margin = UiTheme.Spacing(4, 10, 4, 12);
        modeButton.Padding = UiTheme.Spacing(4, 8, 4, 8);
        modeButton.Click += (_, _) => SwitchMode();
        connectionTip.SetToolTip(modeButton, $"当前为{ModeName}。断开连接后可切换到{(settings.Standalone ? "Clash 分流" : "独立分流")}。");
        sidebar.Controls.Add(modeButton, 0, 1);
        state.Margin = UiTheme.Spacing(26, 6, 10, 14);
        sidebar.Controls.Add(state, 0, 2);
        for (int i = 0; i < PageTitles.Length; i++)
        {
            var button = new NavigationButton { PageIndex = i, Text = PageTitles[i], Glyph = PageGlyphs[i],
                AccessibleName = PageTitles[i], Name = "navigation-" + i };
            connectionTip.SetToolTip(button, button.Text);
            button.Click += (_, _) => SelectPage(button.PageIndex);
            navigationButtons.Add(button);
            if (i == AboutPageIndex)
            {
                aboutButton = button;
                sidebar.Controls.Add(button, 0, 3);
            }
            else navigation.Controls.Add(button);
        }
        contentArea = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            Margin = Padding.Empty, BackColor = UiTheme.Canvas };
        contentArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        contentArea.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        contentArea.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        contentArea.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        pageTitle = UiLayout.Heading(PageTitles[0], 21);
        pageTitle.Name = "pageTitle";
        pageTitle.Margin = UiTheme.Spacing(0, 0, 0, 16);
        contentArea.Controls.Add(pageTitle, 0, 0);
        contentArea.Controls.Add(pages, 0, 1);
        feed.Margin = UiTheme.Spacing(0, 10, 0, 0);
        feed.TextChanged += (_, _) => UpdateFeedbackVisibility();
        contentArea.Controls.Add(feed, 0, 2);
        shellBody.Controls.Add(sidebar, 0, 0);
        shellBody.Controls.Add(contentArea, 1, 0);
        Controls.Add(shellBody);
        pages.PrepareMotion += StartPageMotion;
        pages.Selecting += (_, _) => RefreshNavigation();
        SizeChanged += (_, _) => UpdateShellLayout();
        navigation.ClientSizeChanged += (_, _) => FitNavigation();
        navigation.Parent!.ClientSizeChanged += (_, _) => FitNavigation();
        HandleCreated += (_, _) => UiTheme.ApplyCaption(this);
    }
    private void StartPageMotion(int direction, List<PageHeading> headings)
    {
        int index = pages.SelectedIndex;
        var motion = pages.Motion;
        var viewport = pages.RectangleToScreen(pages.ClientRectangle);
        if (pageTitle!.Visible) motion.Add(pageTitle, 9);
        int row = -1, lastTop = int.MinValue;
        foreach (var heading in headings)
        {
            if (!heading.Visible || !heading.IsHandleCreated) continue;
            var bounds = heading.RectangleToScreen(heading.ClientRectangle);
            if (!viewport.IntersectsWith(bounds)) continue;
            if (bounds.Top != lastTop) { row++; lastTop = bounds.Top; }
            switch (index)
            {
                case OverviewPage: motion.Add(heading, row == 0 ? 14 : 9, Math.Min(row, 3) * 18); break;
                case ConnectionPage: motion.Add(heading, 6); break;
                case RulesPage: motion.Add(heading, row == 0 ? 10 : 5); break;
                case ClashPage:
                    if (settings.Standalone) motion.Add(heading, row == 0 ? 10 : 6);
                    else motion.Add(heading, 12, Math.Min(row, 3) * 24);
                    break;
                case LogPage: if (row == 0) motion.Add(heading, 6); break;
                case SettingsPage: motion.Add(heading, 8, row == 0 ? 0 : 30); break;
                case AboutPageIndex: if (row == 0) motion.Add(heading, 14); break;
            }
        }
        if (index == AboutPageIndex)
            motion.Detail = remaining => { logo.Inset = remaining; logo.Invalidate(); };
        motion.Start(navigationButtons[index], direction);
    }
    private void UpdateFeedbackVisibility() =>
        feed.Visible = feed.Text.Length != 0 && (pages.SelectedIndex != OverviewPage || feed.Text != overviewDetail.Text);

    private void SelectPage(int index)
    {
        if (index == AboutPageIndex && pages.SelectedIndex != AboutPageIndex) aboutReturnPage = pages.SelectedIndex;
        if (index < 0 || index >= pages.PageCount) return;
        pages.SelectedIndex = index;
    }
    private void RefreshNavigation()
    {
        int index = pages.SelectedIndex;
        if (index < 0 || pageTitle is null) return;
        pageTitle.Text = PageTitles[index];
        pageTitle.Visible = index is not RulesPage and not LogPage;
        UpdateFeedbackVisibility();
        if (index == OverviewPage) RefreshOverview();
        foreach (var button in navigationButtons) button.Selected = button.PageIndex == index;
        if (navigationButtons[index].Parent == navigation) navigation!.ScrollControlIntoView(navigationButtons[index]);
    }
    private void FitNavigation()
    {
        if (navigation is null || !shellLayoutReady) return;
        int gap = UiTheme.Px(this, 5);
        int width = Math.Max(1, navigation.ClientSize.Width);
        int available = Math.Min(navigation.ClientSize.Height, navigation.Parent!.ClientSize.Height);
        int height = Math.Clamp(available / AboutPageIndex - gap,
            UiTheme.Px(this, 39), UiTheme.Px(this, 50));
        foreach (NavigationButton item in navigation.Controls) item.Size = new Size(width, height);
    }
    private void UpdateShellLayout()
    {
        if (!shellLayoutReady || changingShell || shellBody is null || contentArea is null) return;
        changingShell = true;
        try
        {
            shellBody.ColumnStyles[0].Width = UiTheme.Px(this, SidebarWidth);
            bool compact = CompactNavigation;
            state.Visible = !compact;
            modeButton.Text = compact ? (settings.Standalone ? "独立" : "Clash") + "\n切换" : ModeName + "  ·  切换";
            foreach (var button in navigationButtons)
            {
                button.Compact = compact;
                if (button == aboutButton)
                    button.Size = new Size(UiTheme.Px(this, SidebarWidth - 27), UiTheme.Px(this, 50));
                button.Margin = new Padding(0, 0, 0, UiTheme.Px(this, 5));
            }
            FitNavigation();
            contentArea.Padding = new Padding(UiTheme.Px(this, 28), UiTheme.Px(this, 24), UiTheme.Px(this, 20), UiTheme.Px(this, 20));
        }
        finally { changingShell = false; }
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (pages.SelectedIndex == AboutPageIndex && keyData == (Keys.Alt | Keys.Left)) { SelectPage(aboutReturnPage); return true; }
        for (int i = 0; i < PageTitles.Length; i++) if (keyData == (Keys.Alt | (Keys)((int)Keys.D0 + i))) { SelectPage(i); return true; }
        if (keyData == (Keys.Control | Keys.Tab)) { SelectPage((pages.SelectedIndex + 1) % pages.PageCount); return true; }
        if (keyData == (Keys.Control | Keys.Shift | Keys.Tab)) { SelectPage((pages.SelectedIndex + pages.PageCount - 1) % pages.PageCount); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
