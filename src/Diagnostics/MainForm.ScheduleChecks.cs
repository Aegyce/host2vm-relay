namespace Host2VMRelay;

public sealed partial class MainForm
{
    private void VerifyScheduleForTest(Action<bool, string> check)
    {
        var saved = settings;
        var savedClock = scheduleClock;
        var originalCaption = state.Text;
        var originalFeed = feed.Text;
        var now = new DateTime(2026, 9, 30, 18, 0, 0);
        try
        {
            scheduleClock = () => now;
            settings = Settings.Deserialize(settings.Serialize());
            settings.Schedule = new ConnectionSchedule { Enabled = true };
            // These paths intentionally have no session, credentials or network I/O.
            check(!PrepareScheduledConnection(automatic: true), "automatic connect remains blocked outside the schedule");
            check(PrepareScheduledConnection(automatic: false) && !ScheduleBlocksConnection,
                "manual connect is allowed outside the schedule including connection completion");
            wanted = true; busy = true;
            using (var manualPending = new CancellationTokenSource())
            {
                connectionAttempt = manualPending;
                check(!ApplyScheduleAsync().GetAwaiter().GetResult() && wanted && !manualPending.IsCancellationRequested,
                    "schedule polling preserves an outside-window manual connection attempt");
                check(PrepareScheduledConnection(automatic: true), "outside-window manual connection permits automatic recovery");
                now = new(2026, 10, 8, 12, 0, 0);
                ApplyScheduleAsync().GetAwaiter().GetResult();
                check(!manualScheduleOverride && wanted, "next active window resumes scheduled management without disconnecting");
                now = new(2026, 10, 8, 18, 0, 0);
                ApplyScheduleAsync().GetAwaiter().GetResult();
                check(manualPending.IsCancellationRequested && !wanted, "next window end cancels a pending connection after manual override");
                connectionAttempt = null;
            }
            busy = false;
            PrepareScheduledConnection(automatic: false);
            Stop().GetAwaiter().GetResult();
            check(!manualScheduleOverride && !PrepareScheduledConnection(automatic: true),
                "manual disconnect clears outside-window override and prevents automatic reconnect");
            wanted = true; busy = true;
            using (var pending = new CancellationTokenSource())
            {
                connectionAttempt = pending;
                PollNetworkAsync().GetAwaiter().GetResult();
                check(pending.IsCancellationRequested && !wanted, "schedule end cancels a busy connection attempt and clears reconnect intent");
                connectionAttempt = null;
            }
            busy = false;
            PollNetworkAsync().GetAwaiter().GetResult();
            check(!wanted && state.Text.Contains("定时等待"), "schedule end presents an intentional waiting state");
            now = new(2026, 9, 30, 12, 0, 0);
            wanted = true;
            Stop().GetAwaiter().GetResult();
            PollNetworkAsync().GetAwaiter().GetResult();
            check(!wanted && !busy && session is null, "manual stop inside an active window is not undone by the next timer tick");
            settings.Schedule.Enabled = false;
            wanted = true;
            check(!ApplyScheduleAsync().GetAwaiter().GetResult() && wanted, "disabling schedule preserves the current connection intent");
            settings.Schedule.Enabled = true;
            now = new(2027, 1, 4, 12, 0, 0);
            PollNetworkAsync().GetAwaiter().GetResult();
            check(!wanted && scheduleStatus.Text.Contains("2027"), "missing calendar pauses automatic reconnect and exposes the year in the UI");
            check(PrepareScheduledConnection(automatic: false) && !ScheduleBlocksConnection
                && !ApplyScheduleAsync().GetAwaiter().GetResult(), "missing calendar still allows a manual connection");
            Stop().GetAwaiter().GetResult();
            settings.Schedule.Start = new(22, 0); settings.Schedule.End = new(2, 0);
            now = new(2026, 9, 30, 21, 0, 0);
            PrepareScheduledConnection(automatic: false);
            wanted = busy = true;
            now = new(2026, 10, 1, 1, 0, 0);
            ApplyScheduleAsync().GetAwaiter().GetResult();
            check(!manualScheduleOverride && wanted, "overnight window resumes management using its start date");
            now = new(2026, 10, 1, 2, 0, 0);
            ApplyScheduleAsync().GetAwaiter().GetResult();
            check(!wanted && ScheduleBlocksConnection, "overnight window end restores the automatic connection restriction");
            busy = false;
            var start = pages.Pages[SettingsPage].Controls.Find("scheduleStart", true).OfType<DateTimeField>().Single();
            var end = pages.Pages[SettingsPage].Controls.Find("scheduleEnd", true).OfType<DateTimeField>().Single();
            check(start.Text.Length == 5 && end.Text.Length == 5 && start.Value.Hour < 24 && end.Value.Hour < 24, "schedule uses 24-hour fields");
            using var input = new DateTimeField("test", new DateTime(2026, 1, 1, 23, 59, 0));
            input.Select(3, 2);
            input.Step(1);
            check(input.Text == "00:00", "minute step wraps across midnight");
            input.Select(0, 2);
            input.Step(-1);
            check(input.Text == "23:00", "hour step preserves minutes");
            input.Text = "25:73";
            bool rejected = false;
            try { _ = input.Value; } catch (FormatException) { rejected = true; }
            check(rejected, "invalid clock time cannot be saved");
            using var date = new DateTimeField("testDate", new DateTime(2028, 2, 28), date: true);
            date.Step(1);
            check(date.Value == new DateTime(2028, 2, 29), "archive date handles leap days");
        }
        finally
        {
            settings = saved; scheduleClock = savedClock;
            busy = wanted = manualScheduleOverride = false; connectionAttempt = null;
            scheduleActivation.Reset(); lastScheduleNotice = null;
            state.Text = originalCaption; feed.Text = originalFeed;
            UpdateScheduleStatus(settings.Schedule.Evaluate(scheduleClock()));
            SetConnectionControls(false);
        }
    }
}
