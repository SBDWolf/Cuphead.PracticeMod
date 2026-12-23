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
        current = data;
        try {
            PracticeProfile.Populate(data);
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
