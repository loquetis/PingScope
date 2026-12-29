# Contributing to PingScope

Thanks for helping improve PingScope. Please follow the [Code of Conduct](CODE_OF_CONDUCT.md).

## Report bugs and suggest features

Use [GitHub Issues](https://github.com/loquetis/PingScope/issues).

- **Bugs:** open a bug report and include the PingScope version (About dialog), Windows version, steps to reproduce, expected and actual behavior, and any logs or screenshots.
- **Features:** open a feature request and describe the problem, the change you want, and any alternatives you considered.

Do not open a public issue for a security problem. Follow [SECURITY.md](SECURITY.md) instead.

## Development workflow

1. Fork [loquetis/PingScope](https://github.com/loquetis/PingScope) and clone your fork.
2. Create a branch from `main`.
3. Make your change.
4. Build and test (commands below).
5. Push the branch to your fork and open a pull request against `main`.

Keep pull requests focused. Describe the change, link any related issue, and note how you tested it.

## Build, run, and test

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). The desktop app targets `net8.0-windows` (WinForms) and runs on 64-bit Windows 10 or Windows 11. The core library and tests target `net8.0`, so tests can run without Windows when Windows targeting is enabled.

From the repository root:

```powershell
dotnet run --project src/PingScope.App/PingScope.App.csproj
dotnet run --project src/PingScope.App/PingScope.App.csproj -- --demo
dotnet test tests/PingScope.Core.Tests/PingScope.Core.Tests.csproj -c Release
dotnet publish src/PingScope.App/PingScope.App.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:EnableWindowsTargeting=true -o artifacts/publish
```

`--demo` fills Multi-Ping with sample data and does not send ping, DNS, traceroute, or HTTP traffic.

On Windows, `build.ps1` runs the Release tests and the publish step, then writes `artifacts/PingScope-1.0.0-win-x64.zip`.

## Coding style

Match the existing C# in this repository:

- File-scoped namespaces, nullable reference types, and implicit usings (as in the `.csproj` files).
- Keep parsing, statistics, DNS formatting, and export logic in `src/PingScope.Core` so the xUnit tests can cover it without the WinForms UI.
- Put UI code in `src/PingScope.App`.
- Add or update tests under `tests/PingScope.Core.Tests` when you change core behavior.

## Code of Conduct

This project follows the [Contributor Covenant Code of Conduct](CODE_OF_CONDUCT.md). By participating, you agree to uphold it.
