# Changelog

## 0.14.0

- Fix hop checkbox events firing during WPF row realization, causing repeated library rebuilds and unintended routing restarts. Only user clicks request a routing change.
- Paginate large Xray libraries on every platform; avoid reading every Android config from disk during rendering and prepare imported files off the UI thread.
- Allow cold Xray startup and delayed local authentication; reconnect after a startup timeout when enabled instead of classifying it as invalid configuration.
- Use a fresh Windows adapter identity per attempt to avoid stale Wintun adapter-name collisions; retain owned-process cleanup.
- Add subscription source lists, rename/URL editing, individual updates and source deletion with keep-node/remove-node choices. Add Linux CLI equivalents.
- Reduce desktop traffic sampling overhead and update monitor values only when changed.
- Rebuild independent platform packages; Android version code 19.

## 0.13.0

- Keep connection setup, tunnel-ready and verified DNS-route states separate. Statistics no longer claim Connected. Windows tray gains gray/amber/green/warning badges; Android notification reflects setup and route state.
- Retain fresh certificate checks on every TLS connection; poll local Xray startup more promptly; prepare independent After-route stages in bounded parallel while preserving dependencies and shared prefixes.
- Replace moving monitor text with stable rows, dedicated rate/total columns and pause controls. Android monitor uses persistent app cards. Redesign shortcut editors around action rows and key capture.
- Enable the original Apps, Domains, hop checkbox and add/edit/remove/reorder controls while connected. Group edits briefly and gracefully restart only the affected profile; remove the separate routing menu.
- Rebuild independent platform packages; Android version code 18.

## 0.12.0

- Add local app upload/download monitoring for device VPN sessions. Windows/Linux sample sing-box connection counters; Android counts TUN packets by socket owner. Unknown/shared owners remain explicit; monitoring is not remote telemetry.
- Fix startup auto-connect retaining the startup guard for the entire VPN session, silently ignoring later tray connection requests.
- Add configurable in-app shortcuts, optional Windows global hotkeys with conflict reporting, Android physical-keyboard shortcuts and a Quick Settings Disconnect tile.
- Add routing editors available while connected. Apply restarts only the edited profile after graceful cleanup, using in-memory credentials; manual Disconnect invalidates pending restarts.
- Refresh the Windows sidebar capability and export/privacy guidance.
- Rebuild independent runtimes for all platforms; Android version code 17.

## 0.11.0

- Add refuse/automatic/ask settings when connecting a second device-VPN profile, with graceful teardown before replacement and no main-window restoration on Windows tray switching. Proxy sessions remain independent.
- Accept exact IPv4/IPv6 addresses and CIDR networks in connection and After-hop routing rules. Explicit IP rules classify IP destinations; hostname leases retain hostname identity.
- Package independent runtimes for every platform; Android version code 16.

## 0.10.1

- Fix desktop VPN startup when domain rules are enabled: local typed DNS now dials directly without an empty direct-outbound detour. Add a real sing-box startup regression.
- Add case-insensitive, whole-hostname regular expressions to domain rules on Windows, Android and Linux GUI/CLI, with validation, persistent rule types and complete route planning for overlapping patterns.
- Rebuild independent platform packages; Android version code 15.

## 0.10.0

- Add per-profile connection and After-chain domain policies, plus independent policies for each After hop, on Windows, Android and Linux GUI/CLI.
- Support exact names, optional subdomains, enable/disable, add/edit/remove, and include/exclude modes; preserve rules across restarts and reconnects.
- Apply domain decisions before app routing. Direct connection bypasses use direct DNS, IPv4/IPv6 TCP and UDP; skipped hops are also skipped for domain DNS.
- Use distinct, persistent virtual DNS leases per hostname to separate sites sharing real IP addresses. Unknown virtual addresses and unavailable required routes fail closed.
- Capture Android apps for classification when domain policies are active; keep the prior app/tunnel behavior when none are enabled.
- Keep saved references to the permanent Windows bundle on the current runtime and remove implicit Linux PATH fallback for missing bundled Xray.
- Make manual Disconnect invalidate queued certificate/permission retries, duplicate Android starts and delayed network attempts. Send an explicit stop command before closing engine input; cancellation wins a retry-timer race.
- Keep tray Disconnect actions from turning into Connect if the session drops while the menu is open. Persist bundled Windows Xray references without an installation path.
- Rebuild independent platform packages; Android version code 14.

## 0.9.0

- Refresh the selected Windows connection name immediately when a profile is renamed.
- Redesign Windows, Android and Linux app selection with search, selection counts and clearer actions.
- Keep Windows adapter helpers in a process-owned job, allow more startup time, and stop timed-out helpers before retrying. Include helper diagnostics in startup failures.
- Reduce redundant Android packet copies and use CUBIC for the Android packet bridge. Device throughput and mobile-network reliability still need hardware testing.
- Require the current bundled Windows Xray runtime for packaged references; never fall back to an older release.
- Include checksum-pinned Xray in the Windows source build script, with optional offline archive inputs.
- Package complete, independent runtimes for every platform. Android version code 13.

## 0.8.0

- Run multiple profiles concurrently with one device VPN and independent local proxy endpoints; assign a free port when the preferred port is occupied.
- Add active-connection controls and independent disconnection on Windows, Android and Linux GUI. Linux CLI sessions can run in separate terminals.
- Make local proxy availability in VPN mode explicit, preserving enabled defaults for existing profiles.
- Add profile-wide include/exclude rules for the entire After chain, intersecting individual hop rules; skipped apps retain the main VPN.
- Relocate saved references to older bundled Windows Xray executables to the current bundle, preserving custom executables.
- Rebuild all platforms; Android version code 12.

## 0.7.1

- Fix Linux UDP/wrapped-UDP tunnel health checks; keep Unix peer monitoring for Unix transports. Do not cancel the Windows CI job when Linux fails.
- Preserve UTF-8 Persian/emoji names on Windows and repair reversible names saved by older builds.
- Accept the REALITY ML-KEM compatibility hint in share links and report bounded entry-level import warnings.
- Add per-subscription library tabs on Windows, Android and Linux.
- Allow theme changes, advanced-option viewing and library imports while connected, with active-session or explicit direct download choices for imports and refreshes.
- Keep runtime-affecting chain controls locked and save newly imported nodes inactive during active sessions.
- Rebuild all platforms; Android version code 11.

## 0.7.0

- Treat the main Fortinet VPN as an optional hop in each saved combination, preserving enabled defaults for existing profiles.
- Run Before-only, After-only or combined proxy/Xray chains without gateway authentication, in local proxy or device traffic mode.
- Duplicate combinations with independent configuration files; switch saved setups from the Windows tray, Android picker or Linux GUI.
- Import HTTPS subscriptions, Base64/plain share-link lists and Xray JSON with named nodes, stable deduplication and explicit refresh. Keep existing chain references during refresh; exclude subscription URLs from portable exports.
- Bundle checksum-verified Xray cores on Windows and Linux as well as Android.
- Add loopback routing, subscription parsing/redaction, profile cloning and active tray-switch regressions.
- Rebuild Windows, Android ARM64/ARMv7 (version code 10), and Linux AMD64/ARM64 packages.

## 0.6.1 · Android

- Restore normal keyboard focus and soft input for profile fields, dialogs and app search.
- Track non-VPN networks independently, debounce handovers and avoid reconnects caused by secondary networks.
- Wait while Wi-Fi/mobile is unavailable, and interrupt retry backoff when connectivity changes.
- Let Android track the default underlying network instead of advertising a stale network handle.
- Add public DNS through the full After chain; gateway search domains, local names and reverse lookups retain VPN DNS. External local proxies retain VPN DNS to prevent loops.
- Block unidentified local-proxy flows instead of feeding them back into their own proxy, and keep transient UID lookup errors from tearing down the tunnel.
- Make Google Play services and Download Manager available in the app picker for selected-app routing.
- Rebuild ARM64 and ARMv7 APKs (version code 9), preserving the app ID and update signing identity.
- Windows and Linux remain at 0.6.0.

## 0.6.0

- Per-app include/exclude settings on every After-VPN proxy and Xray hop, for Windows, Android and Linux.
- Preserve the VPN while selecting each app's ordered subset of hops, with shared prefixes and bounded routing combinations.
- Android flow-owner routing for Android 10+, legacy socket-owner lookup for Android 8/9, and shared-UID normalization.
- Add Apps controls to all chain editors and the Linux hop-apps command.
- Preserve hop rules across saves, URL edits and session serialization; remove device-specific selections from portable exports.
- Add loopback-only engine tests for independent raw VPN/proxy routes, Android packet routing and helper configuration.
- Rebuild Windows, both Android ABIs and Ubuntu/Debian AMD64/ARM64 releases from the shared engine.

## 0.5.5 · Windows

- Theme the complete tray menu and submenus, removing the white system icon gutter in dark mode.
- Simplify the current-profile command to Connect.
- Add Connect profile with selected/recent profile ordering, a check mark, full profile names and More profiles overflow.
- Refresh tray profile names and availability each time the menu opens.
- Connect or disconnect from the tray without opening the main window; credential, certificate and administrator prompts remain explicit.
- Preserve minimized state during an administrator handoff initiated from the tray.
- Add menu rendering, profile action and hidden-session regression checks.

## 0.5.4 · Windows

- Stop rewriting credentials during auto-connect; an unavailable password store no longer prevents a manual connection with an entered password.
- Add Windows current-user DPAPI encrypted storage alongside Credential Manager, automatic legacy migration and deferred-deletion markers.
- Retry temporary secure-storage unavailability at sign-in for up to one minute, with cancellation on Disconnect, Exit or profile changes.
- Keep background connection errors in Logs and the tray instead of restoring the startup window. Certificate approval still requires a visible decision.
- Repair startup tasks with a noninteractive logon type or incorrect privilege level when saving startup settings.
- Preserve minimized startup when Explorer is slow or the tray icon cannot register; use a minimized taskbar entry as the fallback.
- Add regressions for credential error 1312, encrypted fallback persistence, migration, cancellation and real hidden-window preflight failure.

## 0.5.3 · Windows

- Treat missing Task Scheduler tasks and task folders as disabled startup entries, including COM errors mapped to .NET file/path exceptions.
- Keep permission and service errors visible instead of treating them as missing tasks.
- Read startup registration in the background so Settings opens without waiting for Task Scheduler.
- Replace Windows Forms tray initialization and shell icon lookup with the Windows notification API and the application icon resource.
- Create the tray menu on demand; preserve keyboard activation, Explorer restart recovery, Close/Minimize behaviour and resource cleanup.
- Add opt-in, credential-free startup timings and regression coverage for native tray callbacks and missing startup entries.

## 0.5.2 · Windows

- Optional administrator startup through a per-user interactive scheduled task.
- Notification-area icon with Show, Connect, Disconnect, Settings and Exit.
- Independent Close-to-tray and Minimize-to-tray settings; Exit disconnects and quits.
- Optional start in tray at Windows sign-in and auto-connect to the last selected saved profile.
- Restore the window for certificate approval, preserve maximized state and avoid duplicate app instances.
- Keep Windows shutdown, theme changes and elevation handoff compatible with tray behaviour.
- Add real WPF lifecycle, second-process and startup configuration regression checks.
- Android, Linux and the shared protocol engine retain version 0.5.1.

## 0.5.1

- Fix the Android profile picker crashing on Save, Rename, navigation and Connect.
- Show the preflight error type and source location in the dialog and Logs.
- Remove OEM button minimum widths and baseline alignment that clipped phone layouts.
- Keep navigation labels on one line with horizontal scrolling for large text.
- Use adaptive launcher icons with separate background, foreground and monochrome layers.
- Keep Windows hop lists readable in dark mode while the connection is active.
- Normalize Linux executable scripts to LF when packaging on Windows.

## 0.5.0

- Wayline identity and new application icons.
- Separate connection, chain, Xray and log views, including advanced options on Android.
- Profile rename and reliable name persistence.
- Xray names preserved during import, named cards, endpoint editors and complete JSON settings.
- Clear/copy logs.
- Per-app VPN include/exclude routing with searchable app pickers.
- Explicit certificate Proceed action with optional remembered fingerprints per profile.

## 0.4.0

- Wayline branding and independent application identifiers.
- Named Xray configurations with checkboxes, deletion and ordered Before/After hops.
- Opt-in automatic reconnect with cancellation and backoff.
- Android session isolation, larger packet buffers, nonblocking TUN I/O and throughput readings.
- Windows per-user startup option.
- Android ARM64 and ARMv7 build support.
- Ubuntu/Debian desktop and headless clients.
- Blank profiles and release scans for local credentials and metadata.
