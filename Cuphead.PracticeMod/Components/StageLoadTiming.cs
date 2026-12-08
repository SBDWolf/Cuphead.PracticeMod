using HarmonyLib;

namespace BepInEx.CupheadPracticeMod.Components;

internal static class StageLoadTiming {
    private static Levels? pending;
    private static Levels? active;

    public static void Request(Levels level) {
        pending = level;
    }

    public static void Clear() {
        pending = null;
        active = null;
    }
    [HarmonyPatch(typeof(Level), "Start")]
    [HarmonyPrefix]
    private static void StartPrefix(Level __instance) {
        if (__instance == null) {
            return;
        }
        // Vanilla LoadScene sets EndTransitionDelay to 0.6s at load time, but on fast
        // same-scene reloads the loader icon fade can overwrite it before the level's start
        // coroutine reads it (0.4f + EndTransitionDelay at Level.Start). Re-apply the vanilla
        // value at the last moment so quick restarts keep their load-in delay.
        SceneLoader.EndTransitionDelay = 0.6f;
        if (pending.HasValue && pending.Value == __instance.CurrentLevel) {
            active = pending;
            pending = null;
            return;
        }
        if (active.HasValue && active.Value == __instance.CurrentLevel) {
            return;
        }
        pending = null;
    }


    [HarmonyPatch(typeof(Level), "OnDestroy")]
    [HarmonyPrefix]
    private static void DestroyPrefix(Level __instance) {
        if (!active.HasValue || __instance == null || __instance.CurrentLevel != active.Value) {
            return;
        }
        bool sameSceneReload = SceneLoader.CurrentLevel == active.Value &&
            SceneLoader.SceneName == LevelProperties.GetLevelScene(active.Value);
        if (sameSceneReload) {
            pending = active;
        } else {
            active = null;
        }
    }
}
