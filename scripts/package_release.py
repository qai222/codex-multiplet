"""Include runtime notices and verify the portable Windows release archive."""

import json
import re
import shutil
import struct
import sys
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo


root, stage = (Path(arg).resolve() for arg in sys.argv[1:3])
app = stage / "app"
archive = stage / sys.argv[3]
output = Path(sys.argv[4])

# Copy the notices from the exact runtime and host packages used by publish.
assets = json.loads(
    (stage / "artifacts/obj/CodexMultiplet/project.assets.json").read_text()
)
dependencies = assets["project"]["frameworks"]["net10.0-windows"]["downloadDependencies"]
versions = {
    dependency["name"].lower(): dependency["version"].split(",")[0].lstrip("[")
    for dependency in dependencies
}
package_notices = {
    "microsoft.netcore.app.runtime.win-x64": (
        "LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"
    ),
    "microsoft.netcore.app.host.win-x64": (
        "LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"
    ),
    "microsoft.windowsdesktop.app.runtime.win-x64": ("LICENSE",),
}
for package, notices in package_notices.items():
    folders = [Path(folder) / package / versions[package] for folder in assets["packageFolders"]]
    package_folder = next(folder for folder in folders if folder.is_dir())
    for notice in notices:
        shutil.copyfile(package_folder / notice, app / f"{package}.{notice}")

required = {
    "CodexMultiplet.exe", "CodexMultiplet.dll", "CodexMultiplet.deps.json",
    "CodexMultiplet.runtimeconfig.json", "coreclr.dll", "System.Windows.Forms.dll",
    "VirtualDesktopAccessor.dll", "VirtualDesktopAccessor.LICENSE.txt", "LICENSE", "README.md",
}
files = sorted(path for path in app.rglob("*") if path.is_file())
names = {path.relative_to(app).as_posix() for path in files}
directories = {parent.as_posix() for name in names for parent in Path(name).parents
               if parent != Path(".")}
missing = required - names
if missing:
    raise SystemExit(f"Missing release files: {', '.join(sorted(missing))}")


def check_output(complete=False):
    if output.is_symlink() or (output.exists() and not output.is_dir()):
        raise SystemExit("Release destination must be a regular directory")
    existing = set()
    for path in output.rglob("*"):
        name = path.relative_to(output).as_posix()
        if path.is_symlink() or not (
            (name in names and path.is_file()) or (name in directories and path.is_dir())
        ):
            raise SystemExit(f"Unexpected entry in release destination: {name}")
        if path.is_file():
            existing.add(name)
    if complete and existing != names:
        raise SystemExit("Release destination is missing verified archive files")


check_output()

for name in ("CodexMultiplet.exe", "VirtualDesktopAccessor.dll", "coreclr.dll"):
    data = (app / name).read_bytes()
    pe_offset = struct.unpack_from("<I", data, 0x3C)[0]
    if data[:2] != b"MZ" or data[pe_offset:pe_offset + 6] != b"PE\x00\x00\x64\x86":
        raise SystemExit(f"Expected Windows x64 PE binary: {name}")

local_paths = {str(path) for path in (root, stage, Path.home()) if path != Path("/")}
local_paths |= {path.replace("/", "\\") for path in local_paths}
private_bytes = [path.lower().encode(encoding) for path in local_paths
                 for encoding in ("utf-8", "utf-16-le")]
home_pattern = r"(?:/home/|/mnt/[a-z]/users/|[a-z]:[/\\]users[/\\])[^/\\\x00-\x1f]+[/\\]"
home_path = re.compile(home_pattern.encode(), re.I)
wide_home_path = re.compile(home_pattern, re.I)
wide_prefixes = [prefix.encode("utf-16-le") for prefix in ("/home/", "users")]


def contains_home_path(data, lower):
    if home_path.search(data):
        return True
    if any(prefix in lower for prefix in wide_prefixes):
        # Strings may start at either byte alignment inside PE resources.
        return any(wide_home_path.search(data[offset:].decode("utf-16-le", errors="replace"))
                   for offset in (0, 1))
    return False

# The hash-pinned upstream helper has its own upstream source paths. Verify our
# local paths in all files and reject other home-directory paths in our package.
with ZipFile(archive, "w", compression=ZIP_DEFLATED, compresslevel=9) as package:
    for path in files:
        name = path.relative_to(app).as_posix()
        if path.suffix.lower() == ".pdb":
            raise SystemExit(f"Debug symbol file in release: {name}")
        data = path.read_bytes()
        lower = data.lower()
        if any(private in lower for private in private_bytes):
            raise SystemExit(f"Local build path in release file: {name}")
        if name != "VirtualDesktopAccessor.dll" and contains_home_path(data, lower):
            raise SystemExit(f"Home-directory path in release file: {name}")

        # Stable entry order, timestamps and file modes make rebuilds comparable.
        entry = ZipInfo(name, date_time=(1980, 1, 1, 0, 0, 0))
        entry.external_attr = 0o100644 << 16
        package.writestr(entry, data, compress_type=ZIP_DEFLATED, compresslevel=9)

with ZipFile(archive) as package:
    if set(package.namelist()) != names or package.testzip() is not None:
        raise SystemExit("Archive contents failed verification")

check_output()
output.mkdir(parents=True, exist_ok=True)
for path in files:
    destination = output / path.relative_to(app)
    destination.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(path, destination)
check_output(complete=True)
print(f"Verified {len(files)} Windows x64 release files")
