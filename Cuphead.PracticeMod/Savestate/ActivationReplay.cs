using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// Replays Awake/Start for the narrow class of objects whose Unity once-per-instance
/// message state is stale after a load: objects that were inactive at capture and were
/// first AWOKEN during the rewound pre-load window. Their captured state predates their
/// awakening while Unity still considers them awoken, so their next activation must
/// replay the messages (DevilLevelPlatform-style dormant arena content). Awoken-before-
/// capture objects (Wally Warbles' scene-load-then-self-deactivating small bird, pooled
/// effects) have a correct Unity flag and must never hear their messages again, or
/// activation-time side effects (self-deactivation, coroutine starts, subscriptions)
/// would double-run. Awoken-before-capture state is tracked through the game's own
/// AbstractMonoBehaviour.Awake, which every gameplay component derives from.
/// </summary>
[HarmonyPatch]
internal static class ActivationReplay {
    private static readonly HashSet<GameObject> Pending = new HashSet<GameObject>(new ObjectIdComparer<GameObject>());
    private static readonly HashSet<GameObject> CapturedInactive = new HashSet<GameObject>(new ObjectIdComparer<GameObject>());
    private static readonly HashSet<GameObject> ActivatedSinceCapture = new HashSet<GameObject>(new ObjectIdComparer<GameObject>());

    /// <summary>Every GameObject that has run a game Awake since tracking began.</summary>
    private static readonly HashSet<GameObject> AwokenEver = new HashSet<GameObject>(new ObjectIdComparer<GameObject>());
    /// <summary>The AwokenEver subset as of the last capture (dead references pruned).</summary>
    private static readonly HashSet<GameObject> AwokenPreCapture = new HashSet<GameObject>(new ObjectIdComparer<GameObject>());

    /// <summary>Called at capture: records which objects were dormant, resets tracking.</summary>
    public static void OnCapture(Snapshot snapshot) {
        CapturedInactive.Clear();
        ActivatedSinceCapture.Clear();
        Pending.Clear();
        AwokenPreCapture.Clear();
        foreach (GameObjectRecord goRecord in snapshot.GameObjects) {
            GameObject gameObject = goRecord.GameObject;
            if (gameObject == null) {
                continue;
            }
            if (AwokenEver.Contains(gameObject)) {
                AwokenPreCapture.Add(gameObject);
            }
            if (goRecord.ActiveInHierarchy) {
                continue;
            }
            CapturedInactive.Add(gameObject);
        }
    }

    public static void Schedule(Snapshot snapshot) {
        Pending.Clear();
        foreach (GameObjectRecord goRecord in snapshot.GameObjects) {
            GameObject gameObject = goRecord.GameObject;
            if (gameObject == null || goRecord.ActiveInHierarchy) {
                continue;
            }
            if (!ActivatedSinceCapture.Contains(gameObject) || AwokenPreCapture.Contains(gameObject)) {
                continue;
            }
            Pending.Add(gameObject);
        }
    }

    public static void Clear() {
        Pending.Clear();
        CapturedInactive.Clear();
        ActivatedSinceCapture.Clear();
        // AwokenEver intentionally persists across scene changes: references are
        // identity-stable, so stale entries from previous scenes never false-positive,
        // and scene-load awakenings of the new scene must stay tracked.
    }

    public static int PendingCount {
        get { return Pending.Count; }
    }

    public static bool HasPending {
        get { return Pending.Count > 0; }
    }

    [HarmonyPatch(typeof(AbstractMonoBehaviour), "Awake")]
    [HarmonyPostfix]
    private static void AfterGameAwake(AbstractMonoBehaviour __instance) {
        if ((object)__instance == null) {
            return;
        }
        AwokenEver.Add(__instance.gameObject);
    }

    [HarmonyPatch(typeof(GameObject), nameof(GameObject.SetActive))]
    [HarmonyPostfix]
    private static void AfterSetActive(GameObject __instance, bool value) {
        if (!value) {
            return;
        }
        if (CapturedInactive.Count > 0 && CapturedInactive.Contains(__instance)) {
            ActivatedSinceCapture.Add(__instance);
        }
        // Activating a parent implicitly wakes flagged children with activeSelf true.
        Transform transform = __instance.transform;
        for (int i = 0; i < transform.childCount; i++) {
            GameObject child = transform.GetChild(i).gameObject;
            if (child.activeInHierarchy && CapturedInactive.Contains(child)) {
                ActivatedSinceCapture.Add(child);
            }
        }
        if (Pending.Count == 0) {
            return;
        }
        if (Pending.Contains(__instance)) {
            ReplayActivation(__instance);
            return;
        }
        for (int i = 0; i < transform.childCount; i++) {
            GameObject child = transform.GetChild(i).gameObject;
            if (child.activeInHierarchy && Pending.Contains(child)) {
                ReplayActivation(child);
            }
        }
    }

    private static void ReplayActivation(GameObject gameObject) {
        Pending.Remove(gameObject);
        MonoBehaviour[] behaviours = gameObject.GetComponents<MonoBehaviour>();
        List<MonoBehaviour> gameBehaviours = new List<MonoBehaviour>();
        foreach (MonoBehaviour behaviour in behaviours) {
            if ((object)behaviour != null && !FieldDumper.IsModType(behaviour.GetType())) {
                gameBehaviours.Add(behaviour);
            }
        }
        // Vanilla ordering: every Awake, then every Start.
        foreach (MonoBehaviour behaviour in gameBehaviours) {
            InvokeMessage(behaviour, "Awake");
        }
        foreach (MonoBehaviour behaviour in gameBehaviours) {
            InvokeMessage(behaviour, "Start");
        }
        Transform transform = gameObject.transform;
        for (int i = 0; i < transform.childCount; i++) {
            GameObject child = transform.GetChild(i).gameObject;
            if (child.activeInHierarchy && Pending.Contains(child)) {
                ReplayActivation(child);
            }
        }
    }

    private static void InvokeMessage(MonoBehaviour behaviour, string name) {
        // Plain reflection: AccessTools.Method logs a HarmonyX warning for every miss,
        // which is noisy for components that legitimately have no Awake/Start.
        System.Reflection.MethodInfo method = behaviour.GetType().GetMethod(
            name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
        if (method != null) {
            try {
                method.Invoke(behaviour, null);
            } catch (System.Exception) {
            }
        }
    }
}
