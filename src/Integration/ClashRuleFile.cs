namespace Host2VMRelay;

public static class ClashRuleFile
{
    public const string DisabledPayload = "DOMAIN,disabled.host2vm-relay.invalid\n";
    public static readonly string DefaultFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "io.github.clash-verge-rev.clash-verge-rev", "rules");
    public static string Folder = DefaultFolder;
    public static string FilePath => Path.Combine(Folder, ClashRelayProtocol.Tcp.FileName);
    public static string UdpFilePath => Path.Combine(Folder, ClashRelayProtocol.Udp.FileName);
    public static bool Write(string payload) => WritePath(FilePath, payload);
    public static bool WriteUdp(string payload) => WritePath(UdpFilePath, payload);
    private static bool WritePath(string path, string payload)
    {
        string content = string.IsNullOrWhiteSpace(payload) ? DisabledPayload : payload.Replace("\r\n", "\n");
        if (!content.EndsWith('\n')) content += "\n";
        if (File.Exists(path) && Matches(path, content)) return false;
        Directory.CreateDirectory(Folder);
        SettingsLocation.AtomicWrite(path, content, true);
        return true;
    }
    // Detect even same-size external edits with restored timestamps. Comparing in
    // blocks avoids materializing two full strings on every connected poll.
    private static bool Matches(string path, ReadOnlySpan<char> expected)
    {
        using var reader = File.OpenText(path);
        Span<char> block = stackalloc char[4096];
        int n;
        while ((n = reader.Read(block)) != 0)
        {
            if (!expected.StartsWith(block[..n], StringComparison.Ordinal)) return false;
            expected = expected[n..];
        }
        return expected.IsEmpty;
    }
    public static void Disable() { Write(DisabledPayload); WriteUdp(DisabledPayload); }
}
