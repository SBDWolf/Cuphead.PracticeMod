using HarmonyLib;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// Temporary diagnostic for the Devil: logs StartBombEye/StartSkullEye/SpawnBomb/SpawnSpiral
/// plus animator SetTrigger/Play/CrossFade calls on the giant head's animator within 12
/// seconds of a savestate restore, to trace which path fires the eye attacks after a reload.
/// </summary>
[HarmonyPatch]
internal static class DevilSpawnProbe {
    private static int _logged;
    private static Animator _headAnimator;
    private static bool _headAnimatorResolved;

    private static bool WindowOpen {
        get {
            return CoroutineTracker.RecentRestoreFrame >= 0 &&
                   Time.frameCount > CoroutineTracker.RecentRestoreFrame &&
                   Time.frameCount < CoroutineTracker.RecentRestoreFrame + 720 &&
                   _logged < 40;
        }
    }

    private static void ResolveHeadAnimator() {
        if (_headAnimatorResolved) {
            return;
        }
        _headAnimatorResolved = true;
        DevilLevelGiantHead head = Object.FindObjectOfType<DevilLevelGiantHead>();
        if (head != null) {
            _headAnimator = head.GetComponent<Animator>();
        }
    }

    private static void Log(string what, string detail) {
        _logged++;
        Plugin.Log.LogInfo($"Savestate-AXE [{what}] frame={Time.frameCount} {detail}");
    }

    private static bool IsHeadAnimator(Animator animator) {
        ResolveHeadAnimator();
        return animator != null && animator == _headAnimator;
    }

    [HarmonyPatch(typeof(DevilLevelGiantHead), "StartBombEye")]
    [HarmonyPostfix]
    private static void AfterStartBombEye(DevilLevelGiantHead __instance) {
        if (WindowOpen) {
            Log("StartBombEye", "headState=" + __instance.state);
        }
    }

    [HarmonyPatch(typeof(DevilLevelGiantHead), "StartSkullEye")]
    [HarmonyPostfix]
    private static void AfterStartSkullEye(DevilLevelGiantHead __instance) {
        if (WindowOpen) {
            Log("StartSkullEye", "headState=" + __instance.state);
        }
    }

    [HarmonyPatch(typeof(DevilLevelGiantHead), "SpawnBomb")]
    [HarmonyPostfix]
    private static void AfterSpawnBomb(DevilLevelGiantHead __instance) {
        if (WindowOpen) {
            Log("SpawnBomb", DescribeHead("headState=" + __instance.state));
        }
    }

    [HarmonyPatch(typeof(DevilLevelGiantHead), "SpawnSpiral")]
    [HarmonyPostfix]
    private static void AfterSpawnSpiral(DevilLevelGiantHead __instance) {
        if (WindowOpen) {
            Log("SpawnSpiral", DescribeHead("headState=" + __instance.state));
        }
    }

    private static string DescribeHead(string prefix) {
        ResolveHeadAnimator();
        Animator animator = _headAnimator;
        string result = prefix;
        if (animator != null) {
            AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
            bool inTransition = animator.IsInTransition(0);
            AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);
            result += $" animHash={state.fullPathHash} t={state.normalizedTime:F2} len={state.length:F2}" +
                      $" trans={inTransition} nextHash={(next.fullPathHash != 0 ? next.fullPathHash.ToString() : "none")}";
        }
        return result;
    }

    [HarmonyPatch(typeof(Animator), nameof(Animator.SetTrigger), new[] { typeof(int) })]
    [HarmonyPrefix]
    private static void TrackHeadTriggerHash(Animator __instance, [HarmonyArgument(0)] int hash) {
        if (WindowOpen && IsHeadAnimator(__instance)) {
            Log("SetTrigger", "hash=" + hash);
        }
    }

    [HarmonyPatch(typeof(Animator), nameof(Animator.SetTrigger), new[] { typeof(string) })]
    [HarmonyPrefix]
    private static void TrackHeadTriggerName(Animator __instance, [HarmonyArgument(0)] string name) {
        if (WindowOpen && IsHeadAnimator(__instance)) {
            Log("SetTrigger", "name=" + name);
        }
    }

    [HarmonyPatch(typeof(Animator), nameof(Animator.Play), new[] { typeof(int), typeof(int), typeof(float) })]
    [HarmonyPrefix]
    private static void TrackHeadPlayHash(Animator __instance, [HarmonyArgument(0)] int hash, [HarmonyArgument(1)] int layer, [HarmonyArgument(2)] float time) {
        if (WindowOpen && IsHeadAnimator(__instance)) {
            Log("Play", "hash=" + hash + " layer=" + layer + " time=" + time.ToString("F2"));
        }
    }

    [HarmonyPatch(typeof(Animator), nameof(Animator.Play), new[] { typeof(string) })]
    [HarmonyPrefix]
    private static void TrackHeadPlayName(Animator __instance, [HarmonyArgument(0)] string name) {
        if (WindowOpen && IsHeadAnimator(__instance)) {
            Log("Play", "name=" + name);
        }
    }

    [HarmonyPatch(typeof(Animator), nameof(Animator.CrossFade), new[] { typeof(string), typeof(float), typeof(int) })]
    [HarmonyPrefix]
    private static void TrackHeadCrossFade(Animator __instance, [HarmonyArgument(0)] string name, [HarmonyArgument(1)] float duration, [HarmonyArgument(2)] int layer) {
        if (WindowOpen && IsHeadAnimator(__instance)) {
            Log("CrossFade", "name=" + name + " dur=" + duration.ToString("F2") + " layer=" + layer);
        }
    }

    [HarmonyPatch(typeof(Animator), nameof(Animator.CrossFadeInFixedTime), new[] { typeof(string), typeof(float), typeof(int) })]
    [HarmonyPrefix]
    private static void TrackHeadCrossFadeFixed(Animator __instance, [HarmonyArgument(0)] string name, [HarmonyArgument(1)] float duration, [HarmonyArgument(2)] int layer) {
        if (WindowOpen && IsHeadAnimator(__instance)) {
            Log("CrossFadeFixed", "name=" + name + " dur=" + duration.ToString("F2") + " layer=" + layer);
        }
    }
}
