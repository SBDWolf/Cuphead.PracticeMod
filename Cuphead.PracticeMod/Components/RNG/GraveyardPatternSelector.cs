#if v1_3
using System;
using BepInEx.CupheadPracticeMod.Rng;
using HarmonyLib;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using static BepInEx.CupheadPracticeMod.Rng.GraveyardRng;
using Actor = GraveyardLevelSplitDevil;

namespace BepInEx.CupheadPracticeMod.Components.RNG;

[HarmonyPatch]
internal static class GraveyardPatternSelector {
    // All seven cycles are single CSV strings. Pop advances before reading.
    private static void Pin(PatternString cycle, string id) {
        int index = RngState.Index(id, Level.Mode.Normal, cycle.GetSubStringIndex(), cycle.SubStringLength(), true);
        cycle.SetSubStringIndex(index);
    }

    [HarmonyPatch(typeof(Actor), nameof(Actor.LevelInit))]
    [HarmonyPostfix]
    private static void AfterInit(Actor __instance) {
        var side = __instance.id == 0 ? Left : Right;
        Pin(__instance.numProjectiles, side.Count);
        Pin(__instance.projectilePinkString, side.Parry);
        Pin(__instance.projectileAngleOffset, side.Angle);
    }

    // Start immediately consumes the shared counter's first entry. Pin the
    // already randomized cursor just before that PopInt, leaving all later
    // requests (including their side and ordering) entirely up to the game.
    [HarmonyPatch(typeof(GraveyardLevel), "Start")]
    [HarmonyILManipulator]
    private static void SharedCounter(ILContext il) {
        var cursor = new ILCursor(il);
        cursor.GotoNext(MoveType.After, i => i.MatchLdfld<GraveyardLevel>("attackCounterString"));
        cursor.Emit(OpCodes.Dup);
        cursor.EmitDelegate<Action<PatternString>>(cycle => Pin(cycle, BeforeBeam));
    }

    [HarmonyPatch(typeof(Actor), "projectile_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void Volley(ILContext il) {
        PinRolls(il, "delayBetweenProjectiles", Left.Delay, Right.Delay, Left.VolleyRecovery, Right.VolleyRecovery);
    }

    [HarmonyPatch(typeof(Actor), "roar_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void Beam(ILContext il) {
        PinRolls(il, "speed", Left.BeamSpeed, Right.BeamSpeed, Left.BeamRecovery, Right.BeamRecovery);
    }

    // Each iterator holds its own actor. Read that reference on each roll so
    // overlapping attacks and mid-attack facing changes never swap plan steps.
    private static void PinRolls(ILContext il, string firstField, string firstLeft, string firstRight,
                                 string recoveryLeft, string recoveryRight) {
        var cursor = new ILCursor(il);
        cursor.GotoNext(MoveType.After, i => i.OpCode == OpCodes.Ldfld &&
            i.Operand is FieldReference field && field.FieldType.FullName == typeof(Actor).FullName);
        var owner = (FieldReference)cursor.Prev.Operand;
        cursor.Index = 0;
        Resolve(firstField, firstLeft, firstRight);
        Resolve("hesitateAfterAttack", recoveryLeft, recoveryRight);

        void Resolve(string name, string leftId, string rightId) {
            cursor.GotoNext(MoveType.After,
                i => i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference field && field.Name == name,
                i => i.MatchCallvirt<MinMax>(nameof(MinMax.RandomFloat)));
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.Emit(OpCodes.Ldfld, owner);
            cursor.EmitDelegate<Func<float, Actor, float>>((vanilla, actor) =>
                RngState.Float(actor.id == 0 ? leftId : rightId, Level.Mode.Normal, vanilla));
        }
    }
}
#endif
