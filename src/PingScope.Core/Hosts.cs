using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PingScope.Core;

public sealed record HostParseResult(IReadOnlyList<string> Hosts, IReadOnlyList<string> Errors);

public sealed record HostListDocument(string Name, IReadOnlyList<string> Hosts);

public static class CsvTable
{
    public static IReadOnlyList<IReadOnlyList<string>> Parse(string? text)
    {
        var rows = new List<IReadOnlyList<string>>();
        if (string.IsNullOrEmpty(text))
            return rows;

        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        cell.Append('"');
                        i++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    cell.Append(c);
                }

                continue;
            }

            if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                row.Add(cell.ToString());
                cell.Clear();
            }
            else if (c == '\n')
            {
                row.Add(cell.ToString());
                cell.Clear();
                rows.Add(row);
                row = new List<string>();
            }
            else if (c != '\r')
            {
                cell.Append(c);
            }
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add(row);
        }

        return rows;
    }
}

public static class HostListParser
{
    private static readonly string[] HeaderNames =
    {
        "host", "hostname", "fqdn", "address", "target", "name", "server", "ip"
    };

    public static HostParseResult Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new HostParseResult(Array.Empty<string>(), Array.Empty<string>());

        if (LooksLikeHeaderCsv(text))
            return ParseCsv(text);

        return ParseLoose(text);
    }

    public static HostParseResult ParseFile(string fileName, string? content)
    {
        var extension = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        var text = content ?? "";
        var trimmed = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (extension == ".json" || (extension != ".csv" && trimmed.StartsWith('{')))
        {
            var document = HostListFile.Deserialize(text);
            return FromTokens(document.Hosts);
        }

        if (extension == ".csv" || LooksLikeHeaderCsv(text))
            return ParseCsv(text);

        return ParseLoose(text);
    }

    public static bool TryNormalize(string? token, out string host, out string? error)
    {
        host = "";
        error = null;
        if (string.IsNullOrWhiteSpace(token))
        {
            error = "Host is empty.";
            return false;
        }

        var value = token.Trim().Trim('"').Trim();
        if (value.EndsWith('.'))
            value = value.TrimEnd('.');

        if (value.Contains('/') || value.Contains('@') || value.Contains(' '))
        {
            error = $"'{token.Trim()}' is not a host name or IP address.";
            return false;
        }

        if (value.StartsWith('[') && value.Contains(']'))
        {
            var end = value.IndexOf(']');
            var inside = value[(1)..end];
            var rest = value[(end + 1)..];
            if (rest.Length > 0 && !(rest[0] == ':' && IsPort(rest[1..])))
            {
                error = $"'{token.Trim()}' is not a host name or IP address.";
                return false;
            }

            if (!TryIpv6(inside, out host))
            {
                error = $"'{token.Trim()}' is not an IPv6 address.";
                return false;
            }

            return true;
        }

        var colon = value.LastIndexOf(':');
        if (colon > 0 && value.IndexOf(':') == colon && IsPort(value[(colon + 1)..]))
            value = value[..colon];

        if (value.Contains(':'))
        {
            if (!TryIpv6(value, out host))
            {
                error = $"'{token.Trim()}' is not an IPv6 address.";
                return false;
            }

            return true;
        }

        if (LooksLikeIpv4(value))
        {
            if (!TryStrictIpv4(value, out host))
            {
                error = $"'{token.Trim()}' is not an IPv4 address.";
                return false;
            }

            return true;
        }

        if (!IsHostname(value))
        {
            error = $"'{token.Trim()}' is not a host name.";
            return false;
        }

        host = value;
        return true;
    }

    private static HostParseResult ParseLoose(string text)
    {
        var hosts = new List<string>();
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim().TrimStart('\uFEFF');
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//") || line.StartsWith("sep=", StringComparison.OrdinalIgnoreCase))
                continue;

            IEnumerable<string> tokens = line.Contains(',') || line.Contains(';')
                ? line.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (var token in tokens)
                AddToken(token, hosts, errors, seen);
        }

        return new HostParseResult(hosts, errors);
    }

    private static HostParseResult ParseCsv(string text)
    {
        var table = CsvTable.Parse(text);
        var hosts = new List<string>();
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (table.Count == 0)
            return new HostParseResult(hosts, errors);

        var start = 0;
        var column = 0;
        if (TryHeaderColumn(table[0], table.Count > 1, out var headerColumn))
        {
            column = headerColumn;
            start = 1;
        }

        for (var r = start; r < table.Count; r++)
        {
            var row = table[r];
            if (row.Count == 0)
                continue;
            if (row.Count == 1 && string.IsNullOrWhiteSpace(row[0]))
                continue;
            if (column >= row.Count)
                continue;
            var token = row[column].Trim();
            if (token.Length == 0 || token.StartsWith('#'))
                continue;
            AddToken(token, hosts, errors, seen);
        }

        return new HostParseResult(hosts, errors);
    }

    private static HostParseResult FromTokens(IEnumerable<string> tokens)
    {
        var hosts = new List<string>();
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in tokens)
            AddToken(token, hosts, errors, seen);
        return new HostParseResult(hosts, errors);
    }

    private static void AddToken(string token, List<string> hosts, List<string> errors, HashSet<string> seen)
    {
        if (!TryNormalize(token, out var host, out var error))
        {
            if (!string.IsNullOrWhiteSpace(error) && error != "Host is empty.")
                errors.Add(error);
            return;
        }

        if (seen.Add(host))
            hosts.Add(host);
    }

    private static bool LooksLikeHeaderCsv(string text)
    {
        var first = text.Split('\n').Select(l => l.Trim().TrimStart('\uFEFF')).FirstOrDefault(l => l.Length > 0 && !l.StartsWith('#'));
        if (string.IsNullOrEmpty(first) || !first.Contains(','))
            return false;
        var cells = CsvTable.Parse(first);
        return cells.Count > 0 && TryHeaderColumn(cells[0], true, out _);
    }

    private static bool TryHeaderColumn(IReadOnlyList<string> row, bool allowSingleCell, out int index)
    {
        index = 0;
        if (!allowSingleCell && row.Count < 2)
            return false;
        for (var i = 0; i < row.Count; i++)
        {
            var cell = row[i].Trim().TrimStart('\uFEFF');
            if (HeaderNames.Contains(cell, StringComparer.OrdinalIgnoreCase))
            {
                index = i;
                return true;
            }
        }

        return false;
    }

    private static bool TryStrictIpv4(string value, out string host)
    {
        host = "";
        var parts = value.Split('.');
        if (parts.Length != 4)
            return false;
        var bytes = new byte[4];
        for (var i = 0; i < 4; i++)
        {
            var part = parts[i];
            if (part.Length == 0 || part.Length > 3)
                return false;
            if (part.Length > 1 && part[0] == '0')
                return false;
            if (!int.TryParse(part, out var octet) || octet is < 0 or > 255)
                return false;
            bytes[i] = (byte)octet;
        }

        host = new IPAddress(bytes).ToString();
        return true;
    }

    private static bool TryIpv6(string value, out string host)
    {
        host = "";
        if (value.Contains('%'))
            return false;
        if (!IPAddress.TryParse(value, out var address) || address.AddressFamily != AddressFamily.InterNetworkV6)
            return false;
        host = address.ToString();
        return true;
    }

    private static bool LooksLikeIpv4(string value)
        => value.Length > 0 && value.All(c => char.IsDigit(c) || c == '.');

    private static bool IsPort(string value)
        => int.TryParse(value, out var port) && port is >= 1 and <= 65535;

    private static bool IsHostname(string value)
    {
        if (value.Length is < 1 or > 253)
            return false;
        var labels = value.Split('.');
        foreach (var label in labels)
        {
            if (label.Length is < 1 or > 63)
                return false;
            if (!IsLabelChar(label[0], edge: true) || !IsLabelChar(label[^1], edge: true))
                return false;
            for (var i = 0; i < label.Length; i++)
            {
                if (!IsLabelChar(label[i], edge: false))
                    return false;
            }
        }

        return true;
    }

    private static bool IsLabelChar(char c, bool edge)
    {
        if (char.IsAsciiLetterOrDigit(c) || c == '_')
            return true;
        return !edge && c == '-';
    }
}

public static class HostListFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string Serialize(HostListDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var model = new FileModel
        {
            Version = 1,
            Name = string.IsNullOrWhiteSpace(document.Name) ? "hosts" : document.Name.Trim(),
            Hosts = document.Hosts?.ToList() ?? new List<string>()
        };
        return JsonSerializer.Serialize(model, Options);
    }

    public static HostListDocument Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new FormatException("Host list file is empty.");

        FileModel? model;
        try
        {
            model = JsonSerializer.Deserialize<FileModel>(json, Options);
        }
        catch (JsonException ex)
        {
            throw new FormatException("Host list file is not valid JSON.", ex);
        }

        if (model?.Hosts is null)
            throw new FormatException("Host list file is missing a hosts array.");

        var hosts = model.Hosts.Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim()).ToList();
        var name = string.IsNullOrWhiteSpace(model.Name) ? "hosts" : model.Name.Trim();
        return new HostListDocument(name, hosts);
    }

    private sealed class FileModel
    {
        public int Version { get; set; } = 1;
        public string? Name { get; set; }
        public List<string>? Hosts { get; set; }
    }
}
