using BepInEx.CupheadPracticeMod.Config;
using UnityEngine.SceneManagement;

namespace BepInEx.CupheadPracticeMod.Components;

public class CameraZoom : PluginComponent {
    private AbstractCupheadGameCamera Camera => FindObjectOfType<AbstractCupheadGameCamera>();
    private float? defaultZoom;
    private PlayerView playerView;

    private void Awake() {
        HookHelper.ActiveSceneChanged(OnActiveSceneChanged);
        Settings.OnKeyUpdate += OnSettingsOnOnKeyUpdate;
        Settings.IndependentPlayerCamera.SettingChanged += OnCameraSettingChanged;
        SyncPlayerView();
        SaveDefaultZoom();
    }

    private void OnDestroy() {
        Settings.OnKeyUpdate -= OnSettingsOnOnKeyUpdate;
        Settings.IndependentPlayerCamera.SettingChanged -= OnCameraSettingChanged;
        playerView?.Dispose();
    }

    private void OnCameraSettingChanged(object sender, System.EventArgs args) => SyncPlayerView();

    private void SyncPlayerView() {
        if (Settings.IndependentPlayerCamera.Value) {
            playerView ??= new PlayerView();
        } else {
            playerView?.Dispose();
            playerView = null;
        }
    }

    private void OnActiveSceneChanged(Scene _, Scene scene) {
        playerView?.Reset();
        // wait for camera.zoom init
        Invoke(nameof(SaveDefaultZoom), 0.1f);
    }

    private void SaveDefaultZoom() {
        defaultZoom = Camera?.zoom;
    }

    private void OnSettingsOnOnKeyUpdate() {
        if (Settings.TogglePlayerCamera.IsDownEx()) {
            Settings.IndependentPlayerCamera.Value = !Settings.IndependentPlayerCamera.Value;
            Toast.Show("Independent Player Camera " + (playerView == null ? "OFF" : "ON"));
        }
        if (playerView != null && CupheadLevelCamera.Current != null) {
            if (Settings.CameraZoomIn.IsDownEx()) playerView.Zoom *= 1.05f;
            if (Settings.CameraZoomOut.IsDownEx()) playerView.Zoom *= 0.95f;
            if (Settings.CameraZoomReset.IsDownEx()) playerView.Zoom = 1f;
            return;
        }
        if (Settings.CameraZoomIn.IsDownEx()) {
            Camera?.Zoom(Camera.zoom * 1.05f, 0f, EaseUtils.EaseType.linear);
        }

        if (Settings.CameraZoomOut.IsDownEx()) {
            Camera?.Zoom(Camera.zoom * 0.95f, 0f, EaseUtils.EaseType.linear);
        }

        if (Settings.CameraZoomReset.IsDownEx() && defaultZoom.HasValue) {
            Camera?.Zoom(defaultZoom.Value, 0f, EaseUtils.EaseType.linear);
        }
    }
}
