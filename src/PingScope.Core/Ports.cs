using System.Diagnostics;
using System.Net.Sockets;

namespace PingScope.Core;

public sealed record PortTarget(string Host, int Port);

public sealed record PortParseResult(IReadOnlyList<PortTarget> Targets, IReadOnlyList<string> Errors);

public sealed record PortCheckResult(string Host, int Port, bool Open, long? ElapsedMs, string Status, string? Error);

public interface ITcpConnector
{
    Task<PortCheckResult> ConnectAsync(PortTarget target, int timeoutMs, CancellationToken cancellationToken);
}

public static class PortTargetParser
{
    public static PortParseResult Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new PortParseResult(Array.Empty<PortTarget>(), Array.Empty<string>());

        var table = CsvTable.Parse(text);
        if (table.Count == 0)
            return new PortParseResult(Array.Empty<PortTarget>(), Array.Empty<string>());

        var start = 0;
        int? hostColumn = null;
        int? portColumn = null;
        if (TryHeader(table[0], out var headerHost, out var headerPort))
        {
            hostColumn = headerHost;
            portColumn = headerPort;
            start = 1;
        }

        var targets = new List<PortTarget>();
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var r = start; r < table.Count; r++)
        {
            var row = table[r];
            if (row.Count == 0 || row.All(string.IsNullOrWhiteSpace))
                continue;
            var line = string.Join(",", row).Trim();
            if (line.StartsWith('#') || line.StartsWith("//"))
                continue;

            if (!TryRow(row, hostColumn, portColumn, out var target, out var error))
            {
                if (!string.IsNullOrWhiteSpace(error))
                    errors.Add(error);
                continue;
            }

            var key = target.Host + ":" + target.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (seen.Add(key))
                targets.Add(target);
        }

        return new PortParseResult(targets, errors);
    }

    private static bool TryHeader(IReadOnlyList<string> row, out int hostColumn, out int portColumn)
    {
        hostColumn = -1;
        portColumn = -1;
        for (var i = 0; i < row.Count; i++)
        {
            var cell = row[i].Trim();
            if (cell.Equals("host", StringComparison.OrdinalIgnoreCase) || cell.Equals("hostname", StringComparison.OrdinalIgnoreCase) || cell.Equals("address", StringComparison.OrdinalIgnoreCase))
                hostColumn = i;
            if (cell.Equals("port", StringComparison.OrdinalIgnoreCase))
                portColumn = i;
        }

        return hostColumn >= 0 && portColumn >= 0;
    }

    private static bool TryRow(IReadOnlyList<string> row, int? hostColumn, int? portColumn, out PortTarget target, out string? error)
    {
        target = new PortTarget("", 0);
        error = null;
        if (hostColumn is int h && portColumn is int p)
        {
            if (h >= row.Count || p >= row.Count)
            {
                error = "A row is missing a host or port.";
                return false;
            }

            return TryParts(row[h], row[p], out target, out error);
        }

        if (row.Count >= 2 && int.TryParse(row[1].Trim(), out _))
            return TryParts(row[0], row[1], out target, out error);

        var token = row[0].Trim();
        return TryEndpoint(token, out target, out error);
    }

    private static bool TryParts(string hostToken, string portToken, out PortTarget target, out string? error)
    {
        target = new PortTarget("", 0);
        error = null;
        if (!int.TryParse(portToken.Trim(), out var port) || port is < 1 or > 65535)
        {
            error = $"'{portToken.Trim()}' is not a port between 1 and 65535.";
            return false;
        }

        if (!HostListParser.TryNormalize(hostToken, out var host, out var hostError))
        {
            error = hostError;
            return false;
        }

        target = new PortTarget(host, port);
        return true;
    }

    private static bool TryEndpoint(string token, out PortTarget target, out string? error)
    {
        target = new PortTarget("", 0);
        error = null;
        if (token.StartsWith('['))
        {
            var end = token.IndexOf(']');
            if (end > 1 && end + 1 < token.Length && token[end + 1] == ':')
                return TryParts(token[..(end + 1)], token[(end + 2)..], out target, out error);
            error = $"'{token}' needs a port, for example [2001:db8::1]:443.";
            return false;
        }

        var colon = token.LastIndexOf(':');
        if (colon <= 0 || colon == token.Length - 1)
        {
            error = $"'{token}' needs a host and port, for example app.example:443.";
            return false;
        }

        return TryParts(token[..colon], token[(colon + 1)..], out target, out error);
    }
}

public sealed class TcpPortConnector : ITcpConnector
{
    public async Task<PortCheckResult> ConnectAsync(PortTarget target, int timeoutMs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        var started = Stopwatch.GetTimestamp();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(Math.Clamp(timeoutMs, 100, 30_000));
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(target.Host, target.Port, linked.Token).ConfigureAwait(false);
            return new PortCheckResult(target.Host, target.Port, true, Elapsed(started), "Open", null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new PortCheckResult(target.Host, target.Port, false, Elapsed(started), "Timed out", "Connection timed out.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused)
        {
            return new PortCheckResult(target.Host, target.Port, false, Elapsed(started), "Closed", "Connection refused.");
        }
        catch (SocketException ex)
        {
            return new PortCheckResult(target.Host, target.Port, false, Elapsed(started), "Closed", ex.Message);
        }
        catch (Exception ex)
        {
            return new PortCheckResult(target.Host, target.Port, false, Elapsed(started), "Error", ex.Message);
        }
    }

    private static long Elapsed(long started)
        => (long)Math.Min(long.MaxValue, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
}

public static class PortCheckRunner
{
    public static async Task<IReadOnlyList<PortCheckResult>> CheckAsync(
        IReadOnlyList<PortTarget> targets,
        ITcpConnector connector,
        int timeoutMs,
        int maxParallel,
        IProgress<PortCheckResult>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(connector);
        maxParallel = Math.Max(1, maxParallel);
        using var gate = new SemaphoreSlim(maxParallel);
        var tasks = targets.Select(async target =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var result = await connector.ConnectAsync(target, timeoutMs, cancellationToken).ConfigureAwait(false);
                progress?.Report(result);
                return result;
            }
            finally
            {
                gate.Release();
            }
        });
        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }
}
