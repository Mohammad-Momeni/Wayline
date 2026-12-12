# Wayline for Android

Install the arm64-v8a APK on modern ARM phones or armeabi-v7a on 32-bit ARM phones. Both require Android 8.0+. The stable application ID is io.routeweave.app; upgrades retain existing profiles.

Use the Connection, Chain, Xrays and Logs navigation buttons. Advanced network options are collapsed on the Connection page. VPN profiles have explicit Rename and Save actions. The Xray library displays imported names and chain positions; Settings edits endpoints, credentials and all JSON options.

VPN app filtering supports all apps, selected apps only, or selected exclusions. Search the app picker by name or package; icons identify each app. An external local exit proxy must be selected in its hop settings, requires Android 10+, and is always routed through the VPN while that hop is active. Imported Xray cores do not need an external proxy app.

A rejected certificate offers Cancel or Proceed. Remember saves its exact fingerprint for this profile; leave it unchecked to approve only the current connection. Changing the gateway clears remembered fingerprints.

Auto reconnect is optional. Manual disconnect cancels retries. Use Logs to copy or clear connection activity.

See BUILDING.md for command-line builds and signing. Android Studio is not required.

Per-hop app routing is described in the root README. Its controls are on After-VPN hops; skipping hops keeps traffic in the VPN. See `android/tests/run_hop_rules.py`, `linux/test_hop_rules.py`, the desktop self-test and `engine/hop_routes_test.go` for isolated regression checks.

Keyboard input is supported. Wayline observes Wi-Fi/mobile links independently of the VPN. With Auto reconnect enabled, network loss waits for a usable link; restoration wakes retry backoff. Android follows the default underlying network, avoiding a stale network advertisement after a handover. Network interruptions still break existing TCP sessions.

Advanced options → Resolve public DNS through After hops is enabled by default. With an After chain, public DNS goes to 1.1.1.1 (or the first DNS override) over TCP through the full chain, independently of per-app hop selections. Local names, reverse lookups and gateway-advertised search domains keep VPN DNS. Turn this option off to use gateway DNS for every query. External local proxy apps always retain VPN DNS to avoid resolver recursion. A full IPv4 TCP exit and a reachable DNS endpoint are required; UDP-only applications are unsupported through TCP proxy chains.

For include-only rules, Google Play may also need Google Play services and Download Manager in both the VPN allowlist and relevant After-hop selections. These helper apps now appear in the picker. ARMv7 and ARM64 use the same routing code; compatibility still needs testing on the target phone.

Main VPN hop on/off, duplicate combinations and subscription imports/refresh are supported. See the root README for chain order, private subscription storage, supported formats and switching behavior. Device traffic mode still creates a local VPN/TUN interface when the Fortinet hop is off.

Subscription tabs, connected imports/refreshes and an explicit direct-download checkbox are available. Theme changes and advanced viewing stay available. In 0.14.0, use the original app/domain and hop controls while connected; edits gracefully restart the affected profile. See the root README for route selection and UTF-8 name repair.

0.14.0 includes concurrent profiles (one device VPN), automatic collision-free local ports, explicit VPN-mode proxy availability and profile-wide After-chain app rules. See the root README for endpoint and DNS behavior.

Domain split tunneling is configured in Connection domain rules, After-chain domain rules and each After hop’s Domains editor. Rules support exact names, optional subdomains, enable/disable and include/exclude modes. See the root DOMAIN_ROUTING.md for routing priority, direct DNS and hostname visibility limits. Manual Disconnect invalidates pending retries; network changes do not authorize a new connection.

**Manage subscriptions** lists sources with their names, hosts and update times. Edit names/private URLs, update one source or delete it while choosing whether to keep nodes under Manual. The direct-download checkbox on Xrays applies to updates. Node cards are paginated; importing prepares files in the background without per-node fsync on the UI thread.
