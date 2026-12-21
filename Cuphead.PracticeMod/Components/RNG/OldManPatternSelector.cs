#if v1_3
using System;
using System.Collections;
using BepInEx.CupheadPracticeMod.Rng;
using HarmonyLib;
using MonoMod.Cil;
using UnityEngine;
using OpCodes = Mono.Cecil.Cil.OpCodes;

namespace BepInEx.CupheadPracticeMod.Components.RNG;

// All values come from RngState, which passes vanilla results through untouched and only
// resolves configured spots (see Rng/RngSpots.cs for the catalog).
[HarmonyPatch]
internal class OldManPatternSelector : PluginComponent {

    private static Level.Mode Mode => Level.ScoringData.difficulty;

    // Phase 1 walks one fixed attack cycle from a rolled start, per difficulty.
    [HarmonyPatch(typeof(OldManLevel), nameof(OldManLevel.PartialInit))]
    [HarmonyPostfix]
    public static void PhaseOnePatternManipulator(OldManLevel __instance) {
        LevelProperties.OldMan.State state = __instance.properties.CurrentState;
        if (state.patterns.Length < 2) {
            return;
        }
        state.patternIndex = RngState.Index(
            RngSpots.OldManMainPattern, Mode, state.patternIndex, state.patterns.Length, true);
    }

    [HarmonyPatch(typeof(OldManLevelOldMan), nameof(OldManLevelOldMan.LevelInit))]
    [HarmonyPostfix]
    private static void CauldronHeight(OldManLevelOldMan __instance) {
        // The first attack reads this row directly. Subsequent attacks advance it.
        __instance.spitStringMainIndex = RngState.Index(RngSpots.OldManCauldronHeight, Mode,
            __instance.spitStringMainIndex, __instance.properties.CurrentState.spitAttack.spitString.Length, false);
    }

    [HarmonyPatch(typeof(OldManLevelOldMan), nameof(OldManLevelOldMan.Spit))]
    [HarmonyPrefix]
    private static bool StartCauldron(OldManLevelOldMan __instance) {
        __instance.StartCoroutine(Cauldron(__instance));
        return false;
    }

    private static IEnumerator Cauldron(OldManLevelOldMan boss) {
        AudioManager.FadeSFXVolume("sfx_dlc_omm_mouthcauldron_stirring_loop_start", 0f, 0.0001f);
        boss.state = OldManLevelOldMan.State.Spit;
        boss.animator.SetBool(OldManLevelOldMan.IsSpitAttackParameterID, true);
        var p = boss.properties.CurrentState.spitAttack;
        string[] heights = p.spitString[boss.spitStringMainIndex].Split(',');
        var parries = new PatternString(p.spitParryString, true);
        // PopLetter advances before reading. Keep the constructor's roll for Random.
        parries.SetSubStringIndex(RngState.Index(RngSpots.OldManCauldronParry, Mode,
            parries.GetSubStringIndex(), parries.SubStringLength(), true));
        yield return boss.animator.WaitForAnimationToEnd(boss, "Spit_Intro_Continued", false, true);

        float height = p.spitApexHeight;
        float g = -2f * height / (p.spitApexTime * p.spitApexTime);
        float viX = 2f * height / p.spitApexTime;
        float viX2 = viX * viX;
        float endPosX = boss.spitEndArc.position.x;
        for (int i = 0; i < heights.Length && !boss.endPhaseOne; i++) {
            Parser.FloatTryParse(heights[i], out float endPosY);
            Vector3 origin = boss.spitRoot.transform.position;
            int rolled = UnityEngine.Random.Range(-15, 15);
            float offset = RngState.Float(RngSpots.OldManCauldronOffset, Mode, rolled);
            int xOffset = offset >= -15f && offset <= 14f ? Mathf.RoundToInt(offset) : rolled;
            Vector3 startPosition = origin + Vector3.right * xOffset;
            float x = endPosX - startPosition.x;
            float y = endPosY - startPosition.y;
            float sqrtRooted = viX2 + 2f * g * x;
            float tEnd = (-viX + Mathf.Sqrt(sqrtRooted)) / g;
            float tEnd2 = (-viX - Mathf.Sqrt(sqrtRooted)) / g;
            float velocityY = y / Mathf.Max(tEnd, tEnd2);
            var projectile = (parries.PopLetter() == 'P' ? boss.spitProjectilePink : boss.spitProjectile)
                .Create() as OldManLevelSpitProjectile;
            projectile.Move(startPosition, viX, velocityY, boss.spitEndArc.position.x, g, p.spitApexTime, i % 4);
            if (!boss.endPhaseOne) {
                yield return CupheadTime.WaitForSeconds(boss, p.spitDelay);
            }
        }
        boss.animator.SetBool(OldManLevelOldMan.IsSpitAttackParameterID, false);
        boss.spitStringMainIndex = (boss.spitStringMainIndex + 1) % p.spitString.Length;
        yield return boss.animator.WaitForAnimationToEnd(boss, "Spit_Outro", false, true);
        float t = 0f;
        while (t < p.attackCooldown && !boss.endPhaseOne) {
            t += CupheadTime.Delta;
            yield return null;
        }
        boss.state = OldManLevelOldMan.State.Idle;
        yield return null;
    }

    // LevelInit starts both platform coroutines while CurrentState is still phase 1.
    // Redirect their calls to wholesale replacements so the removal row and the flattened
    // movement-cycle start are resolved directly without iterator hooks.
    [HarmonyPatch(typeof(OldManLevelPlatformManager), nameof(OldManLevelPlatformManager.LevelInit))]
    [HarmonyILManipulator]
    private static void PlatformCallManipulator(ILContext il) {
        var removalReplacement = AccessTools.Method(typeof(OldManPatternSelector), nameof(new_handle_remove_platforms_cr));
        var movementReplacement = AccessTools.Method(typeof(OldManPatternSelector), nameof(new_handle_platforms_cr));
        ILCursor cursor = new(il);
        while (cursor.TryGotoNext(i => i.OpCode == OpCodes.Call &&
                   (i.Operand?.ToString().Contains("handle_remove_platforms_cr") == true ||
                    i.Operand?.ToString().Contains("handle_platforms_cr") == true))) {
            cursor.Next.Operand = cursor.Next.Operand.ToString().Contains("handle_remove_platforms_cr")
                ? removalReplacement
                : movementReplacement;
            cursor.Index++;
        }
    }

    private static IEnumerator new_handle_remove_platforms_cr(OldManLevelPlatformManager __instance) {
        if (__instance == null) {
            yield break;
        }
        float bossHealthMax = __instance.properties.CurrentHealth;
        float bossHealthMin = bossHealthMax * __instance.properties.GetNextStateHealthTrigger();
        int currentCount = 0;
        string[] rows = __instance.properties.CurrentState.platforms.removeOrder;
        if (rows == null || rows.Length == 0) {
            yield break;
        }
        int vanillaRow = UnityEngine.Random.Range(0, rows.Length);
        int selectedRow = RngState.Index(RngSpots.OldManPlatformRemoval, Mode, vanillaRow, rows.Length, false);
        string[] removeOrder = rows[selectedRow].Split(new[] { ',' });
        string[] removeThreshold = __instance.properties.CurrentState.platforms.removeThreshold.Split(new[] { ',' });
        if (removeOrder.Length != removeThreshold.Length) {
            UnityEngine.Debug.Break();
        }
        if (removeOrder.Length == 0) {
            yield break;
        }
        for (int i = 0; i < removeOrder.Length; i++) {
            int platform = 0;
            float threshold = 0f;
            Parser.IntTryParse(removeOrder[i], out platform);
            Parser.FloatTryParse(removeThreshold[i], out threshold);
            __instance.removeOrderList.Add(platform);
            __instance.removeThresholdList.Add(threshold);
        }
        while (currentCount < __instance.removeThresholdList.Count) {
            float t = Mathf.InverseLerp(bossHealthMax, bossHealthMin, __instance.properties.CurrentHealth);
            if (t > __instance.removeThresholdList[currentCount]) {
                __instance.RemovePlatform(__instance.removeOrderList[currentCount]);
                currentCount++;
            }
            yield return null;
        }
    }

    private static IEnumerator new_handle_platforms_cr(OldManLevelPlatformManager __instance) {
        if (__instance == null) {
            yield break;
        }
        yield return CupheadTime.WaitForSeconds(__instance, 3f);
        LevelProperties.OldMan.Platforms p = __instance.properties.CurrentState.platforms;
        if (p.moveOrder == null || p.moveOrder.Length == 0) {
            yield break;
        }
        int vanillaMainIndex = UnityEngine.Random.Range(0, p.moveOrder.Length);
        string[] startingRow = p.moveOrder[vanillaMainIndex].Split(new[] { ',' });
        int vanillaOrderIndex = UnityEngine.Random.Range(0, startingRow.Length);
        int vanillaFlatIndex = MovementFlatIndex(p.moveOrder, vanillaMainIndex, vanillaOrderIndex);
        int selectedFlatIndex = RngState.Index(
            RngSpots.OldManPlatformMovement, Mode, vanillaFlatIndex, MovementEntryCount(p.moveOrder), false);
        int orderMainIndex;
        int orderIndex;
        MovementRowIndex(p.moveOrder, selectedFlatIndex, out orderMainIndex, out orderIndex);
        bool skipPlatform = false;
        bool stoppedMoving = false;
        while (!stoppedMoving) {
            if (!__instance.inPhaseOne) {
                stoppedMoving = true;
                yield return null;
            }
            skipPlatform = false;
            string[] orderString = p.moveOrder[orderMainIndex].Split(new[] { ',' });
            string[] spawnOrder = orderString[orderIndex].Split(new[] { '-' });
            foreach (string s in spawnOrder) {
                int num = 0;
                Parser.IntTryParse(s, out num);
                if (__instance.allPlatforms[num].isMoving) {
                    skipPlatform = true;
                } else {
                    __instance.StartCoroutine(__instance.move_platform_cr(__instance.allPlatforms[num]));
                }
            }
            if (!skipPlatform) {
                float vanillaDelay = p.delayRange.RandomFloat();
                float delay = RngState.Float(RngSpots.OldManPlatformMovementDelay, Mode, vanillaDelay);
                yield return CupheadTime.WaitForSeconds(__instance, delay);
            }
            if (orderIndex < orderString.Length - 1) {
                orderIndex++;
            } else {
                orderMainIndex = (orderMainIndex + 1) % p.moveOrder.Length;
                orderIndex = 0;
            }
            yield return null;
        }
        __instance.StartCoroutine(__instance.end_phase_cr());
    }

    private static int MovementEntryCount(string[] rows) {
        int count = 0;
        foreach (string row in rows) {
            count += row.Split(new[] { ',' }).Length;
        }
        return count;
    }

    private static int MovementFlatIndex(string[] rows, int rowIndex, int entryIndex) {
        int flatIndex = entryIndex;
        for (int i = 0; i < rowIndex; i++) {
            flatIndex += rows[i].Split(new[] { ',' }).Length;
        }
        return flatIndex;
    }

    private static void MovementRowIndex(string[] rows, int flatIndex, out int rowIndex, out int entryIndex) {
        int remaining = flatIndex;
        for (rowIndex = 0; rowIndex < rows.Length; rowIndex++) {
            int length = rows[rowIndex].Split(new[] { ',' }).Length;
            if (remaining < length) {
                entryIndex = remaining;
                return;
            }
            remaining -= length;
        }
        rowIndex = 0;
        entryIndex = 0;
    }

    // StartPhase2 and bounce_ball_cr exist only in the 1.3 DLC disassembly. Replace both
    // wholesale: the setup is identical, and the ball coroutine can resolve its side and
    // both PatternString starts directly without iterator IL hooks.
    [HarmonyPatch(typeof(OldManLevelSockPuppetHandler), nameof(OldManLevelSockPuppetHandler.StartPhase2))]
    [HarmonyPrefix]
    public static bool StartPhase2Manipulator(OldManLevelSockPuppetHandler __instance) {
        __instance.dwarvesObject.gameObject.SetActive(true);
        __instance.sockPuppetLeft.gameObject.SetActive(true);
        __instance.sockPuppetRight.gameObject.SetActive(true);
        __instance.damageDealer = DamageDealer.NewEnemy();
        __instance.sockPuppetRight.GetComponent<CollisionChild>().OnPlayerCollision += __instance.OnCollisionPlayer;
        __instance.sockPuppetLeft.GetComponent<CollisionChild>().OnPlayerCollision += __instance.OnCollisionPlayer;
        __instance.sockPuppetRight.GetComponent<DamageReceiver>().OnDamageTaken += __instance.OnDamageTaken;
        __instance.sockPuppetLeft.GetComponent<DamageReceiver>().OnDamageTaken += __instance.OnDamageTaken;
        __instance.StartCoroutine(new_bounce_ball_cr(__instance));
        __instance.StartCoroutine(GnomeSpawns(__instance));
        ((LevelPlayerController)PlayerManager.GetPlayer(PlayerId.PlayerOne)).motor.OnHitEvent += __instance.TriggerLaugh;
        if (PlayerManager.Multiplayer) {
            ((LevelPlayerController)PlayerManager.GetPlayer(PlayerId.PlayerTwo)).motor.OnHitEvent += __instance.TriggerLaugh;
        }
        return false;
    }

    private static IEnumerator GnomeSpawns(OldManLevelSockPuppetHandler handler) {
        var p = handler.properties.CurrentState.dwarf;
        var delays = GnomeCycle(p.arcAttackDelayString, RngSpots.OldManGnomeDelaySet, RngSpots.OldManGnomeDelay);
        var positions = GnomeCycle(p.arcAttackPosString, RngSpots.OldManGnomePositionSet, RngSpots.OldManGnomePosition);
        var heights = new PatternString(p.arcShootHeightString, true, true);
        var parries = new PatternString(p.parryString, true);
        bool typeA = Rand.Bool();
        PinFlattened(heights, RngSpots.OldManGnomeHeight);
        PinFlattened(parries, RngSpots.OldManGnomeParry);
        yield return CupheadTime.WaitForSeconds(handler, 2f);
        for (;;) {
            var gnome = handler.dwarves[positions.PopInt()];
            // A busy slot consumes only the position. Try the next one next frame.
            if (gnome.inPlace) {
                gnome.ShootInArc(heights.PopFloat(), p.arcApex, p.arcHealth, typeA,
                    parries.PopLetter() == 'P', p.arcAttackWarningTime);
                typeA = !typeA;
                yield return CupheadTime.WaitForSeconds(handler, delays.PopFloat());
            }
            yield return null;
        }
    }

    private static PatternString GnomeCycle(string[] rows, string setId, string startId) {
        int set = rows.Length > 1 ? RngState.Index(setId, Mode, -1, rows.Length, false) : -1;
        if (set < 0) {
            var cycle = new PatternString(rows, true, true);
            if (rows.Length == 1) {
                PinFlattened(cycle, startId);
            }
            return cycle;
        }

        // Keep the main roll, but roll the entry using the selected set's actual length.
        // Expert delay sets have different lengths, so a modulo remap would bias the pick.
        var pattern = new PatternString(rows, true, false);
        int count = rows[set].Split(',').Length;
        int first = RngState.Index(startId, Mode, UnityEngine.Random.Range(0, count), count, false);
        SetGnomeCursor(pattern, set, first);
        return pattern;
    }

    private static void SetGnomeCursor(PatternString pattern, int set, int first) {
        // Pop advances across sets. Entry zero follows the last entry of the previous set.
        string[] rows = pattern.mainPatternString;
        pattern.mainIndex = first == 0 ? (set + rows.Length - 1) % rows.Length : set;
        pattern.subPatternString = rows[pattern.mainIndex].Split(',');
        pattern.subIndex = first == 0 ? pattern.subPatternString.Length - 1 : first - 1;
    }

    private static IEnumerator new_bounce_ball_cr(OldManLevelSockPuppetHandler __instance) {
        LevelProperties.OldMan.Hands p = __instance.properties.CurrentState.hands;
        PatternString leftHandPosString = new PatternString(p.leftHandPosString, true, true);
        PatternString rightHandPosString = new PatternString(p.rightHandPosString, true, true);
        PinFlattened(leftHandPosString, RngSpots.OldManPuppetLeft);
        PinFlattened(rightHandPosString, RngSpots.OldManPuppetRight);

        yield return CupheadTime.WaitForSeconds(__instance, 0.3f);
        bool vanillaFromLeft = Rand.Bool();
        __instance.fromLeft = RngState.Index(RngSpots.OldManPuppetBallSide, Mode,
            vanillaFromLeft ? 0 : 1, 2, false) == 0;
        if (__instance.fromLeft) {
            __instance.sockPuppetLeft.AnIEvent_HoldingBall();
        } else {
            __instance.sockPuppetRight.AnIEvent_HoldingBall();
        }
        __instance.sockPuppetLeft.MoveToPos(__instance.KDpuppetYPositions[__instance.leftHandPos].position.y, 1f);
        __instance.StartCoroutine(__instance.move_level_borders_time_cr(1060, Level.Current.Right, 0.5f));
        yield return CupheadTime.WaitForSeconds(__instance, 0.45f);
        __instance.animator.Play("Ph2_Enter");
        yield return __instance.animator.WaitForAnimationToStart(__instance, "LookUpLeftAndBack", false);
        yield return CupheadTime.WaitForSeconds(__instance, 0.3f);
        __instance.sockPuppetRight.MoveToPos(__instance.DpuppetYPositions[__instance.rightHandPos].position.y, 1f);
        __instance.StartCoroutine(__instance.move_level_borders_time_cr(-Level.Current.Left, 152, 0.5f));
        yield return CupheadTime.WaitForSeconds(__instance, 0.7f);
        __instance.animator.Play("LookUpRightAndBack");
        yield return null;
        __instance.animator.SetTrigger("EndIntroLook");
        bool first = true;
        __instance.StartCoroutine(__instance.animate_face_cr());
        for (;;) {
            if (!first) {
                __instance.rightHandPosOld = __instance.rightHandPos;
                __instance.leftHandPosOld = __instance.leftHandPos;
                __instance.rightHandPos = rightHandPosString.PopInt();
                __instance.leftHandPos = leftHandPosString.PopInt();
                __instance.sockPuppetLeft.MoveToPos(__instance.KDpuppetYPositions[__instance.leftHandPos].position.y,
                    Mathf.Abs(__instance.leftHandPosOld - __instance.leftHandPos));
                __instance.sockPuppetRight.MoveToPos(__instance.DpuppetYPositions[__instance.rightHandPos].position.y,
                    Mathf.Abs(__instance.rightHandPosOld - __instance.rightHandPos));
            }
            first = false;
            __instance.sockPuppetRight.animator.SetBool("CanTaunt", __instance.fromLeft);
            __instance.sockPuppetLeft.animator.SetBool("CanTaunt", !__instance.fromLeft);
            while (!__instance.sockPuppetLeft.ready || !__instance.sockPuppetRight.ready) {
                yield return null;
            }
            __instance.sockPuppetRight.animator.SetBool("IsCatching", __instance.fromLeft);
            __instance.sockPuppetLeft.animator.SetBool("IsCatching", !__instance.fromLeft);
            yield return CupheadTime.WaitForSeconds(__instance, p.throwDelay);
            OldManLevelSockPuppet throwingPuppet = __instance.fromLeft
                ? __instance.sockPuppetLeft : __instance.sockPuppetRight;
            throwingPuppet.animator.SetTrigger("IsThrowing");
            __instance.sockPuppetRight.animator.SetBool("CanTaunt", false);
            __instance.sockPuppetLeft.animator.SetBool("CanTaunt", false);
            __instance.sockPuppetRight.StopTaunt();
            __instance.sockPuppetLeft.StopTaunt();
            yield return throwingPuppet.animator.WaitForAnimationToEnd(__instance, "Throw_Start", false, true);
            yield return CupheadTime.WaitForSeconds(__instance, p.throwWarningTime);
            throwingPuppet.animator.Play("Throw");
            yield return null;
            while (throwingPuppet.animator.GetCurrentAnimatorStateInfo(0).normalizedTime < 0.9f) {
                yield return null;
            }
            Vector3 startPos = __instance.fromLeft
                ? __instance.sockPuppetLeft.throwPosition() : __instance.sockPuppetRight.throwPosition();
            Vector3 endPos = __instance.fromLeft
                ? __instance.sockPuppetRight.catchPosition() : __instance.sockPuppetLeft.catchPosition();
            Vector3 pos = new Vector3(__instance.mainPlatformCollider.transform.position.x
                + (__instance.leftHandPos - __instance.rightHandPos) * p.bouncePositionSpacing,
                __instance.mainPlatformCollider.bounds.max.y);
            __instance.puppetBall = __instance.puppetBallPrefab.Spawn<OldManLevelPuppetBall>();
            __instance.puppetBall.Init(startPos, pos, endPos, p);
            throwingPuppet.animator.Play("Throw_End");
            throwingPuppet.animator.Update(0f);
            throwingPuppet.AnIEvent_NotHoldingBall();
            while (!__instance.puppetBall.readyToCatch) {
                yield return null;
            }
            if (__instance.fromLeft) {
                __instance.sockPuppetRight.animator.Play("Catch");
                __instance.sockPuppetRight.animator.Update(0f);
                __instance.sockPuppetRight.animator.SetBool("IsCatching", false);
            } else {
                __instance.sockPuppetLeft.animator.Play("Catch");
                __instance.sockPuppetLeft.animator.Update(0f);
                __instance.sockPuppetLeft.animator.SetBool("IsCatching", false);
            }
            __instance.fromLeft = !__instance.fromLeft;
            yield return null;
        }
    }

    private static void PinFlattened(PatternString positions, string spotId) {
        int flat = RngState.Index(spotId, Mode, -1, FlattenedLength(positions), true);
        if (flat >= 0) {
            ApplyFlattened(positions, flat);
        }
    }

    private static int FlattenedLength(PatternString positions) {
        int total = 0;
        foreach (string row in positions.mainPatternString) {
            total += row.Split(new[] { ',' }).Length;
        }
        return total;
    }

    private static void ApplyFlattened(PatternString positions, int flat) {
        int running = 0;
        for (int main = 0; main < positions.mainPatternString.Length; main++) {
            int count = positions.mainPatternString[main].Split(new[] { ',' }).Length;
            if (flat < running + count) {
                positions.mainIndex = main;
                positions.subIndex = flat - running;
                positions.subPatternString = positions.mainPatternString[main].Split(new[] { ',' });
                return;
            }
            running += count;
        }
    }
}
#endif
