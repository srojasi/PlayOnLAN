# PlayOnLAN v0.4.1 - release notes

**Status:** Prepared for owner review. This version has not been published. These notes cover changes since the public v0.1.0 prerelease; v0.2.0 and v0.3.0 were internal milestones, and v0.4.0 was prepared but not published.

## What's new

- **Desktop experience:** A redesigned native WPF Home, Settings and Diagnostics experience with the PlayOnLAN mark, Windows application icon, compact layout and dark scrollbars.
- **Windows integration:** Session-aware tray controls, configurable close and minimize behavior, and settings that restore the desktop experience between launches.
- **Gaming Mode:** Keep Internet Connection preserves the host's upstream connection. Optional Dedicated Gaming can disconnect the chosen physical WLAN interface and reconnect to an explicitly selected saved profile after the session. A separate explicit choice allows automatic disconnection without automatic reconnection, subject to an unambiguous physical adapter and confirmation. Manual disconnection and reconnection remain available. The owner has physically validated the manual-reconnection choice.
- **Wi-Fi QR:** An on-demand, in-memory Wi-Fi QR code makes connecting a client easier. The code contains the session password; share it only with trusted people. Manual password reveal and copying remain available.
- **Protected configuration:** Choose the network name and password. Remembering the password is opt-in and uses Windows current-user DPAPI without a plaintext fallback. Settings and the selected reconnection destination have different lifetimes: the destination is kept only in memory.
- **Wireless diagnostics:** On-demand session endpoints, interface observations and WLAN capability information are separated from unavailable GO radio metrics. Unknown values stay unknown; nominal link speed is not measured throughput.
- **Streaming host detection:** Lightweight, read-only Apollo and Sunshine observations help identify supported host processes. A detected process does not prove host readiness or active streaming. PlayOnLAN does not start or configure third-party hosts.
- **Resource efficiency:** Event-driven session handling and on-demand diagnostics avoid continuous monitoring and a background service. No comparative performance improvement is claimed.
- **Privacy and reliability:** PlayOnLAN does not request location permission, scan nearby Wi-Fi, collect BSSIDs, perform telemetry or send its own diagnostics externally. Bounded session transitions, cleanup, notification checks and conservative recovery handling support repeated sessions and client reconnection.

## Owner-reported physical validation

All **26 of 26** acceptance tests passed on the reference system: Windows 11 x64, Realtek 8852CE Wi-Fi 6E, NVIDIA RTX 4060, Redmi Pad SE, Apollo and Artemis. The owner confirmed QR authentication with ASCII punctuation and Unicode SSIDs, offline streaming, a 20-minute gaming session, disconnect and reconnect, repeated sessions, protected settings, tray behavior, Apollo detection, Keep Internet Connection, and Dedicated Gaming disconnection and selected-profile restoration with location services disabled. Observed user-initiated network changes were preserved. The owner also reports physical acceptance of the optional manual-reconnection fix after PR #10. Android reported 5 GHz.

One observed streaming snapshot showed 2 ms average network latency, 1 ms reported variance and 0% network-dropped frames. A separate gaming resource sample reported 0.045% average CPU of total system capacity, 59.27 MiB average private working set and 119.22 MiB average private committed memory. These are observations, not controlled benchmarks or guarantees. The preferred memory targets remain unmet; the owner deferred further optimization.

## Known limitations

- Hardware and driver support for Wi-Fi Direct Legacy and concurrent connections varies. The actual GO frequency, channel, width and directional link characteristics can remain unknown; PlayOnLAN does not force radio settings.
- The selected saved profile is the user's intended reconnection destination, not an inferred original profile. Windows has no atomic compare-and-connect operation. The owner accepts the remaining Native Wi-Fi race; user changes are protected on a best-effort basis. If cleanup or reconnection fails, use Windows Settings to inspect and recover the network manually. Unexpected termination cannot guarantee automatic recovery.
- Client internet sharing is not provided. Apollo/Artemis were validated on the reference setup; Sunshine/Moonlight are in compatibility scope but have not been physically validated there. Host detection does not establish readiness.
- The QR uses the WPA token based on the documented WPA2-Personal legacy assumption; Windows Legacy settings do not report the active security type for runtime verification.
- PlayOnLAN's own license is awaiting the owner's decision. The QRCoder MIT notice is included in [THIRD_PARTY_NOTICES.txt](../THIRD_PARTY_NOTICES.txt).

The owner will review and publish the release separately after integration and packaging from the final main commit.
