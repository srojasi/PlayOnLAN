# Development plan

## Phase 0

- [x] Inspect repository, runtimes and read-only WLAN capabilities.
- [x] Review official Windows desktop sample and API documentation; record uncertainties.
- [x] Install and verify authorized official .NET SDK 10.0.405 and restore its Microsoft Windows targeting reference.

## Phase 1

- [x] Compile the preliminary console prototype in Release with built-in analyzers and warnings as errors; exercise safe commands.
- [ ] Complete lifecycle review and meaningful simulated tests: verify listener timing, callback races, cancellation, stop confirmation and cleanup against the actual WinRT projection before any radio test.
- [x] Exercise connection-slot concurrency, stalled operations, redaction and late disposal with a package-free simulation harness; these tests do not cover the full publisher lifecycle.
- [ ] Request explicit approval for a scoped AP start/stop test, explaining possible disruption and recovery.
- [ ] Record real publisher status, tablet authentication and clean shutdown.

Gate 1 requires visible AP, authentication, stop and recovery. Next independently verify offline single-adapter TCP/UDP (Gate 2), actual band/channel (Gate 3), and sustained Apollo/Artemis streaming (Gate 4). Only after Gate 4 proceed to profile automation, performance baseline and WPF. Security/reliability hardening, secondary ecosystem testing and release follow. Mocked results do not establish hardware compatibility.

The approved [design package](design/DESIGN_SYSTEM.md) includes both mode screenshots and an HTML reference. Preserve its topology, hierarchy and visual identity in native WPF after Gate 4; compare separately captured application screenshots at multiple DPI scales and assess keyboard accessibility and measured CPU, memory and GPU use. Do not treat its simulated values as real status.
