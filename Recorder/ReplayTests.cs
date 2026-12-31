// Standalone regression test, compiled with the production recording sources.
using System;
using System.IO;
using System.Threading;
using BepInEx.CupheadPracticeMod.Recording;

namespace BepInEx {
    internal static class Paths {
        internal static string GameRootPath => Environment.CurrentDirectory;
        internal static string BepInExRootPath => Path.Combine(GameRootPath, "BepInEx");
    }
}

internal static class ReplayTests {
    private static void Require(bool ok, string error) {
        if (!ok) throw new Exception(error);
    }

    private static void TestEncoderLookup() {
        // test.py runs us in a fresh temporary directory with FFmpeg on PATH.
        string fallback = Path.Combine(BepInEx.Paths.BepInExRootPath, "ffmpeg");
        Directory.CreateDirectory(fallback);
        File.Open(Path.Combine(fallback, "ffmpeg.exe"), FileMode.CreateNew).Dispose();
        Require(RecorderPipe.LocateEncoder() == null, "Used FFmpeg outside the game folder");
        string local = Path.Combine(BepInEx.Paths.GameRootPath, "ffmpeg.exe");
        File.Open(local, FileMode.CreateNew).Dispose();
        Require(RecorderPipe.LocateEncoder() == local, "Local FFmpeg missing");
    }

    private static void TestKingDice() {
        const string board = "scene_level_dice_palace_main";
        foreach (string name in new[] { "booze", "chips", "cigar", "domino", "rabbit",
                                       "flying_horse", "roulette", "eight_ball", "flying_memory" }) {
            string mini = "scene_level_dice_palace_" + name;
            Require(ReplayScenes.ContinuesKingDice(board, mini, false, true), "Board to " + name);
            Require(ReplayScenes.ContinuesKingDice(mini, board, true, true), "Return from " + name);
            Require(!ReplayScenes.ContinuesKingDice(mini, board, false, true), "Retry joined");
            Require(!ReplayScenes.ContinuesKingDice(board, mini, false, false), "F7 joined");
            Require(!ReplayScenes.ContinuesKingDice(mini, mini, true, true), "Miniboss loop joined");
        }
        Require(!ReplayScenes.ContinuesKingDice(board, board, false, true), "Board retry joined");
        Require(!ReplayScenes.ContinuesKingDice(board, "scene_win", true, true), "Scoreboard treated as level");
        Require(!ReplayScenes.ContinuesKingDice("scene_level_veggies", board, true, true), "Unrelated win joined");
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

    private static void TestAudio(int rate, int fps) {
        var ring = new AudioRing(rate);
        var block = new float[1024];
        int written = 0, read = 0;
        // Alternating mixer timing, a scene load, then a late GPU readback.
        for (int i = 0; i <= 6 * fps; i++) {
            if (i >= fps && i < fps + fps / 2) continue;
            bool finish = i == 6 * fps;
            int now = finish ? 6 * rate : i * rate / fps;
            if (i >= 3 * fps && i < 3 * fps + fps / 4) now = 13 * rate / 4;
            int due = finish ? now + block.Length : now - i % 4 * rate / 250;
            while (written + block.Length <= due) {
                for (int j = 0; j < block.Length; j++) block[j] = ((written + j) % 512 + 1) / 1024f;
                ring.Push(block, 1, written + written / block.Length % 4 * rate / 250);
                written += block.Length;
            }
            int end = (int)(ReplayAvi.AudioEnd(finish ? i : i + 1, fps, finish) * rate / fps);
            if (read == end) continue;
            var data = ring.Take(read, end);
            Require(data != null && data.Length == (end - read) * 4, "Audio gap at " + i);
            for (int j = 0; read < end; j += 4, read++) {
                if (read < rate / 500) continue;
                short expected = (short)(((read % 512 + 1) / 1024f) * 32767f);
                Require(BitConverter.ToInt16(data, j) == expected &&
                    BitConverter.ToInt16(data, j + 2) == expected, "Audio skipped or repeated at " + read);
            }
        }
        Require(read == 6 * rate, "Missing final audio");

        // A missing scene listener should leave one gap. Once the mixer
        // returns, irregular callbacks must not keep creating new gaps.
        int perFrame = rate / fps;
        for (int i = 0; i < fps; i++) ring.Take(read + i * perFrame, read + (i + 1) * perFrame);
        bool resumed = false;
        written = 0;
        for (int i = 1; i <= fps; i++) {
            while (written + block.Length <= i * perFrame - i % 4 * rate / 250) {
                ring.Push(block, 1, 7 * rate + written);
                written += block.Length;
            }
            int end = 7 * rate + i * perFrame - rate / 15;
            var data = ring.Take(end - perFrame, end);
            if (resumed) Require(data != null && data.Length == perFrame * 4 &&
                BitConverter.ToInt16(data, 0) != 0, "Repeated dropout");
            if (end > 7 * rate && data != null) resumed = true;
        }
        Require(resumed, "Mixer never recovered");
    }

    // Audio starts 46 ms late, then the listener disappears for 60 ms.
    // The pulses and white flashes must still coincide at 1s and 3s.
    private static void TestSync(RecorderPipe pipe) {
        const int rate = 48000, fps = 60;
        var ring = new AudioRing(rate);
        var block = new float[1024];
        var black = new byte[160 * 90 * 3];
        var white = new byte[black.Length];
        for (int i = 0; i < white.Length; i++) white[i] = 255;
        int next = 2208, read = 0;
        pipe.Begin(160, 90, 160, 90, fps, 4, rate, 256, "Veryfast");
        for (int i = 0; i <= 240; i++) {
            while (next <= i * 800) {
                for (int j = 0; j < block.Length; j++) {
                    int t = next + j;
                    block[j] = t == rate || t == 3 * rate ? 0.9f : 0f;
                }
                ring.Push(block, 1, next);
                next += block.Length;
                if (next >= 2 * rate && next < 2 * rate + block.Length) next += 2880;
            }
            bool final = i == 240;
            int end = (int)ReplayAvi.AudioEnd(final ? i : i + 1, fps, final) * 800;
            var pcm = ring.Take(read, end);
            while (pipe.Full) Thread.Sleep(1);
            if (final) pipe.Frame(239, null, pcm, saveOnSuccess: "2026-03-04 05-06-12");
            else pipe.Frame(i, i == 60 || i == 180 ? white : black, pcm);
            read = end;
        }
        Wait(pipe, "Recording saved!");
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
        TestEncoderLookup();
        TestKingDice();
        TestMemory();
        TestAudio(48000, 60);
        TestAudio(44100, 30);
        var pipe = new RecorderPipe(args[0]);
        pipe.Save("2026-03-04 05-06-00");
        Wait(pipe, "No recording available");
        pipe.Begin(161, 90, 320, 180, 60, 8, 48000, 256, "Veryfast");
        var rgb = new byte[161 * 90 * 3];
        for (int i = 0; i < rgb.Length; i += 3) rgb[i + (i < rgb.Length / 2 ? 2 : 0)] = 255;
        int sent = 0;
        for (int i = 0; i < 121; i++) {
            if (i >= 18 && i < 48) continue;
            while (pipe.Full) Thread.Sleep(1);
            int end = (int)ReplayAvi.AudioEnd(i + 1, 60, false);
            byte[] pcm = new byte[(end - sent) * 3200];
            for (int n = 0; n < pcm.Length; n += 4) pcm[n+1] = pcm[n+3] = (byte)(100 + 50 * Math.Sin(n * 0.1));
            pipe.Frame(i, rgb, pcm);
            sent = end;
        }
        pipe.Frame(120, null, new byte[(121 - sent) * 3200]);
        pipe.Begin(320, 180, 854, 480, 30, 4, 0, 256, "Ultrafast");
        pipe.Frame(0, new byte[320 * 180 * 3], null, true);
        Require(!Directory.Exists("Recordings"), "Wrote footage before save");
        pipe.Save("2026-03-04 05-06-07");
        Wait(pipe, "Recording saved!");
        pipe.Resize(101, 100);
        var red = new byte[101 * 100 * 3];
        for (int i = 0; i < red.Length; i += 3) red[i] = 255;
        pipe.Frame(15, red, null);
        pipe.Frame(29, null, null, saveOnSuccess: "2026-03-04 05-06-08");
        Wait(pipe, "Recording saved!");

        // A long gap in a finishing run must not fill the next run's queue.
        // Queue saves on both so the older attempt cannot be discarded.
        pipe.Begin(320, 180, 320, 180, 60, 8, 48000, 256, "Veryfast");
        var image = new byte[320 * 180 * 3];
        for (int i = 0; i < 60; i++) {
            while (pipe.Full) Thread.Sleep(1);
            pipe.Frame(i, image, null);
        }
        pipe.Frame(59 + 32942, null, null, saveOnSuccess: "2026-03-04 05-06-09");
        pipe.Begin(101, 100, 320, 180, 60, 8, 0, 256, "Veryfast");
        Require(!pipe.Full, "Inherited previous attempt's queue");
        for (int i = 0; i < 60; i++) {
            while (pipe.Full) Thread.Sleep(1);
            pipe.Frame(i, red, null);
        }
        pipe.Frame(59, null, null, saveOnSuccess: "2026-03-04 05-06-10");
        Wait(pipe, "Recording saved!");
        Wait(pipe, "Recording saved!");
        pipe.Save("2026-03-04 05-06-11");
        Wait(pipe, "Recording saved!");
        TestSync(pipe);
        pipe.Close(true);
        Console.WriteLine("Passed " + (IntPtr.Size * 8) + "-bit buffer and save checks");
    }
}
