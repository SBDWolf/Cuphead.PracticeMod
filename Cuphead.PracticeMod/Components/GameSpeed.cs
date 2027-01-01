using System;
using BepInEx.CupheadPracticeMod.Config;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Components;

internal static class FastForwardController {
    private static bool active, toggled, fixedStep, waitForRelease;
    private static float previousSpeed;
    private static int previousLimit, previousVSync, previousCaptureRate, limit;

    internal static float BaseSpeed => active ? previousSpeed : Time.timeScale;

    internal static void Tick() {
        bool held = Settings.FastForward.IsHeldEx();
        if (!held) waitForRelease = false;
        bool toggleMode = Settings.FastForwardToggle.Value;
        if (!toggleMode || Settings.FastForward.Value.MainKey == KeyCode.None) toggled = false;
        else if (Settings.FastForward.IsDownEx()) toggled = !toggled;

        // A load can swallow GetKeyUp. Reconcile the entire binding every frame.
        if (toggleMode ? !toggled : !held || waitForRelease) {
            Suspend();
            return;
        }
        if (!active) {
            previousSpeed = Time.timeScale;
            float speed = Settings.FastForwardSpeed.Value;
            fixedStep = Settings.FastForwardFixedStep.Value && speed > 1f;
            if (fixedStep) {
                previousLimit = Application.targetFrameRate;
                previousVSync = QualitySettings.vSyncCount;
                previousCaptureRate = Time.captureFramerate;
                limit = Mathf.RoundToInt(60f * speed);
                // Unity's capture clock fixes deltaTime without recording any images.
                // Run more complete Update/coroutine passes instead of skipping ahead.
                Time.captureFramerate = 60;
                Time.timeScale = 1f;
            } else {
                Time.timeScale = speed;
            }
            active = true;
        }
        if (fixedStep) {
            // Level initialization resets the cap even during a continuous hold.
            if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;
            if (Application.targetFrameRate != limit) Application.targetFrameRate = limit;
        }
    }

    internal static void Suspend() {
        if (!active) return;
        if (fixedStep) {
            Time.captureFramerate = previousCaptureRate;
            Application.targetFrameRate = previousLimit;
            QualitySettings.vSyncCount = previousVSync;
        }
        Time.timeScale = previousSpeed;
        active = false;
    }

    internal static void Cancel() {
        if (active) waitForRelease = true;
        toggled = false;
        Suspend();
    }
}

public class FrameAdvance : PluginComponent {
    // Frame advance freezes Unity's clock, independently of Cuphead's pause menu.
    internal static float? ResumeSpeed { get; private set; }
    internal static void RestoreClock(float speed, bool paused) {
        ResumeSpeed = paused ? speed : (float?)null;
        Time.timeScale = paused ? 0f : speed;
    }
    private static string FormattedSpeed => (int) Math.Round(Time.timeScale * 100) + "%";
    private bool alreadyFrameAdvanced = true;

    private void Awake() {
        Settings.OnKeyUpdate += SettingsOnOnKeyUpdate;
    }

    private void OnDestroy() {
        Settings.OnKeyUpdate -= SettingsOnOnKeyUpdate;
        ResumeSpeed = null;
    }

    private void Update() {
        if (ResumeSpeed.HasValue) {
            if (!alreadyFrameAdvanced) {
                Time.timeScale = 1f;
                alreadyFrameAdvanced = true;
            } else {
                Time.timeScale = 0f;
            }
        }
    }

    private void SettingsOnOnKeyUpdate() {
        if (Settings.DecreaseSpeed.IsDownEx()) {
            FastForwardController.Cancel();
            Time.timeScale = Mathf.Max(Time.timeScale - 0.1f, 0);
            Toast.Show($"Game Speed: {FormattedSpeed}");
        }

        if (Settings.IncreaseSpeed.IsDownEx()) {
            FastForwardController.Cancel();
            Time.timeScale = Mathf.Min(Time.timeScale + 0.25f, 6);
            Toast.Show($"Game Speed: {FormattedSpeed}");
        }

        if (Settings.ResetSpeed.IsDownEx()) {
            FastForwardController.Cancel();
            Time.timeScale = 1f;
            if (ResumeSpeed.HasValue) ResumeSpeed = 1f;
            Toast.Show($"Reset Game Speed");
        }

        if (Settings.PauseResume.IsDownEx() || Settings.FrameAdvance.IsDownEx() && !ResumeSpeed.HasValue) {
            FastForwardController.Cancel();
            if (ResumeSpeed.HasValue) {
                Time.timeScale = ResumeSpeed.Value;
                ResumeSpeed = null;
            } else {
                ResumeSpeed = Time.timeScale;
                Time.timeScale = 0f;
            }
        }

        if (Settings.FrameAdvance.IsDownEx()) {
            alreadyFrameAdvanced = false;
        }
    }
}
