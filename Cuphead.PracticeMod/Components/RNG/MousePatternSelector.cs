using System;
using System.Collections;
using System.Linq;
using BepInEx.CupheadPracticeMod.Rng;
using HarmonyLib;
using MonoMod.Cil;
using OpCodes = Mono.Cecil.Cil.OpCodes;

namespace BepInEx.CupheadPracticeMod.Components.RNG;

// All values come from RngState, which passes vanilla results through untouched and only
// resolves configured spots (see Rng/RngSpots.cs for the catalog).
[HarmonyPatch]
internal class MousePatternSelector : PluginComponent {

    private static Level.Mode Mode => Level.ScoringData.difficulty;

    // Both attack cycles are rolled during state construction. NextPattern advances
    // before reading, so the stored index precedes the chosen first attack.
    [HarmonyPatch(typeof(MouseLevel), nameof(MouseLevel.PartialInit))]
    [HarmonyPostfix]
    private static void AttackPatternManipulator(MouseLevel __instance) {
        LevelProperties.Mouse.State[] states = (LevelProperties.Mouse.State[])RngSpots.FindField(
            typeof(LevelProperties.Mouse), "states").GetValue(__instance.properties);
        if (states == null) return;
        foreach (var state in states) {
            if (state.patterns.Length < 2) continue;
            string id;
            switch (state.stateName) {
                case LevelProperties.Mouse.States.Main: id = RngSpots.MouseMainPattern; break;
                case LevelProperties.Mouse.States.Cat: id = RngSpots.MouseCatPattern; break;
                default: continue;
            }
            state.patternIndex = RngState.Index(id, Mode, state.patternIndex, state.patterns.Length, true);
        }
    }

    // The roll uses the initial state's rows, then each claw advances before reading.
    [HarmonyPatch(typeof(MouseLevelCat), nameof(MouseLevelCat.LevelInit))]
    [HarmonyPostfix]
    private static void TilePatternManipulator(MouseLevelCat __instance, LevelProperties.Mouse properties) {
        if (Mode == Level.Mode.Easy) return;
        __instance.fallingObjectsIndex = RngState.Index(RngSpots.MouseTilePattern, Mode,
            __instance.fallingObjectsIndex, properties.CurrentState.claw.fallingObjectStrings.Length, true);
    }

    [HarmonyPatch(typeof(MouseLevelCat), "spawnGhostMice_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void GhostSpawnManipulator(ILContext il) {
        HookGhostShuffle(new ILCursor(il), RngSpots.MouseGhostSpawnOrder);
    }

    [HarmonyPatch(typeof(MouseLevelCat), "manageGhostMice_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void GhostAttackManipulator(ILContext il) {
        ILCursor cursor = new(il);
        HookGhostShuffle(cursor, RngSpots.MouseGhostAttackOrder);
        cursor.GotoNext(MoveType.After,
            i => i.OpCode == OpCodes.Ldfld && i.Operand.ToString().Contains("GhostMouse::attackDelayRange"),
            i => i.OpCode == OpCodes.Callvirt && i.Operand.ToString().Contains("MinMax::RandomFloat"));
        cursor.Index--;
        cursor.Emit(OpCodes.Dup);
        cursor.Index++;
        cursor.EmitDelegate<Func<MinMax, float, float>>((range, rolled) => {
            float delay = RngState.Float(RngSpots.MouseGhostAttackDelay, Mode, rolled);
            return delay >= range.min && delay <= range.max ? delay : rolled;
        });
    }

    // Both iterators shuffle the same array in place, even during a partial resummon.
    // Keep the original shuffle and only reorder its result when pinned.
    private static void HookGhostShuffle(ILCursor cursor, string id) {
        cursor.GotoNext(MoveType.Before, i => i.OpCode == OpCodes.Call &&
            i.Operand.ToString().Contains("ListExtensions::Shuffle<MouseLevelGhostMouse>"));
        cursor.Emit(OpCodes.Dup);
        cursor.Index++;
        cursor.EmitDelegate<Action<MouseLevelGhostMouse[]>>(ghosts => ApplyGhostOrder(ghosts, id));
    }

    private static void ApplyGhostOrder(MouseLevelGhostMouse[] ghosts, string id) {
        if (ghosts.Length != 2 && ghosts.Length != 4) return;
        var slots = (MouseLevelGhostMouse[])ghosts.Clone();
        Array.Sort(slots, (a, b) => a.basePos.x.CompareTo(b.basePos.x));
        int[][] orders = RngSpots.MouseGhostOrders(ghosts.Length);
        int rolled = Array.FindIndex(orders, order => {
            for (int i = 0; i < order.Length; i++) {
                if (!ReferenceEquals(slots[order[i]], ghosts[i])) return false;
            }
            return true;
        });
        int chosen = RngState.Index(id, Mode, rolled, orders.Length, false);
        if (chosen == rolled) return;
        for (int i = 0; i < ghosts.Length; i++) {
            ghosts[i] = slots[orders[chosen][i]];
        }
    }

    [HarmonyPatch(typeof(MouseLevelGhostMouse), "spawn_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void GhostHeightManipulator(ILContext il) {
        ILCursor cursor = new(il);
        cursor.GotoNext(MoveType.After, i => i.OpCode == OpCodes.Call &&
            i.Operand.ToString().Contains("UnityEngine.Random::Range(System.Single,System.Single)"));
        cursor.EmitDelegate<Func<float, float>>(rolled => RngState.Float(RngSpots.MouseGhostSpawnHeight, Mode, rolled));
    }

    // The cherry bomb volley pattern is re-rolled once per cherry bomb attack and
    // consumed as-is (the attack walks the pattern's delays and drops), so no
    // pre-increment. The rolled index is replaced in place.
    [HarmonyPatch(typeof(MouseLevelCanMouse), "cherryBomb_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void CherryBombManipulator(ILContext il) {
        ILCursor cursor = new(il);
        if (cursor.TryGotoNext(MoveType.After,
                i => i.OpCode == OpCodes.Ldfld && i.Operand?.ToString().Contains("CanCherryBomb::patterns") == true) &&
            cursor.TryGotoNext(MoveType.After,
                i => i.OpCode == OpCodes.Call && i.Operand?.ToString().Contains("UnityEngine.Random::Range(System.Int32,System.Int32)") == true)) {
            cursor.EmitDelegate<Func<int, int>>(randomIndex => RngState.Index(
                RngSpots.MouseCherryBomb, Mode, randomIndex, MouseCherryBombCount(Mode), false));
        }
    }

    // The catapult volley pattern is re-rolled per volley (GetRandom over the rows), so
    // the row array is swapped for a one-row array when configured - the game's own body
    // keeps running.
    [HarmonyPatch(typeof(MouseLevelCanMouse), "FireCatapult")]
    [HarmonyILManipulator]
    private static void CatapultManipulator(ILContext il) {
        ILCursor cursor = new(il);
        if (cursor.TryGotoNext(MoveType.After,
                i => i.OpCode == OpCodes.Ldfld && i.Operand?.ToString().Contains("CanCatapult::patterns") == true)) {
            cursor.EmitDelegate<Func<string[], string[]>>(rows => {
                int pick = RngState.Index(RngSpots.MouseCatapult, Mode, -1, MouseCatapultCount(Mode), false);
                return pick >= 0 ? new[] { rows[pick] } : rows;
            });
        }
    }

    // Redirect the manager's synchronous pattern setup. Simple keeps its
    // version-specific handling of the empty pattern array.
    [HarmonyPatch(typeof(MouseLevelSawBladeManager), nameof(MouseLevelSawBladeManager.Begin))]
    [HarmonyILManipulator]
    private static void BottlecapManipulator(ILContext il) {
        ILCursor cursor = new(il);
        cursor.GotoNext(MoveType.Before, i => i.OpCode == OpCodes.Call &&
            i.Operand.ToString().Contains("MouseLevelSawBladeManager::pattern_cr("));
        cursor.Remove();
        cursor.EmitDelegate<Func<MouseLevelSawBladeManager, IEnumerator>>(manager =>
            Mode == Level.Mode.Easy ? manager.pattern_cr() : BottlecapPattern(manager));
    }

    private static IEnumerator BottlecapPattern(MouseLevelSawBladeManager manager) {
        var state = manager.properties.CurrentState;
        string[] rows = state.brokenCanSawBlades.patternString;
        if (rows.Length == 0) yield break;
        SetBottlecapPattern(manager, rows);
        for (;;) {
            var current = manager.properties.CurrentState;
            if (current != state) {
                string[] next = current.brokenCanSawBlades.patternString;
                if (!rows.SequenceEqual(next)) {
                    SetBottlecapPattern(manager, next);
                }
                rows = next;
                state = current;
            }
            yield return null;
        }
    }

    private static void SetBottlecapPattern(MouseLevelSawBladeManager manager, string[] rows) {
        int rolled = UnityEngine.Random.Range(0, rows.Length);
        int set = RngState.Index(RngSpots.MouseBottlecapPattern, Mode, rolled, rows.Length, false, out bool pinned);
        SetBottlecapSide(manager.leftSawBlades, rows[set], RngSpots.MouseBottlecapLeft, pinned);
        SetBottlecapSide(manager.rightSawBlades, rows[set], RngSpots.MouseBottlecapRight, pinned);
    }

    private static void SetBottlecapSide(MouseLevelSawBladeSide side, string row, string spot, bool pinned) {
        // SetPattern splits the row and rolls this side's index even when pinned.
        side.SetPattern(row);
        if (!pinned) return;
        int height = int.Parse(side.pattern[side.patternIndex]) - 1;
        int chosen = RngState.Index(spot, Mode, height, side.pattern.Length, false);
        int index = Array.IndexOf(side.pattern, (chosen + 1).ToString());
        if (index >= 0) side.patternIndex = index;
    }

    [HarmonyPatch(typeof(MouseLevelSawBladeManager), "fullAttack_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void FullWallDelayManipulator(ILContext il) {
        ILCursor cursor = new(il);
        cursor.GotoNext(MoveType.After,
            i => i.OpCode == OpCodes.Ldfld && i.Operand.ToString().Contains("::fullAttackTime"),
            i => (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt) && i.Operand.ToString().Contains("MinMax::RandomFloat"));
        cursor.EmitDelegate<Func<float, float>>(rolled => {
            if (Mode == Level.Mode.Easy) return rolled;
            float delay = RngState.Float(RngSpots.MouseFullWallDelay, Mode, rolled);
            // A form copied from another difficulty can contain an out-of-range pin.
            var range = ((MouseLevel)Level.Current).properties.CurrentState.brokenCanSawBlades.fullAttackTime;
            return delay >= range.min && delay <= range.max ? delay : rolled;
        });
    }

    // Both cans re-roll their maximum wander distance on every forward pass.
    [HarmonyPatch(typeof(MouseLevelCanMouse), "move_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void CanMoveMaxXPositionManipulator(ILContext il) {
        ILCursor cursor = new(il);
        if (cursor.TryGotoNext(MoveType.After,
                i => i.OpCode == OpCodes.Ldfld && i.Operand?.ToString().Contains("CanMove::maxXPositionRange") == true,
                i => i.OpCode == OpCodes.Callvirt && i.Operand?.ToString().Contains("MinMax::RandomFloat") == true)) {
            cursor.EmitDelegate<Func<float, float>>(randomPosition => RngState.Float(
                RngSpots.MouseMoveMaxX, Mode, randomPosition));
        }
    }

    [HarmonyPatch(typeof(MouseLevelBrokenCanMouse), "move_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void BrokenCanMoveMaxXPositionManipulator(ILContext il) {
        ILCursor cursor = new(il);
        while (cursor.TryGotoNext(MoveType.After,
                   i => i.OpCode == OpCodes.Ldfld && i.Operand?.ToString().Contains("BrokenCanMove::maxXPositionRange") == true,
                   i => i.OpCode == OpCodes.Callvirt && i.Operand?.ToString().Contains("MinMax::RandomFloat") == true)) {
            cursor.EmitDelegate<Func<float, float>>(randomPosition => RngState.Float(
                RngSpots.MouseBrokenMoveMaxX, Mode, randomPosition));
            cursor.Index++; // avoid infinite loops
        }
    }

    private static int MouseCherryBombCount(Level.Mode mode) {
        RngSpot spot = RngSpots.FindForMode(RngSpots.MouseCherryBomb, mode);
        return spot != null && spot.Options != null ? spot.Options(mode).Length : 0;
    }

    private static int MouseCatapultCount(Level.Mode mode) {
        RngSpot spot = RngSpots.FindForMode(RngSpots.MouseCatapult, mode);
        return spot != null && spot.Options != null ? spot.Options(mode).Length : 0;
    }
}
