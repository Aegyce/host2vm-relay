using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Host2VMRelay;

public static class Rules
{
    public static string Compile(string input)
    {
        var result = new List<string>();
        foreach (var raw in input.Split('\n'))
        {
            var value = raw.Trim();
            if (value.Length == 0 || value.StartsWith('#')) continue;
            result.Add(CompileTarget(value));
        }
        return result.Count == 0 ? "# No forwarding rules\n" : string.Join("\n", result.Distinct()) + "\n";
    }

    internal static string CompileTarget(string value)
    {
        if (value.Contains('\n') || value.Contains('\r')) throw new FormatException("每行只能填写一个目标。");
        if (value.Contains(',')) throw new FormatException("请输入域名或 IP，不要输入 Clash 规则：" + value);
        int slash = value.IndexOf('/');
        if (IPAddress.TryParse(value.AsSpan(0, slash < 0 ? value.Length : slash), out var ip))
        {
            bool v4 = ip.AddressFamily == AddressFamily.InterNetwork;
            int max = v4 ? 32 : 128, bits = max;
            if (slash >= 0 && (!int.TryParse(value.AsSpan(slash + 1), out bits) || bits < 0 || bits > max))
                throw new FormatException("无效网段（不要输入网址或路径）：" + value);
            return (v4 ? "IP-CIDR," : "IP-CIDR6,") + ip + "/" + bits + ",no-resolve";
        }
        if (slash >= 0) throw new FormatException("无效网段（不要输入网址或路径）：" + value);
        bool suffix = value.StartsWith("*.") || value.StartsWith("+.");
        string domain = suffix ? value[2..] : value;
        try { domain = new System.Globalization.IdnMapping().GetAscii(domain.TrimEnd('.')).ToLowerInvariant(); }
        catch (ArgumentException) { throw new FormatException("无效域名：" + value); }
        if (domain.Length > 253 || !domain.Contains('.') || domain.Split('.').Any(x => !Regex.IsMatch(x, "^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$")) || Regex.IsMatch(domain, "^[0-9.]+$"))
            throw new FormatException("无效域名或 IP：" + value);
        return (suffix ? "DOMAIN-SUFFIX," : "DOMAIN,") + domain;
    }
}
