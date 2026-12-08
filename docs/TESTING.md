# Testing and approval gate

The Release prototype and package-free simulation harness build with zero warnings and errors, including built-in analyzers with warnings as errors. Nine connection-slot simulations passed, including stalled operation, late completion, failure redaction, cancellation, blocking disposal and 100 rounds of concurrent admission; ten full runs passed (1,000 concurrent rounds). Five safe CLI checks passed. These tests simulate managed connection ownership only: they do not cover publisher startup, cancellation, unexpected failure or stop-confirmation timeout, event unsubscription, or a real Windows or client lifecycle. No AP, streaming or performance test has run. Hardware readiness: NOT READY until the missing lifecycle simulations and outstanding shutdown/event review are complete.

After approval and a successful build: launch the reviewed prototype, record publisher state/errors, intentionally reveal its temporary password locally, try SSID discovery and tablet association, then stop normally. Confirm AP removal and original connectivity; reconnect manually using the existing profile if necessary. Capture sanitized observations only. Visible SSID, association, security type, host IP, offline operation, TCP/UDP, actual band and streaming are separate facts. Offline testing and any disconnection require explicit authorization.

Future tests must cover cancellation, races, event cleanup, client loss, rollback and repeated cycles; mocked results are not real hardware validation.

## Proposed first test — not yet approved or ready

Before asking for authorization, complete the Release source review, simulate lifecycle behavior, and resolve the security-mode and Mobile Hotspot preflight questions. Do not use the current prototype for a radio test. Check that the ASUS USB adapter is physically disconnected and that the tablet is available. Record the existing Windows Wi-Fi profile name through the Windows UI without exporting credentials. Record whether the machine was initially offline. Establish a way to read these recovery instructions locally if connectivity drops.

After separate approval for AP operation and, if required, Wi-Fi disconnection: use Windows Settings to disconnect the current Wi-Fi deliberately, then launch the reviewed Release executable with `start` from an interactive console. The prototype has a five-minute session timeout and separate ten-second waits for the publisher stop call and confirmation; they are not guarantees of OS cleanup. A pending connection is not assumed canceled. Observe actual publisher status, type `reveal` only to the local console, and use the tablet to look for the SSID and attempt authentication. Do not record the password or save terminal output. Type `stop` or press Ctrl+C to request shutdown, then confirm the network disappears. Record association, security type, endpoints and failures as distinct observations.

Before the test, open Windows Settings > Network & internet > Mobile hotspot and confirm it is off; do not change another person's active hotspot. On the tablet, inspect available Wi-Fi details for the actual security type and band/channel if Android exposes them; otherwise record Unknown. Abort for unexpected Wi-Fi disruption, a failed or aborted publisher, unconfirmed stop, inability to reconnect, or unclear instructions. Keep a local copy of this document for use without Codex or internet.

Run the safe simulations with `dotnet run --project tests/PlayOnLAN.Poc.Simulations -c Release --no-restore`; no external packages or radio operations are involved. This is not evidence of hardware viability.

Proposed command from the repository root, **only after remaining blockers are resolved and explicit authorization is given**:

```powershell
.\src\PlayOnLAN.Poc\bin\Release\net10.0-windows10.0.19041.0\PlayOnLAN.Poc.exe start
```

Manual recovery: stop the prototype normally; if it fails to exit, note the error and close the process as a last resort, without claiming this guarantees cleanup. In Windows Settings > Network & internet > Wi-Fi, reconnect to the previously recorded existing profile and confirm the prior connection works. If initially offline, remain offline. Do not modify unrelated adapters, firewall, profiles or hotspot. If restoration fails, stop testing and troubleshoot with the user; abrupt termination or power loss may leave the outcome uncertain.
