namespace PingScope.Core;

public enum Reachability
{
    Unknown = 0,
    Up = 1,
    Down = 2
}

public enum AlertKind
{
    HostDown = 0,
    HostUp = 1
}

public sealed record PingSample(DateTimeOffset Timestamp, bool Success, long? RoundtripMs, string? ResolvedIp, string? Error);

public sealed record PingStatsSnapshot(
    int Sent,
    int Received,
    double? AverageMs,
    long? MinMs,
    long? MaxMs,
    double LossPercent,
    long? LastMs,
    string? ResolvedIp,
    Reachability Status,
    DateTimeOffset? LastChange,
    IReadOnlyList<long?> Sparkline);

public sealed record StatusAlert(AlertKind Kind, string Host, DateTimeOffset At);

public sealed record ProbeOptions(int TimeoutMs, int PayloadSize, int Ttl, bool DontFragment)
{
    public static ProbeOptions Default { get; } = new(2000, 32, 128, false);
}

public sealed record ProbeResult(bool Success, long? RoundtripMs, string? ResolvedIp, int? ReplyTtl, string StatusText);

public sealed class PingStatsCalculator
{
    public const int DefaultSparklineCapacity = 40;

    private readonly int _capacity;
    private readonly List<long?> _sparkline = new();
    private readonly object _gate = new();
    private int _sent;
    private int _received;
    private double _sum;
    private long? _min;
    private long? _max;
    private long? _last;
    private string? _ip;
    private Reachability _status = Reachability.Unknown;
    private DateTimeOffset? _lastChange;

    public PingStatsCalculator(int sparklineCapacity = DefaultSparklineCapacity)
    {
        _capacity = Math.Max(1, sparklineCapacity);
    }

    public Reachability Status
    {
        get { lock (_gate) return _status; }
    }

    public void Record(PingSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        lock (_gate)
        {
            var previous = _status;
            _sent++;
            if (!string.IsNullOrWhiteSpace(sample.ResolvedIp))
                _ip = sample.ResolvedIp;

            var measured = sample.Success && sample.RoundtripMs is long rtt && rtt >= 0;
            if (measured && sample.RoundtripMs is long value)
            {
                _received++;
                _last = value;
                _min = _min is null ? value : Math.Min(_min.Value, value);
                _max = _max is null ? value : Math.Max(_max.Value, value);
                _sum += value;
                _status = Reachability.Up;
                _sparkline.Add(value);
            }
            else
            {
                _last = null;
                _status = Reachability.Down;
                _sparkline.Add(null);
            }

            while (_sparkline.Count > _capacity)
                _sparkline.RemoveAt(0);

            if (previous != _status)
                _lastChange = sample.Timestamp;
        }
    }

    public PingStatsSnapshot Snapshot()
    {
        lock (_gate)
        {
            double? average = _received == 0 ? null : _sum / _received;
            var loss = _sent == 0 ? 0d : (_sent - _received) * 100d / _sent;
            return new PingStatsSnapshot(
                _sent,
                _received,
                average,
                _min,
                _max,
                loss,
                _last,
                _ip,
                _status,
                _lastChange,
                _sparkline.ToArray());
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _sent = 0;
            _received = 0;
            _sum = 0;
            _min = null;
            _max = null;
            _last = null;
            _ip = null;
            _status = Reachability.Unknown;
            _lastChange = null;
            _sparkline.Clear();
        }
    }
}

public static class AlertPolicy
{
    public static StatusAlert? Evaluate(string host, Reachability previous, Reachability current, DateTimeOffset at, bool alertOnDown, bool alertOnUp)
    {
        if (string.IsNullOrWhiteSpace(host))
            return null;
        if (previous == current || previous == Reachability.Unknown || current == Reachability.Unknown)
            return null;
        if (current == Reachability.Down && alertOnDown)
            return new StatusAlert(AlertKind.HostDown, host, at);
        if (current == Reachability.Up && alertOnUp)
            return new StatusAlert(AlertKind.HostUp, host, at);
        return null;
    }
}

public sealed class HostMonitor
{
    public HostMonitor(string host, int sparklineCapacity = PingStatsCalculator.DefaultSparklineCapacity)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new ArgumentException("Host is required.", nameof(host));
        Host = host;
        Stats = new PingStatsCalculator(sparklineCapacity);
    }

    public string Host { get; }
    public PingStatsCalculator Stats { get; }
    public string? LastIp { get; private set; }
    public StatusAlert? LastAlert { get; private set; }

    public void Apply(ProbeResult result, DateTimeOffset timestamp, bool alertOnDown, bool alertOnUp)
    {
        ArgumentNullException.ThrowIfNull(result);
        var previous = Stats.Status;
        if (!string.IsNullOrWhiteSpace(result.ResolvedIp))
            LastIp = result.ResolvedIp;
        Stats.Record(new PingSample(
            timestamp,
            result.Success,
            result.RoundtripMs,
            result.ResolvedIp,
            result.Success ? null : result.StatusText));
        LastAlert = AlertPolicy.Evaluate(Host, previous, Stats.Status, timestamp, alertOnDown, alertOnUp);
    }
}

public static class ProbeOptionsValidator
{
    public static IReadOnlyList<string> ValidateProbe(ProbeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var errors = new List<string>();
        if (options.TimeoutMs is < 100 or > 30_000)
            errors.Add("Timeout must be between 100 and 30000 ms.");
        if (options.PayloadSize is < 0 or > 65_500)
            errors.Add("Payload size must be between 0 and 65500 bytes.");
        if (options.Ttl is < 1 or > 255)
            errors.Add("TTL must be between 1 and 255.");
        return errors;
    }

    public static IReadOnlyList<string> ValidateCount(int count)
    {
        if (count is < 0 or > 100_000)
            return new[] { "Count must be between 0 and 100000. Use 0 to ping until you stop." };
        return Array.Empty<string>();
    }

    public static IReadOnlyList<string> ValidateInterval(int intervalMs)
    {
        if (intervalMs is < 500 or > 300_000)
            return new[] { "Interval must be between 500 and 300000 ms." };
        return Array.Empty<string>();
    }

    public static IReadOnlyList<string> ValidateTrace(int maxHops, int timeoutMs)
    {
        var errors = new List<string>();
        if (maxHops is < 1 or > 64)
            errors.Add("Max hops must be between 1 and 64.");
        if (timeoutMs is < 100 or > 30_000)
            errors.Add("Timeout must be between 100 and 30000 ms.");
        return errors;
    }
}

public static class MonitorLimits
{
    public const int MaxHosts = 500;
    public const int MaxLogEvents = 20_000;
    public const int MaxParallelProbes = 64;
    public const int DefaultIntervalMs = 2_000;
}
