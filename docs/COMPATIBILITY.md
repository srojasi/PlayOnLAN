# Compatibility

| Host | Client | Platform | Evidence |
| --- | --- | --- | --- |
| Apollo, version unknown | Artemis on Redmi Pad SE, versions unknown | Windows 11 x64; Realtek 8852CE; NVIDIA RTX 4060 | Owner reports all 26 v0.4 physical acceptance tests passed, including Dedicated Gaming and streaming. |
| Sunshine, version unknown | Moonlight, version unknown | Unknown | Supported integration scope; not physically validated on the reference setup. |

Android reported 5 GHz on the validated reference connection. The actual channel, width and negotiated directional rates remain unknown. Results are hardware- and driver-specific and do not establish compatibility on other devices. See [wireless diagnostics](WIRELESS_DIAGNOSTICS.md).

Historical Phase 1B: the user reported that an offline attempt with commit `5610426` produced publisher `Aborted` with error field `Success`, followed by an unconfirmed cleanup (exit 1). That attempt did not establish a usable AP; its root cause is unknown. It predates the later successful physical validation above. See [investigation](PHASE1B_INVESTIGATION.md).
