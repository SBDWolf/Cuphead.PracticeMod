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
            if (Pending[i].Behaviour == null ||
                (!Pending[i].Repeating && Pending[i].TargetTime < Time.time &&
                 !Pending[i].Behaviour.IsInvoking(Pending[i].Method))) {
                Pending.RemoveAt(i);
            }
        }
    }

    public static void Capture(Snapshot snapshot) {
        Prune();
        foreach (InvokeRecord record in Pending) {
            if (!snapshot.Identity.Contains(record.Behaviour) || !record.Behaviour.IsInvoking(record.Method)) {
                continue;
            }
            float target = record.TargetTime;
            if (target < snapshot.CaptureTime) {
                if (!record.Repeating || record.Period <= 0f) {
                    continue;
                }
                // Keep the cadence, including after several periods have elapsed.
                target += (Mathf.Floor((snapshot.CaptureTime - target) / record.Period) + 1f) * record.Period;
            }
            snapshot.Invokes.Add(new InvokeRecord(record.Behaviour, record.Method, target, record.Repeating, record.Period));
        }
    }

    public static void Restore(Snapshot snapshot) {
        // CancelInvoke mutates Pending through its prefix. Collect owners first,
        // including those with only post-capture calls.
        HashSet<MonoBehaviour> owners = new HashSet<MonoBehaviour>(new ObjectIdComparer<MonoBehaviour>());
        foreach (InvokeRecord record in Pending) {
            if (record.Behaviour != null && snapshot.Identity.Contains(record.Behaviour)) {
                owners.Add(record.Behaviour);
            }
        }
        foreach (MonoBehaviour owner in owners) {
            owner.CancelInvoke();
        }
        foreach (InvokeRecord record in snapshot.Invokes) {
            if (record.Behaviour == null) {
                continue;
            }
            float remaining = Mathf.Max(0f, record.TargetTime - snapshot.CaptureTime);
            if (record.Repeating) {
                record.Behaviour.InvokeRepeating(record.Method, remaining, record.Period);
            } else {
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
