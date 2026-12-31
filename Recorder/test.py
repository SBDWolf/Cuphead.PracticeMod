"""Run from Windows with dotnet, ffmpeg and ffprobe on PATH."""
import array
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
        assert len(clips) == 6
        sync = clips.pop()
        samples = array.array("h", subprocess.check_output(
            [ffmpeg, "-loglevel", "error", "-i", str(sync), "-vn", "-ac", "1", "-f", "s16le", "-"]))
        pixels = subprocess.check_output(
            [ffmpeg, "-loglevel", "error", "-i", str(sync), "-an", "-vf", "fps=60,scale=2:2",
             "-pix_fmt", "gray", "-f", "rawvideo", "-"])
        flashes = [i for i, pixel in enumerate(pixels[::4]) if pixel > 200]
        assert flashes == [60, 180]
        for i, frame in enumerate(flashes):
            peak = max(range(i * 96000, (i + 1) * 96000), key=lambda n: abs(samples[n]))
            assert abs(samples[peak]) > 1000 and abs(peak - frame * 800) <= 48, (frame, peak)
            print(arch, "audio offset in samples at frame", frame, "=", peak - frame * 800)
        # A missed picture is held until the next timestamp. Check both the
        # encoded picture count and the duration in playback frames.
        cases = [(320, 180, 91, 121, 60), (854, 480, 6, 30, 30),
                 (320, 180, 64, 33002, 60), (320, 180, 60, 60, 60), (320, 180, 60, 60, 60)]
        for clip, (w, h, count, duration, fps) in zip(clips, cases):
            info = json.loads(subprocess.check_output(["ffprobe", "-v", "error", "-show_streams",
                                                       "-of", "json", str(clip)]))["streams"]
            video = info[0]
            assert (video["width"], video["height"], int(video["nb_frames"])) == (w, h, count)
            assert abs(float(video["duration"]) * fps - duration) < .1, (clip, video["duration"])
            assert video["codec_name"] == "h264"
            if clip in (clips[0], clips[2]):
                assert len(info) == 2 and info[1]["codec_name"] == "aac"
                assert abs(float(info[1]["duration"]) - float(video["duration"])) < .05
                if clip == clips[2]:
                    continue
                rgb = subprocess.check_output([ffmpeg, "-loglevel", "error", "-i", str(clip),
                                               "-frames:v", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", "-"])
                assert rgb[(320*40+120)*3] > 200 and rgb[(320*140+120)*3+2] > 200
            else:
                assert len(info) == 1
                if clip != clips[1]:
                    continue
                rgb = subprocess.check_output([ffmpeg, "-loglevel", "error", "-i", str(clip),
                                               "-vf", "fps=30,crop=2:2", "-pix_fmt", "rgb24", "-f", "rawvideo", "-"])
                assert [v > 200 for v in rgb[::12]] == [False] * 15 + [True] * 15
        print(arch, "video, audio, resize and orientation passed")
