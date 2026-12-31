using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace BepInEx.CupheadPracticeMod.Recording;

// Page-file-backed, anonymous sections. Only one block at a time has a view
// in Cuphead's address space, even with a multi-GB replay on 32-bit Mono.
// A completed buffer is immutable and can outlive the next attempt during export.
internal sealed class ReplayBuffer {
    private const int BlockSize = 1024 * 1024;
    private const uint ReadWrite = 4, MapWrite = 2, MapRead = 4;
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr CreateFileMappingW(IntPtr file, IntPtr attributes, uint protection,
        uint high, uint low, IntPtr name);
    [DllImport("kernel32.dll")]
    private static extern IntPtr MapViewOfFile(IntPtr section, uint access, uint high, uint low, UIntPtr length);
    [DllImport("kernel32.dll")]
    private static extern bool UnmapViewOfFile(IntPtr address);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private static int usedMB;
    private readonly List<IntPtr> blocks = new();
    private readonly int limitMB;
    private int refs = 1;
    private int tail;
    internal bool Empty => blocks.Count == 0;
    internal bool Full { get; private set; }

    internal ReplayBuffer(int limitMB) { this.limitMB = limitMB; }
    internal void Retain() => Interlocked.Increment(ref refs);

    internal void Release() {
        if (Interlocked.Decrement(ref refs) != 0) return;
        foreach (var block in blocks) CloseHandle(block);
        Interlocked.Add(ref usedMB, -blocks.Count);
        blocks.Clear();
    }

    private IntPtr Allocate() {
        if (Interlocked.Increment(ref usedMB) > limitMB) {
            Interlocked.Decrement(ref usedMB);
            Full = true;
            throw new IOException("Replay memory limit reached");
        }
        IntPtr block = IntPtr.Zero;
        try {
            block = CreateFileMappingW(new IntPtr(-1), IntPtr.Zero, ReadWrite, 0, BlockSize, IntPtr.Zero);
            if (block == IntPtr.Zero) throw new IOException("Cannot allocate replay memory");
            blocks.Add(block);
            return block;
        } catch {
            if (block != IntPtr.Zero) CloseHandle(block);
            Interlocked.Decrement(ref usedMB);
            throw;
        }
    }

    private static IntPtr Map(IntPtr block, uint access) {
        IntPtr address = MapViewOfFile(block, access, 0, 0, UIntPtr.Zero);
        if (address == IntPtr.Zero) throw new IOException("Cannot map replay memory");
        return address;
    }

    internal void Receive(Stream input) {
        byte[] scratch = new byte[65536];
        IntPtr view = IntPtr.Zero;
        try {
            while (true) {
                int n = input.Read(scratch, 0, Math.Min(scratch.Length, BlockSize - tail));
                if (n == 0) return;
                if (view == IntPtr.Zero) view = Map(Allocate(), MapWrite);
                Marshal.Copy(scratch, 0, new IntPtr(view.ToInt64() + tail), n);
                tail += n;
                if (tail == BlockSize) {
                    UnmapViewOfFile(view);
                    view = IntPtr.Zero;
                    tail = 0;
                }
            }
        } finally {
            if (view != IntPtr.Zero) UnmapViewOfFile(view);
        }
    }

    internal void WriteTo(Stream output) {
        byte[] scratch = new byte[65536];
        for (int i = 0; i < blocks.Count; i++) {
            IntPtr view = Map(blocks[i], MapRead);
            try {
                int size = i == blocks.Count - 1 && tail != 0 ? tail : BlockSize;
                for (int pos = 0; pos < size; pos += scratch.Length) {
                    int n = Math.Min(size - pos, scratch.Length);
                    Marshal.Copy(new IntPtr(view.ToInt64() + pos), scratch, 0, n);
                    output.Write(scratch, 0, n);
                }
            } finally { UnmapViewOfFile(view); }
        }
    }
}
