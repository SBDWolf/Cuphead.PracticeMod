"""Cross-compile the optional RAM recorder. No FFmpeg binary is shipped."""
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys

HERE = Path(__file__).resolve().parent
OUT = HERE.parent / "obj" / "recording"
GO = shutil.which("go") or str(HERE.parent / "obj" / "recording-sdk" / "go" / "bin" / "go.exe")


def build():
    OUT.mkdir(parents=True, exist_ok=True)
    inputs = [*HERE.glob("*.go"), HERE / "go.mod", Path(__file__)]
    targets = [OUT / name for name in ("recorder.exe", "recorder-macos", "Go-LICENSE.txt")]
    if all(t.exists() and t.stat().st_mtime >= max(i.stat().st_mtime for i in inputs) for t in targets):
        return
    if not Path(GO).exists():
        sys.exit("Install Go 1.22+ to build recording helpers, or use -p:PackageMod=false for a DLL-only build.")
    env = dict(os.environ, CGO_ENABLED="0", GOCACHE=str(OUT.parent / "go-cache"))
    root = subprocess.check_output([GO, "env", "GOROOT"], cwd=HERE, env=env, text=True).strip()
    shutil.copyfile(Path(root) / "LICENSE", targets[2])
    for system, arch, path in (("windows", "amd64", targets[0]), ("darwin", "amd64", OUT / "intel"),
                               ("darwin", "arm64", OUT / "arm")):
        subprocess.run([GO, "build", "-buildvcs=false", "-trimpath", "-ldflags=-s -w", "-o", str(path), "."],
                       check=True, cwd=HERE, env=dict(env, GOOS=system, GOARCH=arch))
    # A universal Mach-O preserves the Go linker's per-slice ad hoc signature.
    with targets[1].open("wb") as file:
        file.write(struct.pack(">II", 0xcafebabe, 2))
        offset = 16384
        for index, name in enumerate(("intel", "arm")):
            data = (OUT / name).read_bytes()
            cpu, subtype = struct.unpack_from("<II", data, 4)
            file.seek(8 + index * 20)
            file.write(struct.pack(">IIIII", cpu, subtype, offset, len(data), 14))
            file.seek(offset)
            file.write(data)
            offset = (file.tell() + 16383) & ~16383
    targets[1].chmod(0o755)


if __name__ == "__main__":
    build()
