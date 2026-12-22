using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace BepInEx.CupheadPracticeMod.Components;

internal sealed class FontTrackerCleanup : PluginComponent {
    // Assigning a font registers even disabled labels. If a menu is never
    // opened, its labels can be destroyed without Text.OnDisable untracking them.
    private static readonly FieldInfo Tracked = typeof(Text).Assembly
        .GetType("UnityEngine.UI.FontUpdateTracker")
        ?.GetField("m_Tracked", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
    private bool pending;

    private void OnEnable() {
        if (Tracked?.FieldType != typeof(Dictionary<Font, HashSet<Text>>)) {
            Logger.LogWarning("Font tracker cleanup unavailable on this Unity UI version.");
            return;
        }
        pending = true;
        SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    private void OnDisable() {
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
    }

    private void OnSceneUnloaded(Scene scene) {
        pending = true;
    }

    private void LateUpdate() {
        // Wait for scene teardown to finish, including any other unloads this frame.
        if (!pending) {
            return;
        }
        pending = false;
        var fonts = (Dictionary<Font, HashSet<Text>>)Tracked.GetValue(null);
        if (fonts == null) {
            return;
        }
        // Unity owns the font keys and textureRebuilt subscription. Keep every
        // live label, including hidden menus and persistent UI from other scenes.
        foreach (HashSet<Text> labels in fonts.Values) {
            UnityObjectSet.PruneDestroyed(labels);
        }
    }
}
