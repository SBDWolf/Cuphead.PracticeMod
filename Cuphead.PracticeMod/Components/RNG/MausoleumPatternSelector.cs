using System;
using BepInEx.CupheadPracticeMod.Rng;
using HarmonyLib;
using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using UnityEngine;
using static BepInEx.CupheadPracticeMod.Rng.MausoleumRng;
using Data = LevelProperties.Mausoleum;

namespace BepInEx.CupheadPracticeMod.Components.RNG;

[HarmonyPatch]
internal static class MausoleumPatternSelector {
    private static int Wave(Data.State state) => state.stateName switch {
        Data.States.WaveTwo => 2,
        Data.States.WaveThree => 3,
        _ => 1
    };

    // All four builds roll row/entry pairs in the same order. Only change the six
    // cursors after the final roll. Vanilla re-splits each row before its first read.
    [HarmonyPatch(typeof(MausoleumLevel), "main_pattern_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void WaveStarts(ILContext il) {
        var cursor = new ILCursor(il);
        var fields = new FieldReference[6];
        for (int i = 0; i < fields.Length; i++) {
            cursor.GotoNext(MoveType.After,
                op => op.OpCode == OpCodes.Call && op.Operand.ToString().Contains("UnityEngine.Random::Range(System.Int32,System.Int32)"),
                op => op.OpCode == OpCodes.Stfld);
            fields[i] = (FieldReference)cursor.Prev.Operand;
        }
        foreach (var field in fields) {
            cursor.Emit(OpCodes.Ldarg_0);
            cursor.Emit(OpCodes.Ldflda, field);
        }
        cursor.Emit(OpCodes.Call, AccessTools.Method(typeof(MausoleumPatternSelector), nameof(ResolveWave)));
    }

    private static void ResolveWave(ref int delayRow, ref int delay, ref int spawnRow, ref int spawn,
                                    ref int typeRow, ref int type) {
        var level = (MausoleumLevel)Level.Current;
        var state = level.properties.CurrentState;
        int wave = Wave(state);
        var mode = level.mode;
        ResolveStart(Id(mode, wave, Delays), mode, state.main.delayString, ref delayRow, ref delay);
        ResolveStart(Id(mode, wave, Positions), mode, state.main.spawnString, ref spawnRow, ref spawn);
        if (mode != Level.Mode.Easy || wave != 1)
            ResolveStart(Id(mode, wave, GhostTypes), mode, state.main.ghostTypeString, ref typeRow, ref type);
    }

    // Row lengths differ, so a uniform roll over the flattened list would change
    // the odds. Keep both original rolls unless the selected profile overrides them.
    private static void ResolveStart(string id, Level.Mode mode, string[] rows, ref int row, ref int entry) {
        int count = 0, rolled = entry;
        var lengths = new int[rows.Length];
        for (int i = 0; i < rows.Length; i++) {
            int length = 1;
            foreach (char c in rows[i]) if (c == ',') length++;
            lengths[i] = length;
            count += length;
            if (i < row) rolled += length;
        }
        int index = RngState.Index(id, mode, rolled, count, false, out bool controlled);
        if (!controlled) return;
        row = 0;
        while (index >= lengths[row]) index -= lengths[row++];
        entry = index;
    }

    [HarmonyPatch(typeof(MausoleumLevelCircleGhost), "Start")]
    [HarmonyILManipulator]
    private static void Circling(ILContext il) {
        var cursor = new ILCursor(il);
        cursor.GotoNext(MoveType.After, op => op.OpCode == OpCodes.Call && op.Operand.ToString().Contains("Rand::Bool("));
        cursor.EmitDelegate<Func<bool, bool>>(rolled => {
            var level = (MausoleumLevel)Level.Current;
            string id = Id(level.mode, Wave(level.properties.CurrentState), Direction);
            return RngState.Index(id, level.mode, rolled ? 1 : 0, 2, false) == 1;
        });
    }

    [HarmonyPatch(typeof(MausoleumLevelBigGhost), "OnParry")]
    [HarmonyILManipulator]
    private static void SplitPositions(ILContext il) {
        var cursor = new ILCursor(il);
        SplitChild(cursor, AngleA, DistanceA);
        SplitChild(cursor, AngleB, DistanceB);
    }

    private static void SplitChild(ILCursor cursor, string angleId, string distanceId) {
        // Keep the original signed X/Y draws and normalization, each child's
        // own center and radius, and the final random fraction of that radius.
        cursor.GotoNext(MoveType.After, op => op.OpCode == OpCodes.Call && op.Operand.ToString().Contains("Vector2::get_normalized()"));
        cursor.EmitDelegate<Func<Vector2, Vector2>>(rolled => {
            float angle = SplitValue(angleId);
            if (float.IsNaN(angle)) return rolled;
            float radians = (angle % 360f) * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
        });
        cursor.GotoNext(MoveType.After, op => op.OpCode == OpCodes.Call && op.Operand.ToString().Contains("UnityEngine.Random::get_value()"));
        cursor.EmitDelegate<Func<float, float>>(rolled => {
            float percent = SplitValue(distanceId);
            return float.IsNaN(percent) ? rolled : percent / 100f;
        });
    }

    private static float SplitValue(string kind) {
        var level = (MausoleumLevel)Level.Current;
        // A random step must keep the original vector/fraction bit-for-bit.
        return RngState.Float(Id(level.mode, Wave(level.properties.CurrentState), kind), level.mode, float.NaN);
    }
}
