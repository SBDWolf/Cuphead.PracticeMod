using System;
using BepInEx.CupheadPracticeMod.Components;

namespace BepInEx.CupheadPracticeMod.Rng;

public class RngCore : PluginComponent {
    private void Awake() {
        RngProfiles.Initialize();
        HookHelper.ActiveSceneChanged(() => RngState.ResetSession());
    }
}
