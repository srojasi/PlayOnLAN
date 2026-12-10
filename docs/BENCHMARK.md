# Reproducible physical benchmark kit

The owner accepts the current v0.2.0 gaming result and has deferred further optimization and comparative benchmarks. This procedure is retained as an optional future reference; it is not a release requirement.

Only the owner runs this procedure. Record source commit, build, Windows version, NIC and driver, GPU/driver, tablet/OS, router model/firmware, locations, distance, obstacles, power source, ambient traffic and time. Keep the game, scene, resolution, frame pacing, encoding settings, decoder and distance fixed. Record uncertainty and rejected or failed runs; do not silently discard outliers. Preserve the initial network state and make only owner-approved changes. Restore that state after each comparison.

Compare A: normal router-based streaming; B: Windows Mobile Hotspot with upstream; C: PlayOnLAN with upstream; D: PlayOnLAN offline without upstream. For each, run 1080p60 HEVC at 10, 20, 30 and 40 Mbps; include 50 Mbps only if the preceding level is stable. Repeat the same rates with H.264. Test 1920x1200 at supported sustainable refresh and bitrate, and higher refresh only when both devices actually support it. Record negotiated or reported settings, not merely requested settings.

For a manageable first pass, choose a fixed representative scene, warm up consistently, run each cell for the same duration (suggest 5 minutes), repeat at least three times, and rotate or randomize scenario order to limit temperature and congestion bias. Run a separate longer session (suggest 30-60 minutes) for promising settings. Do not infer a safe optimum from one snapshot. Track game and scene changes, thermal or bitrate adaptation and anomalous runs. Use the CSV template for individual runs; analyze distributions across repetitions before recommending a setting.

For comparable subsets, add near and increased measured distance, Bluetooth controller enabled and disabled, upstream connected and disconnected where applicable, desktop visible and minimized, and repeated disconnect/reconnect plus active-client shutdown. Record AP appearance/disappearance and recovery, actual client-side band/channel when available, upstream state and any failures. Do not disconnect an owner network without separate approval. The validated reference hardware is not a universal result.

To inventory candidate physical WLAN adapters and their driver versions without changing them, optionally run `.\scripts\Get-PhysicalWirelessInventory.ps1`. The result is an inventory, not proof of which radio hosts the GO; record unknown if the owner cannot independently establish the association.

## Resource measurement

Start an owner-approved session manually. Select its process ID explicitly; a normal user PowerShell instance is sufficient when counters are readable:

```powershell
Get-Process PlayOnLAN.Desktop | Select-Object Id,StartTime,Path
.\scripts\Measure-PlayOnLAN.ps1 -ProcessId <PID> -DurationSeconds 300 -IntervalSeconds 5 -IncludeGpu -CsvPath .\resource-run.csv
```

Repeat separately with the window visible and minimized. `CpuPercentTotalCapacity` is delta CPU time / elapsed time / active system logical processors * 100; the count comes from [GetActiveProcessorCount(ALL_PROCESSOR_GROUPS)](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-getactiveprocessorcount). `WorkingSetBytes` is total resident memory, `PrivateWorkingSetBytes` comes from the per-PID WMI performance class if available, and `PrivateCommittedBytes` is process private bytes. These are different quantities. GPU is the busiest reported process engine, not total GPU time; missing counters remain unavailable. WMI/GPU access and sampling overhead depend on Windows and permissions. Summaries use arithmetic average, median, nearest-rank P95 and maximum. Samples are scheduled by monotonic deadlines; missed slots are skipped and recorded instead of causing catch-up bursts. CSV uses invariant decimal notation and includes `SamplingLatenessSeconds`, `PrivateCounterSeconds`, `GpuCounterSeconds`, and `SkippedIntervals`. Provider calls may overrun the duration; their execution time is recorded when they return. Do not force GC or working-set trimming. Compare idle and gaming runs over representative duration; targets (CPU <=0.1%, private working set <=50 MB, private committed <=100 MB, effectively zero minimized GPU) are goals, not guarantees. The accepted latest run reported 0.045% average CPU, 59.27 MiB average private working set and 119.22 MiB average private committed memory; memory targets remain unmet but are not release blockers.

Optional local ICMP test only after owner approval, using actual current session IPv4 addresses from Network Details. This sends bounded traffic and may perturb a benchmark:

```powershell
.\scripts\Test-SessionQuality.ps1 -SessionLocalAddress <local-IPv4> -SessionPeerAddress <peer-IPv4> -ConfirmSessionPeer -Count 10 -IntervalSeconds 2 -CsvPath .\probe-run.csv
```

Run separately from the baseline. A client can block ICMP; timeout is not proof of bad Wi-Fi, video loss or disconnect. The tool reports RTT and absolute differences between successive successful RTTs, not one-way or input-to-display latency. Ctrl+C cancels after the current bounded probe. IPv6-only sessions are unsupported.

Record Artemis-reported network latency, variation, decoded/displayed FPS, bitrate, codec, frame drops and resolution separately from PlayOnLAN CPU, memory, handles, threads and GPU. Metrics come from Artemis, not PlayOnLAN. Record client reported frequency and channel separately from the app. Do not infer negotiated link rate from streaming bitrate, or video drops from ICMP probe loss.
