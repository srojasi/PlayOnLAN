# PlayOnLAN
No router. No internet. Just play.

An independent experimental Windows networking companion for [Apollo](https://github.com/ClassicOldSong/Apollo), [Artemis](https://github.com/ClassicOldSong/moonlight-android), [Sunshine](https://github.com/SunshineStream/Sunshine), and [Moonlight](https://github.com/moonlight-stream). It aims to create a dedicated local Wi-Fi connection while Windows carries the streaming traffic. It is not affiliated with these projects.

**Status: feasibility investigation.** The console prototype compiles, but no network, streaming, restoration, performance or security claims have been validated. There is no GUI. The supplied mockup guides the eventual native WPF interface; its details are illustrative.

```text
Streaming host -> Windows network stack -> Wi-Fi Direct Legacy GO -> client
PlayOnLAN manages connection lifecycle; it is outside the streaming path.
```

Target: Windows 11 x64 with a suitable adapter and .NET 10. The project pins SDK 10.0.405 and targets `net10.0-windows10.0.19041.0`; restore uses the Microsoft Windows targeting pack from nuget.org. Build with `dotnet restore src/PlayOnLAN.Poc/PlayOnLAN.Poc.csproj --configfile NuGet.config` followed by `dotnet build src/PlayOnLAN.Poc/PlayOnLAN.Poc.csproj -c Release --no-restore`. The `help`, `validate`, and `diagnose` commands do not activate the access point. The `start` command is not approved for use and requires further review and separate permission. See [feasibility](docs/FEASIBILITY.md), [plan](docs/DEVELOPMENT_PLAN.md), [security](docs/SECURITY.md), [testing](docs/TESTING.md), and [performance](docs/PERFORMANCE.md).
