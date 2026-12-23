using System;
using BepInEx.Configuration;
using BepInEx.CupheadPracticeMod.Menu;
using Loadout = PlayerData.PlayerLoadouts.PlayerLoadout;

namespace BepInEx.CupheadPracticeMod.Components;

// Keep only the four selectable slots. Progress, tutorial prompts and other
// transient loadout fields always come from the fresh practice profile.
internal sealed class PracticeEquipment {
    private static readonly PracticeEquipment One = new("Player 1");
    private static readonly PracticeEquipment Two = new("Player 2");

    private readonly ConfigEntry<Weapon> primary;
    private readonly ConfigEntry<Weapon> secondary;
    private readonly ConfigEntry<Super> super;
    private readonly ConfigEntry<Charm> charm;

    private PracticeEquipment(string player) {
        ConfigFile config = Plugin.Instance.Config;
        string section = "Practice Equipment " + player;
        primary = config.Bind(section, "Weapon 1", Weapon.level_weapon_peashot, browsable: false);
        secondary = config.Bind(section, "Weapon 2", Weapon.None, browsable: false);
        super = config.Bind(section, "Super", Super.None, browsable: false);
        charm = config.Bind(section, "Charm", Charm.None, browsable: false);
    }

    internal static PlayerData CreateProfile() {
        var data = new PlayerData();
        One.Apply(data.Loadouts.GetPlayerLoadout(PlayerId.PlayerOne));
        Two.Apply(data.Loadouts.GetPlayerLoadout(PlayerId.PlayerTwo));
        return data;
    }

    private void Apply(Loadout loadout) {
        // Ignore unused game enums and equipment from a different game version.
        if (primary.Value == Weapon.None || Array.IndexOf(EquipmentCatalog.Weapons, primary.Value) >= 0)
            loadout.primaryWeapon = primary.Value;
        if (Array.IndexOf(EquipmentCatalog.Weapons, secondary.Value) >= 0)
            loadout.secondaryWeapon = secondary.Value;
        if (Array.IndexOf(EquipmentCatalog.Supers, super.Value) >= 0)
            loadout.super = super.Value;
        if (Array.IndexOf(EquipmentCatalog.Charms, charm.Value) >= 0)
            loadout.charm = charm.Value;
    }

    internal static void Remember(PlayerData data) {
        One.Store(data.Loadouts.GetPlayerLoadout(PlayerId.PlayerOne));
        Two.Store(data.Loadouts.GetPlayerLoadout(PlayerId.PlayerTwo));
    }

    private void Store(Loadout loadout) {
        primary.Value = loadout.primaryWeapon;
        secondary.Value = loadout.secondaryWeapon;
        super.Value = loadout.super;
        charm.Value = loadout.charm;
    }
}
