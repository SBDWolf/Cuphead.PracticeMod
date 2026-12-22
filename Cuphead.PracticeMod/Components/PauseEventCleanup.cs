using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace BepInEx.CupheadPracticeMod.Components;

[HarmonyPatch]
internal static class PauseEventCleanup {
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> TargetMethods() {
        yield return AccessTools.Method(typeof(LevelPlayerAnimationController), "Start");
        yield return AccessTools.Method(typeof(ArcadePlayerAnimationController), "Start");
    }

    // Both Start methods add both callbacks to the same static pause event.
    // The callbacks are empty in all four versions, but each keeps its controller
    // alive after scene unload. Remove only the two registrations just made.
    [HarmonyPostfix]
    private static void AfterStart(object __instance) {
        LevelPauseGUI.OnPauseEvent -= (Action)Delegate.CreateDelegate(typeof(Action), __instance, "OnGuiPause");
        LevelPauseGUI.OnPauseEvent -= (Action)Delegate.CreateDelegate(typeof(Action), __instance, "OnGuiUnpause");
    }
}
