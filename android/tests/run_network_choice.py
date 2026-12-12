"""Exercise Android upstream selection with the JDK; no SDK or phone required."""
from pathlib import Path
import os
import shutil
import subprocess
import tempfile

root = Path(__file__).resolve().parents[2]
home = os.environ.get("JAVA_HOME")
suffix = ".exe" if os.name == "nt" else ""

def tool(name):
    return str(Path(home) / "bin" / (name + suffix)) if home else shutil.which(name)

with tempfile.TemporaryDirectory(prefix="wayline-network-") as directory:
    subprocess.run([tool("javac"), "-encoding", "UTF-8", "--release", "8", "-d", directory,
                    str(root / "android/src/io/routeweave/app/NetworkChoice.java"),
                    str(root / "android/tests/io/routeweave/app/NetworkChoiceRegression.java")], check=True)
    subprocess.run([tool("java"), "-cp", directory, "io.routeweave.app.NetworkChoiceRegression"], check=True)
