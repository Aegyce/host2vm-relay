using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Host2VMRelay;

// Only the selected prefixes and synthetic addresses belong to this adapter.
// A missing route_address would install a default route. Never emit an empty set.
internal static class StandaloneRoutes
{
    internal const string Adapter = "Host2VMRelay";
    private const string Fake4 = "198.18.0.0/15", Fake6 = "fc00:198:18::/48";
    private const string Link4 = "172.31.255.249/30", Link6 = "fdfe:dcba:198:18::1/126";

    internal static string? Build(string rules, string host, int port, bool udp, string? resolver)
    {
        var vm = IPAddress.Parse(host);
        if (vm.IsIPv4MappedToIPv6) vm = vm.MapToIPv4();
        var exact = new List<string>();
        var suffix = new List<string>();
        var addresses = new HashSet<string>();
        foreach (string line in Rules.Compile(rules).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith('#')) continue;
            var parts = line.Split(',');
            switch (parts[0])
            {
                case "DOMAIN": exact.Add(parts[1]); break;
                case "DOMAIN-SUFFIX": suffix.Add(parts[1]); break;
                case "IP-CIDR": case "IP-CIDR6": addresses.Add(Network(parts[1])); break;
                default: throw new FormatException("未知转发规则。");
            }
        }
        bool domains = exact.Count + suffix.Count > 0;
        if (!domains && addresses.Count == 0) return null;
        if (domains && (System.Net.IPNetwork.Parse(Fake4).Contains(vm) || System.Net.IPNetwork.Parse(Fake6).Contains(vm)))
            throw new IOException("虚拟机与独立模式的合成地址池冲突，请更换虚拟机地址。");
        var routes = new List<object>();
        var dnsRules = new List<object>();
        var servers = new List<object>();
        var exclusions = new List<string> { "127.0.0.0/8", "::1/128", HostRoute(vm) };
        var networks = udp ? new[] { "tcp", "udp" } : new[] { "tcp" };
        if (domains)
        {
            if (!IPAddress.TryParse(resolver, out var dns))
                throw new IOException("找不到宿主机 DNS 服务器，请检查网络后重试。");
            exclusions.Add(HostRoute(dns));
            servers.Add(new { type = "udp", tag = "system", server = dns.ToString() });
            servers.Add(new { type = "fakeip", tag = "selected", inet4_range = Fake4, inet6_range = Fake6 });
            dnsRules.Add(new { domain = exact, domain_suffix = suffix, query_type = new[] { "A", "AAAA" },
                action = "route", server = "selected", rewrite_ttl = 1 });
            routes.Add(new { domain = exact, domain_suffix = suffix, network = networks, action = "route", outbound = "vm" });
        }
        if (addresses.Count > 0)
            routes.Add(new { ip_cidr = addresses, network = networks, action = "route", outbound = "vm" });
        string[] included = domains ? addresses.Concat(new[] { Fake4, Fake6 }).Distinct().ToArray() : addresses.ToArray();
        var links = new List<string>();
        if (included.Any(cidr => !cidr.Contains(':'))) links.Add(Link4);
        if (included.Any(cidr => cidr.Contains(':'))) links.Add(Link6);
        if (links.Any(link => System.Net.IPNetwork.Parse(Network(link)).Contains(vm)))
            throw new IOException("虚拟机地址与独立虚拟网卡地址冲突。");
        var config = new
        {
            log = new { level = "info", timestamp = false },
            dns = domains ? new { servers, rules = dnsRules, final = "system" } : null,
            inbounds = new[] { new { type = "tun", tag = "selective", interface_name = Adapter, address = links,
                mtu = 1500, stack = "mixed", auto_route = true, dns_mode = domains ? "native" : "disabled",
                route_address = included, route_exclude_address = exclusions.Distinct() } },
            outbounds = new object[] {
                new { type = "socks", tag = "vm", server = "127.0.0.1", server_port = port, version = "5" },
                new { type = "direct", tag = "host" }
            },
            route = new { auto_detect_interface = true, default_domain_resolver = domains ? "system" : null,
                rules = routes, final = "host" }
        };
        return JsonSerializer.Serialize(config, new JsonSerializerOptions
            { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
    }

    private static string HostRoute(IPAddress address) =>
        new IPAddress(address.GetAddressBytes()) + (address.AddressFamily == AddressFamily.InterNetwork ? "/32" : "/128");

    private static string Network(string target)
    {
        int slash = target.IndexOf('/');
        byte[] bytes = IPAddress.Parse(target[..slash]).GetAddressBytes();
        int prefix = int.Parse(target[(slash + 1)..]);
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] &= (byte)(255 << Math.Clamp(i * 8 + 8 - prefix, 0, 8));
        return new IPAddress(bytes) + "/" + prefix;
    }
}
