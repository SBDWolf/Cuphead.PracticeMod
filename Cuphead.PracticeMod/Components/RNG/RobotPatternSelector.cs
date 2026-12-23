using BepInEx.CupheadPracticeMod.Rng;
using HarmonyLib;
using System;
using MonoMod.Cil;
using OpCodes = Mono.Cecil.Cil.OpCodes;

namespace BepInEx.CupheadPracticeMod.Components.RNG;

// All values come from RngState, which passes vanilla results through untouched and only
// resolves configured spots (see Rng/RngSpots.cs for the catalog).
[HarmonyPatch]
public class RobotPatternSelector : PluginComponent {

    private static Level.Mode Mode => Level.ScoringData.difficulty;

    // Both colors roll a duration when firing starts and a delay when firing ends.
    [HarmonyPatch(typeof(RobotLevelHelihead), "easeValues_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void GemTimingManipulator(ILContext il) {
        ILCursor cursor = new(il);
        HookGemTimer(cursor, "attackDuration", RngSpots.RobotGemDuration);
        HookGemTimer(cursor, "attackDelay", RngSpots.RobotGemDelay);
    }

    private static void HookGemTimer(ILCursor cursor, string field, string spotId) {
        cursor.GotoNext(MoveType.After,
            i => i.OpCode == OpCodes.Ldfld && i.Operand.ToString().EndsWith("Inventor::" + field),
            i => (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt) && i.Operand.ToString().Contains("MinMax::RandomFloat"));
        cursor.EmitDelegate<Func<float, float>>(rolled => RngState.Float(spotId, Mode, rolled));
    }

    // Both cycles are rolled once per fight when the head spawns, and consumed directly
    // (each read uses the index as-is; the walk advances it only after the attack/height
    // is used), so a postfix on InitHeliHead pins both - vanilla passes through untouched,
    // unlike the legacy hook which re-rolled and shifted the vanilla RNG stream.
    [HarmonyPatch(typeof(RobotLevelHelihead), nameof(RobotLevelHelihead.InitHeliHead))]
    [HarmonyPostfix]
    public static void HeliHeadManipulator(RobotLevelHelihead __instance, LevelProperties.Robot properties) {
        __instance.attackTypeIndex = RngState.Index(
            RngSpots.RobotGemColor, Mode, __instance.attackTypeIndex,
            properties.CurrentState.inventor.gemColourString.Split(new[] { ',' }).Length, false);
        __instance.coordinateIndex = RngState.Index(
            RngSpots.RobotHeadHeight, Mode, __instance.coordinateIndex,
            __instance.screenHeights.Length, false);
    }
}
