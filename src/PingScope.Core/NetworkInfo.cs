using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PingScope.Core;

public sealed record AdapterInfo(
    string Name,
    string Description,
    string Type,
    string Status,
    string MacAddress,
    IReadOnlyList<string> IPv4,
    IReadOnlyList<string> IPv6,
    IReadOnlyList<string> Gateways,
    IReadOnlyList<string> DnsServers);

public sealed record PublicIpResult(bool Success, string? Address, string Source, string? Error);

public sealed record CommandResult(bool Success, string Output, bool PossiblyNeedsAdmin);

public interface INetworkInfoSource
{
    IReadOnlyList<AdapterInfo> GetAdapters();
    IReadOnlyList<string> GetDnsServers();
}

public interface IPublicIpLookup
{
    Task<PublicIpResult> LookupAsync(CancellationToken cancellationToken);
}

public interface IDnsCacheFlusher
{
    Task<CommandResult> FlushAsync(CancellationToken cancellationToken);
}

public static class MacAddressFormat
{
    public static string Format(PhysicalAddress? address)
    {
        if (address is null)
            return "";
        var bytes = address.GetAddressBytes();
        if (bytes.Length == 0)
            return "";
        return string.Join("-", bytes.Select(b => b.ToString("X2")));
    }
}

public sealed class SystemNetworkInfoSource : INetworkInfoSource
{
    public IReadOnlyList<AdapterInfo> GetAdapters()
    {
        var list = new List<AdapterInfo>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                var properties = nic.GetIPProperties();
                var ipv4 = properties.UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => a.Address.ToString())
                    .ToList();
                var ipv6 = properties.UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetworkV6 && !a.Address.IsIPv6LinkLocal)
                    .Select(a => a.Address.ToString())
                    .ToList();
                var gateways = properties.GatewayAddresses
                    .Select(g => g.Address.ToString())
                    .Where(a => a is not ("0.0.0.0" or "::"))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var dns = properties.DnsAddresses
                    .Select(a => a.ToString())
                    .Where(a => a is not ("0.0.0.0" or "::"))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                list.Add(new AdapterInfo(
                    nic.Name,
                    nic.Description,
                    nic.NetworkInterfaceType.ToString(),
                    nic.OperationalStatus.ToString(),
                    MacAddressFormat.Format(nic.GetPhysicalAddress()),
                    ipv4,
                    ipv6,
                    gateways,
                    dns));
            }
            catch
            {
                // Skip adapters that refuse to report addresses.
            }
        }

        return list;
    }

    public IReadOnlyList<string> GetDnsServers()
        => GetAdapters().SelectMany(adapter => adapter.DnsServers).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

public sealed class HttpsPublicIpLookup : IPublicIpLookup
{
    public const string Endpoint = "https://api.ipify.org";
    public const string SourceLabel = "https://api.ipify.org";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(8)
    };

    public async Task<PublicIpResult> LookupAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
            request.Headers.UserAgent.ParseAdd(AppInfo.Name + "/" + AppInfo.Version);
            using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var text = (await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)).Trim();
            if (text.Length > 80 || !IPAddress.TryParse(text, out var address))
                return new PublicIpResult(false, null, SourceLabel, "The lookup service did not return an IP address.");
            return new PublicIpResult(true, address.ToString(), SourceLabel, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new PublicIpResult(false, null, SourceLabel, ex.Message);
        }
    }
}

public static class FlushDnsOutput
{
    public static CommandResult Interpret(int exitCode, string? stdout, string? stderr)
    {
        var text = string.Join(Environment.NewLine, new[] { stdout, stderr }.Where(part => !string.IsNullOrWhiteSpace(part))).Trim();
        if (text.Contains("Successfully flushed", StringComparison.OrdinalIgnoreCase))
            return new CommandResult(true, text, false);
        if (exitCode == 0 && text.Length == 0)
            return new CommandResult(true, "DNS resolver cache flushed.", false);

        var needsAdmin = text.Contains("elevation", StringComparison.OrdinalIgnoreCase)
            || text.Contains("administrator", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Access is denied", StringComparison.OrdinalIgnoreCase);
        if (text.Length == 0)
            text = $"ipconfig exited with code {exitCode}.";
        return new CommandResult(false, text, needsAdmin || exitCode != 0 && needsAdmin);
    }
}

public sealed class IpconfigDnsCacheFlusher : IDnsCacheFlusher
{
    public async Task<CommandResult> FlushAsync(CancellationToken cancellationToken)
    {
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = "ipconfig",
                Arguments = "/flushdns",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var process = Process.Start(start);
            if (process is null)
                return new CommandResult(false, "Could not start ipconfig.", false);
            var stdout = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            var stderr = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return FlushDnsOutput.Interpret(process.ExitCode, stdout, stderr);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new CommandResult(false, ex.Message, false);
        }
    }
}
