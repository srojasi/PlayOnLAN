# PlayOnLAN — approved visual direction

This package supplements the master project specification. It does not change the technology stack, security constraints, performance budgets or phase gates. The original user-approved normal-mode screenshot is the primary visual reference. The HTML and gaming-mode render reconstruct the earlier interactive concept; they are reference material, not production code.

## Visual tokens

| Token | Value |
|---|---|
| Window background | #111318 |
| Header, footer, cards | #1B1E25 |
| Secondary surfaces | #30343E |
| Border | #343841 |
| Primary text | #F4F4F5 |
| Muted text | #9CA3AF |
| Accent | #A3E635 |
| Accent foreground | #17220B |
| Active tinted surface | #24351B |
| Font | Segoe UI / system font |

Use native WPF Fluent controls and resource dictionaries. Translate SVG shapes to lightweight WPF Geometry/Path/DrawingImage. Use native title bar behavior and DPI-aware layout. Suggested initial window width 570–600 DIPs, height determined by content; verify on Windows at 100%, 125%, and 150% scaling. Suggested content padding 20 DIPs, section gap 16, cards 12, corner radius 7–10. These are design starting points, not fixed pixel requirements.

## Layout (top to bottom)

1. Header: lime play/wireless mark, PlayOnLAN wordmark (LAN in lime), subtitle, native window controls.
2. Connection status: small uppercase label, bold mode title, one-line description, round status icon.
3. Topology card: PC / Apollo on left, tablet / Artemis on right, wireless glyph and dashed link in center. Use generic device/host labels if not actually detected. Gray when inactive; lime when verified active. Do not animate the link.
4. Two-by-two metric grid: Network, Wi-Fi band, Host IP, Clients. Display em dash or Unknown when not available; never fabricate a value.
5. Compact status row: actual host or restoration status and connection type.
6. Full-width primary button: Start gaming mode (lime); Stop gaming mode (neutral dark, visible contrast).
7. Secondary actions: Settings, Diagnostics, System tray, with small line icons.
8. Compact footer: production version or useful state; remove the concept/simulation disclaimer only when actual live data is used.

## State behavior

Normal, Starting, WaitingForClient, Connected, Stopping, Restoring, Faulted, RecoveryRequired must be represented accurately. The mockup shows only normal and connected modes. Derive the visual state from the real lifecycle, not a separate boolean. Do not imply connection until supported by evidence. The gaming screenshot contains simulated 5 GHz, 192.168.137.1, Apollo and one connected client; none are defaults or verified measurements. Provide a copy-IP action and intentional password reveal/copy without logging secrets. Errors should be actionable; make unavailable actions disabled with a reason. Use text and icons in addition to color.

## Efficiency and accessibility

No HTML runtime, WebView2, browser engine, JavaScript runtime, animated charts, blur, acrylic, shaders, continuous visual updates, or third-party UI toolkit. UI state updates should be event driven; suspend optional visual work when hidden. Keep core connection controller alive in tray mode. Use keyboard navigation, focus indicators, automation labels, readable contrast and system scaling. Honor the master performance budgets and benchmark the Release build on the reference PC. Do not sacrifice networking stability for visual fidelity.

## Implementation gate

Do not implement the GUI before passing the networking feasibility gates in the master prompt. Store these four files under docs/design/. Reference them from AGENTS.md and the architecture plan. When GUI work is authorized, implement the visual layout in native WPF XAML, compare screenshots of both real states against the references, and report differences and performance measurements. The user-approved screenshot takes priority for appearance; the master specification takes priority for functionality, security and resource efficiency.
