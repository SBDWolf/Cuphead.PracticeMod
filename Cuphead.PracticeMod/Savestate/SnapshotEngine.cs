using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// Capture/restore orchestration. Both run inside the manager's end-of-frame master tick, so
/// a snapshot is always a consistent frame boundary and a restore always resumes at the same
/// phase the captured frame ended at.
/// </summary>
internal static class SnapshotEngine {
    public static Snapshot Capture(int slot) {
        Scene scene = SceneManager.GetActiveScene();
        Snapshot snapshot = new Snapshot(scene.name, slot);
        GraphWalker walker = new GraphWalker(snapshot);

        DestroyInterceptor.Prune();
        DestroyInterceptor.SnapshotPreexistingParked(snapshot);

        foreach (GameObject root in scene.GetRootGameObjects()) {
            WalkGameObject(root, snapshot, walker);
        }
        foreach (GameObject root in DestroyInterceptor.GetAliveDontDestroyRoots()) {
            WalkGameObject(root, snapshot, walker);
        }

        CoroutineTracker.Capture(snapshot, walker);
        InvokeTracker.Capture(snapshot);
        AnimatorRegistry.Capture(snapshot);
        ActivationReplay.CaptureAwokenPreCapture(snapshot);
        FieldDumper.CaptureStatics(walker);

        snapshot.UnityRandomState = UnityEngine.Random.state;
        snapshot.TimeScale = Time.timeScale;
        snapshot.AudioPaused = AudioListener.pause;

        Dictionary<string, int> componentTypes = new Dictionary<string, int>();
        bool playerCaptured = false;
        bool sallyCaptured = false;
        foreach (GameObjectRecord goRecord in snapshot.GameObjects) {
            foreach (ComponentRecord componentRecord in goRecord.Components) {
                string typeName = componentRecord.Component.GetType().Name;
                int count;
                componentTypes.TryGetValue(typeName, out count);
                componentTypes[typeName] = count + 1;
                if (componentRecord.Component is AbstractPlayerController) {
                    playerCaptured = true;
                }
                if (componentRecord.Component is TrainLevel || componentRecord.Component is DevilLevel ||
                    componentRecord.Component is DevilLevelPlatform) {
                    sallyCaptured = true;
                }
            }
        }
        List<KeyValuePair<string, int>> topTypes = new List<KeyValuePair<string, int>>(componentTypes);
        topTypes.Sort(delegate (KeyValuePair<string, int> a, KeyValuePair<string, int> b) {
            return b.Value - a.Value;
        });
        StringBuilder topLine = new StringBuilder();
        for (int i = 0; i < topTypes.Count && i < 12; i++) {
            if (i > 0) {
                topLine.Append(", ");
            }
            topLine.Append(topTypes[i].Key).Append(" x").Append(topTypes[i].Value);
        }
            Plugin.Log.LogInfo($"Savestate: player captured: {playerCaptured}, diagnostic types captured: {sallyCaptured}");
        Plugin.Log.LogInfo($"Savestate: captured components: {topLine}");
        LogDragonBackground("captured");
        LogProbe("captured", true);

        Plugin.Log.LogInfo($"Savestate: captured slot {slot + 1}: {snapshot.GameObjects.Count} GameObjects, {snapshot.PlainNodes.Count} graph nodes, {snapshot.Statics.Count} static fields");
        return snapshot;
    }

    private static void WalkGameObject(GameObject gameObject, Snapshot snapshot, GraphWalker walker) {
        if (FieldDumper.IsModObject(gameObject) || snapshot.Identity.Contains(gameObject)) {
            return;
        }
        if (DestroyInterceptor.IsParked(gameObject)) {
            // Deferred-destroy junk from before this capture; restore cleans it up.
            return;
        }
        snapshot.Identity.Add(gameObject);

        GameObjectRecord record = new GameObjectRecord(gameObject) {
            ActiveInHierarchy = gameObject.activeInHierarchy,
            ActiveSelf = gameObject.activeSelf,
            Tag = gameObject.tag,
            Layer = gameObject.layer,
            IsStatic = gameObject.isStatic,
        };
        snapshot.GameObjects.Add(record);

        foreach (Component component in gameObject.GetComponents<Component>()) {
            if ((object)component == null || snapshot.Identity.Contains(component)) {
                continue;
            }
            snapshot.Identity.Add(component);
            ComponentRecord componentRecord = new ComponentRecord(component, walker.CaptureComponent(component));
            if (component is Behaviour behaviour) {
                componentRecord.Enabled = behaviour.enabled;
            } else if (component is Renderer renderer) {
                // SpriteRenderers are not Behaviours; their enabled flag must restore too
                // (the Grim background cross-fade leaves replacement clones enabled).
                componentRecord.Enabled = renderer.enabled;
            } else if (component is Collider collider) {
                componentRecord.Enabled = collider.enabled;
            }
            ComponentPropertyTable.Capture(component, componentRecord.Props, snapshot.PendingTriggers);
            record.Components.Add(componentRecord);
        }

        Transform transform = gameObject.transform;
        for (int i = 0; i < transform.childCount; i++) {
            WalkGameObject(transform.GetChild(i).gameObject, snapshot, walker);
        }
    }

    public static void Restore(Snapshot snapshot) {
        if (snapshot.SceneName != SceneManager.GetActiveScene().name) {
            throw new InvalidOperationException("Savestate belongs to another scene");
        }

        // Activation changes while rebuilding the scene must not consume the old slot's replays.
        ActivationReplay.Clear();
        List<GameObject> junk = new List<GameObject>(snapshot.PreexistingParked);
        try {
            // Every phase runs even if an earlier one failed: a half-applied restore is bad,
            // but skipping later phases (coroutines, junk cleanup) is what softlocks the game.
            RunPhase("park new objects", delegate {
                ParkNewObjects(snapshot, junk);
            });
            RunPhase("coroutine advance test", delegate {
                CoroutineTracker.LogAdvanceTest(snapshot);
            });
            RunPhase("restore statics", delegate {
                FieldDumper.RestoreStatics(snapshot);
                PurgeDeadEventSubscribers();
                UnityEngine.Random.state = snapshot.UnityRandomState;
                Time.timeScale = snapshot.TimeScale;
                AudioListener.pause = snapshot.AudioPaused;
            });
            RunPhase("restore fields", delegate {
                FieldDumper.RestorePlainNodes(snapshot);
            });
            RunPhase("restore components", delegate {
                RestoreComponents(snapshot);
            });
            RunPhase("restore activation", delegate {
                RestoreActivation(snapshot);
            });
        RunPhase("re-awake never-awoken", delegate {
            ScheduleNeverAwoken(snapshot);
        });
            RunPhase("restore animator states", delegate {
                ReapplyAnimatorStates(snapshot);
            });
            RunPhase("restore coroutines", delegate {
                CoroutineTracker.Restore(snapshot);
            });
            RunPhase("restore invokes", delegate {
                InvokeTracker.Restore(snapshot);
            });
            RunPhase("restore animator records", delegate {
                AnimatorRegistry.Restore(snapshot);
            });
            RunPhase("HUD refresh", delegate {
                NudgeHud();
            });
        } finally {
            // During the pipeline the armed deferral stays in charge, so a side-effect destroy
            // cannot really kill a captured object. Only the junk cleanup destroys for real.
            DestroyJunk(junk);
            DestroyInterceptor.ClearParked();
            LogProbe("done", true);
        DestroyInterceptor.UnparkCaptured(snapshot);
            Plugin.Log.LogInfo($"Savestate: restored slot {snapshot.Slot + 1}: {snapshot.PlainNodes.Count} nodes, {snapshot.GameObjects.Count} GameObjects, {snapshot.Coroutines.Count} coroutines");
        }
    }

    /// <summary>
    /// Temporary diagnostic: position probes for the player and Sally at each restore stage,
    /// to distinguish "write never applied" from "write applied then reverted by logic".
    /// </summary>
    internal static void LogProbe(string stage, bool detailed) {
        try {
            foreach (AbstractPlayerController player in UnityEngine.Object.FindObjectsOfType<AbstractPlayerController>()) {
                Transform transform = player.transform;
                Plugin.Log.LogInfo($"Savestate probe [{stage}]: player '{player.name}' pos={transform.position} local={transform.localPosition}");
                if (detailed) {
                    LogParents(stage, transform);
                }
            }
        } catch (Exception exception) {
            Plugin.Log.LogDebug($"Savestate: probe [{stage}] failed: {exception.Message}");
        }
    }

    private static void LogParents(string stage, Transform transform) {
        Transform parent = transform.parent;
        for (int depth = 0; parent != null && depth < 3; depth++) {
            Plugin.Log.LogInfo($"  [{stage}] parent{depth}: {parent.name} world={parent.position} local={parent.localPosition} active={parent.gameObject.activeInHierarchy}");
            parent = parent.parent;
        }
    }

    /// <summary>
    /// Destroy calls scheduled before the save (Destroy(obj, t)) can fire natively after it,
    /// bypassing the deferral and killing a component while it is still subscribed to a static
    /// event. CupheadTime.OnChangedEvent is the one such event that pausing depends on; drop
    /// subscriptions whose target object no longer exists so the next pause cannot NRE.
    /// </summary>
    private static void PurgeDeadEventSubscribers() {
        FieldInfo field = AccessTools.Field(typeof(CupheadTime), "OnChangedEvent");
        if (field == null) {
            return;
        }
        MulticastDelegate multicast = field.GetValue(null) as MulticastDelegate;
        if (multicast == null) {
            return;
        }
        Delegate kept = null;
        foreach (Delegate handler in multicast.GetInvocationList()) {
            if (handler.Target is UnityEngine.Object unityTarget && unityTarget == null) {
                continue;
            }
            kept = Delegate.Combine(kept, handler);
        }
        field.SetValue(null, kept);
    }

    private static void RunPhase(string name, Action phase) {
        try {
            phase();
        } catch (Exception exception) {
            Plugin.Log.LogError($"Savestate: restore phase '{name}' failed: {exception}");
        }
    }

    private static void DestroyJunk(List<GameObject> junk) {
        DestroyInterceptor.ForceRealDestroys = true;
        try {
            foreach (GameObject gameObject in junk) {
                if (gameObject == null) {
                    continue;
                }
                try {
                    UnityEngine.Object.Destroy(gameObject);
                } catch (Exception exception) {
                    Plugin.Log.LogWarning($"Savestate: junk cleanup failed for {gameObject.name}: {exception.Message}");
                }
            }
        } finally {
            DestroyInterceptor.ForceRealDestroys = false;
        }
    }

    /// <summary>
    /// Unity re-initialises animator playback when a parked object is re-activated, which
    /// wipes the state written during the components phase; re-apply it afterwards.
    /// </summary>
    /// <summary>
    /// Components whose GameObject was inactive-in-hierarchy at capture already ran Awake in
    /// the pre-load timeline, so Unity will never run it again even though the load rewinds
    /// the world to a moment where vanilla would have run it at first activation. Re-send it
    /// so Awake-derived state (DevilLevelPlatform.baseY-style) is re-derived from the
    /// restored transforms instead of staying authored defaults or stale live values.
    /// </summary>
    /// <summary>Temporary diagnostic: live Devil phase-2 platform state at probe stages.</summary>
    private static System.Collections.Generic.List<Component> FindInactiveComponents(System.Type type) {
        System.Collections.Generic.List<Component> found = new System.Collections.Generic.List<Component>();
        foreach (GameObject root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()) {
            CollectComponentsOfType(root.transform, type, found);
        }
        return found;
    }

    private static void CollectComponentsOfType(Transform transform, System.Type type, System.Collections.Generic.List<Component> found) {
        Component component = transform.GetComponent(type);
        if (component != null) {
            found.Add(component);
        }
        for (int i = 0; i < transform.childCount; i++) {
            CollectComponentsOfType(transform.GetChild(i), type, found);
        }
    }

    internal static void LogDevilPlatforms(string stage) {
        try {
            System.Reflection.FieldInfo baseYField = HarmonyLib.AccessTools.Field(typeof(DevilLevelPlatform), "baseY");
            foreach (DevilLevelPlatform platform in FindInactiveComponents(typeof(DevilLevelPlatform)).OfType<DevilLevelPlatform>()) {
                BoxCollider2D collider = platform.GetComponent<BoxCollider2D>();
                float baseY = baseYField != null ? (float)baseYField.GetValue(platform) : float.NaN;
                Collider2D[] colliders = platform.GetComponentsInChildren<Collider2D>(true);
                string colliderInfo = "none";
                if (colliders.Length > 0) {
                    colliderInfo = string.Join(",", System.Linq.Enumerable.Select(colliders, delegate(Collider2D c) { return c.GetType().Name + (c.enabled ? "" : "!"); }).ToArray());
                }
                LevelPlatform levelPlatform = platform.GetComponent<LevelPlatform>();
                string levelPlatformInfo = "";
                if (levelPlatform != null) {
                    System.Reflection.PropertyInfo playersProp3 = HarmonyLib.AccessTools.Property(typeof(LevelPlatform), "players");
                    object players = playersProp3 != null ? playersProp3.GetValue(levelPlatform, null) : null;
                    levelPlatformInfo = " levelPlayers=" + (players == null ? "null" : "list");
                }
                Plugin.Log.LogInfo($"Savestate: devil-platform [{stage}] '{platform.name}' type={platform.type} state={platform.state} active={platform.gameObject.activeInHierarchy} y={platform.transform.position.y:F1} baseY={baseY:F1} layer={platform.gameObject.layer} colliders={colliderInfo}{levelPlatformInfo}");
            }
            System.Reflection.FieldInfo waitingField = HarmonyLib.AccessTools.Field(typeof(DevilLevelGiantHead), "waitingForTransform");
            foreach (DevilLevelGiantHead head in FindInactiveComponents(typeof(DevilLevelGiantHead)).OfType<DevilLevelGiantHead>()) {
                bool waiting = waitingField != null && (bool)waitingField.GetValue(head);
                Animator headAnimator = head.GetComponent<Animator>();
                Plugin.Log.LogInfo($"Savestate: devil-head [{stage}] '{head.name}' active={head.gameObject.activeInHierarchy} waitingForTransform={waiting} animHash={(headAnimator != null ? headAnimator.GetCurrentAnimatorStateInfo(0).fullPathHash.ToString() : "none")}");
            }
        } catch (Exception exception) {
            Plugin.Log.LogDebug($"Savestate: devil-platform probe failed: {exception.Message}");
        }
    }

    /// <summary>Schedules Awake/Start replay for never-awoken components at their first activation.</summary>
    /// <summary>Temporary diagnostic: Grim background/camera color state for capture-vs-restore comparison.</summary>
    internal static void LogDragonBackground(string stage) {
        try {
            DragonLevelBackgroundChange[] changes = UnityEngine.Object.FindObjectsOfType<DragonLevelBackgroundChange>();
            foreach (DragonLevelBackgroundChange change in changes) {
                if ((object)change == null) {
                    continue;
                }
                SpriteRenderer currentRoot = change.GetComponent<SpriteRenderer>();
                System.Reflection.FieldInfo currentField = HarmonyLib.AccessTools.Field(typeof(DragonLevelBackgroundChange), "currentClones");
                System.Reflection.FieldInfo replacementField = HarmonyLib.AccessTools.Field(typeof(DragonLevelBackgroundChange), "replacementClones");
                SpriteRenderer[] currentClones = currentField != null ? currentField.GetValue(change) as SpriteRenderer[] : null;
                SpriteRenderer[] replacementClones = replacementField != null ? replacementField.GetValue(change) as SpriteRenderer[] : null;
                string currentInfo = "none";
                if (currentClones != null && currentClones.Length > 0) {
                    SpriteRenderer first = currentClones[0];
                    currentInfo = $"[{currentClones.Length}] c0={first.color} en={first.enabled}";
                }
                string replacementInfo = "none";
                if (replacementClones != null && replacementClones.Length > 0) {
                    SpriteRenderer first = replacementClones[0];
                    replacementInfo = $"[{replacementClones.Length}] c0={first.color} en={first.enabled}";
                }
                string rootInfo = currentRoot != null ? $"root={currentRoot.color} en={currentRoot.enabled}" : "root=none";
                Plugin.Log.LogInfo($"Savestate: devil-bg [{stage}] '{change.name}' {rootInfo} current={currentInfo} replacement={replacementInfo}");
            }
            Camera camera = Camera.main;
            if (camera != null) {
                Plugin.Log.LogInfo($"Savestate: devil-bg [{stage}] camera={camera.backgroundColor} ambient={RenderSettings.ambientLight}");
            }
        } catch (Exception exception) {
            Plugin.Log.LogDebug($"Savestate: devil-bg probe failed: {exception.Message}");
        }
    }

    private static void ScheduleNeverAwoken(Snapshot snapshot) {
        ActivationReplay.Schedule(snapshot);
        StringBuilder names = new StringBuilder();
        int nameCount = 0;
        foreach (GameObject pending in ActivationReplay.PendingNames()) {
            if (nameCount >= 8) {
                names.Append(", ...");
                break;
            }
            if (nameCount > 0) {
                names.Append(", ");
            }
            names.Append('[').Append(pending.name).Append(']');
            nameCount++;
        }
        Plugin.Log.LogInfo($"Savestate: scheduled {ActivationReplay.PendingCount} activation replays: {names}");
    }

    private static void ReapplyAnimatorStates(Snapshot snapshot) {
        foreach (GameObjectRecord goRecord in snapshot.GameObjects) {
            GameObject gameObject = goRecord.GameObject;
            if (gameObject == null || !gameObject.activeInHierarchy) {
                continue;
            }
            foreach (ComponentRecord componentRecord in goRecord.Components) {
                if ((object)componentRecord.Component == null || !(componentRecord.Component is Animator)) {
                    continue;
                }
                try {
                    ComponentPropertyTable.Restore(componentRecord.Component, componentRecord.Props);
                } catch (Exception exception) {
                    Plugin.Log.LogWarning($"Savestate: animator re-apply failed on {gameObject.name}: {exception.Message}");
                }
            }
        }
    }
    private static void ParkNewObjects(Snapshot snapshot, List<GameObject> junk) {
        Scene scene = SceneManager.GetActiveScene();
        foreach (GameObject root in scene.GetRootGameObjects()) {
            ParkNewRecursive(root, snapshot, junk);
        }
        foreach (GameObject root in DestroyInterceptor.GetAliveDontDestroyRoots()) {
            ParkNewRecursive(root, snapshot, junk);
        }
    }

    private static void ParkNewRecursive(GameObject gameObject, Snapshot snapshot, List<GameObject> junk) {
        if (FieldDumper.IsModObject(gameObject)) {
            return;
        }
        if (snapshot.Identity.Contains(gameObject)) {
            Transform transform = gameObject.transform;
            for (int i = 0; i < transform.childCount; i++) {
                ParkNewRecursive(transform.GetChild(i).gameObject, snapshot, junk);
            }
            return;
        }
        if (gameObject.activeSelf) {
            gameObject.SetActive(false);
        }
        if (!junk.Contains(gameObject)) {
            junk.Add(gameObject);
        }
    }

    /// <summary>
    /// A component whose GameObject was inactive-in-hierarchy at capture may never have run
    /// Awake (DevilLevelPlatform.baseY-style initialization). Its captured values are
    /// authored defaults that would clobber live post-Awake state on reload, so skip writing
    /// them; parked objects are exempt because a load must resurrect their captured state.
    /// </summary>
    private static bool NeverAwokenAtCapture(GameObjectRecord goRecord) {
        return !goRecord.ActiveInHierarchy && !DestroyInterceptor.IsParked(goRecord.GameObject);
    }

    private static void RestoreComponents(Snapshot snapshot) {
        // Phase A: components that must end disabled go down first so their OnDisable side
        // effects happen before the property writes; also sync GameObject-level properties.
        foreach (GameObjectRecord goRecord in snapshot.GameObjects) {
            GameObject gameObject = goRecord.GameObject;
            if (gameObject == null) {
                continue;
            }
            try {
                if (gameObject.tag != goRecord.Tag) {
                    gameObject.tag = goRecord.Tag;
                }
                if (gameObject.layer != goRecord.Layer) {
                    gameObject.layer = goRecord.Layer;
                }
                if (gameObject.isStatic != goRecord.IsStatic) {
                    gameObject.isStatic = goRecord.IsStatic;
                }
                foreach (ComponentRecord componentRecord in goRecord.Components) {
                    if ((object)componentRecord.Component == null) {
                        continue;
                    }
                    if (componentRecord.Enabled == false) {
                        SetComponentEnabled(componentRecord.Component, false);
                    }
                }
            } catch (Exception exception) {
                Plugin.Log.LogWarning($"Savestate: disable pass failed on {gameObject.name}: {exception.Message}");
            }
        }

        foreach (GameObjectRecord goRecord in snapshot.GameObjects) {
            GameObject gameObject = goRecord.GameObject;
            if (gameObject == null) {
                continue;
            }
            foreach (ComponentRecord componentRecord in goRecord.Components) {
                if ((object)componentRecord.Component == null) {
                    continue;
                }
                try {
                    ComponentPropertyTable.Restore(componentRecord.Component, componentRecord.Props);
                } catch (Exception exception) {
                    Plugin.Log.LogWarning($"Savestate: failed to restore {componentRecord.Component.GetType().Name} on {gameObject.name}: {exception.Message}");
                }
            }
        }

        // Phase C: components that must end enabled come back up after every property write,
        // so OnEnable side effects see fully restored state.
        foreach (GameObjectRecord goRecord in snapshot.GameObjects) {
            GameObject gameObject = goRecord.GameObject;
            if (gameObject == null) {
                continue;
            }
            foreach (ComponentRecord componentRecord in goRecord.Components) {
                if (componentRecord.Enabled == true) {
                    try {
                        SetComponentEnabled(componentRecord.Component, true);
                    } catch (Exception exception) {
                        Plugin.Log.LogWarning($"Savestate: enable pass failed on {gameObject.name}: {exception.Message}");
                    }
                }
            }
        }
    }

    private static void RestoreActivation(Snapshot snapshot) {
        // GameObjects list is in depth-first order, so parents are processed first.
        foreach (GameObjectRecord goRecord in snapshot.GameObjects) {
            GameObject gameObject = goRecord.GameObject;
            if (gameObject == null) {
                continue;
            }
            try {
                if (gameObject.activeSelf != goRecord.ActiveSelf) {
                    gameObject.SetActive(goRecord.ActiveSelf);
                }
            } catch (Exception exception) {
                Plugin.Log.LogWarning($"Savestate: activation failed on {gameObject.name}: {exception.Message}");
            }
        }
    }

    /// <summary>
    /// Re-fires the HUD sync events so health/super displays re-read the restored stats.
    /// Belt-and-suspenders: the HUD's own captured state should already agree.
    /// </summary>
    private static void NudgeHud() {
        PlayerStatsManager[] statsManagers = UnityEngine.Object.FindObjectsOfType<PlayerStatsManager>();
        foreach (PlayerStatsManager stats in statsManagers) {
            NudgeEvent(stats, "OnHealthChangedEvent", stats, "Health");
            NudgeEvent(stats, "OnSuperChangedEvent", stats, "SuperMeter");
        }
    }

    private static void NudgeEvent(object instance, string fieldName, object owner, params string[] valueProperties) {
        try {
            FieldInfo field = AccessTools.Field(instance.GetType(), fieldName);
            if (field == null) {
                return;
            }
            MulticastDelegate multicast = field.GetValue(instance) as MulticastDelegate;
            if (multicast == null) {
                return;
            }
            object value = null;
            foreach (string propertyName in valueProperties) {
                PropertyInfo property = AccessTools.Property(owner.GetType(), propertyName);
                if (property != null) {
                    value = property.GetValue(owner, null);
                    break;
                }
            }
            foreach (Delegate handler in multicast.GetInvocationList()) {
                ParameterInfo[] parameters = handler.Method.GetParameters();
                if (parameters.Length == 0) {
                    handler.DynamicInvoke();
                } else if (parameters.Length == 1) {
                    handler.DynamicInvoke(new[] { value });
                }
            }
        } catch (Exception exception) {
            Plugin.Log.LogDebug($"Savestate: HUD nudge failed: {exception.Message}");
        }
    }

    /// <summary>Sets the enabled flag on Behaviour, Renderer, or Collider components (SpriteRenderers</summary>
    /// <summary>are not Behaviours, and the Grim background cross-fade relies on renderer flags restoring).</summary>
    private static void SetComponentEnabled(Component component, bool value) {
        Behaviour behaviour = component as Behaviour;
        if (behaviour != null) {
            behaviour.enabled = value;
            return;
        }
        Renderer renderer = component as Renderer;
        if (renderer != null) {
            renderer.enabled = value;
            return;
        }
        Collider collider = component as Collider;
        if (collider != null) {
            collider.enabled = value;
        }
    }

    public static void Prune() {
        CoroutineTracker.Prune();
        DestroyInterceptor.Prune();
        InvokeTracker.Prune();
        AnimatorRegistry.Prune();
    }
}
