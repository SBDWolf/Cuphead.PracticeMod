using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;
using BlimpPhase = LevelProperties.FlyingBlimp.States;

namespace BepInEx.CupheadPracticeMod.Rng;

/// <summary>
/// What kind of randomness a spot controls. The shape decides which editor the menu shows
/// and which overrides the game allows while staying 100% faithful to vanilla.
/// </summary>
internal enum RngShape {
    /// <summary>A fixed cyclic list whose random start position is re-rolled per fight (or per PatternString init).</summary>
    StartPool,

    /// <summary>An independent random pick that happens every time an attack/event fires.</summary>
    Choice,

    /// <summary>A numeric value drawn from a range.</summary>
    Float
}

/// <summary>Which editor the menu uses for a spot. Derived keeps the flag-based default;
/// the explicit kinds exist so a setting can use a different UI per difficulty (each
/// difficulty's definition names its own).</summary>
internal enum RngUi {
    /// <summary>Derive the editor from the spot's shape and flags.</summary>
    Derived,

    /// <summary>The plain radio list, never inside a compound card.</summary>
    Radio,

    /// <summary>The shotgun-style card: one pattern pick plus a "Start at" radio.</summary>
    CompoundStart,

    /// <summary>The candy-corn card: a per-event pattern pick plus a walked start index.</summary>
    IndexedPattern,

    /// <summary>Per-round compound blocks (the UFO pattern style).</summary>
    SequenceCompound
}

/// <summary>The type badge shown on a spot card; derived from the shape unless a spot overrides it.</summary>
internal enum RngBadgeKind {
    /// <summary>The random start of a fixed cycle.</summary>
    Start,

    /// <summary>Re-rolled independently on every attack.</summary>
    PerAttack,

    /// <summary>Decided once per fight.</summary>
    Once,

    /// <summary>One ordered list is picked per fight and then walked; a companion pick
    /// chooses which attack comes first inside it.</summary>
    Order,

    /// <summary>A start position into a fixed cycle, re-rolled on every round of the
    /// attack - the round then plays the cycle from there.</summary>
    CyclePerRound,

    /// <summary>A whole sequence (and where it starts) re-rolled on every round of the
    /// attack.</summary>
    Sequence,

    /// <summary>A start position the game can only roll for part of the list; the radio
    /// list shows the rest grayed out and unselectable.</summary>
    Restricted,

    /// <summary>A per-pass pattern pick plus a once-per-fight walked index (the candy
    /// corn's turn driver).</summary>
    IndexedPattern
}

internal sealed class RngOption {
    public readonly string Label;
    public readonly int Value;
    public readonly bool Selectable;

    /// <summary>Per-column label texts for multi-column radio rows; null when the option
    /// renders as the plain Label string. Columns are drawn as separate texts inside
    /// fixed-width rects so they line up across rows in any (proportional) font.</summary>
    public readonly string[] Columns;

    public RngOption(string label, int value, bool selectable = true) {
        Label = label;
        Value = value;
        Selectable = selectable;
    }

    /// <summary>The label of a column option is its " / "-joined form (used by summaries
    /// and previews); the radio row draws the columns individually.</summary>
    public RngOption(string[] columns, int value, bool selectable = true) {
        Columns = columns;
        Label = string.Join(" / ", columns);
        Value = value;
        Selectable = selectable;
    }
}

internal struct RngFloatRange {
    public float Min;
    public float Max;
    public float Step;
    public float Default;
    public bool WholeNumbers;

    public RngFloatRange(float min, float max, float step, float @default, bool wholeNumbers = false) {
        Min = min;
        Max = max;
        Step = step;
        Default = @default;
        WholeNumbers = wholeNumbers;
    }
}

/// <summary>
/// One controllable RNG point. Options are enumerated from the game's own data
/// (LevelProperties.*) so labels and counts can never drift from what the game uses.
/// </summary>
internal sealed class RngSpot {
    public readonly string Id;
    public readonly string Group;
    // Some attacks occur in a later phase on Simple.
    public string SimpleGroup;
    public readonly string Label;
    public readonly RngShape Shape;

    /// <summary>True when the game's data differs per difficulty, so config is stored per difficulty.</summary>
    public readonly bool PerDifficulty;

    /// <summary>True when the consumer advances the index (+1 % length) before using it.</summary>
    public readonly bool PreIncrement;

    public readonly Func<Level.Mode, RngOption[]> Options;
    // Optional label for a retired selection still active in a saved profile.
    public Func<int, string> LegacySelectionLabel;
    public readonly Func<Level.Mode, RngFloatRange> FloatRange;
    public readonly string Hint;

    /// <summary>Optional extra availability rule (e.g. hide on difficulties where the attack never runs).</summary>
    public Func<Level.Mode, bool> Available;

    /// <summary>
    /// True when vanilla re-rolls this spot on every occurrence of its attack (parryable
    /// flame, bomb side, hop count...). Pinning such a spot to one value repeats that
    /// outcome, which vanilla itself can produce per attack but not as a constant
    /// sequence.
    /// </summary>
    public bool PerEvent {
        get; set;
    }

    /// <summary>True for per-event spots whose roll happens exactly once per fight (the
    /// Baroness miniboss picks, the waffle's path). They use the same cycler editor,
    /// with plans hidden because only the first step would ever run.</summary>
    public bool OncePerFight {
        get; set;
    }

    /// <summary>Optional badge override; derived from the shape when unset.</summary>
    public RngBadgeKind? Badge {
        get; set;
    }

    /// <summary>Restricts this definition to one difficulty. Per-difficulty settings whose
    /// UI or options differ per difficulty are defined as separate per-difficulty spots;
    /// PerDifficulty definitions are expanded into one OnlyFor variant per difficulty
    /// automatically.</summary>
    public Level.Mode? OnlyFor {
        get; set;
    }

    /// <summary>Explicit editor for this definition's Simple variant; Derived keeps the
    /// flag-based default.</summary>
    public RngUi? UiEasy {
        get; set;
    }

    /// <summary>Explicit editor for this definition's Regular variant.</summary>
    public RngUi? UiNormal {
        get; set;
    }

    /// <summary>Explicit editor for this definition's Expert variant.</summary>
    public RngUi? UiHard {
        get; set;
    }

    /// <summary>The editor this spot uses on a difficulty: the definition's per-difficulty
    /// choice, or the flag-based default.</summary>
    public RngUi UiFor(Level.Mode mode) {
        switch (mode) {
            case Level.Mode.Easy:
                return UiEasy ?? RngUi.Derived;
            case Level.Mode.Hard:
                return UiHard ?? RngUi.Derived;
            default:
                return UiNormal ?? RngUi.Derived;
        }
    }

    /// <summary>When set, this spot is edited together with the referenced secondary spot
    /// in one compound card instead of two standalone cards.</summary>
    public string CompoundWith;

    /// <summary>Optional second independent start in the same ordered list.</summary>
    public string CompoundSecondStart;

    /// <summary>True when this spot is edited inside its primary's compound card and gets
    /// no card of its own.</summary>
    public bool CompoundSecondary;

    /// <summary>For compound primaries: builds the referenced secondary's start options
    /// for a chosen primary option (the secondary's own options depend on that choice).</summary>
    public Func<Level.Mode, int, RngOption[]> CompoundStartOptions;

    /// <summary>Compound card group labels; defaults keep the pitchfork's wording.</summary>
    public string CompoundPrimaryLabel;
    public string CompoundSecondaryLabel;

    /// <summary>True when this per-event spot's plan steps render as collapsible radio
    /// lists over an ordered cycle (the jump-pattern style) instead of cyclers.</summary>
    public bool RadioPlan;

    /// <summary>True when the spot's card offers the paste box + Fill button (the
    /// Honeybottoms platform rows). The stored steps are the rows in encounter order
    /// (bottom-up); the runtime hook maps them onto the game's generation order.</summary>
    public bool PasteSteps {
        get; set;
    }

    /// <summary>Optional per-step maximum option index (inclusive) for plan steps, e.g. the
    /// Honeybottoms platform rows alternating between 3 and 4 platforms. The index is the
    /// row's encounter position (0 = the first row seen). null = every step accepts all
    /// options.</summary>
    public Func<int, int> StepMaxIndex;

    public RngSpot(
        string id,
        string group,
        string label,
        RngShape shape,
        bool perDifficulty,
        bool preIncrement,
        Func<Level.Mode, RngOption[]> options,
        string hint
    ) : this(id, group, label, shape, perDifficulty, preIncrement, options, null, hint) {
    }

    public RngSpot(
        string id,
        string group,
        string label,
        RngShape shape,
        bool perDifficulty,
        Func<Level.Mode, RngFloatRange> floatRange,
        string hint
    ) : this(id, group, label, shape, perDifficulty, false, null, floatRange, hint) {
    }

    private RngSpot(
        string id,
        string group,
        string label,
        RngShape shape,
        bool perDifficulty,
        bool preIncrement,
        Func<Level.Mode, RngOption[]> options,
        Func<Level.Mode, RngFloatRange> floatRange,
        string hint
    ) {
        Id = id;
        Group = group;
        Label = label;
        Shape = shape;
        PerDifficulty = perDifficulty;
        PreIncrement = preIncrement;
        Options = options;
        FloatRange = floatRange;
        Hint = hint;
    }

    public string Key(Level.Mode mode) {
        return PerDifficulty ? Id + "@" + ModeKey(mode) : Id;
    }

    public bool IsCompoundSequence(Level.Mode mode) {
        return !string.IsNullOrEmpty(CompoundWith) &&
            (UiFor(mode) == RngUi.SequenceCompound || (UiFor(mode) == RngUi.Derived && PerEvent));
    }

    public bool IsAvailable(Level.Mode mode) {
        if (OnlyFor.HasValue && OnlyFor.Value != mode) {
            return false;
        }
        return Available == null || Available(mode);
    }

    /// <summary>A per-difficulty variant of a PerDifficulty definition: same setting and
    /// config key, its own UI kind.</summary>
    public RngSpot(RngSpot source, Level.Mode onlyFor) {
        Id = source.Id;
        Group = onlyFor == Level.Mode.Easy ? source.SimpleGroup ?? source.Group : source.Group;
        Label = source.Label;
        Shape = source.Shape;
        PerDifficulty = source.PerDifficulty;
        PreIncrement = source.PreIncrement;
        Options = source.Options;
        LegacySelectionLabel = source.LegacySelectionLabel;
        FloatRange = source.FloatRange;
        Hint = source.Hint;
        Available = source.Available;
        PerEvent = source.PerEvent;
        OncePerFight = source.OncePerFight;
        Badge = source.Badge;
        UiEasy = source.UiEasy;
        UiNormal = source.UiNormal;
        UiHard = source.UiHard;
        CompoundWith = source.CompoundWith;
        CompoundSecondStart = source.CompoundSecondStart;
        CompoundSecondary = source.CompoundSecondary;
        CompoundStartOptions = source.CompoundStartOptions;
        CompoundPrimaryLabel = source.CompoundPrimaryLabel;
        CompoundSecondaryLabel = source.CompoundSecondaryLabel;
        RadioPlan = source.RadioPlan;
        PasteSteps = source.PasteSteps;
        StepMaxIndex = source.StepMaxIndex;
        OnlyFor = onlyFor;
    }

    /// <summary>The fight (first id segment) a spot belongs to ("Devil/Phase1/PatternStart" becomes "Devil").</summary>
    public string StageId {
        get { return RngSpots.StageOf(Id); }
    }

    public static string ModeKey(Level.Mode mode) {
        switch (mode) {
            case Level.Mode.Easy:
                return "easy";
            case Level.Mode.Hard:
                return "hard";
            default:
                return "normal";
        }
    }
}

internal static class RngSpots {
    // The Devil — Phase 1 (Sitting Devil)
    public const string DevilPhase1PatternStart = "Devil/Phase1/PatternStart";
    public const string DevilPhase1HeadFirst = "Devil/Phase1/HeadFirst";
    public const string DevilPhase1ClapDelay = "Devil/Phase1/ClapDelay";
    public const string DevilPhase1DragonLeft = "Devil/Phase1/DragonLeft";
    public const string DevilPhase1SpiderOffsetStart = "Devil/Phase1/SpiderOffsetStart";
    public const string DevilPhase1SpiderDelay = "Devil/Phase1/SpiderDelay";
    public const string DevilPhase1SpiderHopCount = "Devil/Phase1/SpiderHopCount";
    public const string DevilPhase1PitchforkOrder = "Devil/Phase1/PitchforkOrder";
    public const string DevilPhase1PitchforkType = "Devil/Phase1/PitchforkType";
    public const string DevilPhase1BouncerParryIndex = "Devil/Phase1/BouncerParryIndex";
    public const string DevilPhase1RingParryIndex = "Devil/Phase1/RingParryIndex";
    public const string DevilPhase1BouncerDelay = "Devil/Phase1/BouncerDelay";
    public const string DevilPhase1RingDelay = "Devil/Phase1/RingDelay";
    public const string DevilPhase1BouncerAngleStart = "Devil/Phase1/BouncerAngleStart";
    public const string DevilPhase1PinwheelAngleStart = "Devil/Phase1/PinwheelAngleStart";
    public const string DevilPhase1RingAngleStart = "Devil/Phase1/RingAngleStart";
    public const string DevilPhase1ImpSide = "Devil/Phase1/ImpSide";
    public const string DevilPhase1ImpPeek = "Devil/Phase1/ImpPeek";

    // The Devil — Phase 2 (Giant Head)
    public const string DevilPhase2PatternStart = "Devil/Phase2/PatternStart";
    public const string DevilPhase2BombLeft = "Devil/Phase2/BombLeft";
    public const string DevilPhase2PlatformRiseStart = "Devil/Phase2/PlatformRiseStart";
    public const string DevilPhase2PlatformRiseDelay = "Devil/Phase2/PlatformRiseDelay";

    // The Devil — Phase 3 (Hands)
    public const string DevilPhase3SkullType = "Devil/Phase3/SkullType";

    // Ribby & Croaks — Phase 1 (frogs)
    public const string FrogsPhase1PatternStart = "Frogs/Phase1/PatternStart";
    public const string FrogsPhase1FirefliesPattern = "Frogs/Phase1/FirefliesPattern";

    // Ribby & Croaks — Final (slot machine; the fight never reaches this phase on Simple)
    public const string FrogsFinalSlotMode = "Frogs/Final/SlotMode";
    public const string FrogsFinalBisonLaserSide = "Frogs/Final/BisonLaserSide";

    // Goopy Le Grande — jump attack sequence
    public const string SlimeJumpCount = "Slime/Jump/Count";
    public const string SlimeJumpPatternStart = "Slime/Jump/PatternStart";

    // The Root Pack — Carrot phase
    public const string VeggiesCarrotCount = "Veggies/Carrot/Count";
    public const string VeggiesCarrotPosition = "Veggies/Carrot/Position";
    public const string VeggiesCarrotIdleDelay = "Veggies/Carrot/IdleDelay";

    // The Root Pack — Onion phase (the fight skips the onion on Simple)
    public const string VeggiesOnionTearPattern = "Veggies/Onion/TearPattern";
    public const string VeggiesOnionTearDelayLeft = "Veggies/Onion/TearDelayLeft";
    public const string VeggiesOnionTearDelayRight = "Veggies/Onion/TearDelayRight";
    public const string VeggiesOnionPinkCadenceLeft = "Veggies/Onion/PinkCadenceLeft";
    public const string VeggiesOnionPinkCadenceRight = "Veggies/Onion/PinkCadenceRight";

    // Hilda Berg (each difficulty runs two Generic blimp phases plus, on Regular, a
    // coin-flip Sagittarius-or-Gemini constellation phase)
    public const string FlyingBlimpGeneric1PatternStart = "FlyingBlimp/Generic1/PatternStart";
    public const string FlyingBlimpGeneric2PatternStart = "FlyingBlimp/Generic2/PatternStart";
    public const string FlyingBlimpConstellation = "FlyingBlimp/Constellation/Type";

    // Hilda Berg — final moon phase (Regular and Expert only)
    public const string FlyingBlimpMoonStarPositions = "FlyingBlimp/Moon/StarPositions";
    public const string FlyingBlimpMoonStarPositionsStart = "FlyingBlimp/Moon/StarPositionsStart";
    public const string FlyingBlimpMoonStarTypes = "FlyingBlimp/Moon/StarTypes";
    public const string FlyingBlimpMoonStarTypesStart = "FlyingBlimp/Moon/StarTypesStart";
    public const string FlyingBlimpMoonStarSpeed = "FlyingBlimp/Moon/StarSpeed";
    public const string FlyingBlimpMoonUfoPattern = "FlyingBlimp/Moon/UfoPattern";
    public const string FlyingBlimpMoonUfoStart = "FlyingBlimp/Moon/UfoStart";

    // Forest Follies (run 'n gun; platforming stages always run on Normal)
    public const string ForestFolliesAcornSide = "ForestFollies/Acorn/SideStart";
    public const string ForestFolliesAcornHeight = "ForestFollies/Acorn/HeightStart";

    // Cagney Carnation (the phase cycles have start rolls on Regular only; the Easy and
    // Expert cycles are single-entry)
    public const string FlowerMainPatternStart = "Flower/Phase1/PatternStart";
    public const string FlowerGeneric1PatternStart = "Flower/Phase2/PatternStart";
    public const string FlowerGeneric2PatternStart = "Flower/Phase3/PatternStart";
    public const string FlowerHeadLungeStart = "Flower/HeadLunge/Start";
    public const string FlowerPodHandsType = "Flower/PodHands/Type";
    public const string FlowerPodHandsCount = "Flower/PodHands/Count";
    public const string FlowerBlinkCount = "Flower/Blink/Count";

    // Baroness Von Bon Bon (the miniboss roster differs per difficulty; the picks are
    // made once per fight)
    public const string BaronessMiniboss1 = "Baroness/Miniboss1/Pick";
    public const string BaronessMiniboss2 = "Baroness/Miniboss2/Pick";
    public const string BaronessMiniboss3 = "Baroness/Miniboss3/Pick";
    public const string BaronessWafflePath = "Baroness/Waffle/Path";
    public const string BaronessWaffleSplitDelay = "Baroness/Waffle/SplitDelay";
    public const string BaronessWaffleSplitOrder = "Baroness/Waffle/SplitOrder";
    public const string BaronessShotgunPattern = "Baroness/Shotgun/Pattern";
    public const string BaronessShotgunStart = "Baroness/Shotgun/Start";
    public const string BaronessShotgunDelay = "Baroness/Shotgun/Delay";
    public const string BaronessHeadTossStart = "Baroness/HeadToss/Start";
    public const string BaronessHeadTossDelay = "Baroness/HeadToss/Delay";
    public const string BaronessCornTurnStart = "Baroness/CornTurn/Start";
    public const string BaronessCornTurnPattern = "Baroness/CornTurn/Pattern";
    public const string BaronessCornTurnMiniDelay = "Baroness/CornTurn/MiniDelay";
    public const string BaronessJellybeanPattern = "Baroness/Jellybeans/Pattern";
    public const string BaronessJellybeanDelay = "Baroness/Jellybeans/Delay";

    // Funfair Fever (run 'n gun; always runs on Normal; one cannon and one hotdog, each
    // rolling its start positions once at Start)
    public const string FunfairCannonOrderDirection = "FunfairFever/Cannon/OrderDirection";
    public const string FunfairCannonColorStart = "FunfairFever/Cannon/ColorStart";
    public const string FunfairCannonMuzzleStart = "FunfairFever/Cannon/MuzzleStart";
    public const string FunfairHotdogSpawnStart = "FunfairFever/Hotdog/SpawnStart";
    public const string FunfairHotdogCondimentStart = "FunfairFever/Hotdog/CondimentStart";
    public const string FunfairHotdogSideStart = "FunfairFever/Hotdog/SideStart";
    public const string FunfairHotdogDelayStart = "FunfairFever/Hotdog/DelayStart";
    public const string FunfairBalloonDelayStart = "FunfairFever/BalloonTrampoline/DelayStart";
    public const string FunfairBalloonHeightStart = "FunfairFever/BalloonTrampoline/HeightStart";
    public const string FunfairBalloonColorStart = "FunfairFever/BalloonTrampoline/ColorStart";
#if v1_0 || v1_1
    public const string FunfairFairgroundBalloonDelayStart = "FunfairFever/BalloonFairground/DelayStart";
    public const string FunfairFairgroundBalloonHeightStart = "FunfairFever/BalloonFairground/HeightStart";
    public const string FunfairFairgroundBalloonColorStart = "FunfairFever/BalloonFairground/ColorStart";
#endif

    public const string ShrimpPosition = "PerilousPiers/Shrimp/Position";
    public const string ShrimpParry = "PerilousPiers/Shrimp/Parry";
    public const string ShrimpDelay = "PerilousPiers/Shrimp/Delay";
    public const string ShrimpHorizontalSpeed = "PerilousPiers/Shrimp/HorizontalSpeed";
    public const string ShrimpVerticalSpeed = "PerilousPiers/Shrimp/VerticalSpeed";

    // Wally Warbles (plane fight; the state lists differ per difficulty, so the pattern
    // spots are per-difficulty)
    public const string FlyingBirdMainPatternStart = "FlyingBird/Main/PatternStart";
    public const string FlyingBirdGenericPatternStart = "FlyingBird/Generic/PatternStart";
    public const string FlyingBirdRevivalPatternStart = "FlyingBird/Revival/PatternStart";
    public const string FlyingBirdFloatDirection = "FlyingBird/Main/FloatDirection";
    public const string FlyingBirdBirdDirection = "FlyingBird/Whistle/BirdDirection";
    public const string FlyingBirdStretcherDirection = "FlyingBird/Revival/StretcherDirection";

    // Djimmi The Great (the chest attack is rolled once per fight; the parry cycles are
    // rolled once per fight and walked; the obelisk start is a flat row-major combo into
    // the 3x9 obeliskGeniePos grid)
    public const string FlyingGenieTreasureAttack = "FlyingGenie/Main/TreasureAttack";
    public const string FlyingGenieSwordPinkStart = "FlyingGenie/Main/SwordPinkStart";
    public const string FlyingGenieGemPinkStart = "FlyingGenie/Main/GemPinkStart";
    public const string FlyingGenieSphinxPinkStart = "FlyingGenie/Main/SphinxPinkStart";
    public const string FlyingGenieObeliskPatternStart = "FlyingGenie/Obelisk/PatternStart";
    public const string FlyingGeniePuppetShotPattern = "FlyingGenie/Marionette/ShotPattern";

    // Beppi The Clown (the bumper car rolls its delay and drift starts once per fight;
    // the duck cycles are rolled once per fight and walked; the horse re-rolls its side
    // on every attack while its attack type cycle is rolled once)
    public const string ClownBumperDelay = "Clown/BumperCar/Delay";
    public const string ClownBumperCarDriftDirection = "Clown/BumperCar/DriftDirection";
    public const string ClownDuckTypePatternString = "Clown/Ducks/TypePatternString";
    public const string ClownDuckTypePattern = "Clown/Ducks/TypePattern";
    public const string ClownDogSpawnSet = "Clown/Dogs/SpawnSet";
    public const string ClownDogSpawnPosition = "Clown/Dogs/SpawnPosition";
    public const string ClownDogDelaySet = "Clown/Dogs/DelaySet";
    public const string ClownDogDelay = "Clown/Dogs/Delay";
    public const string ClownDogTypeSet = "Clown/Dogs/TypeSet";
    public const string ClownDogType = "Clown/Dogs/Type";
    public const string ClownHorseType = "Clown/Horse/Type";
    public const string ClownHorseSide = "Clown/Horse/Side";
    public const string ClownBalloonCoasterInitial = "Clown/Balloons/CoasterInitialDelay";
    public const string ClownBalloonCoasterRepeat = "Clown/Balloons/CoasterRepeatDelay";
    public const string ClownHorseCoasterInitial = "Clown/Horse/CoasterInitialDelay";
    public const string ClownHorseCoasterRepeat = "Clown/Horse/CoasterRepeatDelay";
    public const string ClownSwingCoasterInitial = "Clown/Swing/CoasterInitialDelay";
    public const string ClownSwingCoasterRepeat = "Clown/Swing/CoasterRepeatDelay";

    // Grim Matchstick (the head's attack cycle is rolled once per state and walked; the
    // meteor and peashot volley patterns are re-rolled per attack. Regular has two
    // Generic states - "Phase 2" and "Phase 3".)
    public const string DragonMainPattern = "Dragon/Main/Pattern";
    public const string DragonGeneric1Pattern = "Dragon/Generic1/Pattern";
    public const string DragonGeneric2Pattern = "Dragon/Generic2/Pattern";
    public const string DragonMainPeashot = "Dragon/Main/Peashot";
    public const string DragonMainMeteor = "Dragon/Main/Meteor";
    public const string DragonGeneric1Peashot = "Dragon/Generic1/Peashot";
    public const string DragonGeneric1Meteor = "Dragon/Generic1/Meteor";
    public const string DragonGeneric2Peashot = "Dragon/Generic2/Peashot";
    public const string DragonGeneric2Meteor = "Dragon/Generic2/Meteor";

    // Rumor Honeybottoms (the queen's phase 2 attack cycle is rolled once and walked;
    // her side re-rolls per attack; one platform row goes missing per platform row
    // generated, in the game's top-down generation order)
    public const string BeeGuardAttackDelay = "Bee/SecurityGuard/AttackDelay";
    public const string BeeGenericPattern = "Bee/Generic/Pattern";
    public const string BeeOrbsDirection = "Bee/Generic/OrbsDirection";
    public const string BeeTrianglesDirection = "Bee/Generic/TrianglesDirection";
    public const string BeePlatform = "Bee/Platforms/MissingPlatform";

    // Dr. Kahl's Robot (the head phase and everything after it only exists on Regular and
    // Expert; both cycles are rolled once per fight and walked)
    public const string RobotHeadHeight = "Robot/HeliHead/Height";
    public const string RobotGemColor = "Robot/Inventor/GemColor";
    public const string RobotGemDuration = "Robot/Inventor/GemDuration";
    public const string RobotGemDelay = "Robot/Inventor/GemDelay";

    // Sally Stageplay (act 1 and phase 2 attack cycles, plus Sally's jump/teleport
    // cycles, are rolled once per fight and walked)
    public const string SallyMainPattern = "SallyStagePlay/Main/Pattern";
    public const string SallyJumpType = "SallyStagePlay/Main/JumpType";
    public const string SallyJumpCount = "SallyStagePlay/Main/JumpCount";
    public const string SallyTeleportOffset = "SallyStagePlay/Main/TeleportOffset";
    public const string SallyPhase2Pattern = "SallyStagePlay/House/Pattern";
    public const string SallyAngelPattern = "SallyStagePlay/Angel/PatternRow";
    public const string SallyAngelStart = "SallyStagePlay/Angel/Start";

    // Werner Werman (act 1's attack cycle is rolled once and walked - but the level
    // skips leading Dash entries, so a Dash can never be the initial attack; the cherry
    // bomb and catapult patterns re-roll per attack; the cans re-roll their move range
    // per pass)
    public const string MouseMainPattern = "Mouse/Main/Pattern";
    public const string MouseCherryBomb = "Mouse/Main/CherryBomb";
    public const string MouseCatapult = "Mouse/Main/Catapult";
    public const string MouseMoveMaxX = "Mouse/Main/MoveMaxX";
    public const string MouseBrokenMoveMaxX = "Mouse/BrokenCan/MoveMaxX";
    public const string MouseBottlecapPattern = "Mouse/BrokenCan/BottlecapPattern";
    public const string MouseBottlecapLeft = "Mouse/BrokenCan/BottlecapLeft";
    public const string MouseBottlecapRight = "Mouse/BrokenCan/BottlecapRight";
    public const string MouseFullWallDelay = "Mouse/BrokenCan/FullWallDelay";
    public const string MouseCatPattern = "Mouse/Cat/Pattern";
    public const string MouseGhostSpawnOrder = "Mouse/Cat/GhostSpawnOrder";
    public const string MouseGhostSpawnHeight = "Mouse/Cat/GhostSpawnHeight";
    public const string MouseGhostAttackOrder = "Mouse/Cat/GhostAttackOrder";
    public const string MouseGhostAttackDelay = "Mouse/Cat/GhostAttackDelay";
    public const string MouseTilePattern = "Mouse/Cat/TilePattern";

    // Captain Brineybeard. Phases number the fight's states in order, which differs per
    // difficulty (Simple plays many short single-attack states). Regular/Expert phases
    // 2-3 hold two attack lists the game picks between once per fight; a start index is
    // rolled inside whichever list won. The gun volley pattern re-rolls per Peashot
    // attack; the dogfish delay re-rolls per fish.
    public const string PiratePhase2Overall = "Pirate/Phase2/Overall";
    public const string PiratePhase2OverallStart = "Pirate/Phase2/OverallStart";
    public const string PiratePhase3Overall = "Pirate/Phase3/Overall";
    public const string PiratePhase3OverallStart = "Pirate/Phase3/OverallStart";
    public const string PiratePhase4Overall = "Pirate/Phase4/Overall";
    public const string PiratePhase7Overall = "Pirate/Phase7/Overall";
    public const string PiratePhase1Gun = "Pirate/Phase1/Gun";
    public const string PiratePhase2Gun = "Pirate/Phase2/Gun";
    public const string PiratePhase3Gun = "Pirate/Phase3/Gun";
    public const string PiratePhase4Gun = "Pirate/Phase4/Gun";
    public const string PiratePhase5Gun = "Pirate/Phase5/Gun";
    public const string PiratePhase6Gun = "Pirate/Phase6/Gun";
    public const string PiratePhase7Gun = "Pirate/Phase7/Gun";
    public const string PirateDogfishDelay = "Pirate/Dogfish/Delay";

    // Cala Maria. The phase 1 attack cycle differs in order between Regular and Expert;
    // Simple has a second attackable state mid-fight. The fish pair is shuffled once per
    // fight and walked; the summon order is one of six permutations, walked from a start
    // index. The spreadshot fish's attack and parry cycles use start indexes into fixed
    // lists; the final-phase pillars use a start index and a per-wave delay. The pufferfish
    // re-rolls its spawn row, starting location and parry spacing per summon attack.
    public const string MermaidMainPattern = "FlyingMermaid/Phase1/Overall";
    public const string MermaidGenericPattern = "FlyingMermaid/Phase2/Overall";
    public const string MermaidFishType = "FlyingMermaid/Phase1/FishType";
    public const string MermaidSummonOrder = "FlyingMermaid/Phase1/SummonOrder";
    public const string MermaidSummonStart = "FlyingMermaid/Phase1/SummonStart";
    public const string MermaidSpreadPink = "FlyingMermaid/Phase1/SpreadshotParry";
    public const string MermaidRedFishPattern = "FlyingMermaid/Phase1/RedFishPattern";
    public const string MermaidPufferfishPattern = "FlyingMermaid/Phase1/PufferfishPattern";
    public const string MermaidPufferfishStart = "FlyingMermaid/Phase1/PufferfishStartingLocation";
    public const string MermaidPufferfishParry = "FlyingMermaid/Phase1/PufferfishParry";
    public const string MermaidPillarStart = "FlyingMermaid/Phase3/PillarStart";
    public const string MermaidPillarDelay = "FlyingMermaid/Phase3/PillarDelay";

    // Phantom Express. Both rolls happen once per fight and then strictly alternate.
    public const string TrainPumpkinSide = "Train/Main/PumpkinSide";
    public const string TrainStartingGhoul = "Train/Lollipops/StartingGhoul";

    // King Dice (the board and its minigames). Hearts are three independent rolls the
    // game repeats whenever the board resets. Chips and the cigar walk fixed cycles from
    // a rolled start; Hopus Pocus walks a 22-attack cycle; Pirouletta's minigame picks
    // between a twirl round and a marble round per state step and re-rolls the twirl
    // amount every twirl. Mr. Chimes picks the card layout once per fight and rolls the
    // stuffed toy's angle, bounce count and angle addition starts once per fight.
    public const string DiceMainPage = "DicePalaceMain";
    public const string DiceBoozePage = "DicePalaceBooze";
    public const string DiceChipsPage = "DicePalaceChips";
    public const string DiceCigarPage = "DicePalaceCigar";
    public const string DiceDominoPage = "DicePalaceDomino";
    public const string DiceRabbitPage = "DicePalaceRabbit";
    public const string DiceHorsePage = "DicePalaceFlyingHorse";
    public const string DiceRoulettePage = "DicePalaceRoulette";
    public const string DiceEightBallPage = "DicePalaceEightBall";
    public const string DiceMemoryPage = "DicePalaceFlyingMemory";

    public const string DiceHeart1 = "DicePalace/Board/Heart1";
    public const string DiceHeart2 = "DicePalace/Board/Heart2";
    public const string DiceHeart3 = "DicePalace/Board/Heart3";
    public const string DiceCigarSpit = "DicePalace/Cigar/SpitCount";
    public const string DiceChipsPattern = "DicePalace/Chips/Pattern";
    public const string DiceDominoOverall = "DicePalace/Domino/Overall";
    public const string DiceDominoAngle = "DicePalace/Domino/DiamondAngle";
    public const string DiceDominoDirection = "DicePalace/Domino/DiamondDirection";
    public const string DiceDominoParry = "DicePalace/Domino/DiamondParry";
    public const string DiceDominoDiamondDelay = "DicePalace/Domino/DiamondRecovery";
    public const string DiceDominoBirdDelay = "DicePalace/Domino/BirdRecovery";
    public const string DiceRabbitPattern = "DicePalace/Rabbit/Overall";
    public const string DiceRabbitParrySide = "DicePalace/Rabbit/ParrySide";
    public const string DiceRouletteOverall = "DicePalace/Roulette/Overall";
    public const string DiceRouletteTwirl = "DicePalace/Roulette/TwirlAmount";
    public const string DiceMemoryCardSet = "DicePalace/MrChimes/CardSequence";
    public const string DiceMemoryAnglePattern = "DicePalace/MrChimes/AnglePattern";
    public const string DiceMemoryAngleStart = "DicePalace/MrChimes/StartingAngle";
    public const string DiceMemoryAngle = "DicePalace/MrChimes/Angle";
    public const string DiceMemoryMaxCount = "DicePalace/MrChimes/BounceCount";
    public const string DiceMemoryAngleAdd = "DicePalace/MrChimes/AngleAddition";
    public const string DiceMemoryShotDelay = "DicePalace/MrChimes/ShotDelay";

#if v1_3
    // Esther Winchester. PatternString rows with randomized starts use compounds; single
    // strings use StartPool radios. Sausage-train count/gap/link controls are intentionally
    // not included because link selection is state-dependent and constrained.
    public const string CowboyCartPattern = "FlyingCowboy/Phase1/CartPattern";
    public const string CowboyCartStart = "FlyingCowboy/Phase1/CartStart";
    public const string CowboySnakeShotCount = "FlyingCowboy/Phase1/SnakeShotCount";
    public const string CowboySnakeShotCountStart = "FlyingCowboy/Phase1/SnakeShotCountStart";
    public const string CowboySnakeOffset = "FlyingCowboy/Phase1/SnakeOffset";
    public const string CowboySnakeOffsetStart = "FlyingCowboy/Phase1/SnakeOffsetStart";
    public const string CowboySnakeWidth = "FlyingCowboy/Phase1/SnakeWidth";
    public const string CowboySnakeWidthStart = "FlyingCowboy/Phase1/SnakeWidthStart";
    public const string CowboyBackshotDelay = "FlyingCowboy/Phase1/BackshotDelay";
    public const string CowboyBackshotDelayStart = "FlyingCowboy/Phase1/BackshotDelayStart";
    public const string CowboyBackshotHigh = "FlyingCowboy/Phase1/BackshotHigh";
    public const string CowboyBackshotHighStart = "FlyingCowboy/Phase1/BackshotHighStart";
    public const string CowboyBackshotLow = "FlyingCowboy/Phase1/BackshotLow";
    public const string CowboyBackshotLowStart = "FlyingCowboy/Phase1/BackshotLowStart";
    public const string CowboyBackshotAnticipation = "FlyingCowboy/Phase1/BackshotAnticipation";
    public const string CowboyBackshotAnticipationStart = "FlyingCowboy/Phase1/BackshotAnticipationStart";
    public const string CowboyBackshotParry = "FlyingCowboy/Phase1/BackshotParry";
    public const string CowboyBirdLanding = "FlyingCowboy/Phase1/BirdLanding";
    public const string CowboyBirdLandingStart = "FlyingCowboy/Phase1/BirdLandingStart";
    public const string CowboyBirdDelay = "FlyingCowboy/Phase1/BirdDelay";
    public const string CowboyPhase2Pattern = "FlyingCowboy/Phase2/Overall";
    public const string CowboyVacuumTop = "FlyingCowboy/Phase2/VacuumTop";
    public const string CowboyVacuumBottom = "FlyingCowboy/Phase2/VacuumBottom";
    public const string CowboyVacuumSide = "FlyingCowboy/Phase2/VacuumSide";
    public const string CowboyVacuumCurve = "FlyingCowboy/Phase2/VacuumCurve";
    public const string CowboyVacuumCurveStart = "FlyingCowboy/Phase2/VacuumCurveStart";
    public const string CowboyVacuumDebrisType = "FlyingCowboy/Phase2/VacuumDebrisType";
    public const string CowboyVacuumWarningDelay = "FlyingCowboy/Phase2/VacuumWarningDelay";
    public const string CowboyRicochetDelay = "FlyingCowboy/Phase2/RicochetDelay";
    public const string CowboyRicochetPosition = "FlyingCowboy/Phase2/RicochetPosition";
    public const string CowboyRicochetSpeed = "FlyingCowboy/Phase2/RicochetSpeed";
    public const string CowboyRicochetParry = "FlyingCowboy/Phase2/RicochetParry";
    public const string CowboyCoinCount = "FlyingCowboy/Phase2/CoinCount";
    public const string CowboyCoinHeight = "FlyingCowboy/Phase2/CoinHeight";
    public const string CowboyCoinSpeed = "FlyingCowboy/Phase2/CoinSpeed";
    public const string CowboySausageParry = "FlyingCowboy/Phase3/SausageParry";
    public const string CowboySausageHeightTiming = "FlyingCowboy/Phase3/SausageHeightTiming";
    public const string CowboyBeanPosition = "FlyingCowboy/Phase3/BeanPosition";
    public const string CowboyBeanGroupDelay = "FlyingCowboy/Phase3/BeanGroupDelay";
    public const string CowboyBeanExtend = "FlyingCowboy/Phase3/BeanExtend";
    public const string CowboyCanBulletCount = "FlyingCowboy/Phase4/CanBulletCount";
    public const string CowboyCanParry = "FlyingCowboy/Phase4/CanParry";
    public const string CowboyCanBeanExtend = "FlyingCowboy/Phase4/CanBeanExtend";
    public const string CowboyCanBeanTop = "FlyingCowboy/Phase4/CanBeanTop";
    public const string CowboyCanBeanBottom = "FlyingCowboy/Phase4/CanBeanBottom";
    public const string CowboyCanBeanSpeed = "FlyingCowboy/Phase4/CanBeanSpeed";

    // Glumstone The Giant. The platform removal order and movement-cycle start are
    // picked once per fight; movement delay re-rolls per movement group. The sock puppet
    // pop positions are flattened starts into the game's main/sub PatternString cycles.
    public const string OldManMainPattern = "OldMan/Phase1/Overall";
    public const string OldManCauldronHeight = "OldMan/Phase1/CauldronHeight";
    public const string OldManCauldronParry = "OldMan/Phase1/CauldronParry";
    public const string OldManCauldronOffset = "OldMan/Phase1/CauldronOffset";
    public const string OldManGeese = "OldMan/Phase1/GeeseSpawnPattern";
    public const string OldManPlatformRemoval = "OldMan/Phase1/PlatformRemoval";
    public const string OldManPlatformMovement = "OldMan/Phase1/PlatformMovement";
    public const string OldManPlatformMovementDelay = "OldMan/Phase1/PlatformMovementDelay";
    public const string OldManClimberPosition = "OldMan/Phase1/ClimberPosition";
    public const string OldManClimberDelay = "OldMan/Phase1/ClimberDelay";
    public const string OldManGroundPosition = "OldMan/Phase1/GroundPosition";
    public const string OldManGroundDelay = "OldMan/Phase1/GroundDelay";
    public const string OldManSpikeRecovery = "OldMan/Phase1/SpikeRecovery";
    // Only these five spike IDs occur in the ground gnome spawn orders.
    internal static readonly int[] OldManGroundSlots = { 2, 6, 10, 14, 18 };
    private static readonly string[] OldManGroundNames = { "Far Left", "Left", "Middle", "Right", "Far Right" };
    public const string OldManPuppetLeft = "OldMan/Phase2/PuppetLeft";
    public const string OldManPuppetRight = "OldMan/Phase2/PuppetRight";
    public const string OldManPuppetBallSide = "OldMan/Phase2/BallSide";
    public const string OldManGnomePositionSet = "OldMan/Phase2/GnomePositionSet";
    public const string OldManGnomePosition = "OldMan/Phase2/GnomePosition";
    public const string OldManGnomeParry = "OldMan/Phase2/GnomeParry";
    public const string OldManGnomeHeight = "OldMan/Phase2/GnomeHeight";
    public const string OldManGnomeDelaySet = "OldMan/Phase2/GnomeDelaySet";
    public const string OldManGnomeDelay = "OldMan/Phase2/GnomeDelay";

    public const string OldManBossSide = "OldMan/Phase3/BossSide";
    public const string OldManTargets = "OldMan/Phase3/Targets";
    public const string OldManBeforeBell = "OldMan/Phase3/BeforeBell";
    public const string OldManShotDelay = "OldMan/Phase3/ShotDelay";
    public const string OldManRecovery = "OldMan/Phase3/Recovery";
    public const string OldManScubaSide = "OldMan/Phase3/ScubaSide";
    public const string OldManDartSpeed = "OldMan/Phase3/DartSpeed";
    public const string OldManDartParry = "OldMan/Phase3/DartParry";
    public const string OldManScubaDelay = "OldMan/Phase3/ScubaDelay";

    // Mortimer Freeze. The phase 1 cycle can only begin on a Cones entry (the game skips
    // everything else), the first attack position is a flattened start into the quad
    // shot's location cycle, and the yeti / Jack Frost cycles are rolled per phase.
    public const string SnowPhase1Pattern = "SnowCult/Phase1/Overall";
    public const string SnowPhase1Position = "SnowCult/Phase1/AttackPosition";
    public const string SnowPhase2Pattern = "SnowCult/Phase2/YetiPattern";
    public const string SnowPhase3Pattern = "SnowCult/Phase3/Overall";
    public const string SnowRecovery = "SnowCult/Phase1/Recovery";
    public const string SnowConesMovement = "SnowCult/Phase1/ConesMovement";
    public const string SnowCardCount = "SnowCult/Phase1/CardCount";
    public const string SnowCardParry = "SnowCult/Phase1/CardParry";
    public const string SnowFridge = "SnowCult/Phase2/Fridge";
    public const string SnowPillar = "SnowCult/Phase2/Pillar";
    public const string SnowBatParry = "SnowCult/Bats/BatParry";
    public const string SnowBatPosition = "SnowCult/Bats/BatPosition";
    public const string SnowBatHeight = "SnowCult/Bats/BatHeight";
    public const string SnowBatWidth = "SnowCult/Bats/BatWidth";
    public const string SnowBatArc = "SnowCult/Bats/BatArc";
    public const string SnowBatSide = "SnowCult/Bats/BatSide";
    public const string SnowBatDelay = "SnowCult/Bats/BatDelay";
    public const string SnowBatSpeed = "SnowCult/Bats/BatSpeed";
    public const string SnowBatAngle = "SnowCult/Bats/BatAngle";
    public const string SnowPhase3Yeti = "SnowCult/Phase3/Phase3Yeti";
    public const string SnowSide = "SnowCult/Phase3/Side";
    public const string SnowRotation = "SnowCult/Phase3/Rotation";
    public const string SnowOrientation = "SnowCult/Phase3/Orientation";
    public const string SnowBucketTarget = "SnowCult/Phase3/BucketTarget";
    public const string SnowBucketPink = "SnowCult/Phase3/BucketPink";
    public const string SnowEyeDelay = "SnowCult/Phase3/EyeDelay";
    public const string SnowShardAngle = "SnowCult/Phase3/ShardAngle";

    // The Howling Aces. The attack delay re-rolls after the first attack; the attack type,
    // shared attack-side cycle and parachute parry cycle use fixed starts. The terrier spin
    // direction is rolled once per phase 2; the phase-3 laser row is picked once at level
    // start and then walked in order.
    public const string AirAttackDelay = "Airplane/Phase1/AttackDelay";
    public const string AirAttackType = "Airplane/Phase1/AttackType";
    public const string AirParachuteSide = "Airplane/Phase1/ParachuteSide";
    public const string AirParachutePink = "Airplane/Phase1/ParachuteParry";
    public const string AirTerrierRotation = "Airplane/Phase2/TerrierRotation";
    public const string AirLaserPattern = "Airplane/Phase3/LaserPattern";

    // The Moonshine Mob. The spider's first action is rolled once per phase; spider
    // position/action/action position are flattened starts, mine placement is a row pick,
    // snout position is a three-lane start, and snout action is a row pick.
    public const string RumSpiderFirstAction = "RumRunners/Phase1/SpiderFirstAction";
    public const string RumSpiderPosition = "RumRunners/Phase1/SpiderPosition";
    public const string RumSpiderAction = "RumRunners/Phase1/SpiderAction";
    public const string RumSpiderActionPosition = "RumRunners/Phase1/SpiderActionPosition";
    public const string RumMinePlacement = "RumRunners/Phase1/MinePlacement";
    public const string RumSnoutPosition = "RumRunners/Phase3/SnoutPosition";
    public const string RumSnoutAction = "RumRunners/Phase3/SnoutAction";

    // Chef Saltbaker. Keep the original SawSide key for existing profiles.
    public const string SaltTablePattern = "Saltbaker/Phase1/TablePattern";
    public const string SaltMainPattern = "Saltbaker/Phase1/Overall";
    public const string SaltSugarParry = "Saltbaker/Phase1/SugarcubeParry";
    public const string SaltSawSide = "Saltbaker/Phase3/SawSide";
    public const string SaltBerryX = "Saltbaker/Phase1/BerryX";
    public const string SaltBerryDelay = "Saltbaker/Phase1/BerryDelay";
    public const string SaltSugarWave = "Saltbaker/Phase1/SugarWave";
    public const string SaltSugarDelay = "Saltbaker/Phase1/SugarDelay";
    public const string SaltLimeHeight = "Saltbaker/Phase1/LimeHeight";
    public const string SaltLimeDelay = "Saltbaker/Phase1/LimeDelay";
    public const string SaltDoughJump = "Saltbaker/Phase1/DoughJump";
    public const string SaltDoughDelay = "Saltbaker/Phase1/DoughDelay";
    public const string SaltShaker = "Saltbaker/Phase2/Shaker";
    public const string SaltShakerDirection = "Saltbaker/Phase2/ShakerDirection";
    public const string SaltShakerParry = "Saltbaker/Phase2/ShakerParry";
    public const string SaltMintCount = "Saltbaker/Phase2/MintCount";
    public const string SaltMintOffset = "Saltbaker/Phase2/MintOffset";
    public const string SaltBounce = "Saltbaker/Phase3/Bounce";
    public const string SaltPlatforms = "Saltbaker/Phase4/Platforms";
    public const string SaltSize = "Saltbaker/Phase4/Size";
    public const string SaltTransition = "Saltbaker/Phase4/Transition";
    public const string SaltHeart = "Saltbaker/Phase4/Heart";
#endif

    public static readonly RngSpot[] Devil = {
        new RngSpot(
            DevilPhase1PatternStart, "Phase 1", "Overall Pattern", RngShape.StartPool, true, true,
            mode => DevilStatePatterns(mode, LevelProperties.Devil.States.Main),
            "Which attack the fight's fixed cycle begins with. The game rolls a start position, then repeats the cycle in order."
        ),
        new RngSpot(
            DevilPhase1HeadFirst, "Phase 1", "First Head Attack", RngShape.StartPool, false, false,
            mode => Fixed("Dragon", "Spider"),
            "Dragon and Spider heads strictly alternate; this picks which one comes first."
        ),
        new RngSpot(
            DevilPhase1ClapDelay, "Phase 1", "Clap Delay", RngShape.Float, false,
            mode => new RngFloatRange(0.1f, 0.5f, 0.05f, 0.3f),
            null
        ) { PerEvent = true },
        new RngSpot(
            DevilPhase1DragonLeft, "Phase 1", "Dragon Side", RngShape.Choice, false, false,
            mode => Fixed("Left", "Right"),
            null
        ) { PerEvent = true },
        new RngSpot(
            DevilPhase1SpiderOffsetStart, "Phase 1", "Spider Offset Start", RngShape.StartPool, false, true,
            mode => DevilStringOptions(mode, LevelProperties.Devil.States.Main, state => state.spider.positionOffset),
            "The spider head walks a fixed offset loop; this picks where the loop begins."
        ),
        new RngSpot(
            DevilPhase1SpiderDelay, "Phase 1", "Spider Delay", RngShape.Float, false,
            mode => new RngFloatRange(0.3f, 0.7f, 0.05f, 0.5f),
            null
        ) { PerEvent = true },
        new RngSpot(
            DevilPhase1SpiderHopCount, "Phase 1", "Spider Hop Count", RngShape.Choice, false, false,
            mode => Numbered(3, 3),
            null
        ) { PerEvent = true },
        new RngSpot(
            DevilPhase1PitchforkOrder, "Phase 1", "Pitchfork Attacks", RngShape.Choice, true, false,
            mode => DevilPitchforkOrderOptions(mode),
            "The fight picks one attack order once, then walks it. Pin an order to fix the attack sequence."
        ) { CompoundWith = DevilPhase1PitchforkType, Badge = RngBadgeKind.Order,
            CompoundStartOptions = (mode, orderIndex) => DevilPitchforkTypeOptions(mode, orderIndex),
            CompoundPrimaryLabel = "Attack order", CompoundSecondaryLabel = "First attack" },
        new RngSpot(
            DevilPhase1PitchforkType, "Phase 1", "Pitchfork Attack Type", RngShape.Choice, false, false,
            mode => Fixed("Bouncer", "Pinwheel", "Ring"),
            "Which pitchfork attack comes first inside the pinned attack order."
        ) { CompoundSecondary = true },
        new RngSpot(
            DevilPhase1BouncerParryIndex, "Phase 1", "Bouncer Parryable #", RngShape.Choice, false, false,
            mode => Numbered(1, 4),
            "Which of the four bouncer flames is pink."
        ) { PerEvent = true },
        new RngSpot(
            DevilPhase1RingParryIndex, "Phase 1", "Ring Parryable #", RngShape.Choice, false, false,
            mode => Numbered(1, 6),
            "Which of the six ring flames is pink."
        ) { PerEvent = true },
        new RngSpot(
            DevilPhase1BouncerDelay, "Phase 1", "Bouncer Delay", RngShape.Float, false,
            mode => new RngFloatRange(1.0f, 1.5f, 0.05f, 1.25f),
            null
        ) { PerEvent = true },
        new RngSpot(
            DevilPhase1RingDelay, "Phase 1", "Ring Delay", RngShape.Float, false,
            mode => new RngFloatRange(1.0f, 1.5f, 0.05f, 1.25f),
            null
        ) { PerEvent = true },
        new RngSpot(
            DevilPhase1BouncerAngleStart, "Phase 1", "Bouncer Angle", RngShape.StartPool, true, true,
            mode => DevilStringOptions(mode, LevelProperties.Devil.States.Main, state => state.pitchforkFourFlameBouncer.angleOffset),
            "The bouncer wave cycles through fixed angles; this picks where the cycle begins."
        ),
        new RngSpot(
            DevilPhase1PinwheelAngleStart, "Phase 1", "Pinwheel Angle", RngShape.StartPool, false, true,
            mode => DevilStringOptions(mode, LevelProperties.Devil.States.Main, state => state.pitchforkFiveFlameSpinner.angleOffset),
            null
        ),
        new RngSpot(
            DevilPhase1RingAngleStart, "Phase 1", "Ring Angle", RngShape.StartPool, false, true,
            mode => DevilStringOptions(mode, LevelProperties.Devil.States.Main, state => state.pitchforkSixFlameRing.angleOffset),
            null
        ),
        new RngSpot(
            DevilPhase1ImpSide, "Phase 1", "Imp Starting Side", RngShape.Choice, false, false,
            mode => Fixed("Left", "Right"),
            "Which side the first imp peeks out from; the imps then strictly alternate sides for the rest of phase 1."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            DevilPhase1ImpPeek, "Phase 1", "Imp Peek Animation", RngShape.Choice, false, false,
            mode => Fixed("Jump A", "Jump B", "Jump C", "Run A", "Run B", "Run C", "Jump (plain)"),
            "Every imp rolls its peek animation independently; the variations change the peek's timing, not just its looks."
        ) { PerEvent = true },

        new RngSpot(
            DevilPhase2PatternStart, "Phase 2", "Overall Pattern", RngShape.StartPool, true, true,
            mode => DevilStatePatterns(mode, LevelProperties.Devil.States.GiantHead),
            "Which eye attack the giant head starts its fixed cycle with."
        ),
        new RngSpot(
            DevilPhase2BombLeft, "Phase 2", "Bomb Side", RngShape.Choice, false, false,
            mode => Fixed("Left", "Right"),
            null
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            DevilPhase2PlatformRiseStart, "Phase 2", "Platform Rise Order Start", RngShape.StartPool, false, true,
            mode => DevilStringOptions(mode, LevelProperties.Devil.States.GiantHead, state => state.giantHeadPlatforms.riseString),
            "Platforms rise in a fixed repeating order; this picks where the order begins."
        ),
        new RngSpot(
            DevilPhase2PlatformRiseDelay, "Phase 2", "Platform Rise Delay", RngShape.Float, true,
            mode => {
                if (mode == Level.Mode.Hard) {
                    return new RngFloatRange(1.5f, 2.8f, 0.05f, 2.15f);
                }
                return new RngFloatRange(2.0f, 3.5f, 0.05f, 2.75f);
            },
            null
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },

        new RngSpot(
            DevilPhase3SkullType, "Phase 3", "Skull Pink Sequence Start", RngShape.StartPool, false, false,
            DevilPinkStringOptions,
            "Each hand starts somewhere in the fixed pink sequence and walks it in order; this picks where each hand begins."
        ) { Available = mode => mode != Level.Mode.Easy }
    };

    public static readonly RngSpot[] Frogs = {
        new RngSpot(
            FrogsPhase1PatternStart, "Phase 1", "Overall Pattern", RngShape.StartPool, true, true,
            mode => FrogsStatePatterns(mode),
            "Which attack phase 1 starts with."
        ),
        new RngSpot(
            FrogsPhase1FirefliesPattern, "Phase 1", "Fireflies Pattern", RngShape.Choice, true, false,
            mode => FrogsFirefliesOptions(mode),
            "Firefliees pattern spat out by Croaks. Dashes in-between numbers signify a delay."
        ) { PerEvent = true },
        new RngSpot(
            FrogsFinalSlotMode, "Final", "Slot Machine Attack", RngShape.Choice, true, false,
            mode => Fixed("Snakes", "Tigers", "Bulls"),
            "Which attack gets rolled from the slot machine."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            FrogsFinalBisonLaserSide, "Final", "Bulls Flame Side", RngShape.Choice, true, false,
            mode => Fixed("Up", "Down"),
            "The flame sequence for the slot machine's Bulls attack. The first disc is always a fixed upward flame. NOTE: after three consecutive flame directions, the game will force a flame in the opposite one."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy }
    };

    public static readonly RngSpot[] Slime = {
        new RngSpot(
            SlimeJumpCount, "Phase 1", "Jumps per round", RngShape.Choice, true, false,
            mode => Numbered(5, 3),
            "How many times Goopy will jump before a sneeze."
        ) { PerEvent = true },
        new RngSpot(
            SlimeJumpPatternStart, "Phase 1", "Goopy action", RngShape.Choice, true, false,
            mode => SlimeJumpOptions(mode),
            "Which action phase 1 starts with."
        ) { PerEvent = true, Badge = RngBadgeKind.CyclePerRound, RadioPlan = true }
    };

    public static readonly RngSpot[] Veggies = {
        new RngSpot(
            VeggiesCarrotCount, "Carrot", "Minicarrots Per Round", RngShape.Choice, true, false,
            mode => VeggiesCarrotCountOptions(mode),
            "How many homing carrots are sent out each round."
        ) { PerEvent = true },
        new RngSpot(
            VeggiesCarrotPosition, "Carrot", "Minicarrot Position", RngShape.Choice, true, false,
            mode => Fixed("Outermost", "Outer", "Inner", "Innermost"),
            "Distance from center for each homing carrot. Sides alternate every carrot."
        ) { PerEvent = true },
        new RngSpot(
            VeggiesCarrotIdleDelay, "Carrot", "Beam Delay", RngShape.Float, true,
            mode => VeggiesCarrotIdleRange(mode),
            "The delay between a round of minicarrots and the beam volleys."
        ) { PerEvent = true },
        new RngSpot(
            VeggiesOnionTearPattern, "Onion", "Tear Position Pattern", RngShape.Choice, true, false,
            mode => VeggiesTearPatternOptions(mode),
            "For each crying round, a tear position pattern is selected. It is also mirrored on the opposite side."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            VeggiesOnionTearDelayLeft, "Onion", "Tear Delay (Left)", RngShape.Float, true,
            mode => new RngFloatRange(0.3f, 0.7f, 0.05f, 0.5f),
            "The delay before each tear in the left side of the screen."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            VeggiesOnionTearDelayRight, "Onion", "Tear Delay (Right)", RngShape.Float, true,
            mode => new RngFloatRange(0.3f, 0.7f, 0.05f, 0.5f),
            "The delay before each tear in the right side of the screen."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            VeggiesOnionPinkCadenceLeft, "Onion", "Tear Parry Cadence (Left)", RngShape.Choice, true, false,
            mode => VeggiesPinkOptions(mode),
            "How many tears pass between parryable tears in the left side of the screen."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            VeggiesOnionPinkCadenceRight, "Onion", "Tear Parry Cadence (Right)", RngShape.Choice, true, false,
            mode => VeggiesPinkOptions(mode),
            "How many tears pass between parryable tears in the right side of the screen."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy }
    };

    public static readonly RngSpot[] FlyingBlimp = {
        BlimpMinionSpot(0, BlimpPhase.Main, "First Blimp"),
        BlimpMinionSpot(1, BlimpPhase.Taurus, "Taurus"),
        BlimpMinionSpot(1, BlimpPhase.Gemini, "Gemini"),
        new RngSpot(
            FlyingBlimpGeneric1PatternStart, "Second Blimp", "Overall Pattern", RngShape.StartPool, true, true,
            mode => FlyingBlimpGenericOptions(mode, 0),
            "Which attack the second blimp phase starts with."
        ),
        BlimpMinionSpot(2, BlimpPhase.Generic, "Second Blimp"),
        BlimpMinionSpot(3, BlimpPhase.Gemini, "Gemini"),
        BlimpMinionSpot(3, BlimpPhase.Sagittarius, "Sagittarius"),
        new RngSpot(
            FlyingBlimpConstellation, "Constellation", "Constellation", RngShape.Choice, false, false,
            mode => Fixed("Sagittarius", "Gemini"),
            "Which constellation is picked between the second and third blimp phase."
        ) { OnlyFor = Level.Mode.Normal },
        BlimpMinionSpot(3, BlimpPhase.SagOrGem, "Constellation"),
        new RngSpot(
            FlyingBlimpGeneric2PatternStart, "Third Blimp", "Overall Pattern", RngShape.StartPool, true, true,
            mode => FlyingBlimpGenericOptions(mode, 1),
            "Which attack the third blimp phase starts with."
        ),
        BlimpMinionSpot(4, BlimpPhase.Generic, "Third Blimp"),
        BlimpMinionSpot(5, BlimpPhase.Moon, "Moon"),
        new RngSpot(
            FlyingBlimpMoonStarPositions, "Moon", "Star Positions", RngShape.Choice, true, false,
            mode => FlyingBlimpStarPatternOptions(mode, true),
            "The starting star position."
        ) { CompoundWith = FlyingBlimpMoonStarPositionsStart, Badge = RngBadgeKind.Order, Available = mode => mode != Level.Mode.Easy,
            CompoundStartOptions = (mode, stringIndex) => FlyingBlimpStarStartOptions(mode, true, stringIndex),
            CompoundPrimaryLabel = "Pattern", CompoundSecondaryLabel = "Start at" },
        new RngSpot(
            FlyingBlimpMoonStarPositionsStart, "Moon", "Star Position Start", RngShape.Choice, true, false,
            mode => new RngOption[0],
            null
        ) { CompoundSecondary = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            FlyingBlimpMoonStarTypes, "Moon", "Star Types", RngShape.Choice, true, false,
            mode => FlyingBlimpStarPatternOptions(mode, false),
            "The starting star type."
        ) { CompoundWith = FlyingBlimpMoonStarTypesStart, Badge = RngBadgeKind.Order, Available = mode => mode != Level.Mode.Easy,
            CompoundStartOptions = (mode, stringIndex) => FlyingBlimpStarStartOptions(mode, false, stringIndex),
            CompoundPrimaryLabel = "Pattern", CompoundSecondaryLabel = "Start at" },
        new RngSpot(
            FlyingBlimpMoonStarTypesStart, "Moon", "Star Type Start", RngShape.Choice, true, false,
            mode => new RngOption[0],
            null
        ) { CompoundSecondary = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            FlyingBlimpMoonStarSpeed, "Moon", "Star Speed", RngShape.Float, true,
            mode => FlyingBlimpStarSpeedRange(mode),
            "The star's horizontal speed."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            FlyingBlimpMoonUfoPattern, "Moon", "UFO Pattern", RngShape.Choice, true, false,
            mode => FlyingBlimpUfoPatternOptions(mode),
            "The UFO pattern."
        ) { PerEvent = true, CompoundWith = FlyingBlimpMoonUfoStart, Badge = RngBadgeKind.Sequence, Available = mode => mode != Level.Mode.Easy,
            CompoundStartOptions = (mode, stringIndex) => FlyingBlimpUfoStartOptions(mode, stringIndex),
            CompoundPrimaryLabel = "Pattern", CompoundSecondaryLabel = "Starting UFO" },
        new RngSpot(
            FlyingBlimpMoonUfoStart, "Moon", "UFO Start", RngShape.Choice, true, false,
            mode => new RngOption[0],
            null
        ) { PerEvent = true, CompoundSecondary = true, Available = mode => mode != Level.Mode.Easy }
    };

    public static readonly RngSpot[] ForestFollies = {
        new RngSpot(
            ForestFolliesAcornSide, "Acorn Spawner", "Acorn Side", RngShape.StartPool, false, true,
            mode => ForestAcornSideOptions(),
            "The side the acorn near the 3rd coin comes from."
        ),
        new RngSpot(
            ForestFolliesAcornHeight, "Acorn Spawner", "Acorn Height", RngShape.StartPool, false, true,
            mode => ForestAcornHeightOptions(),
            "The height the acorn near the 3rd coin spawns at."
        )
    };

    public static readonly RngSpot[] Flower = {
        new RngSpot(
            FlowerMainPatternStart, "Phase 1", "Overall Pattern", RngShape.StartPool, false, true,
            mode => FlowerPatternOptions(mode, 0),
            "Which attack phase 1 starts with."
        ) { OnlyFor = Level.Mode.Normal },
        new RngSpot(
            FlowerGeneric1PatternStart, "Phase 2", "Overall Pattern", RngShape.StartPool, false, true,
            mode => FlowerPatternOptions(mode, 1),
            "Which attack phase 2 starts with."
        ) { OnlyFor = Level.Mode.Normal },
        new RngSpot(
            FlowerGeneric2PatternStart, "Phase 3", "Overall Pattern", RngShape.StartPool, false, true,
            mode => FlowerPatternOptions(mode, 2),
            "Which attack phase 3 starts with."
        ) { OnlyFor = Level.Mode.Normal },
        new RngSpot(
            FlowerHeadLungeStart, "Head Lunge", "Head Lunge Start", RngShape.StartPool, true, false,
            mode => FlowerLaserOptions(mode),
            "Which side the head lunge start from."
        ),
        new RngSpot(
            FlowerPodHandsType, "Pod Hands", "Attack Type Start", RngShape.StartPool, true, false,
            mode => FlowerPodTypeOptions(mode),
            "The attack type that each Pod Hands volley start with. The starting entry is chosen once at the start of the fight and then followed in order across phases. Each row shows the attack type that entry would produce in each phase. Grayed rows can never be rolled as the starting attack. The type applies the moment the Pod Hands attack starts, not the moment that the decision to do Pod Hands is locked in, which may lead to confusion when crossing a phase threshold just before this attack."
        ) { Badge = RngBadgeKind.Restricted },
        new RngSpot(
            FlowerPodHandsCount, "Pod Hands", "Volley Count Start", RngShape.StartPool, true, false,
            mode => FlowerPodCountOptions(mode),
            "The volley count for each Pod Hands attack. The starting entry is chosen once at the start of the fight and then followed in order across phases. Each row shows the volley count that entry would produces in eeach phase. on Regular, the last 3 rows overflow Phase 3's shorter cycle and wrap back to the beginning. The count applies the moment the Pod Hands attack starts, not the moment that the decision to do Pod Hands is locked in, which may lead to confusion when crossing a phase threshold just before this attack."
        ),
        new RngSpot(
            FlowerBlinkCount, "Blink", "Blink Count", RngShape.Choice, false, false,
            mode => Numbered(2, 3),
            "Idle loops the flower plays between blinks. This can affect delay before attacks."
        ) { PerEvent = true }
    };

    public static readonly RngSpot[] Baroness = {
        new RngSpot(
            BaronessMiniboss1, "Phase 1", "Miniboss 1", RngShape.Choice, true, false,
            mode => BaronessMinibossOptions(mode),
            "The first miniboss."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            BaronessMiniboss2, "Phase 1", "Miniboss 2", RngShape.Choice, true, false,
            mode => BaronessMinibossOptions(mode),
            "The second miniboss."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            BaronessMiniboss3, "Phase 1", "Miniboss 3", RngShape.Choice, true, false,
            mode => BaronessMinibossOptions(mode),
            "The third miniboss."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            BaronessWafflePath, "Phase 1", "Waffle Direction", RngShape.Choice, false, false,
            mode => Fixed("Up", "Down"),
            "Whether the Waffle will start flying Up or Down after spawning."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            BaronessWaffleSplitDelay, "Phase 1", "Waffle Split Delay", RngShape.Float, true,
            mode => BaronessWaffleSplitDelayRange(mode),
            "The delay before the Waffle decides to split."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            BaronessWaffleSplitOrder, "Phase 1", "Waffle Split Order", RngShape.Choice, true, false,
            mode => Fixed("Diagonal First", "Straight First"),
            "Whether the Waffle splits on its diagonal chunk or its cardinal ones first."
        ) { PerEvent = true, OnlyFor = Level.Mode.Hard },
        new RngSpot(
            BaronessShotgunPattern, "Phase 1", "Shotgun Pop-Up Delay", RngShape.Choice, true, false,
            mode => BaronessShotgunPatternOptions(mode),
            "The delay before Baroness will come out for the Shotgun attack."
        ) { CompoundWith = BaronessShotgunStart, Badge = RngBadgeKind.Order,
            CompoundStartOptions = (mode, patternIndex) => BaronessShotgunStartOptions(mode, patternIndex),
            CompoundPrimaryLabel = "Pattern", CompoundSecondaryLabel = "Start at" },
        new RngSpot(
            BaronessShotgunStart, "Delay", "Shotgun Pop-Up Delay Start", RngShape.Choice, true, false,
            mode => new RngOption[0],
            null
        ) { CompoundSecondary = true },
        new RngSpot(
            BaronessShotgunDelay, "Phase 1", "Shotgun Delay", RngShape.Float, true,
            mode => BaronessShotgunDelayRange(mode),
            "Delay between Baroness's shots while she is out."
        ) { PerEvent = true },
        new RngSpot(
            BaronessCornTurnPattern, "Phase 1", "Candy Corn Turn Pattern String", RngShape.Choice, true, false,
            mode => BaronessCornTurnPatternOptions(mode),
            "On Simple mode, the Candy Corn's turn pattern is weirdly more complicated. Check the badge for more information. Also, because the pattern strings aren't the same length, the turn can break if selecting an index longer than a pattern string that is switched to."
        ) { PerEvent = true, Badge = RngBadgeKind.IndexedPattern, CompoundWith = BaronessCornTurnStart,
            CompoundPrimaryLabel = "Candy Corn Turn Pattern String",
            UiEasy = RngUi.IndexedPattern, UiNormal = RngUi.Radio, UiHard = RngUi.IndexedPattern },
        new RngSpot(
            BaronessCornTurnStart, "Phase 1", "Candy Corn Turn Pattern", RngShape.Choice, true, false,
            mode => BaronessCornTurnStartOptions(mode),
            "The Candy Corn's turn pattern."
        ) { PerEvent = true, Badge = RngBadgeKind.Start, OncePerFight = true, CompoundSecondary = true,
            CompoundSecondaryLabel = "Candy Corn Turn Pattern Initial Index",
            UiEasy = RngUi.IndexedPattern, UiNormal = RngUi.Radio, UiHard = RngUi.IndexedPattern },
        new RngSpot(
            BaronessCornTurnMiniDelay, "Phase 1", "Mini Corn Spawn Delay", RngShape.Float, true,
            mode => BaronessCornTurnMiniDelayRange(mode),
            "The delay between mini Candy Corn spawns."
        ) { PerEvent = true, Available = mode => {
                LevelProperties.Baroness.CandyCorn corn = BaronessCornData(mode);
                return corn != null && corn.spawnMinis;
            } },
        new RngSpot(
            BaronessJellybeanPattern, "Phase 1", "Jellybean Spawn Pattern", RngShape.Choice, true, false,
            mode => BaronessJellybeanPatternOptions(mode),
            "The jellybean spawn pattern string. Each option is the full bean sequence (P = parryable). NOTE: the way jellybeans spawns work is extremely janky and it will result in getting unexpected (but consistent) first spawns. Transitions between minibosses also rapidly skip entries without spawning them, in ways that will feel very inconsistent."
        ),
        new RngSpot(
            BaronessJellybeanDelay, "Phase 1", "Jellybean Spawn Delay", RngShape.Float, true,
            mode => BaronessJellybeanDelayRange(mode),
            "The delay between jellybean spawns."
        ) { PerEvent = true },
        new RngSpot(
            BaronessHeadTossStart, "Final Phase", "Head Toss Pattern", RngShape.StartPool, true, false,
            mode => BaronessHeadTossOptions(mode),
            "The head toss pattern."
        ),
        new RngSpot(
            BaronessHeadTossDelay, "Final Phase", "Head Toss Delay (subsequent)", RngShape.Float, true,
            mode => BaronessHeadTossDelayRange(mode),
            "The delay after each head toss."
        ) { PerEvent = true }
    };

    // The spawner strings are scene assets. All four releases have the same
    // serialized defaults, used for editing and search outside Perilous Piers.
    private static RngOption[] ShrimpOptions(Func<HarbourPlatformingLevelKrillSpawner, string> read,
        string fallback, bool parry = false, bool seconds = false) {
        var spawner = UnityEngine.Object.FindObjectOfType<HarbourPlatformingLevelKrillSpawner>();
        string live = spawner == null ? null : read(spawner);
        var entries = (string.IsNullOrEmpty(live) ? fallback : live).Split(',');
        var options = new RngOption[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            string label = entries[i].Trim();
            if (parry) label = label.StartsWith("A", StringComparison.Ordinal) ? "Parry" : "Normal";
            if (seconds) label += "s";
            options[i] = new RngOption(label, i);
        }
        return options;
    }

    private static RngFloatRange ShrimpSpeedRange(bool horizontal) {
        var properties = EnemyDatabase.GetProperties(EnemyID.krill);
        var range = horizontal ? properties.krillVelocityX : properties.krillVelocityY;
        return new RngFloatRange(range.min, range.max, 1f, (range.min + range.max) * 0.5f);
    }

    public static readonly RngSpot[] PerilousPiers = {
        new RngSpot(ShrimpPosition, "Shrimp", "Spawn Position Pattern", RngShape.StartPool, false, false,
            mode => ShrimpOptions(s => s.posString, "570,670,905,590,690,760,925,800,640,720,890,500,570,640,925,550,770"),
            "Choose the first horizontal offset to the right of the camera center. Each shrimp advances one row, wrapping at the end."),
        new RngSpot(ShrimpParry, "Shrimp", "Parry Pattern", RngShape.StartPool, false, false,
            mode => ShrimpOptions(s => s.typeString, "AB,DA,CB,DA,CB,AA,CB,DA,CB", parry: true),
            "Choose the first shrimp in the repeating parry pattern."),
        new RngSpot(ShrimpDelay, "Shrimp", "Spawn Delay Pattern", RngShape.StartPool, false, false,
            mode => ShrimpOptions(s => s.delayString, "0.7,0.6,0.8,1.5,0.6,0.6,0.7,1.4,0.6,0.7,0.6,0.5,1.5", seconds: true),
            "Choose the delay between the first and second shrimp. Each subsequent spawn advances one row."),
        new RngSpot(ShrimpHorizontalSpeed, "Shrimp", "Horizontal Launch Speed", RngShape.Float, false,
            mode => ShrimpSpeedRange(true), "Leftward speed in units per second, rolled separately for each shrimp.") { PerEvent = true },
        new RngSpot(ShrimpVerticalSpeed, "Shrimp", "Vertical Launch Speed", RngShape.Float, false,
            mode => ShrimpSpeedRange(false), "Upward speed in units per second, rolled separately for each shrimp.") { PerEvent = true }
    };

    public static readonly RngSpot[] FunfairFever = {
        new RngSpot(
            FunfairCannonOrderDirection, "Cannon", "Cannonball Order Direction", RngShape.Choice, false, false,
            mode => Fixed("Up", "Down"),
            "The direction the cannonballs will cycle in: Up fires them bottom-to-top, while Down fire them top-to-bottom."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            FunfairCannonColorStart, "Cannon", "Cannonball Color Start", RngShape.StartPool, false, false,
            mode => FunfairCannonColorOptions(),
            "The cannonball color. Pink ones are parryable."
        ),
        new RngSpot(
            FunfairCannonMuzzleStart, "Cannon", "Cannonball Muzzle Start", RngShape.StartPool, false, false,
            mode => FunfairCannonMuzzleOptions(),
            "The muzzle the first cannonball gets shot from."
        ),
        new RngSpot(
            FunfairHotdogSpawnStart, "Hotdog", "Hotdog Condiment Height", RngShape.StartPool, false, false,
            mode => FunfairHotdogSpawnOptions(),
            "The height the hotdog's first condiment spawns at."
        ),
        new RngSpot(
            FunfairHotdogCondimentStart, "Hotdog", "Hotdog Condiment Type", RngShape.StartPool, false, false,
            mode => FunfairHotdogCondimentOptions(),
            "The hotdog's condiment type."
        ),
        new RngSpot(
            FunfairHotdogSideStart, "Hotdog", "Hotdog Condiment Side", RngShape.StartPool, false, false,
            mode => FunfairHotdogSideOptions(),
            "The \"Side\" the hotdog's condiment can get fired from. There are two slightly different horizontal position which affects its initial spawn by a small amount."
        ),
        new RngSpot(
            FunfairHotdogDelayStart, "Hotdog", "Hotdog Condiment Delay", RngShape.StartPool, false, false,
            mode => FunfairHotdogDelayOptions(),
            "The delay before the hotdog fires a condiment."
        ),
        new RngSpot(
            FunfairBalloonDelayStart, "Trampoline Tent Balloons", "Balloon Delay Start", RngShape.StartPool, false, false,
            mode => FunfairBalloonDelayOptions(false),
            "The delay before a balloon spawns in the tent area. NOTE: there might be some jank with this, I haven't fully figured this out."
        ),
        new RngSpot(
            FunfairBalloonHeightStart, "Trampoline Tent Balloons", "Balloon Height Start", RngShape.StartPool, false, false,
            mode => FunfairBalloonHeightOptions(false),
            "The height the balloon spawns at in the tent area."
        ),
        new RngSpot(
            FunfairBalloonColorStart, "Trampoline Tent Balloons", "Balloon Color Start", RngShape.StartPool, false, false,
            mode => FunfairBalloonColorOptions(false),
            "The color of the balloon in the tent area. Pink balloons are parryable."
        )
#if v1_0 || v1_1
        , new RngSpot(
            FunfairFairgroundBalloonDelayStart, "Fairground Balloons", "Balloon Delay Start", RngShape.StartPool, false, false,
            mode => FunfairBalloonDelayOptions(true),
            "The delay before a balloon spawns in the fairground area. NOTE: there might be some jank with this, I haven't fully figured this out."
        ),
        new RngSpot(
            FunfairFairgroundBalloonHeightStart, "Fairground Balloons", "Balloon Height Start", RngShape.StartPool, false, false,
            mode => FunfairBalloonHeightOptions(true),
            "The height the balloon spawns at in the fairground area."
        ),
        new RngSpot(
            FunfairFairgroundBalloonColorStart, "Fairground Balloons", "Balloon Color Start", RngShape.StartPool, false, false,
            mode => FunfairBalloonColorOptions(true),
            "The color of the balloon in the fairground area. Pink balloons are parryable."
        )
#endif
    };

    public static readonly RngSpot[] FlyingBird = {
        new RngSpot(
            FlyingBirdMainPatternStart, "Phase 1", "Overall Pattern", RngShape.StartPool, true, true,
            mode => FlyingBirdPatternOptions(mode, LevelProperties.FlyingBird.States.Main),
            "Which pattern phase 1 starts with."
        ),
        new RngSpot(
            FlyingBirdFloatDirection, "Phase 1", "Float Direction", RngShape.Choice, false, false,
            mode => Fixed("Up", "Down"),
            "The direction Wally starts going towards."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            FlyingBirdGenericPatternStart, "Phase 2", "Overall Pattern", RngShape.StartPool, true, true,
            mode => FlyingBirdPatternOptions(mode, LevelProperties.FlyingBird.States.Generic),
            "Which pattern phase 2 starts with."
        ) { Available = mode => mode != Level.Mode.Hard },
        new RngSpot(
            FlyingBirdBirdDirection, "Baby Bird", "Baby Bird Direction", RngShape.Choice, false, false,
            mode => Fixed("Up", "Down"),
            "The direction the baby bird starts going towards."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            FlyingBirdRevivalPatternStart, "Final Phase", "Overall Pattern", RngShape.StartPool, true, true,
            mode => FlyingBirdPatternOptions(mode, LevelProperties.FlyingBird.States.BirdRevival),
            "Which pattern the final phase starts with."
        ) { Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            FlyingBirdStretcherDirection, "Final Phase", "Stretcher Direction", RngShape.Choice, false, false,
            mode => Fixed("Right", "Left"),
            "The direction the stretcher starts going towards."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true, Available = mode => mode != Level.Mode.Easy }
    };

    public static readonly RngSpot[] FlyingGenie = {
        new RngSpot(
            FlyingGenieTreasureAttack, "Phase 1", "Treasure Chest Attack", RngShape.Choice, true, false,
            mode => Fixed("Swords", "Gems", "Sphinx"),
            "Which attack comes out of the treasure chest. This repeats for the entire phase."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            FlyingGenieSwordPinkStart, "Phase 1", "Sword Parry Pattern", RngShape.StartPool, true, false,
            mode => FlyingGeniePinkOptions(mode, genie => genie.swords.swordPinkString),
            "The sword parry pattern."
        ),
        new RngSpot(
            FlyingGenieGemPinkStart, "Phase 1", "Gem Parry Pattern", RngShape.StartPool, true, false,
            mode => FlyingGeniePinkOptions(mode, genie => genie.gems.gemPinkString),
            "The gem parry pattern."
        ),
        new RngSpot(
            FlyingGenieSphinxPinkStart, "Phase 1", "Sphinx Parry Pattern", RngShape.StartPool, true, false,
            mode => FlyingGeniePinkOptions(mode, genie => genie.sphinx.scarabPinkString),
            "The sphinx parry pattern."
        ),
        new RngSpot(
            FlyingGenieObeliskPatternStart, "Phase 2", "Obelisk Pattern", RngShape.StartPool, true, false,
            mode => FlyingGenieObeliskOptions(mode),
            "The position(s) at which a face will appear in phase 2. A '1' means top of the the pillar, a '5' means bottom."
            ),
        new RngSpot(
            FlyingGeniePuppetShotPattern, "Phase 4", "Puppet Shot Pattern", RngShape.StartPool, true, false,
            FlyingGeniePuppetShotOptions,
            "The shot pattern for the puppet's attack. There is a pause in-between the two numbers listed in each row."
        )
    };

    public static readonly RngSpot[] Clown = {
        new RngSpot(
            ClownBumperDelay, "Phase 1", "Bumper Dash Delay", RngShape.StartPool, true, false,
            mode => ClownBumperDelayOptions(mode),
            "The delay before Beppi dashes across the screen. This is marked in terms of the number of scoots. A '+' or a '++' indicates that the next scoot is starting, but not finishing (with '++' lasting longer than '+')."
        ),
        new RngSpot(
            ClownBumperCarDriftDirection, "Phase 1", "Bumper Car Drift Direction", RngShape.StartPool, true, false,
            mode => ClownDriftOptions(mode),
            "The direction the car drifts between dashes."
        ),
        new RngSpot(
            ClownDuckTypePatternString, "Phase 1", "Duck Type Pattern", RngShape.Choice, true, false,
            mode => ClownDuckPatternOptions(mode),
            "The duck type."
        ) { CompoundWith = ClownDuckTypePattern, Badge = RngBadgeKind.Order,
            CompoundStartOptions = (mode, patternIndex) => ClownDuckStartOptions(mode, patternIndex),
            CompoundPrimaryLabel = "Pattern", CompoundSecondaryLabel = "Start at",
            UiEasy = RngUi.Radio },
        new RngSpot(
            ClownDuckTypePattern, "Phase 1", "Duck Type", RngShape.Choice, true, false,
            mode => ClownDuckTypeOptions(mode),
            null
        ) { CompoundSecondary = true, UiEasy = RngUi.Radio },
        DogSetSpot(ClownDogSpawnSet, ClownDogSpawnPosition, "Dog Balloons Spawn Pattern", "Starting location",
            "The pipe(s) that dog balloons come out from."),
        new RngSpot(ClownDogSpawnPosition, "Phase 2", "Dog Spawn Position", RngShape.Choice, true, false,
            mode => new RngOption[0], null) { CompoundSecondary = true },
        DogSetSpot(ClownDogDelaySet, ClownDogDelay, "Dog Delay Pattern", "First delay", DogDelayHint),
        DogCycleSpot(ClownDogDelay, ClownDogDelaySet, "Dog Delay Pattern", DogDelayHint),
        DogSetSpot(ClownDogTypeSet, ClownDogType, "Dog Type Pattern", "First dog", DogTypeHint),
        DogCycleSpot(ClownDogType, ClownDogTypeSet, "Dog Type Pattern", DogTypeHint),
        CoasterDelaySpot("Phase 2", LevelProperties.Clown.States.HeliumTank, true),
        CoasterDelaySpot("Phase 2", LevelProperties.Clown.States.HeliumTank, false),
        new RngSpot(
            ClownHorseType, "Phase 3", "Horse Type", RngShape.StartPool, true, false,
            mode => ClownHorseTypeOptions(mode),
            "The horse type."
        ),
        new RngSpot(
            ClownHorseSide, "Phase 3", "Horse Side", RngShape.Choice, true, false,
            mode => Fixed("Left", "Right"),
            "The side the horse appears at."
        ) { PerEvent = true },
        CoasterDelaySpot("Phase 3", LevelProperties.Clown.States.CarouselHorse, true),
        CoasterDelaySpot("Phase 3", LevelProperties.Clown.States.CarouselHorse, false),
        CoasterDelaySpot("Phase 4", LevelProperties.Clown.States.Swing, true),
        CoasterDelaySpot("Phase 4", LevelProperties.Clown.States.Swing, false)
    };

    public static readonly RngSpot[] Dragon = {
        new RngSpot(
            DragonMainPattern, "Phase 1", "Overall Pattern", RngShape.StartPool, true, true,
            mode => DragonTailCycleOptions(mode, LevelProperties.Dragon.States.Main, 0),
            "The Phase 1 pattern."
        ),
        new RngSpot(
            DragonMainPeashot, "Phase 1", "Peashot Pattern", RngShape.Choice, true, false,
            mode => DragonPeashotOptions(mode, LevelProperties.Dragon.States.Main, 0),
            "The pattern for the peashot attack. A 'P' means a burst of rings, while a number means the delay between them."
        ) { PerEvent = true },
        new RngSpot(
            DragonMainMeteor, "Phase 1", "Meteor Pattern", RngShape.Choice, true, false,
            mode => DragonMeteorOptions(mode, LevelProperties.Dragon.States.Main, 0),
            "The pattern for the meteor attack."
        ) { PerEvent = true, Available = mode => DragonCycleHas(mode, LevelProperties.Dragon.States.Main, 0, LevelProperties.Dragon.Pattern.Meteor) },
        new RngSpot(
            DragonGeneric1Pattern, "Phase 2", "Overall Pattern", RngShape.StartPool, true, true,
            mode => DragonTailCycleOptions(mode, LevelProperties.Dragon.States.Generic, 0),
            "The Phase 2 pattern."
        ),
        new RngSpot(
            DragonGeneric1Peashot, "Phase 2", "Peashot Pattern", RngShape.Choice, true, false,
            mode => DragonPeashotOptions(mode, LevelProperties.Dragon.States.Generic, 0),
            "The pattern for the peashot attack. A 'P' means a burst of rings, while a number means the delay between them."
        ) { PerEvent = true, Available = mode => DragonCycleHas(mode, LevelProperties.Dragon.States.Generic, 0, LevelProperties.Dragon.Pattern.Peashot) },
        new RngSpot(
            DragonGeneric1Meteor, "Phase 2", "Meteor Pattern", RngShape.Choice, true, false,
            mode => DragonMeteorOptions(mode, LevelProperties.Dragon.States.Generic, 0),
            "The pattern for the meteor attack."
        ) { PerEvent = true },
        new RngSpot(
            DragonGeneric2Pattern, "Phase 3", "Overall Pattern", RngShape.StartPool, false, true,
            mode => DragonTailCycleOptions(mode, LevelProperties.Dragon.States.Generic, 1),
            "The Phase 3 pattern."
        ) { OnlyFor = Level.Mode.Normal },
        new RngSpot(
            DragonGeneric2Peashot, "Phase 3", "Peashot Pattern", RngShape.Choice, false, false,
            mode => DragonPeashotOptions(mode, LevelProperties.Dragon.States.Generic, 1),
            "The pattern for the peashot attack. A 'P' means a burst of rings, while a number means the delay between them."
        ) { PerEvent = true, OnlyFor = Level.Mode.Normal },
        new RngSpot(
            DragonGeneric2Meteor, "Phase 3", "Meteor Pattern", RngShape.Choice, false, false,
            mode => DragonMeteorOptions(mode, LevelProperties.Dragon.States.Generic, 1),
            "The pattern for the meteor attack."
        ) { PerEvent = true, OnlyFor = Level.Mode.Normal }
    };

    public static readonly RngSpot[] Bee = {
        new RngSpot(
            BeeGuardAttackDelay, "Phase 1", "Police Bee Attack Delay", RngShape.Float, true,
            BeeGuardAttackRange,
            "The delay before the police bee's attack."
        ) { PerEvent = true },
        new RngSpot(
            BeeGenericPattern, "Phase 2", "Overall Pattern", RngShape.StartPool, true, true,
            mode => BeeCycleOptions(mode),
            "The phase 2 pattern."
        ),
        new RngSpot(
            BeeOrbsDirection, "Phase 2", "Orbs Direction", RngShape.Choice, true, false,
            mode => Fixed("Left", "Right"),
            "The side that Rumor comes from on the Orbs attack."
        ) { PerEvent = true },
        new RngSpot(
            BeeTrianglesDirection, "Phase 2", "Triangles Direction", RngShape.Choice, true, false,
            mode => Fixed("Left", "Right"),
            "The side that Rumor comes from on the Triangles attack."
        ) { PerEvent = true },
        new RngSpot(
            BeePlatform, "Platforms", "Missing Platform", RngShape.Choice, true, false,
            mode => Fixed("0", "1", "2", "3"),
            "Which platform (0 = leftmost) goes missing, one row at a time, starting with the first row that spawns after the initial filled-in set. Rows alternate between having 3 and 4 platforms, so the valid range alternates between 0-2 and 0-3. There are also very complicated rules that make some platforms not actually go missing. You can either build a sequence with the cyclers, or head to https://myekul.com/runner-resources/#rumorTool to generate a platform sequence through a UI to then paste into the textbox below."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy, PasteSteps = true,
            // platform rows alternate between 3 and 4 platforms, starting with 3
            StepMaxIndex = e => e % 2 == 0 ? 2 : 3 }
    };

    public static readonly RngSpot[] Robot = {
        new RngSpot(
            RobotHeadHeight, "Phase 2", "Head Height", RngShape.StartPool, true, false,
            mode => RobotHeightOptions(mode),
            "The height the flying head re-enters the screen at."
        ) { Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            RobotGemColor, "Final Phase", "Gem Color", RngShape.StartPool, true, false,
            mode => RobotGemOptions(mode),
            "The color of the first gem attack."
        ) { Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            RobotGemDuration, "Final Phase", "Gem Attack Duration", RngShape.Float, true,
            mode => RobotGemTimerRange(mode, delay: false),
            "How long each gem attack last for in seconds."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            RobotGemDelay, "Final Phase", "Gem Attack Delay", RngShape.Float, true,
            mode => RobotGemTimerRange(mode, delay: true),
            "The delay between gem attacks."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy }
    };

    public static readonly RngSpot[] SallyStagePlay = {
        new RngSpot(
            SallyMainPattern, "Phase 1", "Overall Pattern", RngShape.StartPool, true, true,
            mode => SallyCycleOptions(mode),
            "The phase 1 pattern. A \"Jump\" entry can repeat a random number of times, see the \"Jump Count\" option."
        ),
        new RngSpot(
            SallyJumpType, "Phase 1", "Jump Type", RngShape.StartPool, true, true,
            mode => SallyJumpTypeOptions(mode),
            "The type of Sally's jump. Phase 2 uses a different list that isn't random at all."
        ),
        new RngSpot(
            SallyJumpCount, "Phase 1", "Jump Count", RngShape.StartPool, true, true,
            mode => SallyJumpCountOptions(mode),
            "How many times Sally will jump per \"Jump\" pattern. This list continues off into phase 2."
        ),
        new RngSpot(
            SallyTeleportOffset, "Phase 1", "Teleport Offset", RngShape.StartPool, true, false,
            mode => SallyTeleportOptions(mode),
            "How far away from the player Sally will land back on screen after a teleport."
        ),
        new RngSpot(
            SallyPhase2Pattern, "Phase 2", "Overall Pattern", RngShape.StartPool, true, true,
            mode => SallyPhase2PatternOptions(mode),
            "The phase 2 pattern."
        ),
        new RngSpot(
            SallyAngelPattern, "Phase 3", "Overall Pattern", RngShape.Choice, true, false,
            mode => SallyAngelPatternOptions(mode),
            "The Phase 3 pattern. It can only start from Meteor because the game randomly chooses an entry in the list and then advances to the next Meteor before the first attack."
        ) { CompoundWith = SallyAngelStart, Badge = RngBadgeKind.Order, Available = mode => mode != Level.Mode.Easy,
            CompoundStartOptions = (mode, patternIndex) => SallyAngelStartOptions(mode, patternIndex),
            CompoundPrimaryLabel = "Pattern", CompoundSecondaryLabel = "Start at" },
        new RngSpot(
            SallyAngelStart, "Phase 3", "Overall Pattern Start", RngShape.Choice, true, false,
            mode => new RngOption[0],
            null
        ) { CompoundSecondary = true, Available = mode => mode != Level.Mode.Easy }
    };

    public static readonly RngSpot[] Mouse = {
        new RngSpot(
            MouseMainPattern, "Phase 1", "Overall Pattern", RngShape.StartPool, true, true,
            mode => MouseCycleOptions(mode),
            "The phase 1 pattern. It cannot start from Dash because the game randomly chooses an entry in the list and then advances to the next non-Dash one before the first attack."
        ) { Badge = RngBadgeKind.Restricted },
        new RngSpot(
            MouseCherryBomb, "Phase 1", "Cherry Bomb Pattern", RngShape.Choice, true, false,
            mode => MouseCherryBombOptions(mode),
            "The cherry bomb pattern. A dash in-between numbers represents a pause between cherry bombs."
        ) { PerEvent = true },
        new RngSpot(
            MouseCatapult, "Phase 1", "Catapult Pattern", RngShape.Choice, true, false,
            mode => MouseCatapultOptions(mode),
            "The objects flung from the catapult, from top to bottom. 'C' = Coin, 'G' = Parry, 'P' = Bottle Cap, 'N' = Nut, 'B' = Bolt"
        ) { PerEvent = true },
        new RngSpot(
            MouseMoveMaxX, "Phase 1", "Move Max X", RngShape.Float, true,
            mode => MouseMoveRange(mode),
            "How far to the left Werner can travel in phase 1."
        ) { PerEvent = true },
        new RngSpot(
            MouseBrokenMoveMaxX, "Phase 2", "Move Max X", RngShape.Float, true,
            mode => MouseBrokenMoveRange(mode),
            "How far Werner scoots in phase 2."
        ) { PerEvent = true },
        new RngSpot(
            MouseBottlecapPattern, "Phase 2", "Bottlecap Pattern", RngShape.Choice, true, false,
            mode => SetOptions(MouseBottlecapRows(mode).Length),
            "The bottle cap that swings forward. There are two independent patterns, one for each side of the room. Both walls use the same pattern list, but can start at different locations. A full wall attack pauses that side's cycle."
        ) { Available = mode => mode != Level.Mode.Easy, Badge = RngBadgeKind.Order,
            CompoundWith = MouseBottlecapLeft, CompoundSecondStart = MouseBottlecapRight,
            CompoundStartOptions = MouseBottlecapStarts, CompoundPrimaryLabel = "Pattern",
            CompoundSecondaryLabel = "Left Starting Position" },
        new RngSpot(MouseBottlecapLeft, "Phase 2", "Left Starting Position", RngShape.Choice, true, false,
            mode => NamedOptions(BottlecapNames), null
        ) { CompoundSecondary = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(MouseBottlecapRight, "Phase 2", "Right Starting Position", RngShape.Choice, true, false,
            mode => NamedOptions(BottlecapNames), null
        ) { CompoundSecondary = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(MouseFullWallDelay, "Phase 2", "Full Wall Attack Delay", RngShape.Float, true,
            MouseFullWallRange,
            "The delay before the full wall attack. This attack happens on the side the player is on. The wall attack will wait for its moving bottlecaps to finish before attacking."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(MouseCatPattern, "Phase 3", "Overall Pattern", RngShape.StartPool, true, true,
            mode => NamedOptions(Array.ConvertAll(MouseCatState(mode)?.patterns ?? new LevelProperties.Mouse.Pattern[0], MousePatternLabel)),
            "The phase 3 pattern. Ghosts is skipped if no ghosts need to respawn."
        ) { Available = mode => mode != Level.Mode.Easy },
        new RngSpot(MouseGhostSpawnOrder, "Phase 3", "Ghost Spawn Order", RngShape.Choice, true, false,
            MouseGhostOrderOptions,
            "The order in which ghosts will spawn. Only missing ghosts spawn." + MouseGhostLegend
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(MouseGhostSpawnHeight, "Phase 3", "Ghost Spawn Height", RngShape.Float, true,
            mode => new RngFloatRange(-35f, 35f, 1f, 0f),
            "The vertical offset for each ghost spawn, in spawn order. Negative values move it down and positive values move it up."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(MouseGhostAttackOrder, "Phase 3", "Ghost Attack Order", RngShape.Choice, true, false,
            MouseGhostOrderOptions,
            "The oder in which ghosts attack. Unavailable ghosts are skipped. Every attack is pink on Regular and every second attack is pink on Expert." + MouseGhostLegend
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(MouseGhostAttackDelay, "Phase 3", "Ghost Attack Delay", RngShape.Float, true,
            mode => {
                MinMax delay = MouseCatState(mode)?.ghostMouse.attackDelayRange;
                if (delay == null) return default(RngFloatRange);
                return new RngFloatRange(delay.min, delay.max, 0.01f, (delay.min + delay.max) / 2f);
            },
            "The delay between each ghost attack. The first attack uses a fixed delay."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(MouseTilePattern, "Phase 3", "Falling Tile Pattern", RngShape.StartPool, true, true,
            MouseTileOptions,
            "The direction of the falling tiles. The direction alternates with each paw swipe."
        ) { Available = mode => mode != Level.Mode.Easy }
    };

    public static readonly RngSpot[] Pirate = {
        new RngSpot(
            PiratePhase2Overall, "Phase 2", "Overall Pattern", RngShape.Choice, true, false,
            mode => PirateListOptions(mode, 1),
            "The phase 2 pattern."
        ) { CompoundWith = PiratePhase2OverallStart, Badge = RngBadgeKind.Order, Available = mode => mode != Level.Mode.Easy,
            CompoundStartOptions = (mode, listIndex) => PirateListStartOptions(mode, 1, listIndex),
            CompoundPrimaryLabel = "Attack order", CompoundSecondaryLabel = "First attack" },
        new RngSpot(
            PiratePhase2OverallStart, "Phase 2", "Overall Start", RngShape.Choice, true, false,
            mode => new RngOption[0],
            null
        ) { CompoundSecondary = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            PiratePhase3Overall, "Phase 3", "Overall Pattern", RngShape.Choice, true, false,
            mode => PirateListOptions(mode, 2),
            "The phase 3 pattern."
        ) { CompoundWith = PiratePhase3OverallStart, Badge = RngBadgeKind.Order, Available = mode => mode != Level.Mode.Easy,
            CompoundStartOptions = (mode, listIndex) => PirateListStartOptions(mode, 2, listIndex),
            CompoundPrimaryLabel = "Attack order", CompoundSecondaryLabel = "First attack" },
        new RngSpot(
            PiratePhase3OverallStart, "Phase 3", "Overall Start", RngShape.Choice, true, false,
            mode => new RngOption[0],
            null
        ) { CompoundSecondary = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            PiratePhase4Overall, "Phase 4", "Overall Pattern", RngShape.StartPool, true, true,
            mode => PirateCycleOptions(mode, 3),
            "The phase 4 pattern."
        ) { Available = mode => mode == Level.Mode.Easy },
        new RngSpot(
            PiratePhase7Overall, "Phase 7", "Overall Pattern", RngShape.StartPool, true, true,
            mode => PirateCycleOptions(mode, 6),
            "The phase 7 pattern."
        ) { Available = mode => mode == Level.Mode.Easy },
        new RngSpot(
            PiratePhase1Gun, "Phase 1", "Gun Pattern", RngShape.Choice, true, false,
            mode => PirateGunOptions(mode, 0),
            "The phase 1 gun pattern. the number after D indicates a delay, while a number after a P indicates how many bullets are fired."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            PiratePhase2Gun, "Phase 2", "Gun Pattern", RngShape.Choice, true, false,
            mode => PirateGunOptions(mode, 1),
            "The phase 2 gun pattern. the number after D indicates a delay, while a number after a P indicates how many bullets are fired."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            PiratePhase3Gun, "Phase 3", "Gun Pattern", RngShape.Choice, true, false,
            mode => PirateGunOptions(mode, 2),
            "The phase 3 gun pattern. the number after D indicates a delay, while a number after a P indicates how many bullets are fired."
        ) { PerEvent = true },
        new RngSpot(
            PiratePhase4Gun, "Phase 4", "Gun Pattern", RngShape.Choice, true, false,
            mode => PirateGunOptions(mode, 3),
            "The phase 4 gun pattern. the number after D indicates a delay, while a number after a P indicates how many bullets are fired."
        ) { PerEvent = true },
        new RngSpot(
            PiratePhase5Gun, "Phase 5", "Gun Pattern", RngShape.Choice, true, false,
            mode => PirateGunOptions(mode, 4),
            "The phase 5 gun pattern. the number after D indicates a delay, while a number after a P indicates how many bullets are fired."
        ) { PerEvent = true, Available = mode => mode == Level.Mode.Easy },
        new RngSpot(
            PiratePhase6Gun, "Phase 6", "Gun Pattern", RngShape.Choice, true, false,
            mode => PirateGunOptions(mode, 5),
            "The phase 6 gun pattern. the number after D indicates a delay, while a number after a P indicates how many bullets are fired."
        ) { PerEvent = true, Available = mode => mode == Level.Mode.Easy },
        new RngSpot(
            PiratePhase7Gun, "Phase 7", "Gun Pattern", RngShape.Choice, true, false,
            mode => PirateGunOptions(mode, 6),
            "The phase 7 gun pattern. the number after D indicates a delay, while a number after a P indicates how many bullets are fired."
        ) { PerEvent = true, Available = mode => mode == Level.Mode.Easy },
        new RngSpot(
            PirateDogfishDelay, "Dogfish", "Dogfish Delay", RngShape.Float, true,
            mode => PirateDogfishRange(mode),
            "The delay between two dogfish."
        ) { PerEvent = true }
    };

    public static readonly RngSpot[] FlyingMermaid = {
        new RngSpot(
            MermaidMainPattern, "Phase 1", "Overall Pattern", RngShape.StartPool, true, true,
            mode => MermaidCycleOptions(mode, 0),
            "Which attack Cala's fixed cycle begins with; it then repeats the cycle in order."
        ),
        new RngSpot(
            MermaidGenericPattern, "Phase 2", "Overall Pattern", RngShape.StartPool, true, true,
            mode => MermaidCycleOptions(mode, 1),
            "Which attack the mid-fight state's fixed cycle begins with."
        ) { Available = mode => mode == Level.Mode.Easy },
        new RngSpot(
            MermaidFishType, "Phase 1", "Fish Type", RngShape.StartPool, true, true,
            mode => Fixed("Red", "Yellow"),
            "The fight carries exactly two fish (a red spreadshot and a yellow homer) in a shuffled order; this picks which one appears first."
        ),
        new RngSpot(
            MermaidSummonOrder, "Phase 1", "Summon Order", RngShape.Choice, true, false,
            mode => MermaidSummonOrderOptions(),
            "The fight shuffles the three summons once and then walks them. The two cyclic orders cover every vanilla shuffle; First Summon chooses where that cycle begins."
        ) { CompoundWith = MermaidSummonStart, Badge = RngBadgeKind.Order,
            CompoundStartOptions = (mode, orderIndex) => MermaidSummonStartOptions(orderIndex),
            CompoundPrimaryLabel = "Summon order", CompoundSecondaryLabel = "First summon" },
        new RngSpot(
            MermaidSummonStart, "Phase 1", "Summon Start", RngShape.Choice, true, false,
            mode => new RngOption[0],
            null
        ) { CompoundSecondary = true },
#if !v1_0
        new RngSpot(
            MermaidSpreadPink, "Phase 1", "Spreadshot Parry Pattern", RngShape.StartPool, true, false,
            mode => MermaidPinkOptions(mode),
            "The spreadshot fish walks a fixed sequence of regular and parryable shots; this picks where the sequence begins."
        ),
#endif
        new RngSpot(
            MermaidRedFishPattern, "Phase 1", "Red Fish Attack Pattern", RngShape.StartPool, true, true,
            mode => MermaidStringListOptions(mode, state => state.spreadshotFish.shootString),
            "The red fish walks a fixed set of attack patterns; this picks the first one. Each row determines the vanilla speed, shot count and angle range together."
        ),
        new RngSpot(
            MermaidPufferfishPattern, "Phase 1", "Pufferfish Pattern", RngShape.Choice, true, false,
            mode => MermaidStringListOptions(mode, state => state.pufferfish.spawnString),
            "One pufferfish spawn row is picked per summon attack and walked from a starting location; each block below edits one attack."
        ) { PerEvent = true, CompoundWith = MermaidPufferfishStart, Badge = RngBadgeKind.Sequence,
            CompoundStartOptions = (mode, patternIndex) => MermaidPufferfishStartOptions(mode, patternIndex),
            CompoundPrimaryLabel = "Pattern string", CompoundSecondaryLabel = "Starting location" },
        new RngSpot(
            MermaidPufferfishStart, "Phase 1", "Pufferfish Starting Location", RngShape.Choice, true, false,
            mode => new RngOption[0],
            null
        ) { PerEvent = true, CompoundSecondary = true },
        new RngSpot(
            MermaidPufferfishParry, "Phase 1", "Pufferfish Parry Spacing", RngShape.Choice, true, false,
            mode => MermaidRangeOptions(mode, state => state.pufferfish.pinkPufferSpawnRange),
            "How many pufferfish spawn before a pink (parryable) one, re-rolled per pink cycle."
        ) { PerEvent = true },
        new RngSpot(
            MermaidPillarStart, "Phase 3", "Pillar Positions", RngShape.StartPool, true, false,
            mode => MermaidStringListOptions(mode, state => state.coral.yellowDotPosString),
            "The final phase walks a fixed set of pillar height rows; this picks where the walk begins."
        ),
        new RngSpot(
            MermaidPillarDelay, "Phase 3", "Yellow Dot Delay", RngShape.Float, true,
            mode => MermaidPillarDelayRange(mode),
            "The delay between yellow-dot waves, re-rolled before every wave."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy }
    };

    public static readonly RngSpot[] Train = {
        new RngSpot(
            TrainPumpkinSide, "Main", "Pumpkin Side", RngShape.Choice, true, false,
            mode => Fixed("Left", "Right"),
            "Which side the first pumpkin drops from; the pumpkins then strictly alternate sides for the whole fight."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true,
            Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            TrainStartingGhoul, "Lollipop Ghoul", "Starting Ghoul", RngShape.Choice, true, false,
            mode => Fixed("Left", "Right"),
            "Which lollipop ghoul pops out first; the two then take turns for the rest of the phase."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true }
    };

    public static readonly RngSpot[] DicePalace = {
        new RngSpot(
            DiceHeart1, "Board", "Heart Position 1", RngShape.Choice, true, false,
            mode => Numbered(1, 3),
            "Where the first heart sits on the top row of the board; re-rolled whenever the board resets."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            DiceHeart2, "Board", "Heart Position 2", RngShape.Choice, true, false,
            mode => Numbered(4, 3),
            "Where the second heart sits on the middle row of the board; re-rolled whenever the board resets."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            DiceHeart3, "Board", "Heart Position 3", RngShape.Choice, true, false,
            mode => Numbered(7, 3),
            "Where the third heart sits on the bottom row of the board; re-rolled whenever the board resets."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            DiceCigarSpit, "Mr. Wheezy", "Spit Attack Count", RngShape.StartPool, true, false,
            mode => DiceStringSplitOptions(mode, state => state.spiralSmoke.attackCount),
            "How many shots Mr. Wheezy's first spit lasts; he then walks the count cycle with every further spit."
        ) { Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            DiceChipsPattern, "Chips Bettigan", "Attack Pattern", RngShape.StartPool, true, false,
            mode => DiceChipsOptions(mode),
            "The chip attack order Chips starts on (each entry is the chip positions of one volley); he then walks the rows in order."
        ),
        new RngSpot(DiceDominoOverall, "Pip and Dot", "Overall Pattern", RngShape.StartPool, true, true,
            mode => NamedOptions(Array.ConvertAll(DominoState(mode)?.patterns ?? new LevelProperties.DicePalaceDomino.Pattern[0],
                attack => attack == LevelProperties.DicePalaceDomino.Pattern.BouncyBall ? "Diamond" : "Bird")),
            "Choose the first attack in the repeating cycle. Bird attacks leave all three diamond patterns in place."
        ) { Available = DominoAvailable },
        new RngSpot(DiceDominoAngle, "Pip and Dot", "Diamond Angle Pattern", RngShape.StartPool, true, false,
            mode => DominoDiamondOptions(mode, ball => ball.angleString, angle => angle + "°"),
            "Launch angle from horizontal. Higher angles give steeper bounces. The cycle advances with each diamond."
        ) { Available = DominoAvailable },
        new RngSpot(DiceDominoDirection, "Pip and Dot", "Diamond Direction Pattern", RngShape.StartPool, true, false,
            mode => DominoDiamondOptions(mode, ball => ball.upDownString, direction => direction == "U" ? "Up" : "Down"),
            "Initial direction of each diamond before it bounces. This cycle is independent of angle and parryability."
        ) { Available = DominoAvailable },
        new RngSpot(DiceDominoParry, "Pip and Dot", "Diamond Parry Pattern", RngShape.StartPool, true, false,
            mode => DominoDiamondOptions(mode, ball => ball.projectileTypeString, type => type == "P" ? "Pink" : "Regular"),
            "Choose where the sequence of regular and parryable pink diamonds begins."
        ) { Available = DominoAvailable },
        new RngSpot(DiceDominoDiamondDelay, "Pip and Dot", "Diamond Recovery Delay", RngShape.Float, true,
            mode => DominoRecoveryRange(mode, true),
            "Seconds to wait after the diamond attack animation ends. The same delay applies after every diamond."
        ) { Available = mode => mode != Level.Mode.Easy, OncePerFight = true, Badge = RngBadgeKind.Once },
        new RngSpot(DiceDominoBirdDelay, "Pip and Dot", "Bird Recovery Delay", RngShape.Float, true,
            mode => DominoRecoveryRange(mode, false),
            "Seconds to wait after the bird attack animation ends. The same delay applies after every bird."
        ) { Available = DominoAvailable, OncePerFight = true, Badge = RngBadgeKind.Once },
        new RngSpot(
            DiceRabbitPattern, "Hopus Pocus", "Overall Pattern", RngShape.StartPool, true, true,
            mode => DiceRabbitCycleOptions(mode),
            "Which attack Hopus Pocus starts his fixed cycle with; it then repeats the cycle in order."
        ),
        new RngSpot(
            DiceRabbitParrySide, "Hopus Pocus", "Parry Side", RngShape.Choice, true, false,
            mode => Fixed("Top", "Bottom"),
            "Which side the magic parry orbs come from for this difficulty."
        ),
        new RngSpot(
            DiceRouletteOverall, "Pirouletta", "Overall Pattern", RngShape.StartPool, true, true,
            mode => DiceRouletteCycleOptions(mode),
            "Whether the roulette's first round is a twirl or a marble drop; the round types then follow the cycle in order."
        ),
        new RngSpot(
            DiceRouletteTwirl, "Pirouletta", "Twirl Amount", RngShape.Choice, true, false,
            mode => Fixed("4", "5"),
            "How many crossings one twirl lasts, re-rolled per twirl. Simple and Expert always twirl 5 times."
        ) { PerEvent = true, Available = mode => mode == Level.Mode.Normal },
        new RngSpot(
            DiceMemoryCardSet, "Mr. Chimes", "Card Sequence", RngShape.Choice, true, false,
            mode => DiceMemoryRows(mode, state => state.flippyCard.patternOrder),
            "The card layout used for the whole matching game, picked once per fight (1 = Cuphead/Chips, 2 = Flowers/Shield, 3 = Spindle/Mugman)."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            DiceMemoryAnglePattern, "Mr. Chimes", "Angle Pattern", RngShape.Choice, true, false,
            mode => DiceMemoryRows(mode, state => state.stuffedToy.angleString),
            "The fight picks one angle row once; Starting Angle chooses its initial entry. Wrong guesses then advance through that row in order."
        ) { CompoundWith = DiceMemoryAngleStart, Badge = RngBadgeKind.Order,
            Available = mode => mode != Level.Mode.Hard,
            CompoundStartOptions = (mode, patternIndex) => DiceMemoryRowOptions(mode, patternIndex, state => state.stuffedToy.angleString),
            CompoundPrimaryLabel = "Angle pattern", CompoundSecondaryLabel = "Starting angle" },
        new RngSpot(
            DiceMemoryAngleStart, "Mr. Chimes", "Starting Angle", RngShape.Choice, true, false,
            mode => new RngOption[0],
            null
        ) { CompoundSecondary = true, Available = mode => mode != Level.Mode.Hard },
        new RngSpot(
            DiceMemoryAngle, "Mr. Chimes", "Angle", RngShape.StartPool, true, false,
            mode => DiceMemoryFirstRow(mode, state => state.stuffedToy.angleString),
            "The stuffed toy's initial angle. After a wrong guess, it advances to the next angle in the row."
        ) { Available = mode => mode == Level.Mode.Hard },
        new RngSpot(
            DiceMemoryMaxCount, "Mr. Chimes", "Bounce Count", RngShape.StartPool, true, true,
            mode => DiceMemoryFirstRow(mode, state => state.stuffedToy.bounceCount),
            "How many bounces pass before Angle Addition advances; the 2/4 cycle then alternates. Expert only, because other difficulties add 0 degrees."
        ) { Available = mode => mode == Level.Mode.Hard },
        new RngSpot(
            DiceMemoryAngleAdd, "Mr. Chimes", "Angle Addition", RngShape.StartPool, true, true,
            mode => DiceMemoryFirstRow(mode, state => state.stuffedToy.angleAdditionString),
            "The first angle adjustment applied when the bounce-count cycle advances, or early after a wrong guess; later adjustments follow the fixed cycle. Expert only."
        ) { Available = mode => mode == Level.Mode.Hard },
        new RngSpot(
            DiceMemoryShotDelay, "Mr. Chimes", "Shot Delay", RngShape.Float, true,
            mode => DiceMemoryShotDelayRange(mode),
            "The delay between the stuffed toy's shots, re-rolled for every shot."
        ) { PerEvent = true }
    };

#if v1_3
    public static readonly RngSpot[] Cowboy = {
        CowboyCompound(CowboyCartPattern, CowboyCartStart, "Phase 1", "Cart Attack Pattern",
            mode => CowboyPatternOptions(mode, 0, state => state.cart.cartAttackString),
            (mode, row) => CowboyCompoundStartOptions(mode, 0, state => state.cart.cartAttackString, row, CowboyCartLabel, attack => attack == "S"),
            "One cart pattern is chosen and then walked in order (S = Snake, B = Beam, M = Hide). The first attack is always Snake, so only Snake entries can be selected as the start."),
        CowboySecondary(CowboyCartStart, "Phase 1", "Cart Attack Pattern", null),

        CowboyCompound(CowboySnakeShotCount, CowboySnakeShotCountStart, "Phase 1", "Snake Shot Count",
            mode => CowboyPatternOptions(mode, 0, state => state.snakeAttack.shotsPerAttack),
            (mode, row) => CowboyCompoundStartOptions(mode, 0, state => state.snakeAttack.shotsPerAttack, row, CowboyNumberLabel, null),
            "The shot-count pattern used by the Snake attack, and the entry it begins on."),
        CowboySecondary(CowboySnakeShotCountStart, "Phase 1", "Snake Shot Count", null),

        CowboyCompound(CowboySnakeOffset, CowboySnakeOffsetStart, "Phase 1", "Snake Offset",
            mode => CowboyPatternOptions(mode, 0, state => state.snakeAttack.snakeOffsetString),
            (mode, row) => CowboyCompoundStartOptions(mode, 0, state => state.snakeAttack.snakeOffsetString, row, CowboyNumberLabel, null),
            "The vertical offset applied to the pair of oil blobs relative to the player's position."),
        CowboySecondary(CowboySnakeOffsetStart, "Phase 1", "Snake Offset", null),

        CowboyCompound(CowboySnakeWidth, CowboySnakeWidthStart, "Phase 1", "Snake Width",
            mode => CowboyPatternOptions(mode, 0, state => state.snakeAttack.snakeWidthString),
            (mode, row) => CowboyCompoundStartOptions(mode, 0, state => state.snakeAttack.snakeWidthString, row, CowboyNumberLabel, null),
            "The vertical separation between the two oil blobs in each Snake shot."),
        CowboySecondary(CowboySnakeWidthStart, "Phase 1", "Snake Width", null),

        CowboyCompound(CowboyBackshotDelay, CowboyBackshotDelayStart, "Phase 1", "Backshot Spawn Delay",
            mode => CowboyPatternOptions(mode, 0, state => state.backshotEnemy.spawnDelay),
            (mode, row) => CowboyCompoundStartOptions(mode, 0, state => state.backshotEnemy.spawnDelay, row, CowboyNumberLabel, null),
            "The delay pattern before each backshot enemy appears."),
        CowboySecondary(CowboyBackshotDelayStart, "Phase 1", "Backshot Spawn Delay", null),

        CowboyCompound(CowboyBackshotHigh, CowboyBackshotHighStart, "Phase 1", "Backshot High Position",
            mode => CowboyPatternOptions(mode, 0, state => state.backshotEnemy.highSpawnPosition),
            (mode, row) => CowboyCompoundStartOptions(mode, 0, state => state.backshotEnemy.highSpawnPosition, row, CowboyNumberLabel, null),
            "The vertical position cycle used when Esther is on the upper track."),
        CowboySecondary(CowboyBackshotHighStart, "Phase 1", "Backshot High Position", null),

        CowboyCompound(CowboyBackshotLow, CowboyBackshotLowStart, "Phase 1", "Backshot Low Position",
            mode => CowboyPatternOptions(mode, 0, state => state.backshotEnemy.lowSpawnPosition),
            (mode, row) => CowboyCompoundStartOptions(mode, 0, state => state.backshotEnemy.lowSpawnPosition, row, CowboyNumberLabel, null),
            "The vertical position cycle used when Esther is on the lower track."),
        CowboySecondary(CowboyBackshotLowStart, "Phase 1", "Backshot Low Position", null),

        CowboyCompound(CowboyBackshotAnticipation, CowboyBackshotAnticipationStart, "Phase 1", "Backshot Anticipation",
            mode => CowboyPatternOptions(mode, 0, state => state.backshotEnemy.anticipationStartDistance),
            (mode, row) => CowboyCompoundStartOptions(mode, 0, state => state.backshotEnemy.anticipationStartDistance, row, CowboyNumberLabel, null),
            "How early each backshot enemy begins its attack animation."),
        CowboySecondary(CowboyBackshotAnticipationStart, "Phase 1", "Backshot Anticipation", null),

        CowboyStartPool(CowboyBackshotParry, "Phase 1", "Backshot Bullet Parry",
            mode => CowboySingleOptions(mode, 0, state => state.backshotEnemy.bulletParryString, CowboyParryLabel),
            "Which regular/parryable outcome begins the backshot bullet cycle.", true, null),

        CowboyCompound(CowboyBirdLanding, CowboyBirdLandingStart, "Phase 1", "Bird Landing Position",
            mode => CowboyPatternOptions(mode, 0, state => state.bird.bulletLandingPosition),
            (mode, row) => CowboyCompoundStartOptions(mode, 0, state => state.bird.bulletLandingPosition, row, CowboyBirdLandingLabel, null),
            "The landing X position for the projectile dropped by each bird. Values above -400 result in the projectile being dropped upon it turning around."),
        CowboySecondary(CowboyBirdLandingStart, "Phase 1", "Bird Landing Position", null),

        CowboyFloat(CowboyBirdDelay, "Phase 1", "Bird Spawn Delay",
            mode => CowboyFloatRange(mode, 0, state => state.bird.spawnDelayRange),
            "The delay before each bird spawn attempt.", null),

        CowboyStartPool(CowboyPhase2Pattern, "Phase 2", "Overall Pattern",
            mode => CowboyPhase2PatternOptions(mode),
            "Which attack begins the recurring phase-2 cycle after the forced transition Vacuum.", true, null),

        /*
        CowboyStartPool(CowboyVacuumTop, "Phase 2", "Vacuum Top Pattern",
            mode => CowboyRowOptions(mode, 1, state => state.debris.debrisTopSpawn),
            "The top-debris row used by the first normal Vacuum attack; later Vacuum attacks advance through the rows.", false, null),
        CowboyStartPool(CowboyVacuumBottom, "Phase 2", "Vacuum Bottom Pattern",
            mode => CowboyRowOptions(mode, 1, state => state.debris.debrisBottomSpawn),
            "The bottom-debris row used by the first normal Vacuum attack; later Vacuum attacks advance through the rows.", false, null),
        CowboyStartPool(CowboyVacuumSide, "Phase 2", "Vacuum Side Pattern",
            mode => CowboyRowOptions(mode, 1, state => state.debris.debrisSideSpawn),
            "The side-debris row used by the first normal Vacuum attack; later Vacuum attacks advance through the rows.", false, null),

        CowboyCompound(CowboyVacuumCurve, CowboyVacuumCurveStart, "Phase 2", "Vacuum Curve Pattern",
            mode => CowboyPatternOptions(mode, 1, state => state.debris.debrisCurveShotString),
            (mode, row) => CowboyCompoundStartOptions(mode, 1, state => state.debris.debrisCurveShotString, row, CowboyCurveLabel, null),
            "The curved-debris shot pattern and the entry it begins on."),
        CowboySecondary(CowboyVacuumCurveStart, "Phase 2", "Vacuum Curve Pattern", null),

        CowboyStartPool(CowboyVacuumDebrisType, "Phase 2", "Vacuum Debris Type",
            mode => CowboySingleOptions(mode, 1, state => state.debris.debrisTypeString, CowboyDebrisTypeLabel),
            "The debris-size cycle used during each Vacuum attack.", true, null),
        CowboyFloat(CowboyVacuumWarningDelay, "Phase 2", "Vacuum Warning Delay",
            mode => CowboyFloatRange(mode, 1, state => state.debris.warningDelayRange),
            "The delay before each normal Vacuum attack begins pulling debris.", null),
        */

        CowboyStartPool(CowboyRicochetDelay, "Phase 2", "Ricochet Delay",
            mode => CowboySingleOptions(mode, 1, state => state.ricochet.rainDelayString, CowboyNumberLabel),
            "The delay cycle used for each Ricochet attack.", true, null),
        CowboyStartPool(CowboyRicochetPosition, "Phase 2", "Ricochet Position",
            mode => CowboySingleOptions(mode, 1, state => state.ricochet.rainSpawnString, CowboyNumberLabel),
            "The horizontal spawn-position cycle used for each Ricochet attack.", true, null),
        CowboyStartPool(CowboyRicochetSpeed, "Phase 2", "Ricochet Speed",
            mode => CowboySingleOptions(mode, 1, state => state.ricochet.rainSpeedString, CowboyNumberLabel),
            "The speed cycle used for each Ricochet attack.", true, null),
        CowboyStartPool(CowboyRicochetParry, "Phase 2", "Ricochet Parry",
            mode => CowboySingleOptions(mode, 1, state => state.ricochet.splitParryString, CowboyParryLabel),
            "The regular/parryable cycle for Ricochet debris.", true, null),
        /*
        CowboyChoice(CowboyCoinCount, "Phase 2", "Coin Count",
            mode => CowboyCountOptions(mode, 1, state => state.ricochet.coinCountRange),
            "How many coins appear in each Ricochet coin volley.", null),
        CowboyFloat(CowboyCoinHeight, "Phase 2", "Coin Height",
            mode => CowboyFloatRange(mode, 1, state => state.ricochet.coinHeightRange),
            "The apex height rolled independently for each coin.", null),
        CowboyFloat(CowboyCoinSpeed, "Phase 2", "Coin Horizontal Speed",
            mode => CowboyFloatRange(mode, 1, state => state.ricochet.coinSpeedXRange),
            "The horizontal speed rolled independently for each coin.", null),
        */

        CowboyStartPool(CowboySausageParry, "Phase 3", "Sausage Bullet Parry",
            mode => CowboySingleOptions(mode, 2, state => state.sausageRun.bulletParry, CowboyParryLabel),
            "The regular/parryable cycle for the sausage turret's bullets.", true, null),
        CowboyStartPool(CowboySausageHeightTiming, "Phase 3", "Sausage Height Timing",
            mode => CowboyFirstRowOptions(mode, 2, state => state.sausageRun.timeTillSwitch, CowboyNumberLabel),
            "The delay cycle between ground/flying height changes.", true, null),
        CowboyOnceChoice(CowboyBeanPosition, "Phase 3", "Bean Position Pattern",
            mode => CowboyBeanPositionPatternOptions(mode),
            "One bean-position row is chosen for phase 3 and then walked from its first entry.", null),
        CowboyStartPool(CowboyBeanGroupDelay, "Phase 3", "Bean Group Delay",
            mode => CowboyFirstRowOptions(mode, 2, state => state.sausageRun.groupBeansDelayString, CowboyNumberLabel),
            "The delay cycle used between groups of beans.", true, null),
        CowboyStartPool(CowboyBeanExtend, "Phase 3", "Bean Extend Timer",
            mode => CowboySingleOptions(mode, 2, state => state.sausageRun.beansExtendTimer, CowboyNumberLabel),
            "How long each phase-3 bean waits before extending.", true, null),

        CowboyStartPool(CowboyCanBulletCount, "Phase 4", "Can Bullet Count",
            mode => CowboyFirstRowOptions(mode, 3, state => state.can.bulletCount, CowboyNumberLabel),
            "The bullet-count cycle used by each Can volley.", true,
            mode => mode != Level.Mode.Easy),
        CowboyStartPool(CowboyCanParry, "Phase 4", "Can Bullet Parry",
            mode => CowboySingleOptions(mode, 3, state => state.can.bulletParryString, CowboyParryLabel),
            "The regular/parryable cycle for Can bullets.", true, mode => mode != Level.Mode.Easy),
        /*
        CowboyStartPool(CowboyCanBeanExtend, "Phase 4", "Can Bean Extend Timer",
            mode => CowboySingleOptions(mode, 3, state => state.can.beanCanExtendTimer, CowboyNumberLabel),
            "How long each trigger-zone bean waits before extending.", true, mode => mode != Level.Mode.Easy),
        CowboyStartPool(CowboyCanBeanTop, "Phase 4", "Can Bean Top Position",
            mode => CowboyFirstRowOptions(mode, 3, state => state.can.beanCanPostionUpper, CowboyBeanPositionLabel),
            "The bean position cycle used when a player stands in an upper trigger zone.", true,
            mode => mode != Level.Mode.Easy),
        CowboyStartPool(CowboyCanBeanBottom, "Phase 4", "Can Bean Bottom Position",
            mode => CowboyFirstRowOptions(mode, 3, state => state.can.beanCanPositionLower, CowboyBeanPositionLabel),
            "The bean position cycle used when a player stands in a lower trigger zone.", true,
            mode => mode != Level.Mode.Easy),
        CowboyFloat(CowboyCanBeanSpeed, "Phase 4", "Can Bean Speed",
            mode => CowboyFloatRange(mode, 3, state => state.can.beanCanSpeed),
            "The speed rolled independently for each trigger-zone bean.",
            mode => mode != Level.Mode.Easy)
        */
    };

    public static readonly RngSpot[] OldMan = {
        new RngSpot(
            OldManMainPattern, "Phase 1", "Overall Pattern", RngShape.StartPool, true, true,
            mode => OldManCycleOptions(mode, 0),
            "Which attack Glumstone's fixed cycle begins with; the fight always opens on Cauldron or Geese, so Bear can never be first."
        ) { Badge = RngBadgeKind.Restricted },
        new RngSpot(
            OldManCauldronHeight, "Phase 1", "Cauldron Height Pattern", RngShape.StartPool, true, false,
            OldManCauldronHeightOptions,
            "Choose the first Cauldron row. Each number is one shot's target height at the end of its initial arc. Higher numbers aim higher. Each attack advances one row."
        ),
        new RngSpot(
            OldManCauldronParry, "Phase 1", "Cauldron Parry Pattern", RngShape.Choice, true, true,
            OldManCauldronParryOptions,
            "Choose the first shot for each Cauldron attack. Shots follow the list downward and wrap to the top. Parry shots are pink."
        ) { PerEvent = true, Badge = RngBadgeKind.CyclePerRound, RadioPlan = true },
        new RngSpot(
            OldManCauldronOffset, "Phase 1", "Cauldron Horizontal Offset", RngShape.Float, true,
            mode => new RngFloatRange(-15f, 14f, 1f, 0f, wholeNumbers: true),
            "Horizontal spawn offset per projectile. Negative moves left, positive moves right. The sequence continues across Cauldron attacks."
        ) { PerEvent = true },
        new RngSpot(
            OldManGeese, "Phase 1", "Geese Spawn Pattern", RngShape.StartPool, true, false,
            OldManGeeseOptions,
            "Choose the first goose by type, height and delay. Higher numbers fly higher. Only Normal and Small geese can hit you. The list continues across attacks and wraps to the top."
        ),
        new RngSpot(
            OldManPlatformRemoval, "Phase 1", "Platform Removal Order", RngShape.Choice, true, false,
            mode => OldManPlatformRemovalOptions(mode),
            "One row is picked at level start. Columns list platforms in removal order: Regular removes at 30%/60%, Expert at 20%/40%/70%, and Simple at 50% phase progress."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            OldManPlatformMovement, "Phase 1", "Platform Movement Pattern", RngShape.StartPool, true, false,
            mode => OldManPlatformMovementOptions(mode),
            "The flattened starting position in Glumstone's platform movement cycle. The game walks to the selected row's end, then continues at the beginning of the next row; removed platforms produce no visible movement, and already-moving platforms are skipped."
        ),
        new RngSpot(
            OldManPlatformMovementDelay, "Phase 1", "Platform Movement Delay", RngShape.Float, true,
            mode => OldManPlatformMovementDelayRange(mode),
            "The delay after a movement group starts, re-rolled each time none of its platforms were already moving."
        ) { PerEvent = true },
        new RngSpot(
            OldManClimberPosition, "Phase 1", "Climbing Gnome Spawn Position", RngShape.StartPool, true, true,
            OldManClimberOptions,
            "The first column is the platform and the second is the side the gnome climbs. Moving platforms are eligible. A removed platform skips the spawn and still consumes the full delay."
        ),
        new RngSpot(
            OldManClimberDelay, "Phase 1", "Climbing Gnome Spawn Delay", RngShape.Float, true,
            mode => OldManSpawnRange(OldManState(mode, 0).climberGnomes.spawnDelayRange),
            "Seconds after each climb attempt, including skipped spawns. The first climber appears without a randomized wait."
        ) { PerEvent = true },
        new RngSpot(
            OldManGroundPosition, "Phase 1", "Ground Gnome Spawn Position", RngShape.StartPool, true, true,
            OldManGroundOptions,
            "Occupied or spiked spots are skipped one frame at a time. At the active gnome limit (2 Simple, 3 Regular, 4 Expert), another delay rolls without advancing this list."
        ),
        new RngSpot(
            OldManGroundDelay, "Phase 1", "Ground Gnome Spawn Delay", RngShape.Float, true,
            mode => OldManSpawnRange(OldManState(mode, 0).turret.appearDelayRange),
            "Seconds before each spawn attempt, including the first. Standing close to the chosen spot can delay the gnome's appearance."
        ) { PerEvent = true },
        OldManGroundPattern(2, false),
        OldManGroundPattern(6, false),
        OldManGroundPattern(10, false),
        OldManGroundPattern(14, false),
        OldManGroundPattern(18, false),
        OldManGroundPattern(2, true),
        OldManGroundPattern(6, true),
        OldManGroundPattern(10, true),
        OldManGroundPattern(14, true),
        OldManGroundPattern(18, true),
        new RngSpot(
            OldManSpikeRecovery, "Phase 1", "Ground Spike Recovery Delay", RngShape.Float, true,
            mode => new RngFloatRange(0.5f, 1f, 0.01f, 0.75f),
            "Seconds before a floor spike returns to idle animation and can rise again after a gnome dies. Each idle restart consumes one step, across all floor positions."
        ) { PerEvent = true },
        new RngSpot(
            OldManPuppetBallSide, "Phase 2", "Ball Starting Side", RngShape.Choice, true, false,
            mode => Fixed("Left", "Right"),
            "Which puppet throws the ball first; the ball then alternates between the two puppets after every throw."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            OldManPuppetLeft, "Phase 2", "Left Puppet Position", RngShape.StartPool, true, true,
            mode => OldManFlattenedOptions(mode, state => state.hands.leftHandPosString),
            "The first cycle-driven vertical position the left puppet moves to before throwing; the phase-2 intro itself always starts at Middle."
        ),
        new RngSpot(
            OldManPuppetRight, "Phase 2", "Right Puppet Position", RngShape.StartPool, true, true,
            mode => OldManFlattenedOptions(mode, state => state.hands.rightHandPosString),
            "The first cycle-driven vertical position the right puppet moves to before throwing; the phase-2 intro itself always starts at Middle."
        ),
        new RngSpot(
            OldManGnomePosition, "Phase 2", "Gnome Spawn Position", RngShape.StartPool, true, true,
            mode => OldManGnomeOptions(mode, OldManGnomePosition),
            "Choose the first spawn position. If the previous gnome hasn't returned to a position, the game skips it and tries the next position one frame later. Only the position pattern advances on a skip."
        ) { LegacySelectionLabel = LegacyGnomeSetLabel },
        new RngSpot(
            OldManGnomeParry, "Phase 2", "Gnome Parry Pattern", RngShape.StartPool, true, true,
            mode => OldManParryOptions(OldManState(mode, 1)?.dwarf?.parryString),
            "Choose the first gnome in the cycle. Pink gnomes can be parried. Each spawn advances one entry."
        ),
        new RngSpot(
            OldManGnomeHeight, "Phase 2", "Gnome Jump Height", RngShape.StartPool, true, true,
            mode => OldManGnomeOptions(mode, OldManGnomeHeight),
            "Choose the first jump height. Higher values produce higher arcs. Gnomes aim at the player as they launch."
        ),
        new RngSpot(
            OldManGnomeDelay, "Phase 2", "Gnome Spawn Delay", RngShape.StartPool, true, true,
            mode => OldManGnomeOptions(mode, OldManGnomeDelay),
            "The first gnome has a fixed two-second wait. The selected delay follows that first spawn. The list continues in order and wraps to the top."
        ) { LegacySelectionLabel = LegacyGnomeSetLabel },
        OldManSide(OldManBossSide, "Boss Starting Direction", "The direction the boss moves first in Phase 3. It reverses direction at each edge."),
        new RngSpot(
            OldManTargets, "Phase 3", "Platform Target Pattern", RngShape.StartPool, true, true,
            OldManTargetOptions,
            "Each row lists the targeting order. The boss skips unavailable or already targeted platforms. Parrying the bell advances to the next row."
        ) { Available = mode => mode != Level.Mode.Easy },
        OldManStomachCycle(OldManBeforeBell, "Platforms Before Bell",
            mode => NamedOptions(FlattenedEntries(OldManState(mode, 2).gnomeLeader.platformParryString)),
            "How many platforms must be unavailable or already targeted before the boss spits a bone. Zero allows a bone immediately. Each bell round advances one entry."),
        OldManStomachCycle(OldManShotDelay, "Shot Delay",
            mode => OldManDelayOptions(OldManState(mode, 2).gnomeLeader.shotDelayString),
            "Wait before each shot attempt. The cycle continues through bell parries and advances even when no platform is available."),
        new RngSpot(
            OldManRecovery, "Phase 3", "Platform Recovery Delay", RngShape.Float, true,
            mode => new RngFloatRange(0f, 0.2f, 0.01f, 0.1f),
            "Seconds before each non-bell platform resets. Each bell parry rolls four delays from left to right, skipping the bell platform."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        OldManSide(OldManScubaSide, "Scuba Gnome Starting Side", "Where the first scuba gnome appears. Each subsequent gnome spawns on the opposite side."),
        OldManStomachCycle(OldManDartSpeed, "Scuba Gnome Dart Speed",
            mode => NamedOptions(Array.ConvertAll(FlattenedEntries(OldManState(mode, 2).scubaGnomes.scubaTypeString),
                type => type == "A" ? "Slow" : "Fast")),
            "Dart speed advances once per scuba gnome, even if it dies before firing."),
        OldManStomachCycle(OldManDartParry, "Scuba Gnome Parry Pattern",
            mode => OldManParryOptions(OldManState(mode, 2).scubaGnomes.dartParryableString),
            "Pink darts can be parried. The cycle advances when a scuba gnome spawns, even if it dies before firing."),
        OldManStomachCycle(OldManScubaDelay, "Scuba Gnome Spawn Delay",
            mode => OldManDelayOptions(OldManState(mode, 2).scubaGnomes.spawnDelayString),
            "The first scuba gnome appears immediately. Each delay follows a spawn. The list wraps to the top.")
    };

    public static readonly RngSpot[] SnowCult = {
        new RngSpot(
            SnowPhase1Pattern, "Phase 1", "Overall Pattern", RngShape.StartPool, true, true,
            mode => SnowCycleOptions(mode, 0, true),
            "Which Cones entry begins Mortimer's fixed phase-1 cycle; the fight always opens on Cones, so Whale and Cards cannot be first."
        ) { Badge = RngBadgeKind.Restricted },
        new RngSpot(
            SnowPhase1Position, "Phase 1", "Cones Attack Position", RngShape.StartPool, true, true,
            mode => SnowEntries(SnowState(mode, 0).quadShot.attackLocationString),
            "Where the first Cones shot aims; later Cones shots continue through the location cycle in order. This does not affect Whale or Cards."
        ),
        new RngSpot(
            SnowRecovery, "Phase 1", "Attack Recovery Delay", RngShape.StartPool, true, true,
            mode => SnowEntries(SnowState(mode, 0).wizard.wizardHesitationString, SnowSeconds),
            "Recovery time after Cones, Whale or Cards. All three attacks share this cycle."
        ),
        new RngSpot(
            SnowConesMovement, "Phase 1", "Cones Movement Pattern", RngShape.StartPool, true, false,
            mode => SnowConeDirections(mode),
            "Each row controls all four cones. The next attack uses the next row."
        ) { Available = mode => mode != Level.Mode.Hard },
        new RngSpot(
            SnowCardCount, "Phase 1", "Card Count", RngShape.StartPool, true, true,
            mode => SnowEntries(SnowState(mode, 0).seriesShot.seriesShotCountString),
            "Number of cards per attack. The count advances once per Cards attack."
        ) { Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            SnowCardParry, "Phase 1", "Card Parry Pattern", RngShape.StartPool, true, true,
            mode => SnowEntries(SnowState(mode, 0).seriesShot.parryString, SnowPink),
            "Advances once per card and continues across attacks."
        ),
        new RngSpot(
            SnowPhase2Pattern, "Phase 2", "Yeti Pattern", RngShape.StartPool, true, false,
            mode => SnowYetiOptions(mode, 1),
            "Which attack the yeti starts its fixed cycle with; later attacks follow the cycle in order."
        ) { Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            SnowFridge, "Phase 2", "Fridge Ice Cube Pattern", RngShape.StartPool, true, false,
            mode => SnowRows(SnowState(mode, 1).snowball.snowballTypeString, SnowCube),
            "Each row shows the ice cubes in order. Simple continues through successive rows during the same Fridge attack."
        ),
        new RngSpot(
            SnowPillar, "Phase 2", "Ice Pillar Position", RngShape.StartPool, true, false,
            mode => SnowEntries(SnowState(mode, 1).icePillar.offsetCoordString),
            "Horizontal offset for the whole pillar formation. Advances once per attack."
        ) { Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            SnowPhase3Yeti, "Phase 3", "Yeti Pattern", RngShape.StartPool, true, true,
            mode => SnowYetiOptions(mode, 2),
            "First Dash or Jump after the Fridge transition on Simple."
        ) { Available = mode => mode == Level.Mode.Easy },
        new RngSpot(
            SnowBatParry, "Phase 2", "Bat Parry Pattern", RngShape.StartPool, true, true,
            mode => SnowEntries(SnowBats(mode).batParryableString, SnowPink),
            "Advances for each newly spawned bat. Reused bats keep their status. Swoop order is random."
        ) { SimpleGroup = "Phase 3" },
        new RngSpot(
            SnowBatPosition, "Phase 2", "Bat Attack Position", RngShape.StartPool, true, true,
            mode => SnowEntries(SnowBats(mode).batAttackPosition, PrettySnowBatPosition),
            "Starting point of each swoop, mirrored with the Yeti's facing direction."
        ) { SimpleGroup = "Phase 3" },
        new RngSpot(
            SnowBatHeight, "Phase 2", "Bat Attack Height", RngShape.StartPool, true, true,
            mode => SnowEntries(SnowBats(mode).batAttackHeight),
            "Height of each swoop."
        ) { SimpleGroup = "Phase 3" },
        new RngSpot(
            SnowBatWidth, "Phase 2", "Bat Attack Width", RngShape.StartPool, true, true,
            mode => SnowEntries(SnowBats(mode).batAttackWidth),
            "Width of each swoop."
        ) { SimpleGroup = "Phase 3" },
        new RngSpot(
            SnowBatArc, "Phase 2", "Bat Attack Arc", RngShape.StartPool, true, true,
            mode => SnowEntries(SnowBats(mode).batArcModifier),
            "Arc modifier for each swoop."
        ) { SimpleGroup = "Phase 3" },
        new RngSpot(
            SnowBatSide, "Phase 2", "Bat Attack Side", RngShape.StartPool, true, true,
            mode => SnowEntries(SnowBats(mode).batAttackSide, PrettySnowBatSide),
            "Side of each swoop relative to the Yeti."
        ) { SimpleGroup = "Phase 3", Available = mode => mode == Level.Mode.Easy },
        new RngSpot(
            SnowBatDelay, "Phase 2", "Bat Attack Delay", RngShape.StartPool, true, true,
            mode => SnowEntries(SnowBats(mode).batAttackInterDelay, SnowSeconds),
            "Your selection sets the wait after the first swoop. Each new batch resets the wait to 2s on Simple and Regular or 1.5s on Expert. The cycle keeps its place."
        ) { SimpleGroup = "Phase 3" },
        new RngSpot(
            SnowBatSpeed, "Phase 2", "Bat Launch Speed Multiplier", RngShape.Float, true,
            mode => new RngFloatRange(500f, 799f, 1f, 650f, wholeNumbers: true),
            "Initial launch velocity multiplier for each new bat."
        ) { SimpleGroup = "Phase 3", PerEvent = true },
        new RngSpot(
            SnowBatAngle, "Phase 2", "Bat Launch Angle Offset", RngShape.Float, true,
            mode => new RngFloatRange(-30f, 29f, 1f, 0f, wholeNumbers: true),
            "Angle added to each new bat's launch direction in degrees."
        ) { SimpleGroup = "Phase 3", PerEvent = true },
        new RngSpot(
            SnowPhase3Pattern, "Phase 3", "Overall Pattern", RngShape.StartPool, true, true,
            mode => SnowCycleOptions(mode, 2, false),
            "Which attack Jack Frost's fixed cycle begins with; the first Switch attack in the cycle is skipped."
        ) { Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            SnowSide, "Phase 3", "Boss Starting Side", RngShape.Choice, true, false,
            mode => Fixed("Left", "Right"),
            "Side where Mortimer begins the snowflake phase."
        ) { PerEvent = true, OncePerFight = true, Badge = RngBadgeKind.Once, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            SnowRotation, "Phase 3", "Platform Rotation Direction", RngShape.Choice, true, false,
            mode => Fixed("Clockwise", "Counterclockwise"),
            "Direction of the rotating platforms. This also determines the shard launch order."
        ) { PerEvent = true, OncePerFight = true, Badge = RngBadgeKind.Once, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            SnowOrientation, "Phase 3", "Switch Orientation Pattern", RngShape.StartPool, true, true,
            mode => SnowEntries(SnowState(mode, 2).face.faceOrientationString, PrettySnowOrientation),
            "Mortimer starts upright. The skipped first Switch leaves this cycle untouched."
        ) { Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            SnowBucketTarget, "Phase 3", "Bucket Target Pattern", RngShape.StartPool, true, false,
            mode => SnowRows(SnowState(mode, 2).splitShot.shotCoordString),
            "Vertical offsets from Mortimer in firing order. Positive values aim higher. Each bucket attack uses the next row."
        ) { Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            SnowBucketPink, "Phase 3", "Bucket Parry Pattern", RngShape.StartPool, true, false,
            mode => SnowRows(SnowState(mode, 2).splitShot.pinkString, SnowPink),
            "Each bucket attack fires the entire row from left to right, then advances to the next row."
        ) { Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            SnowEyeDelay, "Phase 3", "Eye Initial Beam Delay", RngShape.Float, true,
            mode => SnowEyeRange(mode),
            "Seconds before each eye's first beam. Later beams use the game's fixed timing."
        ) { PerEvent = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            SnowShardAngle, "Phase 3", "Shard Angle Pattern", RngShape.StartPool, true, true,
            mode => SnowEntries(SnowState(mode, 2).shardAttack.angleOffset, SnowDegrees),
            "Angle offset in degrees for each Shards attack. Side and orientation can mirror the formation."
        ) { Available = mode => mode != Level.Mode.Easy },
    };

    public static readonly RngSpot[] Airplane = {
        new RngSpot(
            AirAttackDelay, "Phase 1", "Attack Delay", RngShape.Float, true,
            mode => AirDelayRange(mode),
            "The random gap between subsequent bulldog attacks; the first attack uses its fixed intro delay."
        ) { PerEvent = true },
        new RngSpot(
            AirAttackType, "Phase 1", "Attack Type", RngShape.StartPool, true, true,
            mode => AirAttackTypeOptions(mode),
            "The flattened attack type the plane's fixed cycle begins with; it then walks the cycle in order."
        ),
        new RngSpot(
            AirParachuteSide, "Phase 1", "Attack Side", RngShape.StartPool, true, true,
            mode => AirSideOptions(mode),
            "Which side the next Parachute or Cat attack uses; both attack types advance the same side cycle."
        ),
        new RngSpot(
            AirParachutePink, "Phase 1", "Parachute Parry Pattern", RngShape.StartPool, true, true,
            mode => AirPinkOptions(mode),
            "Which regular/parryable outcome begins the boomerang cycle; the cycle continues across all three shots and later Parachute attacks."
        ),
        new RngSpot(
            AirTerrierRotation, "Phase 2", "Terrier Rotation", RngShape.Choice, true, false,
            mode => Fixed("Clockwise", "Counterclockwise"),
            "The direction the terrier plane rotates, decided once when phase 2 starts."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true, Available = mode => mode != Level.Mode.Easy },
        new RngSpot(
            AirLaserPattern, "Phase 3", "Laser Pattern", RngShape.StartPool, true, false,
            mode => AirLaserOptions(mode),
            "Which three-round laser pattern the dogcopter starts with; after each attack, it advances to the next row in the cycle."
        )
    };

    public static readonly RngSpot[] RumRunners = {
        new RngSpot(
            RumSpiderFirstAction, "Phase 1", "Spider First Action", RngShape.Choice, true, false,
            mode => Fixed("None", "Mine"),
            "What the spider does on its very first pass, decided once when the phase starts."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            RumSpiderPosition, "Phase 1", "Spider Position", RngShape.StartPool, true, true,
            mode => RumPositionOptions(mode, state => state.spider.spiderPositionString),
            "The position-cycle entry used on the spider's first re-entry; later passes follow the cycle in order. Caterpillar cannot use the Top lane: when its cycle entry is Top, vanilla rerolls it to Middle or Bottom."
        ),
        new RngSpot(
            RumSpiderAction, "Phase 1", "Spider Action", RngShape.StartPool, true, true,
            mode => RumActionOptions(mode, state => state.spider.spiderActionString),
            "The action (caterpillar, grubs, mines, or nothing) the spider's action cycle begins on."
        ),
        new RngSpot(
            RumSpiderActionPosition, "Phase 1", "Spider Action Position", RngShape.StartPool, true, true,
            mode => RumPercentOptions(mode, state => state.spider.spiderActionPositionString),
            "The summon position used on the spider's first Mines or Grubs re-entry; later summons follow the fixed percentage cycle. Caterpillar uses its own fixed position and ignores this setting."
        ),
        new RngSpot(
            RumMinePlacement, "Phase 1", "Mine Placement", RngShape.StartPool, true, false,
            mode => RumMineRowOptions(mode),
            "The mine-placement row used at the start of a wave; each row lists its mine positions in spawn order. Later rows are reached in order as placements advance."
        ),
        new RngSpot(
            RumSnoutPosition, "Phase 3", "Snout Position", RngShape.StartPool, true, true,
            mode => Fixed("Top", "Middle", "Bottom"),
            "The lane used by the first snout attack; later attacks follow the fixed position cycle."
        ),
        new RngSpot(
            RumSnoutAction, "Phase 3", "Snout Action", RngShape.StartPool, true, false,
            mode => RumStringListOptions(mode, state => state.anteaterSnout.snoutActionArray),
            "The action row the anteater's snout starts on; later snout attacks walk the rows in order. Long Intro means a slightly longer wind-up before that attack."
        )
    };

    public static readonly RngSpot[] Saltbaker = {
        new RngSpot(
            SaltTablePattern, "Phase 1", "Table Pattern", RngShape.Choice, true, false,
            mode => Fixed("Sugarcubes", "Limes"),
            "The table attack that opens the fight."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            SaltMainPattern, "Phase 1", "Overall Pattern", RngShape.StartPool, true, true,
            mode => SaltCycleOptions(mode, 0),
            "Where to begin after the table intro. The opening skips Strawberries and repeats of the table attack. Strawberries can occur later."
        ) { Badge = RngBadgeKind.Restricted },
        new RngSpot(
            SaltBerryX, "Phase 1", "Strawberry Spawn Position", RngShape.StartPool, true, true,
            mode => SaltEntries(SaltState(mode, 0).strawberries.locationSpawnString),
            "Horizontal spawn coordinate before each strawberry travels diagonally."
        ),
        new RngSpot(
            SaltBerryDelay, "Phase 1", "Strawberry Delay", RngShape.StartPool, true, true,
            mode => SaltEntries(SaltState(mode, 0).strawberries.bulletDelayString, v => v + "s"),
            "Seconds between strawberries. Each attack has a fixed first delay."
        ),
        new RngSpot(
            SaltSugarWave, "Phase 1", "Sugarcube Trajectory", RngShape.StartPool, true, true,
            mode => SaltEntries(SaltState(mode, 0).sugarcubes.phaseString, v => v + "°"),
            "Wave angle of the first visible cube. Each attack skips one entry before spawning cubes."
        ),
        new RngSpot(
            SaltSugarDelay, "Phase 1", "Sugarcube Delay", RngShape.StartPool, true, true,
            mode => SaltEntries(SaltState(mode, 0).sugarcubes.bulletDelayString, v => v + "s"),
            "Seconds between sugarcubes. The cycle continues across attacks."
        ),
        new RngSpot(
            SaltSugarParry, "Phase 1", "Sugarcube Parry Pattern", RngShape.StartPool, true, true,
            mode => SaltPinkOptions(mode),
            "Where in the fixed regular/parryable sequence the sugarcubes' shots begin."
        ),
        new RngSpot(
            SaltLimeHeight, "Phase 1", "Lime Height", RngShape.StartPool, true, true,
            mode => SaltEntries(SaltState(mode, 0).limes.boomerangHeightString, v => v == "H" ? "High" : "Low"),
            "Height of each lime, continuing across attacks."
        ),
        new RngSpot(
            SaltLimeDelay, "Phase 1", "Lime Delay", RngShape.StartPool, true, true,
            mode => SaltEntries(SaltState(mode, 0).limes.boomerangDelayString, v => v + "s"),
            "Seconds between limes. Each attack has a fixed first delay."
        ),
        new RngSpot(
            SaltDoughJump, "Phase 1", "Dough Trajectory", RngShape.StartPool, true, true,
            mode => SaltEntries(SaltState(mode, 0).dough.doughSpawnTypeString, SaltDoughJumpName),
            "Each animal uses a fixed combination of jump height, horizontal speed and gravity."
        ),
        new RngSpot(
            SaltDoughDelay, "Phase 1", "Dough Delay", RngShape.StartPool, true, true,
            mode => SaltEntries(SaltState(mode, 0).dough.doughDelayString, v => v + "s"),
            "Seconds between dough animals. The cycle continues across attacks."
        ),
        new RngSpot(
            SaltShaker, "Phase 2", "Starting Shaker", RngShape.Choice, true, false,
            mode => Fixed("Top Left", "Top Right", "Bottom Right", "Bottom Left"),
            "First shaker in the firing order. If it is inactive, the game moves to the next one."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            SaltShakerDirection, "Phase 2", "Shaker Firing Direction", RngShape.Choice, true, false,
            mode => Fixed("Clockwise", "Counterclockwise"),
            "Direction around the four corners, starting from the selected shaker. Inactive shakers are skipped."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            SaltShakerParry, "Phase 2", "Shaker Parry Pattern", RngShape.StartPool, true, true,
            mode => SaltEntries(SaltState(mode, 1).turrets.bulletTypeString, v => v == "P" ? "Parry" : "Normal"),
            "All shakers share this cycle. Skipped shakers use no entry. Canceling a shot during its warning still consumes the entry."
        ),
        new RngSpot(
            SaltMintCount, "Phase 2", "Mint Leaf Count", RngShape.StartPool, true, true,
            mode => SaltEntries(SaltState(mode, 1).leaf.leavesCountString),
            "Number of leaves per wave, advancing once per wave."
        ),
        new RngSpot(
            SaltMintOffset, "Phase 2", "Mint Leaf Position", RngShape.Float, true,
            mode => SaltMintRange(mode),
            "Horizontal offset for the whole wave. Negative values shift the leaves left and positive values shift them right."
        ) { PerEvent = true },
        new RngSpot(
            SaltSawSide, "Phase 3", "Saw Direction", RngShape.Choice, true, false,
            mode => Fixed("Left", "Right"),
            "Initial movement of the first saw. Player positions determine where it spawns. A second saw moves in the opposite direction."
        ) { PerEvent = true, Badge = RngBadgeKind.Once, OncePerFight = true },
        new RngSpot(
            SaltBounce, "Phase 3", "Bounce Direction", RngShape.Choice, true, false,
            mode => Fixed("Left", "Right"),
            "First bounce after the vertical drop. Walls reverse the direction. Each new formation rolls again after 24 bounces."
        ) { PerEvent = true },
        new RngSpot(
            SaltPlatforms, "Phase 4", "Platform Position Pattern", RngShape.StartPool, true, true,
            mode => SaltPlatformOptions(mode),
            "Each row shows the starting position and first gap. The opening second overrides the side but still advances the cycle. Gaps change on later passes."
        ),
        new RngSpot(
            SaltSize, "Phase 4", "Platform Size Pattern", RngShape.StartPool, true, true,
            mode => SaltEntries(SaltState(mode, 3).doomPillar.platformSizeString, v => v == "S" ? "Small" : v == "M" ? "Medium" : "Large"),
            "Size of each falling platform, including the transition platforms."
        ),
        new RngSpot(
            SaltTransition, "Phase 4", "Transition Platform Side", RngShape.Choice, true, false,
            mode => Fixed("Left", "Right"),
            "Each platform during the first second spawns at a random edge while the position cycle keeps advancing."
        ) { PerEvent = true },
        new RngSpot(
            SaltHeart, "Phase 4", "Heart Bounce Angle", RngShape.StartPool, true, true,
            mode => SaltEntries(SaltState(mode, 3).darkHeart.angleOffsetString, v => (v == "0" || v.StartsWith("-") ? "" : "+") + v + "°"),
            "Angle offset at each wall, floor or ceiling bounce. The initial flight angle is fixed."
        ),
    };
#endif

    /// <summary>Every catalog spot, in page order.</summary>
    public static readonly RngSpot[] All = BuildAll();

    private static RngSpot[] BuildAll() {
        List<RngSpot> all = new List<RngSpot>();
        all.AddRange(Devil);
        all.AddRange(Frogs);
        all.AddRange(Slime);
        all.AddRange(Veggies);
        all.AddRange(FlyingBlimp);
        all.AddRange(ForestFollies);
        all.AddRange(MausoleumRng.Spots());
        all.AddRange(Flower);
        all.AddRange(Baroness);
        all.AddRange(FunfairFever);
        all.AddRange(FlyingBird);
        all.AddRange(FlyingGenie);
        all.AddRange(Clown);
        all.AddRange(Dragon);
        all.AddRange(Bee);
        all.AddRange(Robot);
        all.AddRange(SallyStagePlay);
        all.AddRange(Mouse);
        all.AddRange(Pirate);
        all.AddRange(FlyingMermaid);
        all.AddRange(Train);
        all.AddRange(PerilousPiers);
        all.AddRange(DicePalace);
#if v1_3
        all.AddRange(Cowboy);
        all.AddRange(OldMan);
        all.AddRange(SnowCult);
        all.AddRange(Airplane);
        all.AddRange(RumRunners);
        all.AddRange(Saltbaker);
        all.AddRange(GraveyardRng.Spots());
#endif

        // per-difficulty settings become one spot per difficulty, each with its own UI
        List<RngSpot> expanded = new List<RngSpot>();
        foreach (RngSpot spot in all) {
            if (spot.PerDifficulty) {
                expanded.Add(new RngSpot(spot, Level.Mode.Easy));
                expanded.Add(new RngSpot(spot, Level.Mode.Normal));
                expanded.Add(new RngSpot(spot, Level.Mode.Hard));
            } else {
                expanded.Add(spot);
            }
        }
        return expanded.ToArray();
    }

    private static readonly Dictionary<string, List<RngSpot>> SpotIndex = BuildIndex();

    /// <summary>The spot definition for a difficulty: per-difficulty settings resolve to
    /// their own variant, shared settings to their single definition.</summary>
    public static RngSpot FindForMode(string id, Level.Mode mode) {
        List<RngSpot> variants;
        if (!SpotIndex.TryGetValue(id, out variants)) {
            return null;
        }
        foreach (RngSpot spot in variants) {
            if (!spot.OnlyFor.HasValue || spot.OnlyFor.Value == mode) {
                return spot;
            }
        }
        return null;
    }

    /// <summary>The stage (fight) a spot belongs to: the id's first segment ("Devil/Phase1/PatternStart" becomes "Devil").</summary>
    public static string StageOf(string spotId) {
        int first = spotId.IndexOf('/');
        return first < 0 ? spotId : spotId.Substring(0, first);
    }

    /// <summary>The sidebar page a spot belongs to. DicePalace keeps one persisted stage
    /// key but presents its board and minigames as separate pages.</summary>
    public static string PageOf(string spotId) {
        string stage = StageOf(spotId);
        if (stage != "DicePalace") {
            return stage;
        }
        int first = spotId.IndexOf('/');
        int second = spotId.IndexOf('/', first + 1);
        string section = second < 0 ? string.Empty : spotId.Substring(first + 1, second - first - 1);
        switch (section) {
            case "Cigar": return DiceCigarPage;
            case "Chips": return DiceChipsPage;
            case "Domino": return DiceDominoPage;
            case "Rabbit": return DiceRabbitPage;
            case "Roulette": return DiceRoulettePage;
            case "MrChimes": return DiceMemoryPage;
            default: return DiceMainPage;
        }
    }

    /// <summary>The persisted fight/stage key behind a sidebar page.</summary>
    public static string StageOfPage(string pageId) {
        return pageId == "DicePalace" || pageId.StartsWith("DicePalace", StringComparison.Ordinal)
            ? "DicePalace"
            : pageId;
    }

    /// <summary>Display names for fight-level stages; new bosses register theirs here.</summary>
    private static readonly Dictionary<string, string> StageLabels = new Dictionary<string, string>(StringComparer.Ordinal) {
        { "Devil", "The Devil" },
        { "Frogs", "Ribby & Croaks" },
        { "Slime", "Goopy Le Grande" },
        { "Veggies", "The Root Pack" },
        { "MausoleumI", "Mausoleum I" },
        { "MausoleumII", "Mausoleum II" },
        { "MausoleumIII", "Mausoleum III" },
        { "FlyingBlimp", "Hilda Berg" },
        { "ForestFollies", "Forest Follies" },
        { "Flower", "Cagney Carnation" },
        { "Baroness", "Baroness Von Bon Bon" },
        { "FunfairFever", "Funfair Fever" },
        { "FlyingBird", "Wally Warbles" },
        { "FlyingGenie", "Djimmi The Great" },
        { "Clown", "Beppi The Clown" },
        { "Dragon", "Grim Matchstick" },
        { "Bee", "Rumor Honeybottoms" },
        { "Robot", "Dr. Kahl's Robot" },
        { "SallyStagePlay", "Sally Stageplay" },
        { "Mouse", "Werner Werman" },
        { "Pirate", "Captain Brineybeard" },
        { "FlyingMermaid", "Cala Maria" },
        { "Train", "Phantom Express" },
        { "PerilousPiers", "Perilous Piers" },
        { "DicePalace", "King Dice" },
        { DiceMainPage, "King Dice" },
        { DiceBoozePage, "Tipsy Troop" },
        { DiceChipsPage, "Chips Bettigan" },
        { DiceCigarPage, "Mr. Wheezy" },
        { DiceDominoPage, "Pip and Dot" },
        { DiceRabbitPage, "Hopus Pocus" },
        { DiceHorsePage, "Phear Lap" },
        { DiceRoulettePage, "Pirouletta" },
        { DiceEightBallPage, "Mangosteen" },
        { DiceMemoryPage, "Mr. Chimes" }
#if v1_3
        ,
        { "OldMan", "Glumstone The Giant" },
        { "FlyingCowboy", "Esther Winchester" },
        { "SnowCult", "Mortimer Freeze" },
        { "Airplane", "The Howling Aces" },
        { "RumRunners", "The Moonshine Mob" },
        { "Saltbaker", "Chef Saltbaker" },
        { "Graveyard", "Angel and Devil" }
#endif
    };

    public static string StageLabel(string stageId) {
        string label;
        return StageLabels.TryGetValue(stageId, out label) ? label : stageId;
    }

    /// <summary>Looks a spot up by a stored config/form key, which may carry a "@difficulty" suffix.</summary>
    public static RngSpot FindByStoredKey(string key) {
        int at = key.LastIndexOf('@');
        if (at < 0) {
            return FindForMode(key, Level.Mode.Normal);
        }
        string id = key.Substring(0, at);
        string modeKey = key.Substring(at + 1);
        Level.Mode mode = modeKey == "easy" ? Level.Mode.Easy
            : modeKey == "hard" ? Level.Mode.Hard
            : Level.Mode.Normal;
        return FindForMode(id, mode);
    }

    private static Dictionary<string, List<RngSpot>> BuildIndex() {
        Dictionary<string, List<RngSpot>> index = new Dictionary<string, List<RngSpot>>(StringComparer.Ordinal);
        foreach (RngSpot spot in All) {
            List<RngSpot> variants;
            if (!index.TryGetValue(spot.Id, out variants)) {
                variants = new List<RngSpot>();
                index[spot.Id] = variants;
            }
            variants.Add(spot);
        }
        return index;
    }

    // ------------------------------------------------------------------
    // Option enumeration. Everything below reads the game's own data via
    // LevelProperties.Devil.GetMode(), so labels and counts always match
    // the version being played.
    // ------------------------------------------------------------------

    private static readonly FieldInfo DevilStatesField = FindField(typeof(LevelProperties.Devil), "states");
    private static readonly Dictionary<Level.Mode, LevelProperties.Devil.State[]> StatesCache = new Dictionary<Level.Mode, LevelProperties.Devil.State[]>();

    private static LevelProperties.Devil.State[] StatesFor(Level.Mode mode) {
        LevelProperties.Devil.State[] states;
        if (StatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.Devil properties = LevelProperties.Devil.GetMode(mode);
            states = (LevelProperties.Devil.State[])DevilStatesField.GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.Devil.State[0];
        }

        StatesCache[mode] = states;
        return states;
    }

    internal static FieldInfo FindField(Type type, string name) {
        while (type != null) {
            FieldInfo field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field != null) {
                return field;
            }
            type = type.BaseType;
        }
        return null;
    }

    private static RngOption[] DevilStatePatterns(Level.Mode mode, LevelProperties.Devil.States stateName) {
        try {
            foreach (LevelProperties.Devil.State state in StatesFor(mode)) {
                if (state.stateName != stateName) {
                    continue;
                }
                string[] labels = new string[state.patterns.Length];
                for (int i = 0; i < state.patterns.Length; i++) {
                    labels[i] = PrettyPattern(state.patterns[i]);
                }
                return NamedOptions(labels);
            }
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] DevilStringOptions(Level.Mode mode, LevelProperties.Devil.States stateName, Func<LevelProperties.Devil.State, string> pick) {
        try {
            foreach (LevelProperties.Devil.State state in StatesFor(mode)) {
                if (state.stateName != stateName) {
                    continue;
                }
                string value = pick(state);
                if (string.IsNullOrEmpty(value)) {
                    return new RngOption[0];
                }
                string[] parts = value.Split(new[] { ',' });
                for (int i = 0; i < parts.Length; i++) {
                    parts[i] = parts[i].Trim();
                }
                return NamedOptions(parts);
            }
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] DevilPinkStringOptions(Level.Mode mode) {
        try {
            foreach (LevelProperties.Devil.State state in StatesFor(mode)) {
                if (state.stateName != LevelProperties.Devil.States.Hands) {
                    continue;
                }
                string pink = state.hands.pinkString;
                if (string.IsNullOrEmpty(pink)) {
                    return new RngOption[0];
                }
                string[] labels = new string[pink.Length];
                for (int i = 0; i < pink.Length; i++) {
                    labels[i] = pink[i] == 'P' ? "Parry" : "Regular";
                }
                return NamedOptions(labels);
            }
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    // ------------------------------------------------------------------
    // Pitchfork helpers. The game picks one of the order strings once per
    // fight, then a start position inside it; the compound card edits both
    // rolls together.
    // ------------------------------------------------------------------

    /// <summary>One option per pitchfork order list, named "Set N" (edit the array below
    /// to relabel the sets).</summary>
    private static RngOption[] DevilPitchforkOrderOptions(Level.Mode mode) {
        try {
            foreach (LevelProperties.Devil.State state in StatesFor(mode)) {
                if (state.stateName != LevelProperties.Devil.States.Main) {
                    continue;
                }
                string[] lists = state.pitchfork.patternString;
                if (lists == null || lists.Length == 0) {
                    return new RngOption[0];
                }
                string[] setNames = { "Set 1", "Set 2", "Set 3" };
                RngOption[] options = new RngOption[lists.Length];
                for (int i = 0; i < lists.Length; i++) {
                    options[i] = new RngOption(i < setNames.Length ? setNames[i] : "Set " + (i + 1), i);
                }
                return options;
            }
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>Every entry in one order list, in order. Values are positions in that
    /// list rather than attack-type IDs, so duplicate types remain separately selectable.</summary>
    public static RngOption[] DevilPitchforkTypeOptions(Level.Mode mode, int orderIndex) {
        try {
            foreach (LevelProperties.Devil.State state in StatesFor(mode)) {
                if (state.stateName != LevelProperties.Devil.States.Main) {
                    continue;
                }
                string[] lists = state.pitchfork.patternString;
                if (lists == null || orderIndex < 0 || orderIndex >= lists.Length) {
                    return new RngOption[0];
                }
                return PitchforkEntries(lists[orderIndex]);
            }
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] PitchforkEntries(string list) {
        string[] entries = list.Split(new[] { ',' });
        string[] labels = new string[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            labels[i] = PrettyPitchforkEntry(entries[i].Trim());
        }
        return NamedOptions(labels);
    }

    private static string PrettyPitchforkEntry(string inputPattern) {
        switch (inputPattern) {
            case "4":
                return "Bouncer";
            case "5":
                return "Pinwheel";
            case "6":
                return "Ring";
            default:
                return "#" + inputPattern;
        }
    }

    private static string PrettyPattern(LevelProperties.Devil.Pattern pattern) {
        switch (pattern) {
            case LevelProperties.Devil.Pattern.Head:
                return "Head";
            case LevelProperties.Devil.Pattern.Clap:
                return "Clap";
            case LevelProperties.Devil.Pattern.Pitchfork:
                return "Pitchfork";
            case LevelProperties.Devil.Pattern.BombEye:
                return "Bomb Eye";
            case LevelProperties.Devil.Pattern.SkullEye:
                return "Skull Eye";
            default:
                return pattern.ToString();
        }
    }

    // ------------------------------------------------------------------
    // Ribby & Croaks option enumeration. Same approach as the Devil's: the
    // game's own LevelProperties.Frogs data is read via reflection so labels
    // and counts match the version being played.
    // ------------------------------------------------------------------

    private static readonly Dictionary<Level.Mode, LevelProperties.Frogs.State[]> FrogStatesCache = new Dictionary<Level.Mode, LevelProperties.Frogs.State[]>();

    private static LevelProperties.Frogs.State[] FrogStatesFor(Level.Mode mode) {
        LevelProperties.Frogs.State[] states;
        if (FrogStatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.Frogs properties = LevelProperties.Frogs.GetMode(mode);
            states = (LevelProperties.Frogs.State[])FindField(typeof(LevelProperties.Frogs), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.Frogs.State[0];
        }

        FrogStatesCache[mode] = states;
        return states;
    }

    private static LevelProperties.Frogs.State FrogsMainState(Level.Mode mode) {
        foreach (LevelProperties.Frogs.State state in FrogStatesFor(mode)) {
            if (state.stateName == LevelProperties.Frogs.States.Main) {
                return state;
            }
        }
        return null;
    }

    private static RngOption[] FrogsStatePatterns(Level.Mode mode) {
        try {
            LevelProperties.Frogs.State state = FrogsMainState(mode);
            if (state == null) {
                return new RngOption[0];
            }
            string[] labels = new string[state.patterns.Length];
            for (int i = 0; i < state.patterns.Length; i++) {
                labels[i] = PrettyFrogsPattern(state.patterns[i]);
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string PrettyFrogsPattern(LevelProperties.Frogs.Pattern pattern) {
        switch (pattern) {
            case LevelProperties.Frogs.Pattern.TallFireflies:
                return "Fireflies";
            case LevelProperties.Frogs.Pattern.ShortRage:
                return "Punches";
            case LevelProperties.Frogs.Pattern.RagePlusFireflies:
                return "Rage + Fireflies";
            default:
                return pattern.ToString();
        }
    }

    /// <summary>Legacy setting names for one fireflies pattern, in the game's own list order.</summary>
    private static string[] FrogsFirefliesTags(Level.Mode mode) {
        switch (mode) {
            case Level.Mode.Easy:
                return new[] { "2-1-1 (Slow)", "1-1-2", "2-1-1 (Fast)" };
            case Level.Mode.Hard:
                return new[] { "2-2-1", "1-1-2", "2-2 (Fast)", "2-1-1", "1-2-2", "2-2 (Slow)", "1-2-1" };
            default:
                return new[] { "2-2-1-2", "2-2-2", "2-1-2-2", "2-2-1" };
        }
    }

    private static RngOption[] FrogsFirefliesOptions(Level.Mode mode) {
        try {
            LevelProperties.Frogs.State state = FrogsMainState(mode);
            if (state == null) {
                return new RngOption[0];
            }
            string[] strings = state.tallFireflies.patterns;
            if (strings == null || strings.Length == 0) {
                return new RngOption[0];
            }
            // labels are the legacy setting names; a longer game table than the tag list
            // (e.g. a different game version) falls back to numbered labels
            string[] tags = FrogsFirefliesTags(mode);
            RngOption[] options = new RngOption[strings.Length];
            for (int i = 0; i < strings.Length; i++) {
                options[i] = new RngOption(i < tags.Length ? tags[i] : "#" + (i + 1), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>The game's own fireflies pattern strings for the current difficulty, in list
    /// order; the game patch resolves against these.</summary>
    public static string[] FrogsFirefliesStrings(Level.Mode mode) {
        try {
            LevelProperties.Frogs.State state = FrogsMainState(mode);
            if (state == null) {
                return new string[0];
            }
            return state.tallFireflies.patterns ?? new string[0];
        } catch (Exception) {
        }
        return new string[0];
    }

    // ------------------------------------------------------------------
    // Goopy Le Grande option enumeration. The jump cycle lives in
    // LevelProperties.Slime.GetMode(mode) per difficulty.
    // ------------------------------------------------------------------

    private static readonly Dictionary<Level.Mode, LevelProperties.Slime.State[]> SlimeStatesCache = new Dictionary<Level.Mode, LevelProperties.Slime.State[]>();

    private static LevelProperties.Slime.State[] SlimeStatesFor(Level.Mode mode) {
        LevelProperties.Slime.State[] states;
        if (SlimeStatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.Slime properties = LevelProperties.Slime.GetMode(mode);
            states = (LevelProperties.Slime.State[])FindField(typeof(LevelProperties.Slime), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.Slime.State[0];
        }

        SlimeStatesCache[mode] = states;
        return states;
    }

    private static LevelProperties.Slime.State SlimeMainState(Level.Mode mode) {
        foreach (LevelProperties.Slime.State state in SlimeStatesFor(mode)) {
            if (state.stateName == LevelProperties.Slime.States.Main) {
                return state;
            }
        }
        return null;
    }

    /// <summary>One option per entry of the Main state's fixed jump cycle.</summary>
    private static RngOption[] SlimeJumpOptions(Level.Mode mode) {
        try {
            LevelProperties.Slime.State state = SlimeMainState(mode);
            if (state == null) {
                return new RngOption[0];
            }
            string pattern = state.jump.patternString;
            if (string.IsNullOrEmpty(pattern)) {
                return new RngOption[0];
            }
            string[] entries = pattern.Split(new[] { ',' });
            string[] labels = new string[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                string entry = entries[i].Trim();
                if (entry.Length == 0) {
                    labels[i] = "-";
                } else if (entry[0] == 'H') {
                    labels[i] = "High";
                } else if (entry[0] == 'L') {
                    labels[i] = "Low";
                } else if (entry[0] == 'R') {
                    labels[i] = "Random Height";
                } else if (entry[0] == 'D') {
                    labels[i] = "Delay";
                } else {
                    labels[i] = entry;
                }
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    // ------------------------------------------------------------------
    // The Root Pack option enumeration. The carrot data lives in
    // LevelProperties.Veggies.GetMode(mode) per difficulty.
    // ------------------------------------------------------------------

    private static readonly Dictionary<Level.Mode, LevelProperties.Veggies.State[]> VeggiesStatesCache = new Dictionary<Level.Mode, LevelProperties.Veggies.State[]>();

    private static LevelProperties.Veggies.State[] VeggiesStatesFor(Level.Mode mode) {
        LevelProperties.Veggies.State[] states;
        if (VeggiesStatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.Veggies properties = LevelProperties.Veggies.GetMode(mode);
            states = (LevelProperties.Veggies.State[])FindField(typeof(LevelProperties.Veggies), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.Veggies.State[0];
        }

        VeggiesStatesCache[mode] = states;
        return states;
    }

    private static LevelProperties.Veggies.State VeggiesMainState(Level.Mode mode) {
        foreach (LevelProperties.Veggies.State state in VeggiesStatesFor(mode)) {
            if (state.stateName == LevelProperties.Veggies.States.Main) {
                return state;
            }
        }
        return null;
    }

    /// <summary>One option per value of the live homing carrot count range (the int roll
    /// is upper-exclusive, so the max itself never occurs).</summary>
    private static RngOption[] VeggiesCarrotCountOptions(Level.Mode mode) {
        try {
            LevelProperties.Veggies.State state = VeggiesMainState(mode);
            if (state == null) {
                return new RngOption[0];
            }
            MinMax range = state.carrot.homingNumOfCarrots;
            int from = (int)range.min;
            int count = (int)range.max - from;
            return count > 0 ? Numbered(from, count) : new RngOption[0];
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>The lower bound of the live carrot count range; the resolver shifts picks
    /// into the game's own range with it.</summary>
    public static int VeggiesCarrotCountMin(Level.Mode mode) {
        try {
            LevelProperties.Veggies.State state = VeggiesMainState(mode);
            if (state == null) {
                return 0;
            }
            return (int)state.carrot.homingNumOfCarrots.min;
        } catch (Exception) {
        }
        return 0;
    }

    /// <summary>Number of carrot count options on this difficulty (used by the resolver's
    /// vanilla passthrough).</summary>
    public static int VeggiesCarrotCountOptionCount(Level.Mode mode) {
        return VeggiesCarrotCountOptions(mode).Length;
    }

    private static RngFloatRange VeggiesCarrotIdleRange(Level.Mode mode) {
        try {
            LevelProperties.Veggies.State state = VeggiesMainState(mode);
            if (state == null) {
                return new RngFloatRange(0f, 1f, 0.05f, 0.5f);
            }
            MinMax range = state.carrot.idleRange;
            return new RngFloatRange(range.min, range.max, 0.05f, (range.min + range.max) * 0.5f);
        } catch (Exception) {
        }
        return new RngFloatRange(0f, 1f, 0.05f, 0.5f);
    }

    /// <summary>One option per tear volley pattern of the live data (the onion phase does
    /// not exist on Simple, so this comes back empty there).</summary>
    private static RngOption[] VeggiesTearPatternOptions(Level.Mode mode) {
        string[] strings = VeggiesTearStrings(mode);
        RngOption[] options = new RngOption[strings.Length];
        for (int i = 0; i < strings.Length; i++) {
            options[i] = new RngOption("Volley " + (i + 1), i);
        }
        return options;
    }

    /// <summary>The game's own tear volley strings for the current difficulty, in list
    /// order; the game patch resolves against these.</summary>
    public static string[] VeggiesTearStrings(Level.Mode mode) {
        try {
            LevelProperties.Veggies.State state = VeggiesMainState(mode);
            if (state == null) {
                return new string[0];
            }
            return state.onion.tearPatterns ?? new string[0];
        } catch (Exception) {
        }
        return new string[0];
    }

    // ------------------------------------------------------------------
    // Hilda Berg option enumeration. Each difficulty runs two Generic
    // blimp phases (the "second" and "third" blimp) whose fixed cycles
    // come from LevelProperties.FlyingBlimp.GetMode(mode).
    // ------------------------------------------------------------------

    // Both Generic phases have the same state name. Use the actual state slot as well
    // so skipped phases and the different constellation orders cannot shift a pin.
    internal static string BlimpMinionId(int slot, BlimpPhase phase) =>
        "FlyingBlimp/" + phase + slot + "/MinionPosition";

    private static RngSpot BlimpMinionSpot(int slot, BlimpPhase phase, string group) {
        string Pattern(Level.Mode mode) {
            var states = FlyingBlimpStatesFor(mode);
            if (slot >= states.Length || states[slot].stateName != phase) return null;
            var enemy = states[slot].enemy;
            return enemy.active && enemy.spawnString.Length == 1 ? enemy.spawnString[0] : null;
        }

        return new RngSpot(BlimpMinionId(slot, phase), group, "Minion Spawn Position", RngShape.StartPool, true, false,
            mode => {
                string pattern = Pattern(mode);
                if (string.IsNullOrEmpty(pattern)) return new RngOption[0];
                string[] entries = pattern.Split(',');
                for (int i = 0; i < entries.Length; i++) entries[i] = entries[i].Trim().Replace("-", " + ");
                return NamedOptions(entries);
            },
            "Which minion height the phase starts with. Smaller numbers are higher on screen."
        ) { Available = mode => !string.IsNullOrEmpty(Pattern(mode)) };
    }

    private static readonly Dictionary<Level.Mode, LevelProperties.FlyingBlimp.State[]> FlyingBlimpStatesCache = new Dictionary<Level.Mode, LevelProperties.FlyingBlimp.State[]>();

    private static LevelProperties.FlyingBlimp.State[] FlyingBlimpStatesFor(Level.Mode mode) {
        LevelProperties.FlyingBlimp.State[] states;
        if (FlyingBlimpStatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.FlyingBlimp properties = LevelProperties.FlyingBlimp.GetMode(mode);
            states = (LevelProperties.FlyingBlimp.State[])FindField(typeof(LevelProperties.FlyingBlimp), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.FlyingBlimp.State[0];
        }

        FlyingBlimpStatesCache[mode] = states;
        return states;
    }

    /// <summary>One option per entry of the given Generic phase's fixed cycle, labeled by
    /// attack type and per-type occurrence ("Shoot #2", "Tornado #1") in cycle order.</summary>
    private static RngOption[] FlyingBlimpGenericOptions(Level.Mode mode, int genericIndex) {
        try {
            int seen = 0;
            foreach (LevelProperties.FlyingBlimp.State state in FlyingBlimpStatesFor(mode)) {
                if (state.stateName != LevelProperties.FlyingBlimp.States.Generic) {
                    continue;
                }
                if (seen++ != genericIndex) {
                    continue;
                }
                string[] labels = new string[state.patterns.Length];
                for (int i = 0; i < state.patterns.Length; i++) {
                    labels[i] = PrettyFlyingBlimpPattern(state.patterns[i]);
                }
                return NamedOptions(labels);
            }
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string PrettyFlyingBlimpPattern(LevelProperties.FlyingBlimp.Pattern pattern) {
        switch (pattern) {
            case LevelProperties.FlyingBlimp.Pattern.Tornado:
                return "Tornado";
            case LevelProperties.FlyingBlimp.Pattern.Shoot:
                return "Shoot";
            case LevelProperties.FlyingBlimp.Pattern.Dash:
                return "Dash";
            default:
                return pattern.ToString();
        }
    }

    // ------------------------------------------------------------------
    // Hilda Berg's moon phase. The star and UFO string data lives on the
    // Moon state of LevelProperties.FlyingBlimp.GetMode(mode) and differs
    // per version, so everything is read live.
    // ------------------------------------------------------------------

    private static LevelProperties.FlyingBlimp.State FlyingBlimpMoonState(Level.Mode mode) {
        foreach (LevelProperties.FlyingBlimp.State state in FlyingBlimpStatesFor(mode)) {
            if (state.stateName == LevelProperties.FlyingBlimp.States.Moon) {
                return state;
            }
        }
        return null;
    }

    /// <summary>The live star position/type sequences of the Moon state.</summary>
    public static string[] FlyingBlimpStarStrings(Level.Mode mode, bool positions) {
        try {
            LevelProperties.FlyingBlimp.State moon = FlyingBlimpMoonState(mode);
            if (moon == null) {
                return new string[0];
            }
            string[] strings = positions ? moon.stars.positionString : moon.stars.typeString;
            return strings ?? new string[0];
        } catch (Exception) {
        }
        return new string[0];
    }

    /// <summary>One option per star position/type sequence of the live data, named "Set N".</summary>
    private static RngOption[] FlyingBlimpStarPatternOptions(Level.Mode mode, bool positions) {
        return SetOptions(FlyingBlimpStarStrings(mode, positions).Length);
    }

    /// <summary>The start options of one star sequence: position values, or star types
    /// ("Star A", "Pink Star") with per-type occurrence numbering.</summary>
    public static RngOption[] FlyingBlimpStarStartOptions(Level.Mode mode, bool positions, int stringIndex) {
        string[] strings = FlyingBlimpStarStrings(mode, positions);
        if (stringIndex < 0 || stringIndex >= strings.Length) {
            return new RngOption[0];
        }
        string[] entries = strings[stringIndex].Split(new[] { ',' });
        string[] labels = new string[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            labels[i] = positions ? entries[i].Trim() : PrettyStarType(entries[i]);
        }
        return NamedOptions(labels);
    }

    /// <summary>Entry count of one star sequence; the resolver bounds the start against
    /// the sequence the round actually picked.</summary>
    public static int FlyingBlimpStarStartCount(Level.Mode mode, bool positions, int stringIndex) {
        string[] strings = FlyingBlimpStarStrings(mode, positions);
        if (stringIndex < 0 || stringIndex >= strings.Length) {
            return 0;
        }
        return strings[stringIndex].Split(new[] { ',' }).Length;
    }

    private static string PrettyStarType(string entry) {
        if (entry.Length == 0) {
            return "-" + (entry.Length + 1);
        }
        switch (entry[0]) {
            case 'A':
                return "Star A";
            case 'B':
                return "Star B";
            case 'C':
                return "Star C";
            case 'P':
                return "Pink Star";
            default:
                return entry;
        }
    }

    /// <summary>The live star speed range from the Moon state's data.</summary>
    private static RngFloatRange FlyingBlimpStarSpeedRange(Level.Mode mode) {
        try {
            LevelProperties.FlyingBlimp.State moon = FlyingBlimpMoonState(mode);
            if (moon == null) {
                return new RngFloatRange(0f, 1f, 10f, 0.5f);
            }
            MinMax speed = moon.stars.speedX;
            return new RngFloatRange(speed.min, speed.max, 10f, (speed.min + speed.max) * 0.5f);
        } catch (Exception) {
        }
        return new RngFloatRange(0f, 1f, 10f, 0.5f);
    }

    /// <summary>The live UFO sequences of the Moon state; the game patch resolves
    /// against these.</summary>
    public static string[] FlyingBlimpUfoStrings(Level.Mode mode) {
        try {
            LevelProperties.FlyingBlimp.State moon = FlyingBlimpMoonState(mode);
            if (moon == null) {
                return new string[0];
            }
            return moon.uFO.UFOString ?? new string[0];
        } catch (Exception) {
        }
        return new string[0];
    }

    /// <summary>One option per UFO sequence of the live data, named "Set N".</summary>
    private static RngOption[] FlyingBlimpUfoPatternOptions(Level.Mode mode) {
        return SetOptions(FlyingBlimpUfoStrings(mode).Length);
    }

    /// <summary>The start options of one UFO sequence ("UFO A", "UFO B") with per-type
    /// occurrence numbering.</summary>
    public static RngOption[] FlyingBlimpUfoStartOptions(Level.Mode mode, int stringIndex) {
        string[] strings = FlyingBlimpUfoStrings(mode);
        if (stringIndex < 0 || stringIndex >= strings.Length) {
            return new RngOption[0];
        }
        string[] entries = strings[stringIndex].Split(new[] { ',' });
        string[] labels = new string[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            string entry = entries[i].Trim();
            labels[i] = entry.Length > 0 && entry[0] == 'B' ? "Yellow" : "Red";
        }
        return NamedOptions(labels);
    }

    /// <summary>Entry count of one UFO sequence.</summary>
    public static int FlyingBlimpUfoStartCount(Level.Mode mode, int stringIndex) {
        string[] strings = FlyingBlimpUfoStrings(mode);
        if (stringIndex < 0 || stringIndex >= strings.Length) {
            return 0;
        }
        return strings[stringIndex].Split(new[] { ',' }).Length;
    }

    /// <summary>The live onion phase data (tear timings, pink range); null when the
    /// difficulty has no onion phase.</summary>
    public static LevelProperties.Veggies.Onion VeggiesOnionData(Level.Mode mode) {
        try {
            LevelProperties.Veggies.State state = VeggiesMainState(mode);
            return state != null ? state.onion : null;
        } catch (Exception) {
        }
        return null;
    }

    /// <summary>One option per value of the live pink tear cadence range (the int roll is
    /// upper-exclusive, so the max itself never occurs).</summary>
    private static RngOption[] VeggiesPinkOptions(Level.Mode mode) {
        try {
            LevelProperties.Veggies.Onion onion = VeggiesOnionData(mode);
            if (onion == null) {
                return new RngOption[0];
            }
            MinMax range = onion.pinkTearRange;
            int from = (int)range.min;
            int count = (int)range.max - from;
            return count > 0 ? Numbered(from, count) : new RngOption[0];
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>The lower bound of the live pink cadence range; the resolver shifts picks
    /// into the game's own range with it.</summary>
    public static int VeggiesPinkMin(Level.Mode mode) {
        try {
            LevelProperties.Veggies.Onion onion = VeggiesOnionData(mode);
            return onion != null ? (int)onion.pinkTearRange.min : 0;
        } catch (Exception) {
        }
        return 0;
    }

    /// <summary>Number of pink cadence options on this difficulty.</summary>
    public static int VeggiesPinkOptionCount(Level.Mode mode) {
        return VeggiesPinkOptions(mode).Length;
    }

    // ------------------------------------------------------------------
    // Forest Follies option enumeration. The acorn spawner's cycle strings
    // are serialized in the scene, so they are read from a live spawner
    // when one exists; the fallback matches every shipped game version.
    // ------------------------------------------------------------------

    private const string ForestAcornSideFallback = "LRLLRLRR";
    private const string ForestAcornHeightFallback = "150,50,120";

    /// <summary>One option per entry of the spawner's left/right cycle.</summary>
    private static RngOption[] ForestAcornSideOptions() {
        string s = ForestAcornLiveSpawnerString(sp => sp.leftRightString, ForestAcornSideFallback);
        RngOption[] options = new RngOption[s.Length];
        for (int i = 0; i < s.Length; i++) {
            options[i] = new RngOption(s[i] == 'L' ? "Right" : "Left", i);
        }
        return options;
    }

    /// <summary>One option per entry of the spawner's height cycle.</summary>
    private static RngOption[] ForestAcornHeightOptions() {
        string s = ForestAcornLiveSpawnerString(sp => sp.yString, ForestAcornHeightFallback);
        string[] entries = s.Split(new[] { ',' });
        RngOption[] options = new RngOption[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            options[i] = new RngOption(entries[i].Trim(), i);
        }
        return options;
    }

    private static string ForestAcornLiveSpawnerString(Func<ForestPlatformingLevelAcornSpawner, string> field, string fallback) {
        try {
            ForestPlatformingLevelAcornSpawner spawner = UnityEngine.Object.FindObjectOfType<ForestPlatformingLevelAcornSpawner>();
            if (spawner != null) {
                string value = field(spawner);
                if (!string.IsNullOrEmpty(value)) {
                    return value;
                }
            }
        } catch (Exception) {
        }
        return fallback;
    }

    // ------------------------------------------------------------------
    // Funfair Fever option enumeration. The cannon, hotdog and balloon pattern
    // strings are serialized in the scene, so they are read from the live
    // instances when the menu is opened in-level; the fallbacks are the
    // shipped values.
    // ------------------------------------------------------------------

    private const string FunfairCannonPinkFallback = "O,G,P,O,P,G,P,P";
    private const string FunfairHotdogSpawnFallback = "0,1,3,6,7,5,0,4,2,6,1,5,3,0,7,2,4,0,5,2,6,0,3,7,1,6";
    private const string FunfairHotdogCondimentFallback = "R,M,K,M,K,R,M";
    private const string FunfairHotdogSideFallback = "L,R,L,L,R,L,R,R";
    private const string FunfairHotdogDelayFallback = "3,4,5,3,4,6,3,5,3,3,4,5,3,6,4";
    private const string FunfairTrampolineBalloonDelayFallback = "2.8,2.6,2.7,2.4,2.8,2.5,2.4";
    private const string FunfairTrampolineBalloonHeightFallback = "100,40,-100,50,-125,130,70,-70,110,-90,0";
    private const string FunfairTrampolineBalloonColorFallback = "B,G,B,P,G,B,P";
#if v1_0 || v1_1
    private const string FunfairFairgroundBalloonDelayFallback = "10,15";
    private const string FunfairFairgroundBalloonHeightFallback = "0,50,0,-50";
    private const string FunfairFairgroundBalloonColorFallback = "B,G,B,G,P,G,B,G";
#endif

    /// <summary>One option per entry of the cannon's color cycle.</summary>
    private static RngOption[] FunfairCannonColorOptions() {
        string[] entries = FunfairCannonPinkString().Split(new[] { ',' });
        RngOption[] options = new RngOption[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            string color = entries[i].Trim();
            options[i] = new RngOption(color == "P" ? "Pink" : color == "G" ? "Green" : "Orange", i);
        }
        return options;
    }

    /// <summary>One option per muzzle of the cannon. The muzzle heights are scene data (the game
    /// code only walks the shootRoots array); the legacy mod's scene notes have index 0 at the
    /// top and the last index at the bottom.</summary>
    private static RngOption[] FunfairCannonMuzzleOptions() {
        int count = 3;
        try {
            CircusPlatformingLevelCannon cannon = UnityEngine.Object.FindObjectOfType<CircusPlatformingLevelCannon>();
            if (cannon != null && cannon.shootRoots != null && cannon.shootRoots.Length > 0) {
                count = cannon.shootRoots.Length;
            }
        } catch (Exception) {
        }
        string[] labels = { "Top", "Middle", "Bottom" };
        if (count <= labels.Length) {
            RngOption[] options = new RngOption[count];
            for (int i = 0; i < count; i++) {
                options[i] = new RngOption(labels[i], i);
            }
            return options;
        }
        return Numbered(1, count);
    }

    /// <summary>One option per entry of the hotdog's spawn-point cycle.</summary>
    private static RngOption[] FunfairHotdogSpawnOptions() {
        string[] entries = FunfairHotdogLiveString(h => h.spawnPatternString, FunfairHotdogSpawnFallback).Split(new[] { ',' });
        RngOption[] options = new RngOption[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            options[i] = new RngOption(entries[i].Trim(), i);
        }
        return options;
    }

    /// <summary>One option per entry of the hotdog's condiment cycle.</summary>
    private static RngOption[] FunfairHotdogCondimentOptions() {
        string[] entries = FunfairHotdogLiveString(h => h.condimentPatternString, FunfairHotdogCondimentFallback).Split(new[] { ',' });
        RngOption[] options = new RngOption[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            string c = entries[i].Trim();
            options[i] = new RngOption(c == "R" ? "Relish" : c == "M" ? "Mustard" : "Ketchup", i);
        }
        return options;
    }

    /// <summary>One option per entry of the hotdog's left/right cycle.</summary>
    private static RngOption[] FunfairHotdogSideOptions() {
        string[] entries = FunfairHotdogLiveString(h => h.sidePatternString, FunfairHotdogSideFallback).Split(new[] { ',' });
        RngOption[] options = new RngOption[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            options[i] = new RngOption(entries[i].Trim() == "L" ? "Left" : "Right", i);
        }
        return options;
    }

    /// <summary>One option per entry of the hotdog's shot-delay cycle.</summary>
    private static RngOption[] FunfairHotdogDelayOptions() {
        string[] entries = FunfairHotdogLiveString(h => h.shotDelayPatternString, FunfairHotdogDelayFallback).Split(new[] { ',' });
        RngOption[] options = new RngOption[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            options[i] = new RngOption(entries[i].Trim(), i);
        }
        return options;
    }

    private static RngOption[] FunfairBalloonDelayOptions(bool fairground) {
#if v1_0 || v1_1
        string fallback = fairground ? FunfairFairgroundBalloonDelayFallback : FunfairTrampolineBalloonDelayFallback;
#else
        string fallback = FunfairTrampolineBalloonDelayFallback;
#endif
        string[] entries = FunfairBalloonLiveString(fairground, s => s.spawnDelayString, fallback).Split(new[] { ',' });
        RngOption[] options = new RngOption[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            options[i] = new RngOption(entries[i].Trim() + "s", i);
        }
        return options;
    }

    private static RngOption[] FunfairBalloonHeightOptions(bool fairground) {
#if v1_0 || v1_1
        string fallback = fairground ? FunfairFairgroundBalloonHeightFallback : FunfairTrampolineBalloonHeightFallback;
#else
        string fallback = FunfairTrampolineBalloonHeightFallback;
#endif
        string[] entries = FunfairBalloonLiveString(fairground, s => s.spawnPositionString, fallback).Split(new[] { ',' });
        RngOption[] options = new RngOption[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            options[i] = new RngOption(entries[i].Trim(), i);
        }
        return options;
    }

    private static RngOption[] FunfairBalloonColorOptions(bool fairground) {
#if v1_0 || v1_1
        string fallback = fairground ? FunfairFairgroundBalloonColorFallback : FunfairTrampolineBalloonColorFallback;
#else
        string fallback = FunfairTrampolineBalloonColorFallback;
#endif
        string[] entries = FunfairBalloonLiveString(fairground, s => s.pinkString, fallback).Split(new[] { ',' });
        RngOption[] options = new RngOption[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            string color = entries[i].Trim();
            options[i] = new RngOption(color == "P" ? "Pink" : color == "G" ? "Green" : "Blue", i);
        }
        return options;
    }

    private static string FunfairBalloonLiveString(bool fairground,
        Func<CircusPlatformingLevelBalloonSpawner, string> field, string fallback) {
        try {
            foreach (CircusPlatformingLevelBalloonSpawner spawner in
                UnityEngine.Object.FindObjectsOfType<CircusPlatformingLevelBalloonSpawner>()) {
                if (FunfairBalloonIsFairground(spawner) != fairground) {
                    continue;
                }
                string value = field(spawner);
                if (!string.IsNullOrEmpty(value)) {
                    return value;
                }
            }
        } catch (Exception) {
        }
        return fallback;
    }

    internal static bool FunfairBalloonIsFairground(CircusPlatformingLevelBalloonSpawner spawner) {
        Transform current = spawner.transform;
        while (current != null) {
            if (current.name == "Fairground") {
                return true;
            }
            current = current.parent;
        }
        return false;
    }

    private static string FunfairCannonPinkString() {
        try {
            CircusPlatformingLevelCannon cannon = UnityEngine.Object.FindObjectOfType<CircusPlatformingLevelCannon>();
            if (cannon != null && !string.IsNullOrEmpty(cannon.pinkString)) {
                return cannon.pinkString;
            }
        } catch (Exception) {
        }
        return FunfairCannonPinkFallback;
    }

    private static string FunfairHotdogLiveString(Func<CircusPlatformingLevelHotdog, string> field, string fallback) {
        try {
            CircusPlatformingLevelHotdog hotdog = UnityEngine.Object.FindObjectOfType<CircusPlatformingLevelHotdog>();
            if (hotdog != null) {
                string value = field(hotdog);
                if (!string.IsNullOrEmpty(value)) {
                    return value;
                }
            }
        } catch (Exception) {
        }
        return fallback;
    }

    // ------------------------------------------------------------------
    // Wally Warbles option enumeration. The per-difficulty state data comes
    // from LevelProperties.FlyingBird.GetMode(mode); states are matched by
    // name because the state lists differ per difficulty (Expert has no
    // Generic phase, Simple has no BirdRevival).
    // ------------------------------------------------------------------

    private static readonly Dictionary<Level.Mode, LevelProperties.FlyingBird.State[]> FlyingBirdStatesCache = new Dictionary<Level.Mode, LevelProperties.FlyingBird.State[]>();

    private static LevelProperties.FlyingBird.State[] FlyingBirdStatesFor(Level.Mode mode) {
        LevelProperties.FlyingBird.State[] states;
        if (FlyingBirdStatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.FlyingBird properties = LevelProperties.FlyingBird.GetMode(mode);
            states = (LevelProperties.FlyingBird.State[])FindField(typeof(LevelProperties.FlyingBird), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.FlyingBird.State[0];
        }

        FlyingBirdStatesCache[mode] = states;
        return states;
    }

    private static LevelProperties.FlyingBird.State FlyingBirdStateFor(Level.Mode mode, LevelProperties.FlyingBird.States stateName) {
        foreach (LevelProperties.FlyingBird.State state in FlyingBirdStatesFor(mode)) {
            if (state.stateName == stateName) {
                return state;
            }
        }
        return null;
    }

    /// <summary>One option per entry of the state's fixed attack cycle.</summary>
    private static RngOption[] FlyingBirdPatternOptions(Level.Mode mode, LevelProperties.FlyingBird.States stateName) {
        try {
            LevelProperties.FlyingBird.State state = FlyingBirdStateFor(mode, stateName);
            if (state == null) {
                return new RngOption[0];
            }
            RngOption[] options = new RngOption[state.patterns.Length];
            for (int i = 0; i < state.patterns.Length; i++) {
                options[i] = new RngOption(FlyingBirdPatternLabel(state.patterns[i]), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string FlyingBirdPatternLabel(LevelProperties.FlyingBird.Pattern pattern) {
        switch (pattern) {
            case LevelProperties.FlyingBird.Pattern.Eggs:
                return "Eggs";
            case LevelProperties.FlyingBird.Pattern.Lasers:
                return "Lasers";
            case LevelProperties.FlyingBird.Pattern.Garbage:
                return "Garbage";
            case LevelProperties.FlyingBird.Pattern.Heart:
                return "Heart";
            case LevelProperties.FlyingBird.Pattern.Feathers:
                return "Feathers";
            default:
                return pattern.ToString();
        }
    }

    // ------------------------------------------------------------------
    // Djimmi The Great option enumeration. The per-difficulty state data
    // comes from LevelProperties.FlyingGenie.GetMode(mode); the pink strings
    // are read from the Main state, whose copy the genie keeps for the whole
    // fight.
    // ------------------------------------------------------------------

    private static readonly Dictionary<Level.Mode, LevelProperties.FlyingGenie.State[]> FlyingGenieStatesCache = new Dictionary<Level.Mode, LevelProperties.FlyingGenie.State[]>();

    private static LevelProperties.FlyingGenie.State[] FlyingGenieStatesFor(Level.Mode mode) {
        LevelProperties.FlyingGenie.State[] states;
        if (FlyingGenieStatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.FlyingGenie properties = LevelProperties.FlyingGenie.GetMode(mode);
            states = (LevelProperties.FlyingGenie.State[])FindField(typeof(LevelProperties.FlyingGenie), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.FlyingGenie.State[0];
        }

        FlyingGenieStatesCache[mode] = states;
        return states;
    }

    private static RngOption[] FlyingGeniePuppetShotOptions(Level.Mode mode) {
        foreach (var state in FlyingGenieStatesFor(mode)) {
            if (state.stateName != LevelProperties.FlyingGenie.States.Marionette) continue;
            // Equal bursts at different cycle positions can lead to different subsequent attacks.
            string[] rows = state.bullets.shotCount;
            string[] labels = new string[rows.Length];
            for (int i = 0; i < rows.Length; i++) {
                labels[i] = string.Join(", ", rows[i].Split(','));
            }
            return NamedOptions(labels);
        }
        return new RngOption[0];
    }

    /// <summary>One option per entry of a parry cycle ("Parry" / "Regular").</summary>
    private static RngOption[] FlyingGeniePinkOptions(Level.Mode mode, Func<LevelProperties.FlyingGenie.State, string> pinkString) {
        try {
            LevelProperties.FlyingGenie.State[] states = FlyingGenieStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            string[] entries = pinkString(states[0]).Split(new[] { ',' });
            RngOption[] options = new RngOption[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                options[i] = new RngOption(entries[i].Trim() == "P" ? "Parry" : "Regular", i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>One option per entry of the obelisk head-order rows, in the game's own
    /// row-major walk order (3 rows of 9 in all versions - verified).</summary>
    private static RngOption[] FlyingGenieObeliskOptions(Level.Mode mode) {
        try {
            LevelProperties.FlyingGenie.State[] states = FlyingGenieStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            string[] rows = states[0].obelisk.obeliskGeniePos;
            List<RngOption> options = new List<RngOption>();
            foreach (string row in rows) {
                foreach (string entry in row.Split(new[] { ',' })) {
                    options.Add(new RngOption(entry.Trim(), options.Count));
                }
            }
            return options.ToArray();
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    // ------------------------------------------------------------------
    // Beppi The Clown option enumeration. The per-difficulty state data
    // comes from LevelProperties.Clown.GetMode(mode); the bumper delay tags
    // are the legacy beat annotations, kept positionally.
    // ------------------------------------------------------------------

    private static readonly Dictionary<Level.Mode, LevelProperties.Clown.State[]> ClownStatesCache = new Dictionary<Level.Mode, LevelProperties.Clown.State[]>();

    private static LevelProperties.Clown.State[] ClownStatesFor(Level.Mode mode) {
        LevelProperties.Clown.State[] states;
        if (ClownStatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.Clown properties = LevelProperties.Clown.GetMode(mode);
            states = (LevelProperties.Clown.State[])FindField(typeof(LevelProperties.Clown), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.Clown.State[0];
        }

        ClownStatesCache[mode] = states;
        return states;
    }

    internal static string CoasterDelayId(LevelProperties.Clown.States phase, bool initial) {
        switch (phase) {
            case LevelProperties.Clown.States.HeliumTank: return initial ? ClownBalloonCoasterInitial : ClownBalloonCoasterRepeat;
            case LevelProperties.Clown.States.CarouselHorse: return initial ? ClownHorseCoasterInitial : ClownHorseCoasterRepeat;
            case LevelProperties.Clown.States.Swing: return initial ? ClownSwingCoasterInitial : ClownSwingCoasterRepeat;
            default: return null;
        }
    }

    private static RngSpot CoasterDelaySpot(string group, LevelProperties.Clown.States phase, bool initial) {
        return new RngSpot(CoasterDelayId(phase, initial), group,
            initial ? "Coaster Initial Delay" : "Coaster Repeat Delay", RngShape.Float, true,
            mode => CoasterDelayRange(mode, phase, initial),
            initial
                ? "The delay before the first train for this phase appears in the background. Any previous train and the final phase's intro must finish first."
                : "The delay between a train leaving the foreground and the next train appearing in the background.") {
            PerEvent = true, OncePerFight = initial,
            Badge = initial ? RngBadgeKind.Once : RngBadgeKind.PerAttack,
            Available = mode => CoasterDelayRange(mode, phase, initial).Max > 0f
        };
    }

    private static RngFloatRange CoasterDelayRange(Level.Mode mode, LevelProperties.Clown.States phase, bool initial) {
        foreach (var state in ClownStatesFor(mode)) {
            if (state.stateName != phase) continue;
            if (phase == LevelProperties.Clown.States.HeliumTank && !state.heliumClown.coasterOn ||
                phase == LevelProperties.Clown.States.CarouselHorse && !state.horse.coasterOn) break;
            MinMax delay = initial ? state.coaster.initialDelay : state.coaster.mainLoopDelay;
            if (delay.min >= delay.max) break;
            float middle = (float)Math.Round((delay.min + delay.max) / 2f, 2);
            return new RngFloatRange(delay.min, delay.max, 0.01f, middle);
        }
        return default(RngFloatRange);
    }

    private const string DogDelayHint = "The delay in seconds after each dog balloon(s) spawn.";
    private const string DogTypeHint = "The dog balloon type.";

    private static RngSpot DogSetSpot(string setId, string startId, string title, string startLabel, string hint) {
        return new RngSpot(setId, "Phase 2", title, RngShape.Choice, true, false, mode => {
            string[] rows = DogRows(mode, setId);
            return setId == ClownDogDelaySet
                ? NamedOptions(Array.ConvertAll(rows, row => row.Replace(",", ", ")))
                : SetOptions(rows.Length);
        }, hint) {
            Available = mode => DogRows(mode, setId).Length > 1,
            CompoundWith = startId, Badge = RngBadgeKind.Order,
            CompoundPrimaryLabel = "Pattern", CompoundSecondaryLabel = startLabel,
            CompoundStartOptions = (mode, index) => DogStartOptions(mode, setId, index)
        };
    }

    // Simple and Regular have only one delay row and one type row.
    private static RngSpot DogCycleSpot(string id, string setId, string title, string hint) {
        return new RngSpot(id, "Phase 2", title, RngShape.StartPool, true, false,
            mode => DogStartOptions(mode, setId, 0), hint) {
            CompoundSecondary = true, UiEasy = RngUi.Radio, UiNormal = RngUi.Radio
        };
    }

    private static string[] DogRows(Level.Mode mode, string setId) {
        foreach (var state in ClownStatesFor(mode)) {
            if (state.stateName != LevelProperties.Clown.States.HeliumTank) {
                continue;
            }
            var dogs = state.heliumClown;
            if (setId == ClownDogSpawnSet) return dogs.dogSpawnOrder;
            if (setId == ClownDogDelaySet) return dogs.dogDelayString;
            return dogs.dogTypeString;
        }
        return new string[0];
    }

    private static RngOption[] DogStartOptions(Level.Mode mode, string setId, int index) {
        string[] rows = DogRows(mode, setId);
        if (index < 0 || index >= rows.Length) return new RngOption[0];
        string[] entries = rows[index].Split(',');
        RngOption[] options = new RngOption[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            string entry = entries[i].Trim();
            if (setId == ClownDogSpawnSet) {
                options[i] = new RngOption(Array.ConvertAll(entry.Split('-'), DogPipeName), i);
            } else if (setId == ClownDogDelaySet) {
                options[i] = new RngOption(entry + "s", i);
            } else {
                options[i] = new RngOption(entry == "P" ? "Pink" : "Regular", i);
            }
        }
        return options;
    }

    private static string DogPipeName(string pipe) {
        switch (pipe.Trim()) {
            case "1": return "Bottom Left";
            case "2": return "Top Far-Left";
            case "3": return "Top Left";
            case "4": return "Top Right";
            case "5": return "Top Far-Right";
            case "6": return "Bottom Right";
            default: return pipe;
        }
    }

    private const string ClownDriftFallback = "F,F,B,B,F,B,F,B,B,F,B,F,F,B,F,B";

    private static readonly Dictionary<Level.Mode, string[]> ClownBumperDelayTags = new Dictionary<Level.Mode, string[]> {
        { Level.Mode.Easy, new[] { "5B", "3B", "5B", "4B+", "2B", "4B", "4B+", "3B", "2B" } },
        { Level.Mode.Normal, new[] { "5B", "3B++", "5B", "4B+", "2B+", "5B", "4B+", "5B+", "3B", "2B+" } },
        { Level.Mode.Hard, new[] { "5B", "5B", "3B", "5B", "4B+", "2B", "5B", "3B", "5B+", "3B", "2B" } }
    };

    /// <summary>One option per entry of the car's dash delay cycle, tagged in beats.</summary>
    private static RngOption[] ClownBumperDelayOptions(Level.Mode mode) {
        try {
            LevelProperties.Clown.State[] states = ClownStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            string[] entries = states[0].bumperCar.attackDelayString[0].Split(new[] { ',' });
            string[] tags;
            ClownBumperDelayTags.TryGetValue(mode, out tags);
            RngOption[] options = new RngOption[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                options[i] = new RngOption(tags != null && i < tags.Length ? tags[i] : entries[i].Trim(), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>One option per entry of the car's drift cycle ("Forward" / "Backward").</summary>
    private static RngOption[] ClownDriftOptions(Level.Mode mode) {
        try {
            LevelProperties.Clown.State[] states = ClownStatesFor(mode);
            string row = states.Length >= 1 ? states[0].bumperCar.movementStrings[0] : ClownDriftFallback;
            string[] entries = row.Split(new[] { ',' });
            RngOption[] options = new RngOption[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                options[i] = new RngOption(entries[i].Trim() == "F" ? "Forward" : "Backward", i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>One option per duck type row of the bumper car phase.</summary>
    private static RngOption[] ClownDuckPatternOptions(Level.Mode mode) {
        try {
            LevelProperties.Clown.State[] states = ClownStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            string[] rows = states[0].duck.duckTypeString;
            RngOption[] options = new RngOption[rows.Length];
            for (int i = 0; i < rows.Length; i++) {
                options[i] = new RngOption("Set " + (i + 1), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>One option per entry of the duck type cycle, labelled by duck type.</summary>
    private static RngOption[] ClownDuckTypeOptions(Level.Mode mode) {
        try {
            LevelProperties.Clown.State[] states = ClownStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            string[] entries = states[0].duck.duckTypeString[0].Split(new[] { ',' });
            RngOption[] options = new RngOption[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                options[i] = new RngOption(ClownDuckTypeLabel(entries[i]), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>One option per entry of the CHOSEN duck type row, for the compound card's
    /// start list; empty until a set is picked.</summary>
    private static RngOption[] ClownDuckStartOptions(Level.Mode mode, int patternIndex) {
        try {
            LevelProperties.Clown.State[] states = ClownStatesFor(mode);
            if (states.Length < 1 || patternIndex < 0) {
                return new RngOption[0];
            }
            string[] rows = states[0].duck.duckTypeString;
            if (patternIndex >= rows.Length) {
                return new RngOption[0];
            }
            string[] entries = rows[patternIndex].Split(new[] { ',' });
            RngOption[] options = new RngOption[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                options[i] = new RngOption(ClownDuckTypeLabel(entries[i]), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string ClownDuckTypeLabel(string entry) {
        string c = entry.Trim();
        return c == "P" ? "Parry" : c == "B" ? "Bomb" : "Regular";
    }

    // ------------------------------------------------------------------
    // Grim Matchstick option enumeration. The per-difficulty state data
    // comes from LevelProperties.Dragon.GetMode(mode); Regular has two
    // Generic states, matched by occurrence.
    // ------------------------------------------------------------------

    private static readonly Dictionary<Level.Mode, LevelProperties.Dragon.State[]> DragonStatesCache = new Dictionary<Level.Mode, LevelProperties.Dragon.State[]>();

    private static LevelProperties.Dragon.State[] DragonStatesFor(Level.Mode mode) {
        LevelProperties.Dragon.State[] states;
        if (DragonStatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.Dragon properties = LevelProperties.Dragon.GetMode(mode);
            states = (LevelProperties.Dragon.State[])FindField(typeof(LevelProperties.Dragon), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.Dragon.State[0];
        }

        DragonStatesCache[mode] = states;
        return states;
    }

    private static LevelProperties.Dragon.State DragonStateFor(Level.Mode mode, LevelProperties.Dragon.States stateName, int occurrence) {
        int seen = 0;
        foreach (LevelProperties.Dragon.State state in DragonStatesFor(mode)) {
            if (state.stateName != stateName) {
                continue;
            }
            if (seen == occurrence) {
                return state;
            }
            seen++;
        }
        return null;
    }

    /// <summary>One option per entry of the state's head-attack cycle.</summary>
    private static RngOption[] DragonTailCycleOptions(Level.Mode mode, LevelProperties.Dragon.States stateName, int occurrence) {
        try {
            LevelProperties.Dragon.State state = DragonStateFor(mode, stateName, occurrence);
            if (state == null) {
                return new RngOption[0];
            }
            RngOption[] options = new RngOption[state.patterns.Length];
            for (int i = 0; i < state.patterns.Length; i++) {
                options[i] = new RngOption(state.patterns[i] == LevelProperties.Dragon.Pattern.Peashot ? "Peashot" : "Meteor", i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>One option per meteor direction sequence of the state, worded per letter
    /// (a comma fires an extra up meteor - the game's default branch treats every
    /// non-direction character as Up).</summary>
    private static RngOption[] DragonMeteorOptions(Level.Mode mode, LevelProperties.Dragon.States stateName, int occurrence) {
        try {
            LevelProperties.Dragon.State state = DragonStateFor(mode, stateName, occurrence);
            if (state == null) {
                return new RngOption[0];
            }
            string[] rows = state.meteor.pattern;
            RngOption[] options = new RngOption[rows.Length];
            for (int i = 0; i < rows.Length; i++) {
                options[i] = new RngOption(DragonMeteorLabel(rows[i]), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string DragonMeteorLabel(string row) {
        List<string> words = new List<string>();
        foreach (char c in row) {
            switch (c) {
                case 'D':
                    words.Add("Down");
                    break;
                case 'B':
                    words.Add("Both");
                    break;
                case 'F':
                    words.Add("Forward");
                    break;
                default:
                    words.Add("Up"); // U, and the vanilla comma quirk
                    break;
            }
        }
        return string.Join("-", words.ToArray());
    }

    /// <summary>Whether the state's head-attack cycle can roll the given pattern.</summary>
    private static bool DragonCycleHas(Level.Mode mode, LevelProperties.Dragon.States stateName, int occurrence, LevelProperties.Dragon.Pattern pattern) {
        try {
            LevelProperties.Dragon.State state = DragonStateFor(mode, stateName, occurrence);
            if (state == null) {
                return false;
            }
            foreach (LevelProperties.Dragon.Pattern entry in state.patterns) {
                if (entry == pattern) {
                    return true;
                }
            }
        } catch (Exception) {
        }
        return false;
    }

    // ------------------------------------------------------------------
    // Rumor Honeybottoms option enumeration. The per-difficulty state data
    // comes from LevelProperties.Bee.GetMode(mode); the queen's phase 2
    // cycles Follower/Triangle/Chain attacks.
    // ------------------------------------------------------------------

    private static readonly Dictionary<Level.Mode, LevelProperties.Bee.State[]> BeeStatesCache = new Dictionary<Level.Mode, LevelProperties.Bee.State[]>();

    private static LevelProperties.Bee.State[] BeeStatesFor(Level.Mode mode) {
        LevelProperties.Bee.State[] states;
        if (BeeStatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.Bee properties = LevelProperties.Bee.GetMode(mode);
            states = (LevelProperties.Bee.State[])FindField(typeof(LevelProperties.Bee), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.Bee.State[0];
        }

        BeeStatesCache[mode] = states;
        return states;
    }

    private static RngFloatRange BeeGuardAttackRange(Level.Mode mode) {
        foreach (var state in BeeStatesFor(mode)) {
            if (state.stateName != LevelProperties.Bee.States.Main) continue;
            MinMax range = state.securityGuard.attackDelay;
            return new RngFloatRange(range.min, range.max, 0.01f, (range.min + range.max) * 0.5f);
        }
        // Same bounds across all four versions if the state lookup is unavailable.
        if (mode == Level.Mode.Easy) return new RngFloatRange(1.5f, 3.3f, 0.01f, 2.4f);
        if (mode == Level.Mode.Hard) return new RngFloatRange(1.4f, 2.7f, 0.01f, 2.05f);
        return new RngFloatRange(1.8f, 3f, 0.01f, 2.4f);
    }

    /// <summary>One option per entry of the queen's phase 2 attack cycle.</summary>
    private static RngOption[] BeeCycleOptions(Level.Mode mode) {
        try {
            LevelProperties.Bee.State[] states = BeeStatesFor(mode);
            LevelProperties.Bee.State generic = null;
            foreach (LevelProperties.Bee.State state in states) {
                if (state.stateName == LevelProperties.Bee.States.Generic) {
                    generic = state;
                    break; // the first Generic state; the later one is the Chain-only finale
                }
            }
            if (generic == null) {
                return new RngOption[0];
            }
            RngOption[] options = new RngOption[generic.patterns.Length];
            for (int i = 0; i < generic.patterns.Length; i++) {
                options[i] = new RngOption(BeePatternLabel(generic.patterns[i]), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string BeePatternLabel(LevelProperties.Bee.Pattern pattern) {
        switch (pattern) {
            case LevelProperties.Bee.Pattern.Follower:
                return "Orbs";
            case LevelProperties.Bee.Pattern.Triangle:
                return "Triangles";
            case LevelProperties.Bee.Pattern.Chain:
                return "Chain";
            case LevelProperties.Bee.Pattern.SecurityGuard:
                return "Security Guard";
            case LevelProperties.Bee.Pattern.Wing:
                return "Wing";
            case LevelProperties.Bee.Pattern.Turbine:
                return "Turbine";
            default:
                return pattern.ToString();
        }
    }

    // ------------------------------------------------------------------
    // Dr. Kahl's Robot option enumeration. The per-difficulty state data
    // comes from LevelProperties.Robot.GetMode(mode); the Main state holds
    // the HeliHead and Inventor data the head phase uses.
    // ------------------------------------------------------------------

    private static readonly Dictionary<Level.Mode, LevelProperties.Robot.State[]> RobotStatesCache = new Dictionary<Level.Mode, LevelProperties.Robot.State[]>();

    private static LevelProperties.Robot.State[] RobotStatesFor(Level.Mode mode) {
        LevelProperties.Robot.State[] states;
        if (RobotStatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.Robot properties = LevelProperties.Robot.GetMode(mode);
            states = (LevelProperties.Robot.State[])FindField(typeof(LevelProperties.Robot), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.Robot.State[0];
        }

        RobotStatesCache[mode] = states;
        return states;
    }

    /// <summary>One option per height the flying head re-enters the screen at.</summary>
    private static RngOption[] RobotHeightOptions(Level.Mode mode) {
        try {
            LevelProperties.Robot.State[] states = RobotStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            string[] entries = states[0].heliHead.onScreenHeight.Split(new[] { ',' });
            RngOption[] options = new RngOption[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                options[i] = new RngOption(entries[i].Trim(), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngFloatRange RobotGemTimerRange(Level.Mode mode, bool delay) {
        foreach (var state in RobotStatesFor(mode)) {
            if (state.stateName != LevelProperties.Robot.States.Inventor) continue;
            MinMax range = delay ? state.inventor.attackDelay : state.inventor.attackDuration;
            return new RngFloatRange(range.min, range.max, 0.01f, (range.min + range.max) * 0.5f);
        }
        // Regular and Expert use the same bounds in all four versions.
        return delay ? new RngFloatRange(1f, 2f, 0.01f, 1.5f) : new RngFloatRange(8f, 12f, 0.01f, 10f);
    }

    /// <summary>One option per entry of the gem color cycle ("Red" / "Blue").</summary>
    private static RngOption[] RobotGemOptions(Level.Mode mode) {
        try {
            LevelProperties.Robot.State[] states = RobotStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            string[] entries = states[0].inventor.gemColourString.Split(new[] { ',' });
            RngOption[] options = new RngOption[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                options[i] = new RngOption(entries[i].Trim() == "B" ? "Blue" : "Red", i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    // ------------------------------------------------------------------
    // Sally Stageplay option enumeration. The per-difficulty state data
    // comes from LevelProperties.SallyStagePlay.GetMode(mode); Main and
    // House hold the act 1 and phase 2 attack cycles.
    // ------------------------------------------------------------------

    private static readonly Dictionary<Level.Mode, LevelProperties.SallyStagePlay.State[]> SallyStatesCache = new Dictionary<Level.Mode, LevelProperties.SallyStagePlay.State[]>();

    private static LevelProperties.SallyStagePlay.State[] SallyStatesFor(Level.Mode mode) {
        LevelProperties.SallyStagePlay.State[] states;
        if (SallyStatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.SallyStagePlay properties = LevelProperties.SallyStagePlay.GetMode(mode);
            states = (LevelProperties.SallyStagePlay.State[])FindField(typeof(LevelProperties.SallyStagePlay), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.SallyStagePlay.State[0];
        }

        SallyStatesCache[mode] = states;
        return states;
    }

    /// <summary>One option per entry of act 1's attack cycle.</summary>
    private static RngOption[] SallyCycleOptions(Level.Mode mode) {
        try {
            LevelProperties.SallyStagePlay.State[] states = SallyStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            RngOption[] options = new RngOption[states[0].patterns.Length];
            for (int i = 0; i < states[0].patterns.Length; i++) {
                options[i] = new RngOption(SallyPatternLabel(states[0].patterns[i]), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] SallyPhase2PatternOptions(Level.Mode mode) {
        try {
            LevelProperties.SallyStagePlay.State[] states = SallyStatesFor(mode);
            foreach (LevelProperties.SallyStagePlay.State state in states) {
                if (state.stateName != LevelProperties.SallyStagePlay.States.House) {
                    continue;
                }
                LevelProperties.SallyStagePlay.Pattern[] pattern = state.patterns;
                RngOption[] options = new RngOption[pattern.Length];
                for (int i = 0; i < pattern.Length; i++) {
                    options[i] = new RngOption(SallyPatternLabel(pattern[i]), i);
                }
                return options;
            }
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string SallyPatternLabel(LevelProperties.SallyStagePlay.Pattern pattern) {
        switch (pattern) {
            case LevelProperties.SallyStagePlay.Pattern.Jump:
                return "Jump";
            case LevelProperties.SallyStagePlay.Pattern.Kiss:
                return "Kiss";
            case LevelProperties.SallyStagePlay.Pattern.Teleport:
                return "Teleport";
            default:
                return pattern.ToString();
        }
    }

    /// <summary>One option per entry of Sally's jump type cycle.</summary>
    private static RngOption[] SallyJumpTypeOptions(Level.Mode mode) {
        try {
            LevelProperties.SallyStagePlay.State[] states = SallyStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            string[] entries = states[0].jump.JumpAttackString.Split(new[] { ',' });
            RngOption[] options = new RngOption[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                options[i] = new RngOption(entries[i].Trim() == "2" ? "Double Jump" : "Dive Kick", i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>One option per entry of Sally's jump count cycle.</summary>
    private static RngOption[] SallyJumpCountOptions(Level.Mode mode) {
        try {
            LevelProperties.SallyStagePlay.State[] states = SallyStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            string[] entries = states[0].jump.JumpAttackCountString.Split(new[] { ',' });
            RngOption[] options = new RngOption[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                options[i] = new RngOption(entries[i].Trim(), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>One option per entry of Sally's teleport offset cycle.</summary>
    private static RngOption[] SallyTeleportOptions(Level.Mode mode) {
        try {
            LevelProperties.SallyStagePlay.State[] states = SallyStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            string[] entries = states[0].teleport.appearOffsetString.Split(new[] { ',' });
            RngOption[] options = new RngOption[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                options[i] = new RngOption(entries[i].Trim(), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] SallyAngelPatternOptions(Level.Mode mode) {
        try {
            LevelProperties.SallyStagePlay.State[] states = SallyStatesFor(mode);
            if (states.Length < 3) {
                return new RngOption[0];
            }
            return SetOptions(states[2].general.attackString.Length);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    public static RngOption[] SallyAngelStartOptions(Level.Mode mode, int patternIndex) {
        try {
            LevelProperties.SallyStagePlay.State[] states = SallyStatesFor(mode);
            if (states.Length < 3) {
                return new RngOption[0];
            }
            string[] rows = states[2].general.attackString;
            if (patternIndex < 0 || patternIndex >= rows.Length) {
                return new RngOption[0];
            }
            string[] attacks = rows[patternIndex].Split(new[] { ',' });
            RngOption[] options = new RngOption[attacks.Length];
            for (int i = 0; i < attacks.Length; i++) {
                string attack = attacks[i].Trim();
                options[i] = new RngOption(SallyAngelAttackLabel(attack), i, attack == "M");
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string SallyAngelAttackLabel(string attack) {
        switch (attack) {
            case "M":
                return "Meteor";
            case "L":
                return "Lightning";
            case "T":
                return "Big Wave";
            default:
                return attack;
        }
    }

    // ------------------------------------------------------------------
    // Werner Werman option enumeration. The per-difficulty state data
    // comes from LevelProperties.Mouse.GetMode(mode); the Main state holds
    // the can's data.
    // ------------------------------------------------------------------

    private static readonly Dictionary<Level.Mode, LevelProperties.Mouse.State[]> MouseStatesCache = new Dictionary<Level.Mode, LevelProperties.Mouse.State[]>();

    private static LevelProperties.Mouse.State[] MouseStatesFor(Level.Mode mode) {
        LevelProperties.Mouse.State[] states;
        if (MouseStatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.Mouse properties = LevelProperties.Mouse.GetMode(mode);
            states = (LevelProperties.Mouse.State[])FindField(typeof(LevelProperties.Mouse), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.Mouse.State[0];
        }

        MouseStatesCache[mode] = states;
        return states;
    }

    /// <summary>One option per position of act 1's attack cycle, labelled by the attack
    /// that position plays. A Dash can never be the opening attack (the level skips
    /// leading Dash entries), so Dash rows are display-only.</summary>
    private static RngOption[] MouseCycleOptions(Level.Mode mode) {
        try {
            LevelProperties.Mouse.State[] states = MouseStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            LevelProperties.Mouse.Pattern[] cycle = states[0].patterns;
            RngOption[] options = new RngOption[cycle.Length];
            for (int i = 0; i < cycle.Length; i++) {
                options[i] = new RngOption(MousePatternLabel(cycle[i]), i, cycle[i] != LevelProperties.Mouse.Pattern.Dash);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string MousePatternLabel(LevelProperties.Mouse.Pattern pattern) {
        switch (pattern) {
            case LevelProperties.Mouse.Pattern.Dash:
                return "Dash";
            case LevelProperties.Mouse.Pattern.Catapult:
                return "Catapult";
            case LevelProperties.Mouse.Pattern.CherryBomb:
                return "Cherry Bomb";
            case LevelProperties.Mouse.Pattern.LeftClaw:
                return "Left Paw";
            case LevelProperties.Mouse.Pattern.RightClaw:
                return "Right Paw";
            case LevelProperties.Mouse.Pattern.GhostMouse:
                return "Ghosts";
            default:
                return pattern.ToString();
        }
    }

    /// <summary>One option per cherry bomb volley pattern, labelled by how many cherries
    /// drop per drop.</summary>
    private static RngOption[] MouseCherryBombOptions(Level.Mode mode) {
        try {
            LevelProperties.Mouse.State[] states = MouseStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            string[] rows = states[0].canCherryBomb.patterns;
            RngOption[] options = new RngOption[rows.Length];
            for (int i = 0; i < rows.Length; i++) {
                options[i] = new RngOption(MouseCherryBombLabel(rows[i]), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string MouseCherryBombLabel(string row) {
        List<string> counts = new List<string>();
        foreach (string part in row.Split(new[] { ',' })) {
            string trimmed = part.Trim();
            int p = trimmed.IndexOf('P');
            if (p < 0) {
                continue;
            }
            counts.Add(trimmed.Substring(p + 1).TrimStart(':').Trim());
        }
        return string.Join("-", counts.ToArray());
    }

    /// <summary>One option per catapult volley pattern.</summary>
    private static RngOption[] MouseCatapultOptions(Level.Mode mode) {
        try {
            LevelProperties.Mouse.State[] states = MouseStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            string[] rows = states[0].canCatapult.patterns;
            RngOption[] options = new RngOption[rows.Length];
            for (int i = 0; i < rows.Length; i++) {
                options[i] = new RngOption(rows[i].Trim(), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngFloatRange MouseMoveRange(Level.Mode mode) {
        try {
            LevelProperties.Mouse.State[] states = MouseStatesFor(mode);
            if (states.Length >= 1) {
                MinMax range = states[0].canMove.maxXPositionRange;
                return new RngFloatRange(range.min, range.max, 1f, (range.min + range.max) / 2f);
            }
        } catch (Exception) {
        }
        return new RngFloatRange(250f, 450f, 1f, 350f);
    }

    private static readonly string[] BottlecapNames = { "Top", "Upper", "Upper Middle", "Lower Middle", "Lower", "Bottom" };

    private static LevelProperties.Mouse.BrokenCanSawBlades MouseBottlecaps(Level.Mode mode) {
        foreach (var state in MouseStatesFor(mode)) {
            if (state.stateName == LevelProperties.Mouse.States.BrokenCan) return state.brokenCanSawBlades;
        }
        return null;
    }

    private static string[] MouseBottlecapRows(Level.Mode mode) {
        return MouseBottlecaps(mode)?.patternString ?? new string[0];
    }

    private static RngOption[] MouseBottlecapStarts(Level.Mode mode, int set) {
        string[] rows = MouseBottlecapRows(mode);
        if (set < 0 || set >= rows.Length) return new RngOption[0];
        // Store the physical height so a pinned cap stays selected when the order changes.
        return Array.ConvertAll(rows[set].Split(','), entry => {
            int height = int.Parse(entry) - 1;
            return new RngOption(BottlecapNames[height], height);
        });
    }

    private static RngFloatRange MouseFullWallRange(Level.Mode mode) {
        MinMax delay = MouseBottlecaps(mode)?.fullAttackTime;
        if (delay == null) return default(RngFloatRange);
        return new RngFloatRange(delay.min, delay.max, 0.01f, (delay.min + delay.max) / 2f);
    }

    private static LevelProperties.Mouse.State MouseCatState(Level.Mode mode) {
        return Array.Find(MouseStatesFor(mode), state => state.stateName == LevelProperties.Mouse.States.Cat);
    }

    private const string MouseGhostLegend = "On Expert, FL = Far Left, L = Left, R = Right and FR = Far Right.";
    private static readonly int[][] TwoGhostOrders = BuildGhostOrders(2);
    private static readonly int[][] FourGhostOrders = BuildGhostOrders(4);

    // Both the menu and the shuffle hooks use the same permutations of left-to-right slots.
    internal static int[][] MouseGhostOrders(int count) {
        return count == 4 ? FourGhostOrders : TwoGhostOrders;
    }

    private static int[][] BuildGhostOrders(int count) {
        var orders = new List<int[]>();
        var order = new int[count];
        void Fill(int index) {
            if (index == count) {
                orders.Add((int[])order.Clone());
                return;
            }
            for (int slot = 0; slot < count; slot++) {
                if (Array.IndexOf(order, slot, 0, index) >= 0) continue;
                order[index] = slot;
                Fill(index + 1);
            }
        }
        Fill(0);
        return orders.ToArray();
    }

    private static RngOption[] MouseGhostOrderOptions(Level.Mode mode) {
        var state = MouseCatState(mode);
        if (state == null) return new RngOption[0];
        string[] names = state.ghostMouse.fourMice ? new[] { "FL", "L", "R", "FR" } : new[] { "Left", "Right" };
        return NamedOptions(Array.ConvertAll(MouseGhostOrders(names.Length),
            order => string.Join(", ", Array.ConvertAll(order, slot => names[slot]))));
    }

    private static RngOption[] MouseTileOptions(Level.Mode mode) {
        var state = MouseCatState(mode);
        if (state == null) return new RngOption[0];
        return NamedOptions(Array.ConvertAll(state.claw.fallingObjectStrings, row => {
            string[] positions = row.Split(',');
            return int.Parse(positions[0]) < int.Parse(positions[positions.Length - 1]) ? "Left to Right" : "Right to Left";
        }));
    }

    private static RngFloatRange MouseBrokenMoveRange(Level.Mode mode) {
        try {
            LevelProperties.Mouse.State[] states = MouseStatesFor(mode);
            if (states.Length >= 1) {
                MinMax range = states[0].brokenCanMove.maxXPositionRange;
                return new RngFloatRange(range.min, range.max, 1f, (range.min + range.max) / 2f);
            }
        } catch (Exception) {
        }
        return new RngFloatRange(20f, 50f, 1f, 35f);
    }

    /// <summary>One option per zinger volley pattern of the state.</summary>
    private static RngOption[] DragonPeashotOptions(Level.Mode mode, LevelProperties.Dragon.States stateName, int occurrence) {
        try {
            LevelProperties.Dragon.State state = DragonStateFor(mode, stateName, occurrence);
            if (state == null) {
                return new RngOption[0];
            }
            string[] rows = state.peashot.patternString;
            RngOption[] options = new RngOption[rows.Length];
            for (int i = 0; i < rows.Length; i++) {
                options[i] = new RngOption(rows[i].Trim(), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>One option per entry of the horse's wave/drop attack cycle.</summary>
    private static RngOption[] ClownHorseTypeOptions(Level.Mode mode) {
        try {
            LevelProperties.Clown.State[] states = ClownStatesFor(mode);
            if (states.Length < 1) {
                return new RngOption[0];
            }
            string[] entries = states[0].horse.HorseString[0].Split(new[] { ',' });
            RngOption[] options = new RngOption[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                options[i] = new RngOption(entries[i].Trim() == "W" ? "Green" : "Yellow", i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    // ------------------------------------------------------------------
    // Cagney Carnation option enumeration. The per-difficulty state data
    // comes from LevelProperties.Flower.GetMode(mode); the three phase
    // cycles sit at state indices 0-2 (Phase 1-3).
    // ------------------------------------------------------------------

    private static readonly Dictionary<Level.Mode, LevelProperties.Flower.State[]> FlowerStatesCache = new Dictionary<Level.Mode, LevelProperties.Flower.State[]>();

    private static LevelProperties.Flower.State[] FlowerStatesFor(Level.Mode mode) {
        LevelProperties.Flower.State[] states;
        if (FlowerStatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.Flower properties = LevelProperties.Flower.GetMode(mode);
            states = (LevelProperties.Flower.State[])FindField(typeof(LevelProperties.Flower), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.Flower.State[0];
        }

        FlowerStatesCache[mode] = states;
        return states;
    }

    private static string FlowerPatternLabel(LevelProperties.Flower.Pattern pattern) {
        switch (pattern) {
            case LevelProperties.Flower.Pattern.Laser:
                return "Head Lunge";
            case LevelProperties.Flower.Pattern.PodHands:
                return "Pod Hands";
            case LevelProperties.Flower.Pattern.GattlingGun:
                return "Gatling Gun";
            case LevelProperties.Flower.Pattern.VineHands:
                return "Vine Hands";
            default:
                return pattern.ToString();
        }
    }

    /// <summary>One option per entry of the phase's fixed attack cycle (0 = Phase 1,
    /// 1 = Phase 2, 2 = Phase 3).</summary>
    private static RngOption[] FlowerPatternOptions(Level.Mode mode, int stateIndex) {
        try {
            LevelProperties.Flower.State[] states = FlowerStatesFor(mode);
            if (stateIndex < 0 || stateIndex >= states.Length) {
                return new RngOption[0];
            }
            LevelProperties.Flower.Pattern[] patterns = states[stateIndex].patterns;
            RngOption[] options = new RngOption[patterns.Length];
            for (int i = 0; i < patterns.Length; i++) {
                options[i] = new RngOption(FlowerPatternLabel(patterns[i]), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>One option per entry of the head-lunge top/bottom order.</summary>
    private static RngOption[] FlowerLaserOptions(Level.Mode mode) {
        try {
            string[] entries = FlowerStatesFor(mode)[0].laser.attackType.Split(new[] { ',' });
            string[] labels = new string[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                labels[i] = entries[i].Trim() == "T" ? "Top" : "Bottom";
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>The states whose attack cycle contains pod hands, in fight order (Regular
    /// runs two - Phases 2 and 3; Simple and Expert one each). Their per-state pod-hands
    /// data decides what each cycle index produces.</summary>
    private static List<LevelProperties.Flower.State> FlowerPodHandsStates(Level.Mode mode) {
        List<LevelProperties.Flower.State> result = new List<LevelProperties.Flower.State>();
        try {
            foreach (LevelProperties.Flower.State state in FlowerStatesFor(mode)) {
                if (Array.IndexOf(state.patterns, LevelProperties.Flower.Pattern.PodHands) >= 0) {
                    result.Add(state);
                }
            }
        } catch (Exception) {
        }
        return result;
    }

    private static string FlowerPodTypeText(string entry) {
        return entry.Trim() == "S" ? "Carrots" : "Boomerang";
    }

    /// <summary>One row per entry of the pod-hands type cycle: the attack type each index
    /// produces in every pod-hands phase (Regular shows two phases). Rows the game's start
    /// roll can never land on (non-carrots entries, and entries past the roll domain) are
    /// display-only; the radio list renders them grayed out.</summary>
    private static RngOption[] FlowerPodTypeOptions(Level.Mode mode) {
        try {
            LevelProperties.Flower.State[] states = FlowerStatesFor(mode);
            List<LevelProperties.Flower.State> phases = FlowerPodHandsStates(mode);
            if (states == null || states.Length == 0 || phases.Count == 0) {
                return new RngOption[0];
            }
            string[] rollDomain = states[0].podHands.attacktype.Split(new[] { ',' });

            string[][] columns = new string[phases.Count][];
            int rows = rollDomain.Length;
            for (int c = 0; c < phases.Count; c++) {
                columns[c] = phases[c].podHands.attacktype.Split(new[] { ',' });
                rows = Math.Max(rows, columns[c].Length);
            }

            RngOption[] options = new RngOption[rows];
            for (int i = 0; i < rows; i++) {
                string[] parts = new string[phases.Count];
                for (int c = 0; c < phases.Count; c++) {
                    parts[c] = i < columns[c].Length ? FlowerPodTypeText(columns[c][i]) : "-";
                }
                bool selectable = i < rollDomain.Length && rollDomain[i].Trim() == "S";
                options[i] = new RngOption(parts, i, selectable);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>One row per entry of the pod-hands volley-count cycle: the count that
    /// index produces in every pod-hands phase. Every start is reachable, so all rows are
    /// selectable; counts past a phase's cycle length wrap to its first entry (the game's
    /// own out-of-bounds guard restarts the index at 0). Rendered as one plain label -
    /// single digits have the same width in any font.</summary>
    private static RngOption[] FlowerPodCountOptions(Level.Mode mode) {
        try {
            List<LevelProperties.Flower.State> phases = FlowerPodHandsStates(mode);
            if (phases.Count == 0) {
                return new RngOption[0];
            }

            string[][] columns = new string[phases.Count][];
            int rows = 0;
            for (int c = 0; c < phases.Count; c++) {
                columns[c] = phases[c].podHands.attackAmount.Split(new[] { ',' });
                rows = Math.Max(rows, columns[c].Length);
            }

            RngOption[] options = new RngOption[rows];
            for (int i = 0; i < rows; i++) {
                string[] parts = new string[phases.Count];
                for (int c = 0; c < phases.Count; c++) {
                    string text;
                    if (i < columns[c].Length) {
                        text = columns[c][i].Trim();
                    } else {
                        text = columns[c].Length > 0 ? columns[c][0].Trim() + " (wrap)" : "-";
                    }
                    parts[c] = text;
                }
                options[i] = new RngOption(string.Join(" / ", parts), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    // ------------------------------------------------------------------
    // Baroness Von Bon Bon option enumeration. The miniboss roster comes
    // from the difficulty's own miniBossString pool (Simple has no
    // cupcake); the option values index into that roster.
    // ------------------------------------------------------------------

    private static readonly Dictionary<Level.Mode, LevelProperties.Baroness.State[]> BaronessStatesCache = new Dictionary<Level.Mode, LevelProperties.Baroness.State[]>();

    private static LevelProperties.Baroness.State[] BaronessStatesFor(Level.Mode mode) {
        LevelProperties.Baroness.State[] states;
        if (BaronessStatesCache.TryGetValue(mode, out states)) {
            return states;
        }

        try {
            LevelProperties.Baroness properties = LevelProperties.Baroness.GetMode(mode);
            states = (LevelProperties.Baroness.State[])FindField(typeof(LevelProperties.Baroness), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.Baroness.State[0];
        }

        BaronessStatesCache[mode] = states;
        return states;
    }

    private static string BaronessMinibossLabel(string id) {
        switch (id) {
            case "1":
                return "Gumball";
            case "2":
                return "Waffle";
            case "3":
                return "Candy Corn";
            case "4":
                return "Cupcake";
            case "5":
                return "Jawbreaker";
            default:
                return "Miniboss " + id;
        }
    }

    /// <summary>The miniboss ids ("1".."5") this difficulty's pick pool can contain,
    /// sorted ascending - the roster of the miniboss option lists.</summary>
    public static string[] BaronessMinibossRoster(Level.Mode mode) {
        try {
            LevelProperties.Baroness.State[] states = BaronessStatesFor(mode);
            if (states == null || states.Length == 0) {
                return new string[0];
            }
            List<int> ids = new List<int>();
            foreach (string ordering in states[0].open.miniBossString) {
                foreach (string part in ordering.Split(new[] { ',' })) {
                    int id;
                    if (int.TryParse(part.Trim(), out id) && !ids.Contains(id)) {
                        ids.Add(id);
                    }
                }
            }
            ids.Sort();
            string[] roster = new string[ids.Count];
            for (int i = 0; i < ids.Count; i++) {
                roster[i] = ids[i].ToString();
            }
            return roster;
        } catch (Exception) {
        }
        return new string[0];
    }

    private static RngOption[] BaronessMinibossOptions(Level.Mode mode) {
        string[] roster = BaronessMinibossRoster(mode);
        string[] labels = new string[roster.Length];
        for (int i = 0; i < roster.Length; i++) {
            labels[i] = BaronessMinibossLabel(roster[i]);
        }
        return NamedOptions(labels);
    }

    /// <summary>The live castle data of the fight (pop-up timings, toss script); null when
    /// unavailable.</summary>
    private static LevelProperties.Baroness.BaronessVonBonbon BaronessMainData(Level.Mode mode) {
        try {
            LevelProperties.Baroness.State[] states = BaronessStatesFor(mode);
            return states != null && states.Length > 0 ? states[0].baronessVonBonbon : null;
        } catch (Exception) {
        }
        return null;
    }

    /// <summary>The pop-up timing patterns of the live data.</summary>
    public static string[] BaronessShotgunPatterns(Level.Mode mode) {
        try {
            LevelProperties.Baroness.BaronessVonBonbon data = BaronessMainData(mode);
            return data != null && data.timeString != null ? data.timeString : new string[0];
        } catch (Exception) {
        }
        return new string[0];
    }

    private static RngOption[] BaronessShotgunPatternOptions(Level.Mode mode) {
        return SetOptions(BaronessShotgunPatterns(mode).Length);
    }

    /// <summary>The start options of one pop-up timing pattern: its delay entries
    /// (seconds until each pop-up).</summary>
    public static RngOption[] BaronessShotgunStartOptions(Level.Mode mode, int patternIndex) {
        string[] patterns = BaronessShotgunPatterns(mode);
        if (patternIndex < 0 || patternIndex >= patterns.Length) {
            return new RngOption[0];
        }
        string[] entries = patterns[patternIndex].Split(new[] { ',' });
        string[] labels = new string[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            labels[i] = entries[i].Trim();
        }
        return NamedOptions(labels);
    }

    /// <summary>Entry count of one pop-up timing pattern.</summary>
    public static int BaronessShotgunStartCount(Level.Mode mode, int patternIndex) {
        string[] patterns = BaronessShotgunPatterns(mode);
        if (patternIndex < 0 || patternIndex >= patterns.Length) {
            return 0;
        }
        return patterns[patternIndex].Split(new[] { ',' }).Length;
    }

    private static RngFloatRange BaronessShotgunDelayRange(Level.Mode mode) {
        try {
            LevelProperties.Baroness.BaronessVonBonbon data = BaronessMainData(mode);
            if (data != null) {
                MinMax range = data.attackDelay;
                return new RngFloatRange(range.min, range.max, 0.05f, (range.min + range.max) / 2f);
            }
        } catch (Exception) {
        }
        return new RngFloatRange(4f, 6.5f, 0.05f, 5.25f);
    }

    /// <summary>The head-toss script entries ("H" or "D:x") of the live data.</summary>
    public static string[] BaronessHeadTossEntries(Level.Mode mode) {
        try {
            LevelProperties.Baroness.BaronessVonBonbon data = BaronessMainData(mode);
            return data != null && !string.IsNullOrEmpty(data.finalProjectileHeadToss)
                ? data.finalProjectileHeadToss.Split(new[] { ',' })
                : new string[0];
        } catch (Exception) {
        }
        return new string[0];
    }

    private static RngOption[] BaronessHeadTossOptions(Level.Mode mode) {
        string[] entries = BaronessHeadTossEntries(mode);
        string[] labels = new string[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            string entry = entries[i].Trim();
            labels[i] = entry == "H" ? "Head Toss" : entry.Length > 2 ? "Wait " + entry.Substring(2) : entry;
        }
        return NamedOptions(labels);
    }

    private static RngFloatRange BaronessHeadTossDelayRange(Level.Mode mode) {
        try {
            LevelProperties.Baroness.BaronessVonBonbon data = BaronessMainData(mode);
            if (data != null) {
                MinMax range = data.finalProjectileAttackDelayRange;
                return new RngFloatRange(range.min, range.max, 0.05f, (range.min + range.max) / 2f);
            }
        } catch (Exception) {
        }
        return new RngFloatRange(7.5f, 8.1f, 0.05f, 7.8f);
    }

    /// <summary>The live candy corn data of the fight (turn patterns, mini corn timing).</summary>
    private static LevelProperties.Baroness.CandyCorn BaronessCornData(Level.Mode mode) {
        try {
            LevelProperties.Baroness.State[] states = BaronessStatesFor(mode);
            return states != null && states.Length > 0 ? states[0].candyCorn : null;
        } catch (Exception) {
        }
        return null;
    }

    /// <summary>The live turn patterns of the candy corn (Y = turn up, N = keep walking).</summary>
    public static string[] BaronessCornTurnPatterns(Level.Mode mode) {
        try {
            LevelProperties.Baroness.CandyCorn corn = BaronessCornData(mode);
            return corn != null && corn.changeLevelString != null ? corn.changeLevelString : new string[0];
        } catch (Exception) {
        }
        return new string[0];
    }

    private static RngOption[] BaronessCornTurnPatternOptions(Level.Mode mode) {
        return NamedOptions(BaronessCornTurnPatterns(mode));
    }

    /// <summary>The longest turn pattern of the difficulty - the start index range.</summary>
    public static int BaronessCornTurnMaxIndex(Level.Mode mode) {
        int max = 0;
        foreach (string pattern in BaronessCornTurnPatterns(mode)) {
            max = Math.Max(max, pattern.Split(new[] { ',' }).Length);
        }
        return max;
    }

    /// <summary>Numeric start labels on Simple/Expert (label N = the Nth entry; the
    /// resolver writes the 0-based index). On Regular - where only one turn pattern
    /// exists - each index is labeled by what the corn does there instead.</summary>
    private static RngOption[] BaronessCornTurnStartOptions(Level.Mode mode) {
        string[] patterns = BaronessCornTurnPatterns(mode);
        if (patterns.Length < 2) {
            if (patterns.Length == 1) {
                string[] entries = patterns[0].Split(new[] { ',' });
                string[] labels = new string[entries.Length];
                for (int i = 0; i < entries.Length; i++) {
                    labels[i] = entries[i].Trim() == "Y" ? "Turn" : "Straight";
                }
                return NamedOptions(labels);
            }
            return new RngOption[0];
        }
        return Numbered(1, BaronessCornTurnMaxIndex(mode));
    }

    private static RngFloatRange BaronessCornTurnMiniDelayRange(Level.Mode mode) {
        try {
            LevelProperties.Baroness.CandyCorn corn = BaronessCornData(mode);
            if (corn != null) {
                MinMax range = corn.miniCornSpawnDelay;
                return new RngFloatRange(range.min, range.max, 0.05f, (range.min + range.max) / 2f);
            }
        } catch (Exception) {
        }
        return new RngFloatRange(1.5f, 2.3f, 0.05f, 1.9f);
    }

    /// <summary>The live jellybean spawn patterns of the fight (R = regular, P = parryable).</summary>
    public static string[] BaronessJellybeanPatterns(Level.Mode mode) {
        try {
            LevelProperties.Baroness.State[] states = BaronessStatesFor(mode);
            if (states != null && states.Length > 0 && states[0].jellybeans != null && states[0].jellybeans.typeArray != null) {
                return states[0].jellybeans.typeArray;
            }
        } catch (Exception) {
        }
        return new string[0];
    }

    private static RngOption[] BaronessJellybeanPatternOptions(Level.Mode mode) {
        return NamedOptions(BaronessJellybeanPatterns(mode));
    }

    private static RngFloatRange BaronessJellybeanDelayRange(Level.Mode mode) {
        try {
            LevelProperties.Baroness.State[] states = BaronessStatesFor(mode);
            if (states != null && states.Length > 0 && states[0].jellybeans != null) {
                MinMax range = states[0].jellybeans.spawnDelay;
                return new RngFloatRange(range.min, range.max, 0.05f, (range.min + range.max) / 2f);
            }
        } catch (Exception) {
        }
        return new RngFloatRange(4.8f, 6.6f, 0.05f, 5.7f);
    }

    /// <summary>The live waffle data of the fight (split timing).</summary>
    private static LevelProperties.Baroness.Waffle BaronessWaffleData(Level.Mode mode) {
        try {
            LevelProperties.Baroness.State[] states = BaronessStatesFor(mode);
            return states != null && states.Length > 0 ? states[0].waffle : null;
        } catch (Exception) {
        }
        return null;
    }

    private static RngFloatRange BaronessWaffleSplitDelayRange(Level.Mode mode) {
        try {
            LevelProperties.Baroness.Waffle waffle = BaronessWaffleData(mode);
            if (waffle != null) {
                MinMax range = waffle.attackDelayRange;
                return new RngFloatRange(range.min, range.max, 0.05f, (range.min + range.max) / 2f);
            }
        } catch (Exception) {
        }
        return new RngFloatRange(2f, 5f, 0.05f, 3.5f);
    }

    private static RngOption[] Fixed(params string[] labels) {
        RngOption[] options = new RngOption[labels.Length];
        for (int i = 0; i < labels.Length; i++) {
            options[i] = new RngOption(labels[i], i);
        }
        return options;
    }

    private static RngOption[] Numbered(int from, int count) {
        RngOption[] options = new RngOption[count];
        for (int i = 0; i < count; i++) {
            options[i] = new RngOption((from + i).ToString(), i);
        }
        return options;
    }

    /// <summary>Maps labels 1:1 onto their index (duplicate labels are fine; rows are
    /// identified by position, not name).</summary>
    private static RngOption[] NamedOptions(string[] labels) {
        RngOption[] options = new RngOption[labels.Length];
        for (int i = 0; i < labels.Length; i++) {
            options[i] = new RngOption(labels[i], i);
        }
        return options;
    }

    /// <summary>Names for the set-style cyclers ("Set 1", "Set 2", ...). Each call site
    /// that shows a set list passes its count here; edit a call site directly if a set
    /// needs a more descriptive name.</summary>
    private static RngOption[] SetOptions(int count) {
        string[] labels = new string[count];
        for (int i = 0; i < count; i++) {
            labels[i] = "Set " + (i + 1);
        }
        return NamedOptions(labels);
    }

    // ------------------------------------------------------------------
    // Remaining bosses. Everything reads the fight's own state data via
    // LevelProperties.<X>.GetMode(), so labels and counts always match
    // the version being played.
    // ------------------------------------------------------------------

    private static readonly Dictionary<string, object> GenericStatesCache = new Dictionary<string, object>(StringComparer.Ordinal);

    /// <summary>One fight's state list for a difficulty (mirrors the Devil's StatesFor,
    /// but generic so every remaining boss shares it).</summary>
    private static T[] States<T>(Level.Mode mode, Type propertiesType) where T : class {
        string cacheKey = propertiesType.Name + "@" + RngSpot.ModeKey(mode);
        object cached;
        if (GenericStatesCache.TryGetValue(cacheKey, out cached)) {
            return cached as T[];
        }
        T[] states = new T[0];
        try {
            object properties = propertiesType.GetMethod("GetMode", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { mode });
            object raw = FindField(propertiesType, "states").GetValue(properties);
            if (raw is Array array) {
                List<T> list = new List<T>();
                foreach (object entry in array) {
                    list.Add((T)entry);
                }
                states = list.ToArray();
            }
        } catch (Exception) {
        }
        GenericStatesCache[cacheKey] = states;
        return states;
    }

    private static T State<T>(Level.Mode mode, Type propertiesType, int index) where T : class {
        T[] states = States<T>(mode, propertiesType);
        return index >= 0 && index < states.Length ? states[index] : null;
    }

    private static string Pretty(string[] names, int value) {
        return value >= 0 && value < names.Length ? names[value] : "#" + value;
    }

    // Captain Brineybeard ------------------------------------------------

    private static LevelProperties.Pirate.State PirateState(Level.Mode mode, int index) {
        return State<LevelProperties.Pirate.State>(mode, typeof(LevelProperties.Pirate), index);
    }

    private static string PrettyPirate(LevelProperties.Pirate.Pattern pattern) {
        switch (pattern) {
            case LevelProperties.Pirate.Pattern.Peashot:
                return "Peashot";
            case LevelProperties.Pirate.Pattern.Shark:
                return "Shark";
            case LevelProperties.Pirate.Pattern.Squid:
                return "Squid";
            case LevelProperties.Pirate.Pattern.DogFish:
                return "Dogfish";
            case LevelProperties.Pirate.Pattern.Boat:
                return "Boat";
            default:
                return pattern.ToString();
        }
    }

    private static string JoinedPirate(LevelProperties.Pirate.Pattern[] list) {
        string[] names = new string[list.Length];
        for (int i = 0; i < list.Length; i++) {
            names[i] = PrettyPirate(list[i]);
        }
        return string.Join(", ", names);
    }

    // The two attack orders the game's State constructor picks between for Brineybeard's
    // phase 2 and 3, read from the game's own data (the roll happens inside the State
    // constructor, so the losing order is not reachable through the state objects).
    private static readonly Dictionary<string, LevelProperties.Pirate.Pattern[][]> PiratePhaseOrders = new Dictionary<string, LevelProperties.Pirate.Pattern[][]>(StringComparer.Ordinal) {
        // Keys use the actual state index (1 = Regular/Expert phase 2, 2 = phase 3).
        // Regular's phase 3 has a different second order from phase 2; Expert's two
        // phases use the same pair.
        { "normal@1", new[] {
            new[] { LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.Shark, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.Squid, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.DogFish },
            new[] { LevelProperties.Pirate.Pattern.Squid, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.Shark, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.DogFish, LevelProperties.Pirate.Pattern.Peashot }
        } },
        { "normal@2", new[] {
            new[] { LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.Shark, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.Squid, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.DogFish },
            new[] { LevelProperties.Pirate.Pattern.DogFish, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.Squid, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.Shark, LevelProperties.Pirate.Pattern.Peashot }
        } },
        { "hard@1", new[] {
            new[] { LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.Squid, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.Shark, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.DogFish },
            new[] { LevelProperties.Pirate.Pattern.Shark, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.Squid, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.DogFish, LevelProperties.Pirate.Pattern.Peashot }
        } },
        { "hard@2", new[] {
            new[] { LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.Squid, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.Shark, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.DogFish },
            new[] { LevelProperties.Pirate.Pattern.Shark, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.Squid, LevelProperties.Pirate.Pattern.Peashot, LevelProperties.Pirate.Pattern.DogFish, LevelProperties.Pirate.Pattern.Peashot }
        } }
    };

    private static LevelProperties.Pirate.Pattern[][] PirateOrders(Level.Mode mode, int phaseIndex) {
        string key = RngSpot.ModeKey(mode) + "@" + phaseIndex;
        LevelProperties.Pirate.Pattern[][] orders;
        return PiratePhaseOrders.TryGetValue(key, out orders) ? orders : null;
    }

    /// <summary>The phase's two attack orders for a difficulty (used by the runtime
    /// compound pin, which swaps the state's readonly patterns field).</summary>
    public static LevelProperties.Pirate.Pattern[][] PirateOrdersFor(Level.Mode mode, int phaseIndex) {
        return PirateOrders(mode, phaseIndex);
    }

    private static RngOption[] PirateListOptions(Level.Mode mode, int phaseIndex) {
        LevelProperties.Pirate.Pattern[][] orders = PirateOrders(mode, phaseIndex);
        if (orders == null) {
            return new RngOption[0];
        }
        RngOption[] options = new RngOption[orders.Length];
        for (int i = 0; i < orders.Length; i++) {
            options[i] = new RngOption(JoinedPirate(orders[i]), i);
        }
        return options;
    }

    private static RngOption[] PirateListStartOptions(Level.Mode mode, int phaseIndex, int listIndex) {
        LevelProperties.Pirate.Pattern[][] orders = PirateOrders(mode, phaseIndex);
        if (orders == null || listIndex < 0 || listIndex >= orders.Length) {
            return new RngOption[0];
        }
        string[] labels = new string[orders[listIndex].Length];
        for (int i = 0; i < labels.Length; i++) {
            labels[i] = PrettyPirate(orders[listIndex][i]);
        }
        return NamedOptions(labels);
    }

    private static RngOption[] PirateCycleOptions(Level.Mode mode, int phaseIndex) {
        try {
            LevelProperties.Pirate.State state = PirateState(mode, phaseIndex);
            if (state == null || state.patterns == null || state.patterns.Length < 2) {
                return new RngOption[0];
            }
            string[] labels = new string[state.patterns.Length];
            for (int i = 0; i < labels.Length; i++) {
                labels[i] = PrettyPirate(state.patterns[i]);
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] PirateGunOptions(Level.Mode mode, int phaseIndex) {
        try {
            LevelProperties.Pirate.State state = PirateState(mode, phaseIndex);
            if (state == null) {
                return new RngOption[0];
            }
            return PirateGunPatternOptions(state.peashot.patterns);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] PirateGunPatternOptions(string[] patterns) {
        RngOption[] options = new RngOption[patterns.Length];
        for (int i = 0; i < patterns.Length; i++) {
            options[i] = new RngOption(PirateGunPatternLabel(patterns[i]), i);
        }
        return options;
    }

    // A few vanilla gun strings have a typo ('.' between steps, or a missing ':') that makes
    // KeyValue.ListFromString drop the affected steps. Show the steps the game actually keeps.
    private static string PirateGunPatternLabel(string pattern) {
        if (!PirateGunPatternHasDroppedStep(pattern)) {
            return pattern;
        }
        KeyValue[] steps = KeyValue.ListFromString(pattern, new[] { 'P', 'D' });
        string[] labels = new string[steps.Length];
        for (int i = 0; i < steps.Length; i++) {
            labels[i] = steps[i].key + ":" + steps[i].value.ToString("0.###", CultureInfo.InvariantCulture);
        }
        return string.Join(", ", labels);
    }

    private static bool PirateGunPatternHasDroppedStep(string pattern) {
        foreach (string chunk in pattern.Split(',')) {
            string[] parts = chunk.Split(':');
            float value;
            if (parts.Length != 2 || parts[0].Replace(" ", string.Empty).Length == 0 ||
                !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out value)) {
                return true;
            }
        }
        return false;
    }

    private static RngFloatRange PirateDogfishRange(Level.Mode mode) {
        try {
            LevelProperties.Pirate.State state = PirateState(mode, mode == Level.Mode.Easy ? 2 : 1);
            if (state != null) {
                MinMax delay = state.dogFish.nextFishDelay;
                return new RngFloatRange(delay.min, delay.max, 0.05f, (delay.min + delay.max) / 2f);
            }
        } catch (Exception) {
        }
        return new RngFloatRange(1.3f, 2f, 0.05f, 1.65f);
    }

    // Cala Maria ----------------------------------------------------------

    private static LevelProperties.FlyingMermaid.State MermaidState(Level.Mode mode, int index) {
        return State<LevelProperties.FlyingMermaid.State>(mode, typeof(LevelProperties.FlyingMermaid), index);
    }

    private static string PrettyMermaid(LevelProperties.FlyingMermaid.Pattern pattern) {
        switch (pattern) {
            case LevelProperties.FlyingMermaid.Pattern.Yell:
                return "Ghosts";
            case LevelProperties.FlyingMermaid.Pattern.Summon:
                return "Summon";
            case LevelProperties.FlyingMermaid.Pattern.Fish:
                return "Fish";
            case LevelProperties.FlyingMermaid.Pattern.Zap:
                return "Zap";
            case LevelProperties.FlyingMermaid.Pattern.Eel:
                return "Eel";
            case LevelProperties.FlyingMermaid.Pattern.Bubble:
                return "Bubble";
            case LevelProperties.FlyingMermaid.Pattern.HeadBlast:
                return "Head Blast";
            case LevelProperties.FlyingMermaid.Pattern.BubbleHeadBlast:
                return "Bubble + Head Blast";
            default:
                return pattern.ToString();
        }
    }

    private static RngOption[] MermaidCycleOptions(Level.Mode mode, int stateIndex) {
        try {
            LevelProperties.FlyingMermaid.State state = MermaidState(mode, stateIndex);
            if (state == null || state.patterns == null || state.patterns.Length < 2) {
                return new RngOption[0];
            }
            string[] labels = new string[state.patterns.Length];
            for (int i = 0; i < labels.Length; i++) {
                labels[i] = PrettyMermaid(state.patterns[i]);
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>The two cyclic summon orders. Rotations are equivalent because the
    /// companion First Summon pick chooses where the cycle begins.</summary>
    private static RngOption[] MermaidSummonOrderOptions() {
        return Fixed("Pufferfish / Seahorse / Turtle", "Turtle / Seahorse / Pufferfish");
    }

    private static RngOption[] MermaidSummonStartOptions(int orderIndex) {
        string[] order = MermaidSummonNames(orderIndex);
        return order == null ? new RngOption[0] : NamedOptions(order);
    }

    private static string[] MermaidSummonNames(int orderIndex) {
        switch (orderIndex) {
            case 0:
                return new[] { "Pufferfish", "Seahorse", "Turtle" };
            case 1:
                return new[] { "Turtle", "Seahorse", "Pufferfish" };
            default:
                return null;
        }
    }

    private static RngOption[] MermaidPinkOptions(Level.Mode mode) {
        try {
            LevelProperties.FlyingMermaid.State state = MermaidState(mode, 0);
            if (state == null) {
                return new RngOption[0];
            }
#if v1_2 || v1_3
            string value = state.spreadshotFish.spreadshotPinkString;
#else
            // the 1.0~1.1 build group compiles against the 1.0 API, where the field does
            // not exist yet - resolve it reflectively so 1.1 still gets the setting
            FieldInfo pinkField = FindField(typeof(LevelProperties.FlyingMermaid.SpreadshotFish), "spreadshotPinkString");
            string value = pinkField == null ? null : (string)pinkField.GetValue(state.spreadshotFish);
#endif
            if (string.IsNullOrEmpty(value)) {
                return new RngOption[0];
            }
            string[] parts = value.Split(new[] { ',' });
            string[] labels = new string[parts.Length];
            for (int i = 0; i < labels.Length; i++) {
                string entry = parts[i].Trim();
                labels[i] = entry.Length > 0 && entry[0] == 'P' ? "Parry" : "Regular";
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] MermaidStringListOptions(Level.Mode mode, Func<LevelProperties.FlyingMermaid.State, string[]> pick) {
        try {
            LevelProperties.FlyingMermaid.State state = MermaidState(mode, 0);
            if (state == null) {
                return new RngOption[0];
            }
            return NamedOptions(pick(state));
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] MermaidPufferfishStartOptions(Level.Mode mode, int patternIndex) {
        try {
            LevelProperties.FlyingMermaid.State state = MermaidState(mode, 0);
            if (state == null || patternIndex < 0 || patternIndex >= state.pufferfish.spawnString.Length) {
                return new RngOption[0];
            }
            string[] entries = state.pufferfish.spawnString[patternIndex].Split(new[] { ',' });
            for (int i = 0; i < entries.Length; i++) {
                entries[i] = entries[i].Trim();
            }
            return NamedOptions(entries);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] MermaidRangeOptions(Level.Mode mode, Func<LevelProperties.FlyingMermaid.State, MinMax> pick) {
        try {
            LevelProperties.FlyingMermaid.State state = MermaidState(mode, 0);
            if (state == null) {
                return new RngOption[0];
            }
            MinMax range = pick(state);
            List<RngOption> options = new List<RngOption>();
            // MinMax.RandomInt uses Random.Range(min, max), whose upper bound is exclusive.
            for (int value = (int)range.min; value < (int)range.max; value++) {
                options.Add(new RngOption(value.ToString(), options.Count));
            }
            return options.ToArray();
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngFloatRange MermaidPillarDelayRange(Level.Mode mode) {
        try {
            LevelProperties.FlyingMermaid.State state = MermaidState(mode, 0);
            if (state != null) {
                MinMax range = state.coral.yellowSpawnDelayRange;
                return new RngFloatRange(range.min, range.max, 0.05f, (range.min + range.max) / 2f);
            }
        } catch (Exception) {
        }
        return new RngFloatRange(2.5f, 4.5f, 0.05f, 3.5f);
    }

    // King Dice ------------------------------------------------------------

    private static LevelProperties.DicePalaceRabbit.State DiceState(Level.Mode mode) {
        return State<LevelProperties.DicePalaceRabbit.State>(mode, typeof(LevelProperties.DicePalaceRabbit), 0);
    }

    private static RngOption[] DiceRabbitCycleOptions(Level.Mode mode) {
        try {
            LevelProperties.DicePalaceRabbit.State state = DiceState(mode);
            if (state == null || state.patterns == null || state.patterns.Length < 2) {
                return new RngOption[0];
            }
            string[] labels = new string[state.patterns.Length];
            for (int i = 0; i < labels.Length; i++) {
                labels[i] = state.patterns[i] == LevelProperties.DicePalaceRabbit.Pattern.MagicParry ? "Parry" : "Wand";
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static LevelProperties.DicePalaceRoulette.State RouletteState(Level.Mode mode) {
        return State<LevelProperties.DicePalaceRoulette.State>(mode, typeof(LevelProperties.DicePalaceRoulette), 0);
    }

    private static RngOption[] DiceRouletteCycleOptions(Level.Mode mode) {
        try {
            LevelProperties.DicePalaceRoulette.State state = RouletteState(mode);
            if (state == null || state.patterns == null || state.patterns.Length < 2) {
                return new RngOption[0];
            }
            string[] labels = new string[state.patterns.Length];
            for (int i = 0; i < labels.Length; i++) {
                labels[i] = state.patterns[i] == LevelProperties.DicePalaceRoulette.Pattern.Twirl ? "Twirl" : "Marble";
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] DiceChipsOptions(Level.Mode mode) {
        try {
            LevelProperties.DicePalaceChips.State state = State<LevelProperties.DicePalaceChips.State>(mode, typeof(LevelProperties.DicePalaceChips), 0);
            if (state == null) {
                return new RngOption[0];
            }
            return NamedOptions(state.chips.chipAttackString);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    internal static bool DominoAvailable(Level.Mode mode) {
#if v1_0
        // The original Simple state has empty attack strings and zero projectile speeds.
        return mode != Level.Mode.Easy;
#else
        return true;
#endif
    }

    private static LevelProperties.DicePalaceDomino.State DominoState(Level.Mode mode) {
        return State<LevelProperties.DicePalaceDomino.State>(mode, typeof(LevelProperties.DicePalaceDomino), 0);
    }

    private static RngOption[] DominoDiamondOptions(Level.Mode mode,
        Func<LevelProperties.DicePalaceDomino.BouncyBall, string> pattern, Converter<string, string> label) {
        var state = DominoState(mode);
        if (state == null) return new RngOption[0];
        return NamedOptions(Array.ConvertAll(pattern(state.bouncyBall).Split(','), label));
    }

    private static RngFloatRange DominoRecoveryRange(Level.Mode mode, bool diamond) {
        var state = DominoState(mode);
        if (state == null) return default(RngFloatRange);
        MinMax delay = diamond ? state.bouncyBall.attackDelayRange : state.boomerang.attackDelayRange;
        return new RngFloatRange(delay.min, delay.max, 0.01f, (delay.min + delay.max) / 2f);
    }

    private static RngOption[] DiceMemoryRows(Level.Mode mode, Func<LevelProperties.DicePalaceFlyingMemory.State, string[]> pick) {
        try {
            LevelProperties.DicePalaceFlyingMemory.State state = State<LevelProperties.DicePalaceFlyingMemory.State>(mode, typeof(LevelProperties.DicePalaceFlyingMemory), 0);
            if (state == null) {
                return new RngOption[0];
            }
            return NamedOptions(pick(state));
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] DiceStringSplitOptions(Level.Mode mode, Func<LevelProperties.DicePalaceCigar.State, string> pick) {
        try {
            LevelProperties.DicePalaceCigar.State state = State<LevelProperties.DicePalaceCigar.State>(mode, typeof(LevelProperties.DicePalaceCigar), 0);
            if (state == null) {
                return new RngOption[0];
            }
            string value = pick(state);
            if (string.IsNullOrEmpty(value)) {
                return new RngOption[0];
            }
            return NamedOptions(value.Split(new[] { ',' }));
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] DiceMemoryFirstRow(Level.Mode mode, Func<LevelProperties.DicePalaceFlyingMemory.State, string[]> pick) {
        return DiceMemoryRowOptions(mode, 0, pick);
    }

    private static RngOption[] DiceMemoryRowOptions(Level.Mode mode, int rowIndex,
        Func<LevelProperties.DicePalaceFlyingMemory.State, string[]> pick) {
        try {
            LevelProperties.DicePalaceFlyingMemory.State state = State<LevelProperties.DicePalaceFlyingMemory.State>(
                mode, typeof(LevelProperties.DicePalaceFlyingMemory), 0);
            if (state == null) {
                return new RngOption[0];
            }
            string[] rows = pick(state);
            if (rows == null || rowIndex < 0 || rowIndex >= rows.Length) {
                return new RngOption[0];
            }
            string[] entries = rows[rowIndex].Split(new[] { ',' });
            for (int i = 0; i < entries.Length; i++) {
                entries[i] = entries[i].Trim();
            }
            return NamedOptions(entries);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngFloatRange DiceMemoryShotDelayRange(Level.Mode mode) {
        try {
            LevelProperties.DicePalaceFlyingMemory.State state = State<LevelProperties.DicePalaceFlyingMemory.State>(
                mode, typeof(LevelProperties.DicePalaceFlyingMemory), 0);
            if (state != null) {
                MinMax range = state.stuffedToy.shotDelayRange;
                return new RngFloatRange(range.min, range.max, 0.05f, (range.min + range.max) / 2f);
            }
        } catch (Exception) {
        }
        return new RngFloatRange(1.4f, 3.3f, 0.05f, 2.35f);
    }

#if v1_3
    // Esther Winchester -----------------------------------------------------

    private static readonly Dictionary<Level.Mode, LevelProperties.FlyingCowboy.State[]> CowboyStatesCache =
        new Dictionary<Level.Mode, LevelProperties.FlyingCowboy.State[]>();

    private static LevelProperties.FlyingCowboy.State[] CowboyStatesFor(Level.Mode mode) {
        LevelProperties.FlyingCowboy.State[] states;
        if (CowboyStatesCache.TryGetValue(mode, out states)) {
            return states;
        }
        try {
            LevelProperties.FlyingCowboy properties = LevelProperties.FlyingCowboy.GetMode(mode);
            states = (LevelProperties.FlyingCowboy.State[])FindField(
                typeof(LevelProperties.FlyingCowboy), "states").GetValue(properties);
        } catch (Exception) {
            states = new LevelProperties.FlyingCowboy.State[0];
        }
        CowboyStatesCache[mode] = states;
        return states;
    }

    private static LevelProperties.FlyingCowboy.State CowboyState(Level.Mode mode, int index) {
        LevelProperties.FlyingCowboy.State[] states = CowboyStatesFor(mode);
        return index >= 0 && index < states.Length ? states[index] : null;
    }

    private static RngSpot CowboyCompound(string id, string startId, string group, string label,
        Func<Level.Mode, RngOption[]> options, Func<Level.Mode, int, RngOption[]> startOptions,
        string hint, Func<Level.Mode, bool> available = null) {
        RngSpot spot = new RngSpot(id, group, label, RngShape.Choice, true, false, options, hint) {
            CompoundWith = startId,
            Badge = RngBadgeKind.Order,
            CompoundStartOptions = startOptions,
            CompoundPrimaryLabel = "Pattern",
            CompoundSecondaryLabel = "Start at",
            Available = available
        };
        return spot;
    }

    private static RngSpot CowboySecondary(string id, string group, string label, Func<Level.Mode, bool> available) {
        return new RngSpot(id, group, label + " Entry", RngShape.Choice, true, false,
            mode => new RngOption[0], null) {
            CompoundSecondary = true,
            Available = available
        };
    }

    private static RngSpot CowboyStartPool(string id, string group, string label,
        Func<Level.Mode, RngOption[]> options, string hint, bool preIncrement, Func<Level.Mode, bool> available) {
        return new RngSpot(id, group, label, RngShape.StartPool, true, preIncrement, options, hint) {
            Available = available
        };
    }

    private static RngSpot CowboyFloat(string id, string group, string label,
        Func<Level.Mode, RngFloatRange> range, string hint, Func<Level.Mode, bool> available) {
        return new RngSpot(id, group, label, RngShape.Float, true, range, hint) {
            PerEvent = true,
            Available = available
        };
    }

    private static RngSpot CowboyChoice(string id, string group, string label,
        Func<Level.Mode, RngOption[]> options, string hint, Func<Level.Mode, bool> available) {
        return new RngSpot(id, group, label, RngShape.Choice, true, false, options, hint) {
            PerEvent = true,
            Available = available
        };
    }

    private static RngSpot CowboyOnceChoice(string id, string group, string label,
        Func<Level.Mode, RngOption[]> options, string hint, Func<Level.Mode, bool> available) {
        return new RngSpot(id, group, label, RngShape.Choice, true, false, options, hint) {
            PerEvent = true,
            Badge = RngBadgeKind.Once,
            OncePerFight = true,
            Available = available
        };
    }

    private static RngOption[] CowboyPatternOptions(Level.Mode mode, int stateIndex,
        Func<LevelProperties.FlyingCowboy.State, string[]> pick) {
        try {
            LevelProperties.FlyingCowboy.State state = CowboyState(mode, stateIndex);
            string[] rows = state == null ? null : pick(state);
            if (rows == null) {
                return new RngOption[0];
            }
            RngOption[] options = new RngOption[rows.Length];
            for (int i = 0; i < rows.Length; i++) {
                options[i] = new RngOption(CowboyRowLabel(rows[i]), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] CowboyRowOptions(Level.Mode mode, int stateIndex,
        Func<LevelProperties.FlyingCowboy.State, string[]> pick) {
        return CowboyPatternOptions(mode, stateIndex, pick);
    }

    private static RngOption[] CowboyFirstRowOptions(Level.Mode mode, int stateIndex,
        Func<LevelProperties.FlyingCowboy.State, string[]> pick, Func<string, string> label) {
        return CowboyCompoundStartOptions(mode, stateIndex, pick, 0, label, null);
    }

    private static RngOption[] CowboyBeanPositionPatternOptions(Level.Mode mode) {
        try {
            LevelProperties.FlyingCowboy.State state = CowboyState(mode, 2);
            string[] rows = state == null ? null : state.sausageRun.beansPositionString;
            if (rows == null) {
                return new RngOption[0];
            }
            return SetOptions(rows.Length);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] CowboyCompoundStartOptions(Level.Mode mode, int stateIndex,
        Func<LevelProperties.FlyingCowboy.State, string[]> pick, int rowIndex,
        Func<string, string> label, Func<string, bool> selectable) {
        try {
            LevelProperties.FlyingCowboy.State state = CowboyState(mode, stateIndex);
            string[] rows = state == null ? null : pick(state);
            if (rows == null || rowIndex < 0 || rowIndex >= rows.Length) {
                return new RngOption[0];
            }
            string[] entries = rows[rowIndex].Split(new[] { ',' });
            RngOption[] options = new RngOption[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                string entry = entries[i].Trim();
                bool canSelect = selectable == null || selectable(entry);
                options[i] = new RngOption(label(entry), i, canSelect);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] CowboySingleOptions(Level.Mode mode, int stateIndex,
        Func<LevelProperties.FlyingCowboy.State, string> pick, Func<string, string> label) {
        try {
            LevelProperties.FlyingCowboy.State state = CowboyState(mode, stateIndex);
            string value = state == null ? null : pick(state);
            if (string.IsNullOrEmpty(value)) {
                return new RngOption[0];
            }
            string[] entries = value.Split(new[] { ',' });
            RngOption[] options = new RngOption[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                options[i] = new RngOption(label(entries[i].Trim()), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngFloatRange CowboyFloatRange(Level.Mode mode, int stateIndex,
        Func<LevelProperties.FlyingCowboy.State, MinMax> pick) {
        try {
            LevelProperties.FlyingCowboy.State state = CowboyState(mode, stateIndex);
            if (state != null) {
                MinMax range = pick(state);
                return new RngFloatRange(range.min, range.max, 0.05f, (range.min + range.max) / 2f);
            }
        } catch (Exception) {
        }
        return new RngFloatRange(0f, 1f, 0.05f, 0.5f);
    }

    private static RngOption[] CowboyCountOptions(Level.Mode mode, int stateIndex,
        Func<LevelProperties.FlyingCowboy.State, MinMax> pick) {
        try {
            LevelProperties.FlyingCowboy.State state = CowboyState(mode, stateIndex);
            if (state == null) {
                return new RngOption[0];
            }
            MinMax range = pick(state);
            int min = (int)range.min;
            int max = (int)range.max;
            RngOption[] options = new RngOption[Math.Max(0, max - min)];
            for (int i = 0; i < options.Length; i++) {
                options[i] = new RngOption((min + i).ToString(), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] CowboyPhase2PatternOptions(Level.Mode mode) {
        try {
            LevelProperties.FlyingCowboy.State state = CowboyState(mode, 1);
            if (state == null || state.patterns == null) {
                return new RngOption[0];
            }
            RngOption[] options = new RngOption[state.patterns.Length];
            for (int i = 0; i < options.Length; i++) {
                options[i] = new RngOption(
                    state.patterns[i] == LevelProperties.FlyingCowboy.Pattern.Vacuum ? "Vacuum" : "Ricochet", i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string CowboyRowLabel(string row) {
        string[] entries = row.Split(new[] { ',' });
        for (int i = 0; i < entries.Length; i++) {
            entries[i] = entries[i].Trim();
        }
        return string.Join(" ", entries);
    }

    private static string CowboyNumberLabel(string value) {
        return value;
    }

    private static string CowboyCartLabel(string value) {
        switch (value) {
            case "S":
                return "Snake";
            case "B":
                return "Beam";
            case "M":
                return "Hide";
            default:
                return value;
        }
    }

    private static string CowboyParryLabel(string value) {
        return value == "P" ? "Parry" : "Regular";
    }

    private static string CowboyDebrisTypeLabel(string value) {
        switch (value) {
            case "1":
                return "Large";
            case "2":
                return "Medium";
            case "3":
                return "Small";
            default:
                return value;
        }
    }

    private static string CowboyBirdLandingLabel(string value) {
        return value;
    }

    private static string CowboyCurveLabel(string value) {
        string[] parts = value.Split(new[] { ':' });
        if (parts.Length == 2) {
            string side = parts[0] == "B" ? "Bottom" : parts[0] == "T" ? "Top" : parts[0];
            return side + " " + parts[1];
        }
        return value;
    }

    private static string CowboyBeanPositionLabel(string value) {
        string[] parts = value.Split(new[] { ':' });
        if (parts.Length == 2) {
            return parts[0] + " / " + (parts[1] == "U" ? "Up" : "Down");
        }
        return value;
    }

    // Glumstone The Giant -------------------------------------------------

    private static LevelProperties.OldMan.State OldManState(Level.Mode mode, int index) {
        return State<LevelProperties.OldMan.State>(mode, typeof(LevelProperties.OldMan), index);
    }

    private static RngOption[] OldManCauldronHeightOptions(Level.Mode mode) {
        string[] rows = OldManState(mode, 0)?.spitAttack?.spitString;
        if (rows == null) {
            return new RngOption[0];
        }
        var options = new RngOption[rows.Length];
        for (int i = 0; i < rows.Length; i++) {
            options[i] = new RngOption(Array.ConvertAll(rows[i].Split(','), entry => entry.Trim()), i);
        }
        return options;
    }

    private static RngOption[] OldManCauldronParryOptions(Level.Mode mode) {
        return OldManParryOptions(OldManState(mode, 0)?.spitAttack?.spitParryString);
    }

    private static RngOption[] OldManGeeseOptions(Level.Mode mode) {
        string[] rows = OldManState(mode, 0)?.gooseAttack?.gooseSpawnString;
        if (rows == null || rows.Length == 0) return new RngOption[0];

        // Regular and Expert each contain two identical copies of the same cycle.
        string[] cycle = rows[0].Split(',');
        var options = new RngOption[cycle.Length];
        for (int i = 0; i < cycle.Length; i++) {
            string[] fields = cycle[i].Trim().Split(':');
            string type = fields[1];
            switch (type) {
                case "B": type = "Background"; break;
                case "M": type = "Small"; break;
                case "C": type = "Normal"; break;
                case "F": type = "Foreground"; break;
            }
            options[i] = new RngOption(new[] { type, fields[2], fields[0] + "s" }, i);
        }
        return options;
    }

    private static RngOption[] OldManParryOptions(string pattern) {
        if (string.IsNullOrEmpty(pattern)) {
            return new RngOption[0];
        }
        string[] cycle = pattern.Split(',');
        var options = new RngOption[cycle.Length];
        for (int i = 0; i < cycle.Length; i++) {
            options[i] = new RngOption(cycle[i].Trim() == "P" ? "Parry" : "Normal", i);
        }
        return options;
    }

    private static RngFloatRange OldManSpawnRange(MinMax range) {
        return new RngFloatRange(range.min, range.max, 0.01f, (range.min + range.max) * 0.5f);
    }

    private static RngOption[] OldManClimberOptions(Level.Mode mode) {
        string[] entries = FlattenedEntries(OldManState(mode, 0).climberGnomes.gnomePositionStrings);
        var options = new RngOption[entries.Length];
        for (int i = 0; i < entries.Length; i++) {
            int position = int.Parse(entries[i], CultureInfo.InvariantCulture);
            // climberXPosition runs in left/right pairs, opposite the platform array order.
            string platform = PrettyPlatformIndex((4 - position / 2).ToString(CultureInfo.InvariantCulture));
            options[i] = new RngOption(new[] { platform, position % 2 == 0 ? "Left Side" : "Right Side" }, i);
        }
        return options;
    }

    private static string OldManGroundName(int slot) {
        return OldManGroundNames[Array.IndexOf(OldManGroundSlots, slot)];
    }

    private static RngOption[] OldManGroundOptions(Level.Mode mode) {
        string[] entries = FlattenedEntries(OldManState(mode, 0).turret.appearOrder);
        return NamedOptions(Array.ConvertAll(entries, value => OldManGroundName(int.Parse(value, CultureInfo.InvariantCulture))));
    }

    internal static string OldManGroundPatternId(int slot, bool parry) {
        return "OldMan/Phase1/" + (parry ? "GroundParry" : "GroundShot") + slot.ToString(CultureInfo.InvariantCulture);
    }

    private static RngSpot OldManGroundPattern(int slot, bool parry) {
        string label = "Ground Gnome " + (parry ? "Parry" : "Shot") + " Pattern — " + OldManGroundName(slot);
        return new RngSpot(OldManGroundPatternId(slot, parry), "Phase 1", label, RngShape.StartPool, true, true,
            mode => {
                var turret = OldManState(mode, 0).turret;
                if (parry) {
                    return NamedOptions(Array.ConvertAll(FlattenedEntries(turret.pinkShotString),
                        letter => letter == "P" ? "Parry" : "Normal"));
                }
                return NamedOptions(Array.ConvertAll(FlattenedEntries(turret.attackString),
                    angle => OldManShotDirection(slot, int.Parse(angle, CultureInfo.InvariantCulture))));
            },
            parry ? "Advances when a shot is fired. The next gnome here continues the same cycle."
                  : "Advances when an attack begins. The next gnome here continues the same cycle. Outer positions redirect outward shots inward.") {
            Available = mode => !parry || mode == Level.Mode.Easy
        };
    }

    private static string OldManShotDirection(int slot, int angle) {
        if (angle == 0) return "Straight Up";
        // The outer spike objects have dontShootLeft and dontShootRight respectively.
        if ((slot == 2 && angle <= 180) || (slot == 18 && angle > 180)) angle = 360 - angle;
        return angle <= 180 ? "Left " + angle + "°" : "Right " + (360 - angle) + "°";
    }

    private static string LegacyGnomeSetLabel(int set) {
        return "Random within Set " + (set + 1) + " (previous selection)";
    }

    internal static string[] OldManGnomeRows(Level.Mode mode, string id) {
        var gnomes = OldManState(mode, 1)?.dwarf;
        if (gnomes == null) return new string[0];
        if (id == OldManGnomePosition) return gnomes.arcAttackPosString;
        if (id == OldManGnomeDelay) return gnomes.arcAttackDelayString;
        return gnomes.arcShootHeightString;
    }

    private static RngOption[] OldManGnomeOptions(Level.Mode mode, string id) {
        string[] rows = OldManGnomeRows(mode, id);
        if (id == OldManGnomeDelay) return OldManDelayOptions(rows);
        string[] entries = FlattenedEntries(rows);
        if (id == OldManGnomePosition) {
            for (int i = 0; i < entries.Length; i++) {
                entries[i] = (int.Parse(entries[i], CultureInfo.InvariantCulture) + 1).ToString();
            }
        }
        return NamedOptions(entries);
    }

    private static RngSpot OldManSide(string id, string label, string hint) {
        return new RngSpot(id, "Phase 3", label, RngShape.Choice, true, false,
            mode => Fixed("Left", "Right"), hint) {
            PerEvent = true, OncePerFight = true, Badge = RngBadgeKind.Once, Available = mode => mode != Level.Mode.Easy
        };
    }

    private static RngSpot OldManStomachCycle(string id, string label, Func<Level.Mode, RngOption[]> options, string hint) {
        return new RngSpot(id, "Phase 3", label, RngShape.StartPool, true, true,
            mode => OldManState(mode, 2) == null ? new RngOption[0] : options(mode), hint) {
            Available = mode => mode != Level.Mode.Easy
        };
    }

    private static RngOption[] OldManDelayOptions(string[] rows) {
        return NamedOptions(Array.ConvertAll(FlattenedEntries(rows), value => value + "s"));
    }

    private static RngOption[] OldManTargetOptions(Level.Mode mode) {
        string[] rows = OldManState(mode, 2)?.gnomeLeader?.shotPlatformString;
        if (rows == null) return new RngOption[0];
        string[] names = { "Far Left", "Left", "Middle", "Right", "Far Right" };
        var options = new RngOption[rows.Length];
        for (int i = 0; i < rows.Length; i++) {
            options[i] = new RngOption(Array.ConvertAll(rows[i].Split(','),
                slot => names[int.Parse(slot, CultureInfo.InvariantCulture)]), i);
        }
        return options;
    }

    private static string PrettyOldMan(LevelProperties.OldMan.Pattern pattern) {
        switch (pattern) {
            case LevelProperties.OldMan.Pattern.Spit:
                return "Cauldron";
            case LevelProperties.OldMan.Pattern.Duck:
                return "Geese";
            case LevelProperties.OldMan.Pattern.Camel:
                return "Bear";
            default:
                return pattern.ToString();
        }
    }

    private static RngOption[] OldManCycleOptions(Level.Mode mode, int stateIndex) {
        try {
            LevelProperties.OldMan.State state = OldManState(mode, stateIndex);
            if (state == null || state.patterns == null || state.patterns.Length < 2) {
                return new RngOption[0];
            }
            RngOption[] options = new RngOption[state.patterns.Length];
            for (int i = 0; i < options.Length; i++) {
                bool selectable = state.patterns[i] != LevelProperties.OldMan.Pattern.Camel;
                options[i] = new RngOption(PrettyOldMan(state.patterns[i]), i, selectable);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] OldManPlatformRemovalOptions(Level.Mode mode) {
        try {
            LevelProperties.OldMan.State state = OldManState(mode, 0);
            if (state == null || state.platforms.removeOrder == null) {
                return new RngOption[0];
            }
            string[] rows = state.platforms.removeOrder;
            RngOption[] options = new RngOption[rows.Length];
            for (int i = 0; i < rows.Length; i++) {
                string[] indexes = rows[i].Split(new[] { ',' });
                string[] labels = new string[indexes.Length];
                for (int j = 0; j < indexes.Length; j++) {
                    labels[j] = PrettyPlatformIndex(indexes[j].Trim());
                }
                options[i] = new RngOption(labels, i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] OldManPlatformMovementOptions(Level.Mode mode) {
        try {
            LevelProperties.OldMan.State state = OldManState(mode, 0);
            if (state == null || state.platforms.moveOrder == null) {
                return new RngOption[0];
            }
            string[] entries = FlattenedEntries(state.platforms.moveOrder);
            RngOption[] options = new RngOption[entries.Length];
            for (int i = 0; i < options.Length; i++) {
                options[i] = new RngOption(PrettyPlatformMovementEntry(entries[i]), i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string PrettyPlatformMovementEntry(string entry) {
        string[] indexes = entry.Split(new[] { '-' });
        string[] labels = new string[indexes.Length];
        for (int i = 0; i < indexes.Length; i++) {
            labels[i] = PrettyPlatformIndex(indexes[i].Trim());
        }
        return string.Join(" + ", labels);
    }

    private static RngFloatRange OldManPlatformMovementDelayRange(Level.Mode mode) {
        try {
            LevelProperties.OldMan.State state = OldManState(mode, 0);
            if (state != null) {
                MinMax range = state.platforms.delayRange;
                return new RngFloatRange(range.min, range.max, 0.05f, (range.min + range.max) / 2f);
            }
        } catch (Exception) {
        }
        switch (mode) {
            case Level.Mode.Easy:
                return new RngFloatRange(1.7f, 2.3f, 0.05f, 2f);
            case Level.Mode.Hard:
                return new RngFloatRange(1.6f, 2.2f, 0.05f, 1.9f);
            default:
                return new RngFloatRange(1.8f, 2.4f, 0.05f, 2.1f);
        }
    }

    private static string PrettyPlatformIndex(string index) {
        // Platform indexes run right-to-left in the game's platform array.
        switch (index) {
            case "0":
                return "Right";
            case "1":
                return "Mid-Right";
            case "2":
                return "Middle";
            case "3":
                return "Mid-Left";
            case "4":
                return "Left";
            default:
                return index;
        }
    }

    private static RngOption[] OldManFlattenedOptions(Level.Mode mode, Func<LevelProperties.OldMan.State, string[]> pick) {
        try {
            LevelProperties.OldMan.State state = OldManState(mode, 1);
            if (state == null) {
                return new RngOption[0];
            }
            string[] entries = FlattenedEntries(pick(state));
            string[] labels = new string[entries.Length];
            for (int i = 0; i < labels.Length; i++) {
                switch (entries[i]) {
                    case "0":
                        labels[i] = "Bottom";
                        break;
                    case "1":
                        labels[i] = "Middle";
                        break;
                    case "2":
                        labels[i] = "Top";
                        break;
                    default:
                        labels[i] = entries[i];
                        break;
                }
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    /// <summary>Flattens the game's main/sub PatternString data into one ordered entry
    /// list (the row order, then the entries inside each row).</summary>
    private static string[] FlattenedEntries(string[] rows) {
        List<string> entries = new List<string>();
        foreach (string row in rows) {
            foreach (string part in row.Split(new[] { ',' })) {
                entries.Add(part.Trim());
            }
        }
        return entries.ToArray();
    }

    // Mortimer Freeze -------------------------------------------------------

    private static LevelProperties.SnowCult.State SnowState(Level.Mode mode, int index) {
        return State<LevelProperties.SnowCult.State>(mode, typeof(LevelProperties.SnowCult), index);
    }

    private static string PrettySnow(LevelProperties.SnowCult.Pattern pattern) {
        switch (pattern) {
            case LevelProperties.SnowCult.Pattern.Quad:
                return "Cones";
            case LevelProperties.SnowCult.Pattern.Block:
                return "Whale";
            case LevelProperties.SnowCult.Pattern.SeriesShot:
                return "Cards";
            case LevelProperties.SnowCult.Pattern.Mouth:
                return "Mouth";
            case LevelProperties.SnowCult.Pattern.Switch:
                return "Switch";
            case LevelProperties.SnowCult.Pattern.Eye:
                return "Eye";
            case LevelProperties.SnowCult.Pattern.Shard:
                return "Shards";
            default:
                return pattern.ToString();
        }
    }

    private static RngOption[] SnowCycleOptions(Level.Mode mode, int stateIndex, bool conesOnly) {
        try {
            LevelProperties.SnowCult.State state = SnowState(mode, stateIndex);
            if (state == null || state.patterns == null || state.patterns.Length < 2) {
                return new RngOption[0];
            }
            RngOption[] options = new RngOption[state.patterns.Length];
            for (int i = 0; i < options.Length; i++) {
                bool selectable = !conesOnly || state.patterns[i] == LevelProperties.SnowCult.Pattern.Quad;
                options[i] = new RngOption(PrettySnow(state.patterns[i]), i, selectable);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string SnowSeconds(string value) => value + "s";
    private static string SnowDegrees(string value) => value + "°";
    private static string SnowPink(string value) => value == "P" ? "Parry" : "Normal";
    private static string PrettySnowOrientation(string value) => value == "U" ? "Upright" : "Upside Down";
    private static string PrettySnowBatSide(string value) => value == "S" ? "Same Side" : "Opposite Side";
    private static string SnowCube(string value) => value == "S" ? "Small" : value == "M" ? "Medium" : "Large";

    private static LevelProperties.SnowCult.Snowball SnowBats(Level.Mode mode) {
        return SnowState(mode, mode == Level.Mode.Easy ? 2 : 1).snowball;
    }

    private static RngOption[] SnowConeDirections(Level.Mode mode) {
        // All four cones share the same direction rule within each vanilla row.
        string[] rows = SnowState(mode, 0).quadShot.hazardDirectionString;
        var labels = new string[rows.Length];
        for (int i = 0; i < rows.Length; i++) {
            labels[i] = SnowDirection(rows[i].Split(',')[0].Trim());
        }
        return NamedOptions(labels);
    }

    private static string SnowDirection(string value) {
        switch (value) {
            case "F": return "Toward Center";
            case "P": return "Toward Player";
            case "L": return "Left";
            case "R": return "Right";
            default: return value;
        }
    }

    private static string PrettySnowBatPosition(string value) {
        switch (value) {
            case "0": return "Lower Outer";
            case "1": return "Lower Inner";
            case "2": return "Upper Inner";
            case "3": return "Upper Outer";
            default: return value;
        }
    }

    private static RngOption[] SnowEntries(string csv, Func<string, string> format = null) {
        return SnowEntries(new[] { csv }, format);
    }

    private static RngOption[] SnowEntries(string[] rows, Func<string, string> format = null) {
        string[] entries = FlattenedEntries(rows);
        if (format != null) {
            for (int i = 0; i < entries.Length; i++) entries[i] = format(entries[i]);
        }
        return NamedOptions(entries);
    }

    private static RngOption[] SnowRows(string[] rows, Func<string, string> format = null) {
        var options = new RngOption[rows.Length];
        for (int i = 0; i < rows.Length; i++) {
            string[] columns = rows[i].Split(',');
            for (int j = 0; j < columns.Length; j++) {
                string entry = columns[j].Trim();
                columns[j] = format == null ? entry : format(entry);
            }
            options[i] = new RngOption(columns, i);
        }
        return options;
    }

    private static RngFloatRange SnowEyeRange(Level.Mode mode) {
        MinMax range = SnowState(mode, 2).eyeAttack.initialBeamDelay;
        return new RngFloatRange(range.min, range.max, 0.01f, (range.min + range.max) / 2f);
    }

    private static RngOption[] SnowYetiOptions(Level.Mode mode, int stateIndex) {
        try {
            LevelProperties.SnowCult.State state = SnowState(mode, stateIndex);
            if (state == null) {
                return new RngOption[0];
            }
            string value = state.yeti.yetiPatternString;
            if (string.IsNullOrEmpty(value)) {
                return new RngOption[0];
            }
            string[] entries = value.Split(new[] { ',' });
            string[] labels = new string[entries.Length];
            for (int i = 0; i < labels.Length; i++) {
                switch (entries[i].Trim()) {
                    case "S":
                        labels[i] = "Dash";
                        break;
                    case "J":
                        labels[i] = "Jump";
                        break;
                    case "L":
                        labels[i] = "Snowball";
                        break;
                    case "P":
                        labels[i] = "Ice Pillar";
                        break;
                    default:
                        labels[i] = entries[i].Trim();
                        break;
                }
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    // The Howling Aces ------------------------------------------------------

    private static LevelProperties.Airplane.State AirState(Level.Mode mode) {
        return State<LevelProperties.Airplane.State>(mode, typeof(LevelProperties.Airplane), 0);
    }

    private static RngFloatRange AirDelayRange(Level.Mode mode) {
        try {
            LevelProperties.Airplane.State state = AirState(mode);
            if (state != null) {
                MinMax range = state.main.attackDelayRange;
                return new RngFloatRange(range.min, range.max, 0.05f, (range.min + range.max) / 2f);
            }
        } catch (Exception) {
        }
        return new RngFloatRange(2f, 3.5f, 0.05f, 2.75f);
    }

    /// <summary>Letter labels for one of the plane's single-string cycles. The letters
    /// are looked up in a two-entry map (letter -> label) so each cycle names its own
    /// family (attack types, sides, regular/parry timing).</summary>
    private static RngOption[] AirLetterOptions(Level.Mode mode, string value, string firstLetter, string firstLabel, string secondLetter, string secondLabel) {
        try {
            if (string.IsNullOrEmpty(value)) {
                return new RngOption[0];
            }
            string[] parts = value.Split(new[] { ',' });
            string[] labels = new string[parts.Length];
            for (int i = 0; i < parts.Length; i++) {
                string letter = parts[i].Trim();
                labels[i] = letter == firstLetter ? firstLabel
                    : letter == secondLetter ? secondLabel
                    : letter;
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] AirAttackTypeOptions(Level.Mode mode) {
        LevelProperties.Airplane.State state = AirState(mode);
        return state == null ? new RngOption[0]
            : AirLetterOptions(mode, state.main.attackType, "P", "Parachute", "T", "Cat");
    }

    private static RngOption[] AirSideOptions(Level.Mode mode) {
        LevelProperties.Airplane.State state = AirState(mode);
        return state == null ? new RngOption[0]
            : AirLetterOptions(mode, state.parachute.sideString, "L", "Left", "R", "Right");
    }

    private static RngOption[] AirPinkOptions(Level.Mode mode) {
        try {
            LevelProperties.Airplane.State state = AirState(mode);
            if (state == null) {
                return new RngOption[0];
            }
            string[] labels = new string[FlattenedEntries(state.parachute.pinkString).Length];
            string[] entries = FlattenedEntries(state.parachute.pinkString);
            for (int i = 0; i < labels.Length; i++) {
                labels[i] = entries[i] == "P" ? "Parry" : "Regular";
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] AirLaserOptions(Level.Mode mode) {
        try {
            LevelProperties.Airplane.State state = AirState(mode);
            if (state == null || state.laser.laserPositionStrings == null) {
                return new RngOption[0];
            }
            string[] rows = state.laser.laserPositionStrings;
            RngOption[] options = new RngOption[rows.Length];
            for (int i = 0; i < rows.Length; i++) {
                string[] rounds = rows[i].Split(new[] { ',' });
                string[] columns = new string[rounds.Length];
                for (int j = 0; j < rounds.Length; j++) {
                    string[] lasers = rounds[j].Split(new[] { ':' });
                    string[] labels = new string[lasers.Length];
                    for (int k = 0; k < lasers.Length; k++) {
                        labels[k] = PrettyAirLaserPosition(lasers[k].Trim());
                    }
                    columns[j] = string.Join(" + ", labels);
                }
                options[i] = new RngOption(columns, i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string PrettyAirLaserPosition(string position) {
        switch (position) {
            case "A":
                return "Top-Left";
            case "B":
                return "Left";
            case "C":
                return "Top-Right";
            case "D":
                return "Right";
            case "E":
                return "Bottom";
            default:
                return position;
        }
    }

    // The Moonshine Mob ------------------------------------------------------

    private static LevelProperties.RumRunners.State RumState(Level.Mode mode) {
        return State<LevelProperties.RumRunners.State>(mode, typeof(LevelProperties.RumRunners), 0);
    }

    private static RngOption[] RumFlattenedOptions(Level.Mode mode, Func<LevelProperties.RumRunners.State, string[]> pick) {
        try {
            LevelProperties.RumRunners.State state = RumState(mode);
            if (state == null) {
                return new RngOption[0];
            }
            return NamedOptions(FlattenedEntries(pick(state)));
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] RumFlattenedStringOptions(Level.Mode mode, Func<LevelProperties.RumRunners.State, string> pick) {
        try {
            LevelProperties.RumRunners.State state = RumState(mode);
            if (state == null) {
                return new RngOption[0];
            }
            string value = pick(state);
            if (string.IsNullOrEmpty(value)) {
                return new RngOption[0];
            }
            return NamedOptions(value.Split(new[] { ',' }));
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] RumPositionOptions(Level.Mode mode, Func<LevelProperties.RumRunners.State, string[]> pick) {
        try {
            LevelProperties.RumRunners.State state = RumState(mode);
            if (state == null) {
                return new RngOption[0];
            }
            string[] entries = FlattenedEntries(pick(state));
            string[] labels = new string[entries.Length];
            for (int i = 0; i < labels.Length; i++) {
                switch (entries[i].Trim()) {
                    case "0":
                        labels[i] = "Bottom";
                        break;
                    case "1":
                        labels[i] = "Middle";
                        break;
                    case "2":
                        labels[i] = "Top";
                        break;
                    default:
                        labels[i] = entries[i];
                        break;
                }
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] RumMineRowOptions(Level.Mode mode) {
        try {
            LevelProperties.RumRunners.State state = RumState(mode);
            string[] rows = state == null ? null : state.mine.minePlacementString;
            if (rows == null) {
                return new RngOption[0];
            }
            RngOption[] options = new RngOption[rows.Length];
            for (int i = 0; i < rows.Length; i++) {
                string[] entries = rows[i].Split(new[] { ',' });
                string[] labels = new string[entries.Length];
                for (int j = 0; j < entries.Length; j++) {
                    int slot;
                    labels[j] = int.TryParse(entries[j].Trim(), out slot)
                        ? RumMinePositionLabel(slot)
                        : entries[j].Trim();
                }
                options[i] = new RngOption(labels, i);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string RumMinePositionLabel(int slot) {
        switch (slot) {
            case 0: return "Top Far-Left";
            case 1: return "Top Left";
            case 2: return "Top Center";
            case 3: return "Top Right";
            case 4: return "Top Far-Right";
            case 5: return "Middle Far-Left";
            case 6: return "Middle Left";
            case 7: return "Middle Center";
            case 8: return "Middle Right";
            case 9: return "Middle Far-Right";
            case 10: return "Bottom Far-Left";
            case 11: return "Bottom Left";
            case 12: return "Bottom Center";
            case 13: return "Bottom Right";
            case 14: return "Bottom Far-Right";
            default: return slot.ToString();
        }
    }

    private static RngOption[] RumActionOptions(Level.Mode mode, Func<LevelProperties.RumRunners.State, string[]> pick) {
        try {
            LevelProperties.RumRunners.State state = RumState(mode);
            if (state == null) {
                return new RngOption[0];
            }
            string[] entries = FlattenedEntries(pick(state));
            string[] labels = new string[entries.Length];
            for (int i = 0; i < labels.Length; i++) {
                switch (entries[i]) {
                    case "B":
                        labels[i] = "Caterpillar";
                        break;
                    case "G":
                        labels[i] = "Grubs";
                        break;
                    case "M":
                        labels[i] = "Mines";
                        break;
                    case "N":
                        labels[i] = "None";
                        break;
                    default:
                        labels[i] = entries[i];
                        break;
                }
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] RumPercentOptions(Level.Mode mode, Func<LevelProperties.RumRunners.State, string> pick) {
        try {
            LevelProperties.RumRunners.State state = RumState(mode);
            string value = state == null ? null : pick(state);
            if (string.IsNullOrEmpty(value)) {
                return new RngOption[0];
            }
            string[] entries = value.Split(new[] { ',' });
            string[] labels = new string[entries.Length];
            for (int i = 0; i < entries.Length; i++) {
                float parsed;
                labels[i] = float.TryParse(entries[i], NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                    ? (parsed * 100f).ToString("0.##", CultureInfo.InvariantCulture) + "%"
                    : entries[i];
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] RumFloatOptions(Level.Mode mode, Func<LevelProperties.RumRunners.State, string[]> pick) {
        try {
            LevelProperties.RumRunners.State state = RumState(mode);
            if (state == null) {
                return new RngOption[0];
            }
            return NamedOptions(FlattenedEntries(pick(state)));
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] RumStringListOptions(Level.Mode mode, Func<LevelProperties.RumRunners.State, string[]> pick) {
        try {
            LevelProperties.RumRunners.State state = RumState(mode);
            if (state == null) {
                return new RngOption[0];
            }
            string[] rows = pick(state);
            string[] labels = new string[rows.Length];
            for (int i = 0; i < rows.Length; i++) {
                string[] actions = rows[i].Split(new[] { ',' });
                for (int j = 0; j < actions.Length; j++) {
                    actions[j] = RumSnoutActionLabel(actions[j].Trim());
                }
                labels[i] = string.Join(" / ", actions);
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static string RumSnoutActionLabel(string action) {
        switch (action) {
            case "Q":
                return "Quick";
            case "LQ":
                return "Quick (Long Intro)";
            case "F":
                return "Fake-Out";
            case "LF":
                return "Fade-Out (Long Intro)";
            case "T":
                return "Tongue";
            case "LT":
                return "Tongue (Long Intro)";
            default:
                return action;
        }
    }

    // Chef Saltbaker ----------------------------------------------------------

    private static LevelProperties.Saltbaker.State SaltState(Level.Mode mode, int index) {
        return State<LevelProperties.Saltbaker.State>(mode, typeof(LevelProperties.Saltbaker), index);
    }

    private static readonly string[] SaltNames = { "Strawberries", "Sugarcubes", "Dough", "Limes" };

    private static string PrettySalt(LevelProperties.Saltbaker.Pattern pattern) {
        return Pretty(SaltNames, (int)pattern);
    }

    private static RngOption[] SaltCycleOptions(Level.Mode mode, int stateIndex) {
        try {
            LevelProperties.Saltbaker.State state = SaltState(mode, stateIndex);
            if (state == null || state.patterns == null || state.patterns.Length < 2) {
                return new RngOption[0];
            }
            RngOption[] options = new RngOption[state.patterns.Length];
            for (int i = 0; i < options.Length; i++) {
                bool selectable = state.patterns[i] != LevelProperties.Saltbaker.Pattern.Strawberries;
                options[i] = new RngOption(PrettySalt(state.patterns[i]), i, selectable);
            }
            return options;
        } catch (Exception) {
        }
        return new RngOption[0];
    }

    private static RngOption[] SaltEntries(string[] rows, Func<string, string> format = null) {
        string[] entries = FlattenedEntries(rows);
        return NamedOptions(format == null ? entries : Array.ConvertAll(entries, value => format(value)));
    }

    private static string SaltDoughJumpName(string value) {
        switch (value) {
            case "0": return "Medium Jump";
            case "1": return "Highest Jump";
            case "2": return "Lowest Jump";
            case "3": return "High Jump";
            default: return value;
        }
    }

    private static RngFloatRange SaltMintRange(Level.Mode mode) {
        MinMax range = SaltState(mode, 1).leaf.leavesOffset;
        return new RngFloatRange(range.min, range.max, 1f, 0f);
    }

    private static RngOption[] SaltPlatformOptions(Level.Mode mode) {
        var pillars = SaltState(mode, 3).doomPillar;
        string[] positions = FlattenedEntries(pillars.platformXSpawnString);
        string[] gaps = FlattenedEntries(pillars.platformYSpawnString);
        var options = new RngOption[positions.Length];
        for (int i = 0; i < positions.Length; i++) {
            float x = float.Parse(positions[i], CultureInfo.InvariantCulture);
            string label = x == 0f ? "Center" : Mathf.RoundToInt(Mathf.Abs(x) * 100f) + (x < 0f ? "% Left" : "% Right");
            // Y copies X's pre-pop cursor, then pops twice before the first gap.
            // For the first X entry this crosses into the second Y row.
            int cursor = (i + positions.Length - 1) % positions.Length;
            options[i] = new RngOption(new[] { label, "Gap " + gaps[(cursor + 2) % gaps.Length] }, i);
        }
        return options;
    }

    private static RngOption[] SaltPinkOptions(Level.Mode mode) {
        try {
            LevelProperties.Saltbaker.State state = SaltState(mode, 0);
            if (state == null) {
                return new RngOption[0];
            }
            string value = state.sugarcubes.parryString;
            if (string.IsNullOrEmpty(value)) {
                return new RngOption[0];
            }
            string[] entries = value.Split(new[] { ',' });
            string[] labels = new string[entries.Length];
            for (int i = 0; i < labels.Length; i++) {
                labels[i] = entries[i].Trim() == "P" ? "Parry" : "Regular";
            }
            return NamedOptions(labels);
        } catch (Exception) {
        }
        return new RngOption[0];
    }
#endif
}
