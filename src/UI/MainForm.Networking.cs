namespace Host2VMRelay;

public sealed partial class MainForm
{
    private string? compiledRulesSource;
    private string compiledRulesPayload = ClashRuleFile.DisabledPayload;
    private void SaveConnection()
    {
        if (string.IsNullOrWhiteSpace(host.Text) || string.IsNullOrWhiteSpace(user.Text))
            throw new ArgumentException("请填写虚拟机地址和用户名。");
        if (!System.Net.IPAddress.TryParse(host.Text.Trim(), out _))
            throw new ArgumentException("虚拟机地址请填写 IPv4 或 IPv6 地址。");
        if (auth.SelectedIndex == 1 && !File.Exists(keyPath.Text))
            throw new ArgumentException("请选择存在的私钥文件。");
        settings = settings.SaveUpdated(candidate =>
        {
            candidate.Host = host.Text.Trim();
            candidate.Port = (int)port.Value;
            candidate.User = user.Text.Trim();
            candidate.SocksPort = (int)socksPort.Value;
            candidate.UseKey = auth.SelectedIndex == 1;
            candidate.KeyPath = keyPath.Text;
            candidate.Reconnect = retry.Checked;
            candidate.EnableUdp = enableUdp.Checked;
            candidate.RememberSecret = remember.Checked;
            candidate.ProtectedSecret = remember.Checked ? SecretStore.Protect(secret.Text) : "";
        });
    }

    private async Task Connect(bool automatic = false)
    {
        if (busy || polling) return;
        if (settings.Standalone && (!File.Exists(TunnelEngine.PathName) || !TunnelEngine.IsAdmin || installingEngine))
        {
            string reason = installingEngine ? "正在准备独立分流组件。" : !File.Exists(TunnelEngine.PathName)
                ? "请先下载独立分流组件。" : "请以管理员身份重新启动以启用虚拟网卡。";
            if (!automatic) SelectPage(ClashPage);
            TunnelState(reason);
            feed.Text = reason;
            if (automatic && !wanted) Log("WARNING 定时连接未启动。" + reason);
            return;
        }
        if (!PrepareScheduledConnection(automatic)) return;
        try { SaveConnection(); }
        catch (Exception ex) { wanted = manualScheduleOverride = false; UpdateScheduleStatus(EvaluateSchedule()); connectionFailureReason = ex.Message; PresentPath(ex.Message); Error(ex); return; }
        connectionFailureReason = null;
        busy = true;
        wanted = true;
        SetConnectionControls(true);
        connectionLoad.Visible = false;
        ShowConnectionState("● 正在连接…", UiTheme.Warning, "正在连接虚拟机并检查转发组件。");
        SetConnectionIcon(ConnectionIconState.Connecting, "正在连接虚拟机");
        string endpoint = settings.Host + ":" + settings.Port;
        var options = new RelayConnectionOptions(settings.Host, settings.Port, settings.User,
            settings.SocksPort, settings.UseKey, settings.KeyPath, secret.Text, settings.EnableUdp, settings.ConcurrentConnectionLimit);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(formLifetime.Token);
        connectionAttempt = attempt;
        try
        {
            await Cleanup();
            if (IsDisposed || formLifetime.IsCancellationRequested) return;
            TryPublishRules();
            var connected = await RelaySession.OpenAsync(options, fingerprint =>
            {
                var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                BeginInvoke(() =>
                {
                    try
                    {
                        if (attempt.IsCancellationRequested) { decision.TrySetCanceled(); return; }
                        bool accepted = false;
                        if (settings.HostKeys.TryGetValue(endpoint, out var known))
                        {
                            accepted = known == fingerprint;
                            if (!accepted) { wanted = false; Log("服务器指纹变化，已拒绝连接：" + endpoint); }
                        }
                        else if (!automatic && MessageBox.Show(this, "首次连接 " + endpoint + "\n服务器指纹：\n" + fingerprint +
                            "\n\n请与虚拟机核对。是否信任并保存？", "确认 SSH 服务器", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        {
                            settings = settings.SaveUpdated(candidate => candidate.HostKeys[endpoint] = fingerprint);
                            accepted = true;
                        }
                        else { wanted = false; if (automatic) Log("自动连接未获信任，请先手动连接并核对服务器指纹。"); }
                        decision.TrySetResult(accepted);
                    }
                    catch (Exception ex) { decision.TrySetException(ex); }
                });
                // Cancellation must release the SSH callback even when the UI is closing.
                return decision.Task.WaitAsync(attempt.Token).GetAwaiter().GetResult();
            }, Log, attempt.Token, message => { if (Volatile.Read(ref settings).LogForwardingRequests) Log(message); });
            if (!wanted || IsDisposed || attempt.IsCancellationRequested || ScheduleBlocksConnection)
            {
                wanted = false;
                await connectionCleanup.Enqueue(connected, connected.DisposalCompleted);
                return;
            }
            session = connected;
            connected.StartMonitoring(retry.Checked);
            await SynchronizeRouteAsync(connected, attempt.Token);
            if (IsDisposed || !ReferenceEquals(connected, session)) return;
            PresentPath();
            Log((settings.EnableUdp && !connected.Health.Udp ? "TCP 中继已连接，UDP 连接失败：" : "中继已连接：") +
                "127.0.0.1:" + settings.SocksPort + " → " + endpoint);
        }
        catch (Exception ex)
        {
            await Cleanup();
            if (IsDisposed || formLifetime.IsCancellationRequested) return;
            TryPublishRules();
            if (attempt.IsCancellationRequested && !wanted)
                Log("定时时段已结束，已取消正在进行的连接。");
            else
            {
                PresentPath(ex.Message);
                Log("连接失败：" + ex.Message);
            }
        }
        finally
        {
            connectionAttempt = null;
            busy = false;
            nextRetry = DateTime.UtcNow.AddSeconds(settings.ReconnectDelaySeconds);
            if (!IsDisposed)
            {
                SetConnectionControls(session?.IsConnected == true);
                if (!wanted && session is null && settings.Schedule.Enabled && !EvaluateSchedule().Active)
                    PresentScheduledStop();
            }
        }
    }

    private async Task PollNetworkAsync()
    {
        if (IsDisposed || formLifetime.IsCancellationRequested) return;
        CheckCalendarUpdate();
        if (await ApplyScheduleAsync()) return;
        if (busy || polling || !wanted) return;
        var active = session;
        polling = true;
        try
        {
            if (active?.IsConnected != true)
            {
                TryPublishRules();
                PresentPath("虚拟机不可用");
                await Cleanup();
                if (IsDisposed || !wanted) return;
                SetConnectionControls(false);
            }
            else
            {
                // Session health is probed off the UI thread.
                active.SetAutomaticRecovery(retry.Checked);
                await SynchronizeRouteAsync(active, formLifetime.Token);
                if (IsDisposed || !ReferenceEquals(active, session)) return;
                PresentPath();
                return;
            }
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(session, active) || IsDisposed) return;
            if (settings.Standalone)
            {
                await Cleanup();
                if (IsDisposed) return;
                nextRetry = DateTime.UtcNow.AddSeconds(settings.ReconnectDelaySeconds);
                SetConnectionControls(false);
                PresentPath(ex.Message);
                Log("WARNING 独立分流失败，已断开并撤销接管。" + ex.Message);
                return;
            }
            TryPublishRules();
            feed.Text = "规则同步失败，未确认切换；请查看运行日志。";
            Log("WARNING 状态同步失败：" + ex.Message);
            return;
        }
        finally { polling = false; }
        if (wanted && retry.Checked && DateTime.UtcNow >= nextRetry) await Connect(true);
    }
    private async Task SynchronizeRouteAsync(RelaySession current, CancellationToken token)
    {
        if (!settings.Standalone) { ApplyRouteFiles(); return; }
        var health = current.Health;
        await standalone.ApplyAsync(settings, health, token);
        if (IsDisposed || !ReferenceEquals(session, current)) return;
        TunnelState(!health.Tcp ? "通道不可用，已释放虚拟网卡" : !standalone.Running ? "暂无已保存的规则，未接管流量"
            : health.Udp && settings.EnableUdp ? "独立分流已启用 · TCP / UDP" : "独立分流已启用 · 仅 TCP");
    }

    private void ApplyRouteFiles()
    {
        if (settings.Standalone) return;
        // Keep targets stable across disconnects; fallback health controls routing.
        // Profile objects also change for unrelated preferences. Cache by source
        // text so routine health ticks do not parse every domain again on the UI.
        if (compiledRulesSource != settings.Rules)
        {
            compiledRulesPayload = Rules.Compile(settings.Rules);
            compiledRulesSource = settings.Rules;
        }
        string payload = compiledRulesPayload;
        bool tcpChanged = ClashRuleFile.Write(payload);
        bool udpChanged = ClashRuleFile.WriteUdp(payload);
        if (tcpChanged || udpChanged) ClashRuleRefresh.Request(Log);
    }
    private void PresentPath(string? reason = null)
    {
        var load = session?.Load;
        connectionLoad.Text = load is { } usage
            ? $"当前转发 {usage.Active} / {usage.Limit} · 本次连接累计过载拒绝 {usage.Rejected} 次"
            : "当前无转发连接。";
        if (reason is not null) connectionFailureReason ??= reason;
        var health = session?.Health ?? new RelayHealth(false, false);
        var presentation = ConnectionPresentation.Create(session?.IsConnected == true, health, settings.EnableUdp,
            health.Tcp ? session?.UdpError : connectionFailureReason);
        string key = presentation.Key;
        SetConnectionIcon(presentation.Icon, presentation.TrayText);
        connectionLoad.Visible = load is not null;
        string details = presentation.Details.Length > 160 ? presentation.Details[..160] + "…" : presentation.Details;
        string feedback = key switch
        {
            "host" => "连接失败：" + details + (retry.Checked && wanted ? " 将自动重试。" : ""),
            "tcp-only" => "UDP 连接失败：" + details,
            _ => details
        };
        if (settings.Standalone && health.Tcp)
            feedback = tunnelStatus.Text + (key == "tcp-only" ? " · " + feedback : "");
        ShowConnectionState(presentation.Caption, presentation.Color, feedback, settings.Standalone ? feedback : presentation.Details);
        if (lastPath == key) return;
        string message = key switch
        {
            "host" => "虚拟机中继不可用，正在回退宿主机原有分流。" + (retry.Checked && wanted ? " 将自动重试。" : ""),
            "tcp-only" => "UDP 中继不可用，UDP 回退宿主机原有分流；TCP 继续经过虚拟机。",
            "both" => "TCP / UDP 中继已恢复，匹配流量优先经过虚拟机。",
            _ => "TCP 中继已连接，UDP 继续使用宿主机原有分流。"
        };
        if (settings.Standalone) message = health.Tcp ? feedback : "虚拟机不可用，独立分流已停止。";
        bool warning = key is "host" or "tcp-only";
        Log((warning ? "WARNING " : "INFO ") + message + (reason is null ? "" : " 原因：" + reason));
        if (tray.Visible && settings.ShowConnectionNotifications) tray.ShowBalloonTip(4000, "Host2VMRelay", message, warning ? ToolTipIcon.Warning : ToolTipIcon.Info);
        lastPath = key;
    }
    private Task Cleanup()
    {
        // Detach before yielding: in-flight probes can no longer update this session's UI.
        standalone.Dispose();
        if (settings.Standalone) TunnelState("独立分流未运行");
        var previous = session;
        session = null;
        return connectionCleanup.Enqueue(previous, previous?.DisposalCompleted);
    }
    private void SetConnectionControls(bool connected)
    {
        quickConnect.Enabled = connect.Enabled = !connected && !busy;
        quickDisconnect.Enabled = disconnect.Enabled = !busy && (connected || wanted);
        foreach (var control in new Control[] { host, port, user, auth, keyPath, secret, socksPort, remember, enableUdp }) control.Enabled = !connected && !busy;
        if (keyControls is not null) keyControls.Enabled = !connected && !busy && auth.SelectedIndex == 1;
    }
    private async Task Stop(bool manual = true)
    {
        if (manual) scheduleActivation.Suppress(EvaluateSchedule());
        if (busy) return;
        manualScheduleOverride = false;
        UpdateScheduleStatus(EvaluateSchedule());
        wanted = false; busy = true; SetConnectionControls(false);
        connectionLoad.Visible = false;
        ShowConnectionState("● 正在断开…", UiTheme.Warning, "正在后台释放连接，请稍候。");
        SetConnectionIcon(ConnectionIconState.Connecting, "正在断开虚拟机");
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        Log("正在断开中继，后台清理连接资源。");
        try
        {
            Task cleanup = Cleanup();
            TryPublishRules();
            await cleanup;
            if (IsDisposed) return;
            lastPath = "host";
            string resume = settings.Schedule.Enabled ? "下个定时时段可自动连接。" : "不会自动重连。";
            connectionFailureReason = null;
            ShowConnectionState("● 已断开", UiTheme.Muted, "虚拟机中继已停用，流量使用宿主机原有分流。" + resume);
            connectionLoad.Text = "当前无转发连接。";
            Log($"{(manual ? "已主动断开" : "定时时段已结束，已断开")}，清理耗时 {elapsed.Elapsed.TotalSeconds:F1} 秒；{resume}");
        }
        catch (Exception ex) { if (!IsDisposed) Error(ex); }
        finally
        {
            busy = false;
            if (!IsDisposed)
            {
                SetConnectionControls(false);
                SetConnectionIcon(ConnectionIconState.Disconnected, "虚拟机已断开");
            }
        }
    }
}
