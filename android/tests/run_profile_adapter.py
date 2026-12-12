"""Exercise profile refresh against Android framework classes, without an emulator."""
from pathlib import Path
import argparse
import hashlib
import os
import shutil
import subprocess
import tempfile
import urllib.request

FRAMEWORK_URL = "https://repo.maven.apache.org/maven2/org/robolectric/android-all/9-robolectric-4913185-2/android-all-9-robolectric-4913185-2.jar"
FRAMEWORK_SHA256 = "cf4aed5e458deb48ddc0ca92fc25156e6f478d9d5c1d948cdd1817a67ee11b32"
ROOT = Path(__file__).resolve().parents[2]


def run(cache):
    cache.mkdir(parents=True, exist_ok=True)
    framework = cache / "android-all-9.jar"
    if not framework.exists():
        temporary = framework.with_suffix(".download")
        urllib.request.urlretrieve(FRAMEWORK_URL, temporary)
        temporary.replace(framework)
    with framework.open("rb") as source:
        digest = hashlib.file_digest(source, "sha256").hexdigest()
    if digest != FRAMEWORK_SHA256:
        raise RuntimeError("Android framework checksum mismatch.")
    java_home = os.environ.get("JAVA_HOME")
    suffix = ".exe" if os.name == "nt" else ""
    java = str(Path(java_home) / "bin" / ("java" + suffix)) if java_home else shutil.which("java")
    javac = str(Path(java_home) / "bin" / ("javac" + suffix)) if java_home else shutil.which("javac")
    if not java or not javac:
        raise RuntimeError("Install a JDK and set JAVA_HOME or add java/javac to PATH.")
    classes = cache / "classes"
    classes.mkdir(exist_ok=True)
    subprocess.run([
        javac, "-encoding", "UTF-8", "--release", "8", "-cp", str(framework),
        "-d", str(classes),
        str(ROOT / "android/src/io/routeweave/app/ProfileAdapter.java"),
        str(ROOT / "android/tests/io/routeweave/app/ProfileAdapterRegression.java"),
        *[str(ROOT / "android/src/io/routeweave/app" / n) for n in ["DomainRules.java","InputFields.java","PacketFlow.java","ConnectionIntent.java","AppTraffic.java","LegacySocketOwner.java","ShortcutGesture.java","SubscriptionChanges.java"]],
        str(ROOT / "android/tests/io/routeweave/app/DomainRulesRegression.java"),
        str(ROOT / "android/tests/io/routeweave/app/AppTrafficRegression.java"),
        str(ROOT / "android/tests/io/routeweave/app/SubscriptionRegression.java"),
    ], check=True)
    subprocess.run([
        java, "-cp", os.pathsep.join([str(classes), str(framework)]),
        "io.routeweave.app.ProfileAdapterRegression",
    ], check=True)

    subprocess.run([java,"-cp",os.pathsep.join([str(classes),str(framework)]),"io.routeweave.app.DomainRulesRegression"],check=True)
    subprocess.run([java,"-cp",os.pathsep.join([str(classes),str(framework)]),"io.routeweave.app.AppTrafficRegression"],check=True)
    subprocess.run([java,"-cp",os.pathsep.join([str(classes),str(framework)]),"io.routeweave.app.SubscriptionRegression"],check=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cache", type=Path, default=Path(tempfile.gettempdir()) / "wayline-android-test")
    run(parser.parse_args().cache)
