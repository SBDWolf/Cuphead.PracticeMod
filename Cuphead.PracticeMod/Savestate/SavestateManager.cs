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
    private static SavestateManager instance;

    /// <summary>
    /// Raised after a savestate was restored in place, inside the same end-of-frame tick and
    /// before anything can run against the restored world. The engine stays level-agnostic;
    /// level-specific follow-ups (re-rolled RNG starts) subscribe here instead.
    /// </summary>
    internal static event Action Restored;

    private void Awake() {
        instance = this;
        Plugin.Log.LogInfo($"Savestate module build stamp: {System.IO.File.GetLastWriteTime(typeof(SavestateManager).Assembly.Location):yyyy-MM-dd HH:mm:ss}");
        Settings.OnKeyUpdate += HandleKeys;
        HookHelper.ActiveSceneChanged(OnActiveSceneChanged);
        SceneManager.sceneUnloaded += OnSceneUnloaded;
        StartCoroutine(MasterLoop());
    }

    private void OnDestroy() {
        Settings.OnKeyUpdate -= HandleKeys;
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

    private static bool InPlayableLevel() {
        Level level = Level.Current;
        return level != null && (level.type == Level.Type.Battle || level.type == Level.Type.Platforming);
    }

    private static bool TryQueueSave() {
        if (pendingSave || pendingRestore) {
            return false;
        }
        if (PlayerData.inGame && InPlayableLevel() && Level.Current.Started && !Level.Current.Ending) {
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
        if (!InPlayableLevel() || !Level.Current.Started || Level.Current.Ending) {
            Toast.Show("Cannot load a savestate here");
            return false;
        }
        if (SceneLoader.CurrentlyLoading) {
            Toast.Show("Cannot load while the scene is loading");
            return false;
        }
        if (PauseManager.state == PauseManager.State.Paused) {
            Toast.Show("Cannot load while paused");
            return false;
        }
        if (DebugMenuRoot.MenuIsOpen()) {
            return false;
        }
        pendingRestore = true;
        return true;
    }

    private static IEnumerator MasterLoop() {
        WaitForEndOfFrame wait = new WaitForEndOfFrame();
        while (true) {
            yield return wait;
            CoroutineTracker.AdvanceFrame();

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
        try {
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
        Snapshot snapshot = slots[activeSlot];
        if (snapshot == null || !snapshot.IsValidForScene(SceneManager.GetActiveScene().name)) {
            Toast.Show("Savestate is no longer valid");
            return;
        }
        bool restored = false;
        try {
            SnapshotEngine.Restore(snapshot);
            HitboxRenderer.ResetDiagnostics();
            restored = true;
            Toast.Show($"Loaded Slot {activeSlot + 1}");
        } catch (Exception exception) {
            Plugin.Log.LogError($"Savestate: restore failed: {exception}");
            Toast.Show("Load State failed (see log)");
        }
        if (restored) {
            NotifyRestored();
        }
        if (instance != null) {
            instance.StartCoroutine(DelayedProbe(snapshot));
        }
    }

    /// <summary>A failing subscriber must not escape into the master loop, which owns every slot.</summary>
    private static void NotifyRestored() {
        try {
            Restored?.Invoke();
        } catch (Exception exception) {
            Plugin.Log.LogError($"Savestate: post-restore hook failed: {exception}");
        }
    }

    /// <summary>Temporary diagnostic: restored positions plus whether restarted coroutines tick.</summary>
    private static IEnumerator DelayedProbe(Snapshot snapshot) {
        yield return null;
        SnapshotEngine.LogDevilPlatforms("after load +1f");
        if (BepInEx.CupheadPracticeMod.Components.HitboxRenderer.DiagnosticsEnabled) {
            DumpBirdRenderers("after load +1f");
        }
        CoroutineTracker.LogTrainSpawner(snapshot, "after load +1f");
        SnapshotEngine.LogProbe("after load +1f", false);
        CoroutineTracker.LogAdvanceTest(snapshot);
        CoroutineTracker.LogFamilyCoroutineDetail(snapshot, "after load +1f");
        CoroutineTracker.LogCorStateAudit(snapshot, "after load +1f");
        for (int frame = 2; frame <= 30; frame++) {
            yield return null;
        }
        SnapshotEngine.LogDevilPlatforms("after load +30f");
        if (BepInEx.CupheadPracticeMod.Components.HitboxRenderer.DiagnosticsEnabled) {
            DumpBirdRenderers("after load +30f");
        }
        CoroutineTracker.LogTrainSpawner(snapshot, "after load +30f");
        SnapshotEngine.LogProbe("after load +30f", false);
        CoroutineTracker.LogAdvanceTest(snapshot);
        CoroutineTracker.LogFamilyCoroutineDetail(snapshot, "after load +30f");
        for (int frame = 31; frame <= 150; frame++) {
            yield return null;
        }
        if (BepInEx.CupheadPracticeMod.Components.HitboxRenderer.DiagnosticsEnabled) {
            DumpBirdRenderers("after load +150f");
        }
        SnapshotEngine.LogDevilPlatforms("after load +150f");
        for (int frame = 151; frame <= 400; frame++) {
            yield return null;
        }
        SnapshotEngine.LogDevilPlatforms("after load +400f");
        CoroutineTracker.LogCorStateAudit(snapshot, "after load +30f");
    }

    /// <summary>Temporary diagnostic: bird hitbox renderer state, independent of its own update loop.</summary>
    private static void DumpBirdRenderers(string stage) {
        try {
            List<Component> renderers = new List<Component>();
            foreach (GameObject root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()) {
                SnapshotEngine.CollectComponentsOfType(root.transform, typeof(HitboxRenderer), renderers);
            }
            foreach (Component component in renderers) {
                HitboxRenderer renderer = (HitboxRenderer)component;
                string parentName = renderer.transform.parent != null ? renderer.transform.parent.name : "null";
                System.Reflection.FieldInfo boxField = HarmonyLib.AccessTools.Field(typeof(HitboxRenderer), "boxColliders");
                System.Reflection.FieldInfo lineField = HarmonyLib.AccessTools.Field(typeof(HitboxRenderer), "boxCollidersLines");
                BoxCollider2D[] boxes = boxField != null ? (BoxCollider2D[])boxField.GetValue(renderer) : null;
                LineRenderer[] linesArr = lineField != null ? (LineRenderer[])lineField.GetValue(renderer) : null;
                int boxCount = renderer.gameObject.GetComponents<BoxCollider2D>().Length;
                int allColliderCount = renderer.gameObject.GetComponents<Collider2D>().Length;
                int childCount = renderer.transform.childCount;
                Plugin.Log.LogInfo($"Savestate-BIRD [{stage}] '{renderer.name}' parent={parentName} compEnabled={renderer.enabled} goActive={renderer.gameObject.activeInHierarchy} goSelf={renderer.gameObject.activeSelf} boxesField={(boxes == null ? "null" : boxes.Length.ToString())} linesField={(linesArr == null ? "null" : linesArr.Length.ToString())} goBoxColliders={boxCount} goAllColliders={allColliderCount} children={childCount}");
            }
        } catch (Exception exception) {
            Plugin.Log.LogInfo($"Savestate-BIRD [{stage}] dump failed: {exception.Message}");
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
        InvalidateAll();
    }

    private static void InvalidateAll() {
        DestroyInterceptor.ClearRegisteredCaptures();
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
        private static void BeforeSceneLoad() {
            DestroyInterceptor.Unarm();
        }
    }

    /// <summary>
    /// Optional death/retry interception: when enabled and armed, a retry restores the
    /// savestate instead of reloading the scene. Vanilla flow skips the BGM repitch, which
    /// the restore fixes through the audio mirror anyway.
    /// </summary>
    [HarmonyPatch]
    private static class RetryInterceptor {
        private static IEnumerable<MethodBase> TargetMethods() {
            List<MethodBase> targets = new List<MethodBase>();
            foreach (MethodInfo method in typeof(SceneLoader).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)) {
                if (method.Name == "ReloadLevel" && !method.IsAbstract) {
                    targets.Add(method);
                }
            }
            return targets;
        }

        [HarmonyPrefix]
        private static bool Intercept() {
            if (Settings.SavestateEnabled == null || !Settings.SavestateEnabled.Value || !Settings.AutoRestoreOnRetry.Value) {
                return true;
            }
            Snapshot snapshot = slots[activeSlot];
            if (snapshot == null || !snapshot.IsValidForScene(PluginComponent.CurrentSceneName) ||
                !InPlayableLevel() || SceneLoader.CurrentlyLoading) {
                return true;
            }
            DestroyInterceptor.Unarm();
            pendingRestore = true;
            return false;
        }
    }
}
