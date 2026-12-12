"""Run the Android session admission regression without an emulator."""
from pathlib import Path
import os,subprocess,tempfile
root=Path(__file__).resolve().parents[2]
home=Path(os.environ['JAVA_HOME'])
with tempfile.TemporaryDirectory(prefix='wayline-sessions-') as folder:
 subprocess.run([str(home/'bin/javac.exe') if os.name=='nt' else str(home/'bin/javac'),'-encoding','UTF-8','--release','8','-d',folder,str(root/'android/src/io/routeweave/app/ProfileSessions.java'),str(root/'android/tests/io/routeweave/app/ProfileSessionsRegression.java')],check=True)
 subprocess.run([str(home/'bin/java.exe') if os.name=='nt' else str(home/'bin/java'),'-cp',folder,'io.routeweave.app.ProfileSessionsRegression'],check=True)
