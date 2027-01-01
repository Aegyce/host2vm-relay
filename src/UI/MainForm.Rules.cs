namespace Host2VMRelay;

public sealed partial class MainForm
{
    private void BuildRules()
    {
        var page = PageContent("转发规则");
        var summary = UiLayout.Help(""); summary.Name = "ruleSummary";
        var search = new TextBox { Name = "ruleSearch", PlaceholderText = "搜索域名、IP 或网段", AccessibleName = "搜索规则" };
        var kind = new RecordFilter("ruleKind", "按类型筛选", "全部类型", "精确域名", "域名及子域", "IP 地址", "网段", "格式错误");
        var add = UiLayout.Primary("＋ 添加规则", 113); add.Name = "addRule";
        var batch = UiLayout.Button("批量编辑", 96); batch.Name = "bulkRules";
        var help = UiLayout.Button("说明", 72); help.Name = "ruleHelp";
        connectionTip.SetToolTip(help, settings.Standalone ? "查看填写示例和分流说明" : "查看填写示例和 Clash 规则应用情况");
        var heading = UiLayout.RecordHeading("转发规则", help, batch, add);
        var list = new RecordList(true);
        var table = list.BuildTable();
        var edit = UiLayout.Button("编辑", 59); edit.Name = "editRule";
        var delete = UiLayout.Button("删除", 59); delete.Name = "deleteRules";
        var all = UiLayout.Button("全选", 80); all.Name = "selectRules";
        var sort = UiLayout.Button("原始顺序", 112); sort.Name = "sortRules";
        var undo = UiLayout.Button("撤销", 59); undo.Name = "undoRules";
        var copy = UiLayout.Button("复制", 59);
        var save = UiLayout.Primary("保存规则", 98); save.Name = "saveRules";
        var tools = UiLayout.Tools(UiLayout.Search(search), kind, sort, all);
        var footer = UiLayout.Tools(summary, edit, delete, undo, copy, save);
        footer.Margin = UiTheme.Spacing(0, 18, 0, 0);
        footer.RowCount = 2;
        footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        footer.ClientSizeChanged += (_, _) =>
        {
            bool compact = footer.ClientSize.Width < UiTheme.Px(footer, 675);
            if (compact == (footer.GetRow(summary) == 1)) return;
            footer.SuspendLayout();
            footer.SetRow(summary, compact ? 1 : 0);
            footer.SetColumnSpan(summary, compact ? footer.ColumnCount : 1);
            footer.ResumeLayout(true);
        };
        var input = new TextBox { Name = "ruleValue", AccessibleName = "转发目标", PlaceholderText = "例如 *.example.com 或 10.20.0.0/16" };
        var prompt = UiLayout.Help("");
        var cancel = UiLayout.Button("取消", 84); cancel.Name = "cancelRule";
        var apply = UiLayout.Primary("添加", 104); apply.Name = "applyRule";
        var form = UiLayout.Card("添加规则", "每次输入一个域名、IP 或网段。类型将自动识别。",
            new EntryFrame(input) { Margin = UiTheme.Spacing(0, 0, 0, 16) }, UiLayout.Tools(prompt, cancel, apply));
        var invalid = UiLayout.Help("");
        invalid.Visible = false;
        invalid.ForeColor = UiTheme.Failure;
        var bulk = UiLayout.Card("批量编辑", "每行一个目标，# 开头的注释会保留。保存前可以切回列表核对。",
            UiLayout.Editor(ruleText, 315), invalid);
        ruleText.AccessibleName = "转发规则编辑器";
        ruleText.MaxLength = int.MaxValue;
        var confirm = UiLayout.Primary("确认删除", 120); confirm.Name = "confirmDelete";
        var keep = UiLayout.Button("取消", 80);
        var impact = UiLayout.Help("");
        var removal = UiLayout.Tools(impact, keep, confirm);
        var guide = UiLayout.Stack();
        UiLayout.Add(guide, UiLayout.Card("填写示例", "精确域名  code.example.com    ·    域名及子域  *.example.com\n单个 IP  10.20.30.40    ·    网段  10.20.30.0/24",
            UiLayout.Help(settings.Standalone ? "保存后自动更新独立分流。重新加载时，已有连接可能需要重试。虚拟机地址始终排除。" : "不填写协议、端口或路径。保存后无需重新粘贴脚本，服务模式可能需要在 Clash 中重新应用配置。")));
        if (!settings.Standalone) UiLayout.Add(guide, BuildClashRuleStatus());
        guide.Visible = false;
        help.Click += (_, _) =>
        {
            guide.Visible = !guide.Visible;
            help.Text = help.AccessibleName = guide.Visible ? "收起" : "说明";
        };
        foreach (var item in new Control[] { heading, guide, tools, form, removal, table, bulk, footer }) UiLayout.Add(page, item);
        UiLayout.FillRecords(page, table);
        form.Visible = removal.Visible = bulk.Visible = false;

        var rows = new List<DisplayRow>();
        var snapshots = new List<string>();
        void Remember(string text)
        {
            if (snapshots.Count == 30) snapshots.RemoveAt(0);
            snapshots.Add(text);
        }
        string beforeBulk = "", status = "";
        int order = 0, editing = -1;
        bool bulkMode = false, selecting = false;
        int[] deleting = Array.Empty<int>();
        string[] Lines() => ruleText.Text.Replace("\r", "").Split('\n');
        // Canonical target -> sole source line, or -2 for duplicates from a bulk draft.
        // -1 is reserved for creation, so it must never match a stored owner.
        var owners = new Dictionary<string, int>(StringComparer.Ordinal);
        void Selected()
        {
            if (selecting) return;
            int n = list.SelectedIndices.Count;
            edit.Enabled = n == 1; delete.Enabled = n > 0; all.Enabled = list.Items.Count != 0;
            all.Text = all.AccessibleName = n > 0 && n == list.Items.Count ? "取消全选" : "全选";
            copy.ClearFeedback();
            copy.AccessibleName = n > 0 ? "复制所选" : "复制全部";
            connectionTip.SetToolTip(copy, copy.AccessibleName);
            string scope = list.Items.Count < rows.Count ? $" · 匹配 {list.Items.Count}" : "";
            summary.Text = status + scope + (n > 0 ? $" · 已选 {n}" : "");
        }
        void Filter()
        {
            string query = search.Text.Trim();
            string? type = kind.SelectedIndex == 0 ? null : kind.Text;
            var matches = rows.Where(r => (type == null || r.Kind == type)
                && r.Value.Contains(query, StringComparison.OrdinalIgnoreCase));
            if (order == 1) matches = matches.OrderBy(r => r.Value, StringComparer.OrdinalIgnoreCase);
            if (order == 2) matches = matches.OrderByDescending(r => r.Value, StringComparer.OrdinalIgnoreCase);
            list.Replace(matches.ToArray(), rows.Count == 0 ? "还没有规则\n点击「添加规则」或批量粘贴目标" : "没有匹配的规则\n请调整搜索词或类型");
            Selected();
        }
        void RefreshRules()
        {
            string draft = ruleText.Text;
            bool dirty = draft.Replace("\r", "") != settings.Rules.Replace("\r", "");
            rows.Clear();
            owners.Clear();
            string? error = null;
            int index = -1;
            foreach (string raw in draft.Split('\n'))
            {
                index++;
                string value = raw.Trim();
                if (value.Length == 0 || value.StartsWith('#')) continue;
                string type;
                try
                {
                    string key = Rules.CompileTarget(value);
                    if (!owners.TryAdd(key, index)) owners[key] = -2;
                    type = key.StartsWith("DOMAIN-SUFFIX,", StringComparison.Ordinal) ? "域名及子域"
                        : key.StartsWith("DOMAIN,", StringComparison.Ordinal) ? "精确域名"
                        : value.Contains('/') ? "网段" : "IP 地址";
                }
                catch (FormatException ex) { error ??= ex.Message; type = "格式错误"; }
                if (!bulkMode) rows.Add(new DisplayRow(index, value, type, Tone: type == "格式错误" ? UiTheme.Failure : UiTheme.Accent));
            }
            status = rulesSummary.Text = summary.Text = error != null ? "规则格式待修正"
                : $"{owners.Count} 条规则 · " + (dirty ? "未保存" : "已保存");
            summary.ForeColor = error != null ? UiTheme.Warning : dirty ? UiTheme.Accent : UiTheme.Muted;
            invalid.Visible = error != null;
            if (error != null) invalid.Text = error.Length > 120 ? error[..120] + "…" : error;
            save.Enabled = dirty && error == null;
            undo.Enabled = bulkMode ? draft != beforeBulk : dirty || snapshots.Count > 0;
            copy.Enabled = draft.Length > 0;
            if (!bulkMode) Filter();
        }
        void Change(string text)
        {
            if (text == ruleText.Text) return;
            Remember(ruleText.Text);
            ruleText.Text = text;
        }
        void Mode(bool entry, bool removing)
        {
            form.Visible = entry;
            removal.Visible = removing;
            // Keep headings and empty-state text in the current palette. Disabling
            // their parent would let Windows paint them black on dark surfaces.
            bool browsing = !entry && !removing;
            help.Enabled = batch.Enabled = add.Enabled = list.Enabled = browsing;
            tools.Visible = footer.Visible = browsing;
            table.Visible = browsing || list.Items.Count > 0;
            if (!browsing && guide.Visible) { guide.Visible = false; help.Text = help.AccessibleName = "说明"; }
        }
        void BeginEdit(bool create)
        {
            if (!create && list.SelectedIndices.Count != 1) return;
            editing = create ? -1 : list.Selection.Single().Id;
            form.Controls.OfType<Label>().First().Text = create ? "添加规则" : "编辑规则";
            apply.Text = apply.AccessibleName = create ? "添加" : "应用修改";
            prompt.Text = "修改将在保存规则后生效。";
            prompt.ForeColor = UiTheme.Muted;
            input.Text = create ? "" : Lines()[editing].Trim();
            Mode(true, false);
            input.Focus(); input.SelectAll();
        }
        void ApplyEdit()
        {
            string value = input.Text.Trim();
            try
            {
                if (value.Length == 0 || value.StartsWith('#')) throw new FormatException("请输入转发目标。");
                if (owners.TryGetValue(Rules.CompileTarget(value), out int owner) && owner != editing)
                    throw new FormatException("已有相同规则，请修改目标。");
                var lines = Lines().ToList();
                if (editing >= 0) lines[editing] = value;
                else if (lines[^1] == "") lines[^1] = value;
                else lines.Add(value);
                Mode(false, false);
                search.Clear(); kind.SelectedIndex = 0;
                Change(string.Join(Environment.NewLine, lines));
                int target = editing >= 0 ? editing : lines.Count - 1;
                list.SelectedIndex = list.Items.Cast<DisplayRow>().ToList().FindIndex(row => row.Id == target);
                list.Focus();
            }
            catch (FormatException ex) { prompt.ForeColor = UiTheme.Failure; prompt.Text = ex.Message; input.Focus(); }
        }
        void DeleteSelected()
        {
            deleting = list.Selection.Select(r => r.Id).ToArray();
            if (deleting.Length == 0) return;
            impact.Text = $"删除所选 {deleting.Length} 条规则？保存后生效。";
            Mode(false, true); keep.Focus();
        }
        search.TextChanged += (_, _) => Filter();
        kind.SelectedIndexChanged += (_, _) => Filter();
        list.SelectedIndexChanged += (_, _) => Selected();
        add.Click += (_, _) => BeginEdit(true);
        edit.Click += (_, _) => BeginEdit(false);
        list.DoubleClick += (_, _) => BeginEdit(false);
        apply.Click += (_, _) => ApplyEdit();
        cancel.Click += (_, _) => Mode(false, false);
        keep.Click += (_, _) => Mode(false, false);
        delete.Click += (_, _) => DeleteSelected();
        confirm.Click += (_, _) =>
        {
            var remove = deleting.ToHashSet();
            Mode(false, false);
            Change(string.Join(Environment.NewLine, Lines().Where((_, i) => !remove.Contains(i))));
        };
        input.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplyEdit(); }
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Mode(false, false); }
        };
        all.Click += (_, _) =>
        {
            selecting = true; list.BeginUpdate();
            try
            {
                if (list.SelectedIndices.Count == list.Items.Count) list.ClearSelected();
                else for (int i = 0; i < list.Items.Count; i++) list.SetSelected(i, true);
            }
            finally { list.EndUpdate(); selecting = false; Selected(); }
        };
        list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) { e.SuppressKeyPress = true; DeleteSelected(); }
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; BeginEdit(false); }
            if (e.Control && e.KeyCode == Keys.A) { e.SuppressKeyPress = true; if (list.SelectedIndices.Count < list.Items.Count) all.PerformClick(); }
            if (e.Control && e.KeyCode == Keys.C) { e.SuppressKeyPress = true; if (list.SelectedIndices.Count > 0) copy.PerformClick(); }
        };
        sort.Click += (_, _) => { order = (order + 1) % 3; sort.Text = new[] { "原始顺序", "目标 ↑", "目标 ↓" }[order]; Filter(); };
        batch.Click += (_, _) =>
        {
            bulkMode = !bulkMode;
            if (bulkMode) beforeBulk = ruleText.Text;
            else if (beforeBulk != ruleText.Text) Remember(beforeBulk);
            batch.Text = bulkMode ? "返回列表" : "批量编辑";
            add.Visible = tools.Visible = table.Visible = edit.Visible = delete.Visible = !bulkMode;
            copy.ClearFeedback();
            copy.AccessibleName = "复制全部";
            connectionTip.SetToolTip(copy, copy.AccessibleName);
            bulk.Visible = bulkMode;
            if (bulkMode) ruleText.Focus();
            RefreshRules();
        };
        undo.Click += (_, _) =>
        {
            if (bulkMode) ruleText.Text = beforeBulk;
            else if (snapshots.Count > 0)
            {
                string previous = snapshots[^1];
                snapshots.RemoveAt(snapshots.Count - 1);
                ruleText.Text = previous;
            }
            else ruleText.Text = settings.Rules.Replace("\n", Environment.NewLine);
        };
        save.Click += (_, _) =>
        {
            try
            {
                settings = settings.SaveUpdated(candidate => candidate.Rules = ruleText.Text.Replace("\r", ""));
                snapshots.Clear();
                beforeBulk = ruleText.Text;
                RefreshRules();
                save.ShowFeedback("✓ 已保存");
                if (settings.Standalone)
                {
                    Log("独立分流规则已保存。" + (session == null ? "连接时生效。" : "正在更新分流。"));
                    _ = PollNetworkAsync();
                    return;
                }
                try { ApplyRouteFiles(); Log("规则已保存，已提交 Clash 规则同步。"); }
                catch (Exception ex) { Error(new IOException("规则已保存，但同步到 Clash 失败。连接期间将自动重试。", ex)); }
            }
            catch (Exception ex) { Error(ex); }
        };
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(!bulkMode && list.SelectedIndices.Count > 0
                    ? string.Join(Environment.NewLine, list.Selection.Select(row => row.Value)) : ruleText.Text);
                copy.ShowFeedback("✓");
            }
            catch (Exception ex) { Error(ex); }
        };
        ruleText.TextChanged += (_, _) => { save.ClearFeedback(); RefreshRules(); };
        RefreshRules();
    }
}
