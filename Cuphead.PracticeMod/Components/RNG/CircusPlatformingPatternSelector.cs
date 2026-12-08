using System.Collections.Generic;
using BepInEx.CupheadPracticeMod.Config;
using BepInEx.CupheadPracticeMod.Rng;
using BepInEx.CupheadPracticeMod.Savestate;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BepInEx.CupheadPracticeMod.Components.RNG;

// All values come from RngState, which passes vanilla results through untouched and only
// resolves configured spots (see Rng/RngSpots.cs for the catalog). Funfair Fever is a
// run 'n gun, so it always runs on Normal. The cannon, hotdog and balloon spawners
// roll their start positions once at Start.
[HarmonyPatch]
internal class CircusPlatformingPatternSelector : PluginComponent {

    /// <summary>
    /// Source of the optional savestate re-roll. A loaded savestate rewinds the game's RNG
    /// stream to the captured state, so rolling from it would hand back the same "new" luck
    /// on every load of a slot. This generator keeps advancing between loads and leaves the
    /// game's stream untouched.
    /// </summary>
    private static System.Random hotdogRerollRandom;

    /// <summary>
    /// Raised by a savestate load for hotdogs that had not started when it was taken: their
    /// Start is replayed at first activation, so they re-roll there instead of in place.
    /// </summary>
    private static bool hotdogRerollPending;

    private void Awake() {
        SavestateManager.Restored += OnSavestateRestored;
        HookHelper.ActiveSceneChanged(() => hotdogRerollPending = false);
    }

    private void OnDestroy() {
        SavestateManager.Restored -= OnSavestateRestored;
    }

    // The cannon rolls its order direction, muzzle start and color start directly in
    // Start (no pre-increment). The muzzles are stacked top to bottom in the scene, so
    // "Up" means goingBackwards = true (the muzzle index walks upward).
    [HarmonyPatch(typeof(CircusPlatformingLevelCannon), nameof(CircusPlatformingLevelCannon.Start))]
    [HarmonyPostfix]
    public static void CannonStartManipulator(ref CircusPlatformingLevelCannon __instance) {
        int order = RngState.Index(
            RngSpots.FunfairCannonOrderDirection, Level.Mode.Normal,
            __instance.goingBackwards ? 0 : 1, 2, false);
        __instance.goingBackwards = order == 0;
        __instance.shootIndex = RngState.Index(
            RngSpots.FunfairCannonMuzzleStart, Level.Mode.Normal,
            __instance.shootIndex, __instance.shootRoots.Length, false);
        __instance.pinkIndex = RngState.Index(
            RngSpots.FunfairCannonColorStart, Level.Mode.Normal,
            __instance.pinkIndex, __instance.pinkSplits.Length, false);
    }

    // Balloon spawners roll delay, height, side and color starts directly in Start. Side is
    // fixed to R in every shipped spawner, so only the three meaningful cycles are exposed.
    [HarmonyPatch(typeof(CircusPlatformingLevelBalloonSpawner), nameof(CircusPlatformingLevelBalloonSpawner.Start))]
    [HarmonyPostfix]
    public static void BalloonStartManipulator(ref CircusPlatformingLevelBalloonSpawner __instance) {
        bool fairground = RngSpots.FunfairBalloonIsFairground(__instance);
#if v1_0 || v1_1
        if (fairground) {
            __instance.delayIndex = RngState.Index(
                RngSpots.FunfairFairgroundBalloonDelayStart, Level.Mode.Normal,
                __instance.delayIndex, __instance.spawnDelayString.Split(new[] { ',' }).Length, false);
            __instance.posIndex = RngState.Index(
                RngSpots.FunfairFairgroundBalloonHeightStart, Level.Mode.Normal,
                __instance.posIndex, __instance.spawnPositionString.Split(new[] { ',' }).Length, false);
            __instance.pinkIndex = RngState.Index(
                RngSpots.FunfairFairgroundBalloonColorStart, Level.Mode.Normal,
                __instance.pinkIndex, __instance.pinkString.Split(new[] { ',' }).Length, false);
            return;
        }
#endif
        __instance.delayIndex = RngState.Index(
            RngSpots.FunfairBalloonDelayStart, Level.Mode.Normal,
            __instance.delayIndex, __instance.spawnDelayString.Split(new[] { ',' }).Length, false);
        __instance.posIndex = RngState.Index(
            RngSpots.FunfairBalloonHeightStart, Level.Mode.Normal,
            __instance.posIndex, __instance.spawnPositionString.Split(new[] { ',' }).Length, false);
        __instance.pinkIndex = RngState.Index(
            RngSpots.FunfairBalloonColorStart, Level.Mode.Normal,
            __instance.pinkIndex, __instance.pinkString.Split(new[] { ',' }).Length, false);
    }

    // The hotdog rolls spawn, condiment, side and shot-delay starts directly in Start
    // (no pre-increment). The first projectile's delay is derived from the rolled index
    // inside Start, so it has to be recomputed after pinning.
    [HarmonyPatch(typeof(CircusPlatformingLevelHotdog), nameof(CircusPlatformingLevelHotdog.Start))]
    [HarmonyPostfix]
    public static void HotdogStartManipulator(ref CircusPlatformingLevelHotdog __instance) {
        if (hotdogRerollPending) {
            // Start replayed by a savestate load for a hotdog that had not started at capture;
            // vanilla rolled from the restored stream, which would replay the same luck.
            RerollHotdog(__instance);
            return;
        }
        __instance.spawnIndex = RngState.Index(
            RngSpots.FunfairHotdogSpawnStart, Level.Mode.Normal,
            __instance.spawnIndex, __instance.spawnPattern.Length, false);
        __instance.condimentIndex = RngState.Index(
            RngSpots.FunfairHotdogCondimentStart, Level.Mode.Normal,
            __instance.condimentIndex, __instance.condimentPattern.Length, false);
        __instance.sideIndex = RngState.Index(
            RngSpots.FunfairHotdogSideStart, Level.Mode.Normal,
            __instance.sideIndex, __instance.sidePattern.Length, false);
        __instance.shotDelayIndex = RngState.Index(
            RngSpots.FunfairHotdogDelayStart, Level.Mode.Normal,
            __instance.shotDelayIndex, __instance.shotDelayPattern.Length, false);
        __instance.currentDelay = int.Parse(__instance.shotDelayPattern[__instance.shotDelayIndex]);
    }

    /// <summary>
    /// Globals > Savestates > "Re-randomize Hotdog RNG": loading a savestate re-rolls the
    /// hotdog's four cycle starts the way a fresh Start does, so reloading before the hotdog
    /// yields new luck instead of replaying the captured sequence. Starts the active RNG
    /// profile pins stay pinned; only unpinned starts are re-rolled.
    /// </summary>
    private static void OnSavestateRestored() {
        hotdogRerollPending = Settings.SavestateRerollHotdogRng != null && Settings.SavestateRerollHotdogRng.Value;
        if (!hotdogRerollPending) {
            return;
        }
        foreach (CircusPlatformingLevelHotdog hotdog in FindHotdogs()) {
            // A hotdog that already rolled keeps its restored fields after the load, so it is
            // re-rolled in place; one that never started waits for its replayed Start.
            if (hotdog.spawnPattern != null) {
                RerollHotdog(hotdog);
            }
        }
    }

    /// <summary>Every hotdog in the scene, including any on inactive objects.</summary>
    private static IEnumerable<CircusPlatformingLevelHotdog> FindHotdogs() {
        foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects()) {
            foreach (CircusPlatformingLevelHotdog hotdog in root.GetComponentsInChildren<CircusPlatformingLevelHotdog>(true)) {
                yield return hotdog;
            }
        }
    }

    /// <summary>
    /// Mirrors a fresh vanilla Start: each cycle start is an independent uniform pick that the
    /// active profile may pin, and the first shot's delay is read from the new delay entry.
    /// </summary>
    private static void RerollHotdog(CircusPlatformingLevelHotdog hotdog) {
        if (hotdogRerollRandom == null) {
            hotdogRerollRandom = new System.Random();
        }
        string[] spawnPattern = hotdog.spawnPattern;
        string[] condimentPattern = hotdog.condimentPattern;
        string[] sidePattern = hotdog.sidePattern;
        string[] shotDelayPattern = hotdog.shotDelayPattern;
        hotdog.spawnIndex = RngState.Index(
            RngSpots.FunfairHotdogSpawnStart, Level.Mode.Normal,
            hotdogRerollRandom.Next(spawnPattern.Length), spawnPattern.Length, false);
        hotdog.condimentIndex = RngState.Index(
            RngSpots.FunfairHotdogCondimentStart, Level.Mode.Normal,
            hotdogRerollRandom.Next(condimentPattern.Length), condimentPattern.Length, false);
        hotdog.sideIndex = RngState.Index(
            RngSpots.FunfairHotdogSideStart, Level.Mode.Normal,
            hotdogRerollRandom.Next(sidePattern.Length), sidePattern.Length, false);
        hotdog.shotDelayIndex = RngState.Index(
            RngSpots.FunfairHotdogDelayStart, Level.Mode.Normal,
            hotdogRerollRandom.Next(shotDelayPattern.Length), shotDelayPattern.Length, false);
        hotdog.currentDelay = int.Parse(shotDelayPattern[hotdog.shotDelayIndex]);
        Plugin.Log.LogInfo($"Savestate: re-rolled hotdog RNG on '{hotdog.name}': height={hotdog.spawnIndex} condiment={hotdog.condimentIndex} side={hotdog.sideIndex} delay={hotdog.shotDelayIndex} (first shot in {hotdog.currentDelay})");
    }
}
