using System.Globalization;
using System.Net.NetworkInformation;
using System.Text;

namespace PingScope.Core;

public interface IIcmpProbe
{
    Task<ProbeResult> ProbeAsync(string host, ProbeOptions options, CancellationToken cancellationToken);
}

public static class PingReplyInterpreter
{
    public static ProbeResult Interpret(IPStatus status, long roundtripMs, System.Net.IPAddress? address, int? replyTtl)
    {
        var ip = NormalizeAddress(address);
        return status switch
        {
            IPStatus.Success => new ProbeResult(true, Math.Max(0, roundtripMs), ip, replyTtl, "Reply"),
            IPStatus.TimedOut => new ProbeResult(false, null, null, replyTtl, "Request timed out."),
            IPStatus.DestinationHostUnreachable => new ProbeResult(false, null, ip, replyTtl, "Destination host unreachable."),
            IPStatus.DestinationNetworkUnreachable => new ProbeResult(false, null, ip, replyTtl, "Destination network unreachable."),
            IPStatus.PacketTooBig => new ProbeResult(false, null, ip, replyTtl, "Packet too big (Don't Fragment set)."),
            IPStatus.TtlExpired or IPStatus.TimeExceeded => new ProbeResult(false, null, ip, replyTtl, "TTL expired in transit."),
            IPStatus.BadOption or IPStatus.BadDestination => new ProbeResult(false, null, ip, replyTtl, "Ping option was rejected."),
            _ => new ProbeResult(false, null, ip, replyTtl, $"Ping failed ({status}).")
        };
    }

    public static string? NormalizeAddress(System.Net.IPAddress? address)
    {
        if (address is null)
            return null;
        if (address.Equals(System.Net.IPAddress.Any) || address.Equals(System.Net.IPAddress.IPv6Any))
            return null;
        var text = address.ToString();
        return text is "0.0.0.0" or "::" ? null : text;
    }
}

public sealed class IcmpProbe : IIcmpProbe
{
    public async Task<ProbeResult> ProbeAsync(string host, ProbeOptions options, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(host))
            return new ProbeResult(false, null, null, null, "Host is required.");
        var errors = ProbeOptionsValidator.ValidateProbe(options);
        if (errors.Count > 0)
            return new ProbeResult(false, null, null, null, errors[0]);

        try
        {
            using var ping = new Ping();
            var buffer = new byte[options.PayloadSize];
            for (var i = 0; i < buffer.Length; i++)
                buffer[i] = (byte)('a' + (i % 23));
            var pingOptions = new PingOptions(options.Ttl, options.DontFragment);
            var reply = await ping.SendPingAsync(host.Trim(), TimeSpan.FromMilliseconds(options.TimeoutMs), buffer, pingOptions, cancellationToken).ConfigureAwait(false);
            return PingReplyInterpreter.Interpret(reply.Status, reply.RoundtripTime, reply.Address, reply.Options?.Ttl);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (PingException ex)
        {
            return new ProbeResult(false, null, null, null, ex.InnerException?.Message ?? ex.Message);
        }
        catch (Exception ex)
        {
            return new ProbeResult(false, null, null, null, ex.Message);
        }
    }
}

public static class PingTextFormatter
{
    public static string SessionHeader(string host, int payloadSize)
        => $"Pinging {host} with {payloadSize} bytes of data:";

    public static string ReplyLine(ProbeResult result, int payloadSize)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Success)
            return result.StatusText;
        var ttl = result.ReplyTtl is int value ? $" TTL={value}" : "";
        return $"Reply from {result.ResolvedIp}: bytes={payloadSize} time={result.RoundtripMs}ms{ttl}";
    }

    public static string Statistics(string host, PingStatsSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var lost = snapshot.Sent - snapshot.Received;
        var builder = new StringBuilder();
        builder.AppendLine($"Ping statistics for {host}:");
        builder.AppendLine($"    Packets: Sent = {snapshot.Sent}, Received = {snapshot.Received}, Lost = {lost} ({FormatLoss(snapshot.LossPercent)} loss)");
        if (snapshot.Received == 0 || snapshot.MinMs is null || snapshot.MaxMs is null || snapshot.AverageMs is null)
        {
            builder.Append("Approximate round trip times were not computed (no replies).");
        }
        else
        {
            builder.AppendLine("Approximate round trip times in milli-seconds:");
            builder.Append($"    Minimum = {snapshot.MinMs}ms, Maximum = {snapshot.MaxMs}ms, Average = {FormatAverage(snapshot.AverageMs.Value)}ms");
        }

        return builder.ToString();
    }

    public static string FormatAverage(double value)
        => value.ToString("0.0", CultureInfo.InvariantCulture);

    public static string FormatLoss(double value)
    {
        var rounded = Math.Round(value, 1, MidpointRounding.AwayFromZero);
        if (Math.Abs(rounded - Math.Truncate(rounded)) < 0.001)
            return $"{(int)rounded}%";
        return rounded.ToString("0.0", CultureInfo.InvariantCulture) + "%";
    }
}
