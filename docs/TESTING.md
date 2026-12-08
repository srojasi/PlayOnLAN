# Testing and approval gate

The Release prototype builds with zero warnings and errors, including built-in analyzers with warnings as errors. Safe help, validation and diagnostics were run; default, validation and invalid-command behavior passed a simple command-line smoke check. No simulated lifecycle, AP, client, streaming or performance test has run. Before a hardware test, review source and dependency inventory, confirm local access and current Wi-Fi profile, prepare recovery instructions, and obtain explicit approval to start and stop the AP including potential Wi-Fi disruption. Check Mobile Hotspot manually without changing it. Do not automatically disconnect Wi-Fi. Ensure the tablet and single adapter are available.

After approval and a successful build: launch the reviewed prototype, record publisher state/errors, intentionally reveal its temporary password locally, try SSID discovery and tablet association, then stop normally. Confirm AP removal and original connectivity; reconnect manually using the existing profile if necessary. Capture sanitized observations only. Visible SSID, association, security type, host IP, offline operation, TCP/UDP, actual band and streaming are separate facts. Offline testing and any disconnection require explicit authorization.

Future tests must cover cancellation, races, event cleanup, client loss, rollback and repeated cycles; mocked results are not real hardware validation.

## Proposed first test — not yet approved or ready

Before asking for authorization, complete the Release source review, simulate lifecycle behavior, and resolve the security-mode and Mobile Hotspot preflight questions. Do not use the current prototype for a radio test. Check that the ASUS USB adapter is physically disconnected and that the tablet is available. Record the existing Windows Wi-Fi profile name through the Windows UI without exporting credentials. Record whether the machine was initially offline. Establish a way to read these recovery instructions locally if connectivity drops.

After separate approval for AP operation and, if required, Wi-Fi disconnection: use Windows Settings to disconnect the current Wi-Fi deliberately, then launch the reviewed Release executable with `start` from an interactive console. The prototype contains a five-minute session timeout, 15-second client request cancellation and a 10-second stop-confirmation wait; these are untested and do not guarantee OS cleanup. Observe actual publisher status, type `reveal` only to the local console, and use the tablet to look for the SSID and attempt authentication. Do not record the password or save terminal output. Type `stop` or press Ctrl+C to request shutdown, then confirm the network disappears. Record association, security type, endpoints and failures as distinct observations.

Proposed command from the repository root, **only after remaining blockers are resolved and explicit authorization is given**:

```powershell
.\src\PlayOnLAN.Poc\bin\Release\net10.0-windows10.0.19041.0\PlayOnLAN.Poc.exe start
```

Manual recovery: stop the prototype normally; if it fails to exit, note the error and close the process as a last resort, without claiming this guarantees cleanup. In Windows Settings > Network & internet > Wi-Fi, reconnect to the previously recorded existing profile and confirm the prior connection works. If initially offline, remain offline. Do not modify unrelated adapters, firewall, profiles or hotspot. If restoration fails, stop testing and troubleshoot with the user; abrupt termination or power loss may leave the outcome uncertain.
