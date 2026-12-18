using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// Tracks in-flight crossfades and replays them alongside the pending triggers read
/// from the animator at capture. Controller-driven transitions snap to the destination.
/// Injected arguments bind by index via HarmonyArgument: Unity renamed these parameters
/// between 5.6 (transitionDuration/normalizedTime/fixedTime) and 2017.4
/// (normalizedTransitionDuration/normalizedTimeOffset/fixedTransitionDuration), so name
/// matching cannot work across all four game versions.
/// </summary>
[HarmonyPatch]
internal static class AnimatorRegistry {
    private static readonly List<CrossFadeRecord> CrossFades = new List<CrossFadeRecord>();

    public static void Prune() {
        for (int i = CrossFades.Count - 1; i >= 0; i--) {
            if ((object)CrossFades[i].Animator == null) {
                CrossFades.RemoveAt(i);
            }
        }
    }


    public static void Capture(Snapshot snapshot) {
        Prune();
        // In-flight crossfades: the last one issued for a still-transitioning layer.
        Dictionary<Animator, CrossFadeRecord> lastPerAnimator = new Dictionary<Animator, CrossFadeRecord>(new ObjectIdComparer<Animator>());
        foreach (CrossFadeRecord crossFade in CrossFades) {
            lastPerAnimator[crossFade.Animator] = crossFade;
        }
        foreach (KeyValuePair<Animator, CrossFadeRecord> pair in lastPerAnimator) {
            Animator animator = pair.Key;
            CrossFadeRecord record = pair.Value;
            if (snapshot.CaptureTime - record.IssuedTime > 2f) {
                continue;
            }
            if (record.Layer < 0 || record.Layer >= animator.layerCount || !animator.IsInTransition(record.Layer)) {
                continue;
            }
            float sourceLength = animator.GetCurrentAnimatorStateInfo(record.Layer).length;
            float elapsed = Mathf.Max(0f, snapshot.CaptureTime - record.IssuedTime);
            float remaining = sourceLength > 0.0001f ? record.Duration - elapsed / sourceLength : 0f;
            if (remaining < 0.01f) {
                remaining = 0.01f;
            }
            snapshot.PendingCrossFades.Add(new CrossFadeRecord(
                animator, record.StateName, remaining, record.Layer, record.FixedTime, snapshot.CaptureTime));
        }
    }

    public static void Restore(Snapshot snapshot) {
        foreach (TriggerRecord trigger in snapshot.PendingTriggers) {
            if (trigger.Animator != null) {
                trigger.Animator.SetTrigger(trigger.Hash);
            }
        }
        foreach (CrossFadeRecord crossFade in snapshot.PendingCrossFades) {
            if ((object)crossFade.Animator == null) {
                continue;
            }
            if (crossFade.FixedTime) {
                crossFade.Animator.CrossFadeInFixedTime(crossFade.StateName, crossFade.Duration, crossFade.Layer);
            } else {
                crossFade.Animator.CrossFade(crossFade.StateName, crossFade.Duration, crossFade.Layer);
            }
        }
    }

    private static void RecordCrossFade(Animator animator, string stateName, float duration, int layer, bool fixedTime) {
        if ((object)animator == null || FieldDumper.IsModType(animator.GetType())) {
            return;
        }
        CrossFades.Add(new CrossFadeRecord(animator, stateName, duration, layer, fixedTime, Time.time));
        if (CrossFades.Count > 256) {
            CrossFades.RemoveRange(0, CrossFades.Count - 256);
        }
    }

    [HarmonyPatch(typeof(Animator), nameof(Animator.CrossFade), new[] { typeof(string), typeof(float) })]
    [HarmonyPrefix]
    private static void TrackCrossFade(Animator __instance, [HarmonyArgument(0)] string stateName, [HarmonyArgument(1)] float normalizedTransitionDuration) {
        RecordCrossFade(__instance, stateName, normalizedTransitionDuration, 0, false);
    }

    [HarmonyPatch(typeof(Animator), nameof(Animator.CrossFade), new[] { typeof(string), typeof(float), typeof(int) })]
    [HarmonyPrefix]
    private static void TrackCrossFadeLayer(Animator __instance, [HarmonyArgument(0)] string stateName, [HarmonyArgument(1)] float normalizedTransitionDuration, [HarmonyArgument(2)] int layer) {
        RecordCrossFade(__instance, stateName, normalizedTransitionDuration, layer, false);
    }

    [HarmonyPatch(typeof(Animator), nameof(Animator.CrossFade), new[] { typeof(string), typeof(float), typeof(int), typeof(float) })]
    [HarmonyPrefix]
    private static void TrackCrossFadeOffset(Animator __instance, [HarmonyArgument(0)] string stateName, [HarmonyArgument(1)] float normalizedTransitionDuration, [HarmonyArgument(2)] int layer, [HarmonyArgument(3)] float fixedTimeOffset) {
        RecordCrossFade(__instance, stateName, normalizedTransitionDuration, layer, false);
    }

    [HarmonyPatch(typeof(Animator), nameof(Animator.CrossFadeInFixedTime), new[] { typeof(string), typeof(float) })]
    [HarmonyPrefix]
    private static void TrackCrossFadeInFixedTime(Animator __instance, [HarmonyArgument(0)] string stateName, [HarmonyArgument(1)] float fixedTransitionDuration) {
        RecordCrossFade(__instance, stateName, fixedTransitionDuration, 0, true);
    }

    [HarmonyPatch(typeof(Animator), nameof(Animator.CrossFadeInFixedTime), new[] { typeof(string), typeof(float), typeof(int) })]
    [HarmonyPrefix]
    private static void TrackCrossFadeInFixedTimeLayer(Animator __instance, [HarmonyArgument(0)] string stateName, [HarmonyArgument(1)] float fixedTransitionDuration, [HarmonyArgument(2)] int layer) {
        RecordCrossFade(__instance, stateName, fixedTransitionDuration, layer, true);
    }

    [HarmonyPatch(typeof(Animator), nameof(Animator.CrossFadeInFixedTime), new[] { typeof(string), typeof(float), typeof(int), typeof(float) })]
    [HarmonyPrefix]
    private static void TrackCrossFadeInFixedTimeOffset(Animator __instance, [HarmonyArgument(0)] string stateName, [HarmonyArgument(1)] float fixedTransitionDuration, [HarmonyArgument(2)] int layer, [HarmonyArgument(3)] float fixedTimeOffset) {
        RecordCrossFade(__instance, stateName, fixedTransitionDuration, layer, true);
    }
}
