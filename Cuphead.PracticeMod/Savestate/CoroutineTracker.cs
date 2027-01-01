using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// Tracks every live coroutine on game behaviours and restores them.
///
/// Restart captured iterators in dependency order, preserving in-flight waits.
/// Wrapper handles stored by the game remain valid aliases after handoff.
/// </summary>
[HarmonyPatch]
internal static class CoroutineTracker {
    internal sealed class Tracked {
        public MonoBehaviour Behaviour;
        public IEnumerator Enumerator;
        public Coroutine Handle;
        public string MethodName;
        /// <summary>Set when the owner GameObject deactivated while this coroutine lived: Unity</summary>
        /// <summary>pauses it and never resumes it, so vanilla restarts equivalent logic fresh.</summary>
        public bool Zombie;
    }

    internal static readonly List<Tracked> Coroutines = new List<Tracked>();

    internal static readonly Dictionary<Coroutine, CoroutineRecord> RecordsByWrapperHandle = new Dictionary<Coroutine, CoroutineRecord>();
    internal static readonly Dictionary<CoroutineRecord, Coroutine> HandedHandles = new Dictionary<CoroutineRecord, Coroutine>();
    internal static readonly Dictionary<object, float> WaitTargets = new Dictionary<object, float>(FieldDumper.RefComparer);
    internal static readonly Dictionary<object, float> RealtimeWaitTargets = new Dictionary<object, float>(FieldDumper.RefComparer);

    public static void ClearRestoreHistory() {
        RecordsByWrapperHandle.Clear();
        HandedHandles.Clear();
    }

    private static int StateOf(object enumerator) {
        if (enumerator == null) {
            return int.MinValue;
        }
        FieldInfo[] fields = FieldDumper.GetInstanceFields(enumerator.GetType());
        foreach (FieldInfo field in fields) {
            if (field.Name.Contains("1__state") || field.Name == "$PC") {
                try {
                    return (int)field.GetValue(enumerator);
                } catch (Exception) {
                    return int.MinValue;
                }
            }
        }
        return int.MinValue;
    }

    /// <summary>Marks tracked coroutines as zombies when their owner stops being active in
    /// hierarchy: Unity pauses them there and never resumes them, so they must not be
    /// captured or restarted (the game starts equivalent logic fresh on reactivation).</summary>
    public static void MarkZombies() {
        foreach (Tracked tracked in Coroutines) {
            if (tracked.Zombie) {
                continue;
            }
            if (tracked.Behaviour == null || !tracked.Behaviour.gameObject.activeInHierarchy) {
                tracked.Zombie = true;
            }
        }
    }

    public static void Prune() {
        for (int i = Coroutines.Count - 1; i >= 0; i--) {
            Tracked tracked = Coroutines[i];
            if (tracked.Behaviour == null || tracked.Handle == null || tracked.Zombie || StateOf(tracked.Enumerator) == -1) {
                // Zombies have alive tickets but never run again (their owner was deactivated);
                // dropping them here keeps the tracked list bounded as pool cycles accumulate.
                Coroutines.RemoveAt(i);
            }
        }
        PruneWaitTargets(WaitTargets, Time.time);
        PruneWaitTargets(RealtimeWaitTargets, Time.realtimeSinceStartup);
    }

    private static void PruneWaitTargets(Dictionary<object, float> targets, float now) {
        List<object> stale = null;
        foreach (KeyValuePair<object, float> pair in targets) {
            if (pair.Value < now - 30f) {
                if (stale == null) {
                    stale = new List<object>();
                }
                stale.Add(pair.Key);
            }
        }
        if (stale == null) {
            return;
        }
        foreach (object key in stale) {
            targets.Remove(key);
        }
    }

    public static void Capture(Snapshot snapshot, GraphWalker walker) {
        snapshot.CaptureTime = Time.time;
        Prune();
        foreach (var pair in RecordsByWrapperHandle) {
            if (HandedHandles.TryGetValue(pair.Value, out Coroutine live) && live != null) {
                snapshot.CoroutineAliases[pair.Key] = live;
            }
        }
        HashSet<object> capturedEnumerators = new HashSet<object>(FieldDumper.RefComparer);
        foreach (Tracked tracked in Coroutines) {
            if (tracked.Handle == null) {
                continue;
            }
            if (tracked.Enumerator.GetType().DeclaringType == typeof(CoroutineTracker)) {
                // Our own restart wrappers: capturing them would multiply persistent wrapper
                // tickets every load and double-drive the coroutines they wrap. Their driven
                // records are captured in the second pass below.
                continue;
            }
            // Disabling a script alone does not stop Unity coroutines.
            if (!tracked.Behaviour.gameObject.activeInHierarchy || DestroyInterceptor.IsParked(tracked.Behaviour)) {
                continue;
            }
            capturedEnumerators.Add(tracked.Enumerator);
            CoroutineRecord record = new CoroutineRecord(tracked.Behaviour, tracked.Enumerator, tracked.Handle);
            BuildChain(record);
            record.MethodName = tracked.MethodName;
            CaptureRecord(snapshot, walker, record);
        }
        // Second pass: coroutines whose engine ticket is held by one of our restart
        // wrappers (pending replay or waiting on an inner's real ticket). Their state is
        // live but ticket-less, so the first pass cannot see them.
        foreach (Tracked tracked in Coroutines) {
            if (tracked.Enumerator.GetType().DeclaringType != typeof(CoroutineTracker)) {
                continue;
            }
            CoroutineRecord drivenRecord;
            if (!RecordsByWrapperHandle.TryGetValue(tracked.Handle, out drivenRecord)) {
                continue;
            }
            if (drivenRecord == null || drivenRecord.Enumerator == null || drivenRecord.Behaviour == null) {
                continue;
            }
            if (capturedEnumerators.Contains(drivenRecord.Enumerator)) {
                continue;
            }
            if (!drivenRecord.Behaviour.gameObject.activeInHierarchy || DestroyInterceptor.IsParked(drivenRecord.Behaviour)) {
                continue;
            }
            // Clone: the original record object is shared with other slots' snapshots.
            drivenRecord = new CoroutineRecord(drivenRecord.Behaviour, drivenRecord.Enumerator, tracked.Handle);
            capturedEnumerators.Add(drivenRecord.Enumerator);
            BuildChain(drivenRecord);
            object pending = tracked.Enumerator.Current;
            // A nested game iterator may now be executing inside the wrapper.
            // BuildChain already followed its Current to the deepest live wait.
            if (!(pending is IEnumerator) || pending is CustomYieldInstruction) {
                drivenRecord.Chain[drivenRecord.Chain.Count - 1].CapturedCurrent = pending;
            }
            drivenRecord.MethodName = tracked.MethodName;
            CaptureRecord(snapshot, walker, drivenRecord);
        }
    }

    private static void CaptureRecord(Snapshot snapshot, GraphWalker walker, CoroutineRecord record) {
        object pending = record.Chain[record.Chain.Count - 1].CapturedCurrent;
        if (pending is Coroutine wrapper && snapshot.CoroutineAliases.TryGetValue(wrapper, out Coroutine live)) {
            record.Chain[record.Chain.Count - 1].CapturedCurrent = live;
        }
        // The global constructor registry is pruned periodically. Freeze remaining
        // time in the slot now so waiting minutes before loading changes nothing.
        if (pending is WaitForSeconds && WaitTargets.TryGetValue(pending, out float target)) {
            record.RemainingWait = Mathf.Max(0f, target - snapshot.CaptureTime);
        } else if (pending is WaitForSecondsRealtime && RealtimeWaitTargets.TryGetValue(pending, out float realtime)) {
            record.RemainingWait = Mathf.Max(0f, realtime - Time.realtimeSinceStartup);
        }
        snapshot.Coroutines.Add(record);
        foreach (ChainLevel level in record.Chain) {
            walker.DiscoverValue(level.Enumerator);
        }
    }

    private static void BuildChain(CoroutineRecord record) {
        object level = record.Enumerator;
        while (true) {
            object current;
            try {
                current = ((IEnumerator)level).Current;
            } catch {
                current = null;
            }
            record.Chain.Add(new ChainLevel((IEnumerator)level, current));
            IEnumerator sub = current as IEnumerator;
            if (sub == null || sub is CustomYieldInstruction || record.Chain.Count >= 16) {
                break;
            }
            level = sub;
        }
    }

    public static void StopTracked() {
        ClearRestoreHistory();
        // Restart-all: stop every live tracked ticket and rebuild each captured coroutine
        // from its captured state. In-place restoration proved unsound on Unity 5.6: tickets
        // killed between capture and load (deactivation via the destroy deferral, pooling)
        // are not detectably dead there, so matched chains were resumed as no-ops on dead
        // tickets, freezing bosses and spawned projectiles.
        List<Tracked> live = new List<Tracked>();
        foreach (Tracked tracked in Coroutines) {
            if (tracked.Handle != null && tracked.Behaviour != null && !tracked.Zombie) {
                live.Add(tracked);
            }
        }
        foreach (Tracked tracked in live) {
            // StopCoroutine re-enters UntrackByHandle, which removes the entry from the
            // registry; the Clear below covers any remainder.
            try {
                tracked.Behaviour.StopCoroutine(tracked.Handle);
            } catch (Exception exception) {
                Plugin.Log.LogWarning($"Savestate: failed to stop coroutine: {exception.Message}");
            }
        }
        Coroutines.Clear();
    }

    public static void Restore(Snapshot snapshot) {
        // OnEnable and animator evaluation may have created fresh tickets.
        StopTracked();
        Dictionary<Coroutine, CoroutineRecord> recordsByHandle = new Dictionary<Coroutine, CoroutineRecord>();
        foreach (CoroutineRecord record in snapshot.Coroutines) {
            if (record.Behaviour != null && record.Handle != null) {
                recordsByHandle[record.Handle] = record;
            }
        }

        // Chain members below the outermost level are driven by their outer's restart
        // wrapper; starting them separately would double-drive their enumerators.
        HashSet<IEnumerator> drivenEnumerators = new HashSet<IEnumerator>();
        foreach (CoroutineRecord record in snapshot.Coroutines) {
            for (int i = 1; i < record.Chain.Count; i++) {
                drivenEnumerators.Add(record.Chain[i].Enumerator);
            }
        }

        // Restart in dependency rounds so a coroutine waiting on another captured coroutine
        // yields the inner's NEW engine handle instead of its dead captured one.
        Dictionary<Coroutine, Coroutine> newHandleByCaptured = new Dictionary<Coroutine, Coroutine>();
        List<CoroutineRecord> remaining = new List<CoroutineRecord>();
        foreach (CoroutineRecord record in snapshot.Coroutines) {
            if (record.Behaviour != null) {
                remaining.Add(record);
            }
        }
        int started = 0;
        int suspended = 0;
        int skippedInactive = 0;
        while (remaining.Count > 0) {
            List<CoroutineRecord> round = new List<CoroutineRecord>();
            foreach (CoroutineRecord record in remaining) {
                if (drivenEnumerators.Contains(record.Enumerator)) {
                    // Driven by its outer's restart wrapper instead.
                    round.Add(record);
                    continue;
                }
                Coroutine capturedTarget = DeepestCoroutineWait(record);
                bool targetAlive = (object)capturedTarget != null && capturedTarget != null;
                if (targetAlive) {
                    if (!recordsByHandle.ContainsKey(capturedTarget)) {
                        // Vanilla semantics: the waited inner was stopped (its owner died or
                        // StopCoroutine ran), so this waiter is suspended forever. Restarting
                        // it would run a segment with a destroyed owner and crash.
                        suspended++;
                        round.Add(record);
                        continue;
                    }
                    if (!newHandleByCaptured.ContainsKey(capturedTarget)) {
                        continue;
                    }
                } else if ((object)capturedTarget != null) {
                    // Destroyed (fake-null) inner handle: it can never resolve again.
                    suspended++;
                    round.Add(record);
                    continue;
                }
                if (!record.Behaviour.gameObject.activeInHierarchy) {
                    // Vanilla never resumes coroutines whose object is inactive; the capture
                    // only kept them because stopped tickets are undetectable on Unity 5.6.
                    skippedInactive++;
                    round.Add(record);
                    continue;
                }
                try {
                    Coroutine newHandle = record.Behaviour.StartCoroutine(RestartWrapper(record, newHandleByCaptured, recordsByHandle));
                    if (newHandle != null) {
                        RecordsByWrapperHandle[newHandle] = record;
                        SetMethodName(newHandle, record.MethodName);
                    }
                    if (newHandle == null && HandedHandles.TryGetValue(record, out Coroutine immediate)) {
                        // The wrapper completed inside StartCoroutine itself.
                        newHandle = immediate;
                    }
                    if (record.Handle != null) {
                        newHandleByCaptured[record.Handle] = newHandle;
                    }
                    started++;
                } catch (Exception exception) {
                    Plugin.Log.LogError($"Savestate: failed to restart coroutine on {record.Behaviour.name}: {exception}");
                }
                round.Add(record);
            }
            if (round.Count == 0) {
                // Their dependencies were stopped or suspended. Resuming the
                // outer waiters on a one-frame fallback runs dead attack logic.
                suspended += remaining.Count;
                break;
            }
            foreach (CoroutineRecord record in round) {
                remaining.Remove(record);
            }
        }
        foreach (var alias in snapshot.CoroutineAliases) {
            if (newHandleByCaptured.TryGetValue(alias.Value, out Coroutine replacement)) {
                newHandleByCaptured[alias.Key] = replacement;
            }
        }
        // Fields can outlive their coroutines (e.g. the loader's last music
        // fade). Only restarted routines have a native target in this scene.
        foreach (Coroutine ticket in snapshot.PortableHandles) {
            if (!newHandleByCaptured.ContainsKey(ticket)) newHandleByCaptured.Add(ticket, null);
        }
        RemapStoredHandles(snapshot, newHandleByCaptured);
        Plugin.Log.LogDebug($"Savestate: {started} coroutines restarted, {suspended} suspended, {skippedInactive} inactive");
    }

    private static void RemapStoredHandles(Snapshot snapshot, Dictionary<Coroutine, Coroutine> remap) {
        if (remap.Count == 0) {
            return;
        }
        int fixedFields = 0;
        int fixedArraySlots = 0;
        int fixedStatics = 0;
        foreach (PlainNode node in snapshot.PlainNodes) {
            if (node.Fields != null) {
                for (int i = 0; i < node.Fields.Length; i++) {
                    if (node.Fields[i].FieldType != typeof(Coroutine)) {
                        continue;
                    }
                    Coroutine captured = node.Values[i] as Coroutine;
                    if (captured == null) {
                        continue;
                    }
                    Coroutine replacement;
                    if (!remap.TryGetValue(captured, out replacement)) {
                        continue;
                    }
                    try {
                        if (ReferenceEquals(node.Fields[i].GetValue(node.Node), captured)) {
                            node.Fields[i].SetValue(node.Node, replacement);
                            fixedFields++;
                        }
                    } catch (Exception) {
                    }
                }
            } else if (node.ShapedArray == null && node.Node is Array && ((Array)node.Node).GetType().GetElementType() == typeof(Coroutine)) {
                Array array = (Array)node.Node;
                for (int index = 0; index < array.Length; index++) {
                    Coroutine captured = array.GetValue(index) as Coroutine;
                    if (captured == null) {
                        continue;
                    }
                    Coroutine replacement;
                    if (!remap.TryGetValue(captured, out replacement)) {
                        continue;
                    }
                    array.SetValue(replacement, index);
                    fixedArraySlots++;
                }
            }
        }
        foreach (StaticNode staticNode in snapshot.Statics) {
            if (staticNode.Field.FieldType != typeof(Coroutine)) {
                continue;
            }
            Coroutine captured = staticNode.Value as Coroutine;
            if (captured == null) {
                continue;
            }
            Coroutine replacement;
            if (!remap.TryGetValue(captured, out replacement)) {
                continue;
            }
            try {
                if (ReferenceEquals(staticNode.Field.GetValue(null), captured)) {
                    staticNode.Field.SetValue(null, replacement);
                    fixedStatics++;
                }
            } catch (Exception) {
            }
        }
        if (fixedFields > 0 || fixedArraySlots > 0 || fixedStatics > 0) {
            Plugin.Log.LogDebug($"Savestate: remapped stored handles: fields {fixedFields}, array slots {fixedArraySlots}, statics {fixedStatics}");
        }
    }
    private static Coroutine DeepestCoroutineWait(CoroutineRecord record) {
        if (record.Chain.Count == 0) {
            return null;
        }
        return record.Chain[record.Chain.Count - 1].CapturedCurrent as Coroutine;
    }

    /// <summary>
    /// Drives a restarted coroutine: first replays the deepest pending wait (with remaining
    /// time substituted), then yields the nested chain from the deepest level outward so each
    /// level resumes exactly where its captured state says it stopped.
    /// </summary>
    private static IEnumerator RestartWrapper(CoroutineRecord record, Dictionary<Coroutine, Coroutine> newHandleByCaptured, Dictionary<Coroutine, CoroutineRecord> recordsByHandle) {
        List<ChainLevel> chain = record.Chain;
        object deepestInstruction = chain[chain.Count - 1].CapturedCurrent;
        if (deepestInstruction is Coroutine inner) {
            // The wrapper ends at handoff. Wait for the real ticket too.
            CoroutineRecord innerRecord = recordsByHandle[inner];
            Coroutine wrapper = newHandleByCaptured[inner];
            if (wrapper != null) {
                yield return wrapper;
            }
            Coroutine real;
            if (HandedHandles.TryGetValue(innerRecord, out real) && real != null && real != wrapper) {
                yield return real;
            }
        } else if (record.RemainingWait.HasValue) {
            float seconds = record.RemainingWait.Value;
            if (deepestInstruction is WaitForSecondsRealtime) {
                yield return new WaitForSecondsRealtime(seconds);
            } else {
                yield return new WaitForSeconds(seconds);
            }
        } else if (!(deepestInstruction is WaitForEndOfFrame)) {
            // Restore already runs in the end-of-frame phase. Other yields,
            // including null, must wait for their own phase before resuming.
            yield return deepestInstruction;
        }

        for (int i = chain.Count - 1; i >= 1; i--) {
            yield return chain[i].Enumerator;
        }
        // Hand the game enumerator a real engine ticket at exactly the moment its
        // continuation should run, so it stays capturable across restores. Driving it
        // nested instead would leave it ticket-less and invisible to the next capture.
        Coroutine handed = record.Behaviour.StartCoroutine(record.Enumerator);
        HandedHandles[record] = handed;
        SetMethodName(handed, record.MethodName);
    }

    // Unity's string overload creates an iterator internally, bypassing the
    // IEnumerator overload. Only redirect parameterless game iterator methods.
    [HarmonyPatch(typeof(MonoBehaviour), nameof(MonoBehaviour.StartCoroutine), new[] { typeof(string) })]
    [HarmonyPrefix]
    private static bool StartNamed(MonoBehaviour __instance, [HarmonyArgument(0)] string name, ref Coroutine __result) {
        if (string.IsNullOrEmpty(name) || !(__instance is AbstractMonoBehaviour) ||
            !SavestateManager.TrackGameplayTimers) {
            return true;
        }
        MethodInfo method = __instance.GetType().GetMethod(name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
        if (method == null || !typeof(IEnumerator).IsAssignableFrom(method.ReturnType)) {
            return true;
        }
        IEnumerator iterator = (IEnumerator)method.Invoke(__instance, null);
        __result = iterator == null ? null : __instance.StartCoroutine(iterator);
        SetMethodName(__result, name);
        return false;
    }

    private static void SetMethodName(Coroutine handle, string name) {
        if (name == null || handle == null) {
            return;
        }
        for (int i = Coroutines.Count - 1; i >= 0; i--) {
            if (Coroutines[i].Handle == handle) {
                Coroutines[i].MethodName = name;
                return;
            }
        }
    }

    [HarmonyPatch(typeof(MonoBehaviour), nameof(MonoBehaviour.StopCoroutine), new[] { typeof(string) })]
    [HarmonyPrefix]
    private static void StopNamed(MonoBehaviour __instance, [HarmonyArgument(0)] string name) {
        if (string.IsNullOrEmpty(name)) {
            return;
        }
        // Stop by ticket for redirected calls and let Unity handle native calls.
        foreach (Tracked tracked in Coroutines.ToArray()) {
            if (tracked.Behaviour == __instance && tracked.MethodName == name &&
                !tracked.Zombie && StateOf(tracked.Enumerator) != -1) {
                __instance.StopCoroutine(tracked.Handle);
            }
        }
    }

    [HarmonyPatch(typeof(MonoBehaviour), nameof(MonoBehaviour.StartCoroutine), new[] { typeof(IEnumerator) })]
    [HarmonyPostfix]
    private static void TrackStart(MonoBehaviour __instance, IEnumerator routine, Coroutine __result) {
        if (routine == null || (object)__result == null || __instance is SceneLoader || FieldDumper.IsModType(__instance.GetType())) {
            return;
        }
        Coroutines.Add(new Tracked {
            Behaviour = __instance,
            Enumerator = routine,
            Handle = __result,
        });
    }

    [HarmonyPatch(typeof(MonoBehaviour), nameof(MonoBehaviour.StopCoroutine), new[] { typeof(Coroutine) })]
    [HarmonyPrefix]
    private static bool UntrackByHandle(MonoBehaviour __instance, Coroutine routine) {
        if ((object)routine == null || routine == null) {
            // A destroyed ticket handle (fake-null on Unity 5.6) or a genuine null: the
            // coroutine is already gone, so the stop is a no-op. Skip the Unity call,
            // which throws NullReferenceException here and kills the calling coroutine.
            return false;
        }
        CoroutineRecord ownerRecord;
        if (RecordsByWrapperHandle.TryGetValue(routine, out ownerRecord) && ownerRecord != null) {
            Coroutine realHandle;
            if (HandedHandles.TryGetValue(ownerRecord, out realHandle) &&
                (object)realHandle != null && realHandle != null) {
                // The wrapper already handed off: stopping the stored identity must stop
                // the real ticket, exactly like stopping the original handle in vanilla.
                __instance.StopCoroutine(realHandle);
            }
            if ((object)routine != null && routine == null) {
                // A wrapper that already completed has a destroyed handle; Unity would
                // throw here, so skip its call after the propagation above.
                return false;
            }
        }
        for (int i = Coroutines.Count - 1; i >= 0; i--) {
            Tracked tracked = Coroutines[i];
            if (tracked.Behaviour == __instance && tracked.Handle == routine) {
                Coroutines.RemoveAt(i);
            }
        }
        return true;
    }

    [HarmonyPatch(typeof(MonoBehaviour), nameof(MonoBehaviour.StopCoroutine), new[] { typeof(IEnumerator) })]
    [HarmonyPrefix]
    private static void UntrackByEnumerator(MonoBehaviour __instance, IEnumerator routine) {
        if (routine == null) {
            return;
        }
        // Before handoff the engine only knows the wrapper enumerator.
        foreach (var pair in RecordsByWrapperHandle) {
            if (pair.Value.Behaviour == __instance && ReferenceEquals(pair.Value.Enumerator, routine) &&
                !HandedHandles.ContainsKey(pair.Value)) {
                __instance.StopCoroutine(pair.Key);
                break;
            }
        }
        for (int i = Coroutines.Count - 1; i >= 0; i--) {
            Tracked tracked = Coroutines[i];
            if (tracked.Behaviour == __instance && tracked.Enumerator == routine) {
                Coroutines.RemoveAt(i);
            }
        }
    }

    [HarmonyPatch(typeof(MonoBehaviour), nameof(MonoBehaviour.StopAllCoroutines))]
    [HarmonyPrefix]
    private static void UntrackAll(MonoBehaviour __instance) {
        for (int i = Coroutines.Count - 1; i >= 0; i--) {
            if (Coroutines[i].Behaviour == __instance) {
                Coroutines.RemoveAt(i);
            }
        }
    }

    [HarmonyPatch(typeof(WaitForSeconds), MethodType.Constructor, new[] { typeof(float) })]
    [HarmonyPostfix]
    private static void TrackWaitForSeconds(WaitForSeconds __instance, float seconds) {
        WaitTargets[__instance] = Time.time + seconds;
    }

    [HarmonyPatch(typeof(WaitForSecondsRealtime), MethodType.Constructor, new[] { typeof(float) })]
    [HarmonyPostfix]
    private static void TrackWaitForSecondsRealtime(WaitForSecondsRealtime __instance, [HarmonyArgument(0)] float seconds) {
        RealtimeWaitTargets[__instance] = Time.realtimeSinceStartup + seconds;
    }
}
