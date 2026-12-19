<p align="center"><img src="src/PlayOnLAN.Desktop/Assets/playonlan-mark.svg" width="96" alt="PlayOnLAN logo"></p>

# PlayOnLAN

**No router. No internet. Just play.**

PlayOnLAN is a native Windows companion for local game streaming. It creates a dedicated Wi-Fi Direct network so a compatible client can connect directly to the host without a router or an upstream internet connection. Windows carries the streaming traffic; PlayOnLAN manages the network session and does not proxy game packets.

The desktop supports configurable credentials, a Wi-Fi connection QR code, on-demand diagnostics, a system tray and optional upstream Wi-Fi restoration. PlayOnLAN is independent of its supported streaming projects.

> **Release status:** v0.4.1, including the physically validated manual-reconnection option, is being prepared for release. It is not yet published. [GitHub Releases](https://github.com/srojasi/PlayOnLAN/releases) contains the current public prerelease, v0.1.0; the v0.4 features described here are on the development branch until the owner publishes them.

## Requirements and compatibility

- Windows 11 x64 and a Wi-Fi adapter and driver that support Wi-Fi Direct Legacy group-owner operation. Driver and concurrent-connection behavior vary.
- A streaming host such as [Apollo](https://github.com/ClassicOldSong/Apollo) or [Sunshine](https://github.com/SunshineStream/Sunshine), and a compatible client such as [Artemis](https://github.com/ClassicOldSong/moonlight-android) or [Moonlight](https://github.com/moonlight-stream). Install and configure these separately; PlayOnLAN does not start or configure them.
- The owner validated Apollo and Artemis on Windows 11, a Realtek 8852CE adapter and a Redmi Pad SE. Sunshine and Moonlight are compatible in scope but have not been physically validated on this reference setup.

## Installation and first session

When v0.4.1 is published, download its Windows x64 portable build from [GitHub Releases](https://github.com/srojasi/PlayOnLAN/releases), follow the release's installation instructions and launch `PlayOnLAN.Desktop.exe`. A normal launch does not start a network. Builds from source require the .NET 10 SDK specified in `global.json`:

```powershell
dotnet build src/PlayOnLAN.Desktop/PlayOnLAN.Desktop.csproj -c Release
& .\src\PlayOnLAN.Desktop\bin\Release\net10.0-windows10.0.19041.0\PlayOnLAN.Desktop.exe
```

1. Choose a network name and password. The SSID must be 1–32 UTF-8 bytes; the password must be 8–63 printable ASCII characters.
2. Select **Start Gaming Mode** and confirm the real network start. The default **Keep Internet Connection** policy preserves the host's upstream connection; it does not share internet access with the client.
3. Once the network is active, use the QR button beside the password to show a Wi-Fi connection code, or enter the displayed network name and password manually on the client. Anyone who can scan the QR can join; close it when finished.
4. Connect through your streaming client and start a game. Select **Stop Gaming Mode** when finished.

To disconnect upstream Wi-Fi during play, explicitly select **Dedicated Gaming** in Advanced Network Settings. Load saved reconnection profiles and select the desired physical adapter and profile. The selected profile is your intended destination after play; PlayOnLAN does not infer the current profile from the SSID. Alternatively, explicitly select **Do not reconnect automatically**: after you confirm, PlayOnLAN can disconnect an unambiguous physical WLAN interface, and you must reconnect Wi-Fi in Windows yourself, including if startup is cancelled or fails. Without either selection, disconnect and reconnect Wi-Fi yourself. A selected destination and the manual-reconnection choice are not persisted between application launches. If the adapter is already offline, PlayOnLAN makes no upstream change.

## Privacy and recovery

PlayOnLAN does not require or request Windows location permission, collect geographic location or nearby Wi-Fi BSSIDs, perform telemetry, or transmit its own diagnostic data externally. Its optional Wi-Fi password storage uses Windows current-user DPAPI; password persistence is opt-in and has no plaintext fallback. The network name and other settings are stored per user. Copying a password can expose it to Windows clipboard history or sync.

Dedicated Gaming checks the selected adapter and saved profile and observes Windows connection notifications. It avoids overriding observed user-initiated changes on a best-effort basis. Windows does not provide an atomic compare-and-connect operation, so a small race remains between the final observation and a native request; the owner has accepted this limitation. If the app reports **Recovery Required**, the network does not disappear, or the selected Wi-Fi cannot reconnect, stop and inspect the connection in Windows Settings and reconnect the intended network manually. An unexpected termination cannot guarantee automatic cleanup or restoration.

## Limitations and observations

- Wi-Fi Direct support and simultaneous upstream connectivity depend on Windows, the adapter and its driver. PlayOnLAN does not force a band, channel or channel width.
- The diagnostics view reports unavailable GO radio characteristics as unknown. A link rate is not measured throughput or streaming bitrate. Host process detection does not establish streaming readiness.
- The owner's 26/26 acceptance results include offline streaming, reconnection, QR authentication and a 20-minute gaming session. Android reported 5 GHz. An observed streaming snapshot showed 2 ms average network latency, 1 ms reported variance and 0% network-dropped frames. These are reference-hardware observations, not controlled benchmarks or guarantees.
- In a separate observed gaming resource sample, average CPU was 0.045% of total logical processor capacity, private working set was 59.27 MiB and private committed memory was 119.22 MiB. The preferred memory targets remain unmet; these results are not a comparative benchmark.

For connection issues, check the adapter's Wi-Fi Direct support, the host and client configuration, and the Windows network state; try the manual fallback or **Keep Internet Connection**. See [troubleshooting](docs/TROUBLESHOOTING.md), [desktop and validation details](docs/DESKTOP_EXPERIENCE.md), [Gaming Mode and restoration](docs/GAMING_EXPERIENCE.md), and [wireless diagnostics](docs/WIRELESS_DIAGNOSTICS.md).

## Roadmap

The next release step is owner integration and review of a portable build from the final main commit. Future work may address broader hardware compatibility, memory efficiency, additional controlled measurements and packaging; priorities and timing are not commitments. See the [development plan](docs/DEVELOPMENT_PLAN.md).

PlayOnLAN's own license has not yet been selected by the owner. Third-party license terms, including QRCoder's MIT notice, are in [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt).
