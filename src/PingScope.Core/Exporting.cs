using System.Globalization;
using System.Text;

namespace PingScope.Core;

public sealed record MonitorSnapshotRow(
    string Host,
    string? Ip,
    string Status,
    long? LastMs,
    double? AverageMs,
    long? MinMs,
    long? MaxMs,
    double LossPercent,
    int Sent,
    int Received,
    DateTimeOffset? LastChange);

public sealed record PingLogEvent(DateTimeOffset Timestamp, string Host, string? Ip, string Status, long? RoundtripMs, string? Detail);

public static class Csv
{
    public static string Encode(string? value)
    {
        var text = value ?? "";
        if (text.Contains('"') || text.Contains(',') || text.Contains('\n') || text.Contains('\r'))
            return "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        return text;
    }

    public static string Table(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var builder = new StringBuilder();
        builder.Append(string.Join(',', headers.Select(Encode)));
        builder.Append("\r\n");
        foreach (var row in rows)
        {
            builder.Append(string.Join(',', row.Select(Encode)));
            builder.Append("\r\n");
        }

        return builder.ToString();
    }
}

public static class PingLogFormatter
{
    public static readonly string[] SnapshotHeaders =
    {
        "Host", "IP", "Status", "Last (ms)", "Avg", "Min", "Max", "Loss %", "Sent", "Received", "Last change"
    };

    public static readonly string[] EventHeaders =
    {
        "Timestamp", "Host", "IP", "Status", "Roundtrip (ms)", "Detail"
    };

    public static string Snapshot(IEnumerable<MonitorSnapshotRow> rows)
    {
        var lines = rows.Select(row => (IReadOnlyList<string?>)new string?[]
        {
            row.Host,
            row.Ip,
            row.Status,
            Number(row.LastMs),
            row.AverageMs?.ToString("0.0", CultureInfo.InvariantCulture),
            Number(row.MinMs),
            Number(row.MaxMs),
            row.LossPercent.ToString("0.0", CultureInfo.InvariantCulture),
            row.Sent.ToString(CultureInfo.InvariantCulture),
            row.Received.ToString(CultureInfo.InvariantCulture),
            When(row.LastChange)
        });
        return Csv.Table(SnapshotHeaders, lines);
    }

    public static string Events(IEnumerable<PingLogEvent> events)
    {
        var lines = events.Select(item => (IReadOnlyList<string?>)new string?[]
        {
            When(item.Timestamp),
            item.Host,
            item.Ip,
            item.Status,
            Number(item.RoundtripMs),
            item.Detail
        });
        return Csv.Table(EventHeaders, lines);
    }

    public static string Export(IReadOnlyList<MonitorSnapshotRow> snapshot, IReadOnlyList<PingLogEvent> events)
    {
        if (events.Count > 0)
            return Events(events);
        return Snapshot(snapshot);
    }

    private static string? Number(long? value) => value?.ToString(CultureInfo.InvariantCulture);

    private static string? When(DateTimeOffset? timestamp)
        => timestamp?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}
