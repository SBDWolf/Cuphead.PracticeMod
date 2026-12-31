using System;
using System.Threading;
using Clock = System.Diagnostics.Stopwatch;

namespace BepInEx.CupheadPracticeMod.Recording;

// Positions are absolute stereo frame numbers on the video clock. The mixer
// publishes a completed block once, without waiting on the capture thread.
internal sealed class AudioRing {
    private readonly short[] samples;
    private readonly int rate, capacity;
    private readonly Clock clock;
    private long written;
    internal bool HeardAudio => Interlocked.Read(ref written) != 0;

    internal AudioRing(int rate, Clock clock = null) {
        this.rate = rate;
        this.clock = clock;
        capacity = rate * 2;
        samples = new short[capacity * 2];
    }

    private static short Pcm(float v) => (short)(Math.Max(-1f, Math.Min(1f, v)) * 32767f);

    internal void Push(float[] data, int channels) =>
        Push(data, channels, (long)(clock.Elapsed.TotalSeconds * rate));

    internal void Push(float[] data, int channels, long timestamp) {
        if (channels <= 0 || data.Length < channels) return;
        int frames = data.Length / channels;
        long pos = Interlocked.Read(ref written);
        // Keep consecutive mixer blocks contiguous despite scheduling jitter.
        // On startup or a missing callback, put silence where the gap occurred.
        long gap = timestamp - pos;
        int tolerance = Math.Max(rate / 50, frames + rate / 200);
        bool restart = pos == 0 || gap > tolerance;
        if (restart && gap > 0) {
            int start = (int)(pos % capacity);
            int clear = (int)Math.Min(gap, capacity);
            int first = Math.Min(capacity - start, clear);
            Array.Clear(samples, start * 2, first * 2);
            if (first < clear) Array.Clear(samples, 0, (clear - first) * 2);
            pos = timestamp;
        }
        // If a stalled mixer delivers several catch-up blocks together,
        // don't let its queue drift arbitrarily far ahead of video.
        if (gap < -Math.Max(rate / 20, frames * 2)) return;
        int fade = restart ? Math.Min(frames, rate / 500) : 0;
        for (int i = 0; i < frames; i++) {
            int at = (int)(pos++ % capacity) * 2;
            float gain = i < fade ? (float)i / fade : 1f;
            samples[at] = Pcm(data[i * channels] * gain);
            samples[at + 1] = Pcm(data[i * channels + (channels == 1 ? 0 : 1)] * gain);
        }
        Interlocked.Exchange(ref written, pos);
    }

    // GPU readback and the AVI interleave can both be late. Read exactly
    // the requested time range regardless of when the picture was delivered.
    internal byte[] Take(long start, long end) {
        long published = Interlocked.Read(ref written);
        long first = Math.Max(start, Math.Max(published, end) - capacity);
        long last = Math.Min(end, published);
        if (last <= first) return null;
        // ReplayAvi pads an overwritten prefix. A missing tail belongs on
        // the right, especially when flushing the final mixer blocks.
        var bytes = new byte[(int)(end - first) * 4];
        int count = (int)(last - first);
        int offset = (int)(first % capacity);
        int n = Math.Min(capacity - offset, count);
        Buffer.BlockCopy(samples, offset * 4, bytes, 0, n * 4);
        if (n < count) Buffer.BlockCopy(samples, 0, bytes, n * 4, (count - n) * 4);
        return bytes;
    }
}
