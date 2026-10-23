using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;

namespace PingScope.Core;

public sealed record HopProbeResult(int Ttl, int ProbeIndex, bool GotReply, long? RoundtripMs, string? Address, bool IsDestination);

public sealed record TraceHop(
    int Hop,
    string? Address,
    string? ReverseDns,
    IReadOnlyList<long?> ProbeRtts,
    double? AverageMs,
    bool ReachedDestination);

public interface IHopProber
{
    Task<HopProbeResult> ProbeAsync(string target, int ttl, int probeIndex, int timeoutMs, CancellationToken cancellationToken);
}

public interface IReverseLookup
{
    Task<string?> LookupAsync(string ipAddress, CancellationToken cancellationToken);
}

public static class HopReplyInterpreter
{
    public static HopProbeResult Interpret(int ttl, int probeIndex, IPStatus status, long roundtripMs, IPAddress? address)
    {
        var ip = PingReplyInterpreter.NormalizeAddress(address);
        if (status == IPStatus.Success && ip is not null)
            return new HopProbeResult(ttl, probeIndex, true, Math.Max(0, roundtripMs), ip, true);
        if ((status == IPStatus.TtlExpired || status == IPStatus.TimeExceeded) && ip is not null)
            return new HopProbeResult(ttl, probeIndex, true, Math.Max(0, roundtripMs), ip, false);
        if (ip is not null && status is IPStatus.DestinationHostUnreachable or IPStatus.DestinationNetworkUnreachable or IPStatus.DestinationUnreachable or IPStatus.DestinationPortUnreachable)
            return new HopProbeResult(ttl, probeIndex, true, Math.Max(0, roundtripMs), ip, false);
        return new HopProbeResult(ttl, probeIndex, false, null, null, false);
    }
}

public static class TraceHopAggregator
{
    public static TraceHop Aggregate(int hop, IReadOnlyList<HopProbeResult> probes, string? reverseDns)
    {
        ArgumentNullException.ThrowIfNull(probes);
        var rtts = new long?[probes.Count];
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        long sum = 0;
        var successes = 0;
        var reached = false;
        for (var i = 0; i < probes.Count; i++)
        {
            var probe = probes[i];
            if (probe.GotReply && probe.RoundtripMs is long rtt)
            {
                rtts[i] = rtt;
                sum += rtt;
                successes++;
            }

            if (!string.IsNullOrWhiteSpace(probe.Address))
            {
                counts.TryGetValue(probe.Address, out var count);
                counts[probe.Address] = count + 1;
            }

            if (probe.IsDestination)
                reached = true;
        }

        string? address = null;
        var best = 0;
        foreach (var pair in counts)
        {
            if (pair.Value > best)
            {
                best = pair.Value;
                address = pair.Key;
            }
        }

        var name = string.IsNullOrWhiteSpace(reverseDns) ? null : reverseDns.Trim().TrimEnd('.');
        double? average = successes == 0 ? null : sum / (double)successes;
        return new TraceHop(hop, address, name, rtts, average, reached);
    }
}

public static class TraceroutePlanner
{
    public static bool Reached(TraceHop hop, string target)
    {
        ArgumentNullException.ThrowIfNull(hop);
        if (hop.ReachedDestination)
            return true;
        if (string.IsNullOrWhiteSpace(hop.Address) || string.IsNullOrWhiteSpace(target))
            return false;
        var trimmed = target.Trim();
        if (IPAddress.TryParse(trimmed, out var targetIp) && IPAddress.TryParse(hop.Address, out var hopIp))
            return targetIp.Equals(hopIp);
        return string.Equals(hop.Address, trimmed, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class TracerouteEngine
{
    private readonly IHopProber _prober;
    private readonly IReverseLookup _reverse;

    public TracerouteEngine(IHopProber prober, IReverseLookup reverse)
    {
        _prober = prober ?? throw new ArgumentNullException(nameof(prober));
        _reverse = reverse ?? throw new ArgumentNullException(nameof(reverse));
    }

    public async IAsyncEnumerable<TraceHop> TraceAsync(
        string target,
        int maxHops,
        int timeoutMs,
        int probesPerHop = 3,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(target))
            throw new ArgumentException("Target is required.", nameof(target));

        maxHops = Math.Clamp(maxHops, 1, 64);
        probesPerHop = Math.Clamp(probesPerHop, 1, 3);
        for (var ttl = 1; ttl <= maxHops; ttl++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var probes = new List<HopProbeResult>(probesPerHop);
            for (var probe = 1; probe <= probesPerHop; probe++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                probes.Add(await _prober.ProbeAsync(target, ttl, probe, timeoutMs, cancellationToken).ConfigureAwait(false));
            }

            var partial = TraceHopAggregator.Aggregate(ttl, probes, null);
            string? reverse = null;
            if (!string.IsNullOrWhiteSpace(partial.Address))
            {
                try
                {
                    reverse = await _reverse.LookupAsync(partial.Address, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    reverse = null;
                }
            }

            var hop = partial with { ReverseDns = string.IsNullOrWhiteSpace(reverse) ? null : reverse.Trim().TrimEnd('.') };
            yield return hop;
            if (TraceroutePlanner.Reached(hop, target))
                yield break;
        }
    }
}

public sealed class IcmpHopProber : IHopProber
{
    public async Task<HopProbeResult> ProbeAsync(string target, int ttl, int probeIndex, int timeoutMs, CancellationToken cancellationToken)
    {
        try
        {
            using var ping = new Ping();
            var options = new PingOptions(Math.Clamp(ttl, 1, 255), false);
            var reply = await ping.SendPingAsync(target, TimeSpan.FromMilliseconds(Math.Clamp(timeoutMs, 100, 30_000)), new byte[32], options, cancellationToken).ConfigureAwait(false);
            return HopReplyInterpreter.Interpret(ttl, probeIndex, reply.Status, reply.RoundtripTime, reply.Address);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return new HopProbeResult(ttl, probeIndex, false, null, null, false);
        }
    }
}
