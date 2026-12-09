# Compatibility

| Host | Client | Platform | Evidence |
| --- | --- | --- | --- |
| Apollo, version unknown | Artemis on Redmi Pad SE, versions unknown | Windows 11 build 26100.4652; Realtek 8852CE driver 6001.16.126.323 | Dedicated networking and streaming untested |
| Sunshine, version unknown | Moonlight, version unknown | Unknown | Untested |

Read-only driver output reports Wi-Fi Direct GO and 5 GHz GO support, two concurrent channels and eight P2P mobile AP clients; Soft AP is unsupported. This is not proof of a usable connection or actual band. Authentication, IP configuration, channel, throughput, firewall profile and offline operation remain unknown. The previous Sunshine URL redirects to [SunshineStream/Sunshine](https://github.com/SunshineStream/Sunshine).

Phase 1B: the user reports that an offline attempt with commit `5610426` produced publisher `Aborted` with error field `Success`, followed by an unconfirmed cleanup (exit 1). It did not establish a usable AP. Client, band and streaming remain unverified; root cause is unknown. See [investigation](PHASE1B_INVESTIGATION.md).
