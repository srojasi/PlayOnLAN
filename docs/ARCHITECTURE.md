# Architecture and feasibility

The planned Phase 1 is one console process using Windows Wi-Fi Direct publisher, legacy settings and connection listener. Keep connection objects alive and derive addresses only from actual connection endpoint pairs. Windows handles all streaming traffic. No routing, forwarding, ICS, packet interception, persistent service or UI is planned.

Microsoft's [desktop sample](https://github.com/microsoft/Windows-classic-samples/tree/main/Samples/WiFiDirectLegacyAP) demonstrates unpackaged desktop use and host TCP/UDP, not success on this PC. [LegacySettings](https://learn.microsoft.com/en-us/uwp/api/windows.devices.wifidirect.wifidirectlegacysettings) is not a general-purpose AP. Modern managed projection, privileges and permission behavior remain to be validated. Microsoft states [Mobile Hotspot conflicts with the publisher](https://learn.microsoft.com/en-us/uwp/api/windows.devices.wifidirect.wifidirectadvertisementpublisher); its current state is unknown.

No reliable public Legacy GO band-selection method has been established. GO 5 GHz capability is not a measured session. Security mode, addressing, host accessibility, offline operation and Android compatibility remain unverified. Alternatives: Mobile Hotspot may depend on ICS and conflicts with the offline objective; deprecated Hosted Network is unsupported by this adapter. Neither is an automatic fallback.

## Approved future interface

The authoritative visual package is [design/DESIGN_SYSTEM.md](design/DESIGN_SYSTEM.md), [normal mode](design/reference-normal-mode.png), [gaming mode](design/reference-gaming-mode.png), and [prototype](design/prototype.html). The normal image is primary; the active image and HTML show simulated data. Reproduce the topology and layout with native WPF and lightweight static vector resources after the feasibility gates. HTML is a reference only, never an application runtime. Bind every displayed state and value to verified evidence; offline normal mode and unknown values must be supported. Record deviations and measure UI overhead.
