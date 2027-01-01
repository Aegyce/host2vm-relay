using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Host2VMRelay;

public sealed partial class MainForm
{
    private static void VerifyStandalone(string engine, string output)
    {
        var profile = new Settings { Standalone = true, Rules = "app.example\n*.test.example\n10.2.0.0/16" };
        profile.Save();
        UiTheme.Configure(Settings.Load());
        using (var form = new MainForm())
        {
            form.Show();
            foreach (int page in new[] { OverviewPage, ConnectionPage, RulesPage, ClashPage })
            {
                form.SelectPage(page);
                UiAcceptance.Settle(form);
                if (!form.modeButton.Visible || !form.modeButton.AccessibleName!.Contains("独立分流")
                    || form.navigationButtons[ClashPage].Text != "独立分流" || !form.pages.Pages[page].Visible)
                    throw new Exception("Wrong mode navigation");
                if (page is OverviewPage or ClashPage)
                {
                    using var picture = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(picture, new Rectangle(Point.Empty, form.Size));
                    picture.Save(Path.ChangeExtension(output, $"{page}.png"));
                }
            }
            form.SelectPage(RulesPage);
            form.ruleText.Text += "\r\nmore.example";
            form.pages.Controls.Find("saveRules", true).OfType<Button>().Single().PerformClick();
            if (!Settings.Load().Rules.EndsWith("more.example")) throw new Exception("Independent rule edit not saved");
            if (!form.CanRestart()) throw new Exception("Saved rules blocked mode change");
            form.ChangeMode();
            if (!form.ReloadMode) throw new Exception("Mode change did not request reload");
        }
        if (Directory.Exists(ClashRuleFile.Folder)) throw new Exception("Standalone mode touched Clash");
        using (var clash = new MainForm())
        {
            clash.Show();
            if (clash.settings.Standalone || !File.Exists(ClashRuleFile.FilePath)
                || !File.ReadAllText(ClashRuleFile.FilePath).Contains("more.example"))
                throw new Exception("Switching to Clash lost rules");
            clash.ChangeMode();
        }
        if (!Settings.Load().Standalone || !Settings.Load().Rules.EndsWith("more.example"))
            throw new Exception("Mode round trip lost profile");
        using var corrupt = new MemoryStream(new byte[] { 0 });
        try { TunnelEngine.Verify(corrupt); throw new Exception("Accepted incorrect component digest"); }
        catch (IOException) { }
        Task.Run(() => ProbeEngine(engine, profile.Rules)).GetAwaiter().GetResult();
        File.WriteAllText(output, JsonSerializer.Serialize(new { Status = "PASS", Engine = TunnelEngine.Version }));
    }

    // Keep the actual DNS policy, routing rules, process lifetime and SOCKS
    // outbound. Replace only the privileged TUN ingress with loopback sockets.
    private static async Task ProbeEngine(string engine, string rules)
    {
        using var pin = File.OpenRead(engine);
        TunnelEngine.Verify(pin);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = limit.Token;
        static TcpListener Listen()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            return listener;
        }
        static int Port(TcpListener l) => ((IPEndPoint)l.LocalEndpoint).Port;
        using var bridge = Listen();
        using var bypass = Listen();
        using var ingress = Listen();
        using var dns = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int socks = Port(ingress), port = ((IPEndPoint)dns.Client.LocalEndPoint!).Port;
        var config = JsonNode.Parse(StandaloneRoutes.Build(rules, "192.0.2.9", Port(bridge), true, "127.0.0.1")!)!;
        config["inbounds"] = JsonSerializer.SerializeToNode(new object[] {
            new { type = "socks", listen = "127.0.0.1", listen_port = socks },
            new { type = "direct", tag = "dns-in", listen = "127.0.0.1", listen_port = port, network = "udp" }
        });
        config["route"]!["rules"]!.AsArray().Insert(0, JsonNode.Parse("""{"inbound":"dns-in","action":"hijack-dns"}"""));
        ingress.Stop();
        dns.Close();
        using var tunnel = new StandaloneTunnel();
        await tunnel.StartAsync(engine, config.ToJsonString(), token);
        using var query = new UdpClient(AddressFamily.InterNetwork);
        byte[] packet = Convert.FromHexString("12340100000100000000000003617070076578616d706c650000010001");
        await query.SendAsync(packet, new IPEndPoint(IPAddress.Loopback, port), token);
        var answer = (await query.ReceiveAsync(token)).Buffer;
        if (answer.Length < 16 || answer[^4] != 198 || answer[^3] is not (18 or 19)) throw new Exception("Fake IP lookup failed");
        var synth = new IPAddress(answer[^4..]);
        using var http = new HttpClient(new SocketsHttpHandler { Proxy = new WebProxy($"socks5://127.0.0.1:{socks}"), UseProxy = true });
        async Task Exchange(string address, string? expected)
        {
            var request = http.GetStringAsync($"http://{address}:{Port(bypass)}/", token);
            using var connection = await (expected == null ? bypass : bridge).AcceptTcpClientAsync(token);
            using var wire = connection.GetStream();
            async Task<byte[]> Read(int n)
            {
                byte[] data = new byte[n];
                await wire.ReadExactlyAsync(data, token);
                return data;
            }
            if (expected != null)
            {
                await Read((await Read(2))[1]);
                await wire.WriteAsync(new byte[] { 5, 0 }, token);
                byte kind = (await Read(4))[3];
                string target = kind == 3 ? Encoding.ASCII.GetString(await Read((await Read(1))[0])) : new IPAddress(await Read(4)).ToString();
                if (target != expected || System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(await Read(2)) != Port(bypass))
                    throw new Exception("Wrong destination " + target);
                await wire.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 80 }, token);
            }
            using var lines = new StreamReader(wire);
            while (await lines.ReadLineAsync(token) is { Length: > 0 }) { }
            await wire.WriteAsync("HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Length: 2\r\n\r\nok"u8.ToArray(), token);
            if (await request != "ok") throw new Exception("HTTP reply lost");
        }
        await Exchange(synth.ToString(), "app.example");
        await Exchange("foo.test.example", "foo.test.example");
        await Exchange("10.2.7.9", "10.2.7.9");
        await Exchange("127.0.0.1", null);
        tunnel.Dispose();
        using var test = new TcpListener(IPAddress.Loopback, socks);
        test.Start();
    }
}
