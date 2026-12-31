"""Run from Windows with dotnet, ffmpeg and ffprobe on PATH."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "Cuphead.PracticeMod" / "Recording"
sdk = subprocess.check_output(["dotnet", "--list-sdks"], text=True).splitlines()[-1]
version, base = sdk.split(" [")
compiler = Path(base.rstrip("]")) / version / "Roslyn/bincore/csc.dll"
framework = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework/v4.0.30319"
ffmpeg = shutil.which("ffmpeg")
if not ffmpeg:
    raise SystemExit("Install FFmpeg first")

for arch in ("x86", "x64"):
    with tempfile.TemporaryDirectory() as tmp:
        exe = Path(tmp) / "ReplayTests.exe"
        subprocess.run(["dotnet", str(compiler), "-nologo", "-optimize+", "-platform:" + arch,
                        *("-r:" + str(framework / name) for name in ("mscorlib.dll", "System.dll", "System.Core.dll")),
                        "-out:" + str(exe), str(ROOT / "Recorder/ReplayTests.cs"),
                        str(SRC / "RecorderPipe.cs"),
                        *(str(src) for src in SRC.glob("Replay*.cs"))], check=True)
        subprocess.run([str(exe), ffmpeg], cwd=tmp, timeout=60, check=True)
        clips = sorted((Path(tmp) / "Recordings").glob("*.mp4"))
        assert len(clips) == 2
        for clip, dims in zip(clips, [(320, 180, 121), (854, 480, 30)]):
            info = json.loads(subprocess.check_output(["ffprobe", "-v", "error", "-show_streams",
                                                       "-of", "json", str(clip)]))["streams"]
            video = info[0]
            assert (video["width"], video["height"], int(video["nb_frames"])) == dims
            assert video["codec_name"] == "h264"
            if clip == clips[0]:
                assert len(info) == 2 and info[1]["codec_name"] == "aac"
                assert abs(float(info[1]["duration"]) - float(video["duration"])) < .05
                rgb = subprocess.check_output([ffmpeg, "-loglevel", "error", "-i", str(clip),
                                               "-frames:v", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", "-"])
                assert rgb[(320*40+120)*3] > 200 and rgb[(320*140+120)*3+2] > 200
            else:
                assert len(info) == 1
                rgb = subprocess.check_output([ffmpeg, "-loglevel", "error", "-i", str(clip),
                                               "-vf", "crop=2:2", "-pix_fmt", "rgb24", "-f", "rawvideo", "-"])
                assert [v > 200 for v in rgb[::12]] == [False] * 15 + [True] * 15
        print(arch, "video, audio, resize and orientation passed")
