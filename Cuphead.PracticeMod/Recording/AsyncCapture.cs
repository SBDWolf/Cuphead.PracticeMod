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
    [DllImport("/usr/lib/libSystem.B.dylib")]
    private static extern IntPtr dlopen(string path, int flags);
    [DllImport("/usr/lib/libSystem.B.dylib")]
    private static extern IntPtr dlsym(IntPtr library, string symbol);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr Open(IntPtr source, int width, int height, int w, int h, int fps);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr Callback();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Enqueue(IntPtr handle, int frame);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Read(IntPtr handle, IntPtr dst, int size);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Poll(IntPtr handle, int frame, IntPtr dst, int size);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Close(IntPtr handle);

    private static IntPtr module;
    private static readonly bool Windows = Path.DirectorySeparatorChar == '\\';
    private readonly Enqueue enqueue;
    private readonly Read read;
    private readonly Poll poll;
    private readonly Close close;
    private readonly IntPtr callback;
    private IntPtr handle;
    private int submitted = -1;
    internal readonly int Width, Height;
    internal string Name => Windows ? "D3D11" : "ScreenCaptureKit";
    internal bool WarmingUp { get; private set; }

    private static T Function<T>(string name) where T : class {
        var address = Windows ? GetProcAddress(module, name) : dlsym(module, name);
        if (address == IntPtr.Zero) throw new MissingMethodException(name);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
    }

    internal static AsyncCapture TryOpen(int width, int height, int w, int h, int fps) {
        try {
            if (Windows ? SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 :
                Application.platform != RuntimePlatform.OSXPlayer) return null;
            if (module == IntPtr.Zero) {
                string file = Windows ? (IntPtr.Size == 8 ? "capture64.dll" : "capture32.dll") : "capture.dylib";
                string path = Path.Combine(Path.GetDirectoryName(RecorderPipe.Helper), file);
                if (!File.Exists(path)) return null;
                module = Windows ? LoadLibraryW(path) : dlopen(path, 5); // RTLD_LAZY | RTLD_LOCAL
                if (module == IntPtr.Zero) return null;
            }
            var capture = new AsyncCapture(width, height, w, h, fps);
            return capture.handle == IntPtr.Zero ? null : capture;
        } catch (Exception ex) {
            Plugin.Log.LogWarning("Async capture unavailable: " + ex.Message);
            return null;
        }
    }

    private AsyncCapture(int width, int height, int w, int h, int fps) {
        Width = w;
        Height = h;
        IntPtr deviceSource = IntPtr.Zero;
        if (Windows) {
            callback = Function<Callback>("callback")();
            enqueue = Function<Enqueue>("enqueue");
            read = Function<Read>("read_rgb");
            // Only used to get Unity's device. The backbuffer is obtained on
            // the render thread, after all UI and camera passes.
            deviceSource = Texture2D.whiteTexture.GetNativeTexturePtr();
        } else {
            WarmingUp = true;
            poll = Function<Poll>("poll_window");
            close = Function<Close>("close_window");
        }
        handle = Function<Open>("open_capture")(deviceSource, width, height, w, h, fps);
    }

    private void Schedule(int frame) {
        int id = enqueue(handle, frame);
        if (id >= 0) GL.IssuePluginEvent(callback, id);
    }

    // -1 means no completed frame yet, -2 switches back to Unity.
    internal unsafe int Capture(int index, byte[] buffer) {
        fixed (byte* ptr = buffer) {
            if (!Windows) {
                int frame = poll(handle, index, (IntPtr)ptr, buffer.Length);
                if (frame >= 0) WarmingUp = false;
                return frame;
            }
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
        if (Windows) Schedule(-1);
        else close(handle);
        handle = IntPtr.Zero;
    }
}
