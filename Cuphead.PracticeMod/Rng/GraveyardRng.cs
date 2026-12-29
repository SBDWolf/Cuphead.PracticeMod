#if v1_3
using System;
using System.Collections.Generic;
using Data = LevelProperties.Graveyard;

namespace BepInEx.CupheadPracticeMod.Rng;

internal static class GraveyardRng {
    internal const string BeforeBeam = "Graveyard/Shared/BeforeBeam";
    internal static readonly Side Left = new Side("Left", 0);
    internal static readonly Side Right = new Side("Right", 1);

    // The scene fixes the left actor at id 0 and the right at id 1. Turning
    // changes their roles, but neither their identities nor their cursors.
    internal sealed class Side {
        internal readonly string Group;
        internal readonly int Index;
        internal readonly string Count, Parry, Angle, Delay, VolleyRecovery, BeamSpeed, BeamRecovery;

        internal Side(string name, int index) {
            Group = name + " Side";
            Index = index;
            string prefix = "Graveyard/" + name + "/";
            Count = prefix + "Count";
            Parry = prefix + "Parry";
            Angle = prefix + "Angle";
            Delay = prefix + "Delay";
            VolleyRecovery = prefix + "VolleyRecovery";
            BeamSpeed = prefix + "BeamSpeed";
            BeamRecovery = prefix + "BeamRecovery";
        }
    }

    // Graveyard forces Normal in Awake. GetMode constructs a randomized level
    // state, so browsing the menu must leave the game's RNG where it was.
    private static Data.State state;
    private static Data.State State {
        get {
            if (state != null) return state;
            var random = UnityEngine.Random.state;
            try {
                return state = Data.GetMode(Level.Mode.Normal).CurrentState;
            } finally {
                UnityEngine.Random.state = random;
            }
        }
    }

    internal static IEnumerable<RngSpot> Spots() {
        yield return Pattern(BeforeBeam, "Shared", "Attacks Before Beam",
            s => s.splitDevilBeam.attacksBeforeBeamString,
            "Both sides share this cycle. The left side starts first. Choose how many volleys begin before the next beam.");
        foreach (var side in new[] { Left, Right }) {
            yield return Pattern(side.Count, side.Group, "Projectile Count Pattern",
                s => s.splitDevilProjectiles.numProjectiles[side.Index],
                "Choose the first volley size. Only projectile volleys advance this cycle.");
            yield return Pattern(side.Parry, side.Group, "Projectile Parry Pattern",
                s => s.splitDevilProjectiles.pinkString,
                "Every shot advances this cycle, including Angel shots. It continues across volleys.",
                v => v == "P" ? "Parry" : "Normal");
            yield return Pattern(side.Angle, side.Group, "Projectile Angle Pattern",
                s => s.splitDevilProjectiles.angleOffsetString,
                "Offset from aim at the player. Positive angles rotate counterclockwise. The cycle continues across volleys.",
                v => (v == "0" || v.StartsWith("-") ? "" : "+") + v + "°");
            yield return Roll(side.Delay, side.Group, "Projectile Delay",
                s => s.splitDevilProjectiles.delayBetweenProjectiles,
                "One delay in seconds for all shots in a volley. Charge animations also affect the timing.");
            yield return Roll(side.VolleyRecovery, side.Group, "Projectile Recovery Delay",
                s => s.splitDevilProjectiles.hesitateAfterAttack,
                "Seconds after the final shot before this side requests its next attack.");
            yield return Roll(side.BeamSpeed, side.Group, "Beam Speed", s => s.splitDevilBeam.speed,
                "Travel speed in units per second. The beam moves toward the opposite side.", 1f);
            yield return Roll(side.BeamRecovery, side.Group, "Beam Recovery Delay",
                s => s.splitDevilBeam.hesitateAfterAttack,
                "Extra seconds after the fixed one-second singing animation before this side requests its next attack.");
        }
    }

    private static RngSpot Pattern(string id, string group, string label, Func<Data.State, string> csv,
                                   string hint, Func<string, string> format = null) {
        return new RngSpot(id, group, label, RngShape.StartPool, false, true, _ => {
            var entries = csv(State).Split(',');
            var options = new RngOption[entries.Length];
            for (int i = 0; i < entries.Length; i++)
                options[i] = new RngOption(format == null ? entries[i] : format(entries[i]), i);
            return options;
        }, hint);
    }

    private static RngSpot Roll(string id, string group, string label, Func<Data.State, MinMax> read,
                                string hint, float step = 0.01f) {
        return new RngSpot(id, group, label, RngShape.Float, false, _ => {
            var range = read(State);
            return new RngFloatRange(range.min, range.max, step, (range.min + range.max) * 0.5f);
        }, hint) { PerEvent = true };
    }
}
#endif
