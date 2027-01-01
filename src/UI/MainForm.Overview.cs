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
        overviewTitle.Margin = UiTheme.Spacing(0, 0, 0, 14);
        connectionLoad.Margin = UiTheme.Spacing(0, 16, 0, 0);
        connectionLoad.Visible = false;
        UiLayout.Add(body, connectionLoad);
        hero.Controls.Add(body, 1, 0);
        UiLayout.Add(page, hero);
        var integration = settings.Standalone
            ? Shortcut(ClashPage, "独立分流", tunnelStatus, "组件与检测")
            : Shortcut(ClashPage, "Clash 接入", UiLayout.Help("生成脚本，检查分流是否生效。"), "接入与检测");
        UiLayout.Add(page, Shortcuts(
            Shortcut(ConnectionPage, "虚拟机", hostSummary, "管理连接"),
            Shortcut(RulesPage, "转发规则", rulesSummary, "编辑规则")));
        UiLayout.Add(page, Shortcuts(integration,
            Shortcut(SettingsPage, "定时连接", scheduleOverview, "设置时段")));

        Control Shortcuts(Control left, Control right)
        {
            var pair = UiLayout.Pair(left, right);
            pair.RowCount = 2;
            pair.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            pair.ClientSizeChanged += (_, _) =>
            {
                bool stack = pair.Width < UiTheme.Px(pair, 760);
                if (stack == (pair.GetRow(right) == 1)) return;
                pair.SuspendLayout();
                pair.SetCellPosition(right, stack ? new(0, 1) : new(1, 0));
                pair.SetColumnSpan(left, stack ? 2 : 1);
                pair.SetColumnSpan(right, stack ? 2 : 1);
                left.Margin = stack ? new Padding(0, 0, 0, UiTheme.Px(pair, 10))
                    : new Padding(0, 0, UiTheme.Px(pair, 6), 0);
                right.Margin = stack ? Padding.Empty : new Padding(UiTheme.Px(pair, 6), 0, 0, 0);
                pair.ResumeLayout(true);
            };
            return pair;
        }

        Control Shortcut(int index, string title, Label summary, string caption)
        {
            var button = UiLayout.Button(caption, 112);
            button.Name = "shortcut-" + index;
            button.Click += (_, _) => SelectPage(index);
            var card = new CardPanel { AccessibleName = title };
            var heading = UiLayout.Heading(title, 15);
            var line = UiLayout.Tools(heading, button);
            line.Margin = UiTheme.Spacing(0, 0, 0, 12);
            UiLayout.Add(card, line);
            UiLayout.Add(card, summary);
            return card;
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
                : settings.Standalone ? "独立分流 · 连接后，应用无需设置代理，命中的目标自动经虚拟机访问。"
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
