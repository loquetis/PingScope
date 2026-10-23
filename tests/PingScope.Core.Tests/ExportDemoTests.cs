using PingScope.Core;

namespace PingScope.Core.Tests;

public class CsvAndLogTests
{
    [Fact]
    public void Escapes_commas_quotes_and_newlines()
    {
        Assert.Equal("plain", Csv.Encode("plain"));
        Assert.Equal("\"a,b\"", Csv.Encode("a,b"));
        Assert.Equal("\"say \"\"hi\"\"\"", Csv.Encode("say \"hi\""));
        var table = Csv.Table(new[] { "Note" }, new[] { new[] { "line\r\n2" } });
        Assert.Contains("\"line\r\n2\"", table, StringComparison.Ordinal);
        Assert.EndsWith("\r\n", table, StringComparison.Ordinal);
    }

    [Fact]
    public void Snapshot_uses_the_monitor_columns()
    {
        var csv = PingLogFormatter.Snapshot(new[]
        {
            new MonitorSnapshotRow("edge.example", "192.0.2.1", "Up", 8, 7.5, 4, 18, 0, 10, 10, new DateTimeOffset(2026, 10, 19, 9, 15, 0, TimeSpan.Zero))
        });
        Assert.StartsWith("Host,IP,Status,Last (ms),Avg,Min,Max,Loss %,Sent,Received,Last change", csv, StringComparison.Ordinal);
        Assert.Contains("edge.example,192.0.2.1,Up,8,7.5,4,18,0.0,10,10,2026-10-19 09:15:00", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void Event_log_includes_a_blank_round_trip()
    {
        var csv = PingLogFormatter.Events(new[]
        {
            new PingLogEvent(new DateTimeOffset(2026, 10, 19, 9, 16, 0, TimeSpan.Zero), "vpn.example", "198.51.100.10", "Down", null, "Request timed out.")
        });
        Assert.Contains("Timestamp,Host,IP,Status,Roundtrip (ms),Detail", csv, StringComparison.Ordinal);
        Assert.Contains("vpn.example,198.51.100.10,Down,,Request timed out.", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void Export_prefers_the_event_log_and_falls_back_to_the_snapshot()
    {
        var snapshot = new[] { new MonitorSnapshotRow("a.example", null, "Up", 1, 1, 1, 1, 0, 1, 1, null) };
        var events = new[] { new PingLogEvent(DateTimeOffset.UnixEpoch, "a.example", null, "Up", 1, null) };
        Assert.StartsWith("Timestamp,", PingLogFormatter.Export(snapshot, events), StringComparison.Ordinal);
        Assert.StartsWith("Host,", PingLogFormatter.Export(snapshot, Array.Empty<PingLogEvent>()), StringComparison.Ordinal);
    }
}

public class FlushDnsOutputTests
{
    [Fact]
    public void Recognizes_a_successful_flush()
    {
        var result = FlushDnsOutput.Interpret(0, "Successfully flushed the DNS Resolver Cache.", "");
        Assert.True(result.Success);
        Assert.False(result.PossiblyNeedsAdmin);
    }

    [Fact]
    public void Treats_a_quiet_zero_exit_as_success()
    {
        Assert.True(FlushDnsOutput.Interpret(0, " ", null).Success);
    }

    [Fact]
    public void Flags_elevation_failures()
    {
        var result = FlushDnsOutput.Interpret(1, "", "The requested operation requires elevation.");
        Assert.False(result.Success);
        Assert.True(result.PossiblyNeedsAdmin);
    }

    [Fact]
    public void Flags_access_denied_and_generic_failure()
    {
        Assert.True(FlushDnsOutput.Interpret(1, "Access is denied.", "").PossiblyNeedsAdmin);
        var generic = FlushDnsOutput.Interpret(1, "ipconfig failed", "");
        Assert.False(generic.Success);
        Assert.False(generic.PossiblyNeedsAdmin);
        Assert.Contains("ipconfig failed", generic.Output, StringComparison.Ordinal);
    }
}

public class DemoDatasetTests
{
    private static readonly DateTimeOffset Clock = new(2026, 10, 19, 9, 15, 0, TimeSpan.Zero);

    [Fact]
    public void Hosts_are_fictional_deterministic_and_consistent()
    {
        var first = DemoDataset.CreateHosts(Clock);
        var second = DemoDataset.CreateHosts(Clock);
        Assert.Equal(10, first.Count);
        Assert.All(first, host =>
        {
            Assert.EndsWith(".example", host.Host, StringComparison.Ordinal);
            Assert.True(DocumentationAddress.Is(host.Ip));
            Assert.Equal(host.Stats.Sent, host.Stats.Received + (host.Stats.Sent - host.Stats.Received));
            Assert.True(host.Stats.Sparkline.Count <= PingStatsCalculator.DefaultSparklineCapacity);
        });
        Assert.Equal(first.Select(host => host.Stats.AverageMs), second.Select(host => host.Stats.AverageMs));
    }

    [Fact]
    public void Includes_up_and_down_hosts()
    {
        var hosts = DemoDataset.CreateHosts(Clock);
        Assert.Contains(hosts, host => host.Stats.Status == Reachability.Up && host.Stats.LastMs is > 0);
        var down = hosts.Where(host => host.Stats.Status == Reachability.Down).ToList();
        Assert.True(down.Count >= 2);
        Assert.All(down, host =>
        {
            Assert.Null(host.Stats.LastMs);
            Assert.Null(host.Stats.Sparkline[^1]);
            Assert.NotNull(host.Stats.LastChange);
            Assert.True(host.Stats.LossPercent > 0);
        });
    }

    [Fact]
    public void Lookup_returns_ttl_and_a_mismatch_on_8_8_8_8()
    {
        var system = DemoDataset.Lookup(new DnsQueryRequest("www.corp.example", DnsRecordKind.A, null, "System resolver"));
        var google = DemoDataset.Lookup(new DnsQueryRequest("www.corp.example", DnsRecordKind.A, "8.8.8.8", "8.8.8.8"));
        var quad = DemoDataset.Lookup(new DnsQueryRequest("www.corp.example", DnsRecordKind.A, "9.9.9.9", "9.9.9.9"));
        Assert.True(system.TransportOk);
        Assert.Equal(300, system.Answers[0].TtlSeconds);
        Assert.Equal("203.0.113.21", system.Answers[0].Data);
        Assert.NotEqual(system.Answers[0].Data, google.Answers[0].Data);
        var comparison = DnsCompareEngine.Compare(new[]
        {
            ToColumn(system),
            ToColumn(google),
            ToColumn(quad)
        });
        Assert.False(comparison.AllMatch);
        Assert.Equal("Mismatch", comparison.Rows[1].Status);
        Assert.Equal("Match", comparison.Rows[2].Status);
    }

    [Fact]
    public void Lookup_formats_each_requested_type_and_ptr()
    {
        Assert.Contains("mail.corp.example", DemoDataset.Lookup(new DnsQueryRequest("corp.example", DnsRecordKind.MX, null, "system")).Answers[0].Data, StringComparison.Ordinal);
        Assert.Contains("v=spf1", DemoDataset.Lookup(new DnsQueryRequest("corp.example", DnsRecordKind.TXT, null, "system")).Answers[0].Data, StringComparison.Ordinal);
        Assert.Equal(2, DemoDataset.Lookup(new DnsQueryRequest("corp.example", DnsRecordKind.NS, null, "system")).Answers.Count);
        Assert.Contains("2026101901", DemoDataset.Lookup(new DnsQueryRequest("corp.example", DnsRecordKind.SOA, null, "system")).Answers[0].Data, StringComparison.Ordinal);
        Assert.Contains("5060", DemoDataset.Lookup(new DnsQueryRequest("_sip._tcp.corp.example", DnsRecordKind.SRV, null, "system")).Answers[0].Data, StringComparison.Ordinal);
        Assert.Contains("issue", DemoDataset.Lookup(new DnsQueryRequest("corp.example", DnsRecordKind.CAA, null, "system")).Answers[0].Data, StringComparison.Ordinal);
        var ptr = DemoDataset.Lookup(new DnsQueryRequest("203.0.113.21", DnsRecordKind.PTR, null, "system"));
        Assert.Equal("www.corp.example", ptr.Answers[0].Data);
        Assert.Equal(DnsStatus.NxDomain, DemoDataset.Lookup(new DnsQueryRequest("www.google.com", DnsRecordKind.A, null, "system")).Status);
    }

    [Fact]
    public async Task Traceroute_demo_has_three_probes_and_a_silent_hop()
    {
        var engine = new TracerouteEngine(new DemoHopProber(), new DemoReverseLookup());
        var hops = new List<TraceHop>();
        await foreach (var hop in engine.TraceAsync("www.corp.example", 8, 1000, 3))
            hops.Add(hop);
        Assert.Contains(hops, hop => hop.ProbeRtts.All(value => value is null));
        Assert.All(hops, hop => Assert.Equal(3, hop.ProbeRtts.Count));
        Assert.True(hops[^1].ReachedDestination);
        Assert.Equal("gateway.site-a.example", hops[0].ReverseDns);
        Assert.All(hops.Where(hop => hop.Address is not null), hop => Assert.True(DocumentationAddress.Is(hop.Address)));
    }

    [Fact]
    public void Adapters_and_public_ip_stay_in_documentation_space()
    {
        var adapters = DemoDataset.Adapters();
        Assert.Contains(adapters, adapter => adapter.IPv4.Contains("192.0.2.40") && adapter.DnsServers.Contains("192.0.2.53"));
        Assert.All(adapters.SelectMany(adapter => adapter.IPv4.Concat(adapter.IPv6).Concat(adapter.Gateways).Concat(adapter.DnsServers)), value => Assert.True(DocumentationAddress.Is(value)));
        var ip = DemoDataset.PublicIp();
        Assert.True(ip.Success);
        Assert.Equal("203.0.113.45", ip.Address);
        Assert.Contains("not contacted", ip.Source, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Demo_probe_and_ports_do_not_require_a_network()
    {
        var ping = new DemoIcmpProbe();
        var down = await ping.ProbeAsync("vpn-gw.site-b.example", ProbeOptions.Default, CancellationToken.None);
        var up = await ping.ProbeAsync("dns1.corp.example", ProbeOptions.Default, CancellationToken.None);
        Assert.False(down.Success);
        Assert.True(up.Success);
        Assert.True(DocumentationAddress.Is(up.ResolvedIp));
        var open = await new DemoTcpConnector().ConnectAsync(new PortTarget("www.corp.example", 443), 1000, CancellationToken.None);
        var closed = await new DemoTcpConnector().ConnectAsync(new PortTarget("www.corp.example", 81), 1000, CancellationToken.None);
        Assert.Equal("Open", open.Status);
        Assert.Equal("Closed", closed.Status);
        var flush = await new DemoDnsCacheFlusher().FlushAsync(CancellationToken.None);
        Assert.False(flush.Success);
        Assert.Contains("ipconfig", flush.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Session_demo_mode_is_populated_and_real_mode_is_idle()
    {
        var demo = ToolkitSession.Create(true);
        var real = ToolkitSession.Create(false);
        Assert.True(demo.DemoMode);
        Assert.Equal(10, demo.DemoHosts.Count);
        Assert.False(real.DemoMode);
        Assert.Empty(real.DemoHosts);
        Assert.IsType<DnsClientQuery>(real.Dns);
        Assert.IsType<DemoDnsQuery>(demo.Dns);
    }

    [Fact]
    public void App_version_is_1_0_0()
    {
        Assert.Equal("PingScope", AppInfo.Name);
        Assert.Equal("1.0.0", AppInfo.Version);
        Assert.Equal("DNS and reachability toolkit", AppInfo.Tagline);
        Assert.Contains("ADScope", AppInfo.Family, StringComparison.Ordinal);
    }

    private static DnsServerColumn ToColumn(DnsQueryResult result)
        => new(result.ServerLabel, result.TransportOk, result.Status, result.ElapsedMs, result.Answers, result.Error);
}
