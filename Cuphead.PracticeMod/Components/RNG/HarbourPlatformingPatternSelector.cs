using BepInEx.CupheadPracticeMod.Config;
using BepInEx.CupheadPracticeMod.Rng;
using BepInEx.CupheadPracticeMod.Savestate;
using HarmonyLib;
using UnityEngine;
using Spawner = HarbourPlatformingLevelKrillSpawner;
using Shrimp = HarbourPlatformingLevelKrill;

namespace BepInEx.CupheadPracticeMod.Components.RNG;

[HarmonyPatch]
internal class HarbourPlatformingPatternSelector : PluginComponent {
    // Independent of the Unity RNG rewound by a load. Keep advancing across
    // repeated restores, but only substitute draws in the restored scene.
    private static readonly System.Random Rerolls = new System.Random();
    private static bool reroll;

    private void Awake() {
        SavestateManager.Restored += OnRestored;
        HookHelper.ActiveSceneChanged(() => reroll = false);
    }

    private void OnDestroy() {
        SavestateManager.Restored -= OnRestored;
    }

    private static void OnRestored() {
        reroll = Settings.SavestateRerollShrimpRng.Value && Level.Current != null &&
            Level.Current.CurrentLevel == Levels.Platforming_Level_3_1;
        if (!reroll) return;

        var spawner = Object.FindObjectOfType<Spawner>();
        if (spawner == null || spawner.ended) return;
        // Spawn reads each cursor before advancing. Leave the existing wait
        // and any shrimp already in flight exactly as captured.
        var state = Random.state;
        try {
            // A form pin is a first-event assignment, even with Repeat off.
            RngState.ResetEventCounter(RngSpots.ShrimpPosition);
            RngState.ResetEventCounter(RngSpots.ShrimpParry);
            RngState.ResetEventCounter(RngSpots.ShrimpDelay);
            ResolveStarts(spawner);
        } finally {
            // Configured pools may consume Unity draws when resolving a pin.
            Random.state = state;
        }
    }

    [HarmonyPatch(typeof(Spawner), "Start")]
    [HarmonyPostfix]
    private static void AfterSpawnerStart(Spawner __instance) => ResolveStarts(__instance);

    private static void ResolveStarts(Spawner spawner) {
        spawner.posIndex = StartIndex(RngSpots.ShrimpPosition, spawner.posIndex, spawner.posString);
        spawner.typeIndex = StartIndex(RngSpots.ShrimpParry, spawner.typeIndex, spawner.typeString);
        spawner.delayIndex = StartIndex(RngSpots.ShrimpDelay, spawner.delayIndex, spawner.delayString);
    }

    private static int StartIndex(string id, int index, string pattern) {
        int count = pattern.Split(',').Length;
        return RngState.Index(id, Level.Mode.Normal, reroll ? Rerolls.Next(count) : index, count, false);
    }

    // Start rolls both speeds, then move_cr waits for the fixed launch delay
    // before reading velocity. A restored, initialized enemy skips Start.
    [HarmonyPatch(typeof(Shrimp), "Start")]
    [HarmonyPostfix]
    private static void AfterShrimpStart(Shrimp __instance, bool __runOriginal) {
        if (!__runOriginal) return;
        var properties = __instance.Properties;
        var velocity = __instance.velocity;
        __instance.velocity = new Vector2(
            -Speed(RngSpots.ShrimpHorizontalSpeed, -velocity.x, properties.krillVelocityX),
            Speed(RngSpots.ShrimpVerticalSpeed, velocity.y, properties.krillVelocityY));
    }

    private static float Speed(string id, float vanilla, MinMax range) {
        if (reroll && Settings.SavestateRerollShrimpRng.Value)
            vanilla = Mathf.Lerp(range.min, range.max, (float)Rerolls.NextDouble());
        return Mathf.Clamp(RngState.Float(id, Level.Mode.Normal, vanilla), range.min, range.max);
    }
}
