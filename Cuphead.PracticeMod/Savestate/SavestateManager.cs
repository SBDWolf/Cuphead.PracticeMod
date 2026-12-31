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
/// Ten slots per level. Saving captures the world inside the master end-of-frame
/// tick and arms destroy deferral. Scene changes only invalidate the live bindings.
/// </summary>
public class SavestateManager : PluginComponent {
    private const int SlotCount = 10;

    private sealed class LevelSlots {
        internal readonly Snapshot[] Live = new Snapshot[SlotCount];
        internal readonly PortableSnapshot[] Portable = new PortableSnapshot[SlotCount];
        // A failed portable capture must not resurrect an older file this session.
        internal readonly bool[] Overwritten = new bool[SlotCount];
    }

    private static readonly Dictionary<Levels, LevelSlots> banks = new Dictionary<Levels, LevelSlots>();

    private static LevelSlots CurrentSlots() {
        Levels level = Level.Current.CurrentLevel;
        if (!banks.TryGetValue(level, out var bank)) banks.Add(level, bank = new LevelSlots());
        return bank;
    }

    private static bool pendingSave;
    private static bool pendingRestore;
    private static SavestateFiles.UnknownSignerException approvedFile;
    private static int pruneCounter;
    private static int selectedSlot;

    /// <summary>
    /// Raised after a savestate was restored in place, inside the same end-of-frame tick and
    /// before anything can run against the restored world. The engine stays level-agnostic;
    /// level-specific follow-ups (re-rolled RNG starts) subscribe here instead.
    /// </summary>
    internal static event Action Restored;

    private void Awake() {
        Settings.SaveSavestatesToDisk.SettingChanged += DiskSettingChanged;
        SavestateFiles.Prepare(Settings.SaveSavestatesToDisk.Value);
        Settings.OnKeyUpdate += HandleKeys;
        HookHelper.ActiveSceneChanged(OnActiveSceneChanged);
        SceneManager.sceneLoaded += AnimatorRegistry.RememberSceneSprites;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
        StartCoroutine(MasterLoop());
    }

    private void OnDestroy() {
        Settings.SaveSavestatesToDisk.SettingChanged -= DiskSettingChanged;
        Settings.OnKeyUpdate -= HandleKeys;
        SceneManager.sceneLoaded -= AnimatorRegistry.RememberSceneSprites;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
    }

    private static void DiskSettingChanged(object sender, EventArgs args) {
        if (Settings.SaveSavestatesToDisk.Value) SavestateFiles.Prepare();
    }

    private static void HandleKeys() {
        if (pendingRestore || pendingSave) return;
        bool previous = Settings.SavestateSlotDecrement.IsDownEx();
        bool next = Settings.SavestateSlotIncrement.IsDownEx();
        if ((previous || next) && InsideLevel()) {
            selectedSlot = (selectedSlot + (previous ? SlotCount - 1 : 1)) % SlotCount;
            Toast.Show($"Savestate Slot {selectedSlot + 1}");
        }

        if (Settings.SaveState.IsDownEx()) {
            TryQueueSave();
        }
        if (Settings.LoadState.IsDownEx()) {
            TryQueueRestore();
        }
    }

    internal static bool TrackGameplayTimers => !SceneLoader.CurrentlyLoading && InPlayableLevel();

    private static bool InPlayableLevel() {
        Level level = Level.Current;
        return level != null && (level.type == Level.Type.Battle || level.type == Level.Type.Platforming);
    }

    private static bool InsideLevel() => !SceneLoader.CurrentlyLoading && PlayerData.inGame &&
        InPlayableLevel() && Level.Current.Started;

    private static bool TryQueueSave() {
        if (pendingSave || pendingRestore) {
            return false;
        }
        if (InsideLevel() && !Level.Current.Ending) {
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
        if (pendingSave || pendingRestore || DebugMenuRoot.MenuIsOpen()) return false;
        if (!InsideLevel()) {
            Toast.Show("Savestates only work mid-level");
            return false;
        }
        // Keep the in-place KO/death rewind available until the fade begins.
        if (PauseManager.state == PauseManager.State.Paused && !Level.Current.Ending) {
            Toast.Show("Cannot load while paused");
            return false;
        }
        pendingRestore = true;
        return true;
    }

    private static Snapshot BindSlot(LevelSlots bank, int slot, SavestateFiles.UnknownSignerException approved) {
        if (!Settings.PersistSavestates.Value) {
            Toast.Show($"Save Slot {slot + 1} is empty");
            return null;
        }
        var saved = bank.Portable[slot];
        if (saved == null && !bank.Overwritten[slot] && Settings.SaveSavestatesToDisk.Value)
            saved = approved != null ? approved.OpenApproved(Level.Current.CurrentLevel) :
                SavestateFiles.Load(Level.Current.CurrentLevel, slot);
        if (saved == null) {
            Toast.Show($"Save Slot {slot + 1} is empty");
            return null;
        }
        if (saved.LevelId != Level.Current.CurrentLevel || saved.Scene != SceneManager.GetActiveScene().name) {
            Toast.Show("Savestate belongs to another stage");
            return null;
        }
        if (saved.Mode != Level.Current.mode) {
            Toast.Show("Savestate needs the same difficulty");
            return null;
        }
        if (saved.Multiplayer != PlayerManager.Multiplayer) {
            Toast.Show("Savestate needs the same player count");
            return null;
        }
        var live = saved.Bind(slot);
        bank.Portable[slot] = saved;
        DestroyInterceptor.Armed = true;
        DestroyInterceptor.RegisterCapture(live);
        bank.Live[slot] = live;
        return live;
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
        if (!InsideLevel() || Level.Current.Ending ||
            CupheadTime.IsPaused() || Time.timeScale <= 0f) {
            Toast.Show("Cannot save while paused, ending or loading");
            return;
        }
        try {
            // A late activation must not be captured as initialized while
            // the component fields still contain their pre-Awake defaults.
            ActivationReplay.ReplayNativeActivations();
            var bank = CurrentSlots();
            int activeSlot = selectedSlot;
            Snapshot snapshot = SnapshotEngine.Capture(activeSlot);
            bank.Live[activeSlot] = snapshot;
            DestroyInterceptor.Armed = true;
            DestroyInterceptor.RegisterCapture(snapshot);
            bank.Overwritten[activeSlot] = true;
            bank.Portable[activeSlot] = null;
            // A scene-only save replaces any older portable copy in this slot.
            if (!Settings.PersistSavestates.Value) {
                Toast.Show($"Saved Slot {activeSlot + 1}");
                return;
            }
            try {
                bank.Portable[activeSlot] = PortableSnapshot.Capture(snapshot);
                if (Settings.SaveSavestatesToDisk.Value) SavestateFiles.Save(activeSlot, bank.Portable[activeSlot]);
                Toast.Show($"Saved Slot {activeSlot + 1}");
            } catch (Exception e) {
                Plugin.Log.LogError("Savestate: portable save failed: " + e);
                Toast.Show(bank.Portable[activeSlot] == null ? "Saved for this scene only (see log)" : "Saved in memory only (see log)");
            }
        } catch (Exception exception) {
            Plugin.Log.LogError($"Savestate: save failed: {exception}");
            Toast.Show("Save State failed (see log)");
        }
    }

    private static void DoRestore() {
        var approved = approvedFile;
        approvedFile = null;
        // The KO/death sequences already wrote the save file with post-event data before
        // this restore; remember it so the restored pre-event state can be re-persisted.
        if (!InsideLevel()) {
            Toast.Show("Savestates only work mid-level");
            return;
        }
        bool endingAtRestore = Level.Current.Ending;
        var bank = CurrentSlots();
        int activeSlot = selectedSlot;
        bool restored = false;
        try {
            Snapshot snapshot = bank.Live[activeSlot] ?? BindSlot(bank, activeSlot, approved);
            if (snapshot == null) return;
            SnapshotEngine.Restore(snapshot);
            restored = true;
            Toast.Show($"Loaded Slot {activeSlot + 1}");
            if (approved != null) {
                try { approved.Remember(); }
                catch (Exception e) {
                    Plugin.Log.LogWarning("Cannot remember savestate signer: " + e.Message);
                    Toast.Show("Loaded, but could not remember creator");
                }
            }
        } catch (SavestateFiles.UnknownSignerException exception) {
            var level = Level.Current;
            DebugMenuRoot.ConfirmSavestate(exception.Fingerprint, () => {
                if (level == Level.Current && selectedSlot == activeSlot && TryQueueRestore())
                    approvedFile = exception;
            });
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

    private static void OnActiveSceneChanged(Scene from, Scene to) {
        selectedSlot = 0;
        ClearLiveBindings();
    }

    private static void OnSceneUnloaded(Scene scene) {
        AnimatorRegistry.ForgetSceneSprites(scene);
        ClearLiveBindings();
    }

    private static void ClearLiveBindings() {
        DebugMenuRoot.CancelSavestatePrompt();
        approvedFile = null;
        DestroyInterceptor.ClearRegisteredCaptures();
        CoroutineTracker.ClearRestoreHistory();
        ActivationReplay.Clear();
        foreach (var bank in banks.Values) Array.Clear(bank.Live, 0, SlotCount);
        pendingSave = false;
        pendingRestore = false;
        DestroyInterceptor.Reset();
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
            pendingSave = pendingRestore = false;
            DestroyInterceptor.Unarm();
        }
    }
}
