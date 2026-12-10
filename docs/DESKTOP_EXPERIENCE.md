# Desktop experience: development status

This branch builds on PR #8. The v0.1.0 MVP passed the owner's earlier hardware tests, but the v0.3 Dedicated Gaming restoration and v0.4 desktop experience have not yet been physically validated. They are not published releases.

The native WPF Home, Settings and Diagnostics views use the supplied PlayOnLAN mark and multi-resolution icon. A normal launch does not start networking. The intentional real Start action confirms the selected policy; `--simulate` uses simulated networking and does not read or write the user's saved configuration. Both policies use the same session engine. Diagnostics and Apollo/Sunshine detection are explicitly refreshed and do not establish host readiness or streaming activity.

Settings are stored under `%LOCALAPPDATA%\PlayOnLAN`. Remembering a password is opt-in: the password is separately protected by Windows DPAPI for the current account, and protection failures never fall back to plaintext. Forget removes the protected file. If Windows cannot unlock a saved password, the app requires an explicit replace or forget decision. Copy is intentional and Windows clipboard history or sync may retain copied information. Settings use atomic replacement, and window placement is clamped to the primary work area so the window remains reachable after a display is removed. This conservative placement may move a previously positioned window from a secondary monitor.

The tray can show the window, start or stop using the same consent and session lifecycle, and stop and exit. Closing an active session asks by default; the user can choose hide or stop-and-exit. Minimize-to-tray is optional. If cleanup or restoration cannot be confirmed, recovery remains visible and the user should inspect the access point and reconnect the intended Wi-Fi network in Windows Settings. Forced termination cannot perform cleanup. Dedicated restoration is best effort and retains the owner-accepted Native Wi-Fi race described in [Gaming experience](GAMING_EXPERIENCE.md).

The supplied original screenshots remain the primary design direction. The WPF implementation uses a fixed action/footer to remain accessible on shorter windows, and separates password persistence and advanced settings from the Home view. WPF simulation renders for Normal, Waiting, Connected, Recovery, Settings and Diagnostics were inspected during development; actual title-bar and tray-menu appearance and target-DPI rendering still require owner review.

The default window is 590 × 780 DIP and the normal minimum is 520 × 750 DIP. When the current monitor's working area is smaller, the minimum adapts and Home can scroll while the header, action and navigation remain available. Each page has its own scroll position. Simulated WPF layout checks cover 100%, 125% and 150% DPI at both sizes; physical multi-monitor and accessibility-scale verification remains part of owner acceptance.

Wi-Fi QR is deferred: there is no approved encoder dependency. A possible future option is the QRCoder NuGet library after owner approval, dependency/license review, Wi-Fi payload escaping tests and physical scanning verification. No credential is sent to an external service.

## Consolidated owner acceptance (v0.3 and v0.4)

Perform real network steps only when ready; these are pending tests, not results from development.

1. Launch normally and confirm no AP or upstream change occurs before consent. Check window/icon, keyboard navigation, contrast, resize and 100%, 125% and 150% DPI. Run `--simulate`; verify its clear label, Home/Settings/Diagnostics navigation, tray hide/show and exit.
2. With Keep Internet Connection selected, start with chosen SSID and password. Verify credential and policy locking, reveal/copy and host IP when observed. Connect the tablet, stream through Apollo/Artemis, disconnect and reconnect the tablet, then stop with an active client. Verify the AP disappears and upstream was not intentionally disconnected. Repeat a session and verify reconnection.
3. With upstream connected, explicitly select experimental Dedicated Gaming. Verify upstream disconnection, tablet authentication and streaming, then stop and verify AP shutdown and best-effort restoration of the original profile. Repeat with upstream already offline. Confirm no unwanted connection is created.
4. During Dedicated Gaming, select a different upstream network manually where feasible; check observed changes are not intentionally replaced. Test unavailable original Wi-Fi and confirm Recovery Required and manual recovery guidance. The accepted observation/request race prevents an atomic guarantee.
5. Verify settings survive a normal relaunch, password remains masked on launch and after stop, remember-password opt-in works for the same Windows account, and Forget removes it. Verify an unselected remember option does not save the password. Review clipboard history/sync policy before copying.
6. During an active session, test close Ask, hide/show, configured hide, configured stop-and-exit, minimize-to-tray and tray Exit. Confirm exit waits for shutdown/restoration and recovery is shown when uncertain. Refresh diagnostics and host detection; check observed values, unknowns and advisory wording. Review icon and layouts at all target DPI settings.

No QR scan is required for this version because QR is deferred.
