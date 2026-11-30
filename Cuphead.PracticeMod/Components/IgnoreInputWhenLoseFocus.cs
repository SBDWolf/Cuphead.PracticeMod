using BepInEx.CupheadPracticeMod.Config;
using Rewired;

namespace BepInEx.CupheadPracticeMod.Components; 

public class IgnoreInputWhenLoseFocus : PluginComponent {
    private void Update() {
        if (ReInput.configuration != null) {
            ReInput.configuration.ignoreInputWhenAppNotInFocus = Settings.IgnoreInputWhenLoseFocus.Value;
        }
    }
}