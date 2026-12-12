"""Test Android hop app routing without a phone, SDK download or network access."""
from pathlib import Path
import os
import shutil
import subprocess
import tempfile

root=Path(__file__).resolve().parents[2]
home=os.environ.get('JAVA_HOME')
suffix='.exe' if os.name=='nt' else ''
def tool(name):
    return str(Path(home)/'bin'/(name+suffix)) if home else shutil.which(name)
with tempfile.TemporaryDirectory(prefix='wayline-hop-rules-') as directory:
    files=[root/'android/src/io/routeweave/app'/name for name in ['HopPolicy.java','LegacySocketOwner.java']]
    files.append(root/'android/tests/io/routeweave/app/HopPolicyRegression.java')
    subprocess.run([tool('javac'),'-encoding','UTF-8','--release','8','-d',directory,*map(str,files)],check=True)
    subprocess.run([tool('java'),'-cp',directory,'io.routeweave.app.HopPolicyRegression'],check=True)
