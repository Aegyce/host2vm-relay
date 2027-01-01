using System.Diagnostics;
using System.Text;

namespace Host2VMRelay;

public sealed partial class MainForm
{
    private Action refreshLog = null!;
    private void BuildLog()
    {
        var page = PageContent("运行日志");
        var search = new TextBox { Name = "logSearch", PlaceholderText = "搜索时间、地址或事件", AccessibleName = "搜索实时日志" };
        var level = new RecordFilter("logLevel", "筛选级别", "全部级别", "信息", "警告", "错误");
        var pause = UiLayout.Button("暂停显示", 98); pause.Name = "pauseLog";
        var latest = UiLayout.Primary("回到最新", 98); latest.Name = "latestLog";
        var archive = UiLayout.Button("归档", 74); archive.Name = "logArchive";
        UiLayout.Add(page, UiLayout.RecordHeading("运行日志", archive, pause, latest));
        UiLayout.Add(page, UiLayout.Tools(UiLayout.Search(search), level));
        var list = new RecordList(false);
        var table = list.BuildTable();
        var counter = UiLayout.Help(""); counter.Name = "logSummary";
        var copy = UiLayout.Button("复制", 92);
        var export = UiLayout.Button("导出", 84);
        var clear = UiLayout.Button("清空列表", 112); clear.Name = "clearLog";
        var detail = new ScrollEditor { Name = "logDetail", AccessibleName = "所选日志原文" };
        var preview = UiLayout.Editor(detail, 100, true);
        preview.Visible = false;
        var toolbar = UiLayout.Tools(counter, copy, export, clear);
        toolbar.Margin = UiTheme.Spacing(0, 18, 0, 0);
        var feedback = UiLayout.Help("");
        feedback.Visible = false;
        UiLayout.Add(page, feedback);
        void Notice(string text, bool error = false)
        {
            feedback.Text = text;
            feedback.ForeColor = error ? UiTheme.Failure : UiTheme.Muted;
            feedback.Visible = text.Length > 0;
        }
        var date = new DateTimeField("archiveDate", DateTime.Today, date: true) { AccessibleName = "归档日期" };
        var open = UiLayout.Button("查看全天日志", 144); open.Name = "openDailyLog";
        var folder = UiLayout.Button("打开目录", 112);
        var archiveError = UiLayout.Help("");
        archiveError.Visible = false;
        archiveError.ForeColor = UiTheme.Failure;
        var archivePanel = UiLayout.Card("每日归档", "按本机日期自动保存完整日志。清空列表不影响归档。分享前请检查地址和用户名。",
            UiLayout.Tools(new EntryFrame(date), open, folder));
        archivePanel.Visible = false;
        archive.Click += (_, _) =>
        {
            archivePanel.Visible = !archivePanel.Visible;
            archive.Text = archive.AccessibleName = archivePanel.Visible ? "收起" : "归档";
            if (archivePanel.Visible) date.Value = DateTime.Today;
        };
        foreach (var item in new Control[] { archivePanel, archiveError, table, preview, toolbar }) UiLayout.Add(page, item);
        UiLayout.FillRecords(page, table);
        string[] snapshot = Array.Empty<string>();
        long revision = -1;
        bool updating = false;
        static DisplayRow Parse(string line)
        {
            string time = line.Length >= 10 ? line[..8] : "";
            string text = line.Length >= 10 ? line[10..] : line;
            if (text.StartsWith("WARNING ")) return new(0, text[8..], "警告", time, UiTheme.Warning, line);
            if (text.StartsWith("ERROR ") || text.Contains("失败") || text.Contains("无法"))
                return new(0, text.StartsWith("ERROR ") ? text[6..] : text, "错误", time, UiTheme.Failure, line);
            return new(0, text.StartsWith("INFO ") ? text[5..] : text, "信息", time, UiTheme.Accent, line);
        }
        void Render(int append = 0)
        {
            updating = true;
            try
            {
                string query = search.Text.Trim();
                string? severity = level.SelectedIndex == 0 ? null : level.Text;
                // A clear increments revision without adding a row. A gap larger
                // than the new window therefore always requires a full reload.
                int keep = snapshot.Length - append;
                bool incremental = append is > 0 and <= 64 && keep > 0 && list.Items.Count >= keep
                    && query.Length == 0 && severity == null && list.SelectedIndices.Count == 0;
                var rows = snapshot.Skip(incremental ? keep : 0)
                    .Where(line => line.Contains(query, StringComparison.OrdinalIgnoreCase))
                    .Select(Parse).Where(r => severity == null || r.Kind == severity).ToArray();
                preview.Visible = false;
                list.Replace(rows, snapshot.Length == 0 ? "暂无日志，连接和操作记录将显示在这里" : "未找到匹配的记录",
                    true, incremental ? list.Items.Count - keep : -1);
                copy.Enabled = export.Enabled = list.Items.Count > 0;
                clear.Enabled = snapshot.Length > 0;
                copy.Text = "复制";
                counter.Text = $"{(pauseLogDisplay ? "已暂停" : "跟随最新")}  ·  {list.Items.Count} 行  ·  最多 {LogJournal.Limit} 行";
            }
            finally { updating = false; }
        }
        refreshLog = () =>
        {
            long previous = revision;
            snapshot = journal.Snapshot(out revision, snapshot);
            Render((int)Math.Min(revision - previous, LogJournal.Limit));
        };
        void Pause()
        {
            if (pauseLogDisplay) return;
            pauseLogDisplay = true;
            pause.Text = pause.AccessibleName = "继续显示";
            counter.Text = $"已暂停  ·  {list.Items.Count} 行  ·  归档继续";
        }
        void Resume()
        {
            pauseLogDisplay = false;
            pause.Text = pause.AccessibleName = "暂停显示";
            Notice("");
            refreshLog();
        }
        list.ClientSizeChanged += (_, _) =>
        {
            if (!updating && !pauseLogDisplay && list.Items.Count > 0 && list.IsHandleCreated)
                list.TopIndex = Math.Max(0, list.Items.Count - Math.Max(1, list.ClientSize.Height / list.ItemHeight));
        };
        list.Scrolled += (_, _) =>
        {
            if (!updating && list.TopIndex + Math.Max(1, list.ClientSize.Height / list.ItemHeight) < list.Items.Count) Pause();
        };
        list.SelectedIndexChanged += (_, _) =>
        {
            if (updating) return;
            var selected = list.Selection;
            if (selected.Length > 0) Pause();
            preview.Visible = selected.Length > 0;
            if (selected.Length == 0) { copy.Text = "复制"; counter.Text = $"已暂停  ·  {list.Items.Count} 行  ·  归档继续"; return; }
            detail.Text = string.Join(Environment.NewLine, selected.Select(r => r.Source));
            copy.Text = "复制所选";
            counter.Text = $"已暂停  ·  选中 {selected.Length} 行";
        };
        string TextForExport(bool selected) => string.Join(Environment.NewLine,
            (selected && list.SelectedIndices.Count > 0 ? list.Selection : list.Items.Cast<DisplayRow>())
                .Select(row => row.Source)) + Environment.NewLine;
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(TextForExport(true)); Notice("已复制到剪贴板。"); }
            catch (Exception ex) { Notice(ex.Message, true); }
        };
        list.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.C) { e.SuppressKeyPress = true; copy.PerformClick(); }
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Resume(); }
        };
        export.Click += (_, _) =>
        {
            using var dialog = new SaveFileDialog { Title = "导出当前筛选结果", Filter = "文本文件|*.txt",
                FileName = "Host2VMRelay-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt", InitialDirectory = Settings.Folder };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            try { File.WriteAllText(dialog.FileName, TextForExport(false), new UTF8Encoding(false)); Notice("日志已导出。"); }
            catch (Exception ex) { Notice(ex.Message, true); }
        };
        pause.Click += (_, _) => { if (pauseLogDisplay) Resume(); else Pause(); };
        latest.Click += (_, _) => { search.Clear(); level.SelectedIndex = 0; Resume(); };
        clear.Click += (_, _) => { journal.Clear(); Resume(); Notice("实时列表已清空，归档仍然保留。"); };
        search.TextChanged += (_, _) => Render();
        level.SelectedIndexChanged += (_, _) => Render();
        folder.Click += (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(journal.Folder);
                Process.Start(new ProcessStartInfo(journal.Folder) { UseShellExecute = true });
            }
            catch (Exception ex) { Notice(ex.Message, true); }
        };
        open.Click += async (_, _) =>
        {
            try
            {
                var path = journal.FileFor(date.Value);
                await journal.FlushAsync();
                if (IsDisposed) return;
                if (!File.Exists(path)) { Notice("所选日期没有归档。"); return; }
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe")) { ArgumentList = { path } });
                Notice("");
            }
            catch (Exception ex) { if (!IsDisposed) Notice(ex.Message, true); }
        };
        // The journal keeps archiving in the tray. Only a visible view needs a UI timer.
        void SyncTimer(object? sender, EventArgs e)
        {
            if (formLifetime.IsCancellationRequested || IsDisposed || Disposing) return;
            bool visible = Visible && pages.Visible && pages.SelectedIndex == LogPage && WindowState != FormWindowState.Minimized;
            if (logTimer.Enabled == visible) return;
            logTimer.Enabled = visible;
            if (visible && !pauseLogDisplay) refreshLog();
        }
        pages.SelectedIndexChanged += SyncTimer;
        pages.VisibleChanged += SyncTimer;
        VisibleChanged += SyncTimer;
        Resize += SyncTimer;
        logTimer.Tick += (_, _) =>
        {
            if (journal.Error is { } error && archiveError.Text != error)
            {
                archiveError.Text = error;
                archiveError.Visible = true;
            }
            if (page.Visible && !pauseLogDisplay && revision != journal.Revision) refreshLog();
        };
        refreshLog();
    }
}
