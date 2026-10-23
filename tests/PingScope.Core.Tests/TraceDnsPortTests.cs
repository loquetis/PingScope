using System.Net;
using DnsClient;
using DnsClient.Protocol;
using PingScope.Core;

namespace PingScope.Core.Tests;

public class HopReplyInterpreterTests
{
    [Fact]
    public void Success_is_the_destination()
    {
        var hop = HopReplyInterpreter.Interpret(8, 1, System.Net.NetworkInformation.IPStatus.Success, 20, IPAddress.Parse("203.0.113.10"));
        Assert.True(hop.GotReply);
        Assert.True(hop.IsDestination);
        Assert.Equal("203.0.113.10", hop.Address);
        Assert.Equal(20, hop.RoundtripMs);
    }

    [Fact]
    public void Ttl_expired_is_an_intermediate_hop()
    {
        var hop = HopReplyInterpreter.Interpret(2, 2, System.Net.NetworkInformation.IPStatus.TtlExpired, 4, IPAddress.Parse("192.0.2.1"));
        Assert.True(hop.GotReply);
        Assert.False(hop.IsDestination);
        Assert.Equal("192.0.2.1", hop.Address);
    }

    [Fact]
    public void Timeout_has_no_address()
    {
        var hop = HopReplyInterpreter.Interpret(3, 1, System.Net.NetworkInformation.IPStatus.TimedOut, 0, IPAddress.Any);
        Assert.False(hop.GotReply);
        Assert.Null(hop.Address);
        Assert.False(hop.IsDestination);
    }
}

public class TraceHopAggregatorTests
{
    [Fact]
    public void Averages_successful_probes_only()
    {
        var hop = TraceHopAggregator.Aggregate(1, new[]
        {
            Probe(10, "192.0.2.1"),
            Probe(null, null),
            Probe(30, "192.0.2.1")
        }, "gateway.example");
        Assert.Equal(new long?[] { 10, null, 30 }, hop.ProbeRtts);
        Assert.Equal(20, hop.AverageMs);
        Assert.Equal("192.0.2.1", hop.Address);
        Assert.Equal("gateway.example", hop.ReverseDns);
    }

    [Fact]
    public void All_timeouts_leave_the_hop_blank()
    {
        var hop = TraceHopAggregator.Aggregate(4, new[]
        {
            Probe(null, null),
            Probe(null, null),
            Probe(null, null)
        }, null);
        Assert.Null(hop.Address);
        Assert.Null(hop.AverageMs);
        Assert.All(hop.ProbeRtts, value => Assert.Null(value));
        Assert.False(hop.ReachedDestination);
    }

    [Fact]
    public void Picks_the_majority_address()
    {
        var hop = TraceHopAggregator.Aggregate(2, new[]
        {
            Probe(5, "192.0.2.2"),
            Probe(6, "192.0.2.1"),
            Probe(7, "192.0.2.1")
        }, null);
        Assert.Equal("192.0.2.1", hop.Address);
    }

    [Fact]
    public void A_tie_keeps_the_first_address()
    {
        var hop = TraceHopAggregator.Aggregate(2, new[]
        {
            Probe(5, "192.0.2.1"),
            Probe(6, "192.0.2.2")
        }, null);
        Assert.Equal("192.0.2.1", hop.Address);
    }

    [Fact]
    public void Any_destination_probe_marks_the_hop()
    {
        var hop = TraceHopAggregator.Aggregate(5, new[]
        {
            new HopProbeResult(5, 1, false, null, null, false),
            new HopProbeResult(5, 2, true, 12, "203.0.113.10", true)
        }, null);
        Assert.True(hop.ReachedDestination);
    }

    private static HopProbeResult Probe(long? rtt, string? address)
        => new(1, 1, rtt.HasValue, rtt, address, false);
}

public class TraceroutePlannerTests
{
    [Fact]
    public void Stops_for_an_echo_reply_or_a_matching_address()
    {
        var replied = new TraceHop(3, "198.51.100.8", null, new long?[] { 1 }, 1, true);
        Assert.True(TraceroutePlanner.Reached(replied, "host.example"));
        var same = new TraceHop(4, "203.0.113.10", null, new long?[] { 1 }, 1, false);
        Assert.True(TraceroutePlanner.Reached(same, "203.0.113.10"));
        Assert.False(TraceroutePlanner.Reached(same, "203.0.113.11"));
    }
}

public class TracerouteEngineTests
{
    [Fact]
    public async Task Stops_when_the_destination_answers()
    {
        var engine = new TracerouteEngine(new ScriptProber(ttl => ttl == 2
            ? new HopProbeResult(ttl, 1, true, 15, "203.0.113.10", true)
            : new HopProbeResult(ttl, 1, true, ttl, "192.0.2." + ttl, false)), new FixedReverse("hop.example"));
        var hops = await Collect(engine.TraceAsync("host.example", 8, 200, 1));
        Assert.Equal(2, hops.Count);
        Assert.True(hops[1].ReachedDestination);
        Assert.Equal("hop.example", hops[0].ReverseDns);
    }

    [Fact]
    public async Task Honors_max_hops_when_the_target_never_answers()
    {
        var engine = new TracerouteEngine(new ScriptProber(ttl => new HopProbeResult(ttl, 1, true, 3, "192.0.2.1", false)), new FixedReverse(null));
        var hops = await Collect(engine.TraceAsync("203.0.113.50", 2, 200, 1));
        Assert.Equal(2, hops.Count);
    }

    [Fact]
    public async Task Skips_reverse_dns_for_a_silent_hop()
    {
        var reverse = new RecordingReverse();
        var engine = new TracerouteEngine(new ScriptProber(ttl => ttl == 2
            ? new HopProbeResult(ttl, 1, false, null, null, false)
            : new HopProbeResult(ttl, 1, true, 4, "192.0.2." + ttl, ttl == 3)), reverse);
        var hops = await Collect(engine.TraceAsync("203.0.113.9", 3, 200, 1));
        Assert.Equal(3, hops.Count);
        Assert.Equal(new[] { "192.0.2.1", "192.0.2.3" }, reverse.Asked);
        Assert.Null(hops[1].Address);
    }

    [Fact]
    public async Task Sends_three_probes_per_hop()
    {
        var prober = new ScriptProber(ttl => new HopProbeResult(ttl, 1, true, 5, "203.0.113.10", true));
        var engine = new TracerouteEngine(prober, new FixedReverse(null));
        await Collect(engine.TraceAsync("203.0.113.10", 4, 200, 3));
        Assert.Equal(3, prober.Calls);
    }

    [Fact]
    public async Task Cancellation_stops_the_trace()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var engine = new TracerouteEngine(new ScriptProber(_ => new HopProbeResult(1, 1, false, null, null, false)), new FixedReverse(null));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Collect(engine.TraceAsync("203.0.113.10", 3, 100, 1, cts.Token)));
    }

    private static async Task<List<TraceHop>> Collect(IAsyncEnumerable<TraceHop> hops)
    {
        var list = new List<TraceHop>();
        await foreach (var hop in hops)
            list.Add(hop);
        return list;
    }

    private sealed class ScriptProber : IHopProber
    {
        private readonly Func<int, HopProbeResult> _next;
        public int Calls { get; private set; }
        public ScriptProber(Func<int, HopProbeResult> next) => _next = next;
        public Task<HopProbeResult> ProbeAsync(string target, int ttl, int probeIndex, int timeoutMs, CancellationToken cancellationToken)
        {
            Calls++;
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_next(ttl));
        }
    }

    private sealed class FixedReverse : IReverseLookup
    {
        private readonly string? _name;
        public FixedReverse(string? name) => _name = name;
        public Task<string?> LookupAsync(string ipAddress, CancellationToken cancellationToken) => Task.FromResult(_name);
    }

    private sealed class RecordingReverse : IReverseLookup
    {
        public List<string> Asked { get; } = new();
        public Task<string?> LookupAsync(string ipAddress, CancellationToken cancellationToken)
        {
            Asked.Add(ipAddress);
            return Task.FromResult<string?>("r.example");
        }
    }
}

public class DnsAnswerFormatterTests
{
    [Fact]
    public void Canonical_a_and_aaaa_normalize_address_text()
    {
        Assert.Equal("A 203.0.113.10", DnsAnswerFormatter.Canonical(new DnsAnswer("A", "www.example", 60, "203.0.113.10")));
        Assert.Equal(
            DnsAnswerFormatter.Canonical(new DnsAnswer("AAAA", "www.example", 60, "2001:db8::1")),
            DnsAnswerFormatter.Canonical(new DnsAnswer("aaaa", "www.example", 30, "2001:0db8:0000::0001")));
    }

    [Fact]
    public void Canonical_forms_cover_the_record_types()
    {
        Assert.Equal("CNAME app.example", DnsAnswerFormatter.Canonical(new DnsAnswer("CNAME", "www.example", 1, "APP.Example.")));
        Assert.Equal("MX 10 mail.example", DnsAnswerFormatter.Canonical(new DnsAnswer("MX", "example", 1, "10 MAIL.Example")));
        Assert.Equal("TXT v=spf1 -all", DnsAnswerFormatter.Canonical(new DnsAnswer("TXT", "example", 1, "v=spf1 -all")));
        Assert.Equal("NS ns1.example", DnsAnswerFormatter.Canonical(new DnsAnswer("NS", "example", 1, "NS1.Example.")));
        Assert.Equal("PTR host.example", DnsAnswerFormatter.Canonical(new DnsAnswer("PTR", "10.0.0.1", 1, "Host.Example.")));
        Assert.Equal(
            "SOA ns1.example hostmaster.example 42 7200 3600 1209600 300",
            DnsAnswerFormatter.Canonical(new DnsAnswer("SOA", "example", 1, "NS1.Example Hostmaster.Example 42 7200 3600 1209600 300")));
        Assert.Equal("SRV 0 5 5060 sip.example", DnsAnswerFormatter.Canonical(new DnsAnswer("SRV", "example", 1, "0 5 5060 SIP.Example")));
        Assert.Equal("CAA 0 issue \"letsencrypt.org\"", DnsAnswerFormatter.Canonical(new DnsAnswer("CAA", "example", 1, "0 ISSUE \"letsencrypt.org\"")));
    }

    [Fact]
    public void Answer_sets_ignore_order_duplicates_and_ttl()
    {
        var left = DnsAnswerFormatter.AnswerSetKey(new[]
        {
            new DnsAnswer("A", "www.example", 30, "203.0.113.10"),
            new DnsAnswer("A", "www.example", 30, "203.0.113.11")
        });
        var right = DnsAnswerFormatter.AnswerSetKey(new[]
        {
            new DnsAnswer("A", "www.example", 300, "203.0.113.11"),
            new DnsAnswer("A", "www.example", 9, "203.0.113.10"),
            new DnsAnswer("A", "www.example", 9, "203.0.113.10")
        });
        Assert.Equal(left, right);
    }

    [Fact]
    public void Describe_includes_ttl_and_marks_an_empty_set()
    {
        Assert.Equal("(no records)", DnsAnswerFormatter.Describe(Array.Empty<DnsAnswer>()));
        Assert.Contains("TTL 300", DnsAnswerFormatter.Describe(new[] { new DnsAnswer("A", "www.example", 300, "203.0.113.10") }), StringComparison.Ordinal);
    }
}

public class DnsRecordReaderTests
{
    [Fact]
    public void Reads_a_aaaa_cname_mx_and_txt()
    {
        Assert.Equal("203.0.113.10", Read(new ARecord(Info("www.example.", ResourceRecordType.A), IPAddress.Parse("203.0.113.10"))).Data);
        Assert.Equal("2001:db8::1", Read(new AaaaRecord(Info("www.example.", ResourceRecordType.AAAA), IPAddress.Parse("2001:db8::1"))).Data);
        Assert.Equal("app.example", Read(new CNameRecord(Info("www.example.", ResourceRecordType.CNAME), DnsString.Parse("app.example."))).Data);
        Assert.Equal("10 mail.example", Read(new MxRecord(Info("example.", ResourceRecordType.MX), 10, DnsString.Parse("mail.example."))).Data);
        Assert.Equal("v=spf1 -all", Read(new TxtRecord(Info("example.", ResourceRecordType.TXT), new[] { "v=spf1 -all" }, new[] { "v=spf1 -all" })).Data);
    }

    [Fact]
    public void Reads_ns_soa_srv_ptr_and_caa()
    {
        Assert.Equal("ns1.example", Read(new NsRecord(Info("example.", ResourceRecordType.NS), DnsString.Parse("ns1.example."))).Data);
        var soa = Read(new SoaRecord(Info("example.", ResourceRecordType.SOA), DnsString.Parse("ns1.example."), DnsString.Parse("hostmaster.example."), 42, 7200, 3600, 1209600, 300));
        Assert.Equal("ns1.example hostmaster.example 42 7200 3600 1209600 300", soa.Data);
        Assert.Equal("0 5 5060 sip.example", Read(new SrvRecord(Info("_sip._tcp.example.", ResourceRecordType.SRV), 0, 5, 5060, DnsString.Parse("sip.example."))).Data);
        Assert.Equal("host.example", Read(new PtrRecord(Info("10.0.2.203.in-addr.arpa.", ResourceRecordType.PTR), DnsString.Parse("host.example."))).Data);
        Assert.Equal("0 issue \"letsencrypt.org\"", Read(new CaaRecord(Info("example.", ResourceRecordType.CAA), 0, "issue", "letsencrypt.org")).Data);
    }

    [Fact]
    public void Trims_the_owner_name_and_keeps_a_fresh_ttl()
    {
        var answer = Read(new ARecord(Info("www.example.", ResourceRecordType.A, 300), IPAddress.Parse("203.0.113.10")));
        Assert.Equal("www.example", answer.Name);
        Assert.Equal("A", answer.Type);
        Assert.InRange(answer.TtlSeconds, 290, 300);
    }

    private static DnsAnswer Read(DnsResourceRecord record) => DnsRecordReader.Read(record);

    private static ResourceRecordInfo Info(string name, ResourceRecordType type, int ttl = 300)
        => new(name, type, QueryClass.IN, ttl, 4);
}

public class DnsCompareEngineTests
{
    [Fact]
    public void Identical_servers_match()
    {
        var comparison = DnsCompareEngine.Compare(new[]
        {
            Column("system", "203.0.113.10", 30),
            Column("1.1.1.1", "203.0.113.10", 300)
        });
        Assert.True(comparison.AllMatch);
        Assert.Equal("Reference", comparison.Rows[0].Status);
        Assert.Equal("Match", comparison.Rows[1].Status);
        Assert.Equal("All servers agree.", comparison.Summary);
    }

    [Fact]
    public void Different_answers_are_a_mismatch()
    {
        var comparison = DnsCompareEngine.Compare(new[]
        {
            Column("system", "203.0.113.10", 300),
            Column("8.8.8.8", "203.0.113.30", 300)
        });
        Assert.False(comparison.AllMatch);
        Assert.Equal("Mismatch", comparison.Rows[1].Status);
        Assert.Equal("Answers differ between servers.", comparison.Summary);
    }

    [Fact]
    public void Record_order_does_not_cause_a_mismatch()
    {
        var left = new DnsServerColumn("a", true, DnsStatus.NoError, 10, new[]
        {
            new DnsAnswer("A", "www.example", 10, "203.0.113.2"),
            new DnsAnswer("A", "www.example", 10, "203.0.113.1")
        }, null);
        var right = new DnsServerColumn("b", true, DnsStatus.NoError, 10, new[]
        {
            new DnsAnswer("A", "www.example", 99, "203.0.113.1"),
            new DnsAnswer("A", "www.example", 99, "203.0.113.2")
        }, null);
        Assert.True(DnsCompareEngine.Compare(new[] { left, right }).AllMatch);
    }

    [Fact]
    public void A_failure_does_not_match_a_success()
    {
        var comparison = DnsCompareEngine.Compare(new[]
        {
            new DnsServerColumn("system", false, DnsStatus.Timeout, 5000, Array.Empty<DnsAnswer>(), "timed out"),
            Column("1.1.1.1", "203.0.113.10", 60)
        });
        Assert.False(comparison.AllMatch);
        Assert.Equal("Failed", comparison.Rows[0].Status);
        Assert.Equal("1.1.1.1", comparison.ReferenceServer);
        Assert.Equal("timed out", comparison.Rows[0].Records);
    }

    [Fact]
    public void Two_empty_answers_agree()
    {
        var empty = new DnsServerColumn("system", true, DnsStatus.NxDomain, 12, Array.Empty<DnsAnswer>(), null);
        var other = new DnsServerColumn("9.9.9.9", true, DnsStatus.NoError, 14, Array.Empty<DnsAnswer>(), null);
        Assert.True(DnsCompareEngine.Compare(new[] { empty, other }).AllMatch);
    }

    [Fact]
    public void An_extra_record_is_a_mismatch()
    {
        var one = Column("system", "203.0.113.10", 60);
        var two = new DnsServerColumn("8.8.8.8", true, DnsStatus.NoError, 10, new[]
        {
            new DnsAnswer("A", "www.example", 60, "203.0.113.10"),
            new DnsAnswer("A", "www.example", 60, "203.0.113.11")
        }, null);
        Assert.False(DnsCompareEngine.Compare(new[] { one, two }).AllMatch);
    }

    [Fact]
    public void A_single_server_is_its_own_reference()
    {
        var comparison = DnsCompareEngine.Compare(new[] { Column("system", "203.0.113.10", 60) });
        Assert.True(comparison.AllMatch);
        Assert.Equal("Reference", comparison.Rows[0].Status);
    }

    [Fact]
    public void All_failures_do_not_match()
    {
        var comparison = DnsCompareEngine.Compare(new[]
        {
            new DnsServerColumn("a", false, DnsStatus.Timeout, null, Array.Empty<DnsAnswer>(), "timed out"),
            new DnsServerColumn("b", false, DnsStatus.NetworkError, null, Array.Empty<DnsAnswer>(), "down")
        });
        Assert.False(comparison.AllMatch);
        Assert.Null(comparison.ReferenceServer);
    }

    [Fact]
    public void No_servers_is_empty()
    {
        var comparison = DnsCompareEngine.Compare(Array.Empty<DnsServerColumn>());
        Assert.False(comparison.AllMatch);
        Assert.Empty(comparison.Rows);
        Assert.Equal("No servers queried.", comparison.Summary);
    }

    private static DnsServerColumn Column(string label, string address, int ttl)
        => new(label, true, DnsStatus.NoError, 10, new[] { new DnsAnswer("A", "www.example", ttl, address) }, null);
}

public class DnsServerCatalogTests
{
    [Fact]
    public void Includes_presets_and_custom()
    {
        var choices = DnsServerCatalog.Build(null);
        Assert.Contains(choices, choice => choice.IsSystem && choice.Label == "System resolver");
        Assert.Contains(choices, choice => choice.Address == "1.1.1.1");
        Assert.Contains(choices, choice => choice.Address == "8.8.8.8");
        Assert.Contains(choices, choice => choice.Address == "9.9.9.9");
        Assert.Contains(choices, choice => choice.IsCustom);
        Assert.Equal("Custom…", choices[^1].Label);
    }

    [Fact]
    public void Adds_machine_servers_and_skips_duplicates_and_junk()
    {
        var choices = DnsServerCatalog.Build(new[] { "192.0.2.53", "8.8.8.8", "not-an-ip", "192.0.2.53", "2001:db8::53" });
        Assert.Contains(choices, choice => choice.Address == "192.0.2.53" && choice.Label.Contains("this PC", StringComparison.Ordinal));
        Assert.Contains(choices, choice => choice.Address == "2001:db8::53");
        Assert.Equal(1, choices.Count(choice => choice.Address == "8.8.8.8"));
        Assert.DoesNotContain(choices, choice => choice.Label.Contains("not-an-ip", StringComparison.Ordinal));
    }
}

public class DnsQueryValidatorTests
{
    [Fact]
    public void Requires_a_name_and_an_ip_for_ptr()
    {
        Assert.NotNull(DnsQueryValidator.Validate("  ", DnsRecordKind.A));
        Assert.NotNull(DnsQueryValidator.Validate("www.example", DnsRecordKind.PTR));
        Assert.Null(DnsQueryValidator.Validate("203.0.113.10", DnsRecordKind.PTR));
        Assert.Null(DnsQueryValidator.Validate("www.example", DnsRecordKind.A));
    }
}

public class DnsClientOptionsTests
{
    [Fact]
    public void System_options_do_not_cache_or_retry()
    {
        var options = DnsClientQuery.CreateOptions(null, 5000);
        Assert.False(options.UseCache);
        Assert.Equal(0, options.Retries);
        Assert.Equal(TimeSpan.FromSeconds(5), options.Timeout);
        Assert.False(options.ThrowDnsErrors);
        Assert.True(options.UseTcpFallback);
    }

    [Fact]
    public void Address_options_pin_the_server()
    {
        var options = DnsClientQuery.CreateOptions("8.8.8.8", 1500);
        Assert.Contains(options.NameServers, server => server.Address == "8.8.8.8");
        Assert.Equal(TimeSpan.FromMilliseconds(1500), options.Timeout);
    }

    [Fact]
    public async Task Invalid_server_returns_an_error_without_throwing()
    {
        var query = new DnsClientQuery();
        var result = await query.QueryAsync(new DnsQueryRequest("www.example", DnsRecordKind.A, "dns.example", "dns.example"), CancellationToken.None);
        Assert.False(result.TransportOk);
        Assert.Contains("IPv4 or IPv6", result.Error, StringComparison.Ordinal);
    }
}

public class PortTargetParserTests
{
    [Fact]
    public void Parses_host_port_lines()
    {
        var result = PortTargetParser.Parse("www.example:443\n192.0.2.10:53\n");
        Assert.Equal(new[] { new PortTarget("www.example", 443), new PortTarget("192.0.2.10", 53) }, result.Targets);
    }

    [Fact]
    public void Parses_bracketed_ipv6_and_csv()
    {
        var result = PortTargetParser.Parse("[2001:db8::1]:853\nmail.example,25\n");
        Assert.Equal(new[] { new PortTarget("2001:db8::1", 853), new PortTarget("mail.example", 25) }, result.Targets);
    }

    [Fact]
    public void Parses_a_host_port_header()
    {
        var result = PortTargetParser.Parse("host,port\napp.example,443\n");
        Assert.Equal(new[] { new PortTarget("app.example", 443) }, result.Targets);
    }

    [Fact]
    public void Collects_invalid_ports_and_skips_comments()
    {
        var result = PortTargetParser.Parse("# skip\napp.example:99999\napp.example\napp.example:0\n");
        Assert.Empty(result.Targets);
        Assert.Equal(3, result.Errors.Count);
    }

    [Fact]
    public void Deduplicates_targets()
    {
        var result = PortTargetParser.Parse("App.Example:443\napp.example:443\n");
        Assert.Single(result.Targets);
        Assert.Equal("App.Example", result.Targets[0].Host);
    }
}

public class PortCheckRunnerTests
{
    [Fact]
    public async Task Returns_results_in_input_order()
    {
        var targets = new[] { new PortTarget("a.example", 1), new PortTarget("b.example", 2) };
        var results = await PortCheckRunner.CheckAsync(targets, new FakeConnector(), 200, 2, null, CancellationToken.None);
        Assert.Equal(new[] { 1, 2 }, results.Select(result => result.Port));
    }

    [Fact]
    public async Task Reports_progress_and_limits_parallelism()
    {
        var connector = new GatedConnector();
        var seen = new SyncProgress();
        var targets = Enumerable.Range(1, 6).Select(port => new PortTarget("a.example", port)).ToArray();
        var results = await PortCheckRunner.CheckAsync(targets, connector, 200, 2, seen, CancellationToken.None);
        Assert.Equal(6, results.Count);
        Assert.True(connector.MaxActive <= 2);
        Assert.Equal(6, seen.Count);
    }

    private sealed class SyncProgress : IProgress<PortCheckResult>
    {
        private int _count;
        public int Count => _count;
        public void Report(PortCheckResult value) => Interlocked.Increment(ref _count);
    }

    private sealed class FakeConnector : ITcpConnector
    {
        public Task<PortCheckResult> ConnectAsync(PortTarget target, int timeoutMs, CancellationToken cancellationToken)
            => Task.FromResult(new PortCheckResult(target.Host, target.Port, true, 1, "Open", null));
    }

    private sealed class GatedConnector : ITcpConnector
    {
        private int _active;
        private int _maxActive;
        public int MaxActive => _maxActive;
        public async Task<PortCheckResult> ConnectAsync(PortTarget target, int timeoutMs, CancellationToken cancellationToken)
        {
            var now = Interlocked.Increment(ref _active);
            int observed;
            do
            {
                observed = _maxActive;
                if (observed >= now)
                {
                    break;
                }
            }
            while (Interlocked.CompareExchange(ref _maxActive, now, observed) != observed);
            await Task.Delay(40, cancellationToken);
            Interlocked.Decrement(ref _active);
            return new PortCheckResult(target.Host, target.Port, true, 40, "Open", null);
        }
    }
}
