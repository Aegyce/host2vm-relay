namespace Host2VMRelay;

public sealed partial class MainForm
{
    private readonly Label overviewTitle = UiLayout.Heading("连接你的虚拟机", 20);
    private readonly Label overviewDetail = UiLayout.Help("");
    private readonly Label hostSummary = UiLayout.Help("");
    private readonly Label rulesSummary = UiLayout.Help("");
    private readonly Label statusGlyph = UiLayout.Glyph("\uE968", 22);
    private readonly ActionButton quickConnect = UiLayout.Primary("配置连接", 140);
    private readonly ActionButton quickDisconnect = UiLayout.Button("断开连接", 120);

    private void BuildOverview()
    {
        var page = PageContent("概览");
        var hero = new CardPanel { ColumnCount = 2, RowCount = 1, Padding = UiTheme.Spacing(26),
            Margin = UiTheme.Spacing(0, 0, 0, 16), AccessibleRole = AccessibleRole.Grouping, AccessibleName = "中继状态" };
        hero.ColumnStyles[0] = new ColumnStyle(SizeType.AutoSize);
        hero.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        hero.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        statusGlyph.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        statusGlyph.Margin = UiTheme.Spacing(0, 5, 34, 0);
        statusGlyph.ForeColor = UiTheme.Accent;
        hero.Controls.Add(statusGlyph, 0, 0);
        var body = UiLayout.Stack();
        UiLayout.Add(body, overviewTitle);
        UiLayout.Add(body, overviewDetail);
        quickConnect.Name = "quickConnect";
        quickConnect.Click += async (_, _) =>
        {
            if (NeedsConfiguration) SelectPage(ConnectionPage);
            else await Connect();
        };
        quickDisconnect.Enabled = false;
        quickDisconnect.Click += async (_, _) => await Stop();
        UiLayout.Add(body, UiLayout.Actions(quickConnect, quickDisconnect));
        connectionLoad.Margin = UiTheme.Spacing(0, 16, 0, 0);
        connectionLoad.Visible = false;
        UiLayout.Add(body, connectionLoad);
        hero.Controls.Add(body, 1, 0);
        UiLayout.Add(page, hero);
        UiLayout.Add(page, UiLayout.Heading("中继设置", 16));
        AddShortcut(ConnectionPage, "虚拟机连接", hostSummary, "管理连接");
        AddShortcut(RulesPage, "转发规则", rulesSummary, "编辑规则");
        AddShortcut(ClashPage, "Clash 接入", UiLayout.Help("生成扩展脚本，配置 TUN 或检测路由。"), "接入与检测");
        AddShortcut(SettingsPage, "定时连接", scheduleOverview, "设置时段");

        void AddShortcut(int index, string title, Label summary, string caption)
        {
            var button = UiLayout.Button(caption, 136);
            button.Name = "shortcut-" + index;
            button.Click += (_, _) => SelectPage(index);
            UiLayout.Add(page, UiLayout.Row(title, summary, button, PageGlyphs[index]));
        }
    }
    private bool NeedsConfiguration => !System.Net.IPAddress.TryParse(host.Text.Trim(), out _)
        || string.IsNullOrWhiteSpace(user.Text)
        || (auth.SelectedIndex == 1 ? string.IsNullOrWhiteSpace(keyPath.Text) : secret.TextLength == 0);

    private void RefreshOverview()
    {
        bool configure = NeedsConfiguration;
        hostSummary.Text = string.IsNullOrWhiteSpace(user.Text) || string.IsNullOrWhiteSpace(host.Text)
            ? "尚未配置 SSH 连接" : $"{user.Text.Trim()}@{host.Text.Trim()}  ·  SSH {port.Value}  ·  SOCKS5 {socksPort.Value}";
        quickConnect.Text = quickConnect.AccessibleName = configure ? "配置连接" : "连接虚拟机";
        if (state.Text == "● 未连接")
        {
            overviewTitle.Text = configure ? "连接你的虚拟机" : "虚拟机尚未连接";
            overviewDetail.Text = configure ? "先填写 SSH 登录信息，再选择需要经过虚拟机的域名和 IP。"
                : "连接后，匹配转发规则的流量会优先经虚拟机访问。";
        }
    }

    private void ShowConnectionState(string caption, Color color, string detail, string? tooltip = null)
    {
        // The sidebar is narrow. Keep protocol details in the overview and tooltip.
        state.Text = caption.Split(" · ", 2)[0];
        state.ForeColor = color;
        state.AccessibleDescription = tooltip ?? detail;
        connectionTip.SetToolTip(state, state.AccessibleDescription);
        overviewTitle.Text = caption.TrimStart('●', ' ');
        statusGlyph.ForeColor = color;
        overviewDetail.Text = detail;
        feed.Text = detail;
        UpdateFeedbackVisibility();
    }
}
