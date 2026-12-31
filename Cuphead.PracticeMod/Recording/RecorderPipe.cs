using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace BepInEx.CupheadPracticeMod.Recording;

internal sealed class RecorderPipe {
    // Each attempt owns its encoder and three-frame queue. A finishing run
    // must never occupy the next run's frame slots or delay its FFmpeg startup.
    private sealed class Attempt {
        internal readonly Queue<Action> Commands = new();
        internal readonly int Id;
        internal readonly ReplayBuffer Buffer;
        internal ReplayProcess Encoder;
        internal ReplayAvi Avi;
        internal int Frames;
        internal bool Finishing, Cancelled;
        internal string SaveStamp;

        internal Attempt(int id, int limit) {
            Id = id;
            Buffer = new ReplayBuffer(limit);
        }
    }

    private readonly object gate = new();
    private readonly Queue<string> messages = new();
    private readonly Stack<byte[]> freeFrames = new();
    private readonly string ffmpeg, folder;
    private Attempt active, pending;
    private ReplayBuffer last;
    private int sequence, width, height, workers;
    private bool closing, saving;
    internal volatile bool Ready;
    internal volatile bool Failed;
    internal bool Full { get { lock (gate) return active != null && active.Frames >= 3; } }

    internal static string LocateEncoder() {
        string file = Path.Combine(Paths.GameRootPath, "ffmpeg.exe");
        return File.Exists(file) ? file : null;
    }

    internal RecorderPipe(string ffmpeg) {
        this.ffmpeg = ffmpeg;
        folder = Path.Combine(Paths.GameRootPath, "Recordings");
        new Thread(() => {
            try {
                ReplayProcess.Check(ffmpeg);
                Ready = true;
            } catch (Exception ex) {
                Report("!Recording: " + ex.Message);
                Failed = true;
            }
        }) { IsBackground = true, Name = "Replay check" }.Start();
    }

    private void Report(string line) { lock (messages) messages.Enqueue(line); }
    internal string Poll() { lock (messages) return messages.Count == 0 ? null : messages.Dequeue(); }

    internal void Begin(int w, int h, int outWidth, int outHeight, int fps, int mbps, int rate, int limit, string preset) {
        lock (gate) {
            if (closing) return;
            width = w;
            height = h;
            var run = active = new Attempt(++sequence, limit);
            workers++;
            new Thread(() => {
                try {
                    string scale = $"scale={outWidth}:{outHeight}:force_original_aspect_ratio=decrease:flags=fast_bilinear," +
                        $"pad={outWidth}:{outHeight}:(ow-iw)/2:(oh-ih)/2,setsar=1";
                    // Keep AVI timestamps. A long pause becomes a held picture
                    // instead of thousands of synthetic frames to encode.
                    // Wait for both streams before muxing, even when the next
                    // video packet arrives minutes after the preceding one.
                    run.Encoder = new ReplayProcess(ffmpeg,
                        $"-f avi -i pipe:0 -vf {scale} -vsync 0 -pix_fmt yuv420p -c:v libx264 -preset {preset.ToLowerInvariant()} " +
                        $"-threads 4 -g {2 * fps} -b:v {mbps}M -c:a aac -b:a 160k " +
                        "-max_interleave_delta 0 -frag_duration 2000000 -movflags +frag_keyframe+delay_moov+default_base_moof -f mp4 pipe:1", run.Buffer.Receive);
                    run.Avi = new ReplayAvi(run.Encoder.Input, w, h, fps, rate);
                    Run(run);
                } catch (Exception ex) {
                    lock (gate) {
                        if (!run.Cancelled) {
                            Report("!Replay: " + ex.Message);
                            Report(run.Buffer.Full ? "Replay memory limit reached - recording stopped" : "Recording stopped - encoder error");
                            Report("STOP " + run.Id);
                        }
                    }
                } finally {
                    run.Encoder?.Dispose();
                    lock (gate) {
                        if (active == run) active = null;
                        if (pending == run) pending = null;
                    }
                    run.Buffer.Release();
                    WorkerDone();
                }
            }) { IsBackground = true, Name = "Replay writer" }.Start();
        }
    }

    private void Run(Attempt run) {
        while (true) {
            Action command;
            lock (gate) {
                while (!run.Cancelled && run.Commands.Count == 0 && !run.Finishing) Monitor.Wait(gate);
                if (run.Cancelled) return;
                if (run.Commands.Count == 0) break;
                command = run.Commands.Dequeue();
            }
            command();
        }
        run.Encoder.Finish();
        if (!run.Avi.HasVideo || run.Buffer.Empty) throw new IOException("No complete video frames");
        ReplayBuffer replaced = null;
        lock (gate) {
            // A slower, older run can still own a queued save, but must
            // never replace a newer completed recording.
            if (pending == run && !closing) {
                pending = null;
                run.Buffer.Retain();
                replaced = last;
                last = run.Buffer;
            }
            if (run.SaveStamp != null) StartSave(run.Buffer, run.SaveStamp);
        }
        replaced?.Release();
    }

    internal void Resize(int w, int h) { width = w; height = h; }

    internal byte[] Rent(int size) {
        lock (gate) {
            while (freeFrames.Count > 0) {
                var buffer = freeFrames.Pop();
                if (buffer.Length == size) return buffer;
            }
        }
        return new byte[size];
    }

    internal void Frame(int index, byte[] pixels, byte[] audio, bool nativeBgr = false, string saveOnSuccess = null) {
        lock (gate) {
            var run = active;
            if (run == null || closing) return;
            int w = width, h = height;
            if (pixels != null) run.Frames++;
            else {
                if (pending != null && pending.SaveStamp == null) pending.Cancelled = true;
                active = null;
                pending = run;
                run.Finishing = true;
                run.SaveStamp = saveOnSuccess;
            }
            run.Commands.Enqueue(() => {
                run.Avi.Push(index, pixels, audio, w, h, nativeBgr);
                if (pixels != null) lock (gate) {
                    if (nativeBgr && freeFrames.Count < 3) freeFrames.Push(pixels);
                    run.Frames--;
                }
            });
            Monitor.PulseAll(gate);
        }
    }

    internal void Save(string stamp) {
        lock (gate) {
            if (closing) return;
            if (pending != null) {
                if (pending.SaveStamp == null) pending.SaveStamp = stamp;
                Report("Recording queued for save");
            } else if (last == null) Report("No recording available");
            else if (saving) Report("A recording is already being saved");
            else StartSave(last, stamp);
        }
    }

    private void StartSave(ReplayBuffer replay, string stamp) {
        replay.Retain();
        workers++;
        new Thread(() => {
            lock (gate) {
                while (saving) Monitor.Wait(gate);
                saving = true;
            }
            try {
                Report("Saving recording...");
                ReplayProcess.Export(ffmpeg, folder, stamp, replay);
                Report("Recording saved!");
            } catch (Exception ex) {
                Report("!Saving recording: " + ex.Message);
                Report("Recording save failed - check log");
            } finally {
                replay.Release();
                lock (gate) saving = false;
                WorkerDone();
            }
        }) { IsBackground = true, Name = "Replay save" }.Start();
    }

    private void WorkerDone() {
        lock (gate) {
            workers--;
            Monitor.PulseAll(gate);
        }
    }

    internal void Close(bool quitting) {
        ReplayBuffer release;
        lock (gate) {
            closing = true;
            if (active != null) active.Cancelled = true;
            if (pending != null && pending.SaveStamp == null) pending.Cancelled = true;
            release = last;
            last = null;
            Monitor.PulseAll(gate);
            if (quitting) {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                while (workers > 0 && timer.ElapsedMilliseconds < 3000)
                    Monitor.Wait(gate, Math.Max(1, 3000 - (int)timer.ElapsedMilliseconds));
            }
        }
        release?.Release();
    }
}
