# Publishing a release

Commit the source repository and publish it to the desired GitHub repository. Build the matching platform artifacts as described in BUILDING.md. Do not commit generated binaries, profiles, credentials or signing keys.

For this release, create tag `v0.14.0` on the source commit used to build the downloads. Use release title **Wayline 0.14.0 — Responsiveness and connection reliability**. Create a GitHub Release for that tag and attach the six versioned APK/ZIP/DEB files plus `SHA256SUMS.txt` from the release output. Include the corresponding source ZIP and license notices with the binaries. The source ZIP is required even if GitHub also supplies automatically generated source archives.

Suggested release notes:

- Fix a Windows hop-list event feedback loop that caused excessive rendering and unintended reconnections.
- Paginate large Xray libraries and move Android import file preparation off the UI thread.
- Handle slow Xray cold starts and local authentication; retry startup timeouts when Auto reconnect is enabled.
- Avoid Windows adapter-name collisions between connection attempts.
- Add source-level subscription management: list, edit name/URL, update individually, and delete with keep/remove-node choices.
- Reduce desktop traffic-monitor overhead.
- Ship complete platform runtimes; no previous Wayline installation is required.

This is a pre-release. Existing streams close when routing is edited. Phone routing and Windows adapter behavior still require live device testing.

Android APKs are provided for arm64-v8a and armeabi-v7a (Android 8+). Linux DEBs include GUI and CLI for amd64/arm64. Windows requires the .NET 8 Desktop Runtime. Keep the release signing key private and use the same key for Android updates.

IP rules classify real IP destinations. Hostnames virtualized by Wayline DNS retain hostname policies; see DOMAIN_ROUTING.md. Live phone/VPN routing and Linux network integration require device testing before marking a release stable.
