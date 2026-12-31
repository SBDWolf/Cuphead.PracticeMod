"""Build release ZIPs from explicit inputs, even if out/ contains an older release."""
import argparse
import subprocess
import sys
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "out"
LOADERS = ROOT / "BepInEx"
PLUGINS = "BepInEx/plugins/"
RECORDER = "BepInEx/recording/"


def package(game, version, platform, files):
    helper = ROOT / "obj" / "recording"
    files[RECORDER + "Go-LICENSE.txt"] = helper / "Go-LICENSE.txt"
    if platform != "macOS":
        files[RECORDER + "recorder.exe"] = helper / "recorder.exe"
        capture = "capture64.dll" if game == "1.3+" else "capture32.dll"
        files[RECORDER + capture] = helper / capture
    if platform != "Windows" and game != "1.0":
        files[RECORDER + "recorder-macos"] = helper / "recorder-macos"
        files[RECORDER + "capture.dylib"] = helper / "capture.dylib"
    folder = OUT / f"{platform}_Cuphead_v{game}"
    archive = OUT / f"Cuphead_v{game}_PracticeMode_v{version}_{platform}.zip"
    with ZipFile(archive.with_suffix(".tmp"), "w", ZIP_DEFLATED) as z:
        for name, source in sorted(files.items()):
            data = source.read_bytes()
            executable = name in ("run_bepinex.sh", RECORDER + "recorder-macos")
            if name == "run_bepinex.sh":
                data = data.replace(b"\r\n", b"\n")
            dest = folder / name
            dest.parent.mkdir(parents=True, exist_ok=True)
            dest.write_bytes(data)
            mode = 0o755 if executable else 0o644
            if executable:
                dest.chmod(mode)
            # Windows Compress-Archive can produce literal backslashes on Unix.
            entry = ZipInfo(name)
            entry.create_system = 3
            entry.external_attr = (0o100000 | mode) << 16
            z.writestr(entry, data, compress_type=ZIP_DEFLATED)
    archive.with_suffix(".tmp").replace(archive)
    print(archive.name)


def standalone(loader, names, plugin):
    files = {name: loader / name for name in names}
    for path in (loader / "BepInEx/core").iterdir():
        if path.suffix in (".dll", ".xml"):
            files[path.relative_to(loader).as_posix()] = path
    files[PLUGINS + "ConfigurationManager.dll"] = loader / PLUGINS / "ConfigurationManager.dll"
    files[PLUGINS + plugin.name] = plugin
    if plugin.with_suffix(".pdb").is_file():
        files[PLUGINS + plugin.stem + ".pdb"] = plugin.with_suffix(".pdb")
    return files


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("game", choices=["1.0", "1.1", "1.2", "1.3+"])
    parser.add_argument("version")
    parser.add_argument("plugin", type=Path)
    args = parser.parse_args()
    subprocess.run([sys.executable, str(ROOT / "Recorder" / "build.py")], check=True)
    OUT.mkdir(exist_ok=True)
    windows = LOADERS / ("BepInEx_x64" if args.game == "1.3+" else "BepInEx_x86")
    files = standalone(windows, ["winhttp.dll", "doorstop_config.ini", "Cuphead_Vanilla.bat"], args.plugin)
    package(args.game, args.version, "Windows", files)
    # GiB and other existing BepInEx 5 installations supply their own loader.
    package(args.game, args.version, "PluginsOnly",
            {name: path for name, path in files.items() if name.startswith(PLUGINS) and name.endswith(".dll")})
    if args.game != "1.0":
        mac = standalone(LOADERS / "BepInEx_unix",
                         ["run_bepinex.sh", "libdoorstop.dylib", ".doorstop_version", "changelog.txt"], args.plugin)
        package(args.game, args.version, "macOS", mac)


if __name__ == "__main__":
    main()
