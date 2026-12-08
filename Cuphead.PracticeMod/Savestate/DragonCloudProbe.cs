using HarmonyLib;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// Temporary diagnostic for the fast lone cloud after a Grim reload: logs every cloud
/// platform spawn/despawn with the number of live engine coroutines already tracked on
/// that platform, plus its speed field and the level SPEED static, to expose double-driven
/// move_cr coroutines after a restore.
/// </summary>
[HarmonyPatch]
internal static class DragonCloudProbe {
    private static readonly System.Reflection.FieldInfo SpeedField =
        HarmonyLib.AccessTools.Field(typeof(DragonLevelCloudPlatform), "speed");

    private static float SpeedOf(DragonLevelCloudPlatform platform) {
        return SpeedField != null && SpeedField.GetValue(platform) is float speed ? speed : float.NaN;
    }

    private static string DescribeLive(DragonLevelCloudPlatform platform) {
        System.Text.StringBuilder text = new System.Text.StringBuilder();
        foreach (CoroutineTracker.Tracked tracked in CoroutineTracker.Coroutines) {
            if (tracked.Behaviour != platform || (object)tracked.Handle == null || tracked.Handle == null) {
                continue;
            }
            if (text.Length > 0) {
                text.Append(", ");
            }
            text.Append(tracked.Enumerator.GetType().Name);
        }
        return text.Length > 0 ? text.ToString() : "none";
    }

    private static int LiveTracked(DragonLevelCloudPlatform platform) {
        int count = 0;
        foreach (CoroutineTracker.Tracked tracked in CoroutineTracker.Coroutines) {
            if (tracked.Behaviour == platform && (object)tracked.Handle != null && tracked.Handle != null) {
                count++;
            }
        }
        return count;
    }

    [HarmonyPatch(typeof(DragonLevelCloudPlatform), "GetProperties", new[] {
        typeof(DragonLevelPlatformManager), typeof(LevelProperties.Dragon.Clouds)
    })]
    [HarmonyPostfix]
    private static void AfterSpawnGetProperties(DragonLevelCloudPlatform __instance) {
        Plugin.Log.LogInfo($"Savestate-CLOUD [spawn] id={__instance.gameObject.GetInstanceID()} active={__instance.gameObject.activeInHierarchy} " +
            $"x={__instance.transform.position.x:F0} y={__instance.transform.position.y:F0} speed={SpeedOf(__instance)} " +
            $"staticSPEED={DragonLevel.SPEED} liveCor={LiveTracked(__instance)}");
    }

    [HarmonyPatch(typeof(DragonLevelPlatformManager), "DestroyObjectPool")]
    [HarmonyPostfix]
    private static void AfterDespawn(DragonLevelCloudPlatform obj) {
        Plugin.Log.LogInfo($"Savestate-CLOUD [despawn] id={obj.gameObject.GetInstanceID()} active={obj.gameObject.activeInHierarchy} " +
            $"x={obj.transform.position.x:F0} y={obj.transform.position.y:F0} liveCor={LiveTracked(obj)} coros={DescribeLive(obj)}");
    }

    [HarmonyPatch(typeof(DragonLevelCloudPlatform), "GetProperties", new[] {
        typeof(LevelProperties.Dragon.Clouds), typeof(bool)
    })]
    [HarmonyPostfix]
    private static void AfterUpdateProperties(DragonLevelCloudPlatform __instance, [HarmonyArgument(1)] bool firstTime) {
        if (!firstTime) {
            return;
        }
        Plugin.Log.LogInfo($"Savestate-CLOUD [first-spawn] active={__instance.gameObject.activeInHierarchy} " +
            $"speed={SpeedOf(__instance)} staticSPEED={DragonLevel.SPEED} liveCor={LiveTracked(__instance)}");
    }
}
