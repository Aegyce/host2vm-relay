using System.Globalization;

namespace Host2VMRelay;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Contains("--self-test")) { SelfTest.Run(args.Last()); return; }
        if (args.Contains("--calendar-check")) { HolidayCalendarChecks.RunLiveAsync(args.Last()).GetAwaiter().GetResult(); return; }
        bool startupCheck = args.Contains("--startup-check");
        bool smoke = args.Contains("--smoke") || startupCheck;
        using var mutex = new Mutex(true, smoke ? "Local\\Host2VMRelay.Smoke" : "Local\\Host2VMRelay.Desktop", out bool first);
        bool adminRestart = args.Contains("--restart-admin") && !smoke;
        if (!first && adminRestart)
        {
            try { first = mutex.WaitOne(TimeSpan.FromSeconds(15)); }
            catch (AbandonedMutexException) { first = true; }
        }
        if (!first) { if (smoke) Environment.ExitCode = 1; else if (!args.Contains("--startup")) MessageBox.Show("应用已在运行，请从系统托盘打开。", "Host2VMRelay"); return; }
        string? smokeOutput = smoke ? Path.GetFullPath(args.Last()) : null;
        try
        {
            if (smoke)
            {
                string folder = Path.GetDirectoryName(smokeOutput!)!;
                Directory.CreateDirectory(folder);
                Settings.Folder = Path.Combine(folder, "smoke-settings");
                ClashRuleFile.Folder = Path.Combine(folder, "smoke-rules");
            }
            if (!smoke) Settings.InitializeLocation();
            UiTheme.Configure(Settings.Load(), smoke && args.Contains("--light") ? false :
                smoke && args.Contains("--dark") ? true : null);
            if (!smoke) { RunDesktop(mutex, adminRestart); return; }
            using var form = new MainForm();
            if (startupCheck) form.CheckStartup(smokeOutput!);
            else if (smoke)
            {
                string? scaleArgument = args.FirstOrDefault(a => a.StartsWith("--ui-scale=", StringComparison.Ordinal));
                int percent = scaleArgument is null ? 100 : int.Parse(scaleArgument.Split('=')[1], CultureInfo.InvariantCulture);
                if (percent is not (100 or 125 or 150 or 175 or 200)) throw new ArgumentException("Acceptance scale must be 100, 125, 150, 175 or 200.");
                bool native = args.Contains("--native-dpi");
                string? monitorArgument = args.FirstOrDefault(a => a.StartsWith("--monitor=", StringComparison.Ordinal));
                if (monitorArgument is not null)
                {
                    int index = int.Parse(monitorArgument.Split('=')[1], CultureInfo.InvariantCulture);
                    var monitors = Screen.AllScreens;
                    if (index < 0 || index >= monitors.Length) throw new ArgumentException("Monitor index is out of range.");
                    Rectangle area = monitors[index].WorkingArea;
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(area.Left + 16, area.Top + 16);
                }
                form.Shown += async (_, _) =>
                {
                    try { await Task.Delay(300); form.CaptureTabs(smokeOutput!, percent / 100F, native); }
                    catch (Exception ex) { File.WriteAllText(Path.ChangeExtension(smokeOutput!, ".txt"), "FAIL " + ex); Environment.ExitCode = 1; }
                    finally { form.ExitForTest(); }
                };
            }
            Application.Run(form);
        }
        catch (Exception ex)
        {
            if (smoke) { File.WriteAllText(Path.ChangeExtension(smokeOutput!, ".txt"), "FAIL " + ex); Environment.ExitCode = 1; }
            else MessageBox.Show(ex.Message, "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void RunDesktop(Mutex mutex, bool show)
    {
        DuplexRelay.ConfigureWorkers();
        _ = Task.Run(() => new UpdateCache(UpdateCache.DefaultRoot).Cleanup());
        string? launchError = null;
        while (true)
        {
            PreparedInstaller? installer;
            using (var form = new MainForm(startHidden: !show && launchError is null && Settings.Load().SilentStart))
            {
                if (launchError is not null) form.Shown += (_, _) => form.ShowUpdateError(launchError);
                Application.Run(form);
                if (form.ReloadMode) { show = true; continue; }
                installer = form.PendingInstaller;
            }
            if (installer is null) return;
            // Release the single-instance mutex only after the
            // UI, tray and relay have closed, before handing off the verified file.
            mutex.ReleaseMutex();
            using (installer)
            {
                try { installer.Launch(); return; }
                catch (Exception ex) { launchError = "安装程序未能启动，应用已重新打开：" + ex.Message; }
            }
            if (!mutex.WaitOne(0)) return; // Another instance already restored the application.
        }
    }
}
