using System;

namespace BepInEx.CupheadPracticeMod.Recording;

internal sealed class AudioRing {
    private readonly short[] samples;
    private volatile int written;
    private int consumed;
    private bool restarting;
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

    // Keep future audio (including pending GPU frames) plus some DSP jitter.
    // If the listener really disappeared, rebuild a cushion once instead of
    // repeatedly draining the next block and inserting tiny silent gaps.
    internal byte[] Take(long frames, int rate, long ahead) {
        if (frames <= 0) return null;
        int end = written;
        int count = (int)Math.Min(frames, rate * 2L) * 2;
        int keep = (int)Math.Min(samples.Length, count + 2 * ahead + rate / 10);
        if (end - consumed > keep) {
            consumed = end - (keep & ~1);
            restarting = true;
        }
        int pending = end - consumed;
        if (pending < count) restarting = true;
        int reserve = restarting ? (int)Math.Min(ahead, rate / 25) * 2 : 0;
        int available = Math.Min(pending - reserve, count);
        if (available <= 0) return null;
        var bytes = new byte[available * 2];
        int start = consumed % samples.Length;
        int first = Math.Min(samples.Length - start, available);
        Buffer.BlockCopy(samples, start * 2, bytes, 0, first * 2);
        if (first < available) Buffer.BlockCopy(samples, 0, bytes, first * 2, (available - first) * 2);
        consumed += available;
        if (restarting) {
            // Ease back in over 2 ms at a discontinuity. Never alter Unity's samples.
            int fade = Math.Min(available / 2, rate / 500);
            for (int i = 0; i < fade * 2; i++) {
                int at = i * 2;
                short value = (short)(bytes[at] | bytes[at + 1] << 8);
                int scaled = value * (i / 2) / fade;
                bytes[at] = (byte)scaled;
                bytes[at + 1] = (byte)(scaled >> 8);
            }
            restarting = false;
        }
        return bytes;
    }
}
