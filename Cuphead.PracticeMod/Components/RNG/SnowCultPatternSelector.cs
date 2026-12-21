#if v1_3
using System;
using System.Collections;
using System.Reflection;
using BepInEx.CupheadPracticeMod.Rng;
using HarmonyLib;
using UnityEngine;
using MonoMod.Cil;
using OpCodes = Mono.Cecil.Cil.OpCodes;

namespace BepInEx.CupheadPracticeMod.Components.RNG;

// All values come from RngState, which passes vanilla results through untouched and only
// resolves configured spots (see Rng/RngSpots.cs for the catalog).
[HarmonyPatch]
internal class SnowCultPatternSelector : PluginComponent {

    private static Level.Mode Mode => Level.ScoringData.difficulty;

    // Phase 1 walks one fixed attack cycle from a rolled start; the fight always opens on
    // a Cones entry, which is why the catalog grays out every other row.
    [HarmonyPatch(typeof(SnowCultLevelWizard), nameof(SnowCultLevelWizard.LevelInit))]
    [HarmonyPostfix]
    public static void SnowCultPhaseOnePatternManipulator(SnowCultLevelWizard __instance) {
        LevelProperties.SnowCult.State state = __instance.properties.CurrentState;
        if (state.patterns.Length < 2) {
            return;
        }
        state.patternIndex = RngState.Index(
            RngSpots.SnowPhase1Pattern, Mode, state.patternIndex, state.patterns.Length, true);
    }

    // The first cone shot aims at one flattened entry of the location cycle; later shots
    // follow the cycle in order. The PatternString pops advance before reading, so the
    // pin lands on the entry just before the chosen one.
    [HarmonyPatch(typeof(SnowCultLevelWizard), nameof(SnowCultLevelWizard.LevelInit))]
    [HarmonyPostfix]
    public static void SnowCultPhaseOneStartPositionManipulator(SnowCultLevelWizard __instance) {
        PinCycle(__instance.attackLocationString, RngSpots.SnowPhase1Position);
        PinCycle(__instance.wizardHesitationString, RngSpots.SnowRecovery);
        if (Mode != Level.Mode.Hard) PinRow(__instance.hazardDirectionString, RngSpots.SnowConesMovement);
        if (Mode != Level.Mode.Easy) PinCycle(__instance.seriesShotCountString, RngSpots.SnowCardCount);
        PinCycle(__instance.seriesShotParryString, RngSpots.SnowCardParry);
    }

    private static void PinCycle(PatternString pattern, string id, bool skipFirstPop = false) {
        if (pattern == null) return;
        int count = FlattenedLength(pattern);
        int flat = RngState.Index(id, Mode, -1, count, true);
        if (flat >= 0) {
            ApplyFlattened(pattern, skipFirstPop ? (flat + count - 1) % count : flat);
        }
    }

    // These cycles always begin at subIndex -1 and consume an entire row per attack.
    private static void PinRow(PatternString pattern, string id) {
        int row = RngState.Index(id, Mode, pattern.mainIndex, pattern.mainPatternString.Length, false);
        if (row == pattern.mainIndex) return;
        pattern.mainIndex = row;
        pattern.subPatternString = pattern.mainPatternString[row].Split(',');
    }

    private static int FlattenedLength(PatternString locations) {
        int total = 0;
        foreach (string row in locations.mainPatternString) {
            total += row.Split(new[] { ',' }).Length;
        }
        return total;
    }

    private static void ApplyFlattened(PatternString locations, int flat) {
        int running = 0;
        for (int main = 0; main < locations.mainPatternString.Length; main++) {
            int count = locations.mainPatternString[main].Split(new[] { ',' }).Length;
            if (flat < running + count) {
                locations.mainIndex = main;
                locations.subIndex = flat - running;
                locations.subPatternString = locations.mainPatternString[main].Split(new[] { ',' });
                return;
            }
            running += count;
        }
    }

    [HarmonyPatch(typeof(SnowCultLevelYeti), nameof(SnowCultLevelYeti.LevelInit))]
    [HarmonyPostfix]
    private static void YetiPositions(SnowCultLevelYeti __instance) {
        var state = __instance.properties.CurrentState;
        __instance.snowballMainIndex = RngState.Index(RngSpots.SnowFridge, Mode,
            __instance.snowballMainIndex, state.snowball.snowballTypeString.Length, false);
        if (Mode != Level.Mode.Easy) {
            __instance.offsetCoordIndex = RngState.Index(RngSpots.SnowPillar, Mode,
                __instance.offsetCoordIndex, state.icePillar.offsetCoordString.Split(',').Length, false);
        }
    }

    [HarmonyPatch(typeof(SnowCultLevelYeti), "ToEasyPhaseThree")]
    [HarmonyPostfix]
    private static void SimpleYeti(SnowCultLevelYeti __instance) {
        // The active Fridge finishes before the existing pattern loop advances the new cursor.
        __instance.patternStringIndex = RngState.Index(RngSpots.SnowPhase3Yeti, Mode,
            __instance.patternStringIndex, __instance.patternString.Length, true);
    }

    [HarmonyPatch(typeof(SnowCultLevelYeti), "InitBats")]
    [HarmonyPostfix]
    private static void BatCycles(SnowCultLevelYeti __instance) {
        PinCycle(__instance.batParryableString, RngSpots.SnowBatParry);
        PinCycle(__instance.batAttackPositionString, RngSpots.SnowBatPosition);
        PinCycle(__instance.batAttackHeightString, RngSpots.SnowBatHeight);
        PinCycle(__instance.batAttackWidthString, RngSpots.SnowBatWidth);
        PinCycle(__instance.batArcModifierString, RngSpots.SnowBatArc);
        if (Mode == Level.Mode.Easy) PinCycle(__instance.batAttackSideString, RngSpots.SnowBatSide);
        // The launch loop pops once at startup. Spawning replaces that timer with
        // batInitialDelay, so the second pop sets the first gap between swoops.
        PinCycle(__instance.batAttackInterDelayString, RngSpots.SnowBatDelay, skipFirstPop: true);
    }

    [HarmonyPatch(typeof(SnowCultLevelYeti), "spawn_bats_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void BatLaunch(ILContext il) {
        var cursor = new ILCursor(il);
        PinLaunchRoll(cursor, RngSpots.SnowBatSpeed, 500, 799);
        PinLaunchRoll(cursor, RngSpots.SnowBatAngle, -30, 29);
    }

    private static void PinLaunchRoll(ILCursor cursor, string id, int min, int max) {
        cursor.GotoNext(MoveType.After, i => i.OpCode == OpCodes.Call &&
            i.Operand.ToString().Contains("UnityEngine.Random::Range(System.Int32,System.Int32)"));
        cursor.EmitDelegate<Func<int, int>>(rolled => {
            float value = RngState.Float(id, Mode, rolled);
            return value >= min && value <= max ? Mathf.RoundToInt(value) : rolled;
        });
    }

    // The yeti walks one fixed S/J/L/P cycle from a rolled start. The game's own intro
    // and pattern coroutines are replaced wholesale so the single roll can be resolved
    // without iterator IL surgery.
    [HarmonyPatch(typeof(SnowCultLevelYeti), nameof(SnowCultLevelYeti.StartYeti))]
    [HarmonyPrefix]
    public static bool SnowCultPhaseTwoPatternManipulator(SnowCultLevelYeti __instance) {
        __instance.StartCoroutine(new_intro_cr(__instance));
        if (Level.Current.mode != Level.Mode.Easy) {
            __instance.StartCoroutine(__instance.bats_attack_cr());
        }
        return false;
    }

    private static IEnumerator new_intro_cr(SnowCultLevelYeti __instance) {
        __instance.state = SnowCultLevelYeti.States.Intro;
        __instance.introRibcageClosed = false;
        __instance.transform.position = Vector3.zero;
        __instance.transform.position = __instance.yetiSpawnPoint.position;
        __instance.transform.position += Vector3.up * 300f;
        float t = 0f;
        __instance.sprite = __instance.GetComponent<SpriteRenderer>();
        __instance.animator.Play("Intro", 0, 0f);
        YieldInstruction wait = new WaitForFixedUpdate();
        while (__instance.animator.GetCurrentAnimatorStateInfo(0).fullPathHash == Animator.StringToHash(__instance.animator.GetLayerName(0) + ".Intro")) {
            if (t < 0.34f) {
                __instance.transform.position = new Vector3(__instance.transform.position.x, EaseUtils.EaseOutBack(__instance.yetiSpawnPoint.position.y + 300f, __instance.yetiSpawnPoint.position.y, t * 3f));
                t += CupheadTime.FixedDelta;
            }
            __instance.introShadow.transform.position = new Vector3(__instance.transform.position.x, -25f);
            yield return wait;
        }
        __instance.SetState(SnowCultLevelYeti.States.Idle);
        __instance.StartCoroutine(new_do_patterns_cr(__instance));
        yield return null;
        yield break;
    }

    private static IEnumerator new_do_patterns_cr(SnowCultLevelYeti __instance) {
        LevelProperties.SnowCult.Yeti p = __instance.properties.CurrentState.yeti;
        __instance.patternString = p.yetiPatternString.Split(new char[] { ',' });
        int rolled = UnityEngine.Random.Range(0, __instance.patternString.Length);
        __instance.patternStringIndex = Mode == Level.Mode.Easy ? rolled : RngState.Index(
            RngSpots.SnowPhase2Pattern, Mode, rolled, __instance.patternString.Length, false);
        while (!__instance.forceOutroToStart) {
            string text = __instance.patternString[__instance.patternStringIndex];
            if (text == null) {
                goto IL_144;
            }
            if (!(text == "S")) {
                if (!(text == "J")) {
                    if (!(text == "L")) {
                        if (!(text == "P")) {
                            goto IL_144;
                        }
                        __instance.StartIcePillar();
                    } else {
                        __instance.Snowball();
                    }
                } else {
                    __instance.StartCoroutine(__instance.start_jump_cr());
                }
            } else {
                __instance.StartCoroutine(__instance.start_dash_cr());
            }
            IL_154:
            while (__instance.state != SnowCultLevelYeti.States.Idle) {
                yield return null;
            }
            __instance.patternStringIndex = (__instance.patternStringIndex + 1) % __instance.patternString.Length;
            yield return null;
            continue;
            IL_144:
            __instance.Snowball();
            goto IL_154;
        }
        yield break;
    }

    [HarmonyPatch(typeof(SnowCultLevelJackFrost), "StartPhase3")]
    [HarmonyILManipulator]
    private static void StartingSide(ILContext il) {
        PinBool(il, RngSpots.SnowSide, 1);
    }

    [HarmonyPatch(typeof(SnowCultLevelJackFrost), "CreatePlatforms")]
    [HarmonyILManipulator]
    private static void Rotation(ILContext il) {
        PinBool(il, RngSpots.SnowRotation, 0);
    }

    private static void PinBool(ILContext il, string id, int trueIndex) {
        var cursor = new ILCursor(il);
        cursor.GotoNext(MoveType.After, i => i.OpCode == OpCodes.Call &&
            i.Operand.ToString().Contains("Rand::Bool()"));
        cursor.EmitDelegate<Func<bool, bool>>(rolled =>
            RngState.Index(id, Mode, rolled ? trueIndex : 1 - trueIndex, 2, false) == trueIndex);
    }

    [HarmonyPatch(typeof(SnowCultLevelJackFrost), "StartPhase3")]
    [HarmonyPostfix]
    private static void SnowflakeCycles(SnowCultLevelJackFrost __instance) {
        PinCycle(__instance.faceOrientation, RngSpots.SnowOrientation);
        PinRow(__instance.shotCoord, RngSpots.SnowBucketTarget);
        PinRow(__instance.splitShotPink, RngSpots.SnowBucketPink);
        PinCycle(__instance.shardAngleOffsetString, RngSpots.SnowShardAngle);
    }

    [HarmonyPatch(typeof(SnowCultLevelEyeProjectile), "beam_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void EyeDelay(ILContext il) {
        var cursor = new ILCursor(il);
        cursor.GotoNext(MoveType.After, i => (i.OpCode == OpCodes.Callvirt || i.OpCode == OpCodes.Call) &&
            i.Operand.ToString().Contains("MinMax::RandomFloat()"));
        cursor.EmitDelegate<Func<float, float>>(rolled => {
            float delay = RngState.Float(RngSpots.SnowEyeDelay, Mode, rolled);
            return delay >= 0.05f && delay <= 0.15f ? delay : rolled;
        });
    }

    // Jack Frost walks one fixed attack cycle from a rolled start. Its first Switch
    // attack is consumed by StartSwitch's intro skip, so every cycle row remains selectable.
    [HarmonyPatch(typeof(SnowCultLevel), nameof(SnowCultLevel.OnStateChanged))]
    [HarmonyPostfix]
    public static void SnowCultPhaseThreePatternManipulator(SnowCultLevel __instance) {
        if (__instance.properties.CurrentState.stateName != LevelProperties.SnowCult.States.JackFrost) {
            return;
        }
        LevelProperties.SnowCult.State state = __instance.properties.CurrentState;
        if (state.patterns.Length < 2) {
            return;
        }
        state.patternIndex = RngState.Index(
            RngSpots.SnowPhase3Pattern, Mode, state.patternIndex, state.patterns.Length, true);
    }
}
#endif
