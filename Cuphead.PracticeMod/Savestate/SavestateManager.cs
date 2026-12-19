using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.CupheadPracticeMod.Components;
using BepInEx.CupheadPracticeMod.Config;
using BepInEx.CupheadPracticeMod.Menu;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// Ten in-memory savestate slots. Saving captures the world inside the master end-of-frame
/// tick and arms destroy deferral; loading restores in place. Scenes invalidate every slot.
/// </summary>
public class SavestateManager : PluginComponent {
    private const int SlotCount = 10;

    private static readonly Snapshot[] slots = new Snapshot[SlotCount];
    private static int activeSlot;
    private static bool pendingSave;
    private static bool pendingRestore;
    private static int pruneCounter;
    private static GUIStyle armedStyle;

    /// <summary>
    /// Raised after a savestate was restored in place, inside the same end-of-frame tick and
    /// before anything can run against the restored world. The engine stays level-agnostic;
    /// level-specific follow-ups (re-rolled RNG starts) subscribe here instead.
    /// </summary>
    internal static event Action Restored;

    private void Awake() {
        Settings.OnKeyUpdate += HandleKeys;
        HookHelper.ActiveSceneChanged(OnActiveSceneChanged);
        SceneManager.sceneLoaded += AnimatorRegistry.RememberSceneSprites;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
        StartCoroutine(MasterLoop());
    }

    private void OnDestroy() {
        Settings.OnKeyUpdate -= HandleKeys;
        SceneManager.sceneLoaded -= AnimatorRegistry.RememberSceneSprites;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
    }

    private static void HandleKeys() {
        if (Settings.SavestateEnabled == null || !Settings.SavestateEnabled.Value) {
            return;
        }

        if (Settings.SavestateSlotDecrement.IsDownEx()) {
            activeSlot = (activeSlot + SlotCount - 1) % SlotCount;
            Toast.Show($"Save Slot {activeSlot + 1}");
        }
        if (Settings.SavestateSlotIncrement.IsDownEx()) {
            activeSlot = (activeSlot + 1) % SlotCount;
            Toast.Show($"Save Slot {activeSlot + 1}");
        }

        if (Settings.SaveState.IsDownEx()) {
            TryQueueSave();
        }
        if (Settings.LoadState.IsDownEx()) {
            TryQueueRestore();
        }
    }

    internal static bool TrackGameplayTimers => Settings.SavestateEnabled != null &&
        Settings.SavestateEnabled.Value && !SceneLoader.CurrentlyLoading && InPlayableLevel();

    private static bool InPlayableLevel() {
        Level level = Level.Current;
        return level != null && (level.type == Level.Type.Battle || level.type == Level.Type.Platforming);
    }

    private static bool TryQueueSave() {
        if (pendingSave || pendingRestore) {
            return false;
        }
        if (!SceneLoader.CurrentlyLoading && PlayerData.inGame && InPlayableLevel() && Level.Current.Started && !Level.Current.Ending) {
            // A frozen or paused capture bakes its freeze into the snapshot (paused shell,
            // zeroed CupheadTime speeds); restoring it leaves the world stuck. Only save a
            // live, running world.
            if (CupheadTime.IsPaused() || Time.timeScale <= 0f) {
                Toast.Show("Cannot save while paused or frozen");
                return false;
            }
            pendingSave = true;
            return true;
        }
        Toast.Show("Savestates only work mid-level");
        return false;
    }

    private static bool TryQueueRestore() {
        if (pendingSave || pendingRestore) {
            return false;
        }
        Snapshot snapshot = slots[activeSlot];
        if (snapshot == null) {
            Toast.Show($"Save Slot {activeSlot + 1} is empty");
            return false;
        }
        if (!snapshot.IsValidForScene(PluginComponent.CurrentSceneName)) {
            Toast.Show("Savestate was invalidated by a scene change");
            return false;
        }
        // The KO/death windows keep Ending true while the level idles before its fade, so
        // allow loading there too, up to the moment the scene load actually begins.
        if (!InPlayableLevel() || !Level.Current.Started || (Level.Current.Ending && SceneLoader.CurrentlyLoading)) {
            Toast.Show("Cannot load a savestate here");
            return false;
        }
        if (SceneLoader.CurrentlyLoading) {
            Toast.Show("Cannot load while the scene is loading");
            return false;
        }
        // The KO animation pauses the game in vanilla; PauseManager/CupheadTime state is
        // captured, so a restore there fully unwinds the pause. User pauses stay blocked.
        if (PauseManager.state == PauseManager.State.Paused && !Level.Current.Ending) {
            Toast.Show("Cannot load while paused");
            return false;
        }
        if (DebugMenuRoot.MenuIsOpen()) {
            return false;
        }
        pendingRestore = true;
        return true;
    }

    // Catch native activations after animation evaluation and before the next
    // physics step, including objects activated late in the previous frame.
    private void FixedUpdate() {
        ActivationReplay.ReplayNativeActivations();
    }

    private void LateUpdate() {
        ActivationReplay.ReplayNativeActivations();
        // Queue due destroys before Unity flushes the frame's destroy queue.
        try {
            DestroyInterceptor.TickDelayed();
        } catch (Exception exception) {
            Plugin.Log.LogError($"Savestate: delayed destroy failed: {exception}");
        }
    }

    private static IEnumerator MasterLoop() {
        WaitForEndOfFrame wait = new WaitForEndOfFrame();
        while (true) {
            yield return wait;
            if (++pruneCounter >= 60) {
                pruneCounter = 0;
                try {
                    SnapshotEngine.Prune();
                } catch (Exception exception) {
                    Plugin.Log.LogWarning($"Savestate: prune failed: {exception.Message}");
                }
            }

            if (pendingSave) {
                pendingSave = false;
                DoSave();
            } else if (pendingRestore) {
                pendingRestore = false;
                DoRestore();
            }
        }
    }

    private static void DoSave() {
        if (SceneLoader.CurrentlyLoading || !InPlayableLevel() || Level.Current.Ending ||
            CupheadTime.IsPaused() || Time.timeScale <= 0f) {
            Toast.Show("Cannot save while paused, ending or loading");
            return;
        }
        try {
            // A late activation must not be captured as initialized while
            // the component fields still contain their pre-Awake defaults.
            ActivationReplay.ReplayNativeActivations();
            Snapshot snapshot = SnapshotEngine.Capture(activeSlot);
            slots[activeSlot] = snapshot;
            DestroyInterceptor.Armed = true;
            DestroyInterceptor.RegisterCapture(snapshot);
            Toast.Show($"Saved Slot {activeSlot + 1}");
        } catch (Exception exception) {
            Plugin.Log.LogError($"Savestate: save failed: {exception}");
            Toast.Show("Save State failed (see log)");
        }
    }

    private static void DoRestore() {
        // The KO/death sequences already wrote the save file with post-event data before
        // this restore; remember it so the restored pre-event state can be re-persisted.
        bool endingAtRestore = Level.Current != null && Level.Current.Ending;
        Snapshot snapshot = slots[activeSlot];
        if (SceneLoader.CurrentlyLoading || snapshot == null || !snapshot.IsValidForScene(SceneManager.GetActiveScene().name)) {
            Toast.Show("Savestate is no longer valid");
            return;
        }
        bool restored = false;
        try {
            SnapshotEngine.Restore(snapshot);
            restored = true;
            Toast.Show($"Loaded Slot {activeSlot + 1}");
        } catch (Exception exception) {
            Plugin.Log.LogError($"Savestate: restore failed: {exception}");
            Toast.Show("Load State failed (see log)");
        }
        if (restored) {
            NotifyRestored();
        }
        if (restored && endingAtRestore) {
            // Rewrite the save file so it matches the restored pre-KO/pre-death state.
            try {
                PlayerData.SaveCurrentFile();
            } catch (Exception exception) {
                Plugin.Log.LogError($"Savestate: save-file rewrite failed: {exception.Message}");
            }
        }
    }

    private static void NotifyRestored() {
        Action handlers = Restored;
        if (handlers == null) {
            return;
        }
        foreach (Action handler in handlers.GetInvocationList()) {
            try {
                handler();
            } catch (Exception exception) {
                Plugin.Log.LogError($"Savestate: post-restore hook failed: {exception}");
            }
        }
    }

    private static bool AnyArmed() {
        string sceneName = PluginComponent.CurrentSceneName;
        foreach (Snapshot snapshot in slots) {
            if (snapshot != null && snapshot.IsValidForScene(sceneName)) {
                return true;
            }
        }
        return false;
    }

    private static void OnActiveSceneChanged(Scene from, Scene to) {
        InvalidateAll();
    }

    private static void OnSceneUnloaded(Scene scene) {
        AnimatorRegistry.ForgetSceneSprites(scene);
        InvalidateAll();
    }

    private static void InvalidateAll() {
        DestroyInterceptor.ClearRegisteredCaptures();
        CoroutineTracker.ClearRestoreHistory();
        ActivationReplay.Clear();
        for (int i = 0; i < SlotCount; i++) {
            slots[i] = null;
        }
        pendingSave = false;
        pendingRestore = false;
        DestroyInterceptor.Reset();
    }

    private void OnGUI() {
        if (!AnyArmed()) {
            return;
        }
        if (armedStyle == null) {
            armedStyle = new GUIStyle {
                alignment = TextAnchor.UpperRight,
                fontSize = 14,
                normal = { textColor = new Color(1f, 0.85f, 0.4f) },
                padding = new RectOffset(0, 20, 15, 0),
            };
        }
        GUI.Label(new Rect(Screen.width - 260, 0, 260, 30), $"SAVESTATE SLOT {activeSlot + 1}", armedStyle);
    }

    /// <summary>Disarms deferral ahead of any scene load/reload so teardown destroys are real.</summary>
    [HarmonyPatch]
    private static class SavestateSceneGuards {
        private static IEnumerable<MethodBase> TargetMethods() {
            List<MethodBase> targets = new List<MethodBase>();
            Type loaderType = typeof(SceneLoader);
            foreach (string name in new[] { "LoadLevel", "LoadScene", "ReloadLevel" }) {
                foreach (MethodInfo method in loaderType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)) {
                    if (method.Name == name && !method.IsAbstract && !method.IsConstructor) {
                        targets.Add(method);
                    }
                }
            }
            return targets;
        }

        [HarmonyPrefix]
        private static bool BeforeSceneLoad(MethodBase __originalMethod) {
            // Intercept retry before disarming. A skipped ReloadLevel never performs
            // scene teardown and the same slot must survive subsequent deaths.
            if (__originalMethod.Name == "ReloadLevel" && Settings.SavestateEnabled != null &&
                Settings.SavestateEnabled.Value && Settings.AutoRestoreOnRetry.Value &&
                slots[activeSlot] != null && slots[activeSlot].IsValidForScene(PluginComponent.CurrentSceneName) &&
                InPlayableLevel() && !SceneLoader.CurrentlyLoading) {
                pendingSave = false;
                pendingRestore = true;
                return false;
            }
            pendingSave = pendingRestore = false;
            DestroyInterceptor.Unarm();
            return true;
        }
    }
}
