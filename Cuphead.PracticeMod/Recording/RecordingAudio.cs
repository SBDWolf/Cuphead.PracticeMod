using System;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Recording;

// Listener tap only. No Unity calls, locks, allocations or writes to the
// game's samples on the mixer thread. Single writer, single reader.
internal sealed class RecordingAudio : MonoBehaviour {
    internal volatile AudioRing Target;
    private void OnAudioFilterRead(float[] data, int channels) => Target?.Push(data, channels);
}

internal sealed class AudioRing {
    private readonly short[] samples;
    private volatile int written;
    private int consumed;
    internal bool HeardAudio => written != 0;

    internal AudioRing(int rate) { samples = new short[rate * 4]; }

    private static short Pcm(float v) => (short)(Math.Max(-1f, Math.Min(1f, v)) * 32767f);

    public void Push(float[] data, int channels) {
        if (channels <= 0) return;
        int pos = written;
        for (int i = 0; i + channels <= data.Length; i += channels) {
            int at = pos % samples.Length;
            samples[at] = Pcm(data[i]);
            samples[at + 1] = Pcm(data[channels == 1 ? i : i + 1]);
            pos += 2;
        }
        written = pos;
    }

    // Keep a small cushion for DSP block jitter. Silence fills any missing
    // time during loads or pauses, without shifting later footage.
    internal byte[] Take(long frames, int rate) {
        int end = written;
        int count = (int)Math.Min(frames, rate * 2L) * 2;
        consumed = Math.Max(consumed, end - Math.Min(samples.Length, count + rate / 5));
        int available = Math.Min(end - consumed, count);
        if (available <= 0) return null;
        var bytes = new byte[available * 2];
        int start = consumed % samples.Length;
        int first = Math.Min(samples.Length - start, available);
        Buffer.BlockCopy(samples, start * 2, bytes, 0, first * 2);
        if (first < available) Buffer.BlockCopy(samples, 0, bytes, first * 2, (available - first) * 2);
        consumed += available;
        return bytes;
    }
}
