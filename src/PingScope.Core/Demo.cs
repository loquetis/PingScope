using System.Net;
using System.Net.Sockets;

namespace PingScope.Core;

public sealed record DemoHost(string Host, string Ip, PingStatsSnapshot Stats);

public static class DocumentationAddress
{
    public static bool Is(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !IPAddress.TryParse(text.Trim(), out var address))
            return false;
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork && bytes.Length == 4)
        {
            if (bytes[0] == 192 && bytes[1] == 0 && bytes[2] == 2)
                return true;
            if (bytes[0] == 198 && bytes[1] == 51 && bytes[2] == 100)
                return true;
            if (bytes[0] == 203 && bytes[1] == 0 && bytes[2] == 113)
                return true;
            return false;
        }

        return bytes.Length == 16 && bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0d && bytes[3] == 0xb8;
    }
}

public static class DemoDataset
{
    private static readonly Dictionary<string, string> KnownIps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["edge-fw.site-a.example"] = "192.0.2.1",
        ["core-sw.site-a.example"] = "192.0.2.2",
        ["vpn-gw.site-b.example"] = "198.51.100.10",
        ["dc01.ad.example"] = "192.0.2.21",
        ["files.corp.example"] = "192.0.2.30",
        ["app-01.prod.example"] = "203.0.113.21",
        ["app-02.prod.example"] = "203.0.113.22",
        ["mon-01.lab.example"] = "198.51.100.50",
        ["dns1.corp.example"] = "192.0.2.53",
        ["backup.dr.example"] = "203.0.113.80",
        ["gateway.site-a.example"] = "192.0.2.1",
        ["edge.provider.example"] = "198.51.100.1",
        ["www.corp.example"] = "203.0.113.21",
        ["mail.corp.example"] = "203.0.113.25",
        ["ns1.corp.example"] = "192.0.2.53",
        ["ns2.corp.example"] = "192.0.2.54"
    };

    private static readonly Dictionary<string, string> ReverseNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["192.0.2.1"] = "gateway.site-a.example",
        ["192.0.2.2"] = "core-sw.site-a.example",
        ["192.0.2.21"] = "dc01.ad.example",
        ["192.0.2.30"] = "files.corp.example",
        ["192.0.2.53"] = "dns1.corp.example",
        ["192.0.2.54"] = "ns2.corp.example",
        ["198.51.100.1"] = "edge.provider.example",
        ["198.51.100.10"] = "vpn-gw.site-b.example",
        ["198.51.100.50"] = "mon-01.lab.example",
        ["203.0.113.10"] = "host.corp.example",
        ["203.0.113.21"] = "www.corp.example",
        ["203.0.113.22"] = "app-02.prod.example",
        ["203.0.113.25"] = "mail.corp.example",
        ["203.0.113.30"] = "stale.corp.example",
        ["203.0.113.45"] = "edge.corp.example",
        ["203.0.113.80"] = "backup.dr.example"
    };

    public static IReadOnlyList<DemoHost> CreateHosts(DateTimeOffset? now = null)
    {
        var clock = now ?? DateTimeOffset.Now;
        return new[]
        {
            Build("edge-fw.site-a.example", "192.0.2.1", 11, 8, 3, 240, 0, false, clock),
            Build("core-sw.site-a.example", "192.0.2.2", 17, 3, 1, 240, 0, false, clock),
            Build("vpn-gw.site-b.example", "198.51.100.10", 23, 38, 8, 210, 30, true, clock),
            Build("dc01.ad.example", "192.0.2.21", 29, 14, 4, 240, 0, false, clock),
            Build("files.corp.example", "192.0.2.30", 31, 28, 12, 234, 6, false, clock),
            Build("app-01.prod.example", "203.0.113.21", 37, 18, 2, 240, 0, false, clock),
            Build("app-02.prod.example", "203.0.113.22", 41, 18, 3, 216, 24, true, clock),
            Build("mon-01.lab.example", "198.51.100.50", 43, 80, 18, 239, 1, false, clock),
            Build("dns1.corp.example", "192.0.2.53", 47, 2, 1, 240, 0, false, clock),
            Build("backup.dr.example", "203.0.113.80", 53, 48, 15, 235, 5, false, clock)
        };
    }

    public static string IpFor(string host)
    {
        if (HostListParser.TryNormalize(host, out var name, out _) && KnownIps.TryGetValue(name, out var known))
            return known;
        var n = 10 + (Math.Abs(Stable(host)) % 200);
        return "203.0.113." + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public static ProbeResult Probe(string host, ProbeOptions options)
    {
        var errors = ProbeOptionsValidator.ValidateProbe(options);
        if (errors.Count > 0)
            return new ProbeResult(false, null, null, null, errors[0]);
        if (!HostListParser.TryNormalize(host, out var name, out var error))
            return new ProbeResult(false, null, null, null, error ?? "Host is required.");

        var ip = IpFor(name);
        var down = name.Contains("vpn-gw", StringComparison.OrdinalIgnoreCase)
            || name.Contains("app-02", StringComparison.OrdinalIgnoreCase)
            || name.Contains("-down", StringComparison.OrdinalIgnoreCase);
        if (down)
            return new ProbeResult(false, null, ip, null, "Request timed out.");

        var rtt = Math.Max(1, 4 + (Math.Abs(Stable(name)) % 70));
        if (options.PayloadSize > 1400 && options.DontFragment)
            return new ProbeResult(false, null, ip, null, "Packet too big (Don't Fragment set).");
        return new ProbeResult(true, rtt, ip, Math.Min(64, options.Ttl), "Reply");
    }

    public static DnsQueryResult Lookup(DnsQueryRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var label = string.IsNullOrWhiteSpace(request.ServerLabel) ? "Demo resolver" : request.ServerLabel;
        var nameError = DnsQueryValidator.Validate(request.Name, request.Kind);
        if (nameError is not null)
            return new DnsQueryResult(label, false, DnsStatus.Other, 0, Array.Empty<DnsAnswer>(), nameError);

        var server = request.Server?.Trim();
        if (!string.IsNullOrWhiteSpace(server) && !IPAddress.TryParse(server, out _))
            return new DnsQueryResult(label, false, DnsStatus.Other, 0, Array.Empty<DnsAnswer>(), "Enter the DNS server as an IPv4 or IPv6 address.");

        var elapsed = ElapsedFor(server);
        if (request.Kind == DnsRecordKind.PTR)
        {
            var ip = request.Name.Trim();
            if (ReverseNames.TryGetValue(ip, out var ptr))
                return Ok(label, elapsed, new DnsAnswer("PTR", ip, 300, ptr));
            return new DnsQueryResult(label, true, DnsStatus.NxDomain, elapsed, Array.Empty<DnsAnswer>(), null);
        }

        if (!HostListParser.TryNormalize(request.Name, out var name, out _))
            return new DnsQueryResult(label, false, DnsStatus.Other, elapsed, Array.Empty<DnsAnswer>(), "Enter a DNS name.");
        if (!name.EndsWith(".example", StringComparison.OrdinalIgnoreCase) && !name.Equals("example", StringComparison.OrdinalIgnoreCase))
            return new DnsQueryResult(label, true, DnsStatus.NxDomain, elapsed, Array.Empty<DnsAnswer>(), null);

        var answers = AnswersFor(name, request.Kind, server);
        var status = answers.Count == 0 ? DnsStatus.NxDomain : DnsStatus.NoError;
        return new DnsQueryResult(label, true, status, elapsed, answers, null);
    }

    public static IReadOnlyList<AdapterInfo> Adapters() => new[]
    {
        new AdapterInfo(
            "Ethernet",
            "Contoso Virtual Ethernet",
            "Ethernet",
            "Up",
            "02-00-5E-10-00-01",
            new[] { "192.0.2.40" },
            new[] { "2001:db8:10::40" },
            new[] { "192.0.2.1" },
            new[] { "192.0.2.53", "192.0.2.54" }),
        new AdapterInfo(
            "Wi-Fi",
            "Contoso Wireless",
            "Wireless80211",
            "Down",
            "02-00-5E-10-00-02",
            Array.Empty<string>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            Array.Empty<string>())
    };

    public static PublicIpResult PublicIp()
        => new(true, "203.0.113.45", "Demo data (external lookup was not contacted)", null);

    public static string? Reverse(string ip)
        => ReverseNames.TryGetValue(ip.Trim(), out var name) ? name : null;

    private static DemoHost Build(string host, string ip, int seed, int baseMs, int jitter, int successes, int failures, bool failuresLast, DateTimeOffset now)
    {
        var calc = new PingStatsCalculator();
        var rng = new Random(seed);
        var stamp = now.AddSeconds(-2d * (successes + failures));
        void Ok()
        {
            var rtt = Math.Max(1, baseMs + rng.Next(-jitter, jitter + 1));
            calc.Record(new PingSample(stamp, true, rtt, ip, null));
            stamp = stamp.AddSeconds(2);
        }

        void Down()
        {
            calc.Record(new PingSample(stamp, false, null, null, "Request timed out."));
            stamp = stamp.AddSeconds(2);
        }

        if (failuresLast)
        {
            for (var i = 0; i < successes; i++) Ok();
            for (var i = 0; i < failures; i++) Down();
        }
        else
        {
            for (var i = 0; i < failures; i++) Down();
            for (var i = 0; i < successes; i++) Ok();
        }

        return new DemoHost(host, ip, calc.Snapshot());
    }

    private static IReadOnlyList<DnsAnswer> AnswersFor(string name, DnsRecordKind kind, string? server)
    {
        var zone = name.EndsWith(".corp.example", StringComparison.OrdinalIgnoreCase) || name.Equals("corp.example", StringComparison.OrdinalIgnoreCase);
        var owner = zone ? name : name;
        if (kind == DnsRecordKind.A && name.Equals("www.corp.example", StringComparison.OrdinalIgnoreCase))
        {
            var address = server == "8.8.8.8" ? "203.0.113.30" : "203.0.113.21";
            return new[] { new DnsAnswer("A", name, 300, address) };
        }

        return kind switch
        {
            DnsRecordKind.A => new[] { new DnsAnswer("A", owner, 300, IpFor(name)) },
            DnsRecordKind.AAAA => new[] { new DnsAnswer("AAAA", owner, 300, "2001:db8:10::21") },
            DnsRecordKind.CNAME => name.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                ? new[] { new DnsAnswer("CNAME", name, 600, "app." + name[4..]) }
                : Array.Empty<DnsAnswer>(),
            DnsRecordKind.MX => new[] { new DnsAnswer("MX", owner, 3600, "10 mail.corp.example") },
            DnsRecordKind.TXT => new[] { new DnsAnswer("TXT", owner, 3600, "v=spf1 include:_spf.corp.example -all") },
            DnsRecordKind.NS => new[]
            {
                new DnsAnswer("NS", owner, 3600, "ns1.corp.example"),
                new DnsAnswer("NS", owner, 3600, "ns2.corp.example")
            },
            DnsRecordKind.SOA => new[] { new DnsAnswer("SOA", owner, 3600, "ns1.corp.example hostmaster.corp.example 2026101901 7200 3600 1209600 300") },
            DnsRecordKind.SRV => new[] { new DnsAnswer("SRV", owner, 300, "0 5 5060 sip.corp.example") },
            DnsRecordKind.CAA => new[] { new DnsAnswer("CAA", owner, 3600, "0 issue \"letsencrypt.org\"") },
            _ => Array.Empty<DnsAnswer>()
        };
    }

    private static DnsQueryResult Ok(string label, int elapsed, params DnsAnswer[] answers)
        => new(label, true, DnsStatus.NoError, elapsed, answers, null);

    private static int ElapsedFor(string? server) => server switch
    {
        null or "" => 11,
        "1.1.1.1" => 14,
        "8.8.8.8" => 18,
        "9.9.9.9" => 16,
        _ => 21
    };

    private static int Stable(string text)
    {
        unchecked
        {
            var hash = 17;
            foreach (var c in text)
                hash = (hash * 31) + char.ToLowerInvariant(c);
            return hash;
        }
    }
}

public sealed class DemoIcmpProbe : IIcmpProbe
{
    public Task<ProbeResult> ProbeAsync(string host, ProbeOptions options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(DemoDataset.Probe(host, options));
    }
}

public sealed class DemoHopProber : IHopProber
{
    public Task<HopProbeResult> ProbeAsync(string target, int ttl, int probeIndex, int timeoutMs, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        HopProbeResult result = ttl switch
        {
            1 => new HopProbeResult(ttl, probeIndex, true, 1 + probeIndex, "192.0.2.1", false),
            2 => new HopProbeResult(ttl, probeIndex, true, 3 + probeIndex, "192.0.2.2", false),
            3 => new HopProbeResult(ttl, probeIndex, false, null, null, false),
            4 => new HopProbeResult(ttl, probeIndex, true, 11 + probeIndex, "198.51.100.1", false),
            _ => new HopProbeResult(ttl, probeIndex, true, 20 + probeIndex, "203.0.113.10", true)
        };
        return Task.FromResult(result);
    }
}

public sealed class DemoReverseLookup : IReverseLookup
{
    public Task<string?> LookupAsync(string ipAddress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(DemoDataset.Reverse(ipAddress));
    }
}

public sealed class DemoDnsQuery : IDnsQuery
{
    public Task<DnsQueryResult> QueryAsync(DnsQueryRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(DemoDataset.Lookup(request));
    }
}

public sealed class DemoTcpConnector : ITcpConnector
{
    public Task<PortCheckResult> ConnectAsync(PortTarget target, int timeoutMs, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (target.Port is 135 or 445)
            return Task.FromResult(new PortCheckResult(target.Host, target.Port, false, timeoutMs, "Timed out", "Connection timed out."));
        if (target.Port is 22 or 53 or 80 or 443 or 853 or 3389)
            return Task.FromResult(new PortCheckResult(target.Host, target.Port, true, 8 + (target.Port % 9), "Open", null));
        return Task.FromResult(new PortCheckResult(target.Host, target.Port, false, 3, "Closed", "Connection refused."));
    }
}

public sealed class DemoNetworkInfoSource : INetworkInfoSource
{
    public IReadOnlyList<AdapterInfo> GetAdapters() => DemoDataset.Adapters();

    public IReadOnlyList<string> GetDnsServers()
        => GetAdapters().SelectMany(adapter => adapter.DnsServers).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

public sealed class DemoPublicIpLookup : IPublicIpLookup
{
    public Task<PublicIpResult> LookupAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(DemoDataset.PublicIp());
    }
}

public sealed class DemoDnsCacheFlusher : IDnsCacheFlusher
{
    public Task<CommandResult> FlushAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new CommandResult(false, "Demo mode does not run ipconfig /flushdns.", false));
    }
}
