using System;
using System.Collections.Generic;
using BepInEx.CupheadPracticeMod.Config;
using BepInEx.CupheadPracticeMod.Rng;
using static BepInEx.CupheadPracticeMod.Rng.RngSpots;
using BlimpPhase = LevelProperties.FlyingBlimp.States;
using M = BepInEx.CupheadPracticeMod.Rng.MausoleumRng;

namespace BepInEx.CupheadPracticeMod.Menu;

internal static class AdvancedRngControls {
    private static readonly Dictionary<string, bool> Cards = new Dictionary<string, bool>(StringComparer.Ordinal);

    // Edit the FIRST value on each line, then rebuild the mod.
    // false = always visible.  true = requires "Show more RNG controls".
    // One line per menu card, in sidebar order. IDs on the same line share a
    // switch across difficulties, including any standalone radio version.
    static AdvancedRngControls() {

        // The Root Pack
        Card(false, VeggiesCarrotCount);                    // Carrot - Minicarrots Per Round
        Card(false, VeggiesCarrotPosition);                 // Carrot - Minicarrot Position
        Card(false, VeggiesCarrotIdleDelay);                // Carrot - Beam Delay
        Card(false, VeggiesOnionTearPattern);               // Onion - Tear Position Pattern
        Card(true,  VeggiesOnionTearDelayLeft);             // Onion - Tear Delay (Left)
        Card(true,  VeggiesOnionTearDelayRight);            // Onion - Tear Delay (Right)
        Card(false, VeggiesOnionPinkCadenceLeft);           // Onion - Tear Parry Cadence (Left)
        Card(false, VeggiesOnionPinkCadenceRight);          // Onion - Pink Tear Cadence (Right)

        // Ribby & Croaks
        Card(false, FrogsPhase1PatternStart);               // Phase 1 - Overall Pattern
        Card(false, FrogsPhase1FirefliesPattern);           // Phase 1 - Fireflies Pattern
        Card(false, FrogsFinalSlotMode);                    // Final - Slot Machine Attack
        Card(false, FrogsFinalBisonLaserSide);              // Final - Bulls Flame Side

        // Goopy Le Grande
        Card(false, SlimeJumpCount);                        // Phase 1 - Jumps per round
        Card(false, SlimeJumpPatternStart);                 // Phase 1 - Goopy action

        // Hilda Berg
        Card(true,  BlimpMinionId(0, BlimpPhase.Main));     // First Blimp - Minion Spawn Position
        Card(true,  BlimpMinionId(1, BlimpPhase.Taurus));   // Taurus - Minion Spawn Position
        Card(true,  BlimpMinionId(1, BlimpPhase.Gemini));   // Gemini (first) - Minion Spawn Position
        Card(false, FlyingBlimpGeneric1PatternStart);       // Second Blimp - Overall Pattern
        Card(true,  BlimpMinionId(2, BlimpPhase.Generic));  // Second Blimp - Minion Spawn Position
        Card(true,  BlimpMinionId(3, BlimpPhase.Gemini));   // Gemini (second) - Minion Spawn Position
        Card(true,  BlimpMinionId(3, BlimpPhase.Sagittarius)); // Sagittarius - Minion Spawn Position
        Card(false, FlyingBlimpConstellation);              // Constellation - Constellation
        Card(true,  BlimpMinionId(3, BlimpPhase.SagOrGem)); // Constellation - Minion Spawn Position
        Card(false, FlyingBlimpGeneric2PatternStart);       // Third Blimp - Overall Pattern
        Card(true,  BlimpMinionId(4, BlimpPhase.Generic));  // Third Blimp - Minion Spawn Position
        Card(true,  BlimpMinionId(5, BlimpPhase.Moon));     // Moon - Minion Spawn Position
        Card(true,  FlyingBlimpMoonStarPositions, FlyingBlimpMoonStarPositionsStart); // Moon - Star Positions
        Card(false, FlyingBlimpMoonStarTypes, FlyingBlimpMoonStarTypesStart); // Moon - Star Types
        Card(true,  FlyingBlimpMoonStarSpeed);              // Moon - Star Speed
        Card(false, FlyingBlimpMoonUfoPattern, FlyingBlimpMoonUfoStart); // Moon - UFO Pattern

        // Cagney Carnation
        Card(false, FlowerMainPatternStart);                // Phase 1 - Overall Pattern
        Card(false, FlowerGeneric1PatternStart);            // Phase 2 - Overall Pattern
        Card(false, FlowerGeneric2PatternStart);            // Phase 3 - Overall Pattern
        Card(false, FlowerHeadLungeStart);                  // Head Lunge - Head Lunge Start
        Card(false, FlowerPodHandsType);                    // Pod Hands - Attack Type Start
        Card(false, FlowerPodHandsCount);                   // Pod Hands - Volley Count Start
        Card(false, FlowerBlinkCount);                      // Blink - Blink Count

        // Forest Follies
        Card(false, ForestFolliesAcornSide);                // Acorn Spawner - Acorn Side
        Card(false, ForestFolliesAcornHeight);              // Acorn Spawner - Acorn Height

        // Mausoleum I
        Card(false, M.Id(Level.Mode.Easy, 1, M.Positions));  // Wave 1 - Spawn Position Pattern
        Card(false, M.Id(Level.Mode.Easy, 1, M.Delays));     // Wave 1 - Spawn Delay Pattern
        Card(false, M.Id(Level.Mode.Easy, 2, M.GhostTypes)); // Wave 2 - Ghost Type Pattern
        Card(false, M.Id(Level.Mode.Easy, 2, M.Positions));  // Wave 2 - Spawn Position Pattern
        Card(false, M.Id(Level.Mode.Easy, 2, M.Delays));     // Wave 2 - Spawn Delay Pattern
        Card(false, M.Id(Level.Mode.Easy, 3, M.GhostTypes)); // Wave 3 - Ghost Type Pattern
        Card(false, M.Id(Level.Mode.Easy, 3, M.Positions));  // Wave 3 - Spawn Position Pattern
        Card(false, M.Id(Level.Mode.Easy, 3, M.Delays));     // Wave 3 - Spawn Delay Pattern

        // Baroness Von Bon Bon
        Card(false, BaronessMiniboss1);                     // Phase 1 - Miniboss 1
        Card(false, BaronessMiniboss2);                     // Phase 1 - Miniboss 2
        Card(false, BaronessMiniboss3);                     // Phase 1 - Miniboss 3
        Card(false, BaronessWafflePath);                    // Phase 1 - Waffle Direction
        Card(false, BaronessWaffleSplitDelay);              // Phase 1 - Waffle Split Delay
        Card(true,  BaronessWaffleSplitOrder);              // Phase 1 - Waffle Split Order
        Card(false, BaronessShotgunPattern, BaronessShotgunStart); // Phase 1 - Shotgun Pop-Up Delay
        Card(true,  BaronessShotgunDelay);                  // Phase 1 - Shotgun Delay
        Card(false, BaronessCornTurnPattern, BaronessCornTurnStart); // Phase 1 - Candy Corn Turn Pattern String
        Card(true,  BaronessCornTurnMiniDelay);             // Phase 1 - Mini Corn Spawn Delay
        Card(false, BaronessJellybeanPattern);              // Phase 1 - Jellybean Spawn Pattern
        Card(true,  BaronessJellybeanDelay);                // Phase 1 - Jellybean Spawn Delay
        Card(false, BaronessHeadTossStart);                 // Final Phase - Head Toss Pattern
        Card(true,  BaronessHeadTossDelay);                 // Final Phase - Head Toss Delay (subsequent)

        // Wally Warbles
        Card(false, FlyingBirdMainPatternStart);            // Phase 1 - Overall Pattern
        Card(false, FlyingBirdFloatDirection);              // Phase 1 - Float Direction
        Card(false, FlyingBirdGenericPatternStart);         // Phase 2 - Overall Pattern
        Card(false, FlyingBirdBirdDirection);               // Baby Bird - Baby Bird Direction
        Card(false, FlyingBirdRevivalPatternStart);         // Final Phase - Overall Pattern
        Card(false, FlyingBirdStretcherDirection);          // Final Phase - Stretcher Direction

        // Djimmi The Great
        Card(false, FlyingGenieTreasureAttack);             // Phase 1 - Treasure Chest Attack
        Card(false, FlyingGenieSwordPinkStart);             // Phase 1 - Sword Parry Pattern
        Card(false, FlyingGenieGemPinkStart);               // Phase 1 - Gem Parry Pattern
        Card(false, FlyingGenieSphinxPinkStart);            // Phase 1 - Sphinx Parry Pattern
        Card(false, FlyingGenieObeliskPatternStart);        // Phase 2 - Obelisk Pattern
        Card(false,  FlyingGeniePuppetShotPattern);          // Phase 4 - Puppet Shot Pattern

        // Beppi The Clown
        Card(false,  ClownBumperDelay);                      // Phase 1 - Bumper Dash Delay
        Card(false, ClownBumperCarDriftDirection);          // Phase 1 - Bumper Car Drift Direction
        Card(false, ClownDuckTypePatternString, ClownDuckTypePattern); // Phase 1 - Duck Type Pattern
        Card(false, ClownDogSpawnSet, ClownDogSpawnPosition); // Phase 2 - Dog Spawn Pattern
        Card(true,  ClownDogDelaySet, ClownDogDelay);       // Phase 2 - Dog Delay Pattern
        Card(false, ClownDogTypeSet, ClownDogType);         // Phase 2 - Dog Type Pattern
        Card(true,  ClownBalloonCoasterInitial);            // Phase 2 - Coaster Initial Delay
        Card(true,  ClownBalloonCoasterRepeat);             // Phase 2 - Coaster Repeat Delay
        Card(false, ClownHorseType);                        // Phase 3 - Horse Type
        Card(false, ClownHorseSide);                        // Phase 3 - Horse Side
        Card(true,  ClownHorseCoasterInitial);              // Phase 3 - Coaster Initial Delay
        Card(true,  ClownHorseCoasterRepeat);               // Phase 3 - Coaster Repeat Delay
        Card(true,  ClownSwingCoasterInitial);              // Phase 4 - Coaster Initial Delay
        Card(true,  ClownSwingCoasterRepeat);               // Phase 4 - Coaster Repeat Delay

        // Grim Matchstick
        Card(false, DragonMainPattern);                     // Phase 1 - Overall Pattern
        Card(false, DragonMainPeashot);                     // Phase 1 - Peashot Pattern
        Card(false, DragonMainMeteor);                      // Phase 1 - Meteor Pattern
        Card(false, DragonGeneric1Pattern);                 // Phase 2 - Overall Pattern
        Card(false, DragonGeneric1Peashot);                 // Phase 2 - Peashot Pattern
        Card(false, DragonGeneric1Meteor);                  // Phase 2 - Meteor Pattern
        Card(false, DragonGeneric2Pattern);                 // Phase 3 - Overall Pattern
        Card(false, DragonGeneric2Peashot);                 // Phase 3 - Peashot Pattern
        Card(false, DragonGeneric2Meteor);                  // Phase 3 - Meteor Pattern

        // Funfair Fever
        Card(false, FunfairCannonOrderDirection);           // Cannon - Cannonball Order Direction
        Card(true, FunfairCannonColorStart);               // Cannon - Cannonball Color Start
        Card(false, FunfairCannonMuzzleStart);              // Cannon - Cannonball Muzzle Start
        Card(false, FunfairHotdogSpawnStart);               // Hotdog - Hotdog Condiment Height
        Card(true, FunfairHotdogCondimentStart);           // Hotdog - Hotdog Condiment Type
        Card(true, FunfairHotdogSideStart);                // Hotdog - Hotdog Condiment Side
        Card(false,  FunfairHotdogDelayStart);               // Hotdog - Hotdog Condiment Delay
        Card(false,  FunfairBalloonDelayStart);              // Trampoline Tent Balloons - Balloon Delay Start
        Card(false,  FunfairBalloonHeightStart);             // Trampoline Tent Balloons - Balloon Height Start
        Card(true, FunfairBalloonColorStart);              // Trampoline Tent Balloons - Balloon Color Start
#if v1_0 || v1_1
        Card(false,  FunfairFairgroundBalloonDelayStart);    // Fairground Balloons - Balloon Delay Start
        Card(false,  FunfairFairgroundBalloonHeightStart);   // Fairground Balloons - Balloon Height Start
        Card(true, FunfairFairgroundBalloonColorStart);    // Fairground Balloons - Balloon Color Start
#endif

        // Mausoleum II
        Card(false, M.Id(Level.Mode.Normal, 1, M.GhostTypes));// Wave 1 - Ghost Type Pattern
        Card(false, M.Id(Level.Mode.Normal, 1, M.Positions));// Wave 1 - Spawn Position Pattern
        Card(false, M.Id(Level.Mode.Normal, 1, M.Delays));   // Wave 1 - Spawn Delay Pattern
        Card(false, M.Id(Level.Mode.Normal, 2, M.GhostTypes));// Wave 2 - Ghost Type Pattern
        Card(false, M.Id(Level.Mode.Normal, 2, M.Positions));// Wave 2 - Spawn Position Pattern
        Card(false, M.Id(Level.Mode.Normal, 2, M.Delays));   // Wave 2 - Spawn Delay Pattern
        Card(true,  M.Id(Level.Mode.Normal, 2, M.Direction));// Wave 2 - Circling Ghost Direction
        Card(false, M.Id(Level.Mode.Normal, 3, M.GhostTypes));// Wave 3 - Ghost Type Pattern
        Card(false, M.Id(Level.Mode.Normal, 3, M.Positions));// Wave 3 - Spawn Position Pattern
        Card(false, M.Id(Level.Mode.Normal, 3, M.Delays));   // Wave 3 - Spawn Delay Pattern
        Card(true,  M.Id(Level.Mode.Normal, 3, M.Direction));// Wave 3 - Circling Ghost Direction

        // Rumor Honeybottoms
        Card(false,  BeeGuardAttackDelay);                   // Phase 1 - Police Bee Attack Delay
        Card(false, BeeGenericPattern);                     // Phase 2 - Overall Pattern
        Card(false, BeeOrbsDirection);                      // Phase 2 - Orbs Direction
        Card(false, BeeTrianglesDirection);                 // Phase 2 - Triangles Direction
        Card(false, BeePlatform);                           // Platforms - Missing Platform

        // Dr. Kahl's Robot
        Card(false, RobotHeadHeight);                       // Phase 2 - Head Height
        Card(false, RobotGemColor);                         // Final Phase - Gem Color
        Card(false, RobotGemDuration);                      // Final Phase - Gem Attack Duration
        Card(false, RobotGemDelay);                         // Final Phase - Gem Attack Delay

        // Sally Stageplay
        Card(false, SallyMainPattern);                      // Phase 1 - Overall Pattern
        Card(false, SallyJumpType);                         // Phase 1 - Jump Type
        Card(false, SallyJumpCount);                        // Phase 1 - Jump Count
        Card(false,  SallyTeleportOffset);                   // Phase 1 - Teleport Offset
        Card(false, SallyPhase2Pattern);                    // Phase 2 - Overall Pattern
        Card(false, SallyAngelPattern, SallyAngelStart);    // Phase 3 - Angel Pattern

        // Werner Werman
        Card(false, MouseMainPattern);                      // Phase 1 - Overall Pattern
        Card(false, MouseCherryBomb);                       // Phase 1 - Cherry Bomb Pattern
        Card(false, MouseCatapult);                         // Phase 1 - Catapult Pattern
        Card(true,  MouseMoveMaxX);                         // Phase 1 - Move Max X
        Card(true,  MouseBrokenMoveMaxX);                   // Phase 2 - Move Max X
        Card(false, MouseBottlecapPattern, MouseBottlecapLeft, MouseBottlecapRight); // Phase 2 - Bottlecap Pattern
        Card(true,  MouseFullWallDelay);                    // Phase 2 - Full Wall Attack Delay
        Card(false, MouseCatPattern);                       // Phase 3 - Overall Pattern
        Card(true,  MouseGhostSpawnOrder);                  // Phase 3 - Ghost Spawn Order
        Card(true,  MouseGhostSpawnHeight);                 // Phase 3 - Ghost Spawn Height
        Card(false, MouseGhostAttackOrder);                 // Phase 3 - Ghost Attack Order
        Card(true,  MouseGhostAttackDelay);                 // Phase 3 - Ghost Attack Delay
        Card(false, MouseTilePattern);                      // Phase 3 - Falling Tile Pattern

        // Captain Brineybeard
        Card(false, PiratePhase2Overall, PiratePhase2OverallStart); // Phase 2 - Overall Pattern
        Card(false, PiratePhase3Overall, PiratePhase3OverallStart); // Phase 3 - Overall Pattern
        Card(false, PiratePhase4Overall);                   // Phase 4 - Overall Pattern
        Card(false, PiratePhase7Overall);                   // Phase 7 - Overall Pattern
        Card(false, PiratePhase1Gun);                       // Phase 1 - Gun Pattern
        Card(false, PiratePhase2Gun);                       // Phase 2 - Gun Pattern
        Card(false, PiratePhase3Gun);                       // Phase 3 - Gun Pattern
        Card(false, PiratePhase4Gun);                       // Phase 4 - Gun Pattern
        Card(false, PiratePhase5Gun);                       // Phase 5 - Gun Pattern
        Card(false, PiratePhase6Gun);                       // Phase 6 - Gun Pattern
        Card(false, PiratePhase7Gun);                       // Phase 7 - Gun Pattern
        Card(false,  PirateDogfishDelay);                    // Dogfish - Fish Delay

        // Cala Maria
        Card(false, MermaidMainPattern);                    // Phase 1 - Overall Pattern
        Card(false, MermaidGenericPattern);                 // Phase 2 - Overall Pattern
        Card(false, MermaidFishType);                       // Phase 1 - Fish Type
        Card(false, MermaidSummonOrder, MermaidSummonStart); // Phase 1 - Summon Order
#if !v1_0
        Card(true, MermaidSpreadPink);                     // Phase 1 - Spreadshot Parry Pattern
#endif
        Card(true,  MermaidRedFishPattern);                 // Phase 1 - Red Fish Attack Pattern
        Card(true, MermaidPufferfishPattern, MermaidPufferfishStart); // Phase 1 - Pufferfish Pattern
        Card(true,  MermaidPufferfishParry);                // Phase 1 - Pufferfish Parry Spacing
        Card(false, MermaidPillarStart);                    // Phase 3 - Pillar Positions
        Card(false,  MermaidPillarDelay);                    // Phase 3 - Yellow Dot Delay

        // Phantom Express
        Card(false, TrainPumpkinSide);                      // Main - Pumpkin Side
        Card(false, TrainStartingGhoul);                    // Lollipop Ghoul - Starting Ghoul

        // Perilous Piers
        Card(false, ShrimpPosition);                        // Shrimp - Spawn Position Pattern
        Card(false, ShrimpParry);                           // Shrimp - Parry Pattern
        Card(false, ShrimpDelay);                           // Shrimp - Spawn Delay Pattern
        Card(true,  ShrimpHorizontalSpeed);                 // Shrimp - Horizontal Launch Speed
        Card(true,  ShrimpVerticalSpeed);                   // Shrimp - Vertical Launch Speed

        // Mausoleum III
        Card(false, M.Id(Level.Mode.Hard, 1, M.GhostTypes)); // Wave 1 - Ghost Type Pattern
        Card(false, M.Id(Level.Mode.Hard, 1, M.Positions));  // Wave 1 - Spawn Position Pattern
        Card(false, M.Id(Level.Mode.Hard, 1, M.Delays));     // Wave 1 - Spawn Delay Pattern
        Card(false, M.Id(Level.Mode.Hard, 2, M.GhostTypes)); // Wave 2 - Ghost Type Pattern
        Card(false, M.Id(Level.Mode.Hard, 2, M.Positions));  // Wave 2 - Spawn Position Pattern
        Card(false, M.Id(Level.Mode.Hard, 2, M.Delays));     // Wave 2 - Spawn Delay Pattern
        Card(true,  M.Id(Level.Mode.Hard, 2, M.Direction));  // Wave 2 - Circling Ghost Direction
        Card(true,  M.Id(Level.Mode.Hard, 2, M.AngleA));     // Wave 2 - Big Ghost Split A Angle
        Card(true,  M.Id(Level.Mode.Hard, 2, M.DistanceA));  // Wave 2 - Big Ghost Split A Distance
        Card(true,  M.Id(Level.Mode.Hard, 2, M.AngleB));     // Wave 2 - Big Ghost Split B Angle
        Card(true,  M.Id(Level.Mode.Hard, 2, M.DistanceB));  // Wave 2 - Big Ghost Split B Distance
        Card(false, M.Id(Level.Mode.Hard, 3, M.GhostTypes)); // Wave 3 - Ghost Type Pattern
        Card(false, M.Id(Level.Mode.Hard, 3, M.Positions));  // Wave 3 - Spawn Position Pattern
        Card(false, M.Id(Level.Mode.Hard, 3, M.Delays));     // Wave 3 - Spawn Delay Pattern
        Card(true,  M.Id(Level.Mode.Hard, 3, M.Direction));  // Wave 3 - Circling Ghost Direction
        Card(true,  M.Id(Level.Mode.Hard, 3, M.AngleA));     // Wave 3 - Big Ghost Split A Angle
        Card(true,  M.Id(Level.Mode.Hard, 3, M.DistanceA));  // Wave 3 - Big Ghost Split A Distance
        Card(true,  M.Id(Level.Mode.Hard, 3, M.AngleB));     // Wave 3 - Big Ghost Split B Angle
        Card(true,  M.Id(Level.Mode.Hard, 3, M.DistanceB));  // Wave 3 - Big Ghost Split B Distance

        // King Dice
        Card(false, DiceHeart1);                            // Board - Heart Position 1
        Card(false, DiceHeart2);                            // Board - Heart Position 2
        Card(false, DiceHeart3);                            // Board - Heart Position 3

        // Chips Bettigan
        Card(false, DiceChipsPattern);                      // Chips Bettigan - Attack Pattern

        // Mr. Wheezy
        Card(false, DiceCigarSpit);                         // Mr. Wheezy - Spit Attack Count

        // Pip and Dot
        Card(false, DiceDominoOverall);                     // Pip and Dot - Overall Pattern
        Card(true, DiceDominoAngle);                       // Pip and Dot - Diamond Angle Pattern
        Card(false, DiceDominoDirection);                   // Pip and Dot - Diamond Direction Pattern
        Card(false, DiceDominoParry);                       // Pip and Dot - Diamond Parry Pattern
        Card(true,  DiceDominoDiamondDelay);                // Pip and Dot - Diamond Recovery Delay
        Card(true,  DiceDominoBirdDelay);                   // Pip and Dot - Bird Recovery Delay

        // Hopus Pocus
        Card(false, DiceRabbitPattern);                     // Hopus Pocus - Overall Pattern
        Card(false, DiceRabbitParrySide);                   // Hopus Pocus - Parry Side

        // Pirouletta
        Card(false, DiceRouletteOverall);                   // Pirouletta - Overall Pattern
        Card(false, DiceRouletteTwirl);                     // Pirouletta - Twirl Amount

        // Mr. Chimes
        Card(false, DiceMemoryCardSet);                     // Mr. Chimes - Card Sequence
        Card(false, DiceMemoryAnglePattern, DiceMemoryAngleStart); // Mr. Chimes - Angle Pattern
        Card(false, DiceMemoryAngle);                       // Mr. Chimes - Angle
        Card(true,  DiceMemoryMaxCount);                    // Mr. Chimes - Bounce Count
        Card(true,  DiceMemoryAngleAdd);                    // Mr. Chimes - Angle Addition
        Card(true,  DiceMemoryShotDelay);                   // Mr. Chimes - Shot Delay

        // The Devil
        Card(false, DevilPhase1PatternStart);               // Phase 1 - Overall Pattern
        Card(false, DevilPhase1HeadFirst);                  // Phase 1 - First Head Attack
        Card(true,  DevilPhase1ClapDelay);                  // Phase 1 - Clap Delay
        Card(false, DevilPhase1DragonLeft);                 // Phase 1 - Dragon Side
        Card(false,  DevilPhase1SpiderOffsetStart);          // Phase 1 - Spider Offset Start
        Card(true,  DevilPhase1SpiderDelay);                // Phase 1 - Spider Delay
        Card(false, DevilPhase1SpiderHopCount);             // Phase 1 - Spider Hop Count
        Card(false, DevilPhase1PitchforkOrder, DevilPhase1PitchforkType); // Phase 1 - Pitchfork Attacks
        Card(true,  DevilPhase1BouncerParryIndex);          // Phase 1 - Bouncer Parryable #
        Card(true,  DevilPhase1RingParryIndex);             // Phase 1 - Ring Parryable #
        Card(true,  DevilPhase1BouncerDelay);               // Phase 1 - Bouncer Delay
        Card(true,  DevilPhase1RingDelay);                  // Phase 1 - Ring Delay
        Card(false, DevilPhase1BouncerAngleStart);          // Phase 1 - Bouncer Angle
        Card(true,  DevilPhase1PinwheelAngleStart);         // Phase 1 - Pinwheel Angle
        Card(true,  DevilPhase1RingAngleStart);             // Phase 1 - Ring Angle
        Card(true, DevilPhase1ImpSide);                    // Phase 1 - Imp Starting Side
        Card(true,  DevilPhase1ImpPeek);                    // Phase 1 - Imp Peek Animation
        Card(false, DevilPhase2PatternStart);               // Phase 2 - Overall Pattern
        Card(true, DevilPhase2BombLeft);                   // Phase 2 - Bomb Side
        Card(false, DevilPhase2PlatformRiseStart);          // Phase 2 - Platform Rise Order Start
        Card(true,  DevilPhase2PlatformRiseDelay);          // Phase 2 - Platform Rise Delay
        Card(false, DevilPhase3SkullType);                  // Phase 3 - Skull Pink Sequence Start
#if v1_3

        // Glumstone The Giant
        Card(false, OldManMainPattern);                     // Phase 1 - Overall Pattern
        Card(false, OldManCauldronHeight);                  // Phase 1 - Cauldron Height Pattern
        Card(false, OldManCauldronParry);                   // Phase 1 - Cauldron Parry Pattern
        Card(true,  OldManCauldronOffset);                  // Phase 1 - Cauldron Horizontal Offset
        Card(true,  OldManGeese);                           // Phase 1 - Geese Spawn Pattern
        Card(false, OldManPlatformRemoval);                 // Phase 1 - Platform Removal Order
        Card(false, OldManPlatformMovement);                // Phase 1 - Platform Movement Pattern
        Card(true,  OldManPlatformMovementDelay);           // Phase 1 - Platform Movement Delay
        Card(true, OldManClimberPosition);                 // Phase 1 - Climbing Gnome Spawn Position
        Card(true,  OldManClimberDelay);                    // Phase 1 - Climbing Gnome Spawn Delay
        Card(true, OldManGroundPosition);                  // Phase 1 - Ground Gnome Spawn Position
        Card(true,  OldManGroundDelay);                     // Phase 1 - Ground Gnome Spawn Delay
        Card(true,  GroundShot(2));                         // Phase 1 - Ground Gnome Shot Pattern — Far Left
        Card(true,  GroundShot(6));                         // Phase 1 - Ground Gnome Shot Pattern — Left
        Card(true,  GroundShot(10));                        // Phase 1 - Ground Gnome Shot Pattern — Middle
        Card(true,  GroundShot(14));                        // Phase 1 - Ground Gnome Shot Pattern — Right
        Card(true,  GroundShot(18));                        // Phase 1 - Ground Gnome Shot Pattern — Far Right
        Card(true,  GroundParry(2));                        // Phase 1 - Ground Gnome Parry Pattern — Far Left
        Card(true,  GroundParry(6));                        // Phase 1 - Ground Gnome Parry Pattern — Left
        Card(true,  GroundParry(10));                       // Phase 1 - Ground Gnome Parry Pattern — Middle
        Card(true,  GroundParry(14));                       // Phase 1 - Ground Gnome Parry Pattern — Right
        Card(true,  GroundParry(18));                       // Phase 1 - Ground Gnome Parry Pattern — Far Right
        Card(true,  OldManSpikeRecovery);                   // Phase 1 - Ground Spike Recovery Delay
        Card(false, OldManPuppetBallSide);                  // Phase 2 - Ball Starting Side
        Card(false, OldManPuppetLeft);                      // Phase 2 - Left Puppet Position
        Card(false, OldManPuppetRight);                     // Phase 2 - Right Puppet Position
        Card(false, OldManGnomePosition);                   // Phase 2 - Gnome Spawn Position
        Card(false, OldManGnomeParry);                      // Phase 2 - Gnome Parry Pattern
        Card(true,  OldManGnomeHeight);                     // Phase 2 - Gnome Jump Height
        Card(true,  OldManGnomeDelay);                      // Phase 2 - Gnome Spawn Delay
        Card(false, OldManBossSide);                        // Phase 3 - Boss Starting Direction
        Card(false, OldManTargets);                         // Phase 3 - Platform Target Pattern
        Card(false,  OldManBeforeBell);                      // Phase 3 - Platforms Before Bell
        Card(true,  OldManShotDelay);                       // Phase 3 - Shot Delay
        Card(true,  OldManRecovery);                        // Phase 3 - Platform Recovery Delay
        Card(true, OldManScubaSide);                       // Phase 3 - Scuba Gnome Starting Side
        Card(true,  OldManDartSpeed);                       // Phase 3 - Scuba Gnome Dart Speed
        Card(true, OldManDartParry);                       // Phase 3 - Scuba Gnome Parry Pattern
        Card(true,  OldManScubaDelay);                      // Phase 3 - Scuba Gnome Spawn Delay

        // Mortimer Freeze
        Card(false, SnowPhase1Pattern);                     // Phase 1 - Overall Pattern
        Card(false, SnowPhase1Position);                    // Phase 1 - Cones Attack Position
        Card(true,  SnowRecovery);                          // Phase 1 - Attack Recovery Delay
        Card(true,  SnowConesMovement);                     // Phase 1 - Cones Movement Pattern
        Card(false, SnowCardCount);                         // Phase 1 - Card Count
        Card(false, SnowCardParry);                         // Phase 1 - Card Parry Pattern
        Card(false, SnowPhase2Pattern);                     // Phase 2 - Yeti Pattern
        Card(false, SnowFridge);                            // Phase 2 - Fridge Ice Cube Pattern
        Card(false, SnowPillar);                            // Phase 2 - Ice Pillar Position
        Card(false, SnowPhase3Yeti);                        // Phase 3 - Yeti Pattern
        Card(true, SnowBatParry);                          // Phase 3 - Bat Parry Pattern
        Card(true,  SnowBatPosition);                       // Phase 3 - Bat Attack Position
        Card(true,  SnowBatHeight);                         // Phase 3 - Bat Attack Height
        Card(true,  SnowBatWidth);                          // Phase 3 - Bat Attack Width
        Card(true,  SnowBatArc);                            // Phase 3 - Bat Attack Arc
        Card(true,  SnowBatSide);                           // Phase 3 - Bat Attack Side
        Card(true,  SnowBatDelay);                          // Phase 3 - Bat Attack Delay
        Card(true,  SnowBatSpeed);                          // Phase 3 - Bat Launch Speed Multiplier
        Card(true,  SnowBatAngle);                          // Phase 3 - Bat Launch Angle Offset
        Card(false, SnowPhase3Pattern);                     // Phase 3 - Overall Pattern
        Card(false, SnowSide);                              // Phase 3 - Boss Starting Side
        Card(false, SnowRotation);                          // Phase 3 - Platform Rotation Direction
        Card(true,  SnowOrientation);                       // Phase 3 - Switch Orientation Pattern
        Card(true,  SnowBucketTarget);                      // Phase 3 - Bucket Target Pattern
        Card(false, SnowBucketPink);                        // Phase 3 - Bucket Parry Pattern
        Card(true,  SnowEyeDelay);                          // Phase 3 - Eye Initial Beam Delay
        Card(true,  SnowShardAngle);                        // Phase 3 - Shard Angle Pattern

        // The Howling Aces
        Card(true,  AirAttackDelay);                        // Phase 1 - Attack Delay
        Card(false, AirAttackType);                         // Phase 1 - Attack Type
        Card(false, AirParachuteSide);                      // Phase 1 - Attack Side
        Card(false, AirParachutePink);                      // Phase 1 - Parachute Parry Pattern
        Card(false, AirTerrierRotation);                    // Phase 2 - Terrier Rotation
        Card(false, AirLaserPattern);                       // Phase 3 - Laser Pattern

        // Esther Winchester
        Card(false, CowboyCartPattern, CowboyCartStart);    // Phase 1 - Cart Attack Pattern
        Card(false, CowboySnakeShotCount, CowboySnakeShotCountStart); // Phase 1 - Snake Shot Count
        Card(true,  CowboySnakeOffset, CowboySnakeOffsetStart); // Phase 1 - Snake Offset
        Card(true,  CowboySnakeWidth, CowboySnakeWidthStart); // Phase 1 - Snake Width
        Card(true,  CowboyBackshotDelay, CowboyBackshotDelayStart); // Phase 1 - Backshot Spawn Delay
        Card(true,  CowboyBackshotHigh, CowboyBackshotHighStart); // Phase 1 - Backshot High Position
        Card(true,  CowboyBackshotLow, CowboyBackshotLowStart); // Phase 1 - Backshot Low Position
        Card(true,  CowboyBackshotAnticipation, CowboyBackshotAnticipationStart); // Phase 1 - Backshot Anticipation
        Card(false, CowboyBackshotParry);                   // Phase 1 - Backshot Bullet Parry
        Card(true, CowboyBirdLanding, CowboyBirdLandingStart); // Phase 1 - Bird Landing Position
        Card(true,  CowboyBirdDelay);                       // Phase 1 - Bird Spawn Delay
        Card(false, CowboyPhase2Pattern);                   // Phase 2 - Overall Pattern
        Card(true,  CowboyRicochetDelay);                   // Phase 2 - Ricochet Delay
        Card(true,  CowboyRicochetPosition);                // Phase 2 - Ricochet Position
        Card(true,  CowboyRicochetSpeed);                   // Phase 2 - Ricochet Speed
        Card(false, CowboyRicochetParry);                   // Phase 2 - Ricochet Parry
        Card(false, CowboySausageParry);                    // Phase 3 - Sausage Bullet Parry
        Card(false,  CowboySausageHeightTiming);             // Phase 3 - Sausage Height Timing
        Card(true, CowboyBeanPosition);                    // Phase 3 - Bean Position Pattern
        Card(true,  CowboyBeanGroupDelay);                  // Phase 3 - Bean Group Delay
        Card(true,  CowboyBeanExtend);                      // Phase 3 - Bean Extend Timer
        Card(false, CowboyCanBulletCount);                  // Phase 4 - Can Bullet Count
        Card(false, CowboyCanParry);                        // Phase 4 - Can Bullet Parry

        // The Moonshine Mob
        Card(false, RumSpiderFirstAction);                  // Phase 1 - Spider First Action
        Card(false, RumSpiderPosition);                     // Phase 1 - Spider Position
        Card(false, RumSpiderAction);                       // Phase 1 - Spider Action
        Card(true,  RumSpiderActionPosition);               // Phase 1 - Spider Action Position
        Card(false, RumMinePlacement);                      // Phase 1 - Mine Placement
        Card(false, RumSnoutPosition);                      // Phase 3 - Snout Position
        Card(false, RumSnoutAction);                        // Phase 3 - Snout Action

        // Chef Saltbaker
        Card(false, SaltTablePattern);                      // Phase 1 - Table Pattern
        Card(false, SaltMainPattern);                       // Phase 1 - Overall Pattern
        Card(true,  SaltBerryX);                            // Phase 1 - Strawberry Spawn Position
        Card(true,  SaltBerryDelay);                        // Phase 1 - Strawberry Delay
        Card(true,  SaltSugarWave);                         // Phase 1 - Sugarcube Trajectory
        Card(true,  SaltSugarDelay);                        // Phase 1 - Sugarcube Delay
        Card(false, SaltSugarParry);                        // Phase 1 - Sugarcube Parry Pattern
        Card(true, SaltLimeHeight);                        // Phase 1 - Lime Height
        Card(true,  SaltLimeDelay);                         // Phase 1 - Lime Delay
        Card(true,  SaltDoughJump);                         // Phase 1 - Dough Trajectory
        Card(true,  SaltDoughDelay);                        // Phase 1 - Dough Delay
        Card(false, SaltShaker);                            // Phase 2 - Starting Shaker
        Card(false, SaltShakerDirection);                   // Phase 2 - Shaker Firing Direction
        Card(false, SaltShakerParry);                       // Phase 2 - Shaker Parry Pattern
        Card(false, SaltMintCount);                         // Phase 2 - Mint Leaf Count
        Card(true,  SaltMintOffset);                        // Phase 2 - Mint Leaf Position
        Card(false, SaltSawSide);                           // Phase 3 - Saw Direction
        Card(false, SaltBounce);                            // Phase 3 - Bounce Direction
        Card(false, SaltPlatforms);                         // Phase 4 - Platform Position Pattern
        Card(false, SaltSize);                              // Phase 4 - Platform Size Pattern
        Card(false,  SaltTransition);                        // Phase 4 - Transition Platform Side
        Card(true,  SaltHeart);                             // Phase 4 - Heart Bounce Angle

        // Angel and Devil
        Card(false, GraveyardRng.BeforeBeam);               // Shared - Attacks Before Beam
        Card(false, GraveyardRng.Left.Count);               // Left Side - Projectile Count Pattern
        Card(false, GraveyardRng.Left.Parry);               // Left Side - Projectile Parry Pattern
        Card(true,  GraveyardRng.Left.Angle);               // Left Side - Projectile Angle Pattern
        Card(false, GraveyardRng.Left.Delay);               // Left Side - Projectile Delay
        Card(true,  GraveyardRng.Left.VolleyRecovery);      // Left Side - Projectile Recovery Delay
        Card(true,  GraveyardRng.Left.BeamSpeed);           // Left Side - Beam Speed
        Card(true,  GraveyardRng.Left.BeamRecovery);        // Left Side - Beam Recovery Delay
        Card(false, GraveyardRng.Right.Count);              // Right Side - Projectile Count Pattern
        Card(false, GraveyardRng.Right.Parry);              // Right Side - Projectile Parry Pattern
        Card(true,  GraveyardRng.Right.Angle);              // Right Side - Projectile Angle Pattern
        Card(false, GraveyardRng.Right.Delay);              // Right Side - Projectile Delay
        Card(true,  GraveyardRng.Right.VolleyRecovery);     // Right Side - Projectile Recovery Delay
        Card(true,  GraveyardRng.Right.BeamSpeed);          // Right Side - Beam Speed
        Card(true,  GraveyardRng.Right.BeamRecovery);       // Right Side - Beam Recovery Delay
#endif
    }

    private static void Card(bool advanced, params string[] ids) {
        foreach (string id in ids) Cards.Add(id, advanced);
    }

#if v1_3
    private static string GroundShot(int slot) => OldManGroundPatternId(slot, parry: false);
    private static string GroundParry(int slot) => OldManGroundPatternId(slot, parry: true);
#endif

    internal static bool IsAdvanced(RngSpot spot) {
        return spot != null && Cards.TryGetValue(spot.Id, out bool advanced) && advanced;
    }

    internal static bool IsHidden(RngSpot spot) {
        return !Settings.ShowMoreRngControls.Value && IsAdvanced(spot);
    }
}
