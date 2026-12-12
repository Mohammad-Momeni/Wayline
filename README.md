# Wayline

A desktop and Android client for Fortinet-compatible SSL VPNs, local application proxies and ordered Xray/proxy chains.

**0.14.0 is a pre-release for Windows, Android and Ubuntu/Debian.** Windows, Android ARM64/ARMv7 and Ubuntu/Debian builds share the Go protocol engine. Phone runtime behavior and Linux routing still need hardware testing.

## Features

- Saved VPN profiles with OS-backed credential storage.
- Domain split tunneling with per-profile and per-After-hop include/exclude rules, direct DNS, exact/subdomain matching, and shared-IP isolation. See [Domain routing](DOMAIN_ROUTING.md).
- Local SOCKS5/HTTP proxy mode and device VPN mode.
- Ordered Before/After hops, each with an enable checkbox. Edit app/domain rules and hops in their original controls while connected; changes restart the affected profile.
- Setup and DNS-route readiness states, with matching Windows tray badges. Stable traffic-monitor rows and shortcut recording controls.
- A paginated Xray library with selection, editing and deletion. Manage subscription sources with individual updates, name/URL editing and keep/remove-node deletion. Add saved configurations as Before or After hops and move them within the chain.
- VMess, VLESS, Trojan and Shadowsocks share-link imports, JSON files and clipboard import.
- Optional reconnect with exponential backoff. Manual disconnect cancels retries. Rejected credentials and certificates require user action.
- Connection, Chain, Xrays and Logs pages, collapsible advanced settings, and clear/copy log controls.
- Named configuration editors, profile rename, and preserved share-link names.
- Certificate approval for the current connection, or an optional saved fingerprint for the profile.
- Per-app VPN routing: all apps, selected apps only, or selected exclusions, with searchable app pickers.
- Dark/light appearance and Linux GUI/CLI operation.
- Windows notification-area controls, configurable Close/Minimize behaviour, administrator startup, start in tray and opt-in connection to the last selected profile.
- Android ARM64 and 32-bit ARMv7 packages for Android 8.0 or newer.

Multiple enabled Xray configurations run in the displayed chain order. Desktop DNS uses the raw VPN path. Android can resolve public DNS through the full After chain (Advanced options); private gateway search domains keep VPN DNS. Proxy chains carry TCP. The Fortinet transport carries IPv4. VPN mode rejects UDP 443 to encourage video clients to use TCP.

## Start

Create a connection and enter your gateway, port and username. All connection fields start blank except standard ports. Start with Proxy mode, then point an application at SOCKS5 or HTTP on `127.0.0.1:1080`. Use remote DNS with SOCKS.

Windows requires the .NET 8 Desktop Runtime. Extract the full Windows ZIP before starting Wayline.exe.

For device VPN mode, Windows requires elevation, Android requests VPN permission, and Linux uses a privileged sing-box helper. If the gateway certificate needs a trusted fingerprint, verify it independently before saving it.

Import an Xray configuration into the library and give it a recognizable name. Its checkbox enables or disables its existing chain references. The Before/After actions add it to the corresponding chain. Each hop has its own checkbox and ordering controls.

Choose the app-routing policy on the Connection page. Android selects installed packages by name and icon. Desktop builds select executable paths. Desktop DNS is shared by the system and continues to use the VPN; data from excluded apps goes directly. Helpers and local proxy providers may require their own routing entries.

Enable Auto reconnect before connecting. Android holds an active-session wake lock and monitors network changes. The checkbox recovers interrupted sessions while the app service is running.

Open **Settings** on Windows to choose startup and window behaviour. Enable **Start Wayline when I sign in to Windows**, then optionally **Start with administrator privileges** for unattended device VPN connections. Administrator startup registers an interactive scheduled task for your current Windows account, with a Windows permission prompt when it is configured. It does not store your Windows password. Approve the prompt with the same account; a standard account needs administrator support. Enable startup after moving the extracted app to its permanent location; after moving/upgrading it, save the startup settings again to update the path.

**Start in the notification area at Windows sign-in** hides the startup window. **Connect to the last selected profile when Wayline starts** works on login and manual launches; save the profile and remember its VPN and authenticated proxy passwords first. At sign-in, temporarily unavailable Windows secure storage is retried locally for up to a minute. Missing credentials or a deleted last profile pause the attempt without opening the window. Certificate approval restores the window for your decision. Ordinary auto-connect errors are recorded in Logs and the tray; they keep a minimized startup minimized. Auto-connect and the per-profile Auto reconnect option are independent.

By default, the Close button hides Wayline in the notification area and keeps its connection running; Minimize uses the taskbar. Both behaviours are configurable. Double-click the tray icon or launch Wayline again to restore the existing window. Its menu includes Show, Connect, **Connect profile**, Disconnect, Settings and **Exit Wayline**. Connect uses the selected profile in the background. Connect profile lists the selected profile first (with a check mark), then recently used profiles, with up to eight entries before a More profiles submenu. Clicking a profile selects it and connects in the background. Profile actions are disabled while connected or waiting for startup credentials; disconnect first to change profiles. Missing credentials, certificate approval or administrator permission may require your input. Ordinary connection errors stay in Logs and tray notifications. Exit disconnects and quits; turning off Close-to-tray makes Close disconnect and quit too. Windows sign-out and shutdown always exit. Windows may place the tray icon under the hidden-icons arrow.

Optional launch flags: `--startup` applies the login visibility setting; `--minimized` starts in the tray for that launch. Startup settings are local and are not included in exported profiles.

## Linux

```sh
sudo apt install ./wayline_0.14.0_amd64.deb
wayline --gui
wayline configure Work
wayline connect Work --remember
wayline connect Work --mode vpn
wayline xrays Work
wayline xray Work 1 off
wayline xray Work 1 after
wayline import-xray Work --stdin --label "Exit"
```

For a headless host, install the DEB with `--no-install-recommends`. Python Tk and Secret Service integration are optional. VPN mode needs `/dev/net/tun` and sudo access. The executable is `/usr/bin/wayline`.

## Connection combinations

A profile saves the complete combination: Before hops, **Main VPN hop** on/off, After hops, traffic mode, DNS and app rules. Older profiles default to Main VPN enabled. Turn it off to use Before → After without contacting the Fortinet gateway or requiring its credentials. At least one active proxy/Xray hop is required when the main VPN is off. Proxy mode exposes the local SOCKS5/HTTP listener; device VPN mode uses the operating system's VPN/TUN interface for the chosen chain, even when the Fortinet hop is disabled.

Use **Duplicate combination** (Linux: Duplicate) to copy a setup, give the copy a name, then change its hop checkboxes and Main VPN toggle. Each copy has its own Xray configuration files. Windows tray **Connect profile / Switch profile** switches saved combinations in the background, waiting for the old session to stop first. Android offers **Switch profile**; Linux GUI offers **Switch / connect**. Switching interrupts existing connections. This is an explicit disconnect/reconnect, with no persistent kill switch.

Before hops stay shared by the connection. After-hop app rules select matching downstream hops. With the main VPN off, an app skipping all After hops uses the Before chain, or a direct connection when no Before hops are enabled. UDP is unsupported across TCP proxy chains; use applications with TCP fallback. A local external proxy must be the first active hop; in device mode its provider is excluded from the TUN to prevent loops (Android: select its app in hop settings). Managed Xray configurations avoid this external-provider requirement.

## Subscriptions

Use **Subscription / node list** in the Xray library, or paste an HTTPS subscription URL. Wayline accepts standard Base64-wrapped share-link lists, plain lists, and Xray JSON. Supported share protocols are VMess, VLESS, Trojan and Shadowsocks; Clash YAML and other protocol families are not supported. Imported nodes retain their names and start inactive: choose a node and add it as a Before or After hop. Do not enable all subscription nodes as a chain unless that is your intent.

**Refresh subscriptions** downloads the saved URLs on demand, skips identical nodes and adds changed/new nodes. Existing configurations and chain references remain intact, including nodes no longer in the feed. There is no background refresh timer. Subscription URLs and node credentials remain in private application storage; profile exports omit subscriptions and local Xray files. Do not publish your private profile store.

Windows and Linux now bundle the pinned Xray core, alongside the Android core. HTTPS verification is required for subscription downloads; payloads are bounded to 4 MiB and at most 512 supported nodes. Unsupported lines are counted and skipped when valid nodes remain.

Linux CLI examples:

```sh
wayline duplicate Work Proxy-only
wayline main-vpn Proxy-only off
wayline subscription Proxy-only --url 'https://provider.example/sub/your-token'
wayline subscription Proxy-only --refresh
wayline xrays Proxy-only
wayline xray Proxy-only 1 before
wayline connect Proxy-only --mode proxy
```

## Per-hop app rules

In VPN mode, each **After VPN** hop has its own **Apps** settings: All apps, Only selected apps, or All except selected apps. Windows and Linux select executable paths; Android selects installed apps with the existing searchable picker. These settings also apply to saved Xray hops. Disconnect before changing rules.

The main VPN app filter decides which apps enter the tunnel. For apps inside the VPN, the engine keeps matching After hops in their displayed order. Skipping a hop does not bypass the VPN. For example, set hop 1 to include Browser and Player, and hop 2 to exclude Player: Browser uses VPN → hop 1 → hop 2, Player uses VPN → hop 1, and other apps use VPN → hop 2. Set both hops to include Browser only to leave other apps on the raw VPN.

Before-VPN hops remain shared by the single tunnel. App-hop rules are available in device VPN mode; explicit connections to Wayline's local proxy still use the full After chain. DNS continues through the raw VPN unless Android's profile-wide public DNS through After hops option is enabled. Routes containing proxy hops carry TCP; general UDP on those routes is rejected, while a raw VPN route retains its UDP support. UDP 443 is rejected to encourage a TCP fallback, as in earlier releases.

Android 10+ identifies flows with the VPN connection-owner API. Android 8/9 uses the socket-owner tables exposed by those versions; devices that block access cannot safely use per-hop rules and report an error. Unidentified flows wait for an app identity instead of silently skipping rules. Apps sharing an Android UID cannot be distinguished. A local proxy provider's own connections always use the raw VPN to avoid a loop.

The implementation supports eight After hops, up to 512 distinct selected apps and up to 32 distinct resulting chains per session. Shared chain prefixes reuse managed Xray processes, with at most 32 managed stages per session. Session JSON is limited to 1 MiB. A configuration that exceeds those limits is rejected before connecting. Hop app lists are device-specific and removed from portable profile exports.

Linux CLI examples (After-hop numbers are one-based):

```sh
wayline hop-apps Work 1 include /usr/bin/firefox /usr/bin/mpv
wayline hop-apps Work 2 exclude /usr/bin/mpv
wayline hop-apps Work 1 all
wayline hops Work
```

## Profiles

Windows stores metadata under `%LOCALAPPDATA%/Routeweave`. Remembered passwords use Credential Manager and a fallback encrypted by Windows DPAPI for the current user under `saved-credentials`. Existing Credential Manager entries migrate when readable. Exports contain neither copy; turn off Remember password and save the profile to remove saved copies. If Windows cannot remove a legacy entry immediately, a deletion marker prevents Wayline from reusing it. Android uses private application storage and Android Keystore. Linux uses `$XDG_CONFIG_HOME/routeweave` or `~/.config/routeweave`, with optional Secret Service password storage.

The Android application ID and private storage identifiers remain stable across name changes, so upgrades retain profiles and credentials. Profile exports omit passwords, local Xray configuration files and device-specific app selections. Exports can include gateway addresses and usernames, so keep them private.

## Build

See [BUILDING.md](BUILDING.md). Android builds use command-line tools. The source includes pinned Go dependencies and the corresponding sing-box/Xray source archives. Generated binaries, local profiles and signing keys are excluded from Git.

The Windows client targets .NET 8. The shared engine uses Go 1.27.3. The native Android ARMv7 build additionally uses an Android NDK compiler.

## Compatibility

SSL VPN over TLS and PPP with password authentication. IPsec, prompted MFA, SAML, client certificates and endpoint posture workflows need a compatible client. Wayline has no persistent kill switch.

## License

GPL-3.0. Retained upstream source notices and binary components are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## Connected library and subscription updates

Each subscription has its own Xrays tab, alongside All and Manual. Imports and refreshes remain available while connected. With **Download directly (skip Wayline connection)** unchecked, downloads use the active local Wayline proxy when a session is running. Check it to bypass the Wayline chain; direct mode also ignores proxy environment variables. Ordinary OS routing and other VPN software still apply. If the selected active route fails, Wayline reports an error instead of silently downloading directly. When disconnected, imports use the direct network.

Theme changes and advanced-option viewing remain available during a connection. Settings that alter the active connection or its chain stay read-only. New imports are saved inactive while connected; they can be placed in the chain after disconnecting. No restart or reconnect is needed just to change appearance or import nodes.

Windows explicitly reads importer output as UTF-8. Existing names with a reversible Windows-1252/UTF-8 encoding error are repaired on load; refresh the subscription to recover any remaining provider names. The importer accepts the REALITY `support-x25519mlkem768` compatibility hint for the bundled current Xray core.

Linux headless imports can select an existing active listener explicitly, for example `wayline subscription Work --refresh --proxy socks5://127.0.0.1:1080`. Omitting `--proxy` selects direct downloads.

## Concurrent connections and After-chain app rules

Connect several saved profiles at once. One profile may own device VPN mode; the others use Proxy mode. The **Active connections** view shows live endpoints and disconnects each profile independently. On Windows, the tray profile list connects or disconnects each chosen profile. Exit stops all owned sessions.

Profiles may retain the same preferred local port. An active listener binds exclusively; if that port is in use, Wayline binds another free port and reports it in the connection activity. Use the reported port in your apps. The preferred saved setting is retained. Each endpoint supports SOCKS5 and HTTP CONNECT and remains loopback-only.

**Enable local proxy while in VPN mode** keeps an explicit app proxy available alongside device routing. It defaults to enabled for compatibility. Turning it off leaves only the internal listener needed for the VPN adapter and connected imports; it does not advertise an app proxy endpoint. Proxy mode always exposes its local endpoint.

**Apps using all After hops** supports All apps (default), Only selected apps, and All except selected apps. Apps skipping the After chain keep the main VPN and any Before hops. A matching app must also satisfy the individual After-hop rule. These rules select device traffic; explicit local proxy requests use the full chain because a proxy request does not reliably identify its originating app. Shared DNS follows the existing DNS policy.

On Linux servers, start separate `wayline connect PROFILE` commands in separate terminals or service units. Only one may use `--vpn`; the engine also enforces exclusive ownership of device VPN mode. Use the live port announced by each session. App routing requires absolute executable paths on desktop Linux/Windows or package selection on Android.

The Windows client resolves paths to Xray inside older versioned Wayline packages to the Xray included with the current installation. Custom executable paths are preserved. Exit old Wayline sessions before removing the old runtime files.

Traffic monitoring, upload accounting, connected routing edits and shortcuts are described in [MONITORING.md](MONITORING.md).
