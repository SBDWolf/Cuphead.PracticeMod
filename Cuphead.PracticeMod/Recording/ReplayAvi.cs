using System;
using System.IO;
using System.Text;

namespace BepInEx.CupheadPracticeMod.Recording;

// Interleave uncompressed bottom-up BGR and stereo PCM on one FFmpeg stdin.
// The AVI canvas stays fixed for the attempt, including mid-level resizes.
internal sealed class ReplayAvi {
    private readonly int width, height, fps, rate, stride;
    private readonly byte[] frame, silence;
    private readonly BinaryWriter output;
    private long next, nextAudio;
    internal bool HasVideo { get; private set; }

    internal ReplayAvi(Stream stream, int width, int height, int fps, int rate) {
        this.width = width;
        this.height = height;
        this.fps = fps;
        this.rate = rate;
        stride = (3 * width + 3) & ~3;
        frame = new byte[stride * height];
        silence = new byte[(rate / fps + 1) * 4];
        output = new BinaryWriter(stream);
        Header();
    }

    private void Header() {
        using var bytes = new MemoryStream();
        using var w = new BinaryWriter(bytes);
        void Tag(string s) => w.Write(Encoding.ASCII.GetBytes(s));
        void Fields(params int[] values) {
            foreach (int value in values) w.Write(value);
        }
        void List(string kind, Action body) {
            Tag("LIST");
            long offset = bytes.Position;
            w.Write(0);
            Tag(kind);
            body();
            long end = bytes.Position;
            bytes.Position = offset;
            w.Write((int)(end - offset - 4));
            bytes.Position = end;
        }

        Tag("RIFF");
        w.Write(-1); // streaming input has no known file size
        Tag("AVI ");
        List("hdrl", () => {
            Tag("avih");
            Fields(56, 1000000 / fps, 0, 0, 0x100, 0, 0, rate == 0 ? 1 : 2,
                frame.Length, width, height, 0, 0, 0, 0);
            List("strl", () => {
                Tag("strh");
                w.Write(56);
                Tag("vidsDIB ");
                Fields(0, 0, 0, 1, fps, 0, 0, frame.Length, -1, 0, 0, width | height << 16);
                Tag("strf");
                Fields(40, 40, width, height, 1 | 24 << 16, 0, frame.Length, 0, 0, 0, 0);
            });
            if (rate != 0) List("strl", () => {
                Tag("strh");
                w.Write(56);
                Tag("auds");
                Fields(0, 0, 0, 0, 1, rate, 0, 0, 16384, -1, 4, 0, 0);
                Tag("strf");
                Fields(16, 1 | 2 << 16, rate, 4 * rate, 4 | 16 << 16);
            });
        });
        Tag("LIST");
        w.Write(-1);
        Tag("movi");
        output.Write(bytes.ToArray());
    }

    // At frame N's start we need audio through its end, so include one
    // extra frame to give the mixer a full 1/15 second of headroom. AVI
    // timestamps are per stream, so this doesn't shift audio in the saved file.
    internal static long AudioEnd(long videoEnd, int fps, bool finishing) =>
        finishing ? videoEnd : Math.Max(0, videoEnd - 1 - fps / 15);

    internal void Push(int index, byte[] pixels, byte[] audio, int w, int h, bool bgr) {
        long end = index + 1L;
        if (end < next || end - next > fps * 3600L) throw new IOException("Invalid replay timestamp");
        long audioEnd = AudioEnd(end, fps, pixels == null);
        long offset = (audio?.Length ?? 0) - (audioEnd * rate / fps - nextAudio * rate / fps) * 4;
        for (; next < end; next++) {
            if (next == index && pixels != null) {
                CopyPicture(pixels, w, h, bgr);
                HasVideo = true;
            }
            output.Write(0x62643030); // 00db
            // Empty AVI chunks advance time without repeating pixels. End a
            // trailing hold with real pictures for the H.264 reorder window.
            bool picture = next == index || next == 0 || (pixels == null && index - next < 4);
            output.Write(picture ? frame.Length : 0);
            if (picture) output.Write(frame);
            if (rate != 0 && nextAudio < audioEnd) WriteAudio(audio, ref offset);
        }
        if (rate == 0) return;
        while (nextAudio < audioEnd) WriteAudio(audio, ref offset);
    }

    private void WriteAudio(byte[] audio, ref long offset) {
        int n = (int)(((nextAudio + 1) * rate / fps - nextAudio * rate / fps) * 4);
        output.Write(0x62773130); // 01wb
        output.Write(n);
        int pad = (int)Math.Min(n, Math.Max(0L, -offset));
        if (pad > 0) output.Write(silence, 0, pad);
        if (pad < n) output.Write(audio, (int)offset + pad, n - pad);
        offset += n;
        nextAudio++;
    }

    private void CopyPicture(byte[] pixels, int w, int h, bool bgr) {
        if (pixels.Length != w * h * 3) throw new IOException("Invalid replay image");
        if (bgr && w == width && h == height && stride == w * 3) {
            Buffer.BlockCopy(pixels, 0, frame, 0, frame.Length);
            return;
        }
        int fitW = Math.Min(width, height * w / h);
        int fitH = Math.Min(height, width * h / w);
        if (fitW != width || fitH != height) Array.Clear(frame, 0, frame.Length);
        for (int y = 0; y < fitH; y++) {
            int dst = (y + (height - fitH) / 2) * stride + (width - fitW) / 2 * 3;
            int row = y * h / fitH * w * 3;
            if (bgr && fitW == w) {
                Buffer.BlockCopy(pixels, row, frame, dst, w * 3);
                continue;
            }
            for (int x = 0; x < fitW; x++, dst += 3) {
                int src = row + (fitW == w ? x : x * w / fitW) * 3;
                frame[dst] = pixels[src + (bgr ? 0 : 2)];
                frame[dst + 1] = pixels[src + 1];
                frame[dst + 2] = pixels[src + (bgr ? 2 : 0)];
            }
        }
    }
}
