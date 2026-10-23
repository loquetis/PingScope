$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
dotnet test tests/PingScope.Core.Tests/PingScope.Core.Tests.csproj -c Release
dotnet publish src/PingScope.App/PingScope.App.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:EnableWindowsTargeting=true -o artifacts/publish
Copy-Item packaging/README.txt artifacts/publish/README.txt -Force
if (Test-Path artifacts/PingScope-1.0.0-win-x64.zip) { Remove-Item artifacts/PingScope-1.0.0-win-x64.zip }
Compress-Archive -Path artifacts/publish/PingScope.exe, artifacts/publish/README.txt -DestinationPath artifacts/PingScope-1.0.0-win-x64.zip
Write-Host "Published artifacts/publish/PingScope.exe and artifacts/PingScope-1.0.0-win-x64.zip"
