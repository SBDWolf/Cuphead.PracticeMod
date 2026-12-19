using UnityEngine.SceneManagement;

namespace BepInEx.CupheadPracticeMod.Rng;

public class RngCore : PluginComponent {
    private void Awake() {
        RngProfiles.Initialize();
        // Cuphead loads scenes in Single mode. Clear the outgoing fight before
        // the next Awake draws a form. activeSceneChanged can fall between
        // PartialInit (Awake) and LevelInit (Start), splitting one fight's draw.
        SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    private void OnDestroy() {
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
    }

    private static void OnSceneUnloaded(Scene scene) {
        RngState.ResetSession();
    }
}
