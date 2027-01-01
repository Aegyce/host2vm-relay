using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Host2VMRelay;

public sealed partial class MainForm
{
    // Run via tests/run-startup-desktop.ps1, with private settings and no SSH.
    [STAThread]
    static void Main(string[] args)
    {
        if (!args.Contains("--smoke")) throw new ArgumentException("An isolated benchmark output path is required");
        string output = Path.ChangeExtension(args.Last(), ".json");
        var results = new Dictionary<string, double>();
        try
        {
            ApplicationConfiguration.Initialize();
            string root = Path.Combine(Path.GetDirectoryName(output)!, Guid.NewGuid().ToString("N"));
            Settings.Folder = Path.Combine(root, "settings");
            ClashRuleFile.Folder = Path.Combine(root, "rules");
            if (Environment.GetEnvironmentVariable("H2VM_TEST_ENGINE") is { Length: > 0 } engine)
            {
                VerifyStandalone(engine, output);
                return;
            }
            if (Environment.GetEnvironmentVariable("H2VM_TEST_LARGE_UI") == "1")
                new Settings { UiScalePercent = 110, FontSizePoints = 10m }.Save();
            UiTheme.Configure(Settings.Load());
            var launch = Stopwatch.StartNew();
            using var form = new MainForm();
            double buildMs = launch.Elapsed.TotalMilliseconds;
            form.Show();
            if (Environment.GetEnvironmentVariable("H2VM_TEST_NAVIGATION") == "1")
            {
                form.MeasureNavigation(output, buildMs, launch.Elapsed.TotalMilliseconds);
                form.ExitForTest();
                return;
            }
            var allocations = new Dictionary<string, double>();
            form.MeasureDesktop(results, allocations);
            form.ExitForTest();
            foreach (int size in new[] { 96, 1024, 8192 })
                results[$"loopback-{size}"] = Loopback(size).GetAwaiter().GetResult();
            File.WriteAllText(output, JsonSerializer.Serialize(new { Status = "PASS", MedianMicroseconds = results, MedianUiBytes = allocations }));
        }
        catch (Exception ex)
        {
            File.WriteAllText(output, JsonSerializer.Serialize(new { Status = "FAIL", Errors = ex.ToString() }));
            Environment.ExitCode = 1;
        }
    }

    static double Median(IEnumerable<double> values) => values.Order().ElementAt(values.Count() / 2);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint MsgWaitForMultipleObjectsEx(uint count, nint handles, uint timeout, uint mask, uint flags);

    void MeasureNavigation(string output, double buildMs, double shownMs)
    {
        timer.Stop();
        var warm = Stopwatch.StartNew();
        UiAcceptance.Settle(this);
        while (pages.Preparing && warm.ElapsedMilliseconds < 10000)
        {
            MsgWaitForMultipleObjectsEx(0, 0, 100, 0x04ff, 4);
            Application.DoEvents();
        }
        if (pages.Preparing) throw new Exception("Page preparation did not finish");
        double readyMs = warm.Elapsed.TotalMilliseconds;
        var timings = new List<object>();
        var watch = new Stopwatch();
        var paints = new List<double>();
        var samples = new List<float>();
        var firstPaint = new Dictionary<Control, double>();
        int layouts = 0, pagePaints = 0;
        void Observe(Control root)
        {
            if (root is TableLayoutPanel) root.Layout += (_, _) => layouts++;
            void Record()
            {
                if (!root.Visible || !pages.Pages[pages.SelectedIndex].Contains(root)) return;
                pagePaints++;
                firstPaint.TryAdd(root, watch.Elapsed.TotalMilliseconds);
            }
            if (root is Label or CardPanel) root.Paint += (_, _) => Record();
            if (root.HasChildren) foreach (Control child in root.Controls) Observe(child);
        }
        Observe(pages);
        var layer = pages.Motion.Layer!;
        layer.Presented += () =>
        {
            if (samples.Count > 0 && samples[^1] == layer.Progress) return;
            paints.Add(watch.Elapsed.TotalMilliseconds);
            samples.Add(layer.Progress);
        };
        for (int round = 0; round < 3; round++)
        foreach (int index in new[] { ConnectionPage, RulesPage, ClashPage, LogPage, SettingsPage, AboutPageIndex, OverviewPage })
        {
            paints.Clear(); samples.Clear(); firstPaint.Clear(); layouts = pagePaints = 0;
            watch.Restart();
            navigationButtons[index].PerformClick();
            double clickMs = watch.Elapsed.TotalMilliseconds;
            bool active = layer.Active;
            do
            {
                Application.DoEvents();
                if (!pages.IsTransitioning) break;
                // Wake on WM_PAINT / WM_TIMER as a normal message loop would.
                MsgWaitForMultipleObjectsEx(0, 0, 100, 0x04ff /* QS_ALLINPUT */, 4 /* MWMO_INPUTAVAILABLE */);
            } while (watch.ElapsedMilliseconds < 1000);
            if (pages.SelectedIndex != index || pages.IsTransitioning || pages.Pages.Count(p => p.Visible) != 1)
                throw new Exception("Navigation did not settle");
            timings.Add(new { round, index, clickMs, active, layouts, pagePaints, painted = firstPaint.Count,
                contentMs = firstPaint.Values.DefaultIfEmpty().Max(), totalMs = watch.Elapsed.TotalMilliseconds, frames = paints.Count,
                paints = paints.ToArray(), positions = samples.ToArray() });
        }
        File.WriteAllText(output, JsonSerializer.Serialize(new { Status = "PASS", pages.Size, PageMotion.AnimationAllowed, buildMs, shownMs, readyMs, timings }));
    }

    void MeasureDesktop(Dictionary<string, double> results, Dictionary<string, double> allocations)
    {
        timer.Stop();
        void Measure(string name, int iterations, Action action)
        {
            for (int i = 0; i < 4; i++) action();
            var times = new double[9];
            var bytes = new double[times.Length];
            for (int i = 0; i < times.Length; i++)
            {
                var watch = Stopwatch.StartNew();
                long start = GC.GetAllocatedBytesForCurrentThread();
                for (int k = 0; k < iterations; k++) action();
                bytes[i] = (GC.GetAllocatedBytesForCurrentThread() - start) / (double)iterations;
                times[i] = watch.Elapsed.TotalMicroseconds / iterations;
                Application.DoEvents();
            }
            results[name] = Median(times);
            allocations[name] = Median(bytes);
        }

        SelectPage(LogPage);
        UiAcceptance.Settle(this);
        if (!logTimer.Enabled) throw new Exception("Log timer did not start");
        WindowState = FormWindowState.Minimized;
        Application.DoEvents();
        if (logTimer.Enabled) throw new Exception("Minimized log UI still ticking");
        WindowState = FormWindowState.Normal;
        UiAcceptance.Settle(this);
        if (!logTimer.Enabled) throw new Exception("Log timer not restored");
        Hide();
        if (logTimer.Enabled) throw new Exception("Hidden log UI still ticking");
        Log("INFO while hidden");
        Show();
        UiAcceptance.Settle(this);
        if (!logTimer.Enabled || pages.Controls.Find("logRows", true).OfType<RecordList>().Single().Items[^1]
            is not DisplayRow { Value: "while hidden" }) throw new Exception("Hidden events not restored");
        for (int i = 0; i < 1000; i++) Log("INFO event " + i);
        refreshLog();
        int n = 1000;
        Measure("log-append-1000", 30, () => { Log("INFO event " + n++); refreshLog(); });
        var list = pages.Controls.Find("logRows", true).OfType<RecordList>().Single();
        if (list.Items.Count != 1000 || ((DisplayRow)list.Items[0]).Value != "event " + (n - 1000)
            || ((DisplayRow)list.Items[^1]).Value != "event " + (n - 1)) throw new Exception("Stale log rows");
        SelectPage(RulesPage);
        if (logTimer.Enabled) throw new Exception("Inactive log UI still ticking");
        UiAcceptance.Settle(this);
        int size = Environment.GetEnvironmentVariable("H2VM_BENCH_RULES") == "50000" ? 50000 : 5000;
        string draft = string.Join("\r\n", Enumerable.Range(1, size).Select(i => $"service-{i}.example.com"));
        var payload = Rules.Compile(draft);
        ClashRuleFile.Write(payload);
        Measure($"check-file-{size}", 5, () =>
        {
            if (ClashRuleFile.Write(payload)) throw new Exception("Unexpected rewrite");
        });
        var load = Stopwatch.StartNew();
        ruleText.Text = draft;
        results[$"single-load-{size}"] = load.Elapsed.TotalMicroseconds;
        if (pages.Controls.Find("ruleRows", true).OfType<RecordList>().Single().Items.Count != size)
            throw new Exception("Incomplete rule list");
        Button Button(string name) => pages.Controls.Find(name, true).OfType<Button>().Single();
        Button("addRule").PerformClick();
        var input = pages.Controls.Find("ruleValue", true).OfType<TextBox>().Single();
        var apply = Button("applyRule");
        Measure($"duplicate-{size}", size == 5000 ? 5 : 1, () =>
        {
            input.Text = $"SERVICE-{size - n++ % 50}.example.com";
            apply.PerformClick();
        });
        if (!apply.Visible || !apply.Enabled || !input.Visible) throw new Exception("Duplicate accepted");
    }

    static async Task<double> Loopback(int bytes)
    {
        using var relay = new RelaySocksServer(0);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var token = limit.Token;
        var host = Encoding.ASCII.GetBytes(RelaySocksServer.HealthHost);
        const string prefix = "HEAD /tcp HTTP/1.1\r\nHost: health.host2vm-relay.invalid\r\nX-Test: ";
        string request = prefix + new string('a', bytes - prefix.Length - 4) + "\r\n\r\n";
        var batch = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat(request, 16)));
        var samples = new List<double>();
        for (int i = 0; i < 12; i++)
        {
            using var client = new TcpClient { NoDelay = true };
            await client.ConnectAsync(IPAddress.Loopback, relay.Port, token);
            var stream = client.GetStream();
            await stream.WriteAsync(new byte[] { 5, 1, 0, 5, 1, 0, 3, (byte)host.Length }.Concat(host).Concat(new byte[] { 0, 80 }).ToArray(), token);
            await stream.ReadExactlyAsync(new byte[12], token);
            using var reader = new StreamReader(stream, Encoding.ASCII);
            var watch = Stopwatch.StartNew();
            await stream.WriteAsync(batch, token);
            for (int k = 0; k < 16; k++)
            {
                if (await reader.ReadLineAsync(token) != "HTTP/1.1 503 Unavailable") throw new Exception("Wrong status");
                while (await reader.ReadLineAsync(token) is { Length: > 0 }) { }
            }
            if (await reader.ReadLineAsync(token) != null) throw new Exception("Unexpected extra response");
            if (i >= 3) samples.Add(watch.Elapsed.TotalMicroseconds / 16);
        }
        return Median(samples);
    }
}
