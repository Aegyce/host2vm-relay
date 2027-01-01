namespace Host2VMRelay;

public sealed partial class MainForm
{
    private void VerifyRuleActions(UiAcceptance audit)
    {
        var page = pages.Pages[RulesPage];
        T Get<T>(string name) where T : Control => page.Controls.Find(name, true).OfType<T>().Single();
        void Click(string name) => Get<Button>(name).PerformClick();
        var rows = Get<RecordList>("ruleRows");
        var input = Get<TextBox>("ruleValue");
        ruleText.Text = "# preserved\r\napp.example.com\r\n10.0.0.0/8";
        Click("addRule");
        input.Text = "APP.EXAMPLE.COM"; Click("applyRule");
        audit.Check(input.Visible && rows.Items.Count == 2, "normalized duplicates remain in the edit form");
        input.Text = "192.0.2.8"; Click("applyRule");
        audit.Check(rows.Items.Count == 3 && rows.Selection.Single().Value == "192.0.2.8", "create selects the new rule");
        Click("editRule"); input.Text = "*.corp.example"; Click("applyRule");
        audit.Check(ruleText.Text.Contains("*.corp.example") && !ruleText.Text.Contains("192.0.2.8"), "update replaces only the selected rule");
        Get<TextBox>("ruleSearch").Text = "example";
        Click("sortRules"); Click("selectRules");
        audit.Check(rows.SelectedIndices.Count == 2, "select all only includes filtered rules");
        Click("deleteRules");
        audit.Check(ruleText.Text.Contains("app.example.com"), "deletion awaits confirmation");
        Click("confirmDelete");
        audit.Check(ruleText.Text == "# preserved\r\n10.0.0.0/8", "bulk delete preserves comments and filtered-out rules");
        Click("undoRules");
        audit.Check(rows.Items.Count == 2, "undo restores deleted rules");
        Get<TextBox>("ruleSearch").Clear();
        string saved = settings.Rules;
        Click("saveRules");
        audit.Check(Settings.Load().Rules == ruleText.Text.Replace("\r", "") && !Get<Button>("saveRules").Enabled,
            "save persists edited rules in the isolated profile");
        ruleText.Text = saved.Replace("\n", Environment.NewLine);
        Click("saveRules");
        Click("sortRules"); Click("sortRules");
    }

    private void VerifyLogActions(UiAcceptance audit)
    {
        var page = pages.Pages[LogPage];
        var list = page.Controls.Find("logRows", true).OfType<RecordList>().Single();
        var search = page.Controls.Find("logSearch", true).OfType<TextBox>().Single();
        for (int i = 0; i < 40; i++) Log("INFO TCP  192.0.2." + i);
        Log("WARNING UDP 健康检查延迟");
        refreshLog();
        UiAcceptance.Settle(this);
        audit.Check(list.Items.Count == 41 && list.TopIndex > 0 && ((DisplayRow)list.Items[^1]).Kind == "警告", "logs follow newest row at bottom");
        list.ScrollTo(0);
        audit.Check(pauseLogDisplay, "scrolling back suspends follow mode");
        search.Text = "UDP";
        audit.Check(list.Items.Count == 1, "log search filters the snapshot");
        list.SelectedIndex = 0;
        audit.Check(page.Controls.Find("logDetail", true).Single().Text.Contains("WARNING"), "selection exposes original text");
        page.Controls.Find("latestLog", true).OfType<Button>().Single().PerformClick();
        audit.Check(!pauseLogDisplay && search.Text == "" && list.TopIndex > 0, "return to latest restores follow mode");
    }

    private void SeedPreviewLog()
    {
        journal.Clear();
        Log("INFO 中继已启动，等待连接。");
        Log("INFO 已加载本地转发规则。");
        Log("INFO TCP  192.0.2.8:443");
        Log("WARNING UDP 健康检查延迟，正在重试。");
        Log("INFO TCP / UDP 中继已恢复。");
        refreshLog();
    }
}
