using System.Globalization;
using System.Net;
using DnsClient;
using DnsClient.Protocol;

namespace PingScope.Core;

public enum DnsRecordKind
{
    A,
    AAAA,
    CNAME,
    MX,
    TXT,
    NS,
    SOA,
    SRV,
    PTR,
    CAA
}

public enum DnsStatus
{
    NoError,
    FormatError,
    ServerFailure,
    NxDomain,
    NotImplemented,
    Refused,
    Timeout,
    NetworkError,
    Other
}

public sealed record DnsAnswer(string Type, string Name, int TtlSeconds, string Data);

public sealed record DnsQueryRequest(string Name, DnsRecordKind Kind, string? Server, string ServerLabel, int TimeoutMs = 5000);

public sealed record DnsQueryResult(
    string ServerLabel,
    bool TransportOk,
    DnsStatus Status,
    int ElapsedMs,
    IReadOnlyList<DnsAnswer> Answers,
    string? Error);

public sealed record DnsServerChoice(string Id, string Label, string? Address, bool IsSystem, bool IsCustom);

public sealed record DnsServerColumn(
    string ServerLabel,
    bool TransportOk,
    DnsStatus Status,
    int? ElapsedMs,
    IReadOnlyList<DnsAnswer> Answers,
    string? Error);

public sealed record DnsComparisonRow(string ServerLabel, bool MatchesReference, string Status, string Records, int? ElapsedMs);

public sealed record DnsComparison(bool AllMatch, string? ReferenceServer, IReadOnlyList<DnsComparisonRow> Rows)
{
    public string Summary
    {
        get
        {
            if (Rows.Count == 0)
                return "No servers queried.";
            return AllMatch ? "All servers agree." : "Answers differ between servers.";
        }
    }
}

public interface IDnsQuery
{
    Task<DnsQueryResult> QueryAsync(DnsQueryRequest request, CancellationToken cancellationToken);
}

public static class DnsRecordKinds
{
    public static IReadOnlyList<DnsRecordKind> All { get; } = Enum.GetValues<DnsRecordKind>();

    public static QueryType ToQueryType(DnsRecordKind kind) => kind switch
    {
        DnsRecordKind.A => QueryType.A,
        DnsRecordKind.AAAA => QueryType.AAAA,
        DnsRecordKind.CNAME => QueryType.CNAME,
        DnsRecordKind.MX => QueryType.MX,
        DnsRecordKind.TXT => QueryType.TXT,
        DnsRecordKind.NS => QueryType.NS,
        DnsRecordKind.SOA => QueryType.SOA,
        DnsRecordKind.SRV => QueryType.SRV,
        DnsRecordKind.PTR => QueryType.PTR,
        DnsRecordKind.CAA => QueryType.CAA,
        _ => QueryType.A
    };
}

public static class DnsQueryValidator
{
    public static string? Validate(string? name, DnsRecordKind kind)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "Enter a DNS name.";
        var trimmed = name.Trim();
        if (kind == DnsRecordKind.PTR)
        {
            if (!IPAddress.TryParse(trimmed, out _))
                return "PTR queries need an IPv4 or IPv6 address.";
            return null;
        }

        if (!HostListParser.TryNormalize(trimmed, out _, out var error))
            return error ?? "Enter one DNS name.";
        return null;
    }
}

public static class DnsRecordReader
{
    public static DnsAnswer Read(DnsResourceRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var name = record.DomainName.Value.TrimEnd('.');
        var ttl = Math.Max(0, record.TimeToLive);
        return record switch
        {
            ARecord a => new DnsAnswer("A", name, ttl, a.Address.ToString()),
            AaaaRecord aaaa => new DnsAnswer("AAAA", name, ttl, aaaa.Address.ToString()),
            CNameRecord cname => new DnsAnswer("CNAME", name, ttl, cname.CanonicalName.Value.TrimEnd('.')),
            MxRecord mx => new DnsAnswer("MX", name, ttl, $"{mx.Preference} {mx.Exchange.Value.TrimEnd('.')}"),
            TxtRecord txt => new DnsAnswer("TXT", name, ttl, string.Concat(txt.Text)),
            NsRecord ns => new DnsAnswer("NS", name, ttl, ns.NSDName.Value.TrimEnd('.')),
            SoaRecord soa => new DnsAnswer("SOA", name, ttl, string.Join(' ', new[]
            {
                soa.MName.Value.TrimEnd('.'),
                soa.RName.Value.TrimEnd('.'),
                soa.Serial.ToString(CultureInfo.InvariantCulture),
                soa.Refresh.ToString(CultureInfo.InvariantCulture),
                soa.Retry.ToString(CultureInfo.InvariantCulture),
                soa.Expire.ToString(CultureInfo.InvariantCulture),
                soa.Minimum.ToString(CultureInfo.InvariantCulture)
            })),
            SrvRecord srv => new DnsAnswer("SRV", name, ttl, string.Join(' ', new[]
            {
                srv.Priority.ToString(CultureInfo.InvariantCulture),
                srv.Weight.ToString(CultureInfo.InvariantCulture),
                srv.Port.ToString(CultureInfo.InvariantCulture),
                srv.Target.Value.TrimEnd('.')
            })),
            PtrRecord ptr => new DnsAnswer("PTR", name, ttl, ptr.PtrDomainName.Value.TrimEnd('.')),
            CaaRecord caa => new DnsAnswer("CAA", name, ttl, $"{caa.Flags} {caa.Tag} \"{caa.Value}\""),
            _ => new DnsAnswer(record.RecordType.ToString(), name, ttl, record.ToString())
        };
    }
}

public static class DnsAnswerFormatter
{
    public static string Canonical(DnsAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        var type = answer.Type.Trim().ToUpperInvariant();
        var data = answer.Data.Trim();
        return type switch
        {
            "A" => IPAddress.TryParse(data, out var v4) ? $"A {v4}" : $"A {data}",
            "AAAA" => IPAddress.TryParse(data, out var v6) ? $"AAAA {v6}" : $"AAAA {data}",
            "CNAME" or "NS" or "PTR" => $"{type} {TrimHost(data)}",
            "MX" => "MX " + NormalizeMx(data),
            "TXT" => "TXT " + data,
            "SOA" => "SOA " + NormalizeSoa(data),
            "SRV" => "SRV " + NormalizeSrv(data),
            "CAA" => "CAA " + NormalizeCaa(data),
            _ => type + " " + data
        };
    }

    public static string AnswerSetKey(IEnumerable<DnsAnswer> answers)
    {
        var parts = answers
            .Select(Canonical)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(part => part, StringComparer.Ordinal)
            .ToArray();
        return string.Join('\n', parts);
    }

    public static string Describe(IReadOnlyList<DnsAnswer> answers)
    {
        if (answers.Count == 0)
            return "(no records)";
        return string.Join(" | ", answers.Select(answer => $"{answer.Type} {answer.Data} (TTL {answer.TtlSeconds})"));
    }

    private static string TrimHost(string value) => value.Trim().TrimEnd('.').ToLowerInvariant();

    private static string NormalizeMx(string data)
    {
        var parts = data.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 2 && ushort.TryParse(parts[0], out _))
            return parts[0] + " " + TrimHost(parts[1]);
        return TrimHost(data);
    }

    private static string NormalizeSoa(string data)
    {
        var parts = data.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 7)
            return string.Join(' ', parts.Select(TrimHost));
        return string.Join(' ', new[]
        {
            TrimHost(parts[0]),
            TrimHost(parts[1]),
            parts[2],
            parts[3],
            parts[4],
            parts[5],
            parts[6]
        });
    }

    private static string NormalizeSrv(string data)
    {
        var parts = data.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 4)
            return string.Join(' ', parts);
        return string.Join(' ', parts[0], parts[1], parts[2], TrimHost(parts[3]));
    }

    private static string NormalizeCaa(string data)
    {
        var parts = data.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 3)
            return data.ToLowerInvariant();
        return parts[0] + " " + parts[1].ToLowerInvariant() + " " + parts[2];
    }
}

public static class DnsCompareEngine
{
    // TTL is shown but not compared. Propagation checks care about the record data.
    public static DnsComparison Compare(IReadOnlyList<DnsServerColumn> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Count == 0)
            return new DnsComparison(false, null, Array.Empty<DnsComparisonRow>());

        var referenceIndex = -1;
        for (var i = 0; i < columns.Count; i++)
        {
            if (columns[i].TransportOk)
            {
                referenceIndex = i;
                break;
            }
        }

        var referenceKey = referenceIndex >= 0 ? DnsAnswerFormatter.AnswerSetKey(columns[referenceIndex].Answers) : null;
        var rows = new List<DnsComparisonRow>(columns.Count);
        var allMatch = referenceIndex >= 0;
        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            string status;
            bool matches;
            if (!column.TransportOk || referenceKey is null)
            {
                matches = false;
                status = "Failed";
                allMatch = false;
            }
            else
            {
                matches = DnsAnswerFormatter.AnswerSetKey(column.Answers) == referenceKey;
                if (!matches)
                    allMatch = false;
                status = i == referenceIndex ? "Reference" : matches ? "Match" : "Mismatch";
            }

            var records = column.TransportOk
                ? DnsAnswerFormatter.Describe(column.Answers)
                : column.Error ?? "No response.";
            rows.Add(new DnsComparisonRow(column.ServerLabel, matches, status, records, column.ElapsedMs));
        }

        var referenceName = referenceIndex >= 0 ? columns[referenceIndex].ServerLabel : null;
        return new DnsComparison(allMatch, referenceName, rows);
    }
}

public static class DnsServerCatalog
{
    public static IReadOnlyList<DnsServerChoice> Build(IEnumerable<string>? machineServers)
    {
        var list = new List<DnsServerChoice>
        {
            new("system", "System resolver", null, true, false),
            new("1.1.1.1", "1.1.1.1 (Cloudflare)", "1.1.1.1", false, false),
            new("8.8.8.8", "8.8.8.8 (Google)", "8.8.8.8", false, false),
            new("9.9.9.9", "9.9.9.9 (Quad9)", "9.9.9.9", false, false)
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "1.1.1.1", "8.8.8.8", "9.9.9.9" };
        if (machineServers is not null)
        {
            foreach (var raw in machineServers)
            {
                if (string.IsNullOrWhiteSpace(raw) || !IPAddress.TryParse(raw.Trim(), out var address))
                    continue;
                var text = address.ToString();
                if (!seen.Add(text))
                    continue;
                list.Add(new DnsServerChoice("nic:" + text, text + " (this PC)", text, false, false));
            }
        }

        list.Add(new DnsServerChoice("custom", "Custom…", null, false, true));
        return list;
    }
}

public static class DnsStatusText
{
    public static DnsStatus FromHeaderCode(DnsHeaderResponseCode code) => code switch
    {
        DnsHeaderResponseCode.NoError => DnsStatus.NoError,
        DnsHeaderResponseCode.FormatError => DnsStatus.FormatError,
        DnsHeaderResponseCode.ServerFailure => DnsStatus.ServerFailure,
        DnsHeaderResponseCode.NotExistentDomain => DnsStatus.NxDomain,
        DnsHeaderResponseCode.NotImplemented => DnsStatus.NotImplemented,
        DnsHeaderResponseCode.Refused => DnsStatus.Refused,
        _ => DnsStatus.Other
    };

    public static string Describe(DnsStatus status) => status switch
    {
        DnsStatus.NoError => "NOERROR",
        DnsStatus.FormatError => "FORMERR",
        DnsStatus.ServerFailure => "SERVFAIL",
        DnsStatus.NxDomain => "NXDOMAIN",
        DnsStatus.NotImplemented => "NOTIMP",
        DnsStatus.Refused => "REFUSED",
        DnsStatus.Timeout => "TIMEOUT",
        DnsStatus.NetworkError => "NETWORK",
        _ => "OTHER"
    };
}

public sealed class DnsClientQuery : IDnsQuery
{
    public const int DefaultTimeoutMs = 5000;

    public async Task<DnsQueryResult> QueryAsync(DnsQueryRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var label = string.IsNullOrWhiteSpace(request.ServerLabel) ? "DNS" : request.ServerLabel;
        var nameError = DnsQueryValidator.Validate(request.Name, request.Kind);
        if (nameError is not null)
            return Failed(label, DnsStatus.Other, Elapsed(started), nameError);

        string? server = string.IsNullOrWhiteSpace(request.Server) ? null : request.Server.Trim();
        if (server is not null && !IPAddress.TryParse(server, out _))
            return Failed(label, DnsStatus.Other, Elapsed(started), "Enter the DNS server as an IPv4 or IPv6 address.");

        try
        {
            var options = CreateOptions(server, request.TimeoutMs);
            var client = new LookupClient(options);
            IDnsQueryResponse response;
            if (request.Kind == DnsRecordKind.PTR && IPAddress.TryParse(request.Name.Trim(), out var ip))
                response = await client.QueryReverseAsync(ip, cancellationToken).ConfigureAwait(false);
            else
                response = await client.QueryAsync(request.Name.Trim(), DnsRecordKinds.ToQueryType(request.Kind), QueryClass.IN, cancellationToken).ConfigureAwait(false);

            var status = DnsStatusText.FromHeaderCode(response.Header.ResponseCode);
            var answers = response.Answers.Select(DnsRecordReader.Read).ToList();
            var error = response.HasError ? response.ErrorMessage : null;
            return new DnsQueryResult(label, true, status, Elapsed(started), answers, string.IsNullOrWhiteSpace(error) ? null : error);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (DnsResponseException ex) when (ex.Code == DnsResponseCode.ConnectionTimeout)
        {
            return Failed(label, DnsStatus.Timeout, Elapsed(started), "The DNS server did not respond in time.");
        }
        catch (Exception ex)
        {
            var timeout = ex is TimeoutException || ex.Message.Contains("timed out", StringComparison.OrdinalIgnoreCase);
            return Failed(label, timeout ? DnsStatus.Timeout : DnsStatus.NetworkError, Elapsed(started), ex.Message);
        }
    }

    public static LookupClientOptions CreateOptions(string? server, int timeoutMs)
    {
        var options = string.IsNullOrWhiteSpace(server)
            ? new LookupClientOptions()
            : new LookupClientOptions(IPAddress.Parse(server.Trim()));
        options.UseCache = false;
        options.Retries = 0;
        options.Timeout = TimeSpan.FromMilliseconds(Math.Clamp(timeoutMs, 200, 30_000));
        options.ThrowDnsErrors = false;
        options.UseTcpFallback = true;
        options.Recursion = true;
        options.UseRandomNameServer = false;
        return options;
    }

    private static DnsQueryResult Failed(string label, DnsStatus status, int elapsed, string error)
        => new(label, false, status, elapsed, Array.Empty<DnsAnswer>(), error);

    private static int Elapsed(long started)
        => (int)Math.Min(int.MaxValue, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
}
