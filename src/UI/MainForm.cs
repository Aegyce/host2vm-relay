namespace Host2VMRelay;

public sealed partial class MainForm : Form
{
    private Settings settings;
    private volatile RelaySession? session;
    private readonly BackgroundCleanup connectionCleanup = new();
    private readonly PendingLogBuffer pendingLogs = new();
    private readonly System.Windows.Forms.Timer logTimer = new() { Interval = 200 };
    private bool pauseLogDisplay;
    private readonly Label connectionLoad = UiLayout.Help("连接后显示当前转发数量和过载情况。");
    private readonly CancellationTokenSource formLifetime = new();
    private bool polling;
    private string lastPath = "";
    private readonly SettingSwitch enableUdp = new() { Text = "透明转发 UDP", AutoSize = true };
    private readonly TextBox host = new(), user = new(), secret = new(), keyPath = new(), ruleText = new(), log = new();
    private readonly NumericUpDown port = new() { Minimum = 1, Maximum = 65535 }, socksPort = new() { Minimum = 1024, Maximum = 65535 };
    private readonly ComboBox auth = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private Control? keyControls;
    private readonly SettingSwitch remember = new() { Text = "加密保存凭据", AutoSize = true }, retry = new() { Text = "断线后自动重连", AutoSize = true };
    private readonly Button connect = UiLayout.Primary("连接虚拟机", 160), disconnect = UiLayout.Button("断开连接", 120);
    private readonly Label state = UiLayout.Help("● 未连接"), feed = UiLayout.Help("");
    private readonly NotifyIcon tray = new() { Text = "虚拟机未连接" };
    private readonly ToolTip connectionTip = new() { AutoPopDelay = 15000, InitialDelay = 300, ReshowDelay = 100 };
    private string? connectionFailureReason;
    private Icon? windowIcon, trayIcon;
    private ConnectionIconState connectionIconState = ConnectionIconState.Disconnected;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 3000 };
    private bool busy, wanted, quitting;
    private DateTime nextRetry;
    private string existingClashScript = "";
    private readonly PageHost pages = new();

    private bool suppressInitialShow;

    public MainForm(bool startHidden = false)
    {
        suppressInitialShow = startHidden;
        settings = Settings.Load();
        calendar = new(settings.CalendarYears);
        SuspendLayout(); DoubleBuffered = true;
        Text = "Host2VMRelay"; Font = UiLayout.BodyFont(); ForeColor = UiTheme.Ink;
        AutoScaleDimensions = new SizeF(96F, 96F); AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = UiTheme.Size(1280, 840); MinimumSize = UiTheme.Size(UiLayout.MinimumWindow.Width, UiLayout.MinimumWindow.Height);
        BackColor = UiTheme.Canvas; StartPosition = FormStartPosition.CenterScreen;
        state.AccessibleName = "连接状态";
        state.AccessibleRole = AccessibleRole.StatusBar;
        disconnect.Enabled = false; UpdateIcons(96);
        BuildShell(); BuildOverview(); BuildConnection(); BuildRules(); BuildClash(); BuildLog(); BuildSettings(); BuildAbout(); RefreshNavigation();
        host.Text = settings.Host; port.Value = settings.Port; user.Text = settings.User; socksPort.Value = settings.SocksPort;
        keyPath.Text = settings.KeyPath; auth.SelectedIndex = settings.UseKey ? 1 : 0;
        enableUdp.Checked = settings.EnableUdp;
        remember.Checked = settings.RememberSecret; retry.Checked = settings.Reconnect; ruleText.Text = settings.Rules.Replace("\n", Environment.NewLine);
        try { secret.Text = SecretStore.Unprotect(settings.ProtectedSecret); }
        catch { Log("保存的密码无法在当前 Windows 用户下解密，请重新输入。"); }
        RefreshOverview();
        try { ApplyRouteFiles(); }
        catch (Exception ex) { Log("无法初始化 Clash 本地规则文件：" + ex.Message); }
        var menu = new TrayMenu { Font = Font };
        menu.Items.Add("打开主窗口", null, (_, _) => Restore());
        menu.Items.Add(new ToolStripSeparator());
        var trayConnect = menu.Items.Add("连接虚拟机", null, async (_, _) => { if (!busy && session?.IsConnected != true) await Connect(); });
        var trayDisconnect = menu.Items.Add("断开连接", null, async (_, _) => await Stop());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) =>
        {
            if (busy) { Restore(); feed.Text = "正在连接，请等待本次连接完成后退出。"; return; }
            quitting = true; Close();
        });
        menu.Opening += (_, _) =>
        {
            trayConnect.Enabled = !busy && !polling && session?.IsConnected != true;
            trayDisconnect.Enabled = !busy && (session is not null || wanted);
        };
        tray.ContextMenuStrip = menu; tray.DoubleClick += (_, _) => Restore(); tray.Visible = true;
        connect.Click += async (_, _) => await Connect(); disconnect.Click += async (_, _) => await Stop();
        FormClosing += (_, e) =>
        {
            if (!quitting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true; Hide();
                tray.ShowBalloonTip(2000, "Host2VMRelay", "已缩到托盘，后台连接继续运行。右键托盘图标可退出。", ToolTipIcon.Info);
            }
        };
        FormClosed += (_, _) =>
        {
            wanted = false; timer.Stop();
            _ = formLifetime.CancelAsync();
            _ = Cleanup(); TryPublishRules();
            logTimer.Stop(); logTimer.Dispose();
            tray.Dispose(); connectionTip.Dispose(); menu.Dispose(); timer.Dispose(); windowIcon?.Dispose(); trayIcon?.Dispose();
        };
        timer.Tick += async (_, _) => await PollNetworkAsync();
        Shown += (_, _) => Log("已初始化 Clash 本地规则。先连接虚拟机，再到“Clash 接入”生成完整扩展脚本。");
        DpiChanged += (_, e) =>
        {
            shellLayoutReady = false;
            UpdateIcons(e.DeviceDpiNew);
            BeginInvoke(() =>
            {
                if (IsDisposed) return;
                shellLayoutReady = true;
                UiLayout.FitToScreen(this, UiLayout.MinimumWindow); UpdateShellLayout();
            });
        };
        logTimer.Tick += (_, _) =>
        {
            // Keep selected text stable while copying or inspecting past events.
            // Producers continue into the bounded queue while display is paused.
            if (pauseLogDisplay || log.SelectionLength > 0) return;
            string batch = pendingLogs.Drain();
            if (batch.Length == 0) return;
            log.AppendText(batch);
            if (log.TextLength > 60000)
            {
                string text = log.Text;
                int boundary = text.IndexOf('\n', text.Length - 40000);
                log.Text = boundary < 0 ? text[^40000..] : text[(boundary + 1)..];
                log.SelectionStart = log.TextLength;
                log.ScrollToCaret();
            }
        };
        ResumeLayout(true); timer.Start(); logTimer.Start();
        if (SettingsLocation.SameFolder(ClashRuleFile.Folder, ClashRuleFile.DefaultFolder))
            _ = Task.Run(() => new ClashHealthSync(ClashControlClient.Open,
                () => session?.Health ?? new RelayHealth(false, false), Log).RunAsync(formLifetime.Token));
    }
    protected override void SetVisibleCore(bool value)
    {
        if (value && suppressInitialShow)
        {
            suppressInitialShow = false;
            // Keep the message loop and tray alive without showing then hiding
            // a window. OnLoad runs normally when the user opens it from the tray.
            if (!IsHandleCreated) CreateHandle();
            value = false;
        }
        base.SetVisibleCore(value);
    }

    protected override void OnLoad(EventArgs e)
    {
        // Framework startup scaling must finish before assigning physical-pixel
        // sizes or reparenting navigation. Do this before the first visible frame.
        shellLayoutReady = true;
        SuspendLayout();
        try
        {
            UpdateIcons(DeviceDpi);
            UiLayout.FitToScreen(this, UiLayout.MinimumWindow);
            UpdateShellLayout();
        }
        finally { ResumeLayout(true); }
        base.OnLoad(e);
    }
    private void UpdateIcons(int dpi)
    {
        var large = AppIcon.Load(Math.Max(16, 32 * dpi / 96), connectionIconState);
        var small = AppIcon.Load(Math.Max(16, 16 * dpi / 96), connectionIconState);
        Icon = large; tray.Icon = small;
        windowIcon?.Dispose(); trayIcon?.Dispose(); windowIcon = large; trayIcon = small;
    }
    private void SetConnectionIcon(ConnectionIconState next, string description)
    {
        tray.Text = description;
        if (connectionIconState == next) return;
        connectionIconState = next;
        UpdateIcons(DeviceDpi);
    }
    private void Log(string text)
    {
        pendingLogs.Add(text);
    }
    private void Error(Exception ex) { Log(ex.Message); feed.Text = "操作失败：" + ex.Message; }
    private void TryPublishRules() { try { ApplyRouteFiles(); } catch (Exception ex) { Log("同步 Clash 本地规则失败：" + ex.Message); } }
}
