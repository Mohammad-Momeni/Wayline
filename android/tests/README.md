# Android adapter regression

Run `python android/tests/run_profile_adapter.py` with Python 3.11+ and a JDK.
The first run downloads a checksum-pinned Android framework JAR into a temporary cache (about 116 MiB). It does not install Android Studio or an emulator.

The test first reproduces the original array-backed ArrayAdapter exception, then exercises repeated saves and renames using the mutable ProfileAdapter. This is a framework-level regression, not a full phone or VPN integration test.

Run `python android/tests/run_hop_rules.py` to test hop include/exclude masks and Android 8/9 IPv4, mapped-IPv6 and UDP socket-owner parsing. It uses only the JDK and makes no downloads. Phone runtime routing still needs hardware testing.

Run `python android/tests/run_network_choice.py` for VPN-default isolation, mobile restoration, handovers, secondary-network stability and suspended-link selection. The Go Android DNS tests cover proxy DNS framing, private suffix boundaries, exit failures and cancellation. Keyboard display, app connectivity and real handovers require phone testing.
