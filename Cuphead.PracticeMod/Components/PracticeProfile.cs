using System;

namespace BepInEx.CupheadPracticeMod.Components;

internal static class PracticeProfile {
    internal static void Populate(PlayerData data) {
        data.IsHardModeAvailable = data.IsTutorialCompleted = data.IsFlyingTutorialCompleted = true;
        data.hasMadeFirstPurchase = data.hasBeatenAnyBossOnEasy = data.hasUnlockedFirstSuper = true;
        data.unlockedBlackAndWhite = data.unlocked2Strip = true;
        data.CurrentMap = Scenes.scene_map_world_1;
        foreach (Scenes isle in new[] { Scenes.scene_map_world_1, Scenes.scene_map_world_2, Scenes.scene_map_world_3 }) {
            var map = data.GetMapData(isle);
            map.hasVisitedDieHouse = map.hasKingDiceDisappeared = true;
        }
        Complete(data, Level.world1BossLevels, LevelScoringData.Grade.S);
        Complete(data, Level.world2BossLevels, LevelScoringData.Grade.S);
        Complete(data, Level.world3BossLevels, LevelScoringData.Grade.S);
        Complete(data, Level.world4BossLevels, LevelScoringData.Grade.S);
        Complete(data, Level.platformingLevels, LevelScoringData.Grade.P);
        Complete(data, new[] {
            Levels.Tutorial, Levels.ShmupTutorial, Levels.Mausoleum,
            Levels.DicePalaceBooze, Levels.DicePalaceChips, Levels.DicePalaceCigar,
            Levels.DicePalaceDomino, Levels.DicePalaceRabbit, Levels.DicePalaceFlyingHorse,
            Levels.DicePalaceRoulette, Levels.DicePalaceEightBall, Levels.DicePalaceFlyingMemory
        });
        Collect(data, BaseCoins);
#if v1_2 || v1_3
        data.coinManager.hasMigratedCoins = true;
#endif
        foreach (var row in data.coinManager.LevelsAndCoins) {
            if (Array.IndexOf(Level.platformingLevels, row.level) < 0) continue;
            row.Coin1Collected = row.Coin2Collected = row.Coin3Collected = true;
            row.Coin4Collected = row.Coin5Collected = true;
        }

        Dialoguer.SetGlobalVariablesState(data.dialoguerState);
        SetQuests(0, new[] {
            8, 2, 3, 1, 1, 1, // Elder Kettle, Wolfgang, Ludwig, Chip Axe, Quint, Canteen
            1, 2, 2, 0, 2,    // Mac, shortcut, juggler, arcade, reunited quartet
            3, 1, 1, 4, 0,    // Scholar, Angel, Canteen, Legendary Chalice, Quadratus
            2, 1, 0, 2, 3     // Die houses, pacifist, professional
        });
#if v1_3
        if (DLCManager.DLCEnabled()) {
            // The boatman rebuilds his dialogue and destination list from visit
            // flags. Visited maps need a valid return point on first direct load.
            foreach (Scenes isle in new[] { Scenes.scene_map_world_1, Scenes.scene_map_world_2,
                Scenes.scene_map_world_3, Scenes.scene_map_world_DLC }) {
                var map = data.GetMapData(isle);
                map.sessionStarted = true;
                map.enteringFrom = PlayerData.MapData.EntryMethod.Boatman;
            }
            data.IsHardModeAvailableDLC = data.IsChaliceTutorialCompleted = true;
            data.hasBeatenAnyDLCBossOnEasy = data.hasUnlockedBoatman = data.hasTalkedToChaliceFan = true;
            data.curseCharmPuzzleComplete = data.unlockedChaliceRecolor = true;
            data.djimmiFreed = data.djimmiFreedDLC = true;
            data.curseCharmPuzzleOrder = new[] { 7, 5, 4 };
            Complete(data, Level.worldDLCBossLevelsWithSaltbaker, LevelScoringData.Grade.S);
            Complete(data, Level.kingOfGamesLevelsWithCastle);
            Complete(data, new[] { Levels.ChaliceTutorial, Levels.Graveyard });
            foreach (Levels level in Level.chaliceLevels) {
                var record = data.GetLevelData(level);
                record.completedAsChaliceP1 = record.completedAsChaliceP2 = true;
            }
            foreach (Levels level in CharmCurse.CountableLevels) {
                var record = data.GetLevelData(level);
                record.curseCharmP1 = record.curseCharmP2 = true;
            }
            Collect(data, DlcCoins);
            SetQuests(22, new[] {
                1, 1, 3, 2,       // Boatman, Saltbaker, Newsie, Chalice fan
                7, 5, 4, 0, 0,    // Contest results match the graveyard puzzle
                0, 0, 0, 0, 0,    // Unused accomplishments
                6, 3, 1, 1, 0, 2, -2 // King, fast victories, winner, Newsie coins, dialogue, ghost, victory
            });
        }
#endif
        data.dialoguerState = Dialoguer.GetGlobalVariablesState();
        Unlock(data, PlayerId.PlayerOne);
        Unlock(data, PlayerId.PlayerTwo);
    }

    private static void Complete(PlayerData data, Levels[] levels, LevelScoringData.Grade? grade = null) {
        foreach (Levels level in levels) {
            var record = data.GetLevelData(level);
            record.played = record.completed = true;
            if (grade.HasValue) {
                record.difficultyBeaten = Level.Mode.Hard;
                record.grade = grade.Value;
            }
        }
    }

    private static void Unlock(PlayerData data, PlayerId player) {
        // Fresh loadouts already own both Peashooters. Preserve any F7 equipment choices.
        data.Gift(player, Weapon.level_weapon_spreadshot);
        data.Gift(player, Weapon.level_weapon_homing);
        data.Gift(player, Weapon.level_weapon_boomerang);
        data.Gift(player, Weapon.level_weapon_charge);
        data.Gift(player, Weapon.level_weapon_bouncer);
        data.Gift(player, Weapon.plane_weapon_bomb);
        data.Gift(player, Super.level_super_beam);
        data.Gift(player, Super.level_super_invincible);
        data.Gift(player, Super.level_super_ghost);
        data.Gift(player, Charm.charm_health_up_1);
        data.Gift(player, Charm.charm_health_up_2);
        data.Gift(player, Charm.charm_super_builder);
        data.Gift(player, Charm.charm_smoke_dash);
        data.Gift(player, Charm.charm_parry_plus);
        data.Gift(player, Charm.charm_parry_attack);
#if v1_3
        if (DLCManager.DLCEnabled()) {
            foreach (Weapon weapon in PlayerData.WeaponsDLC) data.Gift(player, weapon);
            foreach (Charm charm in PlayerData.CharmsDLC) data.Gift(player, charm);
        }
#endif
        var loadout = data.Loadouts.GetPlayerLoadout(player);
        loadout.HasEquippedSecondarySHMUPWeapon = loadout.HasEquippedSecondaryRegularWeapon = true;
        data.SetNumParriesInRow(player, 4);
    }

    private static void SetQuests(int first, int[] values) {
        for (int i = 0; i < values.Length; i++) Dialoguer.SetGlobalFloat(first + i, values[i]);
    }

    private static void Collect(PlayerData data, string[] ids) {
        foreach (string id in ids) {
            data.coinManager.coins.Add(new PlayerData.PlayerCoinProperties(id) {
                collected = true, player = PlayerId.PlayerOne
            });
        }
    }

    // Scene and NPC pickup keys. The game checks individual IDs for pickups
    // and counts unique records for completion. All currency has been spent.
    private static readonly string[] BaseCoins = {
        "scene_level_tutorial::Level_Coin :: a53bbd1a-734e-4e60-ada8-d11c62eabcec",
        "3905cd6a-cb93-4ddf-b28e-4eb47a75e44a",
        "c3163fc3-153e-4e1c-ab64-3928c453c166",
        "67ac3062-44f1-4a8e-be51-11dbd49bd2c4",
        "f1273375-55e6-4fb2-a38f-c04eefa1344d",
        "36236297-d3e6-4e0e-8e1e-668fae324f89",
        "675028e9-b9d6-4d31-8536-8ff8e98e2ddf",
        "1782e7b4-2edf-45c0-b312-3083397307bf",
        "e312336e-010f-4ea4-975b-922aca63629e",
        "43dfad5b-65dc-42f1-9ab3-25e0174f4ee8",
        "scene_level_platforming_1_1F::Level_Coin :: 5fd52d1b-a7f2-43a6-80e2-cb170cbc7d4d",
        "scene_level_platforming_1_1F::Level_Coin :: 63c021bf-52f0-41de-bedf-c77117d244cc",
        "scene_level_platforming_1_1F::Level_Coin :: 245037a6-1fa2-4167-a631-0723abff8138",
        "scene_level_platforming_1_1F::Level_Coin :: eaefb009-c117-4b9a-96c1-7abc5558d213",
        "scene_level_platforming_1_1F::Level_Coin :: 5526f7bc-a902-4c13-9e7a-1632a5abe378",
        "scene_level_platforming_1_2F::Level_Coin :: 323989de-349e-4740-a764-dbc12217a27c",
        "scene_level_platforming_1_2F::Level_Coin :: 55a46261-b14c-4065-9ada-18524eaed9f3",
        "scene_level_platforming_1_2F::Level_Coin :: da0983f6-62d4-4ace-81f2-cad7181d5fe9",
        "scene_level_platforming_1_2F::Level_Coin :: 7088ec51-4792-49c0-ab2c-c45ec9deb9f0",
        "scene_level_platforming_1_2F::Level_Coin :: e02954c1-ff76-4ba4-849f-90aae53a7787",
        "scene_level_platforming_2_1F::Level_Coin :: 24ef654a-a65b-4a1c-b5e5-c3c64e250646",
        "scene_level_platforming_2_1F::Level_Coin :: b8d96f03-d264-4a61-9ab9-07de34f660aa",
        "scene_level_platforming_2_1F::Level_Coin :: 383d9b3b-c280-4825-a6b3-1a21fe42d0ac",
        "scene_level_platforming_2_1F::Level_Coin :: f1b99bcd-0fa8-4aac-9a54-f310e173ddf9",
        "scene_level_platforming_2_1F::Level_Coin :: c763ef21-2ee7-491c-a143-b906856fed6c",
#if v1_0
        "scene_level_platforming_2_2F::Level_Coin :: d8d1b996-c4ef-4586-9c69-a3f18ebaeece",
        "scene_level_platforming_3_1F::Level_Coin :: 01b6dc66-dd9a-4a6f-ac4d-e93a173395ef",
        "scene_level_platforming_3_1F::Level_Coin :: 6c032ae2-7bb9-4236-abc4-c27177201615",
        "scene_level_platforming_3_1F::Level_Coin :: 2b7cac59-e975-47f2-bf74-e49cb612266a",
        "scene_level_platforming_3_1F::Level_Coin :: 5e1c290f-e2a4-4410-a52c-ba41ce7e56c5",
        "scene_level_platforming_3_1F::Level_Coin :: 05b62218-8f30-4d74-bab4-7d27f4e0ab90",
#else
        "scene_level_platforming_2_2F::Level_Coin :: 9025a0e9-fff1-4f14-93d1-1930eef27405",
        "scene_level_platforming_3_1F::Level_Coin :: 26ba2e1d-4b0a-4964-ba4d-f58655ef47db",
        "scene_level_platforming_3_1F::Level_Coin :: 0f13fbe6-1041-445f-97ed-1bbe2cb0339e",
        "scene_level_platforming_3_1F::Level_Coin :: 0086a9b3-87b8-4406-b97b-b94a1fd60bb0",
        "scene_level_platforming_3_1F::Level_Coin :: 0a6fbbe4-5c13-4b17-9b58-91e7bbdacde4",
        "scene_level_platforming_3_1F::Level_Coin :: beb664ad-5577-4055-9164-b1b2f77430f3",
#endif
        "scene_level_platforming_2_2F::Level_Coin :: 284ea6f9-5db4-4f80-b0e5-1d9513a8acb7",
        "scene_level_platforming_2_2F::Level_Coin :: 43a8fc82-b8b8-4a92-b56f-c3e718b46b2c",
        "scene_level_platforming_2_2F::Level_Coin :: bf86d025-4524-4ce8-ba07-540ef3f61ed8",
        "scene_level_platforming_2_2F::Level_Coin :: a7c0e2b9-9560-4ed7-a3a4-428365222cb9",
        "scene_level_platforming_3_2F::Level_Coin :: 5da68904-6505-4841-9684-71d2931c1bd6",
        "scene_level_platforming_3_2F::Level_Coin :: 999c9b0d-d554-471d-ad96-ee6d57ccfd19",
        "scene_level_platforming_3_2F::Level_Coin :: cf0a7cae-d8d9-4be0-9502-8b8544606e04",
        "scene_level_platforming_3_2F::Level_Coin :: e671db16-cf6e-421c-937c-2b6f5c7ad0e7",
        "scene_level_platforming_3_2F::Level_Coin :: 084a7b75-e752-452f-8710-687db1e165fe",
    };

#if v1_3
    private static readonly string[] DlcCoins = {
        "619e92f1-e0fd-4f6e-9c2d-5ce5dbaf393f",
        "scene_level_chalice_tutorial::Level_Coin :: 578c0218-df9e-4cdd-932a-a1277b5b7129",
        "a37b3d37-a32e-4b88-a583-34489496494d",
        "25f15554-d229-4330-96cc-ac8a13c18ea0",
        "eacf4228-e200-4839-9d79-3439cfcc5824",
        "47f7edb1-b5c5-4afb-9acb-a46f5e6df557",
        "3826615a-498b-4158-af7b-0d01acbc18c8",
        "d52b1cc6-414c-4a7c-9f8a-250316566d58",
        "fc2c48cd-5dec-472a-ae18-dccfc94232c6",
        "16732bc8-7230-467a-a9ac-ff9c62ab7657",
        "e0c6e8bc-0c56-4e52-a9a1-c53887f5ca4c",
        "19090606-09e8-4e56-92ac-e08200926b94",
        "39bfe6d8-0dbc-4886-9998-52c67b57969e",
        "7f3422f5-6650-497f-9c35-9735b64100d6",
        "9970ad6a-560a-4ae3-9d15-a6b636b67024",
        "3367b9b0-da35-4c81-a895-2720862b5b1b",
    };
#endif
}
