using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Host2VMRelay;

// Owned by the UI thread. A stop while waiting for the engine invalidates
// the attempt before it can publish a new adapter.
internal sealed class StandaloneTunnel : IDisposable
{
    private Process? child;
    private SafeFileHandle? job;
    private (string Rules, string Host, int Port, bool Udp)? active;
    private int generation;
    internal bool Running => child is { HasExited: false } && active.HasValue;

    private static string? Resolver() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.Name != StandaloneRoutes.Adapter
            && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .Select(n => n.GetIPProperties()).OrderByDescending(p => p.GatewayAddresses.Count > 0)
        .SelectMany(p => p.DnsAddresses).Where(ip => !ip.IsIPv6LinkLocal && !ip.IsIPv6SiteLocal)
        .OrderByDescending(ip => ip.AddressFamily == AddressFamily.InterNetwork)
        .FirstOrDefault()?.ToString();

    public async Task ApplyAsync(Settings settings, RelayHealth health, CancellationToken token)
    {
        if (!health.Tcp) { Dispose(); return; }
        var key = (settings.Rules, settings.Host, settings.SocksPort, Udp: settings.EnableUdp && health.Udp);
        if (active == key && (child == null || Running)) return;
        Dispose();
        int attempt = generation;
        var config = StandaloneRoutes.Build(key.Rules, key.Host, key.SocksPort, key.Udp, Resolver());
        if (config == null) { active = key; return; }
        if (!TunnelEngine.IsAdmin) throw new IOException("独立分流需要管理员权限，请到「独立分流」页查看启动说明。");
        string path = TunnelEngine.PathName;
        if (!File.Exists(path)) throw new IOException("请先到「独立分流」页下载分流组件。");
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        await Task.Run(() => TunnelEngine.Verify(file), token);
        token.ThrowIfCancellationRequested();
        if (attempt != generation) throw new OperationCanceledException();
        await StartAsync(path, config, token);
        if (attempt != generation) throw new OperationCanceledException();
        active = key;
    }

    internal async Task StartAsync(string path, string config, CancellationToken token)
    {
        var start = new ProcessStartInfo(path)
        {
            Arguments = "run --disable-color -c stdin", WorkingDirectory = Path.GetDirectoryName(path)!,
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true,
            StandardInputEncoding = new UTF8Encoding(false), RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8
        };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = new Process { StartInfo = start };
        string? error = null;
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) { started.TrySetException(new IOException(error ?? "独立分流未能启动。")); return; }
            if (e.Data.Contains("sing-box started", StringComparison.Ordinal)) started.TrySetResult();
            else if (!started.Task.IsCompleted) error = e.Data;
        };
        try
        {
            job = CreateLifetimeJob();
            if (!process.Start()) throw new IOException("无法启动独立组件。");
            child = process;
            // No configuration or route changes before lifetime ownership is secured.
            if (!AssignProcessToJobObject(job, process.Handle)) throw new Win32Exception();
            process.BeginErrorReadLine();
            await process.StandardInput.WriteAsync(config.AsMemory(), token);
            process.StandardInput.Close();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(15), token);
            token.ThrowIfCancellationRequested();
            if (child != process || process.HasExited) throw new IOException("独立组件已退出。");
        }
        catch
        {
            if (child == process || child == null) Dispose();
            process.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        generation++;
        var process = child;
        child = null;
        active = null;
        job?.Dispose();
        job = null;
        if (process == null) return;
        try
        {
            if (!process.WaitForExit(1500)) process.Kill();
        }
        catch (InvalidOperationException) { }
        finally { process.Dispose(); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(nint security, nint name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, byte[] data, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, nint process);
    private static SafeFileHandle CreateLifetimeJob()
    {
        var handle = CreateJobObjectW(0, 0);
        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, BasicLimitInformation.LimitFlags.
        byte[] info = new byte[IntPtr.Size == 8 ? 144 : 112];
        BitConverter.TryWriteBytes(info.AsSpan(16), 0x2000); // KILL_ON_JOB_CLOSE
        if (!handle.IsInvalid && SetInformationJobObject(handle, 9, info, info.Length)) return handle;
        int error = Marshal.GetLastWin32Error();
        handle.Dispose();
        throw new Win32Exception(error);
    }
}
