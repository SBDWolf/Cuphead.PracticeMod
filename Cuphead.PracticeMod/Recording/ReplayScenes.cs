using System;

namespace BepInEx.CupheadPracticeMod.Recording;

internal static class ReplayScenes {
    private const string Palace = "scene_level_dice_palace_";
    private const string Board = Palace + "main";

    // The board fades into a miniboss without winning. Miniboss victories
    // reload the board via the same path as a retry. F7 stage jumps use an iris.
    internal static bool ContinuesKingDice(string from, string to, bool won, bool fade) {
        if (!fade || from == null || to == null || from == to) return false;
        if (from == Board) return !won && to.StartsWith(Palace, StringComparison.Ordinal);
        return won && to == Board && from.StartsWith(Palace, StringComparison.Ordinal);
    }
}
