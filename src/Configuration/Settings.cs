using System.Text.Json;

namespace Host2VMRelay;

public sealed class Settings
{
    public const int MinUiScalePercent = 75, MaxUiScalePercent = 110;
    public const decimal MinFontSizePoints = 8m, MaxFontSizePoints = 10.5m;
    public string Host { get; set; } = "192.168.229.10";
    public int Port { get; set; } = 22;
    public string User { get; set; } = "";
    public int SocksPort { get; set; } = 1080;
    public string KeyPath { get; set; } = "";
    public bool UseKey { get; set; }
    public bool RememberSecret { get; set; } = true;
    public string ProtectedSecret { get; set; } = "";
    public bool Reconnect { get; set; } = true;
    public bool Standalone { get; set; }
    public bool EnableUdp { get; set; } = true;
    public string Rules { get; set; } = "# 每行填写一个域名、IP 或网段";
    public string TestUrl { get; set; } = "https://example.com/";
    public int UiScalePercent { get; set; } = 100;
    public decimal FontSizePoints { get; set; } = 9m;
    public bool ShowConnectionNotifications { get; set; } = true;
    public bool LogForwardingRequests { get; set; } = true;
    public bool SilentStart { get; set; }
    public ConnectionSchedule Schedule { get; set; } = new();
    public CalendarUpdateSettings CalendarUpdate { get; set; } = new();
    public Dictionary<int, string> CalendarYears { get; set; } = new();
    public int ReconnectDelaySeconds { get; set; } = 15;
    public const int MinConcurrentConnections = 64, MaxConcurrentConnections = 2048;
    public int ConcurrentConnectionLimit { get; set; } = 512;
    public Dictionary<string, string> HostKeys { get; set; } = new();

    public static readonly string DefaultFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Host2VMRelay");
    // Diagnostic processes override Folder without reading the real bootstrap file.
    public static string Folder = DefaultFolder;
    private static string LegacyFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Host2VMRelay");
    public static SettingsLocation Location => new(Path.Combine(LegacyFolder, "storage.json"), DefaultFolder);

    public static void InitializeLocation() => Folder = Location.Resolve();
    public static Settings Load()
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, "settings.json");
        if (!File.Exists(path) && SettingsLocation.SameFolder(Folder, DefaultFolder))
        {
            var legacy = Path.Combine(LegacyFolder, "settings.json");
            if (File.Exists(legacy)) File.Copy(legacy, path, false);
        }
        if (!File.Exists(path)) return new()
        {
            Standalone = SettingsLocation.SameFolder(ClashRuleFile.Folder, ClashRuleFile.DefaultFolder)
                && !Directory.Exists(Path.GetDirectoryName(ClashRuleFile.DefaultFolder))
        };
        return Deserialize(File.ReadAllText(path));
    }

    internal static Settings Deserialize(string content)
    {
        var settings = JsonSerializer.Deserialize<Settings>(content)
            ?? throw new IOException("settings.json 内容为空，未自动重置配置。");
        settings.Validate();
        return settings;
    }
    private void Validate()
    {
        if (Schedule is null) throw new IOException("settings.json 的定时连接配置不能为空。");
        Schedule.Validate();
        if (CalendarUpdate is null || CalendarYears is null || CalendarYears.Count > 20)
            throw new IOException("settings.json 的日历更新配置无效。");
        CalendarUpdate.Validate();
        foreach (var year in CalendarYears)
            if (year.Value is null || HolidayYear.Parse(year.Value, year.Key) is null)
                throw new IOException("缓存日历不完整，请修正配置后重试。");
        if (ConcurrentConnectionLimit is < MinConcurrentConnections or > MaxConcurrentConnections)
            throw new IOException("并发连接上限必须在 64～2048 之间，请修正 settings.json。");
        if (UiScalePercent is < MinUiScalePercent or > MaxUiScalePercent || FontSizePoints is < MinFontSizePoints or > MaxFontSizePoints || ReconnectDelaySeconds is < 5 or > 120)
            throw new IOException("界面缩放、字体大小或重连间隔超出支持范围，请修正 settings.json。");
        // Fail before binding controls or publishing a profile. Never silently reset
        // an invalid port or trust store, which could select a different endpoint.
        if (Port is < 1 or > 65535 || SocksPort is < 1024 or > 65535)
            throw new IOException("settings.json 的 SSH/SOCKS 端口超出有效范围，请修正配置后重试。");
        if (Host is null || User is null || KeyPath is null || ProtectedSecret is null || Rules is null || TestUrl is null ||
            HostKeys is null || HostKeys.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value)))
            throw new IOException("settings.json 包含无效的空字段或主机指纹，请修正配置后重试；原文件未修改。");
    }
    internal string Serialize()
    {
        Validate();
        return JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
    }
    public void Save() => SettingsLocation.AtomicWrite(Path.Combine(Folder, "settings.json"), Serialize(), true);
    /// <summary>Persist a detached candidate before publishing it to readers of the active profile.</summary>
    public Settings SaveUpdated(Action<Settings> update)
    {
        var candidate = (Settings)MemberwiseClone();
        candidate.HostKeys = new Dictionary<string, string>(HostKeys);
        candidate.Schedule = new ConnectionSchedule { Enabled = Schedule.Enabled, Start = Schedule.Start,
            End = Schedule.End, Workdays = Schedule.Workdays, RestDays = Schedule.RestDays };
        candidate.CalendarUpdate = CalendarUpdate.Copy();
        candidate.CalendarYears = new Dictionary<int, string>(CalendarYears);
        update(candidate);
        candidate.Save();
        return candidate;
    }
    public void ChangeFolder(string target, bool replaceExisting = false)
    {
        Folder = Location.Relocate(Folder, target, this, replaceExisting);
    }
}
