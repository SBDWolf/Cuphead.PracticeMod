using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Components;

/// <summary>Stage loader override for Elder Kettle's House (Levels.House): chooses whether the
/// scene plays the first-time Elder Kettle intro cutscene (the dialoguer float 0 flow that
/// housePattern_cr starts when it is still 0) or loads without it.</summary>
public class HouseLoadOverride : PluginComponent {
    private static HouseLoadOptions pending;
    private static HouseLoadOptions active;
    private static bool dialoguerOverridden;
    private static int dialoguerVariableId;
    private static float baselineFloat;
    private static float liveFloatAtSave;

    private void Awake() {
        HookHelper.ActiveSceneChanged((previous, next) => {
            if (next.name != "scene_level_house_elder_kettle" && next.name != "scene_load_helper") {
                Clear();
            }
        });
    }

    internal static void Request(HouseLoadOptions options) {
        Clear();
        pending = CloneOptions(options);
    }

    private static HouseLoadOptions CloneOptions(HouseLoadOptions source) {
        if (source == null) {
            return null;
        }
        return new HouseLoadOptions {
            Cutscene = source.Cutscene
        };
    }

    public static void Clear() {
        RestoreDialoguer();
        pending = null;
        active = null;
    }

    private static void RestoreDialoguer() {
        if (dialoguerOverridden) {
            Dialoguer.SetGlobalFloat(dialoguerVariableId, baselineFloat);
            dialoguerOverridden = false;
        }
    }

    [HarmonyPatch(typeof(HouseLevel), "Start")]
    [HarmonyPostfix]
    private static void StartPostfix(HouseLevel __instance) {
        HouseLoadOptions options = pending ?? active;
        if (options == null || __instance == null) {
            return;
        }
        Traverse traverse = Traverse.Create(__instance);
        int variableId = traverse.Field("dialoguerVariableID").GetValue<int>();
        GameObject tutorial = traverse.Field("tutorialGameObject").GetValue<GameObject>();
        float vanillaFloat = Dialoguer.GetGlobalFloat(variableId);

        RestoreDialoguer();
        pending = null;
        active = CloneOptions(options);
        dialoguerVariableId = variableId;
        baselineFloat = vanillaFloat;

        if (active.Cutscene == HouseCutscene.With) {
            // recreate the fresh-save state vanilla Start produces before the intro: the
            // dialoguer float is 0 (which also selects the first-time dialogue phase), the
            // tutorial prompt stays hidden until the ElderKettleFirstWeapon message enables
            // it, and 1.1+ treats the intro as an ending sequence (no pause).
            Dialoguer.SetGlobalFloat(variableId, 0f);
            dialoguerOverridden = true;
            if (tutorial != null) {
                tutorial.SetActive(false);
            }
#if !v1_0
            SetEnding(__instance, true);
#endif
            return;
        }

        // Without: a progressed save already leaves the float nonzero so housePattern_cr never
        // starts the dialogue. On a fresh save vanilla Start entered the first-time branch, so
        // undo its cutscene preparation; the BeginDialogue prefix suppresses the dialogue.
        if (vanillaFloat == 0f) {
            if (tutorial != null) {
                tutorial.SetActive(true);
            }
#if !v1_0
            SetEnding(__instance, false);
#endif
        }
    }

    [HarmonyPatch(typeof(HouseElderKettle), "BeginDialogue")]
    [HarmonyPrefix]
    private static bool BeginDialoguePrefix() {
        return active == null || active.Cutscene != HouseCutscene.Without;
    }

    // Saves copy the live Dialoguer globals into the save file, so present the vanilla value
    // while saving and re-apply the forced value afterwards.
    [HarmonyPatch(typeof(PlayerData), "SaveCurrentFile")]
    [HarmonyPrefix]
    private static void SavePrefix() {
        if (dialoguerOverridden) {
            liveFloatAtSave = Dialoguer.GetGlobalFloat(dialoguerVariableId);
            Dialoguer.SetGlobalFloat(dialoguerVariableId, baselineFloat);
        }
    }

    [HarmonyPatch(typeof(PlayerData), "SaveCurrentFile")]
    [HarmonyPostfix]
    private static void SavePostfix() {
        if (dialoguerOverridden) {
            Dialoguer.SetGlobalFloat(dialoguerVariableId, liveFloatAtSave);
        }
    }

    [HarmonyPatch(typeof(HouseLevel), "OnDestroy")]
    [HarmonyPrefix]
    private static void DestroyPrefix() {
        bool sameSceneReload = SceneLoader.CurrentLevel == Levels.House &&
            SceneLoader.SceneName == LevelProperties.GetLevelScene(Levels.House);
        RestoreDialoguer();
        if (sameSceneReload) {
            if (pending == null && active != null) {
                pending = CloneOptions(active);
            }
            active = null;
            return;
        }
        Clear();
    }

#if !v1_0
    private static void SetEnding(Level level, bool ending) {
        if (level == null) {
            return;
        }
        PropertyInfo property = AccessTools.Property(typeof(Level), "Ending");
        MethodInfo setter = property != null ? property.GetSetMethod(true) : null;
        if (setter != null) {
            setter.Invoke(level, new object[] { ending });
        }
    }
#endif
}
