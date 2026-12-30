# PingScope

PingScope is a DNS and reachability toolkit for Windows. It monitors many hosts at once, pings a single host, traces a route, looks up and compares DNS records, checks TCP ports, and shows local adapter details.

It is part of the Scope family on [coreydblackwell.com/apps](https://www.coreydblackwell.com/apps/).

Version 1.0.0. No installer. The published build is one self-contained executable.

## Requirements

- Windows 10 or Windows 11, 64-bit, to run the app.
- .NET 8 SDK to build. The desktop project targets `net8.0-windows` (WinForms).
- Building on a non-Windows machine works with the .NET 8 SDK when `EnableWindowsTargeting` is set, as in the publish command below. Running the UI still needs Windows (or a Windows compatibility layer).

DNS queries use [DnsClient.NET](https://github.com/MichaCo/DnsClient.NET).

## Run

From a published build:

```text
PingScope.exe
PingScope.exe --demo
```

`--demo` fills Multi-Ping with fictional hosts and answers later actions from sample data. It does not send ping, DNS, traceroute, or HTTP traffic. Demo names use the `.example` domain and documentation addresses (`192.0.2.0/24`, `198.51.100.0/24`, `203.0.113.0/24`, `2001:db8::/32`).

During development, from this folder:

```powershell
dotnet run --project src/PingScope.App/PingScope.App.csproj
dotnet run --project src/PingScope.App/PingScope.App.csproj -- --demo
```

## Build

```powershell
dotnet test tests/PingScope.Core.Tests/PingScope.Core.Tests.csproj -c Release
dotnet publish src/PingScope.App/PingScope.App.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:EnableWindowsTargeting=true -o artifacts/publish
```

The publish folder contains `PingScope.exe`. `artifacts/` is gitignored. `build.ps1` runs the same test and publish steps and writes `artifacts/PingScope-1.0.0-win-x64.zip` (the exe plus `packaging/README.txt`).

## What it does

- **Multi-Ping** monitors many hosts in parallel. Paste a list or import CSV, text, or JSON. Columns: Trend, Host, IP, Status, Last (ms), Avg, Min, Max, Loss %, Sent, Received, Last change. Pause, resume, sound, tray alerts, and CSV export.
- **Ping** runs one host with count, size, TTL, timeout, and Don't Fragment.
- **Traceroute** lists hops with three probes and reverse DNS. Stop cancels the trace.
- **DNS Lookup** queries A, AAAA, CNAME, MX, TXT, NS, SOA, SRV, PTR, and CAA. Choose the system resolver, 1.1.1.1, 8.8.8.8, 9.9.9.9, a server configured on this PC, or a custom address. TTL and response time are shown.
- **DNS Compare** queries the same name against several servers and highlights mismatched answers. TTL alone is not treated as a mismatch.
- **Port Check** opens a TCP connection to each `host:port` and records the timing.
- **Network Info** lists adapters, addresses, gateways, and DNS servers. Public IP is optional and labeled: it calls `https://api.ipify.org`. Flush DNS cache runs `ipconfig /flushdns` and may need an Administrator process.

Host lists save as JSON. The About dialog shows the version.

## Layout

- `src/PingScope.Core` — parsing, statistics, traceroute planning, DNS formatting and compare, export. Targets `net8.0` so the tests run without Windows.
- `src/PingScope.App` — WinForms UI. Per-monitor DPI is enabled with `ApplicationHighDpiMode` and `Application.SetHighDpiMode(PerMonitorV2)`.
- `tests/PingScope.Core.Tests` — xUnit tests for the core.

## Notes

ICMP ping and traceroute use the Windows ping API. A firewall or a network that blocks ICMP will show timeouts. Don't Fragment applies to IPv4. The public-IP button is the only feature that contacts an outside web service, and only when you click it. Flushing the DNS cache does not change adapter DNS settings.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for how to report bugs, suggest features, and submit pull requests. Please follow the [Code of Conduct](CODE_OF_CONDUCT.md).

## License

MIT, see [LICENSE](LICENSE).
