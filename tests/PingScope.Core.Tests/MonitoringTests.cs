using PingScope.Core;

namespace PingScope.Core.Tests;

public class PingStatsCalculatorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 19, 9, 0, 0, TimeSpan.Zero);

    private static PingSample Sample(int seconds, bool success, long? rtt)
        => new(T0.AddSeconds(seconds), success, rtt, success ? "192.0.2.10" : null, success ? null : "Request timed out.");

    [Fact]
    public void Empty_snapshot_is_unknown()
    {
        var snapshot = new PingStatsCalculator().Snapshot();
        Assert.Equal(0, snapshot.Sent);
        Assert.Equal(0, snapshot.Received);
        Assert.Equal(Reachability.Unknown, snapshot.Status);
        Assert.Null(snapshot.AverageMs);
        Assert.Equal(0, snapshot.LossPercent);
        Assert.Empty(snapshot.Sparkline);
    }

    [Fact]
    public void Average_min_and_max_ignore_timeouts()
    {
        var calc = new PingStatsCalculator();
        calc.Record(Sample(0, true, 10));
        calc.Record(Sample(1, false, null));
        calc.Record(Sample(2, true, 30));
        var snapshot = calc.Snapshot();
        Assert.Equal(3, snapshot.Sent);
        Assert.Equal(2, snapshot.Received);
        Assert.Equal(20, snapshot.AverageMs);
        Assert.Equal(10, snapshot.MinMs);
        Assert.Equal(30, snapshot.MaxMs);
        Assert.Equal(30, snapshot.LastMs);
    }

    [Fact]
    public void Loss_percentage_uses_sent_and_received()
    {
        var calc = new PingStatsCalculator();
        calc.Record(Sample(0, false, null));
        calc.Record(Sample(1, true, 5));
        calc.Record(Sample(2, true, 5));
        calc.Record(Sample(3, true, 5));
        Assert.Equal(25, calc.Snapshot().LossPercent);
    }

    [Fact]
    public void Status_tracks_the_latest_sample()
    {
        var calc = new PingStatsCalculator();
        calc.Record(Sample(0, true, 5));
        Assert.Equal(Reachability.Up, calc.Snapshot().Status);
        calc.Record(Sample(1, false, null));
        Assert.Equal(Reachability.Down, calc.Snapshot().Status);
    }

    [Fact]
    public void Last_millisecond_is_blank_after_a_timeout()
    {
        var calc = new PingStatsCalculator();
        calc.Record(Sample(0, true, 12));
        calc.Record(Sample(1, false, null));
        Assert.Null(calc.Snapshot().LastMs);
        Assert.Equal(12, calc.Snapshot().MinMs);
    }

    [Fact]
    public void Last_change_updates_only_when_status_changes()
    {
        var calc = new PingStatsCalculator();
        calc.Record(Sample(0, true, 5));
        calc.Record(Sample(1, true, 6));
        Assert.Equal(T0, calc.Snapshot().LastChange);
        calc.Record(Sample(2, false, null));
        Assert.Equal(T0.AddSeconds(2), calc.Snapshot().LastChange);
    }

    [Fact]
    public void Sparkline_trims_to_capacity_and_keeps_timeouts()
    {
        var calc = new PingStatsCalculator(3);
        calc.Record(Sample(0, true, 1));
        calc.Record(Sample(1, true, 2));
        calc.Record(Sample(2, false, null));
        calc.Record(Sample(3, true, 4));
        Assert.Equal(new long?[] { 2, null, 4 }, calc.Snapshot().Sparkline);
    }

    [Fact]
    public void Resolved_ip_survives_a_later_timeout()
    {
        var calc = new PingStatsCalculator();
        calc.Record(new PingSample(T0, true, 5, "192.0.2.10", null));
        calc.Record(new PingSample(T0.AddSeconds(1), false, null, null, "Request timed out."));
        Assert.Equal("192.0.2.10", calc.Snapshot().ResolvedIp);
    }

    [Fact]
    public void Zero_round_trip_counts_as_success()
    {
        var calc = new PingStatsCalculator();
        calc.Record(Sample(0, true, 0));
        var snapshot = calc.Snapshot();
        Assert.Equal(0, snapshot.LastMs);
        Assert.Equal(0, snapshot.MinMs);
        Assert.Equal(Reachability.Up, snapshot.Status);
    }

    [Fact]
    public void Reset_clears_samples()
    {
        var calc = new PingStatsCalculator();
        calc.Record(Sample(0, true, 5));
        calc.Reset();
        var snapshot = calc.Snapshot();
        Assert.Equal(0, snapshot.Sent);
        Assert.Equal(Reachability.Unknown, snapshot.Status);
        Assert.Empty(snapshot.Sparkline);
    }
}

public class AlertPolicyTests
{
    private static readonly DateTimeOffset At = new(2026, 10, 19, 9, 30, 0, TimeSpan.Zero);

    [Fact]
    public void First_sample_does_not_alert()
    {
        Assert.Null(AlertPolicy.Evaluate("a.example", Reachability.Unknown, Reachability.Down, At, true, true));
        Assert.Null(AlertPolicy.Evaluate("a.example", Reachability.Unknown, Reachability.Up, At, true, true));
    }

    [Fact]
    public void Alerts_when_a_host_goes_down_and_the_option_is_on()
    {
        var alert = AlertPolicy.Evaluate("vpn.example", Reachability.Up, Reachability.Down, At, true, true);
        Assert.NotNull(alert);
        Assert.Equal(AlertKind.HostDown, alert.Kind);
        Assert.Equal("vpn.example", alert.Host);
    }

    [Fact]
    public void Skips_a_down_alert_when_the_option_is_off()
    {
        Assert.Null(AlertPolicy.Evaluate("vpn.example", Reachability.Up, Reachability.Down, At, false, true));
    }

    [Fact]
    public void Alerts_when_a_host_comes_back_up()
    {
        var alert = AlertPolicy.Evaluate("vpn.example", Reachability.Down, Reachability.Up, At, true, true);
        Assert.Equal(AlertKind.HostUp, alert!.Kind);
    }

    [Fact]
    public void Does_not_alert_when_the_status_is_unchanged()
    {
        Assert.Null(AlertPolicy.Evaluate("a.example", Reachability.Up, Reachability.Up, At, true, true));
        Assert.Null(AlertPolicy.Evaluate("a.example", Reachability.Down, Reachability.Up, At, true, false));
    }
}

public class HostMonitorTests
{
    [Fact]
    public void Keeps_the_last_ip_when_a_later_probe_fails()
    {
        var monitor = new HostMonitor("edge.example");
        var now = new DateTimeOffset(2026, 10, 19, 10, 0, 0, TimeSpan.Zero);
        monitor.Apply(new ProbeResult(true, 8, "192.0.2.1", 64, "Reply"), now, true, true);
        monitor.Apply(new ProbeResult(false, null, null, null, "Request timed out."), now.AddSeconds(2), true, true);
        Assert.Equal("192.0.2.1", monitor.LastIp);
        Assert.Equal(Reachability.Down, monitor.Stats.Status);
        Assert.Equal(AlertKind.HostDown, monitor.LastAlert!.Kind);
    }

    [Fact]
    public void Does_not_alert_on_the_first_observation()
    {
        var monitor = new HostMonitor("edge.example");
        monitor.Apply(new ProbeResult(false, null, null, null, "Request timed out."), DateTimeOffset.UnixEpoch, true, true);
        Assert.Null(monitor.LastAlert);
        Assert.Equal(Reachability.Down, monitor.Stats.Status);
    }
}

public class ProbeOptionsValidatorTests
{
    [Fact]
    public void Accepts_default_probe_options()
    {
        Assert.Empty(ProbeOptionsValidator.ValidateProbe(ProbeOptions.Default));
    }

    [Fact]
    public void Rejects_ttl_size_and_timeout_outside_range()
    {
        var errors = ProbeOptionsValidator.ValidateProbe(new ProbeOptions(10, 70_000, 0, true));
        Assert.Equal(3, errors.Count);
    }

    [Fact]
    public void Count_zero_is_continuous_and_negative_is_rejected()
    {
        Assert.Empty(ProbeOptionsValidator.ValidateCount(0));
        Assert.Empty(ProbeOptionsValidator.ValidateCount(4));
        Assert.NotEmpty(ProbeOptionsValidator.ValidateCount(-1));
    }

    [Fact]
    public void Interval_and_trace_bounds()
    {
        Assert.Empty(ProbeOptionsValidator.ValidateInterval(500));
        Assert.NotEmpty(ProbeOptionsValidator.ValidateInterval(100));
        Assert.Empty(ProbeOptionsValidator.ValidateTrace(30, 2000));
        Assert.Equal(2, ProbeOptionsValidator.ValidateTrace(0, 50).Count);
    }
}

public class PingTextFormatterTests
{
    [Fact]
    public void Formats_a_reply_line()
    {
        var line = PingTextFormatter.ReplyLine(new ProbeResult(true, 14, "192.0.2.10", 54, "Reply"), 32);
        Assert.Equal("Reply from 192.0.2.10: bytes=32 time=14ms TTL=54", line);
    }

    [Fact]
    public void Formats_a_timeout_line()
    {
        var line = PingTextFormatter.ReplyLine(new ProbeResult(false, null, null, null, "Request timed out."), 32);
        Assert.Equal("Request timed out.", line);
    }

    [Fact]
    public void Formats_statistics_with_replies()
    {
        var snapshot = new PingStatsSnapshot(4, 4, 14, 12, 18, 0, 14, "192.0.2.10", Reachability.Up, null, Array.Empty<long?>());
        var text = PingTextFormatter.Statistics("db.example", snapshot);
        Assert.Contains("Sent = 4, Received = 4, Lost = 0 (0% loss)", text, StringComparison.Ordinal);
        Assert.Contains("Minimum = 12ms, Maximum = 18ms, Average = 14.0ms", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Formats_statistics_without_replies()
    {
        var snapshot = new PingStatsSnapshot(2, 0, null, null, null, 100, null, null, Reachability.Down, null, Array.Empty<long?>());
        var text = PingTextFormatter.Statistics("missing.example", snapshot);
        Assert.Contains("100% loss", text, StringComparison.Ordinal);
        Assert.Contains("no replies", text, StringComparison.Ordinal);
    }
}

public class PingReplyInterpreterTests
{
    [Fact]
    public void Maps_success()
    {
        var result = PingReplyInterpreter.Interpret(System.Net.NetworkInformation.IPStatus.Success, 12, System.Net.IPAddress.Parse("192.0.2.5"), 64);
        Assert.True(result.Success);
        Assert.Equal(12, result.RoundtripMs);
        Assert.Equal("192.0.2.5", result.ResolvedIp);
        Assert.Equal(64, result.ReplyTtl);
    }

    [Fact]
    public void Timeout_drops_a_wildcard_address()
    {
        var result = PingReplyInterpreter.Interpret(System.Net.NetworkInformation.IPStatus.TimedOut, 0, System.Net.IPAddress.Any, null);
        Assert.False(result.Success);
        Assert.Null(result.ResolvedIp);
        Assert.Equal("Request timed out.", result.StatusText);
    }

    [Fact]
    public void Maps_packet_too_big_and_ttl_expired()
    {
        Assert.Contains("Don't Fragment", PingReplyInterpreter.Interpret(System.Net.NetworkInformation.IPStatus.PacketTooBig, 0, null, null).StatusText, StringComparison.Ordinal);
        Assert.Contains("TTL expired", PingReplyInterpreter.Interpret(System.Net.NetworkInformation.IPStatus.TtlExpired, 1, System.Net.IPAddress.Parse("192.0.2.1"), 1).StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public void Maps_host_unreachable()
    {
        var result = PingReplyInterpreter.Interpret(System.Net.NetworkInformation.IPStatus.DestinationHostUnreachable, 0, System.Net.IPAddress.Parse("192.0.2.1"), null);
        Assert.False(result.Success);
        Assert.Contains("unreachable", result.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("192.0.2.1", result.ResolvedIp);
    }
}
