using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace BepInEx.CupheadPracticeMod.Recording;

// The writer owns the encoder and completed replay. Level changes and save
// requests are ordered with the frames, without waiting on the Unity thread.
internal sealed class RecorderPipe {
    private readonly Queue<Action> commands = new();
    private readonly Queue<string> messages = new();
    private readonly Stack<byte[]> freeFrames = new();
    private readonly Thread writer;
    private readonly string ffmpeg, folder;
    private Thread saving;
    private bool closing;
    private int frames, sequence, width, height;
    private ReplayBuffer current, last;
    private ReplayProcess encoder;
    private ReplayAvi avi;
    internal volatile bool Ready;
    internal volatile bool Failed;
    internal bool Full { get { lock (commands) return frames >= 3; } }

    internal static string LocateEncoder() {
        var dirs = new List<string> { Paths.GameRootPath, Path.Combine(Paths.BepInExRootPath, "ffmpeg") };
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
        foreach (var dir in dirs) {
            try {
                string path = dir.Trim().Trim('"');
                if (!Path.IsPathRooted(path)) continue;
                string file = Path.Combine(path, "ffmpeg.exe");
                if (File.Exists(file)) return file;
            } catch (ArgumentException) { }
        }
        return null;
    }

    internal RecorderPipe(string ffmpeg) {
        this.ffmpeg = ffmpeg;
        folder = Path.Combine(Paths.GameRootPath, "Recordings");
        writer = new Thread(Run) { IsBackground = true, Name = "Replay writer" };
        writer.Start();
    }

    private void Run() {
        try {
            ReplayProcess.Check(ffmpeg);
            Ready = true;
            while (true) {
                Action command;
                lock (commands) {
                    while (commands.Count == 0 && !closing) Monitor.Wait(commands);
                    if (commands.Count == 0) break;
                    command = commands.Dequeue();
                }
                command();
            }
        } catch (Exception ex) {
            Report("!Recording: " + ex.Message);
            Failed = true;
        } finally {
            lock (commands) {
                closing = true;
                commands.Clear();
                freeFrames.Clear();
            }
            ReleaseAttempt();
            last?.Release();
            saving?.Join();
        }
    }

    private void ReleaseAttempt() {
        avi = null;
        encoder?.Dispose();
        encoder = null;
        current?.Release();
        current = null;
    }

    private void Abort(Exception error) {
        bool full = current != null && current.Full;
        ReleaseAttempt();
        Report("!Replay: " + error.Message);
        Report(full ? "Replay memory limit reached - recording stopped" : "Recording stopped - encoder error");
        Report("STOP " + sequence);
    }

    private void Report(string line) { lock (messages) messages.Enqueue(line); }
    internal string Poll() { lock (messages) return messages.Count == 0 ? null : messages.Dequeue(); }

    private void Send(Action command) {
        lock (commands) {
            if (closing) return;
            commands.Enqueue(command);
            Monitor.Pulse(commands);
        }
    }

    internal void Begin(int w, int h, int outWidth, int outHeight, int fps, int mbps, int rate, int limit, string preset) {
        Send(() => {
            sequence++;
            width = w;
            height = h;
            try {
                current = new ReplayBuffer(limit);
                string scale = $"scale={outWidth}:{outHeight}:force_original_aspect_ratio=decrease:flags=fast_bilinear," +
                    $"pad={outWidth}:{outHeight}:(ow-iw)/2:(oh-ih)/2,setsar=1,fps={fps}";
                encoder = new ReplayProcess(ffmpeg,
                    $"-f avi -i pipe:0 -vf {scale} -pix_fmt yuv420p -c:v libx264 -preset {preset.ToLowerInvariant()} " +
                    $"-threads 4 -g {2 * fps} -b:v {mbps}M -c:a aac -b:a 160k " +
                    "-movflags +frag_keyframe+delay_moov+default_base_moof -f mp4 pipe:1", current.Receive);
                avi = new ReplayAvi(encoder.Input, w, h, fps, rate);
            } catch (Exception ex) { Abort(ex); }
        });
    }

    internal void Resize(int w, int h) => Send(() => { width = w; height = h; });

    internal byte[] Rent(int size) {
        lock (commands) {
            while (freeFrames.Count > 0) {
                var buffer = freeFrames.Pop();
                if (buffer.Length == size) return buffer;
            }
        }
        return new byte[size];
    }

    internal void Frame(int index, byte[] pixels, byte[] audio, bool nativeBgr = false, string saveOnSuccess = null) {
        if (pixels != null) lock (commands) frames++;
        Send(() => {
            try {
                if (avi == null) return;
                avi.Push(index, pixels, audio, width, height, nativeBgr);
                if (pixels != null) return;
                encoder.Finish();
                if (!avi.HasVideo || current.Empty) throw new IOException("No complete video frames");
                last?.Release();
                last = current;
                current = null;
                ReleaseAttempt();
                if (saveOnSuccess != null) StartSave(saveOnSuccess);
            } catch (Exception ex) { Abort(ex); }
            finally {
                if (pixels != null) lock (commands) {
                    if (nativeBgr && freeFrames.Count < 3) freeFrames.Push(pixels);
                    frames--;
                }
            }
        });
    }

    internal void Save(string stamp) => Send(() => StartSave(stamp));

    private void StartSave(string stamp) {
        if (last == null) { Report("No recording available"); return; }
        if (saving != null && saving.IsAlive) { Report("A recording is already being saved"); return; }
        ReplayBuffer replay = last;
        replay.Retain();
        Report("Saving recording...");
        saving = new Thread(() => {
            try {
                ReplayProcess.Export(ffmpeg, folder, stamp, replay);
                Report("Recording saved!");
            } catch (Exception ex) {
                Report("!Saving recording: " + ex.Message);
                Report("Recording save failed - check log");
            } finally { replay.Release(); }
        }) { IsBackground = true, Name = "Replay save" };
        saving.Start();
    }

    internal void Close(bool quitting) {
        lock (commands) {
            closing = true;
            Monitor.Pulse(commands);
        }
        if (quitting) writer.Join(3000);
    }
}
