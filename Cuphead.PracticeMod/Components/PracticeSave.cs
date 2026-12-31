using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine.SceneManagement;

namespace BepInEx.CupheadPracticeMod.Components;

[HarmonyPatch]
internal static class PracticeSave {
    private static PlayerData preview;
    private static PlayerData current;
    private static string previousDialogue;
#if v1_2 || v1_3
    private static bool previousPlayer1IsMugman;

    // Match SlotSelectScreen. Switch only between scenes so an existing player
    // and newly spawned effects always agree on the character.
    private static void ApplyCharacter() {
        PlayerManager.player1IsMugman = Config.Settings.PracticeSaveMugman.Value;
        current.isPlayer1Mugman = PlayerManager.player1IsMugman;
    }

    private static void OnSceneUnloaded(Scene scene) => ApplyCharacter();
#endif

    internal static bool Active => current != null;
    internal static bool AtSlotSelect => !PlayerData.inGame &&
        SceneManager.GetActiveScene().name == nameof(Scenes.scene_slot_select);

    // F7 can edit both loadouts before the player has selected a file.
    internal static PlayerData EquipmentData => AtSlotSelect ? (preview ??= PracticeEquipment.CreateProfile()) : PlayerData.Data;

    internal static void SaveEquipment() {
        if (AtSlotSelect || Active) {
            PracticeEquipment.Remember(EquipmentData);
        } else {
            PlayerData.SaveCurrentFile();
        }
    }

    // Remember explicit equipment edits, not temporary overrides from a stage.
    [HarmonyPostfix]
    [HarmonyPatch(typeof(MapEquipUI), "OnUnpause")]
    private static void AfterMapEquipment() {
        if (Active) PracticeEquipment.Remember(current);
    }

    internal static void Begin() {
        if (Active) return;
        PlayerData data = preview ?? PracticeEquipment.CreateProfile();
        preview = null;
        previousDialogue = Dialoguer.GetGlobalVariablesState();
#if v1_2 || v1_3
        previousPlayer1IsMugman = PlayerManager.player1IsMugman;
#endif
        current = data;
        try {
            PracticeProfile.Populate(data);
#if v1_2 || v1_3
            ApplyCharacter();
            SceneManager.sceneUnloaded += OnSceneUnloaded;
#endif
        } catch {
            End();
            throw;
        }
    }

    // Leave the actual slot array and slot index intact. PlayerData.Data goes
    // through this method in every supported build.
    [HarmonyPrefix]
    [HarmonyPatch(typeof(PlayerData), nameof(PlayerData.GetDataForSlot))]
    private static bool ReadSlot(int __0, ref PlayerData __result) {
        if (!Active || __0 != PlayerData.CurrentSaveFileIndex) return true;
        __result = current;
        return false;
    }

    // Save copies global dialogue into the real slot before it writes to disk.
    [HarmonyPrefix]
    [HarmonyPatch(typeof(PlayerData), "Save")]
    private static bool AllowSave() => !Active;

    [HarmonyPrefix]
    [HarmonyPatch(typeof(SlotSelectScreen), "Awake")]
    private static void End() {
        preview = null;
        if (!Active) return;
#if v1_2 || v1_3
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        PlayerManager.player1IsMugman = previousPlayer1IsMugman;
#endif
        current = null;
        Dialoguer.SetGlobalVariablesState(previousDialogue);
        previousDialogue = null;
    }

    [HarmonyPrefix]
    [HarmonyPatch(typeof(StartScreen), "Awake")]
    private static void ReturnToTitle() => End();
}

// A completed profile can satisfy achievement checks just by visiting a map.
// The online implementation differs between game versions and storefronts.
[HarmonyPatch]
internal static class PracticeAchievementGuard {
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods() {
        foreach (Type type in typeof(OnlineInterface).Assembly.GetTypes()) {
            if (type.IsInterface || (!typeof(OnlineInterface).IsAssignableFrom(type) &&
                type.Name != "LocalAchievementsManager")) continue;
            foreach (MethodInfo method in type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Public |
                BindingFlags.Instance | BindingFlags.Static)) {
                if (!method.IsAbstract && (method.Name == "UnlockAchievement" ||
                    method.Name == "SetStat" || method.Name == "IncrementStat")) yield return method;
            }
        }
    }

    [HarmonyPrefix]
    private static bool AllowProgress() => !PracticeSave.Active;
}
