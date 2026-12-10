# Development plan

## Phase 0

- [x] Inspect repository, runtimes and read-only WLAN capabilities.
- [x] Review official Windows desktop sample and API documentation; record uncertainties.
- [x] Install and verify authorized official .NET SDK 10.0.405 and restore its Microsoft Windows targeting reference.

## Phase 1

- [x] Compile the preliminary console prototype in Release with built-in analyzers and warnings as errors; exercise safe commands.
- [x] Exercise managed publisher startup, failure, cancellation, callback ordering and bounded stop behavior in simulations; WinRT and driver behavior remain for physical validation.
- [x] Exercise connection-slot concurrency, stalled operations, redaction and late disposal with a package-free simulation harness; these tests do not cover the full publisher lifecycle.
- [x] Owner approved and performed scoped physical validation separately from development.
- [x] Owner reported real publisher startup, tablet authentication and clean shutdown on the reference hardware.

## Owner-accepted v0.2.0 gaming result

The owner accepts the current implementation and reports functional real gaming connectivity. In the latest run (57 samples over 301.22 seconds), average CPU was 0.045% of total system capacity, average private working set was 59.27 MiB, and average private committed memory was 119.22 MiB. Memory remains above the preferred 50 MiB and 100 MiB targets. Further optimization and comparative benchmarks are deferred by the owner and are not release blockers. The remaining GO-specific radio information limitations are recorded in [memory and GO research](MEMORY_AND_GO_RESEARCH.md) and [wireless diagnostics](WIRELESS_DIAGNOSTICS.md).

## Owner-reported desktop MVP validation

The owner reports all 11 physical acceptance tests passed on reference hardware: configurable credentials, offline AP startup, tablet authentication, accurate status cards, Apollo/Artemis streaming, tablet disconnect and reconnect, streaming restoration, active-client shutdown, SSID disappearance and return to Normal Mode, a second session, and reconnecting without entering credentials again. Android reported a 5 GHz connection. The latest reported streaming snapshot was 2 ms average network latency, 1 ms latency variance, and 0% network-dropped frames.

The owner subsequently reports all 26 v0.4 physical acceptance tests passed, including QR authentication, a 20-minute gaming session, protected settings, tray behavior, Apollo detection and selected-profile restoration with location services disabled. See [desktop acceptance](DESKTOP_EXPERIENCE.md) and the [v0.4.0 release notes draft](RELEASE_NOTES_v0.4.0.md).

These reports establish the listed observed outcomes on the reference setup. They do not identify the channel, establish separate TCP/UDP results, or measure sustained performance. No new physical testing was performed during documentation consolidation.

The original gates called for visible AP, authentication, stop and recovery (Gate 1), independent offline single-adapter TCP/UDP verification (Gate 2), actual band and channel (Gate 3), and sustained Apollo/Artemis streaming (Gate 4). The owner-reported tests provide evidence for the listed observations and an extended gaming session; separate TCP/UDP tests, channel details and controlled performance comparisons remain unreported. Broader hardware and secondary ecosystem testing remain separate. Mocked results do not establish hardware compatibility.

The approved [design package](design/DESIGN_SYSTEM.md) includes both mode screenshots and an HTML reference. Preserve its topology, hierarchy and visual identity in native WPF after Gate 4; compare separately captured application screenshots at multiple DPI scales and assess keyboard accessibility and measured CPU, memory and GPU use. Do not treat its simulated values as real status.
