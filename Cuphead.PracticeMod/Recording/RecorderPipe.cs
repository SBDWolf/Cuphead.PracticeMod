using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace BepInEx.CupheadPracticeMod.Recording;

// Only the writer touches the binary stream. Never wait for the pipe or the
// encoder on the Unity thread, including when a new attempt starts immediately.
internal sealed class RecorderPipe {
    private readonly Queue<Action<BinaryWriter>> commands = new();
    private readonly Queue<string> messages = new();
    private readonly Stack<byte[]> freeFrames = new();
    private readonly Thread writer;
    private readonly Process process;
    private bool closing;
    private int frames;
    internal volatile bool Ready;
    internal volatile bool Failed;
    internal bool Full { get { lock (commands) return frames >= 3; } }

    internal static string Root {
        get {
            string root = Paths.GameRootPath;
            for (var dir = new DirectoryInfo(root); dir != null; dir = dir.Parent)
                if (dir.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) return dir.Parent.FullName;
            return root;
        }
    }

    private static bool Windows => Path.DirectorySeparatorChar == '\\';
    internal static string Helper => Path.Combine(Path.Combine(Paths.BepInExRootPath, "recording"),
        Windows ? "recorder.exe" : "recorder-macos");

    internal static string LocateEncoder() {
        string exe = Windows ? "ffmpeg.exe" : "ffmpeg";
        var dirs = new List<string> { Root, Path.Combine(Paths.BepInExRootPath, "ffmpeg") };
        if (!Windows) dirs.AddRange(new[] { "/opt/homebrew/bin", "/usr/local/bin" });
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
        foreach (var dir in dirs) {
            try {
                string path = dir.Trim().Trim('"');
                if (!Path.IsPathRooted(path)) continue;
                string file = Path.Combine(path, exe);
                if (File.Exists(file)) return file;
            } catch (ArgumentException) { }
        }
        return null;
    }

    internal RecorderPipe(string ffmpeg) {
        var info = new ProcessStartInfo(Helper) {
            WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            Arguments = Quote(ffmpeg) + " " + Quote(Path.Combine(Root, "Recordings"))
        };
        if (!Windows) {
            info.EnvironmentVariables.Remove("DYLD_INSERT_LIBRARIES");
            info.EnvironmentVariables.Remove("LD_PRELOAD");
        }
        process = new Process { StartInfo = info };
        writer = new Thread(Run) { IsBackground = true, Name = "Recording pipe" };
        writer.Start();
    }

    private static string Quote(string path) => "\"" + path.Replace("\"", "\\\"") + "\"";

    private void Run() {
        try {
            process.Start();
            new Thread(Receive) { IsBackground = true }.Start();
            new Thread(ReadErrors) { IsBackground = true }.Start();
            using (var stream = new BinaryWriter(process.StandardInput.BaseStream)) {
                while (true) {
                    Action<BinaryWriter> command;
                    lock (commands) {
                        while (commands.Count == 0 && !closing) Monitor.Wait(commands);
                        if (commands.Count == 0) break;
                        command = commands.Dequeue();
                    }
                    command(stream);
                    stream.Flush();
                }
                stream.Write((byte)'Q');
            }
            if (!process.WaitForExit(15000)) process.Kill();
        } catch (Exception ex) {
            Report("!Recording helper: " + ex.Message);
            try { process.Kill(); } catch { }
            Failed = true;
        } finally {
            process.Close();
        }
    }

    private void Receive() {
        try {
            string line;
            while ((line = process.StandardOutput.ReadLine()) != null) {
                if (line == "READY") Ready = true;
                else Report(line);
            }
        } catch (Exception ex) { Report("!" + ex.Message); }
        lock (commands) {
            if (!closing) Failed = true;
            closing = true;
            Monitor.Pulse(commands);
        }
    }

    private void ReadErrors() {
        try {
            string line;
            while ((line = process.StandardError.ReadLine()) != null) Report("!" + line);
        } catch (Exception ex) { Report("!" + ex.Message); }
    }

    private void Report(string line) { lock (messages) if (messages.Count < 32) messages.Enqueue(line); }
    internal string Poll() { lock (messages) return messages.Count == 0 ? null : messages.Dequeue(); }

    private void Send(Action<BinaryWriter> command) {
        lock (commands) {
            if (closing) return;
            commands.Enqueue(command);
            Monitor.Pulse(commands);
        }
    }

    internal void Begin(int width, int height, int outWidth, int outHeight, int fps, int mbps, int rate, int limit, byte preset) {
        Send(w => {
            w.Write((byte)'P');
            w.Write(preset);
            w.Write(width); w.Write(height); w.Write(outWidth); w.Write(outHeight);
            w.Write(fps); w.Write(mbps); w.Write(rate); w.Write(limit);
        });
    }

    internal void Resize(int width, int height) => Send(w => {
        w.Write((byte)'R');
        w.Write(width); w.Write(height);
    });

    internal byte[] Rent(int size) {
        lock (commands) {
            while (freeFrames.Count > 0) {
                var buffer = freeFrames.Pop();
                if (buffer.Length == size) return buffer;
            }
        }
        return new byte[size];
    }

    internal void Frame(int index, byte[] pixels, byte[] audio, bool recycle = false) {
        if (pixels != null) lock (commands) frames++;
        Send(w => {
            w.Write((byte)(pixels == null ? 'E' : 'F'));
            w.Write(index); w.Write(audio?.Length ?? 0);
            if (audio != null) w.Write(audio);
            if (pixels != null) {
                w.Write(pixels);
                lock (commands) {
                    if (recycle && freeFrames.Count < 3) freeFrames.Push(pixels);
                    frames--;
                }
            }
        });
    }

    internal void Save(string stamp) => Send(w => {
        w.Write((byte)'S');
        w.Write(Encoding.ASCII.GetBytes(stamp));
    });

    internal void Close(bool quitting) {
        lock (commands) {
            closing = true;
            Monitor.Pulse(commands);
        }
        // Let an explicit save drain on game exit, but never stall a level.
        if (quitting) writer.Join(3000);
    }
}
