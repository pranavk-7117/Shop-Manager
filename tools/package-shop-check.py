"""Build an offline Windows USB kit from the verified desktop archive and release smoke build."""
from hashlib import sha256
from pathlib import Path
import os
import argparse
import subprocess
from zipfile import ZipFile, ZIP_DEFLATED

root = Path(__file__).resolve().parents[1]
artifacts = root / "artifacts"
parser = argparse.ArgumentParser()
parser.add_argument("--platform", choices=["x86", "x64"], default="x86")
arch = parser.parse_args().platform
release = artifacts / f"GarmentManager-Windows7-{arch}-v20261217r1.zip"
smoke = root / f"tests/desktop/bin/{arch}/Release"
output = artifacts / "GarmentManager-Shop-PC-x86-v20261217r1.zip"
if arch == "x64":
    output = artifacts / "GarmentManager-Shop-PC-x64-v20261217r1.zip"
expected = "083e3247878584aab5d3437d603bed5f03a38f108fb4af88c266ddd0c9ff3922" if arch == "x64" else "72a686ed9e2cf426513c2689fd814277a4a44b614952f3b698e7b9b91173409f"
if sha256(release.read_bytes()).hexdigest() != expected:
    raise ValueError("Unexpected desktop archive")
with ZipFile(release) as desktop:
    files = {"Desktop/" + name: desktop.read(name) for name in desktop.namelist()}
for name in ("System.Data.SQLite.dll", "e_sqlite3.dll", "GarmentManager.DatabaseSmokeTest.exe"):
    data = (smoke / name).read_bytes()
    if name.endswith(".dll") and files["Desktop/" + name] != data:
        raise ValueError("SQLite mismatch for " + name)
    files["Check/" + name] = data
env = os.environ.copy()
env.pop("GM_EXCHANGE_FIXTURE", None)
test = subprocess.run(["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
                       str(root / "tests/desktop/TestScanner.ps1"), "-Platform", arch],
                      env=env, check=True, stdout=subprocess.PIPE, text=True)
print(test.stdout)
scanner = Path(test.stdout.split("Verified test executable: ")[-1].strip()).resolve()
if not scanner.is_relative_to(root / ".task-temp") or scanner.name != "GarmentManager.exe":
    raise ValueError("Unexpected scanner test build path")
for name in ("System.Data.SQLite.dll", "e_sqlite3.dll"):
    if (scanner.parent / name).read_bytes() != files["Check/" + name]:
        raise ValueError("WPF test SQLite mismatch")
files["Check/ScannerCheck.exe"] = scanner.read_bytes()
for name, source in (("0-START-HERE.txt", "shop-start.txt"), ("1-Check-PC.cmd", "check-shop-pc.cmd"),
                     ("Desktop/tools/collect-system-info.cmd", "collect-system-info.cmd"),
                     ("Desktop/tools/collect-system-info.ps1", "collect-system-info.ps1")):
    files[name] = (root / "tools" / source).read_text(encoding="ascii").replace("\n", "\r\n").encode("ascii")
if arch == "x64":
    files["0-START-HERE.txt"] = files["0-START-HERE.txt"].replace(
        b"existing x64 installation to x86", b"existing x86 installation to x64"
    ).replace(b"x86 TEST KIT", b"x64 TEST KIT").replace(b"matching x86", b"matching x64")
    files["1-Check-PC.cmd"] = files["1-Check-PC.cmd"].replace(b"Manager x86", b"Manager x64")
with ZipFile(output, "x", ZIP_DEFLATED) as kit:
    for name, data in files.items():
        kit.writestr(name, data)
with ZipFile(output) as kit:
    if kit.testzip() or any(kit.read(name) != data for name, data in files.items()):
        raise ValueError("Kit verification failed")
print(sha256(output.read_bytes()).hexdigest(), output.name, sep="  ")

