using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using BepInEx.CupheadPracticeMod.Components;
using BepInEx.CupheadPracticeMod.Config;
using BepInEx.CupheadPracticeMod.Menu;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// Independent slots per level. Saving captures the world inside the master end-of-frame
/// tick and arms destroy deferral. Scene changes only invalidate the live bindings.
/// </summary>
public class SavestateManager : PluginComponent {
    private const int SlotCount = 100;
    private const float SlotRepeatDelay = 0.4f;
    private const float SlotRepeatInterval = 0.05f;
    private static int heldStep, lastHeldFrame;
    private static float nextSlotRepeat;

    private sealed class LevelSlots {
        internal readonly Snapshot[] Live = new Snapshot[SlotCount];
        internal readonly PortableSnapshot[] Portable = new PortableSnapshot[SlotCount];
        internal readonly SavestateFiles.SlotFile[] Files = new SavestateFiles.SlotFile[SlotCount];
        // A memory-only save or failed write must never pick up an older disk slot.
        internal readonly bool[] MemoryOnly = new bool[SlotCount];

        internal bool UseDisk(int slot) => Settings.PersistSavestates.Value &&
            Settings.SaveSavestatesToDisk.Value && !MemoryOnly[slot];

        internal bool IsFree(int slot, SavestateFiles.SlotFile file) {
            if (UseDisk(slot)) return file == null;
            return Live[slot] == null && (!Settings.PersistSavestates.Value || Portable[slot] == null);
        }
    }

    private static readonly Dictionary<string, LevelSlots> banks = new Dictionary<string, LevelSlots>();

    private static LevelSlots CurrentSlots() {
        string group = SavestateFiles.SlotGroup(Level.Current.CurrentLevel);
        if (!banks.TryGetValue(group, out var bank)) banks.Add(group, bank = new LevelSlots());
        return bank;
    }

    private static bool pendingSave;
    private static bool pendingRestore;
    private static bool openingTransition;
    private static SavestateFiles.UnknownSignerException approvedFile;
    private static SavestateFiles.SlotFile approvedSource;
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
        if (Settings.SaveSavestatesToDisk.Value) SavestateFiles.Prepare();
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

    private static bool JumpActive(ConfigEntry<KeyboardShortcut> setting, bool held = false) {
        var binding = setting.Value;
        if (binding.MainKey >= KeyCode.JoystickButton0) return held ? setting.IsHeldEx() : setting.IsDownEx();
        if (binding.MainKey == KeyCode.None) return false;
        if (held ? !UnityInput.Current.GetKey(binding.MainKey) : !UnityInput.Current.GetKeyDown(binding.MainKey)) return false;
        // The default jumps should work with either Ctrl even while moving or firing.
        // Custom shortcuts use the same keyboard/controller rules as other controls.
        if (binding.Equals(setting.DefaultValue))
            return UnityInput.Current.GetKey(KeyCode.LeftControl) || UnityInput.Current.GetKey(KeyCode.RightControl);
        return held ? setting.IsHeldEx() : setting.IsDownEx();
    }

    private static bool StillHeld(int step) {
        switch (step) {
            case -10: return JumpActive(Settings.SavestateSlotDecrementTen, held: true);
            case 10: return JumpActive(Settings.SavestateSlotIncrementTen, held: true);
            case -1: return Settings.SavestateSlotDecrement.IsHeldEx();
            case 1: return Settings.SavestateSlotIncrement.IsHeldEx();
            default: return false;
        }
    }

    private static int SlotStep() {
        // A plain F8/F9 binding also fires with Ctrl held. Apply only one step.
        int step = JumpActive(Settings.SavestateSlotDecrementTen) ? -10 :
            JumpActive(Settings.SavestateSlotIncrementTen) ? 10 :
            Settings.SavestateSlotDecrement.IsDownEx() ? -1 :
            Settings.SavestateSlotIncrement.IsDownEx() ? 1 : 0;
        if (step == 0 && heldStep == 0) return 0;
        // Repeat only the original action. A gap in input polling (e.g. F7)
        // or releasing part of a chord requires a fresh press.
        if (!InsideLevel() || (step == 0 && (Time.frameCount != lastHeldFrame + 1 || !StillHeld(heldStep)))) {
            heldStep = 0;
            return 0;
        }
        lastHeldFrame = Time.frameCount;
        if (step != 0) {
            heldStep = step;
            nextSlotRepeat = Time.unscaledTime + SlotRepeatDelay;
        } else {
            if (Time.unscaledTime < nextSlotRepeat) return 0;
            nextSlotRepeat = Time.unscaledTime + SlotRepeatInterval;
        }
        return heldStep;
    }

    private static void HandleKeys() {
        if (pendingRestore || pendingSave) return;
        int step = SlotStep();
        if (step != 0) {
            selectedSlot = (selectedSlot + SlotCount + step) % SlotCount;
            string message = $"Savestate Slot {selectedSlot + 1}";
            try {
                var bank = CurrentSlots();
                var file = bank.UseDisk(selectedSlot)
                    ? SavestateFiles.Find(Level.Current.CurrentLevel, selectedSlot) : null;
                if (bank.IsFree(selectedSlot, file)) message += " (Free)";
                Toast.ShowSlot(message, file?.Name);
            } catch (SavestateFiles.DuplicateSlotException e) {
                Toast.Show(e.Message);
            } catch (Exception e) {
                Plugin.Log.LogWarning("Savestate: cannot check slot name: " + e.Message);
                Toast.Show(message);
            }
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
        return level != null && (level.type == Level.Type.Battle || level.type == Level.Type.Platforming ||
            level.type == Level.Type.Tutorial);
    }

    // Started waits for the Ready animation. Initialized already has the
    // players, camera, HUD and intro coroutine needed for a complete snapshot.
    private static bool InsideLevel() => (!SceneLoader.CurrentlyLoading || openingTransition) && PlayerData.inGame &&
        InPlayableLevel() && Level.Current.Initialized;

    private static bool CanCapturePause() {
        if (PausedCapture.ResumeScale <= 0f) return false;
        if (!CupheadTime.IsPaused()) return true;
        return PausedCapture.Menu() != null;
    }

    // Some noncombat levels set Ending to lock controls during dialogue.
    private static bool CanCaptureLevel() => InsideLevel() && (!Level.Current.Ending ||
        (Level.Current.type == Level.Type.Tutorial && DialogueSnapshot.Active));

    private static bool TryQueueSave() {
        if (pendingSave || pendingRestore) {
            return false;
        }
        if (CanCaptureLevel()) {
            if (!CanCapturePause()) {
                Toast.Show("Wait for gameplay or the main pause menu");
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
        if (!CanRestorePause()) {
            Toast.Show("Wait for gameplay or the main pause menu");
            return false;
        }
        pendingRestore = true;
        return true;
    }

    // Keep KO/death rewinds available until the fade begins. Other temporary
    // pauses (supers, join prompts, submenus) aren't the player's pause menu.
    private static bool CanRestorePause() => Level.Current.Ending ||
        PauseManager.state != PauseManager.State.Paused || PausedCapture.Menu() != null;

    private static Snapshot BindSlot(LevelSlots bank, int slot, SavestateFiles.SlotFile file,
        SavestateFiles.UnknownSignerException approved) {
        if (bank.IsFree(slot, file)) {
            Toast.Show($"Save Slot {slot + 1} is empty");
            return null;
        }
        bool cached = file == null || file.Matches(bank.Files[slot]);
        if (cached && bank.Live[slot] != null) return bank.Live[slot];
        var saved = cached ? bank.Portable[slot] : null;
        if (saved == null && file != null)
            saved = approved != null ? approved.OpenApproved(Level.Current.CurrentLevel) :
                SavestateFiles.Load(Level.Current.CurrentLevel, file);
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
        // A rename changes the path, but needn't rebuild a live scene. Only
        // reuse that binding after verifying and comparing the disk payload.
        if (!cached && bank.Live[slot] != null && bank.Portable[slot] != null &&
            System.Linq.Enumerable.SequenceEqual(saved.Data, bank.Portable[slot].Data)) {
            bank.Files[slot] = file;
            return bank.Live[slot];
        }
        var live = saved.Bind(slot);
        if (file != null) bank.Files[slot] = file;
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

            // The new level can already be ticking under the opening iris.
            // Queue input then, but let the loader finish its audio and scene
            // callbacks before capturing or replacing anything.
            if (openingTransition && SceneLoader.CurrentlyLoading) continue;
            openingTransition = false;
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
        if (!CanCaptureLevel() || !CanCapturePause()) {
            Toast.Show("Cannot save during a freeze or transition");
            return;
        }
        int activeSlot = selectedSlot;
        bool disk = Settings.PersistSavestates.Value && Settings.SaveSavestatesToDisk.Value;
        try {
            // Detect conflicts before replacing even the live snapshot.
            if (disk) SavestateFiles.Find(Level.Current.CurrentLevel, activeSlot);
            // A late activation must not be captured as initialized while
            // the component fields still contain their pre-Awake defaults.
            ActivationReplay.ReplayNativeActivations();
            var bank = CurrentSlots();
            Snapshot snapshot = SnapshotEngine.Capture(activeSlot);
            bank.Live[activeSlot] = snapshot;
            DestroyInterceptor.Armed = true;
            DestroyInterceptor.RegisterCapture(snapshot);
            bank.MemoryOnly[activeSlot] = true;
            bank.Files[activeSlot] = null;
            bank.Portable[activeSlot] = null;
            // A scene-only save replaces any older portable copy in this slot.
            if (!Settings.PersistSavestates.Value) {
                Toast.Show($"Saved Slot {activeSlot + 1}");
                return;
            }
            try {
                bank.Portable[activeSlot] = PortableSnapshot.Capture(snapshot);
                if (disk) {
                    bank.Files[activeSlot] = SavestateFiles.Save(activeSlot, bank.Portable[activeSlot]);
                    bank.MemoryOnly[activeSlot] = false;
                }
                Toast.Show($"Saved Slot {activeSlot + 1}");
            } catch (SavestateFiles.DuplicateSlotException e) {
                Toast.Show(e.Message);
            } catch (Exception e) {
                Plugin.Log.LogError("Savestate: portable save failed: " + e);
                Toast.Show(bank.Portable[activeSlot] == null ? "Saved for this scene only (see log)" : "Saved in memory only (see log)");
            }
        } catch (SavestateFiles.DuplicateSlotException e) {
            Toast.Show(e.Message);
        } catch (Exception exception) {
            Plugin.Log.LogError($"Savestate: save failed: {exception}");
            Toast.Show("Save State failed (see log)");
        }
    }

    private static void DoRestore() {
        var approved = approvedFile;
        var source = approvedSource;
        approvedFile = null;
        approvedSource = null;
        // The KO/death sequences already wrote the save file with post-event data before
        // this restore; remember it so the restored pre-event state can be re-persisted.
        if (!InsideLevel()) {
            Toast.Show("Savestates only work mid-level");
            return;
        }
        if (!CanRestorePause()) {
            Toast.Show("Wait for gameplay or the main pause menu");
            return;
        }
        bool endingAtRestore = Level.Current.Ending && Level.Current.type != Level.Type.Tutorial;
        int activeSlot = selectedSlot;
        bool restored = false;
        SavestateFiles.SlotFile file = null;
        try {
            var bank = CurrentSlots();
            if (bank.UseDisk(activeSlot)) file = SavestateFiles.Find(Level.Current.CurrentLevel, activeSlot);
            if (approved != null && !source.Matches(file)) {
                Toast.Show("Savestate changed. Load again.");
                return;
            }
            Snapshot snapshot = BindSlot(bank, activeSlot, file, approved);
            if (snapshot == null) return;
            SnapshotEngine.Restore(snapshot);
            restored = true;
            Toast.ShowSlot($"Loaded Slot {activeSlot + 1}", file?.Name);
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
                if (level == Level.Current && selectedSlot == activeSlot && TryQueueRestore()) {
                    approvedFile = exception;
                    approvedSource = file;
                }
            });
        } catch (SavestateFiles.DuplicateSlotException e) {
            Toast.Show(e.Message);
        } catch (PortableCompatibilityException exception) {
            Plugin.Log.LogWarning("Savestate: " + exception);
            Toast.Show(exception.Message);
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
        openingTransition = SceneLoader.CurrentlyLoading;
        ClearLiveBindings();
    }

    private static void OnSceneUnloaded(Scene scene) {
        AnimatorRegistry.ForgetSceneSprites(scene);
        ClearLiveBindings();
    }

    private static void ClearLiveBindings() {
        heldStep = 0;
        DebugMenuRoot.CancelSavestatePrompt();
        approvedFile = null;
        approvedSource = null;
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
            openingTransition = false;
            pendingSave = pendingRestore = false;
            DialogueSnapshot.LeaveScene();
            DestroyInterceptor.Unarm();
        }
    }
}
