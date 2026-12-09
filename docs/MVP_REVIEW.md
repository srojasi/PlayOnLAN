# MVP review notes

## Review scope and findings

The desktop and CLI share `SessionEngine`, `PublisherCoordinator` and `ConnectionSlot`. The Windows adapter supplies WinRT operations. Credentials are validated in memory; the desktop retains them between sessions and the CLI retains its existing explicit reveal command. No new package, service, packet inspection or persistent credential storage was added.

The review identified a stale-client defect: the prior connection slot retained a disconnected device, left the desktop showing its endpoint, and rejected subsequent client requests. The current change subscribes to the WinRT device connection status, clears the observation, and releases the slot with bounded shutdown cleanup. Admission remains limited to one tracked client. The owner confirms successful disconnect, reconnect, and streaming restoration on the reference hardware. Requests arriving while the previous resource is still being disposed are rejected; the owner report does not establish whether Windows retries that specific timing case.

The UI shows an active network only after the publisher reports Started. The client count reflects the one tracked device, not an independent census of all associated stations. Host IP is taken from the local endpoint of that client; it is unknown before a usable IP endpoint is reported. Wi-Fi band and streaming host remain unknown in the application; Android independently reported 5 GHz for the reference test. The publisher being active does not by itself prove usable networking.

Startup or cleanup that cannot be confirmed remains recovery-required. Late native operations and adapter-specific behavior remain subject to uncertainty; the specific request-during-cleanup timing is not established by the owner report or simulations. Passwords remain in managed memory while needed, including between desktop sessions, but are not written by the application to disk or diagnostic logs. The desktop retains a short random development default; the owner can change it before starting.

The owner reports that the desktop MVP passed all 11 physical acceptance tests on reference hardware, covering configurable credentials, offline AP startup, tablet authentication, accurate status cards, Apollo/Artemis streaming, tablet disconnect and reconnect, streaming restoration, active-client shutdown, SSID disappearance and return to Normal Mode, a second session, and reconnection without re-entering credentials. Android reported the connection used 5 GHz. The latest observed 2 ms average network latency, 1 ms reported latency variance and 0% network-dropped frames are an owner-reported snapshot, not measurements by PlayOnLAN or a sustained benchmark.

## Verification

- Release builds for desktop and CLI with warnings treated as errors.
- Package-free lifecycle simulations cover credentials, startup, abort, cleanup, reconnect and presentation.
- A no-window WPF simulation checks credential locking, reveal/hide and two repeated sessions with simulation mode selected.
- The owner reports all 11 physical acceptance tests passed on reference hardware; the specific request-during-cleanup case remains unverified.
- No AP, adapter, profile, firewall, or streaming software was changed during this consolidation review.

## Proposed commits

1. `feat: share Wi-Fi Direct sessions with desktop controls` - the complete intertwined implementation and its tests: `src/PlayOnLAN.Core/`, `src/PlayOnLAN.Windows/`, `src/PlayOnLAN.Desktop/`, changes under `src/PlayOnLAN.Poc/`, and both simulation projects under `tests/`. The current uncommitted changes cross these files and include lifecycle, credentials, desktop controls, reconnection and presentation; splitting them further requires carefully staging and verifying individual hunks so each commit builds and preserves the existing work.
2. `docs: record desktop validation and review limitations` - `docs/DEVELOPMENT_PLAN.md`, `docs/AUTONOMOUS_SPRINT_STATUS.md`, and `docs/MVP_REVIEW.md`.

These are the requested commit boundaries for the consolidation milestone.
