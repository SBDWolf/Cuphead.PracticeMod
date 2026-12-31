using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace BepInEx.CupheadPracticeMod.Recording;

// Drain both output pipes concurrently with the AVI writer. A failed reader
// must terminate FFmpeg or its blocked stdin can stall every later attempt.
internal sealed class ReplayProcess : IDisposable {
    private readonly Process process;
    private readonly Thread reader, errors;
    private Exception failure;
    private string error;
    internal Stream Input { get; }

    internal ReplayProcess(string exe, string args, Action<Stream> receive = null) {
        process = new Process {
            StartInfo = new ProcessStartInfo(exe, "-hide_banner -loglevel error -nostdin " + args) {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = receive != null,
                RedirectStandardError = true
            }
        };
        try {
            process.Start();
            try { process.PriorityClass = ProcessPriorityClass.BelowNormal; }
            catch (Exception) { /* Older Mono/Wine can lack process priority support. */ }
            Input = process.StandardInput.BaseStream;
            errors = StartThread(() => {
                string line;
                while ((line = process.StandardError.ReadLine()) != null)
                    if (error == null) error = line;
            });
            if (receive != null) reader = StartThread(() => receive(process.StandardOutput.BaseStream));
        } catch {
            Dispose();
            throw;
        }
    }

    private Thread StartThread(Action work) {
        Thread thread = new Thread(() => {
            try { work(); }
            catch (Exception ex) {
                failure = ex;
                Kill();
            }
        }) { IsBackground = true };
        thread.Start();
        return thread;
    }

    internal void Finish() {
        Input.Close();
        if (!process.WaitForExit(15000)) throw new IOException("FFmpeg timed out");
        reader?.Join();
        errors.Join();
        if (failure != null) throw failure;
        if (process.ExitCode != 0) throw new IOException(error ?? "FFmpeg exited with code " + process.ExitCode);
    }

    private void Kill() {
        try { if (!process.HasExited) process.Kill(); } catch { }
    }

    public void Dispose() {
        Kill();
        Input?.Dispose();
        reader?.Join();
        errors?.Join();
        process.Dispose();
    }

    internal static void Check(string exe) {
        string encoders = null;
        using var probe = new ReplayProcess(exe, "-encoders", output => {
            using var text = new StreamReader(output);
            encoders = text.ReadToEnd();
        });
        probe.Finish();
        if (!encoders.Contains(" libx264 ") || !encoders.Contains(" aac "))
            throw new IOException("FFmpeg with libx264 and AAC required");
    }

    internal static void Export(string exe, string folder, string stamp, ReplayBuffer replay) {
        Directory.CreateDirectory(folder);
        string destination = Path.Combine(folder, stamp + ".mp4");
        if (File.Exists(destination)) throw new IOException("Recording already exists");
        string temp = Path.Combine(folder, ".saving-" + Guid.NewGuid().ToString("N") + ".mp4");
        try {
            using var save = new ReplayProcess(exe, "-n -i pipe:0 -c copy \"" + temp + "\"");
            replay.WriteTo(save.Input);
            save.Finish();
            File.Move(temp, destination);
        } finally {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
