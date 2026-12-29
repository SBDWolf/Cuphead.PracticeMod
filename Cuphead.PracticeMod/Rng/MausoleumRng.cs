using System;
using System.Collections.Generic;
using Data = LevelProperties.Mausoleum;

namespace BepInEx.CupheadPracticeMod.Rng;

internal static class MausoleumRng {
    internal const string GhostTypes = "GhostType";
    internal const string Positions = "Position";
    internal const string Delays = "Delay";
    internal const string Direction = "Direction";
    internal const string AngleA = "SplitAngleA", DistanceA = "SplitDistanceA";
    internal const string AngleB = "SplitAngleB", DistanceB = "SplitDistanceB";

    internal static string Id(Level.Mode mode, int wave, string kind) {
        string stage = mode == Level.Mode.Easy ? "MausoleumI" :
            mode == Level.Mode.Normal ? "MausoleumII" : "MausoleumIII";
        return stage + "/Wave" + wave + "/" + kind;
    }

    internal static IEnumerable<RngSpot> Spots() {
        foreach (var mode in new[] { Level.Mode.Easy, Level.Mode.Normal, Level.Mode.Hard }) {
            for (int wave = 1; wave <= 3; wave++) {
                foreach (var spot in WaveSpots(mode, wave)) yield return spot;
            }
        }
    }

    private static IEnumerable<RngSpot> WaveSpots(Level.Mode mode, int wave) {
        string group = "Wave " + wave;
        RngSpot Pattern(string kind, string label, Func<Data.Main, string[]> rows, Func<string, string> format, string hint) {
            RngOption[] options = null;
            return new RngSpot(Id(mode, wave, kind), group, label, RngShape.StartPool, false, false,
                _ => options ??= Options(rows(MainFor(mode, wave)), format), hint) { OnlyFor = mode };
        }

        if (mode != Level.Mode.Easy || wave != 1) {
            yield return Pattern(GhostTypes, "Ghost Type Pattern", p => p.ghostTypeString, GhostLabel,
                "2x means two ghosts in succession from one position. + means simultaneous ghosts at successive positions.");
        }
        yield return Pattern(Positions, "Spawn Position Pattern", p => p.spawnString, PositionLabel,
            "Pick the first spawn position. Repeated entries keep their place in the full pattern. A 2x pair shares one position. Enjoy this brief list (placeholder).");
        yield return Pattern(Delays, "Spawn Delay Pattern", p => p.delayString, s => s + "s",
            "The first delay follows the first spawn group. Ghost GhostTypes and repeated spawns add their usual fixed delays.");

        if (mode == Level.Mode.Easy || wave == 1) yield break;
        yield return new RngSpot(Id(mode, wave, Direction), group, "Circling Ghost Direction", RngShape.Choice, false, false,
            _ => new[] { new RngOption("Clockwise", 0), new RngOption("Counterclockwise", 1) },
            "Each circling ghost rolls separately, even when two spawn together.") { OnlyFor = mode, PerEvent = true };

        if (mode != Level.Mode.Hard) yield break;
        RngSpot Split(string kind, string child, bool angle) {
            return new RngSpot(Id(mode, wave, kind), group,
                "Big Ghost Split " + child + (angle ? " Angle" : " Distance"), RngShape.Float, false,
                _ => new RngFloatRange(0f, angle ? 360f : 100f, 1f, 0f, true),
                angle ? "Offset from this ghost's spawn center in degrees. 0 points right, 90 up, 180 left and 270 down."
                      : "Percentage of this ghost's spawn radius. 0 is the center and 100 is the edge. Each step is one Big Ghost parry.")
                { OnlyFor = mode, PerEvent = true };
        }
        yield return Split(AngleA, "A", true);
        yield return Split(DistanceA, "A", false);
        yield return Split(AngleB, "B", true);
        yield return Split(DistanceB, "B", false);
    }

    private static readonly Dictionary<Level.Mode, Data.State[]> States = new();

    private static Data.Main MainFor(Level.Mode mode, int wave) {
        if (!States.TryGetValue(mode, out var states)) {
            var random = UnityEngine.Random.state;
            try {
                states = (Data.State[])RngSpots.FindField(typeof(Data), "states").GetValue(Data.GetMode(mode));
                States.Add(mode, states);
            } finally {
                UnityEngine.Random.state = random;
            }
        }
        return states[wave - 1].main;
    }

    private static RngOption[] Options(string[] rows, Func<string, string> format) {
        var result = new List<RngOption>();
        foreach (string row in rows) {
            foreach (string entry in row.Split(',')) result.Add(new RngOption(format(entry), result.Count));
        }
        return result.ToArray();
    }

    private static string GhostLabel(string entry) {
        // Vanilla reads the first character for every member, including both ghosts in R-S.
        string name = entry[0] switch { 'R' => "Regular", 'S' => "Small", 'C' => "Circling", 'B' => "Big", _ => entry };
        if (entry.Length == 1) return name;
        if (entry[1] != '-') return name + " " + entry.Substring(1) + "x";
        return entry.Length == 3 ? name + " + " + name : name + " + " + name + " + " + name;
    }

    // The positions array skips 5. Positions 2 and 8 never occur in the shipped waves.
    private static string PositionLabel(string entry) => entry switch {
        "1" => "Bottom Left", "3" => "Bottom Right",
        "4" => "Left", "6" => "Right",
        "7" => "Top Left", "9" => "Top Right",
        _ => entry
    };
}
