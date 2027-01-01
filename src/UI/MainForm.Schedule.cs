namespace Host2VMRelay;

public sealed partial class MainForm
{
    private readonly ScheduleActivation scheduleActivation = new();
    private readonly Label scheduleStatus = UiLayout.Help("");
    private readonly Label scheduleOverview = UiLayout.Help("");
    private CancellationTokenSource? connectionAttempt;
    private string? lastScheduleNotice;
    private bool manualScheduleOverride;
    private Func<DateTime> scheduleClock = () => DateTime.Now;

    private Control BuildScheduleSettings()
    {
        var enabled = new SettingSwitch { Name = "scheduleEnabled", Text = "启用定时连接", AutoSize = true, Checked = settings.Schedule.Enabled };
        var workdays = new SettingSwitch { Name = "scheduleWorkdays", Text = "工作日（含法定调休上班日）", AutoSize = true, Checked = settings.Schedule.Workdays };
        var restDays = new SettingSwitch { Name = "scheduleRestDays", Text = "休息日（排除调休上班日）", AutoSize = true, Checked = settings.Schedule.RestDays };
        DateTimePicker Picker(string name, TimeOnly time) => new() { Name = name, Format = DateTimePickerFormat.Custom,
            CustomFormat = "HH:mm", ShowUpDown = true, Value = DateTime.Today.Add(time.ToTimeSpan()) };
        var start = Picker("scheduleStart", settings.Schedule.Start);
        var end = Picker("scheduleEnd", settings.Schedule.End);
        var save = UiLayout.Primary("保存定时设置", 160); save.Name = "saveSchedule";
        var feedback = UiLayout.Help("保存后立即生效。开始时间自动连接，结束时间断开并恢复宿主机原有分流。");
        save.Click += async (_, _) =>
        {
            try
            {
                var candidate = new ConnectionSchedule { Enabled = enabled.Checked, Start = TimeOnly.FromDateTime(start.Value),
                    End = TimeOnly.FromDateTime(end.Value), Workdays = workdays.Checked, RestDays = restDays.Checked };
                candidate.Validate();
                // Save connection fields as well so an unattended start uses the reviewed profile.
                if (candidate.Enabled) SaveConnection();
                settings = settings.SaveUpdated(s => s.Schedule = candidate);
                scheduleActivation.Reset(); lastScheduleNotice = null;
                save.ShowFeedback("✓ 已保存");
                feedback.Text = candidate.Enabled ? "已保存。定时连接已生效；首次使用请先手动连接并核对服务器指纹。"
                    : "已关闭定时连接，当前连接保持原状，可手动断开。";
                await PollNetworkAsync();
            }
            catch (Exception ex) { feedback.Text = "保存失败：" + ex.Message; }
        };
        UpdateScheduleStatus(EvaluateSchedule());
        return UiLayout.Card("定时连接", "使用本机时间。请保持程序在托盘运行，定时连接不会唤醒电脑。",
            enabled, UiLayout.Pair(UiLayout.Field("开始时间", start), UiLayout.Field("结束时间", end)), workdays, restDays,
            UiLayout.Help("两项都选表示每天。跨午夜时按开始日期判断。"),
            UiLayout.Help("按工作日或休息日连接需要对应年份的中国节假日日历，可在下方更新。"),
            UiLayout.Help("请先手动连接并核对指纹。重启后自动连接需已保存的凭据或可用私钥。时段外可手动连接，手动断开后等到下个时段再自动连接。"),
            UiLayout.Actions(save), feedback, scheduleStatus);
    }

    private void UpdateScheduleStatus(ScheduleWindow window)
    {
        string description = manualScheduleOverride && settings.Schedule.Enabled && !window.Active
            ? "时段外手动连接 · 进入下个启用时段后恢复定时管理" : window.Description;
        string text = settings.Schedule.Enabled ? $"定时 {settings.Schedule.Start:HH:mm}–{settings.Schedule.End:HH:mm} · {description}" : description;
        if (scheduleStatus.Text != text) scheduleStatus.Text = text;
        if (scheduleOverview.Text != text) scheduleOverview.Text = text;
    }

    private bool ScheduleBlocksConnection => settings.Schedule.Enabled && !EvaluateSchedule().Active && !manualScheduleOverride;

    private bool PrepareScheduledConnection(bool automatic)
    {
        var window = EvaluateSchedule();
        if (automatic) return !ScheduleBlocksConnection;
        manualScheduleOverride = settings.Schedule.Enabled && !window.Active;
        scheduleActivation.Suppress(window);
        UpdateScheduleStatus(window);
        return true;
    }

    // Runs before the networking busy guard, so the end time can cancel an SSH attempt.
    private async Task<bool> ApplyScheduleAsync()
    {
        var window = EvaluateSchedule();
        UpdateScheduleStatus(window);
        if (!settings.Schedule.Enabled) { manualScheduleOverride = false; return false; }
        if (window.Active) manualScheduleOverride = false;
        if (manualScheduleOverride) return false;
        if (!window.Active)
        {
            if (lastScheduleNotice != window.Description) { Log(window.Description); lastScheduleNotice = window.Description; }
            wanted = false;
            connectionAttempt?.Cancel();
            if (!busy && session is not null) await Stop(manual: false);
            if (!busy && session is null) PresentScheduledStop();
            return true;
        }
        lastScheduleNotice = null;
        if (busy || polling) return true;
        if (scheduleActivation.ShouldStart(window) && !wanted && session?.IsConnected != true)
        {
            Log("已进入定时时段，自动连接虚拟机。");
            await Connect(automatic: true);
            return true;
        }
        return false;
    }

    private void PresentScheduledStop()
    {
        lastPath = "host"; connectionFailureReason = null;
        connectionLoad.Visible = false;
        ShowConnectionState("● 定时等待", UiTheme.Muted, EvaluateSchedule().Description);
        SetConnectionControls(false);
        SetConnectionIcon(ConnectionIconState.Disconnected, "定时等待 · 虚拟机未连接");
    }
}
