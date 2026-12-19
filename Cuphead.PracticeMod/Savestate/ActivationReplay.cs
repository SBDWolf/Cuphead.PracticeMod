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
/// already started at capture must never replay Start. An animation can activate
/// collision children after Unity's Start pass. Track their tag setup and parent
/// registration separately even when the object is already active at capture.
/// </summary>
[HarmonyPatch]
internal static class ActivationReplay {
    private static readonly HashSet<GameObject> Pending = new HashSet<GameObject>(new ObjectIdComparer<GameObject>());
    private static readonly HashSet<GameObject> AwokenEver = new HashSet<GameObject>(new ObjectIdComparer<GameObject>());
    private static readonly HashSet<MonoBehaviour> Started = new HashSet<MonoBehaviour>(new ObjectIdComparer<MonoBehaviour>());
    private static readonly HashSet<MonoBehaviour> PendingStarts = new HashSet<MonoBehaviour>(new ObjectIdComparer<MonoBehaviour>());
    private static readonly HashSet<GameObject> PendingAwake = new HashSet<GameObject>(new ObjectIdComparer<GameObject>());

    [HarmonyPatch(typeof(DamageReceiverChild), "Start")]
    [HarmonyPostfix]
    private static void AfterReceiverStart(DamageReceiverChild __instance) {
        Started.Add(__instance);
    }

    [HarmonyPatch(typeof(CollisionChild), "Start")]
    [HarmonyPostfix]
    private static void AfterCollisionStart(CollisionChild __instance) {
        Started.Add(__instance);
    }

    private static bool TracksStart(MonoBehaviour behaviour) {
        return behaviour.GetType() == typeof(DamageReceiverChild) || behaviour.GetType() == typeof(CollisionChild);
    }

    [HarmonyPatch(typeof(AbstractMonoBehaviour), "Awake")]
    [HarmonyPostfix]
    private static void AfterGameAwake(AbstractMonoBehaviour __instance) {
        if ((object)__instance == null) {
            return;
        }
        AwokenEver.Add(__instance.gameObject);
    }

    public static void Prune() {
        AwokenEver.RemoveWhere(gameObject => gameObject == null);
        Started.RemoveWhere(component => component == null);
        Pending.RemoveWhere(gameObject => gameObject == null);
        PendingAwake.RemoveWhere(gameObject => gameObject == null);
        PendingStarts.RemoveWhere(component => component == null);
    }

    public static void CaptureAwokenPreCapture(Snapshot snapshot) {
        Prune();
        // A second save before reactivation still predates the pending messages.
        foreach (GameObject gameObject in AwokenEver) {
            if (!PendingAwake.Contains(gameObject)) {
                snapshot.AwokenPreCapture.Add(gameObject);
            }
        }
        foreach (GameObjectRecord record in snapshot.GameObjects) {
            foreach (ComponentRecord component in record.Components) {
                MonoBehaviour behaviour = component.Component as MonoBehaviour;
                if (behaviour != null && TracksStart(behaviour) &&
                    (!Started.Contains(behaviour) || PendingStarts.Contains(behaviour))) {
                    snapshot.UnstartedCollisionChildren.Add(behaviour);
                }
            }
        }
    }

    // DamageReceiverChild.Start copies the receiver's tag. If Unity ran it
    // without the Start postfix observing it, the live tag is the last
    // evidence of that initialization before the restore writes Untagged.
    public static void ObserveReceiverTag(GameObjectRecord record, string liveTag) {
        if (record.Tag != "Untagged" || liveTag == record.Tag) {
            return;
        }
        foreach (ComponentRecord component in record.Components) {
            if (component.Component is DamageReceiverChild child && child != null &&
                child.Receiver != null && liveTag == child.Receiver.tag) {
                Started.Add(child);
            }
        }
    }

    public static void Schedule(Snapshot snapshot) {
        Clear();
        HashSet<GameObject> preCapture = new HashSet<GameObject>(snapshot.AwokenPreCapture, new ObjectIdComparer<GameObject>());
        foreach (GameObjectRecord goRecord in snapshot.GameObjects) {
            GameObject gameObject = goRecord.GameObject;
            if (gameObject == null || goRecord.ActiveInHierarchy) {
                continue;
            }
            if (preCapture.Contains(gameObject) || !AwokenEver.Contains(gameObject)) {
                continue;
            }
            PendingAwake.Add(gameObject);
            Pending.Add(gameObject);
        }
        foreach (MonoBehaviour behaviour in snapshot.UnstartedCollisionChildren) {
            // Unity still owns the first Start if it never ran in the discarded timeline.
            if (behaviour != null && Started.Contains(behaviour)) {
                PendingStarts.Add(behaviour);
                Pending.Add(behaviour.gameObject);
            }
        }
    }

    public static void Clear() {
        Pending.Clear();
        PendingAwake.Clear();
        PendingStarts.Clear();
    }

    // Animator curves and hierarchy changes can activate an object entirely
    // inside Unity, bypassing the managed SetActive postfix. Only inspect the
    // objects whose one-time initialization was rewound, never the whole scene.
    public static void ReplayNativeActivations() {
        if (Pending.Count == 0 && PendingStarts.Count == 0) {
            return;
        }
        // Awake/Start can activate other objects and mutate Pending. Collect
        // first, then recheck activity and claim each replay exactly once.
        List<GameObject> active = null;
        foreach (GameObject gameObject in Pending) {
            if (gameObject != null && gameObject.activeInHierarchy) {
                if (active == null) {
                    active = new List<GameObject>();
                }
                active.Add(gameObject);
            }
        }
        if (active != null) {
            foreach (GameObject gameObject in active) {
                if (gameObject != null && gameObject.activeInHierarchy && Pending.Remove(gameObject)) {
                    ReplayActivation(gameObject);
                }
            }
        }

        // A disabled child can become enabled without a second SetActive.
        // Its Start is still due even though the GameObject replay is done.
        List<MonoBehaviour> ready = null;
        foreach (MonoBehaviour behaviour in PendingStarts) {
            if (behaviour != null && behaviour.isActiveAndEnabled && !Pending.Contains(behaviour.gameObject)) {
                if (ready == null) {
                    ready = new List<MonoBehaviour>();
                }
                ready.Add(behaviour);
            }
        }
        if (ready != null) {
            foreach (MonoBehaviour behaviour in ready) {
                ReplayChildStart(behaviour);
            }
        }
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
        ReplaySubtree(__instance);
    }

    private static void ReplaySubtree(GameObject gameObject) {
        if (Pending.Count == 0 || !gameObject.activeInHierarchy) {
            return;
        }
        if (Pending.Remove(gameObject)) {
            ReplayActivation(gameObject);
        }
        // Intermediate transforms need not have any scripts of their own.
        Transform transform = gameObject.transform;
        for (int i = 0; i < transform.childCount; i++) {
            ReplaySubtree(transform.GetChild(i).gameObject);
        }
    }

    private static void ReplayActivation(GameObject gameObject) {
        bool replayAwake = PendingAwake.Remove(gameObject);
        MonoBehaviour[] behaviours = gameObject.GetComponents<MonoBehaviour>();
        List<MonoBehaviour> gameBehaviours = new List<MonoBehaviour>();
        foreach (MonoBehaviour behaviour in behaviours) {
            if ((object)behaviour != null && !FieldDumper.IsModType(behaviour.GetType())) {
                gameBehaviours.Add(behaviour);
            }
        }
        // Vanilla ordering: every Awake, then every Start.
        if (replayAwake) {
            foreach (MonoBehaviour behaviour in gameBehaviours) {
                InvokeMessage(behaviour, "Awake");
            }
        }
        foreach (MonoBehaviour behaviour in gameBehaviours) {
            if (TracksStart(behaviour)) {
                ReplayChildStart(behaviour);
            } else if (replayAwake) {
                InvokeMessage(behaviour, "Start");
            }
        }
    }

    private static void ReplayChildStart(MonoBehaviour behaviour) {
        if (behaviour != null && behaviour.isActiveAndEnabled && PendingStarts.Remove(behaviour)) {
            InvokeMessage(behaviour, "Start");
        }
    }

    private static void InvokeMessage(MonoBehaviour behaviour, string name) {
        // Plain reflection: AccessTools.Method logs a HarmonyX warning for every miss,
        // which is noisy for components that legitimately have no Awake/Start.
        System.Reflection.MethodInfo method = behaviour.GetType().GetMethod(
            name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
            null, System.Type.EmptyTypes, null);
        if (method != null) {
            try {
                method.Invoke(behaviour, null);
            } catch (System.Exception exception) {
                Plugin.Log.LogWarning($"Savestate: replay of {behaviour.GetType().Name}.{name} failed: {exception.GetBaseException().Message}");
            }
        }
    }
}
