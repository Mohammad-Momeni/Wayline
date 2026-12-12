# Traffic, uploads and quick actions

Open **Traffic monitor** to see app send/receive rates and totals for active device-VPN profiles. App samples stay in memory on this device. They are never uploaded, included in profiles, or written into release artifacts. Counters reset when a connection attempt restarts. Pausing monitoring reduces owner-lookup work; it does not change traffic routing.

Windows and Linux sample sing-box's authenticated loopback connection API once every two seconds. It has no web dashboard or external UI download, uses a random session secret, and cannot be reached through a public network interface. Short-lived connections and final bytes between samples can be missed. Unavailable process identities and shared local proxy clients remain Unknown; Wayline does not invent an app attribution. Proxy-only mode has no reliable per-app attribution.

Android counts packets crossing its VPN interface and maps TCP/UDP tuples to socket owners. Shared UIDs, fragments, older-phone restrictions and temporarily unavailable owners are explicit Unknown entries. Android packet counters include IP/TCP headers and inner TCP acknowledgements; Windows/Linux connection counters count stream payload at a different layer. Outer tunnel transport overhead is separate. DNS and proxy-provider traffic may appear separately. Monitoring can be paused from its window.

## Why downloads also upload

Downloading requires outgoing requests and acknowledgements. VPN/proxy handshakes, DNS, keepalives and retransmissions also send bytes. Wayline's Fortinet engine counters include IPv4 packets inside the tunnel, including TCP acknowledgements; proxy-only counters measure bytes read/written on the chain. Direction remains consistent: Sent/Upload travels toward the remote side, Received/Download comes back.

The app has no background bulk-upload or telemetry feature. Fortinet keepalive control packets are small and sent at a default ten-second interval. Subscription imports and updates happen when requested. A large Sent count alone cannot identify its source or prove a regression: user apps, cloud sync, peer-to-peer clients, imported Xray behavior, retransmissions and chained provider traffic can contribute. Download bytes cannot replace the outgoing requests/ACKs that a working connection requires.

To investigate, connect one profile, open Traffic monitor, leave the suspect apps idle, then start/stop one app at a time and compare rates. Check both the app and any external proxy-provider entry. Avoid summing different accounting layers: app counters, provider traffic, engine totals and physical-adapter counters are not an ISP billing ledger. Saturating a slow uplink can delay outgoing requests/ACKs and make downloads feel slow. Measure first before changing MTU, DNS or proxy settings.

## Routing edits during a connection

Use the existing **Apps**, **Domains**, hop checkboxes and add/edit/remove/reorder controls in Connection and Chain. They remain available during a connection. Rules are saved per profile. Edits are grouped briefly before restarting only the selected active profile after graceful cleanup, using in-memory credentials; other profiles remain connected. Existing streams close during the restart. Manual Disconnect invalidates queued restarts. The separate routing menu has been removed.

Before hops remain a shared transport; per-app/destination selections belong to the whole connection or After hops. Hostname, regex and IP/CIDR behavior remains as described in DOMAIN_ROUTING.md.

## Shortcuts

Windows **Shortcuts** supports editable in-app and optional system-wide key combinations. Global shortcuts work while Wayline is hidden. Reserved/occupied shortcuts are reported without replacing another app's registration. Use a modifier such as Ctrl+Alt; blank disables a binding. Defaults are local Ctrl+Shift+D (disconnect selected), Ctrl+Shift+M (monitor), Ctrl+Shift+L (logs). Actions include connect, disconnect selected/all, toggle selected, show window, monitor, logs and theme.

Android offers editable physical-keyboard shortcuts while the app is focused. Standard Android apps cannot register arbitrary global keyboard shortcuts. Add **Disconnect Wayline** from the system Quick Settings tile editor, or use Disconnect in the VPN notification, for a system-wide quick action.

Linux CLI can print device-VPN app samples with `wayline connect PROFILE --mode vpn --monitor`. CLI monitoring is off unless requested.

Linux GUI supports configurable local Tk key gestures, such as `<Control-Shift-D>`. Global desktop shortcuts depend on the display server/desktop and are not registered by this release. Independently launched CLI sessions retain the exclusive device-VPN lock; GUI controls manage sessions that GUI owns.

## Connection stages and route checks

Setup stages are displayed until the VPN interface/proxy listener is ready. This is **Tunnel ready · checking route**, not a claim that every destination is accessible. Wayline then sends a small DNS-over-TCP root NS query through the selected full chain to the configured resolver. **Route responding · DNS path verified** means that DNS route responded successfully. A failed check displays **Tunnel ready · DNS route not verified**; it does not discard an otherwise useful private-network tunnel. Checks retry at five seconds when unverified and thirty seconds when responding. They never use a separate speed-test service or fall back to a direct route. A resolver that blocks TCP/root queries can remain unverified while other traffic works. Other app/domain routes and arbitrary websites are not certified by this check.

The Windows tray badge is gray when disconnected, amber during setup/checking/retry, green after a successful route response, and orange when verification fails. Statistics update byte counts without changing readiness. Android uses the same phase text in the window and foreground notification. Status is a recent observation, not a guarantee of future reachability.

Connection setup retains fresh TLS handshakes and certificate validation on every connection. Independent managed After-route stages are started concurrently with a two-stage limit; dependent hops wait for their upstream stage. Existing streams are still closed during routing changes. Gateway latency, Android network availability, proxy handshakes and Windows adapter creation can still dominate connection time; no fixed speedup is promised.

## Subscription management and large libraries

Use **Manage subscriptions** on Xrays to see source names, source hosts and last update times. Edit a source name or private HTTPS URL without changing its identity; use Update for that source to fetch it again. The direct-download choice applies to updates too. Deleting a source offers either keeping its nodes under Manual or removing its nodes and their chain references. Removing active hops restarts the affected profile. Updating a subscription keeps existing chain references and retains older nodes instead of silently deleting them. Libraries show a limited page of cards to avoid creating thousands of controls; switch pages to see the rest.

Windows hop changes respond to user clicks, not WPF binding or layout events. Repainting, changing theme, switching tabs or opening views must not restart the tunnel. Windows uses a fresh adapter identity for each connection attempt, avoiding collisions with a driver instance that is still being released. Managed Xray startup allows a bounded cold-start window and a longer local authentication response; a startup timeout remains retryable when Auto reconnect is enabled. Rejected certificates, credentials and invalid configurations still require action.
