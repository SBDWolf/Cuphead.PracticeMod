using System;
using System.Collections;
using System.Globalization;
using BepInEx.CupheadPracticeMod.Components;
using BepInEx.CupheadPracticeMod.Config;
using UnityEngine;
using UnityEngine.SceneManagement;
using Clock = System.Diagnostics.Stopwatch;

namespace BepInEx.CupheadPracticeMod.Recording;

internal sealed class LevelRecorder : PluginComponent {
    private RecorderPipe pipe;
    private readonly Clock clock = new Clock();
    private Texture2D texture;
    private AsyncCapture capture;
    private byte[] buffer;
    private int screenWidth, screenHeight, inputWidth, inputHeight, outputWidth, outputHeight, lastReady;
    private bool capturing;
    private RecordingAudio tap;
    private AudioRing audio;
    private int fps, rate, lastIndex, dropped, sequence;
    private bool inLevel, scoreboard, won, loss, quitting;
    private string queuedSave, levelScene;
#if v1_3
    private string nextPiece;
#endif
    internal static string Status { get; private set; } = "Off";

    private void Awake() {
        enabled = false;
        if (!Settings.RecordingSupported) return;
        Settings.RecordLevels.SettingChanged += Changed;
        if (Settings.RecordLevels.Value) StartRecorder();
    }

    private void Changed(object sender, EventArgs args) {
        if (Settings.RecordLevels.Value) StartRecorder();
        else StopRecorder();
    }

    private void StartRecorder() {
        if (pipe != null || quitting) return;
        try {
            string encoder = RecorderPipe.LocateEncoder();
            if (encoder == null) { Status = "FFmpeg missing"; return; }
            pipe = new RecorderPipe(encoder);
            sequence = 0;
            Status = "Checking FFmpeg...";
            SceneManager.sceneLoaded += Loaded;
            SceneLoader.OnFadeInEndEvent += ScreenCovered;
            Settings.OnKeyUpdate += OnKeys;
            enabled = true;
        } catch (Exception ex) {
            Status = "Recorder unavailable";
            Plugin.Log.LogWarning(ex);
        }
    }

    private void StopRecorder() {
        SceneManager.sceneLoaded -= Loaded;
        SceneLoader.OnFadeInEndEvent -= ScreenCovered;
        Settings.OnKeyUpdate -= OnKeys;
        enabled = false;
        StopAllCoroutines();
        if (queuedSave != null) Finish();
        else ReleaseCapture();
        pipe?.Close(quitting);
        pipe = null;
        Status = "Off";
    }

    private void OnApplicationQuit() { quitting = true; StopRecorder(); }
    private void OnDestroy() {
        if (!Settings.RecordingSupported) return;
        Settings.RecordLevels.SettingChanged -= Changed;
        StopRecorder();
    }

    private void Update() {
        if (pipe == null) return;
        string message;
        while ((message = pipe.Poll()) != null) {
            if (message.StartsWith("STOP ", StringComparison.Ordinal)) {
                if (message == "STOP " + sequence && capturing) {
                    queuedSave = null;
                    Finish();
                }
            } else if (message.StartsWith("!")) Plugin.Log.LogWarning(message.Substring(1));
            else Toast.Show(message);
        }
        if (pipe.Failed) {
            bool ready = pipe.Ready;
            StopRecorder();
            Status = ready ? "Recorder disconnected" : "Check FFmpeg";
            Toast.Show(Status);
            return;
        }
        if (pipe.Ready) Status = "FFmpeg detected";
    }

    private void OnKeys() {
        if (!Settings.SaveRecording.IsDownEx()) return;
        var stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);
        if (inLevel && (scoreboard || won || loss)) {
            if (queuedSave == null) queuedSave = stamp;
            if (loss) Finish();
            else Toast.Show("Recording queued for save");
        } else pipe.Save(stamp);
    }

    // Cuphead fades the cover IN over the outgoing scene, then loads and
    // shows the hourglass. Keep the closing iris so even an immediately
    // dismissed grade has time to come through asynchronous GPU readback.
    private void ScreenCovered() {
        if (scoreboard) Finish();
    }

    // Follow actual destinations (including Loop Last Scene redirects). A helper
    // scene only belongs to the recording when it bridges two included scenes.
    private void Loaded(Scene scene, LoadSceneMode mode) {
        if (mode == LoadSceneMode.Additive) return;
        bool helper = scene.name == "scene_load_helper";
        string destination = helper ? SceneLoader.SceneName : scene.name;
        bool score = inLevel && won && !scoreboard && destination == "scene_win";
        // Keep the outgoing scene until the real destination has loaded.
        // A load helper can run between either pair of King Dice scenes.
        bool continuation = inLevel && !scoreboard && !loss &&
            ReplayScenes.ContinuesKingDice(levelScene, destination, won,
                SceneLoader.properties.transitionStart == SceneLoader.Transition.Fade);
#if v1_3
        bool gauntlet = SceneLoader.CurrentContext is GauntletContext context && !context.complete;
        continuation |= inLevel && won && gauntlet && nextPiece != null && destination == nextPiece;
#endif
        if (!score && !continuation) Finish();
        if (audio != null) AttachAudio();
        if (helper) return;
        if (score) {
            scoreboard = true;
            return;
        }
        var level = Level.Current;
        if (level == null || level.gameObject.scene != scene ||
            (level.type != Level.Type.Battle && level.type != Level.Type.Platforming) ||
            scene.name == "scene_level_chess_castle") return;
#if v1_3
        int piece = Array.IndexOf(Level.kingOfGamesLevels, level.CurrentLevel);
        nextPiece = gauntlet && piece >= 0 && piece + 1 < Level.kingOfGamesLevels.Length
            ? LevelProperties.GetLevelScene(Level.kingOfGamesLevels[piece + 1]) : null;
#endif
        levelScene = scene.name;
        won = loss = false;
        if (continuation) return;
        inLevel = true;
        StartCoroutine(Capture());
    }

    private void Begin(int width, int height) {
        int h = Settings.RecordingHeight.Value;
        int w = h == 480 ? 854 : h * 16 / 9;
        if (h == 0) { w = width + (width & 1); h = height + (height & 1); }
        fps = Settings.RecordingFps.Value;
        rate = Settings.RecordAudio.Value ? AudioSettings.outputSampleRate : 0;
        if (rate < 8000 || rate > 192000) rate = 0;
        outputWidth = w;
        outputHeight = h;
        OpenCapture(width, height, 0);
        inputWidth = capture?.Width ?? width;
        inputHeight = capture?.Height ?? height;
        audio = rate == 0 ? null : new AudioRing(rate, clock);
        sequence++;
        string preset = Settings.RecordingPreset.Value;
        if (Array.IndexOf(Settings.RecordingPresets, preset) < 0) preset = "Veryfast";
        pipe.Begin(inputWidth, inputHeight, w, h, fps, Settings.RecordingMbps.Value, rate, Settings.RecordingLimit.Value, preset);
        capturing = true;
        lastIndex = -1;
        dropped = 0;
        clock.Reset();
        clock.Start();
    }

    private void OpenCapture(int width, int height, int index) {
        capture?.Dispose();
        buffer = null;
        if (texture != null) Destroy(texture);
        texture = null;
        screenWidth = width;
        screenHeight = height;
        lastReady = index;
        // Keep the original video canvas. Let D3D scale the new backbuffer
        // to fit it before readback, retaining the new aspect ratio.
        double scale = Math.Min(1.0, Math.Min((double)outputWidth / width, (double)outputHeight / height));
        int sw = Math.Max(1, (int)Math.Round(width * scale));
        int sh = Math.Max(1, (int)Math.Round(height * scale));
        capture = AsyncCapture.TryOpen(width, height, sw, sh);
        Plugin.Log.LogInfo("Replay capture: " + (capture?.Name ?? "Unity") + " " +
            (capture?.Width ?? width) + "x" + (capture?.Height ?? height));
    }

    private int FrameNumber => (int)Math.Round(clock.Elapsed.TotalSeconds * fps);

    private byte[] Samples(int index, bool finishing = false) {
        if (audio == null) return null;
        long end = ReplayAvi.AudioEnd(index + 1L, fps, finishing) * rate / fps;
        long start = ReplayAvi.AudioEnd(lastIndex + 1L, fps, false) * rate / fps;
        return audio.Take(start, end);
    }

    private IEnumerator Capture() {
        var end = new WaitForEndOfFrame();
        while (inLevel) {
            yield return end;
            if (!inLevel) yield break;
            try {
                if (!scoreboard && Level.Current != null) {
                    won = Level.Won;
                    loss = Level.Current.Ending && !won;
                }
                int width = Screen.width, height = Screen.height;
                if (width <= 0 || height <= 0) continue;
                // Cuphead's stripped runtime lacks InvalidDataException. Even an
                // unexecuted throw can prevent Mono from compiling this iterator.
                if (width > 8192 || height > 8192) throw new InvalidOperationException("Display exceeds 8192 pixels");
                bool first = !capturing;
                if (first) Begin(width, height);
                if (audio != null && (tap == null || !tap.isActiveAndEnabled || Time.frameCount % 10 == 0)) AttachAudio();
                int index = first ? 0 : FrameNumber;
                if (index <= lastIndex || (lastIndex >= 0 && pipe.Full)) continue;
                if (screenWidth != width || screenHeight != height) OpenCapture(width, height, index);
                if (capture != null) {
                    if (buffer == null) buffer = pipe.Rent(capture.Width * capture.Height * 3);
                    int ready = capture.Capture(index, buffer);
                    if (ready >= 0) {
                        lastReady = index;
                        if (ready > lastIndex) {
                            SetInputSize(capture.Width, capture.Height);
                            SendFrame(ready, buffer, true);
                            buffer = null;
                        }
                        continue;
                    }
                    if (ready == -2 || index - lastReady >= fps * 2)
                        Fallback(ready == -1 ? "capture timeout" : "capture unavailable");
                    else continue;
                }
                if (texture == null || width != texture.width || height != texture.height) {
                    if (texture != null) Destroy(texture);
                    texture = new Texture2D(width, height, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };
                }
                SetInputSize(width, height);
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                var pixels = texture.GetRawTextureData();
                if (pixels.Length != width * height * 3) throw new InvalidOperationException("Unexpected RGB frame size");
                SendFrame(index, pixels, false);
            } catch (Exception ex) {
                Plugin.Log.LogWarning(ex);
                Toast.Show("Unable to capture recording");
                Finish();
                yield break;
            }
        }
    }

    private void SetInputSize(int width, int height) {
        if (width == inputWidth && height == inputHeight) return;
        pipe.Resize(width, height);
        inputWidth = width;
        inputHeight = height;
    }

    private void SendFrame(int index, byte[] pixels, bool nativeBgr) {
        pipe.Frame(index, pixels, Samples(index), nativeBgr);
        dropped += index - lastIndex - 1;
        lastIndex = index;
    }

    private void Fallback(string reason) {
        Plugin.Log.LogWarning("Replay: " + capture.Name + " switching to Unity capture (" + reason + ")");
        capture.Dispose();
        capture = null;
        buffer = null;
    }

    private void AttachAudio() {
        if (tap != null && tap.isActiveAndEnabled) {
            var listener = tap.GetComponent<AudioListener>();
            if (listener != null && listener.enabled) return;
        }
        if (tap != null) { tap.Target = null; Destroy(tap); }
        foreach (var listener in FindObjectsOfType<AudioListener>()) {
            if (!listener.enabled) continue;
            tap = listener.gameObject.AddComponent<RecordingAudio>();
            tap.Target = audio;
            break;
        }
    }

    private void Finish() {
        if (!inLevel) return;
        if (capturing) {
            int final = Math.Max(lastIndex, FrameNumber - 1);
            pipe.Frame(final, null, Samples(final, true), saveOnSuccess: queuedSave);
            if (audio != null && !audio.HeardAudio) Toast.Show("No game audio received");
            Plugin.Log.LogInfo("Replay: " + (final + 1) + " frames, " + (dropped + final - lastIndex) + " repeated");
        }
        ReleaseCapture();
    }

    private void ReleaseCapture() {
        StopAllCoroutines();
        capture?.Dispose();
        capture = null;
        buffer = null;
        capturing = false;
        if (tap != null) { tap.Target = null; Destroy(tap); }
        if (texture != null) Destroy(texture);
        tap = null;
        audio = null;
        texture = null;
        queuedSave = null;
        levelScene = null;
        inLevel = scoreboard = won = loss = false;
    }
}
