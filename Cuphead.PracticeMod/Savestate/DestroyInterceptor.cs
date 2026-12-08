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
    private static readonly List<Component> ParkedComponents = new List<Component>();
    private static readonly List<GameObject> DontDestroyRoots = new List<GameObject>();

    public static void RegisterCapture(Snapshot snapshot) {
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
        ParkedGameObjects.Clear();
        ParkedComponents.Clear();
    }

    public static void Prune() {
        ParkedComponents.RemoveAll(component => component == null);
        for (int i = DontDestroyRoots.Count - 1; i >= 0; i--) {
            if (DontDestroyRoots[i] == null) {
                DontDestroyRoots.RemoveAt(i);
            }
        }
    }

    public static bool IsParked(GameObject gameObject) {
        return ParkedGameObjects.Contains(gameObject);
    }

    public static void SnapshotPreexistingParked(Snapshot snapshot) {
        snapshot.PreexistingParked.Clear();
        foreach (GameObject parked in ParkedGameObjects) {
            if (parked != null) {
                snapshot.PreexistingParked.Add(parked);
            }
        }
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
            if ((object)behaviour != null && !FieldDumper.IsModType(behaviour.GetType())) {
                behaviour.CancelInvoke();
            }
        }
        // Emulate vanilla Destroy's immediate side effects: the game's own OnDestroy cleanup
        // (event unsubscriptions, registry removals) must run now, not at the eventual
        // real destroy, or lists like PauseManager.children keep stale entries.
        foreach (MonoBehaviour behaviour in gameObject.GetComponentsInChildren<MonoBehaviour>(true)) {
            if ((object)behaviour != null && !FieldDumper.IsModType(behaviour.GetType())) {
                InvokeOnDestroy(behaviour);
            }
        }
        gameObject.SetActive(false);
        NullCapturedReferences(gameObject);
    }

    /// <summary>
    /// Vanilla Destroy makes every stored reference to the object compare == null (fake-null
    /// semantics), which death-detection logic relies on (BaronessLevelCastle.CURRENT_MINI_BOSS
    /// style statics). The deferral keeps the object alive, so emulate the semantics by
    /// nulling captured-graph-known references in the live world. Snapshot values stay
    /// pristine: a load writes them back and resurrects the object with its references.
    /// </summary>
    private static void NullCapturedReferences(GameObject destroyed) {
        List<Object> doomed = new List<Object> { destroyed };
        NullCapturedReferencesFor(doomed);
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
        GameObject root = doomed[0] as GameObject;
        if (root != null) {
            foreach (Component component in root.GetComponentsInChildren<Component>(true)) {
                if ((object)component != null && !doomed.Contains(component)) {
                    doomed.Add(component);
                }
            }
        }
        HashSet<Object> doomedSet = new HashSet<Object>(doomed, new ObjectIdComparer<Object>());
        int nulled = 0;
        List<string> details = new List<string>();
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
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
                if (nodeUnity != null && doomedSet.Contains(nodeUnity)) {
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
                try {
                    slot.Value.SetValue(node.Node, null);
                    nulled++;
                    if (details.Count < 16) {
                        details.Add(node.Node.GetType().Name + "." + slot.Value.Name);
                    }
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
                    nulled++;
                    if (details.Count < 16) {
                        details.Add(staticNode.Field.DeclaringType.Name + "." + staticNode.Field.Name);
                    }
                } catch (System.Exception) {
                }
            }
        }
        watch.Stop();
        ParkTiming(watch.ElapsedMilliseconds, nulled, RegisteredCaptures.Count);
        if (nulled > 0) {
            Plugin.Log.LogInfo($"Savestate: parked death: {doomed[0].GetType().Name} '{(doomed[0] != null ? doomed[0].name : "?")}' nulled {nulled} captured-graph references{(details.Count > 0 ? ": " + string.Join(", ", details.ToArray()) : "")}");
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

    private static int parkEventCount;
    private static long parkEventTotalMs;
    private static int parkEventTotalNulled;

    /// <summary>Debug-level running average; invisible in the console unless Debug logging is on.</summary>
    private static void ParkTiming(long elapsedMs, int nulled, int captureCount) {
        parkEventCount++;
        parkEventTotalMs += elapsedMs;
        parkEventTotalNulled += nulled;
        if (parkEventCount % 32 == 0) {
            Plugin.Log.LogDebug($"Savestate: park events: {parkEventCount} avg={((double)parkEventTotalMs / parkEventCount):F2}ms total={parkEventTotalNulled} nulls captures={captureCount}");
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
        ParkedComponents.RemoveAll(component => component != null && snapshot.Identity.Contains(component.gameObject));
        ParkedGameObjects.RemoveWhere(gameObject => gameObject != null && snapshot.Identity.Contains(gameObject));
    }

    public static void ClearParked() {
        ParkedGameObjects.Clear();
        ParkedComponents.Clear();
    }

    private static bool Defer(Object obj) {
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
            if (component is Behaviour behaviour && !FieldDumper.IsModType(component.GetType())) {
                behaviour.enabled = false;
                InvokeOnDestroy(behaviour);
                NullCapturedReferencesFor(new List<Object> { component });
                ParkedComponents.Add(component);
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
        return Defer(obj);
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
        if (target is GameObject gameObject && (object)gameObject != null &&
            !DontDestroyRoots.Contains(gameObject)) {
            DontDestroyRoots.Add(gameObject);
        }
    }
}
