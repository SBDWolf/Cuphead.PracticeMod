#if v1_3
using System;
using BepInEx.CupheadPracticeMod.Rng;
using HarmonyLib;
using MonoMod.Cil;
using OpCodes = Mono.Cecil.Cil.OpCodes;

namespace BepInEx.CupheadPracticeMod.Components.RNG;

// All values come from RngState, which passes vanilla results through untouched and only
// resolves configured spots (see Rng/RngSpots.cs for the catalog).
[HarmonyPatch]
internal class SaltbakerPatternSelector : PluginComponent {

    private static Level.Mode Mode => Level.ScoringData.difficulty;

    // The table's sugarcube intro is decided once when the fight starts.
    [HarmonyPatch(typeof(SaltbakerLevelSaltbaker), "Start")]
    [HarmonyPostfix]
    public static void PhaseOneTableManipulator(SaltbakerLevelSaltbaker __instance) {
        bool vanilla = __instance.animator.GetBool("IntroCubes");
        int pick = RngState.Index(RngSpots.SaltTablePattern, Mode, vanilla ? 0 : 1, 2, false);
        __instance.animator.SetBool("IntroCubes", pick == 0);
    }

    // Vanilla skips Strawberries and repeats of the intro attack only on the opening.
    [HarmonyPatch(typeof(SaltbakerLevel), nameof(SaltbakerLevel.Start))]
    [HarmonyPostfix]
    public static void PhaseOnePatternManipulator(SaltbakerLevel __instance) {
        LevelProperties.Saltbaker.State state = __instance.properties.CurrentState;
        if (state.patterns.Length < 2) {
            return;
        }
        state.patternIndex = RngState.Index(
            RngSpots.SaltMainPattern, Mode, state.patternIndex, state.patterns.Length, true);
    }

    // A PatternString walks every row before wrapping. Set the cursor before the
    // requested entry, retaining the original constructor rolls on Random.
    private static PatternString PinCycle(PatternString pattern, string id, bool skipFirst = false) {
        string[] rows = pattern.mainPatternString;
        int count = 0;
        foreach (string row in rows) count += row.Split(',').Length;
        int flat = RngState.Index(id, Mode, -1, count, true);
        if (flat < 0) return pattern;
        if (skipFirst) flat = (flat + count - 1) % count;
        for (int i = 0; i < rows.Length; i++) {
            string[] entries = rows[i].Split(',');
            if (flat < entries.Length) {
                pattern.mainIndex = i;
                pattern.subPatternString = entries;
                pattern.subIndex = flat;
                break;
            }
            flat -= entries.Length;
        }
        return pattern;
    }

    [HarmonyPatch(typeof(SaltbakerLevelSaltbaker), nameof(SaltbakerLevelSaltbaker.LevelInit))]
    [HarmonyPostfix]
    private static void IngredientCycles(SaltbakerLevelSaltbaker __instance) {
        PinCycle(__instance.strawberriesSpawnString, RngSpots.SaltBerryX);
        PinCycle(__instance.strawberriesDelayString, RngSpots.SaltBerryDelay);
        // sugarcubes_cr discards one phase before it spawns the first cube.
        PinCycle(__instance.sugarcubesPhaseString, RngSpots.SaltSugarWave, skipFirst: true);
        PinCycle(__instance.sugarcubesDelayString, RngSpots.SaltSugarDelay);
        PinCycle(__instance.sugarcubesParryString, RngSpots.SaltSugarParry);
        PinCycle(__instance.limeHeightString, RngSpots.SaltLimeHeight);
        PinCycle(__instance.limesDelayString, RngSpots.SaltLimeDelay);
        PinCycle(__instance.doughSpawnTypeString, RngSpots.SaltDoughJump);
        PinCycle(__instance.doughSpawnDelayString, RngSpots.SaltDoughDelay);
    }

    private static void PinNextPattern(ILCursor cursor, string id) {
        cursor.GotoNext(MoveType.After, i => i.OpCode == OpCodes.Newobj &&
            i.Operand.ToString().Contains("PatternString::.ctor"));
        cursor.EmitDelegate<Func<PatternString, PatternString>>(pattern => PinCycle(pattern, id));
    }

    [HarmonyPatch(typeof(SaltbakerLevelSaltbaker), "turret_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void Shakers(ILContext il) {
        // The scene's firing order [2,1,3,0] runs clockwise from the top left.
        var cursor = new ILCursor(il);
        cursor.GotoNext(MoveType.After, i => i.OpCode == OpCodes.Call &&
            i.Operand.ToString().Contains("UnityEngine.Random::Range(System.Int32,System.Int32)"));
        cursor.EmitDelegate<Func<int, int>>(rolled => RngState.Index(RngSpots.SaltShaker, Mode, rolled, 4, false));
        cursor.GotoNext(MoveType.After, i => i.OpCode == OpCodes.Call && i.Operand.ToString().Contains("Rand::PosOrNeg()"));
        cursor.EmitDelegate<Func<int, int>>(rolled => RngState.Index(
            RngSpots.SaltShakerDirection, Mode, rolled == 1 ? 0 : 1, 2, false) == 0 ? 1 : -1);
        PinNextPattern(cursor, RngSpots.SaltShakerParry);
    }

    [HarmonyPatch(typeof(SaltbakerLevelSaltbaker), "leaf_fall_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void MintLeaves(ILContext il) {
        var cursor = new ILCursor(il);
        PinNextPattern(cursor, RngSpots.SaltMintCount);
        cursor.GotoNext(MoveType.After, i => (i.OpCode == OpCodes.Callvirt || i.OpCode == OpCodes.Call) &&
            i.Operand.ToString().Contains("MinMax::RandomFloat()"));
        cursor.EmitDelegate<Func<float, float>>(rolled => {
            float offset = RngState.Float(RngSpots.SaltMintOffset, Mode, rolled);
            return offset >= -50f && offset <= 50f ? offset : rolled;
        });
    }

    private static void PinDirection(ILCursor cursor, string id, bool trueMeansLeft) {
        cursor.GotoNext(MoveType.After, i => i.OpCode == OpCodes.Call && i.Operand.ToString().Contains("Rand::Bool()"));
        cursor.EmitDelegate<Func<bool, bool>>(rolled => {
            int side = RngState.Index(id, Mode, rolled == trueMeansLeft ? 0 : 1, 2, false);
            return side == 0 ? trueMeansLeft : !trueMeansLeft;
        });
    }

    [HarmonyPatch(typeof(SaltbakerLevel), nameof(SaltbakerLevel.SpawnCutters))]
    [HarmonyILManipulator]
    private static void SawDirection(ILContext il) {
        PinDirection(new ILCursor(il), RngSpots.SaltSawSide, trueMeansLeft: true);
    }

    [HarmonyPatch(typeof(SaltbakerLevelBouncer), "jump_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void BounceDirection(ILContext il) {
        PinDirection(new ILCursor(il), RngSpots.SaltBounce, trueMeansLeft: false);
    }

    [HarmonyPatch(typeof(SaltbakerLevelPillarHandler), "create_platforms_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void Platforms(ILContext il) {
        var cursor = new ILCursor(il);
        PinNextPattern(cursor, RngSpots.SaltSize);
        PinNextPattern(cursor, RngSpots.SaltPlatforms);
        // Vanilla synchronizes Y to X, advances both even during the transition,
        // and rolls an edge only while center platforms are suppressed.
        PinDirection(cursor, RngSpots.SaltTransition, trueMeansLeft: true);
    }

    [HarmonyPatch(typeof(SaltbakerLevelHeart), "Init")]
    [HarmonyPostfix]
    private static void HeartAngles(SaltbakerLevelHeart __instance) {
        PinCycle(__instance.angleString, RngSpots.SaltHeart);
    }
}
#endif
