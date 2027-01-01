using System;
using BepInEx.Configuration;
using BepInEx.CupheadPracticeMod.Menu;
using UnityEngine;
using static BepInEx.CupheadPracticeMod.Config.SettingsEnums;

namespace BepInEx.CupheadPracticeMod.Config;

[PluginComponentPriority(int.MaxValue)]
public class Settings : PluginComponent {
    public static ConfigEntry<KeyboardShortcut> Hitboxes;
    public static ConfigEntry<KeyboardShortcut> PlatformHitboxes;
    public static ConfigEntry<KeyboardShortcut> HighlightingHitboxes;
    public static ConfigEntry<KeyboardShortcut> HitboxInfo;
    public static ConfigEntry<KeyboardShortcut> ToggleLobberMultiplier;
    public static ConfigEntry<KeyboardShortcut> SaveRecording;
    public static ConfigEntry<bool> RecordLevels, RecordAudio;
    public static ConfigEntry<int> RecordingHeight, RecordingFps, RecordingMbps, RecordingLimit;
    internal static ConfigEntry<string> RecordingPreset;
    internal static bool RecordingSupported => Application.platform == RuntimePlatform.WindowsPlayer;
    internal static readonly string[] RecordingPresets = { "Ultrafast", "Superfast", "Veryfast", "Faster", "Fast", "Medium" };
    internal static readonly int[] RecordingHeights = { 480, 720, 1080, 0 };
    internal static readonly int[] RecordingRates = { 30, 60 };
    internal static readonly int[] RecordingBitrates = { 4, 6, 8, 12, 16, 24, 32 };
    internal static readonly int[] RecordingLimits = { 256, 512, 1024, 2048, 4096 };

    public static ConfigEntry<bool> MuteInBackground;
    public static ConfigEntry<bool> RunInBackground;
    public static ConfigEntry<bool> IgnoreInputWhenLoseFocus;
    public static ConfigEntry<bool> PauseGameWhileMenuOpen;
    public static ConfigEntry<bool> SkipTitleScreen;
#if v1_2 || v1_3
    public static ConfigEntry<bool> PracticeSaveMugman;
#endif
    public static ConfigEntry<LobberCritSettings> GuaranteeLobberExCrit;
    public static ConfigEntry<KeyboardShortcut> Invincibility;
    public static ConfigEntry<KeyboardShortcut> NoDamageOrKnockback;
    public static ConfigEntry<KeyboardShortcut> Gain5ExCards;
    public static ConfigEntry<KeyboardShortcut> Gain1ExCard;
    public static ConfigEntry<KeyboardShortcut> ReduceCurrency;
    public static ConfigEntry<KeyboardShortcut> AddCurrency;
    public static ConfigEntry<KeyboardShortcut> X10Damage;
    public static ConfigEntry<float> DamageMultiplier;
    public static ConfigEntry<KeyboardShortcut> NoDamage;
    public static ConfigEntry<KeyboardShortcut> LevelSelector;
    public static ConfigEntry<KeyboardShortcut> ToggleFrameCounter;
    public static ConfigEntry<KeyboardShortcut> SwapBetweenFrameLimit;
    public static ConfigEntry<KeyboardShortcut> FastForward;
    public static ConfigEntry<bool> FastForwardToggle;
    public const string FastForwardFixedStepLabel = "Use More Accurate (But Slower) Fast-Forward";
    public static ConfigEntry<bool> FastForwardFixedStep;
    public static ConfigEntry<float> FastForwardSpeed;
    public static ConfigEntry<KeyboardShortcut> ClearCharmsSupers;
    public static ConfigEntry<KeyboardShortcut> QuickRestart;

    public static ConfigEntry<KeyboardShortcut> ToggleBetweenPanels;

    public static ConfigEntry<KeyboardShortcut> CameraZoomIn;
    public const string PlayerCameraLabel = "Independent OoB Player Camera";
    public static ConfigEntry<bool> IndependentPlayerCamera;
    public static ConfigEntry<KeyboardShortcut> TogglePlayerCamera;
    public static ConfigEntry<KeyboardShortcut> CameraZoomOut;
    public static ConfigEntry<KeyboardShortcut> CameraZoomReset;

    public static ConfigEntry<bool> AllowRecollectCoins;

    public static ConfigEntry<KeyboardShortcut> DecreaseSpeed;
    public static ConfigEntry<KeyboardShortcut> IncreaseSpeed;
    public static ConfigEntry<KeyboardShortcut> ResetSpeed;
    public static ConfigEntry<KeyboardShortcut> PauseResume;
    public static ConfigEntry<KeyboardShortcut> FrameAdvance;

    public static ConfigEntry<bool> RTATime;
    public static ConfigEntry<bool> IGTTime;
    public static ConfigEntry<bool> Goal;
    public static ConfigEntry<bool> Parries;
    public static ConfigEntry<bool> Supers;
    public static ConfigEntry<bool> Damage;
    public static ConfigEntry<bool> CurrentRank;
    public static ConfigEntry<bool> Difficulty;
    public static ConfigEntry<bool> DmgMultiplier;
    public static ConfigEntry<bool> PlayerCount;
    public static ConfigEntry<bool> CurrentScene;
    public static ConfigEntry<bool> WeaponCooldowns;
    public static ConfigEntry<bool> OnEXWeaponCooldown;
    public static ConfigEntry<bool> ScreenCoordinates;
    public static ConfigEntry<bool> JumpFrames;
    public static ConfigEntry<bool> QuadEXOffset;
    public static ConfigEntry<bool> MausoleumVictorySkip;

#if v1_3
    public static ConfigEntry<RelicLevels> RelicLevel;
#endif

    public static ConfigEntry<bool> LoopLastScene;

    public static ConfigEntry<bool> ShowUnusedLevels;

    public static ConfigEntry<KeyboardShortcut> RngMenu;
    public static ConfigEntry<bool> EnablePatternForms;
    public static ConfigEntry<bool> ShowMoreRngControls;

    public static ConfigEntry<KeyboardShortcut> SavestateSlotDecrement;
    public static ConfigEntry<KeyboardShortcut> SavestateSlotIncrement;
    public static ConfigEntry<KeyboardShortcut> SavestateSlotDecrementTen;
    public static ConfigEntry<KeyboardShortcut> SavestateSlotIncrementTen;
    public static ConfigEntry<KeyboardShortcut> SaveState;
    public static ConfigEntry<KeyboardShortcut> LoadState;
    public static ConfigEntry<bool> SavestateRerollHotdogRng;
    public static ConfigEntry<bool> SavestateRerollShrimpRng;
    public static ConfigEntry<bool> PersistSavestates;
    public static ConfigEntry<bool> SaveSavestatesToDisk;

    public static event Action OnKeyUpdate;

    public void Awake() {
        ConfigFile config = Plugin.Instance.Config;
        int order = 0;

        Hitboxes = config.Bind("Hitbox", "Hitboxes", new KeyboardShortcut(KeyCode.H, KeyCode.LeftControl), --order, browsable: false);
        PlatformHitboxes = config.Bind("Hitbox", "Platform Hitboxes", new KeyboardShortcut(KeyCode.P, KeyCode.LeftControl), --order, browsable: false);
        HighlightingHitboxes = config.Bind("Hitbox", "Highlighting Hitboxes", new KeyboardShortcut(KeyCode.B, KeyCode.LeftControl), --order, browsable: false);
        // Keep the original Ctrl+G config key so custom bindings survive the merge.
        HitboxInfo = config.Bind("Hitbox", "Damage Receiver Groups", new KeyboardShortcut(KeyCode.G, KeyCode.LeftControl), --order, browsable: false);
        // Keep the original binding key so existing custom shortcuts survive the display rename.
        ToggleLobberMultiplier = config.Bind("Hitbox", "Toggle Lobber EX Hit Counts", new KeyboardShortcut(KeyCode.J, KeyCode.LeftControl), --order, browsable: false);

        MuteInBackground = config.Bind("Misc", "Mute In Background", false, --order, browsable: false);
        RunInBackground = config.Bind("Misc", "Run In Background", false, --order, browsable: false);
        IgnoreInputWhenLoseFocus = config.Bind("Misc", "Ignore Input When Lose Focus", false, --order, browsable: false);
        PauseGameWhileMenuOpen = config.Bind("General", "Pause Game While Menu Is Open", true, --order, browsable: false);
        SkipTitleScreen = config.Bind("Misc", "Skip Title Screen", true, --order, browsable: false);
#if v1_2 || v1_3
        PracticeSaveMugman = config.Bind("Misc", "Use Mugman on Practice Save", false, --order, browsable: false);
#endif
        QuickRestart = config.Bind("Misc", "Quick Restart", new KeyboardShortcut(KeyCode.R), --order, browsable: false);
        LevelSelector = config.Bind("Misc", "Level Selector", new KeyboardShortcut(KeyCode.BackQuote), --order, browsable: false);
        Gain5ExCards = config.Bind("Misc", "Gain 5 Ex Cards", new KeyboardShortcut(KeyCode.Alpha1), --order, browsable: false);
        Gain1ExCard = config.Bind("Misc", "Gain 1 Ex Card", new KeyboardShortcut(KeyCode.Alpha2), --order, browsable: false);
        ClearCharmsSupers = config.Bind("Misc", "Clear CHARMS and SUPERS", new KeyboardShortcut(KeyCode.Alpha3), --order, browsable: false);
        X10Damage = config.Bind("Misc", "Toggle Damage Multiplier", new KeyboardShortcut(KeyCode.Alpha4), --order, browsable: false);
        DamageMultiplier = config.Bind("Misc", "Damage Multiplier", 10f, --order, browsable: false);
        NoDamage = config.Bind("Misc", "No Damage", new KeyboardShortcut(KeyCode.Alpha6), --order, browsable: false);
        ConfigEntry<KeyboardShortcut> legacyInvincibilityOneFight = config.Bind("Misc", "Invincibility One Fight", new KeyboardShortcut(KeyCode.Alpha5), --order, browsable: false);
        Invincibility = config.Bind("Misc", "Invincibility", legacyInvincibilityOneFight.Value, --order, browsable: false);
        NoDamageOrKnockback = config.Bind("Misc", "No Damage or Knockback", new KeyboardShortcut(KeyCode.Alpha7), --order, browsable: false);
        ToggleFrameCounter = config.Bind("Misc", "Toggle FrameCounter", new KeyboardShortcut(KeyCode.F4), --order, browsable: false);
        SwapBetweenFrameLimit = config.Bind("Misc", "Swap Between Frame Limit", new KeyboardShortcut(KeyCode.F5), --order, browsable: false);
        FastForward = config.Bind("Misc", "Fast Forward", new KeyboardShortcut(KeyCode.F6), --order, browsable: false);
        FastForwardToggle = config.Bind("Misc", "Toggle Fast Forward?", false, --order, browsable: false);
        FastForwardFixedStep = config.Bind("Misc", FastForwardFixedStepLabel, false, --order, browsable: false);
        FastForwardSpeed = config.Bind("Misc", "Fast Forward Speed (0-100, decimals allowed)", 5.0f, --order, browsable: false);
        GuaranteeLobberExCrit = config.Bind("Misc", "Lobber EX Crit", LobberCritSettings.Random, --order, browsable: false);

        ToggleBetweenPanels = config.Bind("Panel", "Toggle Between Panels", new KeyboardShortcut(KeyCode.F2), --order, browsable: false);

        IndependentPlayerCamera = config.Bind("Camera", PlayerCameraLabel, false, --order, browsable: false);
        TogglePlayerCamera = config.Bind("Camera", "Toggle Independent Player Camera", new KeyboardShortcut(KeyCode.C, KeyCode.LeftControl), --order, browsable: false);
        CameraZoomIn = config.Bind("Camera", "Camera Zoom In", new KeyboardShortcut(KeyCode.PageUp, KeyCode.LeftControl), --order, browsable: false);
        CameraZoomOut = config.Bind("Camera", "Camera Zoom Out", new KeyboardShortcut(KeyCode.PageDown, KeyCode.LeftControl), --order, browsable: false);
        CameraZoomReset = config.Bind("Camera", "Camera Zoom Reset", new KeyboardShortcut(KeyCode.End, KeyCode.LeftControl), --order, browsable: false);

        AllowRecollectCoins = config.Bind("Coin", "Allow Recollect Coins", true, --order, browsable: false);
        ReduceCurrency = config.Bind("Coin", "Reduce Coin", new KeyboardShortcut(KeyCode.Alpha8), --order, browsable: false);
        AddCurrency = config.Bind("Coin", "Add Coin", new KeyboardShortcut(KeyCode.Alpha9), --order, browsable: false);
        // Existing configs store the old defaults. Only move them once so later rebinds stick.
        var coinKeysMigrated = config.Bind("Coin", "Coin Keys Migrated", false, --order, browsable: false);
        if (!coinKeysMigrated.Value) {
            if (ReduceCurrency.Value.Equals(new KeyboardShortcut(KeyCode.Alpha7)))
                ReduceCurrency.Value = (KeyboardShortcut)ReduceCurrency.DefaultValue;
            if (AddCurrency.Value.Equals(new KeyboardShortcut(KeyCode.Alpha8)))
                AddCurrency.Value = (KeyboardShortcut)AddCurrency.DefaultValue;
            coinKeysMigrated.Value = true;
        }

        DecreaseSpeed = config.Bind("Game Speed", "Decrease Game Speed", new KeyboardShortcut(KeyCode.Minus), --order, browsable: false);
        IncreaseSpeed = config.Bind("Game Speed", "Increase Game Speed", new KeyboardShortcut(KeyCode.Plus), --order, browsable: false);
        ResetSpeed = config.Bind("Game Speed", "Reset Game Speed", new KeyboardShortcut(KeyCode.Alpha0), --order, browsable: false);
        PauseResume = config.Bind("Game Speed", "Pause or Resume", new KeyboardShortcut(KeyCode.RightBracket), --order, browsable: false);
        FrameAdvance = config.Bind("Game Speed", "Frame Advance", new KeyboardShortcut(KeyCode.LeftBracket), --order, browsable: false);

        RTATime = config.Bind("InfoHUD", "RTA Time", true, --order, browsable: false);
        IGTTime = config.Bind("InfoHUD", "IGT Time", true, --order, browsable: false);
        WeaponCooldowns = config.Bind("InfoHUD", "Weapon Cooldowns", true, --order, browsable: false);
        OnEXWeaponCooldown = config.Bind("InfoHUD", "Weapon Cooldown on EX", true, --order, browsable: false);
        Goal = config.Bind("InfoHUD", "Goal", false, --order, browsable: false);
        Parries = config.Bind("InfoHUD", "Parries", false, --order, browsable: false);
        Supers = config.Bind("InfoHUD", "Supers", false, --order, browsable: false);
        Damage = config.Bind("InfoHUD", "Damage", false, --order, browsable: false);
        CurrentRank = config.Bind("InfoHUD", "Current Rank", false, --order, browsable: false);
        Difficulty = config.Bind("InfoHUD", "Difficulty", false, --order, browsable: false);
        DmgMultiplier = config.Bind("InfoHUD", "Damage Multiplier", false, --order, browsable: false);
        PlayerCount = config.Bind("InfoHUD", "Player Count", false, --order, browsable: false);
        CurrentScene = config.Bind("InfoHUD", "Current Scene", false, --order, browsable: false);
        ScreenCoordinates = config.Bind("InfoHUD", "Screen Coordinates", false, --order, browsable: false);
        JumpFrames = config.Bind("InfoHUD", "Jump Frames", false, --order, browsable: false);
        QuadEXOffset = config.Bind("InfoHUD", "Goopy/Werner Quad Feedback", false, --order, browsable: false);
        MausoleumVictorySkip = config.Bind("InfoHUD", "Mausoleum Feedback", false, --order, browsable: false);

#if v1_3
        RelicLevel = config.Bind("DLC", "Relic Level", RelicLevels.Default, browsable: false);
#endif

        ConfigEntry<bool> legacyLoopScoreboard = config.Bind("Scoreboard", "Loop Scoreboard", false, --order, browsable: false);
        LoopLastScene = config.Bind("General", "Loop Last Scene", legacyLoopScoreboard.Value, --order, browsable: false);

        ShowUnusedLevels = config.Bind("Misc", "Show Unused Levels / Items", false, --order, browsable: false);

        // Every boss's RNG moved into the in-game menu (profiles live in
        // BepInEx/config/Cuphead.PracticeMod/rng_profiles.cfg); the legacy entries are gone.
        RngMenu = config.Bind("Menu", "In-game Menu", new KeyboardShortcut(KeyCode.F7), --order);
        EnablePatternForms = config.Bind("Menu", "Enable Pattern Forms", false, --order, browsable: false);
        ShowMoreRngControls = config.Bind("Menu", "Show more RNG controls", false, --order, browsable: false);

        SavestateSlotDecrement = config.Bind("Savestate", "Decrement Save State Slot", new KeyboardShortcut(KeyCode.F8), --order, browsable: false);
        SavestateSlotIncrement = config.Bind("Savestate", "Increment Save State Slot", new KeyboardShortcut(KeyCode.F9), --order, browsable: false);
        SavestateSlotDecrementTen = config.Bind("Savestate", "Back 10 Slots", new KeyboardShortcut(KeyCode.F8, KeyCode.LeftControl), --order, browsable: false);
        SavestateSlotIncrementTen = config.Bind("Savestate", "Forward 10 Slots", new KeyboardShortcut(KeyCode.F9, KeyCode.LeftControl), --order, browsable: false);
        SaveState = config.Bind("Savestate", "Save State", new KeyboardShortcut(KeyCode.F10), --order, browsable: false);
        LoadState = config.Bind("Savestate", "Load State", new KeyboardShortcut(KeyCode.F11), --order, browsable: false);
        SavestateRerollHotdogRng = config.Bind("Savestate", "Re-randomize Hotdog RNG", false, --order, browsable: false);
        SavestateRerollShrimpRng = config.Bind("Savestate", "Re-randomize Shrimp RNG", false, --order, browsable: false);
        PersistSavestates = config.Bind("Savestate", "Make Savestates Persist across Scene Changes", false, --order, browsable: false);
        SaveSavestatesToDisk = config.Bind("Savestate", "Save Savestates to Disk", false, --order, browsable: false);
        if (!PersistSavestates.Value) SaveSavestatesToDisk.Value = false;
        if (!RecordingSupported) return;
        SaveRecording = config.Bind("Recording", "Save Last Level Recording", new KeyboardShortcut(KeyCode.K, KeyCode.LeftControl), --order, browsable: false);
        RecordLevels = config.Bind("Recording", "Enable Level Replay Buffer", false, --order, browsable: false);
        RecordAudio = config.Bind("Recording", "Record Game Audio", true, --order, browsable: false);
        RecordingHeight = Choice("Recording Height", 0, RecordingHeights); // Native resolution
        RecordingFps = Choice("Recording Framerate", 60, RecordingRates);
        RecordingMbps = Choice("Recording Bitrate", 8, RecordingBitrates);
        RecordingPreset = Choice("Encoding Preset", "Veryfast", RecordingPresets);
        RecordingLimit = Choice("Replay Buffer Memory Limit", 1024, RecordingLimits);

        ConfigEntry<T> Choice<T>(string key, T fallback, T[] choices) {
            var entry = config.Bind("Recording", key, fallback, --order, browsable: false);
            if (Array.IndexOf(choices, entry.Value) < 0) entry.Value = fallback;
            return entry;
        }
    }

    private void Update() {
        if (!DebugMenuRoot.MenuIsOpen()) {
            OnKeyUpdate?.Invoke();
        }
    }
}
