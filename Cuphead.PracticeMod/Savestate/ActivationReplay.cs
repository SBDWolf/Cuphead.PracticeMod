using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// Restored worlds contain components whose GameObject was inactive-in-hierarchy at capture.
/// Unity runs Awake/Start exactly once per component instance, and it already ran during the
/// pre-load timeline, so activating them again after a load would skip both. Replay them at
/// the vanilla trigger point - the object's first activation after the restore - instead of
/// at restore time: Awake bodies legitimately start coroutines and touch scene services that
/// only exist once the object is live, so restore-time invocation breaks them.
///
/// Only objects whose captured state predates their awakening need the replay. AwokenEver
/// (a Harmony postfix on AbstractMonoBehaviour.Awake) records every Awake; a snapshot taken
/// at capture freezes which objects were already awake then. An object is scheduled iff it
/// was inactive at capture, was already awake by restore, and was NOT awake at capture -
/// i.e. its only awakening happened during the rewound window. Objects that never awoke at
/// all get their natural Awake on their first post-restore activation, and objects that were
/// already awake at capture (e.g. FlyingBirdLevelSmallBird, whose Start deactivates it after
/// scene-load setup) must never replay Start: the captured state already includes it.
/// </summary>
[HarmonyPatch]
internal static class ActivationReplay {
    private static readonly HashSet<GameObject> Pending = new HashSet<GameObject>(new ObjectIdComparer<GameObject>());
    private static readonly HashSet<GameObject> AwokenEver = new HashSet<GameObject>(new ObjectIdComparer<GameObject>());

    [HarmonyPatch(typeof(AbstractMonoBehaviour), "Awake")]
    [HarmonyPostfix]
    private static void AfterGameAwake(AbstractMonoBehaviour __instance) {
        if ((object)__instance == null) {
            return;
        }
        AwokenEver.Add(__instance.gameObject);
    }

    /// <summary>Freezes which objects were awake at capture; prune destroyed entries first.</summary>
    public static void CaptureAwokenPreCapture(Snapshot snapshot) {
        List<GameObject> alive = new List<GameObject>(AwokenEver.Count);
        foreach (GameObject gameObject in AwokenEver) {
            if ((object)gameObject != null && gameObject != null) {
                alive.Add(gameObject);
            }
        }
        AwokenEver.Clear();
        foreach (GameObject gameObject in alive) {
            AwokenEver.Add(gameObject);
        }
        snapshot.AwokenPreCapture.AddRange(AwokenEver);
    }

    public static void Schedule(Snapshot snapshot) {
        Pending.Clear();
        HashSet<GameObject> preCapture = new HashSet<GameObject>(snapshot.AwokenPreCapture, new ObjectIdComparer<GameObject>());
        foreach (GameObjectRecord goRecord in snapshot.GameObjects) {
            GameObject gameObject = goRecord.GameObject;
            if (gameObject == null || goRecord.ActiveInHierarchy) {
                continue;
            }
            if (preCapture.Contains(gameObject) || !AwokenEver.Contains(gameObject)) {
                continue;
            }
            Pending.Add(gameObject);
        }
    }

    public static void Clear() {
        Pending.Clear();
    }

    public static int PendingCount {
        get { return Pending.Count; }
    }

    /// <summary>Temporary diagnostic: snapshot of pending object names for the restore log.</summary>
    internal static System.Collections.Generic.IEnumerable<GameObject> PendingNames() {
        return new List<GameObject>(Pending);
    }

    public static bool HasPending {
        get { return Pending.Count > 0; }
    }

    [HarmonyPatch(typeof(GameObject), nameof(GameObject.SetActive))]
    [HarmonyPostfix]
    private static void AfterSetActive(GameObject __instance, bool value) {
        if (!value) {
            // Deactivation pauses coroutines permanently (vanilla never resumes them);
            // mark them so the capture does not resurrect zombie tickets on a later load.
            CoroutineTracker.MarkZombies();
        }
        if (!value || Pending.Count == 0) {
            return;
        }
        if (Pending.Contains(__instance)) {
            ReplayActivation(__instance);
            return;
        }
        // Activating a parent implicitly activates flagged children with activeSelf true.
        Transform transform = __instance.transform;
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
