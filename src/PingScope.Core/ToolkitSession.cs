namespace PingScope.Core;

public sealed class ToolkitSession
{
    private ToolkitSession(
        bool demoMode,
        IIcmpProbe ping,
        IHopProber hops,
        IReverseLookup reverse,
        IDnsQuery dns,
        ITcpConnector tcp,
        INetworkInfoSource network,
        IPublicIpLookup publicIp,
        IDnsCacheFlusher flushDns,
        IReadOnlyList<DemoHost> demoHosts)
    {
        DemoMode = demoMode;
        Ping = ping;
        Hops = hops;
        Reverse = reverse;
        Dns = dns;
        Tcp = tcp;
        Network = network;
        PublicIp = publicIp;
        FlushDns = flushDns;
        DemoHosts = demoHosts;
    }

    public bool DemoMode { get; }
    public IIcmpProbe Ping { get; }
    public IHopProber Hops { get; }
    public IReverseLookup Reverse { get; }
    public IDnsQuery Dns { get; }
    public ITcpConnector Tcp { get; }
    public INetworkInfoSource Network { get; }
    public IPublicIpLookup PublicIp { get; }
    public IDnsCacheFlusher FlushDns { get; }
    public IReadOnlyList<DemoHost> DemoHosts { get; }

    public static ToolkitSession Create(bool demoMode)
    {
        if (!demoMode)
        {
            return new ToolkitSession(
                false,
                new IcmpProbe(),
                new IcmpHopProber(),
                new SystemReverseLookup(),
                new DnsClientQuery(),
                new TcpPortConnector(),
                new SystemNetworkInfoSource(),
                new HttpsPublicIpLookup(),
                new IpconfigDnsCacheFlusher(),
                Array.Empty<DemoHost>());
        }

        return new ToolkitSession(
            true,
            new DemoIcmpProbe(),
            new DemoHopProber(),
            new DemoReverseLookup(),
            new DemoDnsQuery(),
            new DemoTcpConnector(),
            new DemoNetworkInfoSource(),
            new DemoPublicIpLookup(),
            new DemoDnsCacheFlusher(),
            DemoDataset.CreateHosts());
    }
}

public sealed class SystemReverseLookup : IReverseLookup
{
    public async Task<string?> LookupAsync(string ipAddress, CancellationToken cancellationToken)
    {
        if (!System.Net.IPAddress.TryParse(ipAddress, out var ip))
            return null;
        try
        {
            var client = new DnsClient.LookupClient(DnsClientQuery.CreateOptions(null, 2000));
            var response = await client.QueryReverseAsync(ip, cancellationToken).ConfigureAwait(false);
            var ptr = response.Answers.OfType<DnsClient.Protocol.PtrRecord>().FirstOrDefault();
            var name = ptr?.PtrDomainName.Value.TrimEnd('.');
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }
}
