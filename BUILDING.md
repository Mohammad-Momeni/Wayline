# Building Wayline

## Engine and Windows desktop

Install Go 1.27.3 and the .NET 8 SDK. Run `./build.ps1` for a complete Windows build in `dist`, including checksum-pinned sing-box and Xray runtimes. To build using previously downloaded official ZIPs, use `./build.ps1 -AssetDirectory PATH_TO_ARCHIVES`. A missing or mismatched archive stops the build.

```powershell
go -C engine test -mod=vendor ./...
go -C engine build -mod=vendor -buildvcs=false -trimpath -ldflags "-s -w" -o ../dist/windows/engine/wayline-engine.exe .
dotnet build desktop/Wayline.csproj -c Release --configfile desktop/NuGet.Config -o dist/windows
```

VPN mode uses the unmodified sing-box 1.14.4 executable beside the engine. Preserve its license and corresponding source archive. Use the archive hashes pinned in the Linux packager and the release dependency manifests.

## Android

Use a JDK, Python 3, Go, Android API 36's android.jar, Build Tools 36.0.0 and the pinned Xray v26.11.9 Android core. Android Studio and Gradle are unnecessary.

The tool cache layout accepted by the build script is `platform/android-36/android.jar` and `build-tools/android-16`. Standard SDK layouts are also accepted when available.

```powershell
./android/build.ps1 -ToolRoot PATH_TO_ANDROID_TOOLS -XrayArchive PATH_TO_XRAY_ANDROID_ARM64_ZIP -SigningKey PATH_TO_PRIVATE_KEYSTORE
```

The ARM64 archive SHA-256 is pinned in the build script. For ARMv7, build the engine and Xray core from their pinned source with an NDK compiler targeting `armv7a-linux-androideabi26`. Pass `-Architecture armeabi-v7a -Ndk PATH_TO_LLVM_PREBUILT -XrayCore PATH_TO_ARMV7_XRAY -XrayLicense PATH_TO_XRAY_LICENSE`.

For the ARMv7 Xray build, extract `third_party/xray-core-v26.11.9.tar.gz`, use its module dependencies, and run the following from that source directory with Go 1.27.3. Set CC to the NDK LLVM compiler with `--target=armv7a-linux-androideabi26 -mfpu=vfpv3-d16 --sysroot=PATH_TO_NDK_SYSROOT`.

```sh
GOOS=android GOARCH=arm GOARM=7 CGO_ENABLED=1 go build -buildvcs=false -trimpath -ldflags '-s -w -checklinkname=0 -extldflags=-Wl,-z,max-page-size=16384' -o xray-armv7 ./main
```

`-checklinkname=0` is required by the pinned upstream anet v0.0.5 Android interface implementation, which accesses Go's interface-zone cache. This dependency uses private runtime details; a Go toolchain upgrade needs a new compatibility review. The ARMv7 binaries have been statically validated but need hardware testing, including on older CPUs.

Both native binaries must be Android PIE files for the selected ABI. The APK build validates them and writes a versioned APK and a release.json identity record. It compiles Java directly, creates DEX, packages resources, aligns and signs the APK, then verifies signature and alignment.

Set `WAYLINE_SIGNING_PASSWORD` before signing with a private release keystore. If omitted, the script creates a local development key with a development password. Store release keys outside the repository.

## Linux

Cross-compile the engine with `GOOS=linux`, `CGO_ENABLED=0` and `GOARCH=amd64` or `arm64`, using filenames `wayline-engine-amd64` and `wayline-engine-arm64`. Download the official sing-box 1.14.4 Linux release archives and Xray v26.11.9 `Xray-linux-64.zip` / `Xray-linux-arm64-v8a.zip`, then run:

```sh
python linux/package.py --build-dir PATH_TO_ENGINES --downloads PATH_TO_ARCHIVES --output dist
```

The packager verifies archive hashes and executable architectures and creates Ubuntu/Debian packages.

## Release packaging

Build the Windows desktop into `desktop/final-build`, the Windows/Linux engines into `dist/engines`, and both APKs with `android/build.ps1`. Copy the official checksum-verified Windows Xray v26.11.9 `xray.exe` to `dist/engines/xray.exe`. The ZIP SHA-256 is `1262522266337b824f07beb8e1375786b437683b3890105469088f8e17e0a69d`. Build the DEBs into `dist/release`, then run:

```sh
python scripts/package_release.py --windows-runtime PATH_TO_VERIFIED_SINGBOX_WINDOWS_DIRECTORY
```

0.14.0 updates all supported platforms. After building both Android ABIs, package the Android update and corresponding source with `python scripts/package_release.py --android-only`. No Windows runtime or desktop build outputs are needed for this command. `--windows-only` packages only the Windows build and source. The Windows client uses WPF and the Windows notification API directly; no Windows Forms or additional NuGet dependency is required.

The packager verifies the APK build records and packages source using Git's nonignored file list. Keep its generated `dist/release` directory out of Git. Publish the corresponding source ZIP with the binary downloads and preserve licenses.

## Android profile regression

Run python android/tests/run_profile_adapter.py with a JDK and Python 3.11+. It downloads a checksum-pinned Android framework test JAR into a temporary cache on the first run. No emulator or Android Studio is needed. See android/tests/README.md for scope.

## Windows desktop regression

Run `desktop/final-build/Wayline.exe --self-test` after building. It writes `desktop-self-test.txt` beside the executable and returns a nonzero exit code on failure. Checks include profile serialization, dark-theme hop lists, startup task XML, unattended credential prerequisites, duplicate-process restoration and actual WPF Close/Minimize/Exit behaviour. UI lifecycle data is isolated in a temporary directory. Credential Manager checks are skipped when Windows reports that the session has no interactive credential store. The checks never register login entries or scheduled tasks. Test actual sign-in, UAC and a live VPN connection under an interactive Windows account before publishing a stable release.

For local startup timings, exit Wayline first, then run `Wayline.exe --startup-benchmark PATH_TO_REPORT.json`. The process writes phase names and elapsed milliseconds, then exits without auto-connecting. Timings include the first rendered window; the report excludes connection metadata and credentials. Compare repeated launches separately from the first launch after a reboot. `--startup-read-probe PATH_TO_REPORT.json` reads startup registration without changing it and reports state or the exception type/HRESULT. The native tray callback tests use an isolated notification transport when Explorer is unavailable, and separately report that limitation.

Secure-storage regression checks inject an unavailable Credential Manager (error 1312) and an isolated authenticated-encryption transport, exercising real files, migration and deletion. The native DPAPI/Credential Manager roundtrip is separately reported or skipped if the test session has no loaded Windows user profile. Test real sign-in under the desktop account before publishing a stable release.

The desktop self-test also renders tray menu templates, checks selected/recent profiles and overflow, and launches a local session probe to verify that tray Connect, errors and Disconnect keep a hidden window hidden. `WAYLINE_TEST_PREVIEWS` optionally selects a directory for synthetic-profile menu PNGs. No company gateway or real credentials are needed by those checks.

Per-hop app routing is described in the root README. Its controls are on After-VPN hops; skipping hops keeps traffic in the VPN. See `android/tests/run_hop_rules.py`, `linux/test_hop_rules.py`, the desktop self-test and `engine/hop_routes_test.go` for isolated regression checks.

Combination regression checks: `go test -mod=vendor ./...` in engine includes optional-VPN and subscription fixtures. Run `python linux/test_combinations.py` for duplicate isolation, no-VPN credentials, subscription refresh and export privacy. The WPF self-test starts local probe processes and verifies active background profile switching. Phone and real Linux routing need hardware testing.
