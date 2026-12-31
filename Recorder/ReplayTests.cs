// Standalone regression test, compiled with the production recording sources.
using System;
using System.IO;
using System.Threading;
using BepInEx.CupheadPracticeMod.Recording;

namespace BepInEx {
    internal static class Paths {
        internal static string GameRootPath => Environment.CurrentDirectory;
        internal static string BepInExRootPath => GameRootPath;
    }
}

internal static class ReplayTests {
    private static void Require(bool ok, string error) {
        if (!ok) throw new Exception(error);
    }

    private static void TestMemory() {
        var bytes = new byte[2 * 1024 * 1024];
        new Random(42).NextBytes(bytes);
        var previous = new ReplayBuffer(2);
        previous.Receive(new MemoryStream(bytes));
        previous.Retain(); // Save is still reading the previous attempt.
        previous.Release();
        var current = new ReplayBuffer(2);
        try {
            current.Receive(new MemoryStream(bytes, 0, 1));
            throw new Exception("Budget ignored");
        } catch (IOException) {
            Require(current.Full, "Expected budget exhaustion");
        } finally { current.Release(); }

        var saved = new MemoryStream();
        previous.WriteTo(saved);
        previous.Release();
        Require(saved.Length == bytes.Length, "Last full block missing");
        for (int i = 0; i < bytes.Length; i++)
            Require(saved.GetBuffer()[i] == bytes[i], "Data mismatch");
        var tail = new ReplayBuffer(2);
        tail.Receive(new MemoryStream(bytes, 0, bytes.Length - 1));
        saved.SetLength(0);
        tail.WriteTo(saved);
        tail.Release();
        Require(saved.Length == bytes.Length - 1, "Partial block size");
    }

    private static void Wait(RecorderPipe pipe, string message) {
        for (int i = 0; i < 1500; i++) {
            var next = pipe.Poll();
            if (next == message) return;
            if (next != null && next.StartsWith("!")) throw new Exception(next);
            Thread.Sleep(10);
        }
        throw new TimeoutException(message);
    }

    public static void Main(string[] args) {
        TestMemory();
        var pipe = new RecorderPipe(args[0]);
        pipe.Save("2026-03-04 05-06-00");
        Wait(pipe, "No recording available");
        pipe.Begin(161, 90, 320, 180, 60, 8, 48000, 256, "Veryfast");
        var rgb = new byte[161 * 90 * 3];
        for (int i = 0; i < rgb.Length; i += 3) rgb[i + (i < rgb.Length / 2 ? 2 : 0)] = 255;
        byte[] pcm = new byte[3200];
        for (int n = 0; n < pcm.Length; n += 4) pcm[n+1] = pcm[n+3] = (byte)(100 + 50 * Math.Sin(n * 0.1));
        for (int i = 0; i < 121; i++) {
            if (i == 18) continue;
            while (pipe.Full) Thread.Sleep(1);
            pipe.Frame(i, rgb, pcm);
        }
        pipe.Frame(120, null, null);
        pipe.Begin(320, 180, 854, 480, 30, 4, 0, 256, "Ultrafast");
        pipe.Frame(0, new byte[320 * 180 * 3], null, true);
        Require(!Directory.Exists("Recordings"), "Wrote footage before save");
        pipe.Save("2026-03-04 05-06-07");
        Wait(pipe, "Recording saved!");
        pipe.Resize(101, 100);
        pipe.Frame(15, new byte[101 * 100 * 3], null);
        pipe.Frame(29, null, null, saveOnSuccess: "2026-03-04 05-06-08");
        Wait(pipe, "Recording saved!");
        pipe.Close(true);
        Console.WriteLine("Passed " + (IntPtr.Size * 8) + "-bit buffer and save checks");
    }
}
