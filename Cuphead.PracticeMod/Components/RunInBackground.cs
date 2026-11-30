using System;
using BepInEx.CupheadPracticeMod.Config;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Components;

public class RunInBackground : PluginComponent {
    private void Awake() {
        Application.runInBackground = Settings.RunInBackground.Value;
        Settings.RunInBackground.SettingChanged += RunInBackgroundOnSettingChanged;
    }

    private void RunInBackgroundOnSettingChanged(object sender, EventArgs e) {
        Application.runInBackground = Settings.RunInBackground.Value;
    }
}