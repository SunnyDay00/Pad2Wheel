"""Stage locally verified flash files for a Windows build. No device access."""
import argparse
import hashlib
from pathlib import Path
import re
import zipfile

app = Path(__file__).resolve().parents[1] / "desktop-v1"
target = app / "Matrix"
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("archive", type=Path, help="official esptool-v4.8.1-win64.zip")
parser.add_argument("image", type=Path, nargs="?", default=target / "MatrixGyro.bin",
                    help="reviewed firmware, defaults to the image shipped with the desktop app")
args = parser.parse_args()
pins = dict(re.findall(r'const string (Firmware|Tool)="([0-9a-f]{64})"', (app / "MatrixCore.cs").read_text(encoding="utf8")))
with zipfile.ZipFile(args.archive) as archive:
    files = {"esptool.exe": archive.read("esptool-win64/esptool.exe"),
             "LICENSE": archive.read("esptool-win64/LICENSE"),
             "MatrixGyro.bin": args.image.read_bytes()}
for key, name in [("Firmware", "MatrixGyro.bin"), ("Tool", "esptool.exe")]:
    if hashlib.sha256(files[name]).hexdigest() != pins[key]:
        raise SystemExit("Unexpected SHA256 for " + name + ". Check source and version.")
target.mkdir(exist_ok=True)
for name, content in files.items():
    if name == "MatrixGyro.bin" and args.image.resolve() == (target / name).resolve():
        continue
    (target / name).write_bytes(content)
print("Verified and staged:", target)
