using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace BepInEx.CupheadPracticeMod.Components;

public class HookHelper : PluginComponent {
    private static Harmony harmony;
    private static readonly List<UnityAction<Scene, Scene>> Actions = new();

    public static void ActiveSceneChanged(UnityAction<Scene, Scene> action) {
        Actions.Add(action);
        SceneManager.activeSceneChanged += action;
    }

    public static void ActiveSceneChanged(Action action) {
        void UnityAction(Scene _, Scene __) => action();
        Actions.Add(UnityAction);
        SceneManager.activeSceneChanged += UnityAction;
    }

    private void Awake() {
        harmony = new Harmony(typeof(HookHelper).Assembly.FullName);
        PatchAllSafely();
        EnsureStageLoadPatches(typeof(WinScreenLoadOverride), AccessTools.Method(typeof(WinScreen), "Awake"));
        EnsureStageLoadPatches(typeof(DiceGateLoadOverride), AccessTools.Method(typeof(DiceGateLevel), "Start"));
        EnsureStageLoadPatches(typeof(HouseLoadOverride), AccessTools.Method(typeof(HouseLevel), "Start"));
        EnsureStageLoadPatches(typeof(MausoleumLoadOverride), AccessTools.Method(typeof(MausoleumLevel), "Awake"));
        EnsureStageLoadPatches(typeof(StageLoadTiming), AccessTools.Method(typeof(Level), "Start"));
        EnsureStageLoadPatches(typeof(LoopLastScene), LoopLastScene.LoadSceneTarget);
    }

    // One broken patch must not abort the whole plugin initialization: patch class by class,
    // keep going past failures, and log exactly which class could not be patched.
    private static void PatchAllSafely() {
        Type[] types;
        try {
            types = typeof(HookHelper).Assembly.GetTypes();
        } catch (ReflectionTypeLoadException exception) {
            List<Type> loaded = new List<Type>();
            foreach (Type type in exception.Types) {
                if (type != null) {
                    loaded.Add(type);
                }
            }
            types = loaded.ToArray();
        }

        foreach (Type type in types) {
            if (type.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) {
                continue;
            }
            try {
                harmony.PatchAll(type);
            } catch (Exception exception) {
                Logger.LogError($"Failed to patch {type.FullName}: {exception.Message}");
            }
        }
    }

    private static void EnsureStageLoadPatches(Type patchClass, MethodBase target) {
        if (target != null && HasPatchFrom(target, patchClass)) {
            return;
        }
        harmony.PatchAll(patchClass);
    }

    private static bool HasPatchFrom(MethodBase target, Type patchClass) {
        HarmonyLib.Patches info = Harmony.GetPatchInfo(target);
        if (info == null) {
            return false;
        }
        if (info.Prefixes != null) {
            foreach (HarmonyLib.Patch patch in info.Prefixes) {
                if (patch.PatchMethod != null && patch.PatchMethod.DeclaringType == patchClass) {
                    return true;
                }
            }
        }
        if (info.Postfixes != null) {
            foreach (HarmonyLib.Patch patch in info.Postfixes) {
                if (patch.PatchMethod != null && patch.PatchMethod.DeclaringType == patchClass) {
                    return true;
                }
            }
        }
        return false;
    }

    private void OnDestroy() {
        harmony.UnpatchSelf();
        foreach (UnityAction<Scene, Scene> action in Actions) {
            SceneManager.activeSceneChanged -= action;
        }
        Actions.Clear();
    }
}