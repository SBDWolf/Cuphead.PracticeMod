using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// Tracks every live coroutine on game behaviours and restores them.
///
/// Restore has two paths. If a coroutine's pending-yield chain still matches what was
/// captured (every level suspended on the same objects), its engine ticket is untouched and
/// the captured field values written back by the dumper are all that is needed — Unity's own
/// scheduling, including WaitForSeconds wake times, stays natively exact. Coroutines that
/// completed or advanced since the capture are restarted from their captured state through a
/// wrapper that replays the pending wait with adjusted timing.
/// </summary>
[HarmonyPatch]
internal static class CoroutineTracker {
    internal sealed class Tracked {
        public MonoBehaviour Behaviour;
        public IEnumerator Enumerator;
        public Coroutine Handle;
        public long StartStamp;
        /// <summary>Set when the owner GameObject deactivated while this coroutine lived: Unity</summary>
        /// <summary>pauses it and never resumes it, so vanilla restarts equivalent logic fresh.</summary>
        public bool Zombie;
    }

    internal static readonly List<Tracked> Coroutines = new List<Tracked>();

    /// <summary>Advanced once per end-of-frame by the manager's master loop.</summary>
    internal static long CurrentStamp;
    internal static int LastDrivenCaptured;
    internal static int LastDeadAtCapture;

    /// <summary>Creation-time registry for WaitForSeconds-family instructions, keyed by instance.</summary>
    /// <summary>Real engine tickets handed to game enumerators, keyed by their captured record.</summary>
    /// <summary>Wrapper ticket identities, kept even after the wrapper dies, so stored game handles keep resolving.</summary>
    /// <summary>Session-long: engine handle to its enumerator, for resolving stored handles of any generation.</summary>
    internal static readonly Dictionary<object, object> EnumeratorByHandle = new Dictionary<object, object>(FieldDumper.RefComparer);
    /// <summary>Session-long: enumerator to the latest wrapper ticket that continues it.</summary>
    internal static readonly Dictionary<object, Coroutine> CurrentWrapperByEnumerator = new Dictionary<object, Coroutine>(FieldDumper.RefComparer);
    internal static readonly Dictionary<Coroutine, CoroutineRecord> RecordsByWrapperHandle = new Dictionary<Coroutine, CoroutineRecord>();
    internal static readonly Dictionary<CoroutineRecord, Coroutine> HandedHandles = new Dictionary<CoroutineRecord, Coroutine>();
    internal static readonly Dictionary<CoroutineRecord, Coroutine> WrapperHandles = new Dictionary<CoroutineRecord, Coroutine>();
    private static readonly Dictionary<string, int> UnresolvedWaitCounts = new Dictionary<string, int>();
    internal static readonly Dictionary<object, float> WaitTargets = new Dictionary<object, float>(FieldDumper.RefComparer);
    internal static readonly Dictionary<object, float> RealtimeWaitTargets = new Dictionary<object, float>(FieldDumper.RefComparer);

    /// <summary>Frame of the most recent restore, for bounded stop-call diagnostics.</summary>
    internal static int RecentRestoreFrame = -100000;

    private static bool IsProbeFamily(MonoBehaviour behaviour) {
        return behaviour is TrainLevel || behaviour is DevilLevel || behaviour is DevilLevelPlatform ||
               behaviour is LevelPlatform || behaviour is FlyingBlimpLevel || behaviour is FlyingBlimpLevelBlimpLady ||
               behaviour is FlyingBlimpLevelMoonLady;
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

    /// <summary>Temporary diagnostic: compact compiler-state summary of an enumerator.</summary>
    private static string DescribeFields(object enumerator) {
        if (enumerator == null) {
            return "null";
        }
        StringBuilder text = new StringBuilder();
        FieldInfo[] fields = FieldDumper.GetInstanceFields(enumerator.GetType());
        foreach (FieldInfo field in fields) {
            if (!field.Name.StartsWith("<") && !field.Name.StartsWith("$")) {
                continue;
            }
            object value;
            try {
                value = field.GetValue(enumerator);
            } catch (Exception) {
                value = null;
            }
            if (text.Length > 0) {
                text.Append(", ");
            }
            string name = field.Name;
            int marker = name.IndexOf("__");
            if (marker >= 0) {
                name = name.Substring(marker + 2);
            }
            text.Append(name).Append('=').Append(FormatValue(value));
            if (text.Length > 220) {
                text.Append(",...");
                break;
            }
        }
        return text.ToString();
    }

    private static string FormatValue(object value) {
        if (value == null) {
            return "null";
        }
        if (value is int || value is bool || value is long || value is short || value is byte) {
            return value.ToString();
        }
        if (value is float) {
            return ((float)value).ToString("F2");
        }
        if (value is double) {
            return ((double)value).ToString("F2");
        }
        if (value is string) {
            return "'" + value + "'";
        }
        if (value is UnityEngine.Object) {
            UnityEngine.Object unityObject = (UnityEngine.Object)value;
            return unityObject == null ? "fake-null" : "'" + unityObject.name + "'";
        }
        if (value is Delegate) {
            return "del";
        }
        return value.GetType().Name;
    }

    /// <summary>Temporary diagnostic: per-record compiler state for diagnostic-family behaviours.</summary>
    private static void LogCaptureStateAudit(CoroutineRecord record) {
        object deepest = record.Chain.Count > 0 ? record.Chain[record.Chain.Count - 1].CapturedCurrent : null;
        string pending = deepest == null ? "null" : deepest.GetType().Name;
        string pendingExtra = "";
        Coroutine pendingHandle = deepest as Coroutine;
        if ((object)pendingHandle != null) {
            pendingExtra = pendingHandle == null ? " dead" : " alive";
        }
        WaitForSeconds pendingWait = deepest as WaitForSeconds;
        if (pendingWait != null) {
            float target;
            pendingExtra = WaitTargets.TryGetValue(pendingWait, out target) ? " tgt=" + target.ToString("F2") : " untracked";
        }
        Plugin.Log.LogInfo($"Savestate: cor-cap [{record.Behaviour.name}] {record.Enumerator.GetType().Name} {DescribeFields(record.Enumerator)} wait={pending}{pendingExtra}");
    }

    public static void AdvanceFrame() {
        CurrentStamp++;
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
            if (tracked.Behaviour == null || tracked.Handle == null || tracked.Zombie) {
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
        snapshot.CaptureStamp = CurrentStamp;
        snapshot.CaptureTime = Time.time;
        snapshot.CaptureRealtime = Time.realtimeSinceStartup;
        Prune();
        // Alive restart wrappers are the only handle to ticket-less (driven) coroutine
        // states: between a wrapper's phase waits and its handoff the game enumerator has
        // no engine ticket, so without this inverse map those states are invisible.
        Dictionary<Coroutine, CoroutineRecord> wrapperHandleToRecord = new Dictionary<Coroutine, CoroutineRecord>();
        foreach (KeyValuePair<CoroutineRecord, Coroutine> pair in WrapperHandles) {
            if ((object)pair.Value != null) {
                wrapperHandleToRecord[pair.Value] = pair.Key;
            }
        }
        HashSet<object> capturedEnumerators = new HashSet<object>();
        Dictionary<string, int> ownerCounts = new Dictionary<string, int>();
        int sallyCount = 0;
        int zombieAtCapture = 0;
        int deadAtCapture = 0;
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
            if (tracked.Zombie) {
                // A paused-forever coroutine from an earlier pool cycle on this (now active)
                // owner: vanilla leaves it suspended and starts fresh logic, so restarting it
                // after a load would double-drive the owner (Grim cloud platforms).
                zombieAtCapture++;
                continue;
            }
            if (!tracked.Behaviour.isActiveAndEnabled) {
                // Dormant or already-dead tickets on inactive objects cannot be running.
                continue;
            }
            if (StateOf(tracked.Enumerator) == -1) {
                // Finished at capture: a dead ticket Unity 5.6 never reaps. Vanilla would
                // not run it again, and restarting could even re-run an old compiler's
                // first segment on such a state machine.
                deadAtCapture++;
                continue;
            }
            capturedEnumerators.Add(tracked.Enumerator);
            CoroutineRecord record = new CoroutineRecord(tracked.Behaviour, tracked.Enumerator, tracked.Handle, tracked.StartStamp);
            BuildChain(record);
            snapshot.Coroutines.Add(record);
            // The enumerator instance and its whole nested chain get dumped as plain nodes.
            walker.DiscoverValue(tracked.Enumerator);

            string ownerName = tracked.Behaviour.GetType().Name;
            int ownerCount;
            ownerCounts.TryGetValue(ownerName, out ownerCount);
            ownerCounts[ownerName] = ownerCount + 1;
            if (IsProbeFamily(tracked.Behaviour)) {
                LogCaptureStateAudit(record);
            }
            if (IsProbeFamily(tracked.Behaviour)) {
                sallyCount++;
            }
        }
        // Second pass: coroutines whose engine ticket is held by one of our restart
        // wrappers (pending replay or waiting on an inner's real ticket). Their state is
        // live but ticket-less, so the first pass cannot see them.
        int drivenCaptured = 0;
        foreach (Tracked tracked in Coroutines) {
            if (tracked.Enumerator.GetType().DeclaringType != typeof(CoroutineTracker)) {
                continue;
            }
            if (StateOf(tracked.Enumerator) == -1) {
                // A completed wrapper has already handed off; its record was captured
                // through the game ticket above (or is finished and intentionally skipped).
                continue;
            }
            CoroutineRecord drivenRecord;
            if (!wrapperHandleToRecord.TryGetValue(tracked.Handle, out drivenRecord)) {
                continue;
            }
            if (drivenRecord == null || drivenRecord.Enumerator == null || drivenRecord.Behaviour == null) {
                continue;
            }
            if (capturedEnumerators.Contains(drivenRecord.Enumerator)) {
                continue;
            }
            if (tracked.Zombie) {
                // The wrapper itself was parked by a deactivation; its driven state cannot run.
                continue;
            }
            if (!drivenRecord.Behaviour.isActiveAndEnabled) {
                continue;
            }
            // Clone: the original record object is shared with other slots' snapshots.
            drivenRecord = new CoroutineRecord(drivenRecord.Behaviour, drivenRecord.Enumerator, drivenRecord.Handle, drivenRecord.StartStamp);
            capturedEnumerators.Add(drivenRecord.Enumerator);
            BuildChain(drivenRecord);
            if (drivenRecord.Chain.Count > 0) {
                // The game enumerator still carries its pre-restart pending; the wrapper's
                // own current yield is the state that is actually in progress now.
                drivenRecord.Chain[drivenRecord.Chain.Count - 1].CapturedCurrent =
                    ResolveWrapperCurrent(tracked.Enumerator, wrapperHandleToRecord);
            }
            snapshot.Coroutines.Add(drivenRecord);
            walker.DiscoverValue(drivenRecord.Enumerator);
            drivenCaptured++;

            string drivenOwner = drivenRecord.Behaviour.GetType().Name;
            int drivenCount;
            ownerCounts.TryGetValue(drivenOwner, out drivenCount);
            ownerCounts[drivenOwner] = drivenCount + 1;
            if (IsProbeFamily(drivenRecord.Behaviour)) {
                LogCaptureStateAudit(drivenRecord);
            }
            if (IsProbeFamily(drivenRecord.Behaviour)) {
                sallyCount++;
            }
        }
        if (deadAtCapture > 0 || drivenCaptured > 0) {
            Plugin.Log.LogInfo($"Savestate: capture extras: {drivenCaptured} ticket-less driven, {deadAtCapture} finished-at-capture skipped, {zombieAtCapture} zombies skipped");
        }
        LastDrivenCaptured = drivenCaptured;
        LastDeadAtCapture = deadAtCapture;
        LogOwnerCensus(snapshot.Coroutines.Count, ownerCounts, sallyCount);
        LogOwnerWaitCensus(snapshot.Coroutines);
        LogCloudMoveCap(snapshot);
    }

    /// <summary>Reads the Current backing field of a compiler-generated iterator.</summary>
    private static object ReadIteratorCurrent(object enumerator) {
        FieldInfo[] fields = FieldDumper.GetInstanceFields(enumerator.GetType());
        foreach (FieldInfo field in fields) {
            if (field.Name.Contains("2__current") || field.Name == "$current") {
                try {
                    return field.GetValue(enumerator);
                } catch (Exception) {
                    return null;
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Maps a restart wrapper's current yield to the pending that would reproduce it after
    /// the next restore: its WaitForSeconds/Realtime replays carry the live remaining time,
    /// and a wait on another wrapper is rewritten to that inner record's own handle.
    /// </summary>
    private static object ResolveWrapperCurrent(object wrapperEnumerator, Dictionary<Coroutine, CoroutineRecord> wrapperHandleToRecord) {
        object current = ReadIteratorCurrent(wrapperEnumerator);
        Coroutine coroutineCurrent = current as Coroutine;
        if (coroutineCurrent != null) {
            CoroutineRecord innerRecord;
            if (wrapperHandleToRecord.TryGetValue(coroutineCurrent, out innerRecord)) {
                return innerRecord.Handle;
            }
            return coroutineCurrent;
        }
        return current;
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
            if (sub == null || record.Chain.Count >= 16) {
                break;
            }
            level = sub;
        }
    }

    public static void Restore(Snapshot snapshot) {
        WrapperHandles.Clear();
        HandedHandles.Clear();
        RecordsByWrapperHandle.Clear();
        UnresolvedWaitCounts.Clear();
        RecentRestoreFrame = Time.frameCount;
        // Restart-all: stop every live tracked ticket and rebuild each captured coroutine
        // from its captured state. In-place restoration proved unsound on Unity 5.6: tickets
        // killed between capture and load (deactivation via the destroy deferral, pooling)
        // are not detectably dead there, so matched chains were resumed as no-ops on dead
        // tickets, freezing bosses and spawned projectiles.
        List<Tracked> live = new List<Tracked>();
        foreach (Tracked tracked in Coroutines) {
            if (tracked.Handle != null) {
                live.Add(tracked);
            }
        }
        foreach (Tracked tracked in live) {
            // StopCoroutine re-enters UntrackByHandle, which removes the entry from the
            // registry; the Clear below covers any remainder.
            tracked.Behaviour.StopCoroutine(tracked.Handle);
        }
        Coroutines.Clear();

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
                    Coroutine newHandle = record.Behaviour.StartCoroutine(RestartWrapper(record, newHandleByCaptured, recordsByHandle, snapshot));
                    WrapperHandles[record] = newHandle;
                    RecordsByWrapperHandle[newHandle] = record;
                    CurrentWrapperByEnumerator[record.Enumerator] = newHandle;
                    if (record.Handle != null) {
                        newHandleByCaptured[record.Handle] = newHandle;
                    }
                    started++;
                } catch (Exception exception) {
                    Plugin.Log.LogError($"Savestate: restart-fail stack on {record.Behaviour.name}: {exception.StackTrace.Split('\n')[0].Trim()}");
                    Plugin.Log.LogError($"Savestate: failed to restart coroutine on {record.Behaviour.name}: {exception.Message}");
                }
                round.Add(record);
            }
            if (round.Count == 0) {
                // Unresolvable dependency (cycle): start the rest with fallbacks.
                foreach (CoroutineRecord record in remaining) {
                    try {
                        record.Behaviour.StartCoroutine(RestartWrapper(record, newHandleByCaptured, recordsByHandle, snapshot));
                        started++;
                    } catch (Exception exception) {
                        Plugin.Log.LogError($"Savestate: restart-fail stack on {record.Behaviour.name}: {exception.StackTrace.Split('\n')[0].Trim()}");
                        Plugin.Log.LogError($"Savestate: failed to restart coroutine on {record.Behaviour.name}: {exception.Message}");
                    }
                }
                break;
            }
            foreach (CoroutineRecord record in round) {
                remaining.Remove(record);
            }
        }
        RemapStoredHandles(snapshot, newHandleByCaptured);
        Plugin.Log.LogInfo($"Savestate: coroutines: {snapshot.Coroutines.Count} captured ({LastDrivenCaptured} ticket-less driven, {LastDeadAtCapture} finished skipped), {started} restarted, {suspended} suspended (dead wait), {skippedInactive} skipped (inactive)");
        LogCloudMoveLive("after restart");
    }

    /// <summary>
    /// Rewrites Coroutine references captured pointing at old engine tickets so they
    /// resolve to the restarted wrapper identity. Without this, game code that stores
    /// handles to stop later (phaseDependentCoroutines-style lists) would call
    /// StopCoroutine on destroyed handles after a load.
    /// </summary>
    /// <summary>
    /// Resolves any stored engine handle to the live wrapper ticket of the coroutine it
    /// started, across restore generations: phaseDependentCoroutines-style lists keep
    /// handles from the level start, long before the latest restore.
    /// </summary>
    private static bool TryResolveWrapper(Coroutine captured, Dictionary<Coroutine, Coroutine> thisGeneration, out Coroutine replacement) {
        if (thisGeneration.TryGetValue(captured, out replacement)) {
            return true;
        }
        object enumerator;
        if (EnumeratorByHandle.TryGetValue(captured, out enumerator)) {
            Coroutine wrapper;
            if (CurrentWrapperByEnumerator.TryGetValue(enumerator, out wrapper)) {
                replacement = wrapper;
                return true;
            }
        }
        return false;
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
                    if (!TryResolveWrapper(captured, remap, out replacement)) {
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
            } else if (node.Node is Array && ((Array)node.Node).GetType().GetElementType() == typeof(Coroutine)) {
                Array array = (Array)node.Node;
                for (int index = 0; index < array.Length; index++) {
                    Coroutine captured = array.GetValue(index) as Coroutine;
                    if (captured == null) {
                        continue;
                    }
                    Coroutine replacement;
                    if (!TryResolveWrapper(captured, remap, out replacement)) {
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
            if (!TryResolveWrapper(captured, remap, out replacement)) {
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
            Plugin.Log.LogInfo($"Savestate: remapped stored handles: fields {fixedFields}, array slots {fixedArraySlots}, statics {fixedStatics}");
        }
    }
    /// <summary>Temporary diagnostic: mod spawner state (dir/target) at probe stages.</summary>
    /// <summary>Temporary diagnostic: mod spawner state (dir/target) at probe stages.</summary>
    public static void LogTrainSpawner(Snapshot snapshot, string stage) {
        foreach (CoroutineRecord record in snapshot.Coroutines) {
            if (record.Behaviour is TrainLevel && record.Enumerator.GetType().Name.Contains("new_pumpkins_cr")) {
                Plugin.Log.LogInfo($"Savestate: train-spawner [{stage}] {DescribeFields(record.Enumerator)}");
            }
        }
    }

    private static Coroutine DeepestCoroutineWait(CoroutineRecord record) {
        if (record.Chain.Count == 0) {
            return null;
        }
        return record.Chain[record.Chain.Count - 1].CapturedCurrent as Coroutine;
    }

    /// <summary>Temporary diagnostic: which behaviours own the captured coroutines.</summary>
    private static void LogOwnerCensus(int total, Dictionary<string, int> ownerCounts, int sallyCount) {
        List<KeyValuePair<string, int>> owners = new List<KeyValuePair<string, int>>(ownerCounts);
        owners.Sort(delegate (KeyValuePair<string, int> a, KeyValuePair<string, int> b) {
            return b.Value - a.Value;
        });
        StringBuilder line = new StringBuilder();
        for (int i = 0; i < owners.Count && i < 10; i++) {
            if (i > 0) {
                line.Append(", ");
            }
            line.Append(owners[i].Key).Append(" x").Append(owners[i].Value);
        }
        Plugin.Log.LogInfo($"Savestate: coroutine owners: {total} total, family {sallyCount}: {line}");
    }
    /// <summary>Temporary diagnostic: wait types grouped by owning behaviour type.</summary>
    private static void LogOwnerWaitCensus(List<CoroutineRecord> records) {
        Dictionary<string, Dictionary<string, int>> byOwner = new Dictionary<string, Dictionary<string, int>>();
        foreach (CoroutineRecord record in records) {
            string owner = record.Behaviour.GetType().Name;
            object deepest = record.Chain.Count > 0 ? record.Chain[record.Chain.Count - 1].CapturedCurrent : null;
            string waitType = deepest == null ? "null" : deepest.GetType().Name;
            Dictionary<string, int> waits;
            if (!byOwner.TryGetValue(owner, out waits)) {
                waits = new Dictionary<string, int>();
                byOwner[owner] = waits;
            }
            int count;
            waits.TryGetValue(waitType, out count);
            waits[waitType] = count + 1;
        }
        List<KeyValuePair<string, Dictionary<string, int>>> owners = new List<KeyValuePair<string, Dictionary<string, int>>>(byOwner);
        owners.Sort(delegate (KeyValuePair<string, Dictionary<string, int>> a, KeyValuePair<string, Dictionary<string, int>> b) {
            return b.Value.Count - a.Value.Count;
        });
        StringBuilder line = new StringBuilder();
        for (int i = 0; i < owners.Count && i < 6; i++) {
            StringBuilder waits = new StringBuilder();
            foreach (KeyValuePair<string, int> pair in owners[i].Value) {
                waits.Append(pair.Key).Append(" x").Append(pair.Value).Append(" ");
            }
            line.Append(owners[i].Key).Append("[").Append(waits).Append("] ");
        }
        Plugin.Log.LogInfo($"Savestate: owner waits: {line}");
    }

    /// <summary>Temporary diagnostic: per-platform move_cr record counts at capture.</summary>
    private static void LogCloudMoveCap(Snapshot snapshot) {
        try {
            Dictionary<int, int> counts = new Dictionary<int, int>();
            Dictionary<int, int> others = new Dictionary<int, int>();
            foreach (CoroutineRecord record in snapshot.Coroutines) {
                DragonLevelCloudPlatform platform = record.Behaviour as DragonLevelCloudPlatform;
                if (platform == null || (object)platform == null) {
                    continue;
                }
                int id = platform.gameObject.GetInstanceID();
                string typeName = record.Enumerator.GetType().Name;
                Dictionary<int, int> target = typeName.Contains("c__Iterator0") ? counts : others;
                int count;
                target.TryGetValue(id, out count);
                target[id] = count + 1;
            }
            foreach (KeyValuePair<int, int> pair in counts) {
                int other;
                others.TryGetValue(pair.Key, out other);
                Plugin.Log.LogInfo($"Savestate-CLOUD [cap] platform id={pair.Key} moveCrRecords={pair.Value} otherRecords={other}");
            }
        } catch (Exception exception) {
            Plugin.Log.LogDebug($"Savestate-CLOUD [cap] failed: {exception.Message}");
        }
    }

    /// <summary>Temporary diagnostic: per-platform live move_cr counts after the restart pass.</summary>
    internal static void LogCloudMoveLive(string stage) {
        try {
            Dictionary<int, int> moveCounts = new Dictionary<int, int>();
            Dictionary<int, int> otherCounts = new Dictionary<int, int>();
            foreach (Tracked tracked in Coroutines) {
                DragonLevelCloudPlatform platform = tracked.Behaviour as DragonLevelCloudPlatform;
                if (platform == null || (object)platform == null || (object)tracked.Handle == null || tracked.Handle == null) {
                    continue;
                }
                int id = platform.gameObject.GetInstanceID();
                string typeName = tracked.Enumerator.GetType().Name;
                Dictionary<int, int> target = typeName.Contains("c__Iterator0") ? moveCounts : otherCounts;
                int count;
                target.TryGetValue(id, out count);
                target[id] = count + 1;
            }
            HashSet<int> ids = new HashSet<int>(moveCounts.Keys);
            ids.UnionWith(otherCounts.Keys);
            foreach (int id in ids) {
                int move;
                moveCounts.TryGetValue(id, out move);
                int other;
                otherCounts.TryGetValue(id, out other);
                Plugin.Log.LogInfo($"Savestate-CLOUD [live {stage}] platform id={id} liveMoveCr={move} liveOther={other}");
            }
        } catch (Exception exception) {
            Plugin.Log.LogDebug($"Savestate-CLOUD [live] failed: {exception.Message}");
        }
    }
    /// <summary>Temporary diagnostic: what each captured coroutine is waiting on.</summary>
    private static void LogWaitTypeCensus(List<CoroutineRecord> records) {
        Dictionary<string, int> waitTypes = new Dictionary<string, int>();
        StringBuilder samples = new StringBuilder();
        int sampled = 0;
        foreach (CoroutineRecord record in records) {
            object deepest = record.Chain.Count > 0 ? record.Chain[record.Chain.Count - 1].CapturedCurrent : null;
            string waitType = deepest == null ? "null" : deepest.GetType().Name;
            int count;
            waitTypes.TryGetValue(waitType, out count);
            waitTypes[waitType] = count + 1;
            if (sampled < 10) {
                samples.Append(record.Behaviour.name).Append('(').Append(waitType).Append(") ");
                sampled++;
            }
        }
        StringBuilder summary = new StringBuilder();
        foreach (KeyValuePair<string, int> pair in waitTypes) {
            summary.Append(pair.Key).Append(" x").Append(pair.Value).Append(", ");
        }
        Plugin.Log.LogInfo($"Savestate: coroutine waits: {summary}");
        Plugin.Log.LogInfo($"Savestate: coroutine samples: {samples}");
    }

    /// <summary>
    /// Temporary diagnostic: how many captured coroutines actually advanced between capture
    /// and restore. Must run BEFORE the field restore overwrites enumerator state, otherwise
    /// live and captured values are identical by construction. Split by captured wait kind:
    /// yield-null waiters advance every frame by design, so only instruction-wait advancement
    /// is unexpected when the engine reports no chain changes.
    /// </summary>
    /// <summary>Temporary diagnostic: where each captured diagnostic-family coroutine ended up.</summary>
    public static void LogCorStateAudit(Snapshot snapshot, string stage) {
        HashSet<object> liveEnums = new HashSet<object>(FieldDumper.RefComparer);
        List<Coroutine> liveHandles = new List<Coroutine>();
        foreach (Tracked tracked in Coroutines) {
            if (tracked.Behaviour == null || !IsProbeFamily(tracked.Behaviour)) {
                continue;
            }
            if (tracked.Enumerator.GetType().DeclaringType == typeof(CoroutineTracker)) {
                liveHandles.Add(tracked.Handle);
                continue;
            }
            liveEnums.Add(tracked.Enumerator);
            liveHandles.Add(tracked.Handle);
        }
        int liveCount = 0;
        int pendingCount = 0;
        Dictionary<string, int> goneCategories = new Dictionary<string, int>();
        List<string> goneDetails = new List<string>();
        List<string> liveDetails = new List<string>();
        foreach (CoroutineRecord record in snapshot.Coroutines) {
            if (record.Behaviour == null || !IsProbeFamily(record.Behaviour)) {
                continue;
            }
            object deepest = record.Chain.Count > 0 ? record.Chain[record.Chain.Count - 1].CapturedCurrent : null;
            string waitLabel = deepest == null ? "null" : deepest.GetType().Name;
            string id = record.Behaviour.name + " " + record.Enumerator.GetType().Name + " wait=" + waitLabel;
            Coroutine wrapperHandle;
            bool wrapperAlive = WrapperHandles.TryGetValue(record, out wrapperHandle) && wrapperHandle != null &&
                                liveHandles.Contains(wrapperHandle);
            if (liveEnums.Contains(record.Enumerator)) {
                liveCount++;
                liveDetails.Add(id + " state=" + StateOf(record.Enumerator));
                continue;
            }
            if (wrapperAlive) {
                pendingCount++;
                continue;
            }
            int stateNow = StateOf(record.Enumerator);
            string category;
            if (stateNow == -1) {
                category = "completed";
            } else {
                PlainNode node = null;
                foreach (PlainNode candidate in snapshot.PlainNodes) {
                    if (candidate.Fields != null && ReferenceEquals(candidate.Node, record.Enumerator)) {
                        node = candidate;
                        break;
                    }
                }
                int capturedState = int.MinValue;
                if (node != null) {
                    for (int i = 0; i < node.Fields.Length; i++) {
                        if (node.Fields[i].Name.Contains("1__state") || node.Fields[i].Name == "$PC") {
                            capturedState = node.Values[i] is int ? (int)node.Values[i] : int.MinValue;
                            break;
                        }
                    }
                }
                if (stateNow == capturedState) {
                    category = "stopped-unchanged";
                } else {
                    category = "advanced-state" + stateNow;
                }
            }
            int seen;
            goneCategories.TryGetValue(category, out seen);
            goneCategories[category] = seen + 1;
            if (category != "completed" || goneDetails.Count < 8) {
                goneDetails.Add(id + " state=" + stateNow + " " + DescribeFields(record.Enumerator));
            }
        }
        List<string> categories = new List<string>();
        foreach (KeyValuePair<string, int> pair in goneCategories) {
            categories.Add(pair.Key + " x" + pair.Value);
        }
        categories.Sort();
        Plugin.Log.LogInfo($"Savestate: cor-audit [{stage}] live x{liveCount}, wrapper-pending x{pendingCount}, gone: {(categories.Count == 0 ? "none" : string.Join(", ", categories.ToArray()))}");
        foreach (string detail in liveDetails) {
            Plugin.Log.LogInfo($"Savestate: cor-audit [{stage}] LIVE {detail}");
        }
        foreach (string detail in goneDetails) {
            Plugin.Log.LogInfo($"Savestate: cor-audit [{stage}] GONE {detail}");
        }
    }

    public static void LogAdvanceTest(Snapshot snapshot) {
        Dictionary<object, PlainNode> nodes = new Dictionary<object, PlainNode>(FieldDumper.RefComparer);
        foreach (PlainNode node in snapshot.PlainNodes) {
            if (node.Fields != null && !(node.Node is UnityEngine.Object)) {
                nodes[node.Node] = node;
            }
        }
        int nullWaitAdvanced = 0;
        int nullWaitTotal = 0;
        int waitAdvanced = 0;
        int waitTotal = 0;
        int sallyAdvanced = 0;
        int sallyTotal = 0;
        foreach (CoroutineRecord record in snapshot.Coroutines) {
            if (record.Behaviour == null) {
                continue;
            }
            PlainNode node;
            if (!nodes.TryGetValue(record.Enumerator, out node)) {
                continue;
            }
            bool changed = false;
            for (int i = 0; i < node.Fields.Length && !changed; i++) {
                object captured = node.Values[i];
                object live;
                try {
                    live = node.Fields[i].GetValue(record.Enumerator);
                } catch (Exception) {
                    continue;
                }
                Type fieldType = node.Fields[i].FieldType;
                if (fieldType.IsValueType || fieldType == typeof(string)) {
                    changed = !object.Equals(captured, live);
                } else {
                    changed = !ReferenceEquals(captured, live);
                }
            }
            object deepest = record.Chain.Count > 0 ? record.Chain[record.Chain.Count - 1].CapturedCurrent : null;
            if (deepest == null) {
                nullWaitTotal++;
                if (changed) {
                    nullWaitAdvanced++;
                }
            } else {
                waitTotal++;
                if (changed) {
                    waitAdvanced++;
                }
            }
            if (IsProbeFamily(record.Behaviour)) {
                sallyTotal++;
                if (changed) {
                    sallyAdvanced++;
                }
            }
        }
        Plugin.Log.LogInfo($"Savestate: advance test: null-waits {nullWaitAdvanced}/{nullWaitTotal}, instruction-waits {waitAdvanced}/{waitTotal}, family {sallyAdvanced}/{sallyTotal}");
    }

    /// <summary>Temporary diagnostic: registry detail for diagnostic-family behaviours.</summary>
    public static void LogFamilyCoroutineDetail(Snapshot snapshot, string stage) {
        Dictionary<object, PlainNode> nodes = new Dictionary<object, PlainNode>(FieldDumper.RefComparer);
        foreach (PlainNode node in snapshot.PlainNodes) {
            if (node.Fields != null && !(node.Node is UnityEngine.Object)) {
                nodes[node.Node] = node;
            }
        }
        int wrapperCount = 0;
        int gameCount = 0;
        foreach (Tracked tracked in Coroutines) {
            bool isSallyFamily = IsProbeFamily(tracked.Behaviour) ||
                                 false ||
                                 false;
            if (!isSallyFamily) {
                continue;
            }
            bool isWrapper = tracked.Enumerator.GetType().DeclaringType == typeof(CoroutineTracker);
            if (isWrapper) {
                wrapperCount++;
                continue;
            }
            gameCount++;
            CoroutineRecord temp = new CoroutineRecord(tracked.Behaviour, tracked.Enumerator, tracked.Handle, tracked.StartStamp);
            BuildChain(temp);
            object deepest = temp.Chain.Count > 0 ? temp.Chain[temp.Chain.Count - 1].CapturedCurrent : null;
            PlainNode node;
            bool drifted = false;
            if (nodes.TryGetValue(tracked.Enumerator, out node)) {
                for (int i = 0; i < node.Fields.Length && !drifted; i++) {
                    object captured = node.Values[i];
                    object liveValue;
                    try {
                        liveValue = node.Fields[i].GetValue(tracked.Enumerator);
                    } catch (Exception) {
                        continue;
                    }
                    Type fieldType = node.Fields[i].FieldType;
                    if (fieldType.IsValueType || fieldType == typeof(string)) {
                        drifted = !object.Equals(captured, liveValue);
                    } else {
                        drifted = !ReferenceEquals(captured, liveValue);
                    }
                }
            }
        }
        Dictionary<string, int> detailCounts = new Dictionary<string, int>();
        foreach (Tracked tracked2 in Coroutines) {
            bool family2 = IsProbeFamily(tracked2.Behaviour) ||
                           false ||
                           false;
            if (!family2 || tracked2.Enumerator.GetType().DeclaringType == typeof(CoroutineTracker)) {
                continue;
            }
            CoroutineRecord temp2 = new CoroutineRecord(tracked2.Behaviour, tracked2.Enumerator, tracked2.Handle, tracked2.StartStamp);
            BuildChain(temp2);
            object deepest2 = temp2.Chain.Count > 0 ? temp2.Chain[temp2.Chain.Count - 1].CapturedCurrent : null;
            PlainNode node2;
            bool drifted2 = false;
            if (nodes.TryGetValue(tracked2.Enumerator, out node2)) {
                for (int i = 0; i < node2.Fields.Length && !drifted2; i++) {
                    object captured2 = node2.Values[i];
                    object live2;
                    try {
                        live2 = node2.Fields[i].GetValue(tracked2.Enumerator);
                    } catch (Exception) {
                        continue;
                    }
                    Type fieldType2 = node2.Fields[i].FieldType;
                    if (fieldType2.IsValueType || fieldType2 == typeof(string)) {
                        drifted2 = !object.Equals(captured2, live2);
                    } else {
                        drifted2 = !ReferenceEquals(captured2, live2);
                    }
                }
            }
            string key = tracked2.Behaviour.name + "|" + temp2.Chain.Count + "|" + (deepest2 == null ? "null" : deepest2.GetType().Name) + "|" + drifted2;
            int seen;
            detailCounts.TryGetValue(key, out seen);
            detailCounts[key] = seen + 1;
        }
        foreach (KeyValuePair<string, int> pair in detailCounts) {
            Plugin.Log.LogInfo($"Savestate: family-cor [{stage}] {pair.Key} x{pair.Value}");
        }
        List<string> unresolvedParts = new List<string>();
        foreach (KeyValuePair<string, int> pair in UnresolvedWaitCounts) {
            unresolvedParts.Add(pair.Key + " x" + pair.Value);
        }
        unresolvedParts.Sort();
        Plugin.Log.LogInfo($"Savestate: family-cor [{stage}] registry: {wrapperCount} wrappers, {gameCount} game tickets, unresolved cor-waits: {(unresolvedParts.Count == 0 ? "none" : string.Join(", ", unresolvedParts.ToArray()))}");
    }
    /// <summary>Counts an unresolvable pending wait for the restore summary, once per owner.</summary>
    private static void UnresolvedWait(string ownerName) {
        int unresolved;
        UnresolvedWaitCounts.TryGetValue(ownerName, out unresolved);
        UnresolvedWaitCounts[ownerName] = unresolved + 1;
        Plugin.Log.LogInfo($"Savestate: cor-wait target unresolvable on '{ownerName}'; deferring one frame");
    }

    private static object SubstitutePending(object instruction, float captureTime, float captureRealtime) {
        if (instruction == null) {
            return null;
        }
        if (instruction is WaitForSeconds) {
            if (instruction == null) {
                // Destroyed instruction: the wait can never fire again.
                return null;
            }
            float target;
            if (WaitTargets.TryGetValue(instruction, out target)) {
                // Anchor the remaining wait to the captured moment so a reload replays the
                // remaining lifespan the timer had when the savestate was taken.
                float remaining = target - captureTime;
                if (remaining <= 0f) {
                    return null;
                }
                return new WaitForSeconds(remaining);
            }
            return instruction;
        }
        if (instruction is WaitForSecondsRealtime) {
            if (instruction == null) {
                return null;
            }
            float target;
            if (RealtimeWaitTargets.TryGetValue(instruction, out target)) {
                float remaining = target - captureRealtime;
                if (remaining <= 0f) {
                    return null;
                }
                return new WaitForSecondsRealtime(remaining);
            }
            return instruction;
        }
        return instruction;
    }

    /// <summary>
    /// Drives a restarted coroutine: first replays the deepest pending wait (with remaining
    /// time substituted), then yields the nested chain from the deepest level outward so each
    /// level resumes exactly where its captured state says it stopped.
    /// </summary>
    private static IEnumerator RestartWrapper(CoroutineRecord record, Dictionary<Coroutine, Coroutine> newHandleByCaptured, Dictionary<Coroutine, CoroutineRecord> recordsByHandle, Snapshot snapshot) {
        List<ChainLevel> chain = record.Chain;
        object deepestInstruction = chain[chain.Count - 1].CapturedCurrent;
        bool deepestIsEndOfFrame = deepestInstruction is WaitForEndOfFrame;

        // A pending WaitForEndOfFrame resumes in the very phase the restore runs in, so it
        // is not replayed: the chain is started directly and resumes immediately.
        if (!deepestIsEndOfFrame) {
            if (deepestInstruction == null) {
                // Pending on yield null: replay it so the chain resumes at the next null
                // phase instead of running one segment early inside the restore.
                yield return null;
            } else {
                object pending = null;
                bool deferOneFrame = false;
                Coroutine coroutineWait = deepestInstruction as Coroutine;
                CoroutineRecord innerRecord = null;
                bool waitInnerReal = false;
                if ((object)coroutineWait != null && coroutineWait != null) {
                    Coroutine newHandle;
                    if (newHandleByCaptured.TryGetValue(coroutineWait, out newHandle)) {
                        // The inner was captured and already restarted. Its wrapper ticket
                        // exists only until the inner is handed a real ticket, but vanilla
                        // resumes this waiter when the INNER completes, not at the handoff.
                        pending = newHandle;
                        recordsByHandle.TryGetValue(coroutineWait, out innerRecord);
                        waitInnerReal = true;
                    } else {
                        UnresolvedWait(record.Behaviour.name);
                        // Not resolvable now: defer a frame instead of running a game
                        // segment synchronously inside the restore phase.
                        deferOneFrame = true;
                    }
                } else if ((object)coroutineWait != null) {
                    // Destroyed (fake-null) inner handle: it can never resolve again.
                    UnresolvedWait(record.Behaviour.name);
                    deferOneFrame = true;
                } else {
                    pending = SubstitutePending(deepestInstruction, snapshot.CaptureTime, snapshot.CaptureRealtime);
                    if ((object)pending != null && pending == null) {
                        // A destroyed WaitForSeconds-family instruction can never fire.
                        UnresolvedWait(record.Behaviour.name);
                        pending = null;
                        deferOneFrame = true;
                    }
                }
                if (IsProbeFamily(record.Behaviour) && coroutineWait != null) {
                    Plugin.Log.LogInfo($"Savestate: cor-wait phase1 '{record.Behaviour.name}' {record.Enumerator.GetType().Name} waiting on inner wrapper");
                }
                if (pending != null) {
                    yield return pending;
                } else if (deferOneFrame) {
                    yield return null;
                }
                if (waitInnerReal && innerRecord != null) {
                    // Looked up AFTER the pending resolves: the inner hands off its real
                    // ticket exactly when the wrapper we just waited on completes. A live
                    // ticket resolves this waiter when the inner completes, matching the
                    // vanilla semantics; a destroyed one already ended, so fall through.
                    Coroutine handedReal;
                    if (HandedHandles.TryGetValue(innerRecord, out handedReal) &&
                        (object)handedReal != null && handedReal != null) {
                    if (IsProbeFamily(record.Behaviour)) {
                        Plugin.Log.LogInfo($"Savestate: cor-wait phase2 '{record.Behaviour.name}' {record.Enumerator.GetType().Name} waiting on real handle");
                    }
                        yield return handedReal;
                    }
                }
                // A substituted null means an expired wait: the level resumes immediately,
                // which is the closest possible continuation for a late load.
            }
        }

        for (int i = chain.Count - 1; i >= 1; i--) {
            yield return chain[i].Enumerator;
        }
        // Hand the game enumerator a real engine ticket at exactly the moment its
        // continuation should run, so it stays capturable across restores. Driving it
        // nested instead would leave it ticket-less and invisible to the next capture.
        bool probeFamily = IsProbeFamily(record.Behaviour);
        if (probeFamily) {
            object deepestNow = record.Chain[record.Chain.Count - 1].CapturedCurrent;
            Plugin.Log.LogInfo($"Savestate: handoff '{record.Behaviour.name}' {record.Enumerator.GetType().Name} start (wait was {(deepestNow == null ? "null" : deepestNow.GetType().Name)}) preState={StateOf(record.Enumerator)}");
        }
        Coroutine handedHandle = null;
        try {
            handedHandle = record.Behaviour.StartCoroutine(record.Enumerator);
        } catch (System.Exception handoffException) {
            Plugin.Log.LogError($"Savestate: handoff failed on '{record.Behaviour.name}' {record.Enumerator.GetType().Name}: {handoffException.Message}");
            for (int i = 0; i < record.Chain.Count; i++) {
                Plugin.Log.LogInfo($"Savestate: handoff-fail chain[{i}] {record.Chain[i].Enumerator.GetType().Name} {DescribeFields(record.Chain[i].Enumerator)}");
            }
            throw;
        }
        HandedHandles[record] = handedHandle;
        if (probeFamily) {
            Plugin.Log.LogInfo($"Savestate: handoff '{record.Behaviour.name}' {record.Enumerator.GetType().Name} afterState={StateOf(record.Enumerator)} handleAlive={(object)handedHandle != null}");
        }
    }
    [HarmonyPatch(typeof(MonoBehaviour), nameof(MonoBehaviour.StartCoroutine), new[] { typeof(IEnumerator) })]
    [HarmonyPostfix]
    private static void TrackStart(MonoBehaviour __instance, IEnumerator routine, Coroutine __result) {
        if (routine == null || (object)__result == null || FieldDumper.IsModType(__instance.GetType())) {
            return;
        }
        EnumeratorByHandle[__result] = routine;
        Coroutines.Add(new Tracked {
            Behaviour = __instance,
            Enumerator = routine,
            Handle = __result,
            StartStamp = CurrentStamp,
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
                if (IsProbeFamily(__instance) && Time.frameCount > RecentRestoreFrame && Time.frameCount < RecentRestoreFrame + 120) {
                    Plugin.Log.LogInfo($"Savestate: game stopped cor on '{__instance.name}' {tracked.Enumerator.GetType().Name} (state={StateOf(tracked.Enumerator)})");
                }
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
                if (IsProbeFamily(__instance) && Time.frameCount > RecentRestoreFrame && Time.frameCount < RecentRestoreFrame + 120) {
                    Plugin.Log.LogInfo($"Savestate: game stopped cor (all) on '{__instance.name}' {Coroutines[i].Enumerator.GetType().Name}");
                }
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
