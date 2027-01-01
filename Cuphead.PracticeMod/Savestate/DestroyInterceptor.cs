using System.Collections.Generic;
using System.Collections;
using HarmonyLib;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// While a savestate is armed, Destroy is deferred as deactivate-and-park so the captured
/// object graph stays alive until the snapshot is restored. Every object destroyed in a
/// savestated timeline must exist again after a restore, which is only possible if nothing
/// actually died between capture and load. Scene loads unarm first so real teardown destroys
/// pass through.
/// </summary>
[HarmonyPatch]
internal static class DestroyInterceptor {
    internal static bool Armed;
    internal static bool ForceRealDestroys;

    /// <summary>Captures in memory, used to null known references when the deferral parks a death.</summary>
    internal static readonly List<Snapshot> RegisteredCaptures = new List<Snapshot>();

    private static readonly HashSet<GameObject> ParkedGameObjects = new HashSet<GameObject>(new ObjectIdComparer<GameObject>());
    private static readonly HashSet<Component> ParkedComponents = new HashSet<Component>(new ObjectIdComparer<Component>());
    private static readonly Dictionary<Object, float> Delayed = new Dictionary<Object, float>(new ObjectIdComparer<Object>());
    private static readonly List<GameObject> DontDestroyRoots = new List<GameObject>();

    public static void RegisterCapture(Snapshot snapshot) {
        RegisteredCaptures.RemoveAll(previous => previous.Slot == snapshot.Slot);
        RegisteredCaptures.Add(snapshot);
    }

    public static void ClearRegisteredCaptures() {
        RegisteredCaptures.Clear();
    }

    public static void Unarm() {
        Armed = false;
    }

    public static void Reset() {
        Armed = false;
        Delayed.Clear();
        ParkedGameObjects.Clear();
        ParkedComponents.Clear();
    }

    public static void Prune() {
        UnityObjectSet.PruneDestroyed(ParkedGameObjects);
        UnityObjectSet.PruneDestroyed(ParkedComponents);
        for (int i = DontDestroyRoots.Count - 1; i >= 0; i--) {
            if (DontDestroyRoots[i] == null) {
                DontDestroyRoots.RemoveAt(i);
            }
        }
    }

    public static bool IsParked(GameObject gameObject) {
        return ParkedGameObjects.Contains(gameObject);
    }

    public static bool IsRetained(Object obj) {
        foreach (Snapshot snapshot in RegisteredCaptures) {
            if (snapshot.Identity.Contains(obj)) {
                return true;
            }
        }
        return false;
    }

    // A different slot owns this subtree. Its callbacks and fields are rewound
    // by the restore pipeline, so this is not a gameplay death.
    public static void HideForRestore(GameObject gameObject) {
        ParkedGameObjects.Add(gameObject);
        foreach (MonoBehaviour behaviour in gameObject.GetComponentsInChildren<MonoBehaviour>(true)) {
            if (behaviour != null && !FieldDumper.IsModType(behaviour.GetType())) {
                behaviour.CancelInvoke();
            }
        }
        if (gameObject.activeSelf) {
            gameObject.SetActive(false);
        }
    }

    public static void HideForRestore(Component component) {
        // Mark before disabling, as OnDisable can issue another Destroy.
        if (!(component is Rigidbody2D || component is Behaviour || component is Renderer || component is Collider)) {
            return;
        }
        ParkedComponents.Add(component);
        if (component is MonoBehaviour script) {
            script.CancelInvoke();
        }
        if (component is Rigidbody2D body) {
            body.simulated = false;
        } else {
            SnapshotEngine.SetComponentEnabled(component, false);
        }
    }

    public static bool IsParked(Component component) {
        return ParkedComponents.Contains(component);
    }

    public static IEnumerable<GameObject> GetAliveDontDestroyRoots() {
        Prune();
        return DontDestroyRoots;
    }

    public static void Park(GameObject gameObject) {
        if (ParkedGameObjects.Contains(gameObject)) {
            return;
        }
        ParkedGameObjects.Add(gameObject);
        foreach (MonoBehaviour behaviour in gameObject.GetComponentsInChildren<MonoBehaviour>(true)) {
            if (behaviour != null && !ParkedComponents.Contains(behaviour) && !FieldDumper.IsModType(behaviour.GetType())) {
                behaviour.CancelInvoke();
            }
        }
        // Emulate vanilla Destroy's immediate side effects: the game's own OnDestroy cleanup
        // (event unsubscriptions, registry removals) must run now, not at the eventual
        // real destroy, or lists like PauseManager.children keep stale entries.
        foreach (MonoBehaviour behaviour in gameObject.GetComponentsInChildren<MonoBehaviour>(true)) {
            if (behaviour != null && !ParkedComponents.Contains(behaviour) && !FieldDumper.IsModType(behaviour.GetType())) {
                InvokeOnDestroy(behaviour);
            }
        }
        gameObject.SetActive(false);
        NullCapturedReferences(gameObject);
    }

    private static void NullCapturedReferences(GameObject destroyed) {
        List<Object> doomed = new List<Object> { destroyed };
        NullCapturedReferencesFor(doomed);
    }

    // Unity's destroyed wrapper still exposes managed fields. Some actors mark state
    // Complete and destroy themselves in the same animation event. Their owner's
    // coroutine reads that final state on its next tick, even after Destroy.
    private static bool HasCompletedState(MonoBehaviour actor) {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var type = actor.GetType();
        var field = type.GetField("<state>k__BackingField", flags) ?? type.GetField("state", flags);
        return field != null && field.FieldType.IsEnum &&
            System.Enum.GetName(field.FieldType, field.GetValue(actor)) == "Complete";
    }

    /// <summary>
    /// Vanilla Destroy makes every stored reference to the object compare == null (fake-null
    /// semantics), which death-detection logic relies on (BaronessLevelCastle.CURRENT_MINI_BOSS
    /// style statics). The deferral keeps the object alive, so emulate the semantics by
    /// nulling captured-graph-known references in the live world. Snapshot values stay
    /// pristine: a load writes them back and resurrects the object with its references.
    /// </summary>
    private static void NullCapturedReferencesFor(List<Object> doomed) {
        if (RegisteredCaptures.Count == 0) {
            return;
        }
        HashSet<Object> doomedSet = new HashSet<Object>(doomed, new ObjectIdComparer<Object>());
        if (doomed[0] is GameObject root) {
            foreach (Component component in root.GetComponentsInChildren<Component>(true)) {
                if (component != null) {
                    doomedSet.Add(component);
                    doomedSet.Add(component.gameObject);
                }
            }
        }
        foreach (Snapshot snapshot in RegisteredCaptures) {
            if (!snapshot.UnityRefSlotsBuilt) {
                BuildUnityRefSlots(snapshot);
                snapshot.UnityRefSlotsBuilt = true;
            }
            if (snapshot.UnityRefSlots == null) {
                continue;
            }
            // Only fields that can hold a Unity object are scanned, and their LIVE value is
            // what gets checked: references assigned after the capture (lastFireMarcher-style
            // fields updated to later-spawned objects) must go fake-null too, matching
            // vanilla Destroy semantics for every holder, not just pre-capture ones.
            foreach (KeyValuePair<PlainNode, System.Reflection.FieldInfo> slot in snapshot.UnityRefSlots) {
                PlainNode node = slot.Key;
                UnityEngine.Object nodeUnity = node.Node as UnityEngine.Object;
                if (nodeUnity != null && (doomedSet.Contains(nodeUnity) ||
                    (nodeUnity is Component component && (IsParked(component) || IsParked(component.gameObject))))) {
                    // Keep the parked object's own internal state intact: its eventual real
                    // destroy re-runs OnDestroy against it.
                    continue;
                }
                object liveValue;
                try {
                    liveValue = slot.Value.GetValue(node.Node);
                } catch (System.Exception) {
                    continue;
                }
                Object unityValue = liveValue as Object;
                if (unityValue == null || !doomedSet.Contains(unityValue)) {
                    continue;
                }
                if (nodeUnity is MonoBehaviour && unityValue is MonoBehaviour actor && HasCompletedState(actor)) {
                    continue;
                }
                try {
                    slot.Value.SetValue(node.Node, null);
                } catch (System.Exception) {
                }
            }
            foreach (StaticNode staticNode in snapshot.Statics) {
                object liveValue;
                try {
                    liveValue = staticNode.Field.GetValue(null);
                } catch (System.Exception) {
                    continue;
                }
                Object unityValue = liveValue as Object;
                if (unityValue == null || !doomedSet.Contains(unityValue)) {
                    continue;
                }
                try {
                    staticNode.Field.SetValue(null, null);
                } catch (System.Exception) {
                }
            }
        }
    }

    /// <summary>Precomputes the (node, field) slots a park event can possibly touch: fields whose
    /// captured value is a Unity object or whose declared type can hold one. Iterator nodes
    /// are excluded outright (their Unity references get resurrected at load, never nulled).</summary>
    private static void BuildUnityRefSlots(Snapshot snapshot) {
        try {
            List<KeyValuePair<PlainNode, System.Reflection.FieldInfo>> slots = new List<KeyValuePair<PlainNode, System.Reflection.FieldInfo>>();
            foreach (PlainNode node in snapshot.PlainNodes) {
                if (node.Fields == null || node.Node is IEnumerator || FieldDumper.IsCompilerGeneratedIterator(node.Node.GetType())) {
                    continue;
                }
                for (int i = 0; i < node.Fields.Length; i++) {
                    if (node.Values[i] is Object || typeof(Object).IsAssignableFrom(node.Fields[i].FieldType)) {
                        slots.Add(new KeyValuePair<PlainNode, System.Reflection.FieldInfo>(node, node.Fields[i]));
                    }
                }
            }
            snapshot.UnityRefSlots = slots;
        } catch (System.Exception) {
            snapshot.UnityRefSlots = null;
        }
    }

    /// <summary>Runs the vanilla OnDestroy body now: SendMessage does not dispatch the magic
    /// "OnDestroy" name, and direct reflection keeps the HarmonyX miss-warning noise down for
    /// types that have no OnDestroy.</summary>
    private static void InvokeOnDestroy(Behaviour behaviour) {
        System.Reflection.MethodInfo method = behaviour.GetType().GetMethod(
            "OnDestroy",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
            null,
            System.Type.EmptyTypes,
            null);
        if (method != null) {
            try {
                method.Invoke(behaviour, null);
            } catch (System.Exception) {
            }
        }
    }

    public static void UnparkCaptured(Snapshot snapshot) {
        ParkedComponents.RemoveWhere(component => component != null && snapshot.Identity.Contains(component));
        ParkedGameObjects.RemoveWhere(gameObject => gameObject != null && snapshot.Identity.Contains(gameObject));
    }

    private static bool Defer(Object obj) {
        if (obj != null && Delayed.Count != 0) {
            Delayed.Remove(obj);
        }
        if (!Armed || ForceRealDestroys || obj == null) {
            return true;
        }
        if (obj is GameObject gameObject) {
            if (FieldDumper.IsModObject(gameObject)) {
                return true;
            }
            Park(gameObject);
            return false;
        }
        if (obj is Component component) {
            if (FieldDumper.IsModType(component.GetType()) || FieldDumper.IsModObject(component.gameObject)) {
                return true;
            }
            if (ParkedComponents.Contains(component)) {
                return false;
            }
            if (component is Behaviour || component is Rigidbody2D || component is Renderer || component is Collider) {
                HideForRestore(component);
                if (component is MonoBehaviour script) {
                    script.StopAllCoroutines();
                    InvokeOnDestroy(script);
                }
                NullCapturedReferencesFor(new List<Object> { component });
                return false;
            }
            GameObject owner = component.gameObject;
            if (!FieldDumper.IsModObject(owner)) {
                Park(owner);
                return false;
            }
        }
        return true;
    }

    [HarmonyPatch(typeof(Object), nameof(Object.Destroy), new[] { typeof(Object) })]
    [HarmonyPrefix]
    private static bool DeferDestroy(Object obj) {
        return Defer(obj);
    }

    [HarmonyPatch(typeof(Object), nameof(Object.Destroy), new[] { typeof(Object), typeof(float) })]
    [HarmonyPrefix]
    private static bool DeferDelayedDestroy(Object obj, float t) {
        if (t <= 0f || obj == null || ForceRealDestroys) {
            return Defer(obj);
        }
        // Unity cannot cancel a native delayed Destroy. Own gameplay deadlines
        // from the start of the fight so even the first save can rewind them.
        GameObject owner = obj is Component component ? component.gameObject : obj as GameObject;
        if (owner == null || FieldDumper.IsModObject(owner) || FieldDumper.IsModType(obj.GetType()) ||
            (!Armed && !SavestateManager.TrackGameplayTimers)) {
            return true;
        }
        float deadline = Time.time + t;
        if (!Delayed.TryGetValue(obj, out float previous) || deadline < previous) {
            Delayed[obj] = deadline;
        }
        return false;
    }

    public static void TickDelayed() {
        if (Delayed.Count == 0) {
            return;
        }
        List<Object> due = null;
        bool hasDestroyedKeys = false;
        foreach (var pair in Delayed) {
            if (pair.Key == null) {
                hasDestroyedKeys = true;
            } else if (pair.Value <= Time.time) {
                if (due == null) {
                    due = new List<Object>();
                }
                due.Add(pair.Key);
            }
        }
        // A dead key's instance ID can change to zero, so Remove(key) can
        // never find its original bucket. Preserve all live deadlines.
        if (hasDestroyedKeys) {
            var entries = new List<KeyValuePair<Object, float>>(Delayed);
            Delayed.Clear();
            foreach (var pair in entries) {
                if (pair.Key != null) {
                    Delayed.Add(pair.Key, pair.Value);
                }
            }
        }
        if (due == null) {
            return;
        }
        foreach (Object target in due) {
            if (Delayed.Remove(target) && target != null) {
                Object.Destroy(target);
            }
        }
    }

    public static void CaptureDelayed(Snapshot snapshot) {
        foreach (var pair in Delayed) {
            if (pair.Key != null && snapshot.Identity.Contains(pair.Key)) {
                snapshot.DestroyDelays.Add(pair.Key, Mathf.Max(0f, pair.Value - snapshot.CaptureTime));
            }
        }
    }

    public static void RestoreDelayed(Snapshot snapshot) {
        Delayed.Clear();
        foreach (var pair in snapshot.DestroyDelays) {
            if (pair.Key != null) {
                Delayed.Add(pair.Key, Time.time + pair.Value);
            }
        }
    }

    [HarmonyPatch(typeof(Object), nameof(Object.DestroyImmediate), new[] { typeof(Object) })]
    [HarmonyPrefix]
    private static bool DeferDestroyImmediate(Object obj) {
        return Defer(obj);
    }

    [HarmonyPatch(typeof(Object), nameof(Object.DestroyImmediate), new[] { typeof(Object), typeof(bool) })]
    [HarmonyPrefix]
    private static bool DeferDestroyImmediateWithAssets(Object obj, [HarmonyArgument(1)] bool allowDestroyingAssets) {
        return Defer(obj);
    }

    [HarmonyPatch(typeof(Object), nameof(Object.DontDestroyOnLoad), new[] { typeof(Object) })]
    [HarmonyPostfix]
    private static void TrackDontDestroyOnLoad(Object target) {
        GameObject gameObject = target is Component component ? component.gameObject : target as GameObject;
        // The scene loader owns transitions for the entire process. Neither
        // capture it nor park it as a new gameplay object during a rewind.
        if (gameObject != null && gameObject.transform.parent == null &&
            gameObject.GetComponent<SceneLoader>() == null && !DontDestroyRoots.Contains(gameObject)) {
            DontDestroyRoots.Add(gameObject);
        }
    }
}
