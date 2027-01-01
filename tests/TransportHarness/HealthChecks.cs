using System.Net;
using System.Net.Sockets;
using System.Text;
using Host2VMRelay;

internal static class HealthChecks
{
    public static async Task RunAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var relay = new RelaySocksServer(0);
        relay.SetUpstream(12345, null);
        using var client = await Connect(relay.Port, token);
        var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
        async Task Probe(string path, int status, bool close = false)
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HEAD /{path} HTTP/1.1\r\nHost: {RelaySocksServer.HealthHost}\r\nConnection: {(close ? "close" : "keep-alive")}\r\n\r\n"), token);
            string? line = await reader.ReadLineAsync(token);
            if (line != $"HTTP/1.1 {status} {(status == 204 ? "No Content" : "Unavailable")}") throw new IOException("Unexpected probe response: " + line);
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync(token))) { }
            Console.WriteLine($"PASS same connection /{path}: {status}");
        }
        await Probe("tcp", 204);
        await Probe("tcp", 204);
        await Probe("udp", 503);
        relay.SetUpstream(0, null);
        await Probe("tcp", 503, true);
        if (await reader.ReadLineAsync(token) is not null) throw new IOException("Close request was ignored");
        Console.WriteLine("PASS health changes are reevaluated and explicit close is honored");

        const string head = "HEAD /tcp HTTP/1.1\r\n";
        async Task Exchange(string input, int expected, int split = 0)
        {
            using var peer = await Connect(relay.Port, token);
            var socket = peer.GetStream();
            byte[] data = Encoding.ASCII.GetBytes(input);
            if (split > 0)
            {
                await socket.WriteAsync(data.AsMemory(0, split), token);
                await Task.Delay(10, token);
            }
            await socket.WriteAsync(data.AsMemory(split), token);
            using var lines = new StreamReader(socket, Encoding.ASCII);
            for (int i = 0; i < expected; i++)
            {
                if (await lines.ReadLineAsync(token) != "HTTP/1.1 503 Unavailable") throw new IOException("Missing pipelined response");
                while (!string.IsNullOrEmpty(await lines.ReadLineAsync(token))) { }
            }
            try
            {
                if (await lines.ReadLineAsync(token) != null) throw new IOException("Unexpected extra response");
            }
            // Closing with unread bytes can reset the peer instead of delivering EOF.
            catch (IOException ex) when (expected == 0 && ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset }) { }
        }
        string max = head + "X: " + new string('a', 8192 - head.Length - 7) + "\r\n\r\n";
        string final = "GET /udp HTTP/1.1\r\nConnection: close\r\n\r\n";
        for (int i = 1; i <= 3; i++) await Exchange(max + final, 2, max.Length - i);
        await Exchange(string.Concat(Enumerable.Repeat(head + "\r\n", 17)), 16);
        await Exchange(max.Insert(head.Length + 4, "x"), 0);
        await Exchange(head + "Content-Length: 1\r\n\r\nx" + final, 0);
        await Exchange(head + "Transfer-Encoding: chunked\r\n\r\n", 0);
        Console.WriteLine("PASS bounded, fragmented and pipelined health headers");
    }
    private static async Task<TcpClient> Connect(int port, CancellationToken token)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, token);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 5, 1, 0 }, token);
        await stream.ReadExactlyAsync(new byte[2], token);
        var host = Encoding.ASCII.GetBytes(RelaySocksServer.HealthHost);
        await stream.WriteAsync(new byte[] { 5, 1, 0, 3, (byte)host.Length }.Concat(host).Concat(new byte[] { 0, 80 }).ToArray(), token);
        var reply = new byte[10]; await stream.ReadExactlyAsync(reply, token);
        if (reply[1] != 0) throw new IOException("Health SOCKS connect failed");
        return client;
    }
}
