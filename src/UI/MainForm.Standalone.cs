using System.Diagnostics;

namespace Host2VMRelay;

public sealed partial class MainForm
{
    private readonly StandaloneTunnel standalone = new();
    private readonly Label tunnelStatus = UiLayout.Help("");
    private readonly Label adapterStatus = UiLayout.Help("");
    private bool installingEngine;
    internal bool ReloadMode { get; private set; }

    private readonly ActionButton modeButton = UiLayout.Button("", 0);
    private string ModeName => settings.Standalone ? "独立分流" : "Clash 分流";

    private void SwitchMode()
    {
        if (!CanRestart()) return;
        string next = settings.Standalone
            ? "切换到 Clash 分流后，将写入 Clash 规则文件并启用策略组同步。"
            : "切换到独立分流后，将停止同步 Clash。请关闭其他 TUN 并停用原扩展脚本。独立分流需要管理员权限和单独下载的组件。";
        if (MessageBox.Show(this, next + "\n\n保留已保存的设置和规则，重新加载窗口。未保存的输入将丢失。", "切换分流模式",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK || !CanRestart()) return;
        try { ChangeMode(); }
        catch (Exception ex) { Error(ex); }
    }

    private void ChangeMode()
    {
        settings = settings.SaveUpdated(s => s.Standalone = !s.Standalone);
        ReloadMode = quitting = true;
        Close();
    }

    private bool CanRestart()
    {
        if (!busy && !polling && !wanted && session == null && !installingEngine && updateOperation == null
            && !calendarUpdating && ruleText.Text.Replace("\r", "") == settings.Rules.Replace("\r", "")) return true;
        feed.Text = wanted || session != null ? "请先断开虚拟机连接，再切换模式或重启。"
            : ruleText.Text.Replace("\r", "") != settings.Rules.Replace("\r", "") ? "请先保存或撤销规则编辑。"
            : "请等待当前操作完成后重试。";
        return false;
    }

    private void TunnelState(string text) => adapterStatus.Text = tunnelStatus.Text = text;

    private void BuildStandalone()
    {
        var page = PageContent("独立分流");
        var component = UiLayout.Help("");
        var download = UiLayout.Button("下载并校验", 150);
        var restart = UiLayout.Button("以管理员身份重启", 185);
        restart.Enabled = !TunnelEngine.IsAdmin;
        restart.Click += (_, _) =>
        {
            if (!CanRestart()) return;
            if (MessageBox.Show(this, "将以管理员身份重新启动本程序以创建虚拟网卡。未保存的输入会丢失。",
                "重启程序", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK || !CanRestart()) return;
            try
            {
                string exe = Environment.ProcessPath!;
                if (!Path.GetFileName(exe).Equals("Host2VMRelay.exe", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("请直接以管理员身份运行 Host2VMRelay.exe。");
                using var launched = Process.Start(new ProcessStartInfo(exe, "--restart-admin")
                    { UseShellExecute = true, Verb = "runas" }) ?? throw new IOException("启动失败。");
                quitting = true;
                Close();
            }
            catch (Exception ex) { Error(ex); }
        };
        void Inspect()
        {
            bool installed = File.Exists(TunnelEngine.PathName);
            component.Text = $"sing-box {TunnelEngine.Version} · " + (installed ? "已下载，启动前将校验" : "尚未下载")
                + (TunnelEngine.IsAdmin ? " · 管理员权限已就绪" : " · 需要管理员权限");
            TunnelState(!installed ? "需要下载独立组件" : !TunnelEngine.IsAdmin ? "请以管理员身份重启" : "等待连接虚拟机");
        }
        Inspect();
        download.Click += async (_, _) =>
        {
            if (session != null || busy || wanted || polling) { component.Text = "请先断开虚拟机。"; return; }
            installingEngine = true;
            download.Enabled = false;
            component.Text = "正在从 GitHub 下载并校验组件…";
            try
            {
                await TunnelEngine.DownloadAsync(formLifetime.Token);
                if (!IsDisposed) { Inspect(); Log("独立分流组件校验通过。"); }
            }
            catch (Exception ex) { if (!IsDisposed) component.Text = "下载失败 · " + ex.Message; }
            finally { installingEngine = false; if (!download.IsDisposed) download.Enabled = true; }
        };
        UiLayout.Add(page, UiLayout.Card("准备虚拟网卡", "请先关闭其他 TUN。程序从 SagerNet 下载 sing-box（GPLv3+），连接期间需管理员权限。",
            component, UiLayout.Actions(download, restart)));
        var rules = UiLayout.Button("编辑规则", 128);
        var connection = UiLayout.Primary("配置连接", 136);
        rules.Click += (_, _) => SelectPage(RulesPage);
        connection.Click += (_, _) => SelectPage(ConnectionPage);
        adapterStatus.Name = "standaloneStatus";
        UiLayout.Add(page, UiLayout.Card("分流状态", "保存规则并连接虚拟机后自动分流。断开时释放虚拟网卡。",
            adapterStatus, UiLayout.Actions(rules, connection)));
        var url = new TextBox { Text = settings.TestUrl, Name = "standaloneUrl", AccessibleName = "测试网址" };
        var result = UiLayout.Help("使用普通 HTTP 请求测试目标可达性。请对照运行日志确认是否经虚拟机转发。");
        var test = UiLayout.Button("测试访问", 128);
        test.Click += async (_, _) =>
        {
            test.Enabled = false;
            try
            {
                if (!standalone.Running) throw new IOException("请先启用分流并连接虚拟机。");
                var target = RouteDiagnostics.ParseTarget(url.Text);
                using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
                    { Timeout = TimeSpan.FromSeconds(15) };
                using var response = await http.GetAsync(target, HttpCompletionOption.ResponseHeadersRead, formLifetime.Token);
                if (!IsDisposed) result.Text = $"HTTP {(int)response.StatusCode} · 已收到响应，请在日志中核对出口。";
            }
            catch (Exception ex) { if (!IsDisposed) result.Text = ex.Message; }
            finally { if (!test.IsDisposed) test.Enabled = true; }
        };
        UiLayout.Add(page, UiLayout.Card("验证访问", "请停用其他 TUN、原 Clash 扩展脚本和应用自定义代理。浏览器加密 DNS 或缓存可能绕过域名规则。",
            UiLayout.Tools(new EntryFrame(url), test), result));
    }
}
