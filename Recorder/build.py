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
ZIG = shutil.which("zig") or str(OUT.parent / "recording-sdk" / "zig" / "ziglang" / "zig.exe")


def native():
    src = HERE / "native"
    inputs = [src / name for name in ("capture.h", "d3d.c", "window.m")] + [Path(__file__)]
    targets = [OUT / name for name in ("capture32.dll", "capture64.dll", "capture.dylib")]
    if all(t.exists() and t.stat().st_mtime >= max(i.stat().st_mtime for i in inputs) for t in targets):
        return
    if not Path(ZIG).exists():
        sys.exit("Install Zig 0.13.0 to package native capture or use -p:PackageMod=false for a DLL-only build.")
    env = dict(os.environ, ZIG_GLOBAL_CACHE_DIR=str(OUT.parent / "zig-global"),
               ZIG_LOCAL_CACHE_DIR=str(OUT.parent / "zig-cache"))
    def compile(target, name, output, *flags):
        subprocess.run([ZIG, "cc", "-target", target, "-O3", *flags, str(src / name),
                        "-o", str(output)], cwd=OUT, check=True, env=env)
    for arch, path in zip(("x86", "x86_64"), targets):
        compile(arch + "-windows-gnu", "d3d.c", path, "-shared", "-s")
    for arch, name in (("x86_64", "intel"), ("aarch64", "arm")):
        compile(arch + "-macos", "window.m", OUT / (name + ".dylib"), "-dynamiclib", "-fblocks",
                "-fobjc-arc", "-Wl,-undefined,dynamic_lookup")
    universal(targets[2])


def build():
    OUT.mkdir(parents=True, exist_ok=True)
    native()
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
    universal(targets[1])


def universal(path):
    # Preserve the linker's per-slice ad hoc signature.
    with path.open("wb") as file:
        file.write(struct.pack(">II", 0xcafebabe, 2))
        offset = 16384
        for index, name in enumerate(("intel", "arm")):
            data = (OUT / (name + path.suffix)).read_bytes()
            cpu, subtype = struct.unpack_from("<II", data, 4)
            file.seek(8 + index * 20)
            file.write(struct.pack(">IIIII", cpu, subtype, offset, len(data), 14))
            file.seek(offset)
            file.write(data)
            offset = (file.tell() + 16383) & ~16383
    path.chmod(0o755)


if __name__ == "__main__":
    build()
