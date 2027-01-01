#if v1_3
using System.Collections;
using DialoguerCore;
using HarmonyLib;

namespace BepInEx.CupheadPracticeMod.Components;

[HarmonyPatch]
internal static class BakeryLoadOverride {
    internal static readonly string[] Labels = { "With Cutscene", "Without Cutscene", "Trapdoor Open" };
    private const int VisitFlag = 23;
    private static BakeryVisit? pending, active;
    private static float visit;

    internal static void Request(BakeryVisit? option) => pending = option;

    // The counter can Start before the level. Both need the same visit state.
    [HarmonyPatch(typeof(Level), "Awake"), HarmonyPostfix]
    private static void AwakePostfix(Level __instance) {
        active = __instance is KitchenLevel ? pending : null;
        pending = null;
        visit = active == BakeryVisit.FirstVisit ? 0f : 1f;
    }

    [HarmonyPatch(typeof(KitchenLevel), "OnDestroy"), HarmonyPrefix]
    private static void DestroyPrefix() {
        if (SceneLoader.SceneName == LevelProperties.GetLevelScene(Levels.Kitchen) && !pending.HasValue)
            pending = active;
        active = null;
    }

    // Keep the simulated visit in memory. Dialoguer serializes its original
    // global array directly when MetSaltbaker causes a profile save.
    [HarmonyPatch(typeof(DialoguerDataManager), "GetGlobalFloat"), HarmonyPrefix]
    private static bool ReadVisit(int floatId, ref float __result) {
        if (!active.HasValue || floatId != VisitFlag) return true;
        __result = visit;
        return false;
    }

    [HarmonyPatch(typeof(DialoguerDataManager), "SetGlobalFloat"), HarmonyPrefix]
    private static bool WriteVisit(int floatId, float floatValue) {
        if (!active.HasValue || floatId != VisitFlag) return true;
        visit = floatValue;
        return false;
    }

    // Match CheckIfBossesCompleted without changing any actual boss records.
    [HarmonyPatch(typeof(KitchenLevel), "CheckIfBossesCompleted"), HarmonyPrefix]
    private static bool CheckPrefix(KitchenLevel __instance, ref bool ___trapDoorOpen) {
        if (!active.HasValue) return true;
        ___trapDoorOpen = active == BakeryVisit.TrapdoorOpen;
        if (___trapDoorOpen)
            __instance.StartCoroutine((IEnumerator)AccessTools.Method(typeof(KitchenLevel), "check_trigger_cr").Invoke(__instance, null));
        return false;
    }
}
#endif
