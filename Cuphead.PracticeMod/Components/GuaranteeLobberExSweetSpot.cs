using System.Collections.Generic;
using HarmonyLib;
using static BepInEx.CupheadPracticeMod.Config.Settings;
using static BepInEx.CupheadPracticeMod.Config.SettingsEnums;

namespace BepInEx.CupheadPracticeMod.Components;

[HarmonyPatch]
internal sealed class GuaranteeLobberExSweetSpot : PluginComponent {
    // Every EX HitGround spawns a blast, even on a dead shot. Enemy contacts
    // only do so while alive. Die sets dead before disabling the collider,
    // which can immediately dispatch nested Exit contacts on Unity 5.6.
    // Arm the correction before Die and consume it once per projectile.
    private static readonly HashSet<int> groundFirst = new();
    private static readonly HashSet<int> enemyFirst = new();

    private void FixedUpdate() {
        // Unmatched shots (floor only or enemy only) need no correction.
        groundFirst.Clear();
        enemyFirst.Clear();
    }

    [HarmonyPatch(typeof(WeaponBouncerProjectile), nameof(WeaponBouncerProjectile.HitGround))]
    [HarmonyPrefix]
    private static bool HitGround(WeaponBouncerProjectile __instance) {
        if (!__instance.isEx) return true;
        switch (GuaranteeLobberExCrit.Value) {
            case LobberCritSettings.Always:
                if (!__instance.dead) groundFirst.Add(__instance.GetInstanceID());
                break;
            case LobberCritSettings.Never:
                // The natural enemy blast replaces exactly one floor blast.
                // Keep all other floors, including their vanilla Exit blasts.
                if (enemyFirst.Remove(__instance.GetInstanceID())) return false;
                break;
        }
        return true;
    }

    [HarmonyPatch(typeof(WeaponBouncerProjectile), nameof(WeaponBouncerProjectile.OnCollisionEnemy))]
    [HarmonyPrefix]
    private static void OnCollisionEnemy(WeaponBouncerProjectile __instance) {
        if (!__instance.isEx || !__instance.CollisionDeath.Enemies) return;
        switch (GuaranteeLobberExCrit.Value) {
            case LobberCritSettings.Always:
                if (groundFirst.Remove(__instance.GetInstanceID())) __instance.Die();
                break;
            case LobberCritSettings.Never:
                if (!__instance.dead) enemyFirst.Add(__instance.GetInstanceID());
                break;
        }
    }
}
