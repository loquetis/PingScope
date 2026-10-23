PingScope 1.0.0
DNS and reachability toolkit for Windows 10 and Windows 11 (64-bit)

No installer. Unzip this folder and run PingScope.exe.

  PingScope.exe
  PingScope.exe --demo

--demo shows fictional sample data and does not send ping, DNS, traceroute,
or HTTP traffic. Names use the .example domain.

Tabs
  Multi-Ping    Many hosts, parallel, with a latency trend. Paste, import
                CSV/txt/JSON, pause, resume, sound, tray alerts, export CSV.
  Ping          One host. Count (0 runs until Stop), size, TTL, timeout,
                Don't Fragment.
  Traceroute    Hop list, three probes, reverse DNS. Stop cancels it.
  DNS Lookup    A, AAAA, CNAME, MX, TXT, NS, SOA, SRV, PTR, CAA.
                System resolver, 1.1.1.1, 8.8.8.8, 9.9.9.9, this PC's DNS
                servers, or a custom server. Shows TTL and response time.
  DNS Compare   Same name against several servers. Mismatches are highlighted.
                TTL differences alone are not a mismatch.
  Port Check    TCP connect test for a host:port list, with timing.
  Network Info  Adapters, addresses, gateways, DNS servers.

Public IP is optional. The button sends one HTTPS request to
https://api.ipify.org and shows the address that site sees.

Flush DNS cache runs ipconfig /flushdns. Windows may require PingScope to be
started as Administrator. It only clears the local resolver cache.

Save list / Load list on Multi-Ping stores hosts as JSON.
About shows the version.

Part of the Scope family: FolderScope, NetScope, ADScope, PingScope.
DNS queries use DnsClient.NET.
