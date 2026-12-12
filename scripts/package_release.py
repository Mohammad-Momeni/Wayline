"""Package verified Wayline builds without profiles, local keys or build caches."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import zipfile

ROOT = Path(__file__).resolve().parents[1]
VERSION = '0.14.0'
WINDOWS_VERSION = '0.14.0'
SOURCE_VERSION = '0.14.0'


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def package(output, runtime, windows_only=False, android_only=False):
    output.mkdir(parents=True, exist_ok=True)
    if not android_only:
        windows = output / f'Wayline-{WINDOWS_VERSION}-Windows'
        windows.mkdir(exist_ok=True)
        (windows / 'engine').mkdir(exist_ok=True)
        for name in ['Wayline.exe', 'Wayline.dll', 'Wayline.deps.json', 'Wayline.runtimeconfig.json']:
            shutil.copyfile(ROOT / 'desktop/final-build' / name, windows / name)
        shutil.copyfile(ROOT / 'dist/engines/wayline-engine.exe', windows / 'engine/wayline-engine.exe')
        for name in ['sing-box.exe', 'libcronet.dll']:
            shutil.copyfile(runtime / name, windows / 'engine' / name)
        shutil.copyfile(ROOT / 'dist/engines/xray.exe', windows / 'engine/xray.exe')
        for name in ['README.md', 'BUILDING.md', 'LICENSE', 'THIRD_PARTY_NOTICES.md', 'CHANGELOG.md', 'DOMAIN_ROUTING.md', 'MONITORING.md']:
            shutil.copyfile(ROOT / name, windows / name)
        shutil.copytree(ROOT / 'licenses', windows / 'licenses', dirs_exist_ok=True)
        # Only named files are included; never enumerate a potentially used Data folder.
        files = [windows / name for name in ['Wayline.exe', 'Wayline.dll', 'Wayline.deps.json', 'Wayline.runtimeconfig.json', 'README.md', 'BUILDING.md', 'LICENSE', 'THIRD_PARTY_NOTICES.md', 'CHANGELOG.md', 'DOMAIN_ROUTING.md', 'MONITORING.md']]
        files += list((windows / 'licenses').glob('*.txt'))
        files += [windows / 'engine' / name for name in ['wayline-engine.exe', 'sing-box.exe', 'libcronet.dll', 'xray.exe']]
        with zipfile.ZipFile(output / f'Wayline-{WINDOWS_VERSION}-Windows.zip', 'w', zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
            for file in files:
                archive.write(file, Path(windows.name) / file.relative_to(windows))
    records = []
    for arch in ([] if windows_only else ['arm64-v8a', 'armeabi-v7a']):
        build = ROOT / 'android/build' / arch
        record = json.loads((build / 'release.json').read_text(encoding='utf-8-sig'))
        apk = build / record['apk']
        if record['version'] != VERSION or record['versionCode'] != 19 or digest(apk) != record['sha256']:
            raise ValueError('APK identity mismatch: ' + arch)
        shutil.copyfile(apk, output / apk.name)
        records.append(record)
    # A Git-aware source list follows .gitignore, including uncommitted source.
    names = subprocess.check_output(['git', '-c', f'safe.directory={ROOT.as_posix()}', '-C', str(ROOT), 'ls-files', '--cached', '--others', '--exclude-standard', '-z']).decode().split('\0')
    with zipfile.ZipFile(output / f'Wayline-{SOURCE_VERSION}-source.zip', 'w', zipfile.ZIP_DEFLATED, compresslevel=6) as archive:
        for name in sorted(set(filter(None, names))):
            file = ROOT / name
            if file.is_file():
                archive.write(file, Path(f'Wayline-{SOURCE_VERSION}-source') / name)
    if records:
        (output / 'android-release.json').write_text(json.dumps(records, indent=2)+'\n', encoding='utf-8')
    for folder in ['android', 'linux']:
        shutil.copyfile(ROOT / folder / 'README.md', output / f'{folder}-README.md')
    for name in ['README.md', 'LICENSE', 'THIRD_PARTY_NOTICES.md', 'DOMAIN_ROUTING.md', 'MONITORING.md', 'CHANGELOG.md']:
        shutil.copyfile(ROOT / name, output / name)
    artifacts = sorted(file for file in output.iterdir() if file.is_file() and file.suffix in {'.zip', '.apk', '.deb'})
    (output / 'SHA256SUMS.txt').write_text(''.join(digest(file)+'  '+file.name+'\n' for file in artifacts), encoding='utf-8')
    for file in artifacts:
        print(file.name, file.stat().st_size)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, default=ROOT/'dist/release')
    parser.add_argument('--windows-runtime', type=Path, help='verified sing-box 1.14.4 Windows runtime directory')
    scope = parser.add_mutually_exclusive_group()
    scope.add_argument('--windows-only', action='store_true', help='package Windows and source without Android build outputs')
    scope.add_argument('--android-only', action='store_true', help='package both Android ABIs and source without desktop build outputs')
    args = parser.parse_args()
    if not args.android_only and args.windows_runtime is None:
        parser.error("--windows-runtime is required unless --android-only is set")
    package(args.output.resolve(), args.windows_runtime.resolve() if args.windows_runtime else None, args.windows_only, args.android_only)
