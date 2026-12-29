using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using BepInEx.CupheadPracticeMod.Config;
using BepInEx.CupheadPracticeMod.Savestate;
using HarmonyLib;
using UnityEngine;
using Data = LevelProperties.Mausoleum;

namespace BepInEx.CupheadPracticeMod.Components;

[HarmonyPatch]
internal sealed class MausoleumVictoryTrainer : PluginComponent {
    // Resume points in main_pattern_cr, verified on Unity 5.6 and 2017.4.
    // The timer and the following yield-null are separate coroutine states.
    private enum Step {
        RegularPair = 2, SmallPair = 4, Spawned = 5, SpawnWait = 6,
        BeforeFirstCheck = 7, RetryWait = 8, BeforeRetryCheck = 9, WaveFinished = 10
    }

    private const string Waiting = "Waiting for ghost spawn...";
    internal static string Label { get; private set; } = Waiting;
    internal static string WaveFeedback { get; private set; }
    private static float feedbackUntil;
    private static int wave, extraLoops, firstFailedCheck;
    private static IEnumerator pattern, timer;
    private static FieldInfo elapsed;
    private static Step step;
    private static float target, baseDelay, afterPair;
    private static bool lastSpawn;
    private static int activeFrame, previousCheck, parry, late;
    private static string result;

    private void Awake() {
        HookHelper.ActiveSceneChanged(ResetTrainer);
        SavestateManager.Restored += Restore;
        ResetTrainer();
    }

    private void OnDestroy() {
        SavestateManager.Restored -= Restore;
        ResetTrainer();
    }

    private static void ResetTrainer() {
        ResetWave();
        WaveFeedback = null;
        result = null;
        Label = Waiting;
    }

    private static void ResetWave() {
        pattern = timer = null;
        step = 0;
        wave = extraLoops = 0;
        previousCheck = parry = -1;
        activeFrame = 0;
        baseDelay = 0f;
        lastSpawn = false;
    }

    private static void FinishWave() {
        if (wave == 0) return;
        // Measure the actual gameplay frames between the first failed scan and
        // the successful one. A parry freeze doesn't count as another retry.
        WaveFeedback = extraLoops == 0 ? "No frames lost on Wave " + wave :
            extraLoops + (extraLoops == 1 ? " extra loop (+" : " extra loops (+") +
            (activeFrame - firstFailedCheck) + "f)";
        feedbackUntil = 0f;
    }

    private static T Read<T>(object source, string name) {
        var field = source.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return field == null ? default : (T)field.GetValue(source);
    }

    // Follow the actual wait owned by this spawn coroutine. Other waits on the
    // level (such as the urn animation) must never be used as the countdown.
    private static IEnumerator FindWait(Coroutine handle) {
        if (ReferenceEquals(handle, null)) return null;
        if (CoroutineTracker.RecordsByWrapperHandle.TryGetValue(handle, out var restored)) return restored.Enumerator;
        var list = CoroutineTracker.Coroutines;
        for (int i = list.Count - 1; i >= 0; i--) {
            if (ReferenceEquals(list[i].Handle, handle)) return list[i].Enumerator;
        }
        foreach (var record in CoroutineTracker.RecordsByWrapperHandle.Values) {
            if (ReferenceEquals(record.Handle, handle)) return record.Enumerator;
        }
        return null;
    }

    private static void Restore() {
        ResetTrainer();
        var level = Level.Current as MausoleumLevel;
        if (level == null || level.properties == null) return;
        // A restored parent can be waiting in a restart wrapper for seconds
        // before its own MoveNext runs again.
        foreach (var record in CoroutineTracker.RecordsByWrapperHandle.Values) {
            if (record.Behaviour == level && record.Enumerator.GetType().Name.StartsWith("<main_pattern_cr>", StringComparison.Ordinal)) {
                Observe(level, record.Enumerator, true);
                break;
            }
        }
    }

    [HarmonyPatch(typeof(MausoleumLevel), "main_pattern_cr", MethodType.Enumerator)]
    [HarmonyPostfix]
    private static void AfterSpawnStep(IEnumerator __instance) {
        var level = Level.Current as MausoleumLevel;
        if (level != null && level.properties != null && result == null) Observe(level, __instance, false);
    }

    private static void Observe(MausoleumLevel level, IEnumerator routine, bool restored) {
        step = (Step)Read<int>(routine, "$PC");
        // The game has already changed CurrentState by this yield. Report the
        // previous wave before reading the next wave's freshly rolled lists.
        if (step == Step.WaveFinished) {
            if (!restored) FinishWave();
            ResetWave();
            Label = null;
            return;
        }
        pattern = routine;
        timer = FindWait(routine.Current as Coroutine);
        if (timer != null) {
            target = Read<float>(timer, "time");
            elapsed = timer.GetType().GetField("<t>__0", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        }

        var state = level.properties.CurrentState;
        wave = state.stateName == Data.States.WaveThree ? 3 : state.stateName == Data.States.WaveTwo ? 2 : 1;
        int count = MausoleumLevel.SPAWNCOUNTER;
        int goal = state.main.ghostCount;
        if (step == Step.RetryWait || step == Step.BeforeRetryCheck) {
            lastSpawn = true;
            if (restored) {
                activeFrame = step == Step.RetryWait ? Mathf.Max(0, Mathf.RoundToInt(Elapsed * 60f) - 1) : 15;
                firstFailedCheck = previousCheck = 0;
                extraLoops = 1;
            } else if (step == Step.RetryWait) {
                // A quarter-second wait starts only after a real failed check.
                if (extraLoops++ == 0) firstFailedCheck = activeFrame;
                previousCheck = activeFrame;
            }
            return;
        }
        if (step == Step.BeforeFirstCheck) {
            lastSpawn = count >= goal;
            return;
        }
        if (step != Step.RegularPair && step != Step.SmallPair && step != Step.Spawned && step != Step.SpawnWait) return;

        string[] delays = Read<string[]>(routine, "<delayString>__1");
        int index = Read<int>(routine, "<delayIndex>__1");
        if (delays == null || index < 0 || index >= delays.Length) return;
        float.TryParse(delays[index], NumberStyles.Float, CultureInfo.InvariantCulture, out baseDelay);

        // Counts increments in GhostBase.Start, after creation. A simultaneous
        // group counts once. A 2x pair waits after each child, including the last.
        int repeat = Read<int>(routine, "<repeatCount>__4");
        if (step == Step.RegularPair || step == Step.SmallPair) {
            bool small = step == Step.SmallPair;
            int child = Read<int>(routine, small ? "<i>__10" : "<i>__5");
            lastSpawn = child + 1 == repeat && count + (restored ? 0 : 1) >= goal;
            afterPair = baseDelay + (small ? state.sineGhost.mainAddDelay : state.regularGhost.mainAddDelay);
        } else {
            lastSpawn = count >= goal || (step == Step.Spawned && repeat == 0 && count + 1 >= goal);
            afterPair = baseDelay + Read<float>(routine, "<extraDelay>__2");
        }
    }

    private static float Elapsed => timer != null && elapsed != null ? (float)elapsed.GetValue(timer) : 0f;

    // Project the remaining additions in CupheadTime.waitForSeconds_cr at 60 Hz.
    // Repeated single-precision addition can take a tick more than ceil(t * 60).
    private static int Ticks(float t, float end) {
        int ticks = 0;
        while (t < end && ticks < 600) {
            t += 1f / 60f;
            ticks++;
        }
        return ticks;
    }

    private static int Remaining() {
        switch (step) {
            case Step.RegularPair:
            case Step.SmallPair:
                return Ticks(Elapsed, target) + 1 + Ticks(0f, afterPair) + 2;
            case Step.Spawned:
                return Ticks(0f, afterPair) + 2;
            case Step.SpawnWait:
            case Step.RetryWait:
                // The child yields even on its last addition. Its parent then
                // yields once more before the actual ghost scan.
                return Ticks(Elapsed, target) + 2;
            default:
                return 1;
        }
    }

    private void LateUpdate() {
        if (WaveFeedback != null) {
            if (feedbackUntil == 0f) feedbackUntil = Time.realtimeSinceStartup + 1.5f;
            else if (Time.realtimeSinceStartup >= feedbackUntil) WaveFeedback = null;
        }
        if (pattern == null || result != null) return;
        if (CupheadTime.Delta[CupheadTime.Layer.Default] > 0f) activeFrame++;
        if (!Settings.MausoleumVictorySkip.Value || baseDelay <= 0f && !lastSpawn) return;
        Label = lastSpawn
            ? "Next Victory check: " + Remaining() + "f"
            : "Current Spawn Delay: " + baseDelay.ToString("0.0", CultureInfo.InvariantCulture) + "s";
    }

    [HarmonyPatch(typeof(MausoleumLevelGhostBase), "OnParry")]
    [HarmonyPrefix]
    private static void Contact() {
        if (wave != 3 || pattern == null || result != null) return;
        // A Big Ghost may leave two more targets. The last actual parry wins.
        parry = activeFrame;
        late = previousCheck < 0 ? int.MaxValue : activeFrame - previousCheck;
    }

    [HarmonyPatch(typeof(MausoleumLevel), "OnPreWin")]
    [HarmonyPrefix]
    private static void Victory() {
        // This runs before LevelEnd.Win requests its own pause. Only an
        // overlapping parry freeze can score SUCCESS, never a timer estimate.
        if (result != null) return;
        FinishWave();
        if (parry < 0) {
            result = WaveFeedback;
            WaveFeedback = null;
        } else if (PauseManager.state == PauseManager.State.Paused && activeFrame == parry) {
            result = "SUCCESS";
        } else {
            // Exclude the final yield-null: a parry during that handoff can
            // already overlap the scan. Count gameplay frames, not hitstop.
            int early = Math.Max(1, activeFrame - parry - 1);
            bool missedLast = late > 0 && late <= early;
            int frames = missedLast ? late : early;
            result = (missedLast ? "LATE by " : "EARLY by ") + frames + (frames == 1 ? " frame" : " frames");
        }
        Label = result;
        pattern = timer = null;
    }
}
