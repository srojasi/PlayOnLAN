# Testing and approval gate

**Phase 1B update:** the first offline hardware attempt failed with `Aborted / Success` and unconfirmed cleanup. Do not repeat the test until the user confirms recovery. The existing local offline kit targets the original build; it does not include the newer diagnostic instrumentation. See [the investigation and separately authorized A/B matrix](PHASE1B_INVESTIGATION.md) before creating an updated kit. Hardware status is no longer established by the earlier readiness assessment below.

The Release prototype and package-free simulation harness build with zero warnings and errors, including built-in analyzers with warnings as errors. Twenty-five managed simulations passed in 20 full runs (500 test executions, 2,000 concurrent admission rounds); five safe CLI checks passed. The harness covers publisher startup, failure, cancellation, stop confirmation and timeout, late notifications, stalled event unsubscription, pending or stalled client operations, cleanup, redaction and repeated stop. These tests simulate managed state and resources only; event delivery and actual WinRT behavior are not validated. No AP, streaming or performance test has run. Hardware readiness: READY WITH DOCUMENTED LIMITATIONS, subject to separate user authorization and manual preflight.

After approval and a successful build: launch the reviewed prototype, record publisher state/errors, intentionally reveal its temporary password locally, try SSID discovery and tablet association, then stop normally. Confirm AP removal and original connectivity; reconnect manually using the existing profile if necessary. Capture sanitized observations only. Visible SSID, association, security type, host IP, offline operation, TCP/UDP, actual band and streaming are separate facts. Offline testing and any disconnection require explicit authorization.

Future tests must cover cancellation, races, event cleanup, client loss, rollback and repeated cycles; mocked results are not real hardware validation.

## First test — ready with limitations, not yet approved

Before the separately approved test, check that the ASUS USB adapter is physically disconnected and that the tablet is available. Record the existing Windows Wi-Fi profile name through the Windows UI without exporting credentials. Record whether the machine was initially offline. Keep these instructions open locally if connectivity drops.

After separate approval for AP operation and Wi-Fi disconnection: use Windows Settings > Network & internet > Wi-Fi to disconnect the existing Wi-Fi deliberately. From an interactive PowerShell window, run the command below. The session is limited to five minutes; startup completion, stop invocation, stop confirmation and each event unsubscription have separate ten-second shutdown waits. These waits cannot guarantee OS cleanup. A pending connection is not assumed canceled. Watch publisher status: `Started` is an advertisement event, not proof of client access; `Aborted` signals failure. Type `reveal` only in the local console, then connect the tablet to `PlayOnLAN` using that password. Do not record the password or use a PowerShell transcript. Record visibility, authentication, client IP, security and band separately; if the tablet does not expose a value, record Unknown. On Windows, a local endpoint is displayed only when the API reports one; `ipconfig` in a separate PowerShell window can show interfaces but does not by itself identify the dedicated interface. Do not copy an arbitrary address.

Before the test, open Windows Settings > Network & internet > Mobile hotspot and confirm it is off; do not change another person's active hotspot. On the tablet, inspect connected-network details for the actual security type and frequency/channel if Android exposes them; otherwise record Unknown. Abort for unexpected Wi-Fi disruption, a failed or aborted publisher, an open security mode, unconfirmed stop, inability to reconnect, or unclear instructions. Type `stop` or press Ctrl+C, including during startup; repeated Ctrl+C requests graceful shutdown. A recovery-required message or nonzero exit is not a confirmed stop. Capture only sanitized state, error type, connection outcome and timing; omit passwords, device identifiers and unrelated IPs. This procedure works without Codex or internet.

Run the safe simulations with `dotnet run --project tests/PlayOnLAN.Poc.Simulations -c Release --no-restore`; no external packages or radio operations are involved. This is not evidence of hardware viability.

Command from the repository root, **only after explicit authorization is given**:

```powershell
.\src\PlayOnLAN.Poc\bin\Release\net10.0-windows10.0.19041.0\PlayOnLAN.Poc.exe start
```

The absolute executable path is `C:\Users\Santiago\source\repos\PlayOnLAN\src\PlayOnLAN.Poc\bin\Release\net10.0-windows10.0.19041.0\PlayOnLAN.Poc.exe`. In PowerShell, `Set-Location 'C:\Users\Santiago\source\repos\PlayOnLAN'` first makes the relative command above work.

Manual recovery: request stop and wait for the outcome. Normal exit with a Stopped publisher event is evidence of managed cleanup, not proof that the OS restored prior Wi-Fi. If recovery is required or exit fails, note the error; closing the process is a last resort and does not guarantee cleanup. In Windows Settings > Network & internet > Wi-Fi, reconnect to the previously recorded existing profile and verify internet access. If initially offline, remain offline. Do not modify unrelated adapters, firewall, profiles or hotspot. If restoration fails, stop testing and troubleshoot with the user. Forced termination, abrupt termination and power loss cannot guarantee cleanup.
