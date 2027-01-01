using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Savestate;

[HarmonyPatch]
internal static class PausedCapture {
    internal static float ResumeScale =>
        Components.FrameAdvance.ResumeSpeed ?? Components.FastForwardController.BaseSpeed;

    // AudioSource.Pause makes isPlaying false. Remember the active source/clip
    // pairs before Cuphead pauses SFX, without retaining any scene objects.
    private static readonly Dictionary<int, int> playing = new Dictionary<int, int>();

    [HarmonyPrefix, HarmonyPatch(typeof(LevelPauseGUI), "OnPause")]
    private static void BeforePause() {
        playing.Clear();
        foreach (var source in Object.FindObjectsOfType<AudioSource>())
            if (source.isPlaying && source.clip != null)
                playing[source.GetInstanceID()] = source.clip.GetInstanceID();
    }

    internal static bool WasPlaying(AudioSource source) =>
        PauseManager.state == PauseManager.State.Paused &&
        playing.TryGetValue(source.GetInstanceID(), out int clip) &&
        source.clip != null && source.clip.GetInstanceID() == clip;

    // Supers, parries, co-op prompts and level endings also use PauseManager.
    // Only the settled, visible level pause menu represents a user pause.
    internal static LevelPauseGUI Menu() {
        if (PauseManager.state != PauseManager.State.Paused) return null;
        var menu = Object.FindObjectOfType<LevelPauseGUI>();
        if (menu == null || menu.state != AbstractPauseGUI.State.Paused) return null;
        var group = menu.GetComponent<CanvasGroup>();
        return group != null && group.interactable && group.alpha > 0f ? menu : null;
    }

    // PauseManager, preEnabled flags and the pause canvas are already in the
    // snapshot. Replaying Pause/Unpause would overwrite those saved flags.
    // The mixer, paused SFX and device join/switch permissions live outside
    // the portable snapshot. Follow LevelPauseGUI without replaying its input.
    internal static void Restore(bool wasInMenu) {
        bool paused = Menu() != null;
        if (paused != wasInMenu) {
#if v1_3
            bool canSwitch = paused && PlatformHelper.CanSwitchUserFromPause;
#else
            bool canSwitch = paused;
#endif
            PlayerManager.SetPlayerCanSwitch(PlayerId.PlayerOne, canSwitch);
            PlayerManager.SetPlayerCanSwitch(PlayerId.PlayerTwo, canSwitch);
            PlayerManager.SetPlayerCanJoin(PlayerId.PlayerTwo, !paused, !paused);
        }
        if (paused) {
            // Destroyed Unity references may deserialize as actual nulls.
            // Vanilla dispatches OnUnpause before pruning its children.
            var children = (List<AbstractPausableComponent>)AccessTools.Field(typeof(PauseManager), "children").GetValue(null);
            children.RemoveAll(child => child == null);
            BeforePause();
            AudioManager.HandleSnapshot(AudioManager.Snapshots.Paused.ToString(), 0.15f);
            AudioManager.PauseAllSFX();
        } else if (wasInMenu) {
            AudioManager.SnapshotReset(Level.Current.CurrentScene.ToString(), 0.1f);
            AudioManager.UnpauseAllSFX();
        }
    }
}
