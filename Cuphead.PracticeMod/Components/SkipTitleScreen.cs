using BepInEx.CupheadPracticeMod.Config;
using UnityEngine.SceneManagement;

namespace BepInEx.CupheadPracticeMod.Components;

public class SkipTitleScreen : PluginComponent {
    private void Update() {
        if (Settings.SkipTitleScreen.Value && SceneManager.GetActiveScene().name == nameof(Scenes.scene_title)) {
#if !v1_0 && !v1_1
            CreditsScreen.goodEnding = true;
#endif
            SettingsData.Data.hasBootedUpGame = true;
            // StartScreen normally listens before enabling joins. PlayerManager
            // invokes the event unconditionally, even after we skip to slot select.
            PlayerManager.OnPlayerJoinedEvent -= OnSkippedTitleJoin;
            PlayerManager.OnPlayerJoinedEvent += OnSkippedTitleJoin;
            PlayerManager.SetPlayerCanJoin(PlayerId.PlayerOne, true, false);
            SceneLoader.LoadScene(Scenes.scene_slot_select, SceneLoader.Transition.Iris, SceneLoader.Transition.Fade, SceneLoader.Icon.None);
        }
    }

    private static void OnSkippedTitleJoin(PlayerId player) {
        // The title listener's only job was to request slot select. We already did.
        if (player == PlayerId.PlayerOne)
            PlayerManager.OnPlayerJoinedEvent -= OnSkippedTitleJoin;
    }

    private void OnDestroy() {
        PlayerManager.OnPlayerJoinedEvent -= OnSkippedTitleJoin;
    }
}
