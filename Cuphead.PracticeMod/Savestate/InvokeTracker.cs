using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// Records pending MonoBehaviour.Invoke/InvokeRepeating calls so a restore can cancel the
/// live ones and re-issue them with their originally scheduled fire times.
/// </summary>
[HarmonyPatch]
internal static class InvokeTracker {
    private static readonly List<InvokeRecord> Pending = new List<InvokeRecord>();

    public static void Prune() {
        for (int i = Pending.Count - 1; i >= 0; i--) {
            if (Pending[i].Behaviour == null) {
                Pending.RemoveAt(i);
            }
        }
    }

    public static void Capture(Snapshot snapshot) {
        Prune();
        foreach (InvokeRecord record in Pending) {
            // Non-repeating invokes that already fired are not part of the world anymore.
            if (!record.Repeating && record.TargetTime <= Time.time) {
                continue;
            }
            snapshot.Invokes.Add(record);
        }
    }

    public static void Restore(Snapshot snapshot) {
        // Cancel every live pending invoke (the registry covers all of them), then re-issue
        // with remaining delays anchored to the captured fire time.
        MonoBehaviour lastCancelled = null;
        foreach (InvokeRecord record in snapshot.Invokes) {
            if (record.Behaviour == null || record.Behaviour == lastCancelled) {
                continue;
            }
            record.Behaviour.CancelInvoke();
            lastCancelled = record.Behaviour;
        }
        foreach (InvokeRecord record in snapshot.Invokes) {
            if (record.Behaviour == null) {
                continue;
            }
            float remaining = record.TargetTime - Time.time;
            if (record.Repeating) {
                record.Behaviour.InvokeRepeating(record.Method, Mathf.Max(0f, remaining), record.Period);
            } else if (remaining > 0f) {
                record.Behaviour.Invoke(record.Method, remaining);
            }
        }
    }

    [HarmonyPatch(typeof(MonoBehaviour), nameof(MonoBehaviour.Invoke), new[] { typeof(string), typeof(float) })]
    [HarmonyPostfix]
    private static void TrackInvoke(MonoBehaviour __instance, string methodName, float time) {
        if (FieldDumper.IsModType(__instance.GetType())) {
            return;
        }
        Pending.Add(new InvokeRecord(__instance, methodName, Time.time + time, false, 0f));
    }

    [HarmonyPatch(typeof(MonoBehaviour), nameof(MonoBehaviour.InvokeRepeating), new[] { typeof(string), typeof(float), typeof(float) })]
    [HarmonyPostfix]
    private static void TrackInvokeRepeating(MonoBehaviour __instance, string methodName, float time, float repeatRate) {
        if (FieldDumper.IsModType(__instance.GetType())) {
            return;
        }
        Pending.Add(new InvokeRecord(__instance, methodName, Time.time + time, true, repeatRate));
    }

    [HarmonyPatch(typeof(MonoBehaviour), nameof(MonoBehaviour.CancelInvoke), new[] { typeof(string) })]
    [HarmonyPrefix]
    private static void UntrackCancelMethod(MonoBehaviour __instance, string methodName) {
        for (int i = Pending.Count - 1; i >= 0; i--) {
            InvokeRecord record = Pending[i];
            if (record.Behaviour == __instance && record.Method == methodName) {
                Pending.RemoveAt(i);
            }
        }
    }

    [HarmonyPatch(typeof(MonoBehaviour), nameof(MonoBehaviour.CancelInvoke), new Type[0])]
    [HarmonyPrefix]
    private static void UntrackCancelAll(MonoBehaviour __instance) {
        for (int i = Pending.Count - 1; i >= 0; i--) {
            if (Pending[i].Behaviour == __instance) {
                Pending.RemoveAt(i);
            }
        }
    }
}
