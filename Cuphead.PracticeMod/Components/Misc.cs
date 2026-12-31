using BepInEx.CupheadPracticeMod.Components.RNG;
using System;
using System.Collections;
using System.Reflection;
using BepInEx.CupheadPracticeMod.Config;
using BepInEx.CupheadPracticeMod.Menu;
using DialoguerCore;
using HarmonyLib;
using MonoMod.Cil;
using UnityEngine;
using UnityEngine.SceneManagement;
using OpCodes = Mono.Cecil.Cil.OpCodes;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace BepInEx.CupheadPracticeMod.Components;

[HarmonyPatch]
public class Misc : PluginComponent {
    private static bool damageMultiplierEnabled;
    private static bool invincibilityEnabled;
    private static bool noDamageOrKnockback;
    private static bool quickRestartPending;
    private static bool sceneFadeComplete;
    private static Levels? pendingQuickRestartLevel;
    private static bool restoreQuickRetryVolumes;
    private static float quickRetryBgmVolume;
    private static float quickRestartSfxVolume;
    private static readonly FieldInfo SceneLoaderLoadingField = AccessTools.Field(typeof(SceneLoader), "currentlyLoading");
    private static readonly FieldInfo SceneLoaderDoneLoadingField = AccessTools.Field(typeof(SceneLoader), "doneLoadingSceneAsync");
    private static readonly FieldInfo CupheadDidFullInitField = AccessTools.Field(typeof(Cuphead), "didFullInit");
    private static readonly MethodInfo DialoguerResetMethod = AccessTools.Method(typeof(DialoguerDialogueManager), "reset");
    private struct PoolHealthSnapshot {
        public UnityEngine.Component Actor;
        public float Health;
        public float? SharedHealth;
    }
    private static readonly List<PoolHealthSnapshot> DamagePoolSnapshots = new();
    private static Level.Timeline DamageTrackingTimeline;
    private static float DamageTrackingBefore;
    private Action keyUpdateHandler;

    private void Awake() {
        SceneLoader.OnFadeInStartEvent += OnSceneFadeInStart;
        SceneLoader.OnFadeInEndEvent += OnSceneFadeInEnd;
        keyUpdateHandler = () => {
            if (Settings.SwapBetweenFrameLimit.IsDownEx()) {
                SwapBetweenFrameLimit();
            }

            if (Settings.FastForward.IsDownEx()) {
                if (Settings.FastForwardToggle.Value && Time.timeScale != 1.0f) {
                    NormalSpeed();
                }
                else {
                    FastForward();
                }
            }

            if (Settings.FastForward.IsUpEx()) {
                if (!Settings.FastForwardToggle.Value) {
                    NormalSpeed();
                }
            }

            if (Settings.ClearCharmsSupers.IsDownEx()) {
                ClearCharmsSupers();
            }

            if (Settings.QuickRestart.IsDownEx()) {
                TryQuickRetry();
            }

            if (PlayerData.inGame) {
                if (Settings.LevelSelector.IsDownEx() && CurrentSceneName != nameof(Scenes.scene_menu)) {
                    SceneLoader.LoadScene(Scenes.scene_menu, SceneLoader.Transition.Fade, SceneLoader.Transition.Fade);
                }

                if (Settings.Gain5ExCards.IsDownEx()) {
                    Gain5ExCards();
                }

                if (Settings.Gain1ExCard.IsDownEx()) {
                    Gain1ExCard();
                }

                if (Settings.ToggleFrameCounter.IsDownEx()) {
                    FramerateCounter.Init();
                    FramerateCounter.SHOW = !FramerateCounter.SHOW;
                }

                if (Settings.Invincibility.IsDownEx()) {
                    ToggleInvincibility();
                }

                if (Settings.X10Damage.IsDownEx()) {
                    ToggleMegaDamage();
                }
                if (Settings.NoDamage.IsDownEx()) {
                    ToggleNoDamage();
                }
                if (Settings.NoDamageOrKnockback.IsDownEx()) {
                    noDamageOrKnockback = !noDamageOrKnockback;
                    Toast.Show(noDamageOrKnockback ? "No Damage or Knockback ON" : "No Damage or Knockback OFF");
                }

                if (Settings.ReduceCurrency.IsDownEx()) {
                    ReduceCurrency();
                }

                if (Settings.AddCurrency.IsDownEx()) {
                    AddCurrency();
                }
            }
        };
        Settings.OnKeyUpdate += keyUpdateHandler;
    }

    private void OnDestroy() {
        SceneLoader.OnFadeInStartEvent -= OnSceneFadeInStart;
        SceneLoader.OnFadeInEndEvent -= OnSceneFadeInEnd;
        if (keyUpdateHandler != null) {
            Settings.OnKeyUpdate -= keyUpdateHandler;
        }
    }

    [HarmonyPatch(typeof(Cuphead), "Update")]
    [HarmonyPrefix]
    private static bool ReplaceCupheadUpdate() {
        if ((bool)CupheadDidFullInitField.GetValue(null) && !DebugMenuRoot.MenuIsOpen()) {
            PlayerManager.Update();
        }
        Cursor.visible = !Screen.fullScreen || DebugMenuRoot.MenuIsOpen();
        return false;
    }

    // Pause and its submenus poll Rewired even while PlayerManager.Update is skipped.
    [HarmonyPatch(typeof(CupheadInput.AnyPlayerInput), "GetButton")]
    [HarmonyPrefix]
    private static bool AllowHeldMenuButton() => !DebugMenuRoot.BlocksGameMenuInput;

    [HarmonyPatch(typeof(CupheadInput.AnyPlayerInput), "GetButtonDown")]
    [HarmonyPrefix]
    private static bool AllowMenuButtonPress() => !DebugMenuRoot.BlocksGameMenuInput;

    [HarmonyPatch(typeof(AudioManager), "Play", new[] { typeof(string) })]
    [HarmonyPrefix]
    private static bool SuppressLatePlayerOneJoinSound(string key) {
        return key != "player_spawn" || !PlayerData.inGame || PlayerManager.Multiplayer;
    }

    [HarmonyPatch(typeof(LevelNewPlayerGUI), nameof(LevelNewPlayerGUI.Init))]
    [HarmonyPrefix]
    private static bool ShowPlayerTwoJoinSplash() {
        return PlayerManager.Multiplayer;
    }

#if v1_3
    [HarmonyPatch(typeof(SceneLoader), "load")]
    [HarmonyPrefix]
    private static void MarkSceneLoadStarted() {
        sceneFadeComplete = false;
    }
#endif

    [HarmonyPatch(typeof(SceneLoader), "ResetBgmVolume")]
    [HarmonyPostfix]
    private static void RestoreQuickRetryVolumesAfterLoad() {
        if (!restoreQuickRetryVolumes) {
            return;
        }
        AudioManager.bgmOptionsVolume = quickRetryBgmVolume;
        AudioManager.sfxOptionsVolume = quickRestartSfxVolume;
        restoreQuickRetryVolumes = false;
    }

    private static void OnSceneFadeInStart(float duration) {
        sceneFadeComplete = false;
    }

    private static void OnSceneFadeInEnd() {
        sceneFadeComplete = true;
        if (pendingQuickRestartLevel.HasValue) {
            RetargetPendingSceneLoad();
        }
    }

    private static void TryQuickRetry() {
        if (quickRestartPending) {
            return;
        }

        Level level = Level.Current;
        // Knockout/bravo window: Ending is true and the fade has not started yet. The vanilla
        // end sequence (LevelEnd.win_cr) would later load the win screen over the retry and
        // the KO animation pauses the game, which would freeze the reloaded scene - stop the
        // end-sequence coroutines and unpause, then take the vanilla-shaped fade-to-iris path.
        if (level != null && level.Ending && !SceneLoader.CurrentlyLoading &&
            level.type is Level.Type.Battle or Level.Type.Platforming) {
            StopEndingSequenceCoroutines();
            PauseManager.Unpause();
            PerformQuickRetry();
            return;
        }

        if (level != null &&
            level.type is Level.Type.Battle or Level.Type.Platforming) {
            if (!SceneLoader.CurrentlyLoading) {
                PerformQuickRetry();
                return;
            }
            if (level.Ending &&
                Enum.GetName(typeof(SceneLoader.Transition), SceneLoader.properties.transitionStart) != "None" &&
                !sceneFadeComplete) {
                if (TryInterruptSceneLoad()) {
                    return;
                }
                pendingQuickRestartLevel = SceneLoader.CurrentLevel;
                quickRestartPending = true;
                return;
            }
        }

        if (SceneLoader.CurrentlyLoading) {
            quickRestartPending = true;
            SceneLoader.instance.StartCoroutine(LoadLastLevelAfterTransition());
        } else {
            LoadLastLevel();
        }
    }


    private static void PerformQuickRetry() {
        PlayerManager.SetPlayerCanSwitch(PlayerId.PlayerOne, canSwitch: false);
        PlayerManager.SetPlayerCanSwitch(PlayerId.PlayerTwo, canSwitch: false);
        if (DicePalaceLoadOptions.IsActiveScene) {
            Levels currentLevel = Level.Current != null ? Level.Current.CurrentLevel : SceneLoader.CurrentLevel;
            DicePalaceLoadOptions.LoadWithRetryTiming(currentLevel);
            DicePalaceMainLevelGameInfo.CleanUpRetry();
            DicePalaceLoadOptions.ReapplyLoadedStats();
            return;
        }
        ResetStaleDialogue();
        SceneLoader.ReloadLevel();
    }

    /// <summary>Clears any dialogue left active in Dialoguer's static manager before quick
    /// restart reloads the scene. Otherwise the reloaded scene's StartDialogue sees the stale
    /// dialogue and dispatches onSuddenlyEnded, firing the new dialogue's end handlers right
    /// away (e.g. re-enabling player input during the Elder Kettle intro cutscene). Only the
    /// mod's quick restart does this; vanilla scene reloads are left untouched.</summary>
    private static void ResetStaleDialogue() {
        if (DialoguerResetMethod != null) {
            DialoguerResetMethod.Invoke(null, null);
        }
    }

    /// <summary>Stops the vanilla end-sequence coroutines (LevelEnd.win_cr/lose_cr) so they cannot
    /// load the win screen over a queued retry or fire their callbacks into unloaded objects.</summary>
    private static void StopEndingSequenceCoroutines() {
        LevelEnd end = UnityEngine.Object.FindObjectOfType<LevelEnd>();
        if ((object)end != null) {
            end.StopAllCoroutines();
        }
    }

    private static bool TryInterruptSceneLoad() {
        if (SceneLoaderLoadingField == null || SceneLoaderDoneLoadingField == null) {
            return false;
        }

        Traverse loader = Traverse.Create(SceneLoader.instance);
        quickRetryBgmVolume = loader.Field("bgmVolumeStart").GetValue<float>();
        quickRestartSfxVolume = loader.Field("sfxVolumeStart").GetValue<float>();
        StopEndingSequenceCoroutines();
        PauseManager.Unpause();
        restoreQuickRetryVolumes = true;
        SceneLoader.instance.StopAllCoroutines();
        SceneLoader.properties.Reset();
        SceneLoaderLoadingField.SetValue(null, false);
        SceneLoaderDoneLoadingField.SetValue(SceneLoader.instance, false);
        SceneLoader.IsInIrisTransition = false;
#if v1_3
        SceneLoader.IsInBlurTransition = false;
#endif
        Traverse.Create<SceneLoader>().Property("SceneName").SetValue(SceneManager.GetActiveScene().name);
        SceneLoader.EndTransitionDelay = 0.6f;
        PerformQuickRetry();
        return true;
    }

    private static void RetargetPendingSceneLoad() {
        Levels level = pendingQuickRestartLevel.Value;
        pendingQuickRestartLevel = null;
        quickRestartPending = false;
        SceneLoader.SetCurrentLevel(level);
        Traverse loader = Traverse.Create<SceneLoader>();
        loader.Property("SceneName").SetValue(LevelProperties.GetLevelScene(level));
        loader.Property("CurrentContext").SetValue(null);
        SceneLoader.properties.transitionEnd = SceneLoader.Transition.Iris;
        SceneLoader.properties.icon = SceneLoader.Icon.Hourglass;
    }

    private static IEnumerator LoadLastLevelAfterTransition() {
        while (SceneLoader.CurrentlyLoading) {
            yield return null;
        }
        quickRestartPending = false;
        // Retry through the vanilla-shaped path (fade-to-iris with the load-in delay) even
        // when the retry was queued while a transition was still running.
        PerformQuickRetry();
    }


    private static void LoadLastLevel() {
        if (DicePalaceLoadOptions.IsActiveScene) {
            PerformQuickRetry();
            return;
        }
        ResetStaleDialogue();
        SceneLoader.EndTransitionDelay = 0.6f;
        SceneLoader.LoadLevel(SceneLoader.CurrentLevel, SceneLoader.Transition.Iris,
            SceneLoader.Icon.Hourglass);
    }

    private static void AddCurrency() {
        if (PlayerData.Data.GetCurrency(PlayerId.PlayerOne) < 60) {
            PlayerData.Data.AddCurrency(PlayerId.PlayerOne, 1);
        }

        if (PlayerData.Data.GetCurrency(PlayerId.PlayerTwo) < 60) {
            PlayerData.Data.AddCurrency(PlayerId.PlayerTwo, 1);
        }
    }

    private static void ReduceCurrency() {
        if (PlayerData.Data.GetCurrency(PlayerId.PlayerOne) > 0) {
            PlayerData.Data.AddCurrency(PlayerId.PlayerOne, -1);
        }

        if (PlayerData.Data.GetCurrency(PlayerId.PlayerTwo) > 0) {
            PlayerData.Data.AddCurrency(PlayerId.PlayerTwo, -1);
        }
    }

    private static void ToggleMegaDamage() {
        damageMultiplierEnabled = !damageMultiplierEnabled;
        if (damageMultiplierEnabled) {
            Toast.Show($"Enable {Settings.DamageMultiplier.Value}x Damage");
        } else {
            Toast.Show("Disable Damage Multiplier");
        }
    }

    private static void ToggleNoDamage() {
        Misc.Debug_ToggleNoDamage();
        if (Misc.DEBUG_DO_NO_DAMAGE) {
            Toast.Show("Enable No Damage");
        } else {
            Toast.Show("Disable No Damage");
        }
    }

    // Skip the player hit before it starts invulnerability, knockback or HP loss.
    // Pit recovery runs independently in the motor. Keep zero-damage status effects.
    [HarmonyPatch(typeof(PlayerDamageReceiver), nameof(PlayerDamageReceiver.TakeDamage))]
    [HarmonyPrefix]
    private static bool AllowPlayerHit(DamageDealer.DamageInfo info) =>
        !noDamageOrKnockback || info.damage <= 0f;

    private static void ToggleInvincibility() {
        invincibilityEnabled = !invincibilityEnabled;
        if (PlayerStatsManager.DebugInvincible != invincibilityEnabled) {
            PlayerStatsManager.DebugToggleInvincible();
        }
        if (invincibilityEnabled) {
            Toast.Show("Enable Invincibility");
        } else {
            Toast.Show("Disable Invincibility");
        }
    }

    [HarmonyPatch(typeof(PlayerStatsManager), "OnAwake")]
    [HarmonyPostfix]
    private static void ApplyPersistentInvincibility() {
        if (invincibilityEnabled && !PlayerStatsManager.DebugInvincible) {
            PlayerStatsManager.DebugToggleInvincible();
        }
    }

    [HarmonyPatch(typeof(WinScreen), nameof(WinScreen.rotate_bg_cr), MethodType.Enumerator)]
    [HarmonyILManipulator]
    public static void FixWinScreen(ILContext il) {
        ILCursor ilCursor = new(il);
        while (ilCursor.TryGotoNext(MoveType.Before, i => i.OpCode == OpCodes.Stfld && i.Operand.ToString().Contains("speed"))) {
            ilCursor.Index--;
            ilCursor.Remove();
            ilCursor.Emit(OpCodes.Ldc_R4, 53f);
            break;
        }
    }

    [HarmonyPatch(typeof(DamageReceiver), nameof(DamageReceiver.TakeDamage))]
    [HarmonyPrefix]
    public static void PatchNoDamage(ref DamageReceiver __instance, DamageDealer.DamageInfo info) {
        HitboxHealth.BeforeDamage(__instance);
        if (Misc.DEBUG_DO_NO_DAMAGE && (__instance.type == DamageReceiver.Type.Enemy || __instance.type == DamageReceiver.Type.Other)) {
            info.damage = 0f;
        }

        if (damageMultiplierEnabled && (__instance.type == DamageReceiver.Type.Enemy || __instance.type == DamageReceiver.Type.Other)) {
            info.damage *= Settings.DamageMultiplier.Value;
        }
    }

    // Compare the damage reported to the timeline with the HP spent in a local
    // phase pool. The correction is display-only;
    // Level.Timeline.damage itself is left untouched so the game-over timeline stays exact.
    [HarmonyPatch(typeof(DamageReceiver), nameof(DamageReceiver.TakeDamage))]
    [HarmonyPrefix]
    private static void TrackPoolDamageStart(DamageReceiver __instance) {
        DamagePoolSnapshots.Clear();
        DamageTrackingTimeline = null;
        if (__instance == null || __instance.type == DamageReceiver.Type.Player) {
            return;
        }

        Level level = Level.Current;
        if (level == null || level.timeline == null) {
            return;
        }

        Delegate handlers = HitboxDamage.DamageHandlers(__instance);
        if (handlers == null) {
            return;
        }

        foreach (Delegate callback in handlers.GetInvocationList()) {
            if (!(callback.Target is UnityEngine.Component actor) || actor == null || actor is HitFlash) {
                continue;
            }
            // Only the active candy miniboss contributes a local pool. The Baroness's
            // shotgun retreat counter is separate from the final shared boss HP.
            if (level is BaronessLevel && !ReferenceEquals(actor, BaronessLevelCastle.CURRENT_MINI_BOSS)) {
                continue;
            }
            float? hp = HitboxHealth.RawLocalHealth(actor);
            if (!hp.HasValue) {
                continue;
            }
            PoolHealthSnapshot snapshot = default;
            snapshot.Actor = actor;
            snapshot.Health = hp.Value;
            snapshot.SharedHealth = HitboxHealth.RawSharedHealth(actor);
            DamagePoolSnapshots.Add(snapshot);
        }

        if (DamagePoolSnapshots.Count == 0) {
            return;
        }

        DamageTrackingTimeline = level.timeline;
        DamageTrackingBefore = level.timeline.damage;
    }

    [HarmonyPatch(typeof(DamageReceiver), nameof(DamageReceiver.TakeDamage))]
    [HarmonyPostfix]
    private static void TrackPoolDamageEnd() {
        if (DamageTrackingTimeline == null || DamagePoolSnapshots.Count == 0) {
            DamagePoolSnapshots.Clear();
            DamageTrackingTimeline = null;
            return;
        }

        Level level = Level.Current;
        Level.Timeline timeline = level?.timeline;
        if (timeline == null || !ReferenceEquals(timeline, DamageTrackingTimeline)) {
            DamagePoolSnapshots.Clear();
            DamageTrackingTimeline = null;
            return;
        }

        float reportedDelta = timeline.damage - DamageTrackingBefore;
        bool localHealthDecreased = false;
        float largestLoss = 0f;
        foreach (PoolHealthSnapshot snapshot in DamagePoolSnapshots) {
            float before = snapshot.Health;
            float after;
            if (snapshot.Actor == null) {
                after = 0f;
            } else {
                if (snapshot.SharedHealth.HasValue) {
                    float? sharedNow = HitboxHealth.RawSharedHealth(snapshot.Actor);
                    if (sharedNow.HasValue && sharedNow.Value < snapshot.SharedHealth.Value) {
                        // A shared boss pool absorbed this hit; the local field isn't the timeline pool.
                        continue;
                    }
                }
                float? hp = HitboxHealth.RawLocalHealth(snapshot.Actor);
                if (!hp.HasValue || hp.Value > before) {
                    continue;
                }
                after = hp.Value;
            }
            // More pellets can land after the killing hit. A further decrease below
            // zero is real damage reported to the timeline, but spends no phase HP.
            if (after < before) {
                localHealthDecreased = true;
            }
            float loss = Math.Max(0f, before) - Math.Max(0f, after);
            if (loss > largestLoss) {
                largestLoss = loss;
            }
        }

        // Some candy minibosses die strictly below zero. After an exact-zero hit
        // the next shot can report only a negative overkill refund. Reconcile
        // both directions here, but never count unrelated enemies as boss HP.
        float correction = reportedDelta - largestLoss;
        if (localHealthDecreased && (correction > 0f || (level is BaronessLevel && correction < 0f))) {
            DebugInfo.AddTimelinePoolCorrection(timeline, correction);
        }

        DamagePoolSnapshots.Clear();
        DamageTrackingTimeline = null;
    }

    private static void Debug_ToggleNoDamage() {
        Misc.DEBUG_DO_NO_DAMAGE = !Misc.DEBUG_DO_NO_DAMAGE;
    }

    private static void Gain1ExCard() {
        PlayerStatsManager[] array = FindObjectsOfType<PlayerStatsManager>();
        foreach (PlayerStatsManager statesManager in array) {
            statesManager.DebugAddSuper();
        }
    }

    private static void Gain5ExCards() {
        PlayerStatsManager[] array2 = FindObjectsOfType<PlayerStatsManager>();
        foreach (PlayerStatsManager statsManager in array2) {
            statsManager.DebugFillSuper();
        }
    }

    private static void SwapBetweenFrameLimit() {
        if (Application.targetFrameRate == 60) {
            Application.targetFrameRate = -1;
            Toast.Show("60 FPS");
        } else {
            Application.targetFrameRate = 60;
            Toast.Show("Unlimited FPS");
        }
    }

    private static void FastForward() {
        Time.timeScale = Settings.FastForwardSpeed.Value;
    }

    private static void NormalSpeed() {
        Time.timeScale = 1f;
    }

    private static void ClearCharmsSupers() {
        if (PlayerData.Data.Loadouts.GetPlayerLoadout(PlayerId.PlayerOne) is { } playerLoadout1) {
            playerLoadout1.charm = Charm.None;
            playerLoadout1.super = Super.None;
        }

        if (PlayerData.Data.Loadouts.GetPlayerLoadout(PlayerId.PlayerTwo) is { } playerLoadout2) {
            playerLoadout2.charm = Charm.None;
            playerLoadout2.super = Super.None;
        }

        Toast.Show("Clear CHARMS and SUPERS");
    }

    [HarmonyPatch(typeof(DicePalaceMainLevelGameManager), nameof(DicePalaceMainLevelGameManager.start_mini_boss_cr), MethodType.Enumerator)]
    [HarmonyILManipulator]
    public static void OnMinibossStart(ILContext il) {
        ILCursor ilCursor = new(il);
        while (ilCursor.TryGotoNext(MoveType.After, i => i.OpCode == OpCodes.Stfld && i.Operand.ToString().Contains("time"))) {
            ilCursor.Emit(OpCodes.Call, typeof(Misc).GetMethod(nameof(SetIsMinibossStartingKingDice), BindingFlags.Static | BindingFlags.Public));
            break;
        }
    }

    public static void SetIsMinibossStartingKingDice() {
        DebugInfo.isMinibossStartingKingDice = true;
    }

    [HarmonyPatch(typeof(SlimeLevelSlime), nameof(SlimeLevelSlime.TurnBig))]
    [HarmonyPrefix]
    public static void SignalSpriteSwapSlime() {
        DebugInfo.RecordSpriteSwap();
    }

    [HarmonyPatch(typeof(MouseLevelBrokenCanMouse), nameof(MouseLevelBrokenCanMouse.StartPattern))]
    [HarmonyPrefix]
    public static void SignalSpriteSwapMouse() {
        DebugInfo.RecordSpriteSwap();
    }

    [HarmonyPatch(typeof(WeaponBouncer), "fireEx")]
    [HarmonyPostfix]
    public static void OnLobberEXFired(AbstractProjectile __result) {
        DebugInfo.RecordLobberShot(__result);
    }

    [HarmonyPatch(typeof(WeaponBouncerProjectile), nameof(WeaponBouncerProjectile.Die))]
    [HarmonyILManipulator]
    public static void OnLobberEXExplosion(ILContext il) {
        // Observe the actual EX blast. Other weapons share its Create method.
        ILCursor cursor = new(il);
        cursor.GotoNext(MoveType.After, i => i.MatchCallvirt<WeaponArcProjectileExplosion>("Create") ||
                                             i.MatchCall<WeaponArcProjectileExplosion>("Create"));
        cursor.Emit(OpCodes.Dup);
        cursor.Emit(OpCodes.Ldarg_0);
        cursor.Emit(OpCodes.Call, AccessTools.Method(typeof(DebugInfo), nameof(DebugInfo.RecordLobberExplosion)));
    }

    [HarmonyPatch(typeof(WinScreenTicker), nameof(WinScreenTicker.stars_tally_up_cr), MethodType.Enumerator)]
    [HarmonyILManipulator]
    public static void OnStarSkipInput(ILContext il) {
        ILCursor ilCursor = new(il);
        while (ilCursor.TryGotoNext(MoveType.After, i => i.OpCode == OpCodes.Ldstr && i.Operand.ToString().Contains("win_skill_lvl"))) {
            ilCursor.Index++;
            ilCursor.Emit(OpCodes.Call, typeof(Misc).GetMethod(nameof(SetStarSkipTime), BindingFlags.Static | BindingFlags.Public));
            break;
        }
    }

    public static void SetStarSkipTime() {
        DebugInfo.onWinScreenStarFrame = DebugInfo.winScreenFrameCounter;
    }

    [HarmonyPatch(typeof(WinScreen), nameof(WinScreen.Awake))]
    [HarmonyPrefix]
    public static void OnAwake() {
        DebugInfo.winScreenFrameCounter = 0;
        DebugInfo.onWinScreenButtonPressFrame = 0;
        DebugInfo.onWinScreenStarFrame = 0;
        DebugInfo.winScreenStarSkipFrameOffset = 0;
        DebugInfo.winScreenStarSkipFrameList = [ 0, 0 ];
    }

    public static bool DEBUG_DO_NO_DAMAGE = false;
}
