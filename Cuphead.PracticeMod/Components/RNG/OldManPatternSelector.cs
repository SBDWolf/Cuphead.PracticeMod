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
    private static void PhaseOneAttackPatterns(OldManLevelOldMan __instance) {
        // The first attack reads this row directly. Subsequent attacks advance it.
        __instance.spitStringMainIndex = RngState.Index(RngSpots.OldManCauldronHeight, Mode,
            __instance.spitStringMainIndex, __instance.properties.CurrentState.spitAttack.spitString.Length, false);
        PinGeese(__instance.gooseSpawnString);
    }

    private static void PinGeese(PatternString geese) {
        // Keep the rolled copy of the cycle. Goose_cr reads the cached delay,
        // type and height before IncrementString refreshes them for the next bird.
        int start = RngState.Index(RngSpots.OldManGeese, Mode, geese.subIndex, geese.SubStringLength(), false);
        if (start == geese.subIndex) return;
        geese.subIndex = start;
        geese.subsubPatternString = geese.subPatternString[start].Split(geese.subSubStringSplitter);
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

    // Start initializes all spike patterns once. A later gnome in the same slot
    // inherits both cursors, including a direction consumed before an interrupted shot.
    [HarmonyPatch(typeof(OldManLevel), "Start")]
    [HarmonyPostfix]
    private static void PhaseOneGnomes(OldManLevel __instance) {
        PinFlattened(__instance.climberPosString, RngSpots.OldManClimberPosition);
        foreach (int slot in RngSpots.OldManGroundSlots) {
            var spike = __instance.spikes[slot];
            PinFlattened(spike.gnomeShootPatternString, RngSpots.OldManGroundPatternId(slot, false));
            if (Mode == Level.Mode.Easy) {
                PinFlattened(spike.gnomePinkPatternString, RngSpots.OldManGroundPatternId(slot, true));
            }
        }
    }

    [HarmonyPatch(typeof(OldManLevel), "gnome_turrets_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void GroundSpawns(ILContext il) {
        var cursor = new ILCursor(il);
        cursor.GotoNext(MoveType.After, i => i.OpCode == OpCodes.Newobj &&
            i.Operand.ToString().Contains("PatternString::.ctor(System.String[],System.Boolean,System.Boolean)"));
        cursor.EmitDelegate<Func<PatternString, PatternString>>(order => {
            PinFlattened(order, RngSpots.OldManGroundPosition);
            return order;
        });
        HookSpawnDelay(cursor, RngSpots.OldManGroundDelay);
    }

    [HarmonyPatch(typeof(OldManLevel), "climbers_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void ClimberSpawns(ILContext il) {
        HookSpawnDelay(new ILCursor(il), RngSpots.OldManClimberDelay);
    }

    // Resolve only the original roll. The two loops have different rules for
    // advancing positions and consuming waits when a spawn is blocked.
    private static void HookSpawnDelay(ILCursor cursor, string id) {
        cursor.GotoNext(i => i.OpCode == OpCodes.Callvirt &&
            i.Operand.ToString().Contains("MinMax::RandomFloat()"));
        cursor.Remove();
        cursor.EmitDelegate<Func<MinMax, float>>(range => {
            float rolled = range.RandomFloat();
            float delay = RngState.Float(id, Mode, rolled);
            return delay >= range.min && delay <= range.max ? delay : rolled;
        });
    }

    [HarmonyPatch(typeof(OldManLevelSpikeFloor), "restart_idle_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void SpikeRecovery(ILContext il) {
        var cursor = new ILCursor(il);
        cursor.GotoNext(MoveType.After, i => i.OpCode == OpCodes.Call &&
            i.Operand.ToString().Contains("UnityEngine.Random::Range(System.Single,System.Single)"));
        cursor.EmitDelegate<Func<float, float>>(rolled => {
            float delay = RngState.Float(RngSpots.OldManSpikeRecovery, Mode, rolled);
            return delay >= 0.5f && delay <= 1f ? delay : rolled;
        });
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
        var delays = GnomeCycle(p.arcAttackDelayString, RngSpots.OldManGnomeDelay);
        var positions = GnomeCycle(p.arcAttackPosString, RngSpots.OldManGnomePosition);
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

    private static PatternString GnomeCycle(string[] rows, string id) {
        // Preserve the two vanilla rolls, including unequal set lengths on Expert.
        var cycle = new PatternString(rows, true, false);
        int count = FlattenedLength(cycle);
        int selected = RngState.Index(id, Mode, -1, count + (rows.Length > 1 ? rows.Length : 0), false);
        if (selected >= count) {
            // Legacy set-only selection. Roll uniformly inside that set.
            int set = selected - count;
            selected = UnityEngine.Random.Range(0, rows[set].Split(',').Length);
            for (int i = 0; i < set; i++) selected += rows[i].Split(',').Length;
        } else {
            cycle.subIndex = UnityEngine.Random.Range(0, cycle.subPatternString.Length);
        }
        if (selected >= 0) ApplyFlattened(cycle, (selected + count - 1) % count);
        return cycle;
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

    // The direction roll and the attack starter both run before moving_cr's main loop.
    [HarmonyPatch(typeof(OldManLevelGnomeLeader), "moving_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void StomachMovement(ILContext il) {
        var cursor = new ILCursor(il);
        cursor.GotoNext(MoveType.After, i => i.OpCode == OpCodes.Call &&
            i.Operand.ToString().Contains("MathUtils::RandomBool()"));
        cursor.EmitDelegate<Func<bool, bool>>(BossMovesRight);
        cursor.GotoNext(i => i.OpCode == OpCodes.Call &&
            i.Operand.ToString().Contains("OldManLevelGnomeLeader::gnome_leader_cr()"));
        cursor.Remove();
        cursor.EmitDelegate<Func<OldManLevelGnomeLeader, IEnumerator>>(StomachAttacks);
    }

    private static bool BossMovesRight(bool rolledRight) {
        return RngState.Index(RngSpots.OldManBossSide, Mode, rolledRight ? 1 : 0, 2, false) == 1;
    }

    private static bool FirstLeft(string id, bool rolledLeft) {
        return RngState.Index(id, Mode, rolledLeft ? 0 : 1, 2, false) == 0;
    }

    private static IEnumerator StomachAttacks(OldManLevelGnomeLeader boss) {
        var p = boss.properties.CurrentState.gnomeLeader;
        var thresholds = new PatternString(p.platformParryString, true, true);
        var delays = new PatternString(p.shotDelayString, true, true);
        int rolled = UnityEngine.Random.Range(0, p.shotPlatformString.Length);
        PinFlattened(thresholds, RngSpots.OldManBeforeBell);
        PinFlattened(delays, RngSpots.OldManShotDelay);
        boss.sequenceMainIndex = RngState.Index(RngSpots.OldManTargets, Mode, rolled, p.shotPlatformString.Length, true);

        while (boss.isAlive) {
            boss.restartSequence = false;
            boss.currentTongue = -1;
            boss.sequenceMainIndex = (boss.sequenceMainIndex + 1) % p.shotPlatformString.Length;
            // Vanilla consumes this roll and then always reads the first platform.
            var order = new PatternString(p.shotPlatformString[boss.sequenceMainIndex], true);
            order.SetSubStringIndex(-1);
            boss.sequenceIndex = 0;
            for (int i = 0; i < 5; i++) {
                boss.sequence[i] = order.PopInt();
            }
            int threshold = thresholds.PopInt();
            while (!boss.restartSequence) {
                yield return CupheadTime.WaitForSeconds(boss, delays.PopFloat());
                if (boss.NontargetablePlatformCount() >= 5 || boss.restartSequence) continue;
                while (boss.turning) {
                    yield return null;
                }
                boss.animator.SetTrigger("Spit");
                int attempts = 0;
                int target;
                do {
                    target = boss.sequence[boss.sequenceIndex];
                    boss.sequenceIndex = (boss.sequenceIndex + 1) % 5;
                    attempts++;
                } while ((!boss.stomachPlatforms[target].isActivated || boss.stomachPlatforms[target].isTargeted) && attempts < 5);

                bool bone = boss.currentTongue == -1 && boss.NontargetablePlatformCount() >= threshold;
                if (bone) {
                    boss.currentTongue = target;
                    boss.StartCoroutine(boss.wait_to_parry_cr());
                }
                boss.SFX_PreSpit();
                while (!boss.readyToSpit) {
                    yield return null;
                }
                yield return boss.StartCoroutine(boss.shoot_cr(boss.stomachPlatforms[target], bone));
            }
            yield return CupheadTime.WaitForSeconds(boss, 0.1f);
        }
    }

    [HarmonyPatch(typeof(OldManLevelStomachPlatform), "activate_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void PlatformRecovery(ILContext il) {
        var cursor = new ILCursor(il);
        cursor.GotoNext(MoveType.After, i => i.OpCode == OpCodes.Call &&
            i.Operand.ToString().Contains("UnityEngine.Random::Range(System.Single,System.Single)"));
        cursor.EmitDelegate<Func<float, float>>(rolled => {
            float delay = RngState.Float(RngSpots.OldManRecovery, Mode, rolled);
            return delay >= 0f && delay <= 0.2f ? delay : rolled;
        });
    }

    [HarmonyPatch(typeof(OldManLevel), "phase_3_trans_cr", MethodType.Enumerator)]
    [HarmonyILManipulator]
    private static void ScubaStarter(ILContext il) {
        var cursor = new ILCursor(il);
        cursor.GotoNext(i => i.OpCode == OpCodes.Call &&
            i.Operand.ToString().Contains("OldManLevel::scuba_gnomes_cr()"));
        cursor.Remove();
        cursor.EmitDelegate<Func<OldManLevel, IEnumerator>>(ScubaSpawns);
    }

    private static IEnumerator ScubaSpawns(OldManLevel level) {
        bool onLeft = Rand.Bool();
        var p = level.properties.CurrentState.scubaGnomes;
        var speeds = new PatternString(p.scubaTypeString, true, true);
        var delays = new PatternString(p.spawnDelayString, true, true);
        var parries = new PatternString(p.dartParryableString, true);
        onLeft = FirstLeft(RngSpots.OldManScubaSide, onLeft);
        PinFlattened(speeds, RngSpots.OldManDartSpeed);
        PinFlattened(delays, RngSpots.OldManScubaDelay);
        PinFlattened(parries, RngSpots.OldManDartParry);
        for (;;) {
            float x = onLeft ? CupheadLevelCamera.Current.Bounds.xMin + 50f : CupheadLevelCamera.Current.Bounds.xMax - 50f;
            var gnome = level.scubaGnomePrefab.Spawn<OldManLevelScubaGnome>();
            gnome.Init(new Vector3(x, CupheadLevelCamera.Current.Bounds.yMin), PlayerManager.GetNext(),
                speeds.PopLetter() == 'A', onLeft, parries.PopLetter() == 'P', p, level.gnomeLeader);
            yield return CupheadTime.WaitForSeconds(level, delays.PopFloat());
            onLeft = !onLeft;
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
