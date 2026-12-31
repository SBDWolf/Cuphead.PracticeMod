using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace BepInEx.CupheadPracticeMod.Recording;

// The module stays loaded because Unity can still have outstanding render
// events after the scene or even the mod instance has gone away.
internal sealed class AsyncCapture : IDisposable {
    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadLibraryW(string path);
    [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr library, string symbol);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr Open(IntPtr source, int width, int height, int w, int h);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr Callback();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Enqueue(IntPtr handle, int frame);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Read(IntPtr handle, IntPtr dst, int size);
    private static IntPtr module;
    private readonly Enqueue enqueue;
    private readonly Read read;
    private readonly IntPtr callback;
    private IntPtr handle;
    private int submitted = -1;
    internal readonly int Width, Height;
    internal string Name => "D3D11";

    private static T Function<T>(string name) where T : class {
        var address = GetProcAddress(module, name);
        if (address == IntPtr.Zero) throw new MissingMethodException(name);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
    }

    internal static AsyncCapture TryOpen(int width, int height, int w, int h) {
        try {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11) return null;
            if (module == IntPtr.Zero) {
                string file = IntPtr.Size == 8 ? "capture64.dll" : "capture32.dll";
                string path = Path.Combine(Path.Combine(Paths.BepInExRootPath, "recording"), file);
                if (!File.Exists(path)) return null;
                module = LoadLibraryW(path);
                if (module == IntPtr.Zero) return null;
            }
            var capture = new AsyncCapture(width, height, w, h);
            return capture.handle == IntPtr.Zero ? null : capture;
        } catch (Exception ex) {
            Plugin.Log.LogWarning("Async capture unavailable: " + ex.Message);
            return null;
        }
    }

    private AsyncCapture(int width, int height, int w, int h) {
        Width = w;
        Height = h;
        callback = Function<Callback>("callback")();
        enqueue = Function<Enqueue>("enqueue");
        read = Function<Read>("read_bgr");
        // Use Unity's texture to locate the device. Read the actual backbuffer on the render thread.
        handle = Function<Open>("open_capture")(Texture2D.whiteTexture.GetNativeTexturePtr(), width, height, w, h);
    }

    private void Schedule(int frame) {
        int id = enqueue(handle, frame);
        if (id >= 0) GL.IssuePluginEvent(callback, id);
    }

    // -1 means no completed frame yet, -2 switches back to Unity.
    internal unsafe int Capture(int index, byte[] buffer) {
        fixed (byte* ptr = buffer) {
            int result = read(handle, (IntPtr)ptr, buffer.Length);
            if (result != -2 && index > submitted) {
                Schedule(index);
                submitted = index;
            }
            return result;
        }
    }

    public void Dispose() {
        if (handle == IntPtr.Zero) return;
        Schedule(-1);
        handle = IntPtr.Zero;
    }
}
