namespace Host2VMRelay;

public sealed partial class MainForm
{
    private static void VerifyRecordViewport(UiAcceptance audit, Panel page, string name)
    {
        var rows = page.Controls.Find(name, true).OfType<RecordList>().Single();
        int capacity = rows.ClientSize.Height / rows.ItemHeight;
        audit.Check(capacity >= 3, $"visible complete rows at {audit.TargetDpi} DPI = {capacity}");
        if (rows.Items.Count > capacity) ((SlimScrollHost)rows.Parent!.Parent!).VerifyScrolling(audit);
    }

    private void VerifyRuleActions(UiAcceptance audit)
    {
        var page = pages.Pages[RulesPage];
        T Get<T>(string name) where T : Control => page.Controls.Find(name, true).OfType<T>().Single();
        void Click(string name) => Get<Button>(name).PerformClick();
        var rows = Get<RecordList>("ruleRows");
        var input = Get<TextBox>("ruleValue");
        ruleText.Text = "A.example\r\na.example.\r\nbad-input";
        rows.SelectedIndex = 0;
        Click("editRule"); input.Text = "a.example"; Click("applyRule");
        audit.Check(input.Visible, "an existing canonical alias cannot be mistaken for the edited row");
        Click("cancelRule");
        ruleText.Text = "# preserved\r\napp.example.com\r\n10.0.0.0/8";
        Click("addRule");
        audit.Check(!Get<Label>("ruleSummary").Visible && !rows.Enabled
            && page.Controls.Find("addRule", true).Single().Parent!.Controls.OfType<Label>().Single().Enabled,
            "editing keeps the heading readable and hides unrelated actions");
        input.Text = "APP.EXAMPLE.COM"; Click("applyRule");
        audit.Check(input.Visible && rows.Items.Count == 2, "normalized duplicates remain in the edit form");
        input.Text = "192.0.2.8"; Click("applyRule");
        audit.Check(rows.Items.Count == 3 && rows.Selection.Single().Value == "192.0.2.8", "create selects the new rule");
        Click("editRule"); input.Text = "*.corp.example"; Click("applyRule");
        audit.Check(ruleText.Text.Contains("*.corp.example") && !ruleText.Text.Contains("192.0.2.8"), "update replaces only the selected rule");
        var filter = Get<RecordFilter>("ruleKind");
        filter.SelectedIndex = 2;
        audit.Check(rows.Items.Count == 1 && ((DisplayRow)rows.Items[0]).Value == "*.corp.example", "rule type filter keeps only suffix matches");
        filter.SelectedIndex = 0;
        Click("ruleHelp");
        audit.Check(Get<Button>("checkClashRuleStatus").Visible, "Clash rule verification remains accessible");
        Click("ruleHelp");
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
        var archive = page.Controls.Find("logArchive", true).OfType<Button>().Single();
        archive.PerformClick();
        UiAcceptance.Settle(this);
        audit.Check(page.Controls.Find("openDailyLog", true).Single().Visible && !pauseLogDisplay
            && list.TopIndex + list.ClientSize.Height / list.ItemHeight >= list.Items.Count, "archive opens without losing the latest event");
        archive.PerformClick();
        var level = page.Controls.Find("logLevel", true).OfType<RecordFilter>().Single();
        level.SelectedIndex = 2;
        audit.Check(list.Items.Count == 1 && ((DisplayRow)list.Items[0]).Kind == "警告", "severity filter isolates warnings");
        level.SelectedIndex = 0;
        list.ScrollTo(0);
        audit.Check(pauseLogDisplay, "scrolling back suspends follow mode");
        search.Text = "UDP";
        audit.Check(list.Items.Count == 1, "log search filters the snapshot");
        list.SelectedIndex = 0;
        audit.Check(page.Controls.Find("logDetail", true).Single().Text.Contains("WARNING"), "selection exposes original text");
        page.Controls.Find("latestLog", true).OfType<Button>().Single().PerformClick();
        audit.Check(!pauseLogDisplay && search.Text == "" && list.TopIndex > 0, "return to latest restores follow mode");
        for (int i = 0; i < LogJournal.Limit; i++) Log($"INFO event {i}");
        refreshLog();
        foreach (int count in new[] { 1, 64, 65 })
        {
            for (int i = 0; i < count; i++) Log("INFO repeated");
            refreshLog();
            audit.Check(list.Items.Cast<DisplayRow>().Select(r => r.Source).SequenceEqual(journal.Snapshot()),
                $"log rollover matches the complete snapshot after {count} new entries");
        }
        list.SelectedIndex = 0;
        audit.Check(page.Controls.Find("logDetail", true).Single().Text.EndsWith("event 130"), "selection still refers to its original record");
        journal.Clear(); Log("INFO fresh");
        page.Controls.Find("latestLog", true).OfType<Button>().Single().PerformClick();
        audit.Check(list.Items.Count == 1 && ((DisplayRow)list.Items[0]).Value == "fresh", "clear and append never reuse stale rows");
    }

    private void SeedPreviewLog()
    {
        journal.Clear();
        Log("INFO 中继已启动，等待连接。");
        Log("INFO 已加载本地转发规则。");
        for (int i = 1; i <= 28; i++) Log($"INFO TCP  192.0.2.{i}:443");
        Log("WARNING UDP 健康检查延迟，正在重试。");
        Log("INFO TCP / UDP 中继已恢复。");
        refreshLog();
    }
}
