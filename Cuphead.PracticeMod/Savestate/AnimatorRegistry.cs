using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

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

    // Unity can bind a newly enabled controller against the sprites currently
    // on its renderers. An attack frame is a bad default when a later state
    // stops animating that renderer. Remember scene values before the first tick.
    private static readonly Dictionary<int, Dictionary<SpriteRenderer, Sprite>> SceneSprites =
        new Dictionary<int, Dictionary<SpriteRenderer, Sprite>>();

    public static void RememberSceneSprites(Scene scene, LoadSceneMode mode) {
        GameObject[] roots = scene.GetRootGameObjects();
        bool hasLevel = false;
        foreach (GameObject root in roots) {
            if (root.GetComponentInChildren<Level>(true) != null) {
                hasLevel = true;
                break;
            }
        }
        if (!hasLevel) {
            return;
        }
        Dictionary<SpriteRenderer, Sprite> sprites = new Dictionary<SpriteRenderer, Sprite>();
        foreach (GameObject root in roots) {
            foreach (SpriteRenderer renderer in root.GetComponentsInChildren<SpriteRenderer>(true)) {
                sprites[renderer] = renderer.sprite;
            }
        }
        SceneSprites[scene.handle] = sprites;
    }

    public static void ForgetSceneSprites(Scene scene) {
        SceneSprites.Remove(scene.handle);
    }

    public static void PrepareSpriteDefaults(Snapshot snapshot) {
        Dictionary<SpriteRenderer, Sprite> sprites;
        if (!SceneSprites.TryGetValue(SceneManager.GetActiveScene().handle, out sprites)) {
            return;
        }
        foreach (GameObjectRecord go in snapshot.GameObjects) {
            if (!go.ActiveInHierarchy) {
                continue;
            }
            foreach (ComponentRecord record in go.Components) {
                if (!(record.Component is Animator animator) || animator == null ||
                    record.Enabled != true || animator.isActiveAndEnabled) {
                    continue;
                }
                foreach (SpriteRenderer renderer in animator.GetComponentsInChildren<SpriteRenderer>(true)) {
                    Sprite initial;
                    if (snapshot.Identity.Contains(renderer) && sprites.TryGetValue(renderer, out initial)) {
                        renderer.sprite = initial;
                    }
                }
            }
        }
    }

    public static void Prune() {
        for (int i = CrossFades.Count - 1; i >= 0; i--) {
            if (CrossFades[i].Animator == null) {
                CrossFades.RemoveAt(i);
            }
        }
    }

    public static void Capture(Snapshot snapshot) {
        Prune();
        // Match the newest request for each transitioning layer. A request
        // for the default layer (-1) is resolved against the actual destination.
        HashSet<KeyValuePair<int, int>> seen = new HashSet<KeyValuePair<int, int>>();
        for (int i = CrossFades.Count - 1; i >= 0; i--) {
            CrossFadeRecord record = CrossFades[i];
            Animator animator = record.Animator;
            if (!snapshot.Identity.Contains(animator) || !animator.isActiveAndEnabled) {
                continue;
            }
            for (int layer = 0; layer < animator.layerCount; layer++) {
                if ((record.Layer >= 0 && record.Layer != layer) || !animator.IsInTransition(layer)) {
                    continue;
                }
                AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(layer);
                if (!next.IsName(record.StateName) ||
                    !seen.Add(new KeyValuePair<int, int>(animator.GetInstanceID(), layer))) {
                    continue;
                }
                // Transition progress already incorporates speed and pauses. Keep
                // the duration in its original units (seconds or normalized time).
                float progress = Mathf.Clamp01(animator.GetAnimatorTransitionInfo(layer).normalizedTime);
                float remaining = record.Duration * (1f - progress);
                if (remaining > 0f) {
                    snapshot.PendingCrossFades.Add(new CrossFadeRecord(
                        animator, record.StateName, remaining, layer, record.FixedTime));
                }
            }
        }
    }

    public static void Restore(Snapshot snapshot) {
        CrossFades.Clear();
        foreach (TriggerRecord trigger in snapshot.PendingTriggers) {
            if (trigger.Animator != null) {
                trigger.Animator.SetTrigger(trigger.Hash);
            }
        }
        foreach (CrossFadeRecord crossFade in snapshot.PendingCrossFades) {
            if (crossFade.Animator == null) {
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
        if (animator == null || string.IsNullOrEmpty(stateName)) {
            return;
        }
        CrossFades.Add(new CrossFadeRecord(animator, stateName, duration, layer, fixedTime));
        if (CrossFades.Count > 256) {
            CrossFades.RemoveRange(0, CrossFades.Count - 256);
        }
    }

    [HarmonyPatch(typeof(Animator), nameof(Animator.CrossFade), new[] { typeof(string), typeof(float) })]
    [HarmonyPrefix]
    private static void TrackCrossFade(Animator __instance, [HarmonyArgument(0)] string stateName, [HarmonyArgument(1)] float normalizedTransitionDuration) {
        RecordCrossFade(__instance, stateName, normalizedTransitionDuration, -1, false);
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
        RecordCrossFade(__instance, stateName, fixedTransitionDuration, -1, true);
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
