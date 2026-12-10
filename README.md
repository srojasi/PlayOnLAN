# PlayOnLAN
No router. No internet. Just play.

An independent experimental Windows networking companion for [Apollo](https://github.com/ClassicOldSong/Apollo), [Artemis](https://github.com/ClassicOldSong/moonlight-android), [Sunshine](https://github.com/SunshineStream/Sunshine), and [Moonlight](https://github.com/moonlight-stream). It aims to create a dedicated local Wi-Fi connection while Windows carries the streaming traffic. It is not affiliated with these projects.

**Status:** v0.1.0 is the published, physically validated desktop MVP. The current development branch adds a native WPF desktop experience, on-demand diagnostics, a tray, and optional Gaming Mode upstream restoration. The v0.3 restoration workflow and v0.4 desktop changes are awaiting owner hardware acceptance; they are not part of the published v0.1.0 release.

```text
Streaming host -> Windows network stack -> Wi-Fi Direct Legacy GO -> client
PlayOnLAN manages connection lifecycle; it is outside the streaming path.
```

Target: Windows 11 x64 with a suitable adapter and .NET 10. The project pins SDK 10.0.405 and targets `net10.0-windows10.0.19041.0`. Build the desktop with `dotnet build src/PlayOnLAN.Desktop/PlayOnLAN.Desktop.csproj -c Release`. Launch the resulting `src/PlayOnLAN.Desktop/bin/Release/net10.0-windows10.0.19041.0/PlayOnLAN.Desktop.exe`; add `--simulate` for an isolated development session with no network changes. A normal launch makes no network changes; starting a real Gaming Mode requires an explicit confirmation.

Keep Internet Connection is the default and does not share the host's internet with a client. For Dedicated Gaming, the user can explicitly select a saved reconnection destination or disconnect and reconnect Wi-Fi manually; PlayOnLAN does not request location access. See [Gaming experience](docs/GAMING_EXPERIENCE.md) for the restoration limitations and pending hardware validation. Settings are stored per user; remembering the password is opt-in and uses Windows current-user DPAPI, with no plaintext fallback. Copying a credential may expose it to Windows clipboard history or sync. Diagnostics and host detection are read-only and on demand; unknown values are not streaming measurements. See [desktop experience and acceptance](docs/DESKTOP_EXPERIENCE.md), [security](docs/SECURITY.md), [testing](docs/TESTING.md), and [performance](docs/PERFORMANCE.md).
