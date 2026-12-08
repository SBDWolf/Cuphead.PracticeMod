using System.Diagnostics;
using HarmonyLib;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// Temporary diagnostic for Grim's background-after-reload issue: logs every
/// Behaviour.set_enabled on background/rain/copy renderers within 12 seconds of a
/// savestate restore, with the caller stack, to find what re-enables the replacement
/// background clones after the restore's disable pass ran.
/// </summary>
[HarmonyPatch]
internal static class SpriteEnabledProbe {
    private static int _logged;

    private static bool WindowOpen {
        get {
            return CoroutineTracker.RecentRestoreFrame >= 0 &&
                   Time.frameCount >= CoroutineTracker.RecentRestoreFrame &&
                   Time.frameCount < CoroutineTracker.RecentRestoreFrame + 720 &&
                   _logged < 30;
        }
    }

    [HarmonyPatch(typeof(Renderer), "set_enabled", new[] { typeof(bool) })]
    [HarmonyPrefix]
    private static void TrackSetEnabled(Renderer __instance, [HarmonyArgument(0)] bool value) {
        if (!WindowOpen || !(__instance is SpriteRenderer)) {
            return;
        }
        string name = __instance.gameObject.name;
        if (!name.Contains("dragon_") && !name.Contains("Copy") && !name.Contains("Rain")) {
            return;
        }
        _logged++;
        StackTrace stack = new StackTrace(1, false);
        string callers = "";
        for (int i = 0; i < stack.FrameCount && i < 4; i++) {
            System.Reflection.MethodBase method = stack.GetFrame(i).GetMethod();
            callers += " <- " + method.DeclaringType.Name + "." + method.Name;
        }
        Plugin.Log.LogInfo($"Savestate-SPE [{name}] enabled={value} frame={Time.frameCount}{callers}");
    }
}
