# Performance

Targets, not measurements: background machine CPU <=0.1%; private working set preferably <=50 MB; private commit preferably <=100 MB; effectively zero hidden UI GPU activity; cold start preferably <=1 s; one process; no runtime telemetry, stable-session periodic disk writes or application packet processing.

Nothing has been benchmarked. Record Windows build, hardware, runtime, Release configuration, method and sampling duration without debugger. Compare baseline, normal, active AP, active streaming and tray: cold/warm startup, CPU, private working set and commit, GPU engine/memory, disk activity, handles, threads and repeated-cycle memory growth. Separate OS network overhead. Avoid demanding tests while gaming without permission. All budgets and WPF overhead remain unresolved.
