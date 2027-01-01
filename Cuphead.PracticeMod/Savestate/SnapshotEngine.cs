using System;
using System.Collections.Generic;
using System.Reflection;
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

        foreach (GameObject root in scene.GetRootGameObjects()) {
            WalkGameObject(root, snapshot, walker);
        }
        foreach (GameObject root in DestroyInterceptor.GetAliveDontDestroyRoots()) {
            WalkGameObject(root, snapshot, walker);
        }

        CoroutineTracker.Capture(snapshot, walker);
        DestroyInterceptor.CaptureDelayed(snapshot);
        InvokeTracker.Capture(snapshot);
        AnimatorRegistry.Capture(snapshot);
        ActivationReplay.CaptureAwokenPreCapture(snapshot);
        FieldDumper.CaptureStatics(walker);
        if (Level.Current.type == Level.Type.Tutorial)
            snapshot.Dialogue = DialogueSnapshot.Capture(snapshot);

        snapshot.UnityRandomState = UnityEngine.Random.state;
        snapshot.TimeScale = PausedCapture.ResumeScale;
        snapshot.FrameAdvancePaused = Components.FrameAdvance.ResumeSpeed.HasValue;
        snapshot.AudioPaused = AudioListener.pause;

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
            // The recording tap belongs to the live output, never to a saved timeline.
            if (component == null || component is Recording.RecordingAudio ||
                DestroyInterceptor.IsParked(component) || snapshot.Identity.Contains(component)) {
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

        if (Level.Current.type == Level.Type.Tutorial)
            DialogueSnapshot.Validate(snapshot.Dialogue);
        bool leavingMenu = PausedCapture.Menu() != null;
        // Activation changes while rebuilding the scene must not consume the old slot's replays.
        ActivationReplay.PrepareRestore(snapshot);
        List<GameObject> junk = new List<GameObject>();
        bool complete = true;
        try {
            // Every phase runs even if an earlier one failed: a half-applied restore is bad,
            // but skipping later phases (coroutines, junk cleanup) is what softlocks the game.
            // Stopping a live iterator can dispose it and mutate its fields.
            // Do so before writing back the captured state machines.
            complete &= RunPhase("stop coroutines", CoroutineTracker.StopTracked);
            complete &= RunPhase("park new objects", delegate {
                ParkNewObjects(snapshot, junk);
            });
            complete &= RunPhase("restore statics", delegate {
                FieldDumper.RestoreStatics(snapshot);
                snapshot.RngSession.Restore();
                UnityEngine.Random.state = snapshot.UnityRandomState;
                Components.FastForwardController.Suspend();
                Components.FrameAdvance.RestoreClock(snapshot.TimeScale, snapshot.FrameAdvancePaused);
                AudioListener.pause = snapshot.AudioPaused;
            });
            complete &= RunPhase("restore fields", delegate {
                FieldDumper.RestorePlainNodes(snapshot);
                PurgeDeadEventSubscribers();
            });
            complete &= RunPhase("restore components", delegate {
                RestoreComponents(snapshot);
            });
            complete &= RunPhase("restore activation", delegate {
                RestoreActivation(snapshot);
            });
            complete &= RunPhase("schedule activation replay", delegate {
                ActivationReplay.Schedule(snapshot);
            });
            complete &= RunPhase("restore playback", delegate {
                RestorePlayback(snapshot);
            });
            complete &= RunPhase("restore sprite visuals", delegate {
                RestoreSpriteVisuals(snapshot);
            });
            if (Level.Current.type == Level.Type.Tutorial)
                complete &= RunPhase("restore dialogue", () => DialogueSnapshot.Restore(snapshot));
            complete &= RunPhase("restore invokes", delegate {
                DestroyInterceptor.RestoreDelayed(snapshot);
                InvokeTracker.Restore(snapshot);
            });
            complete &= RunPhase("restore animator records", delegate {
                AnimatorRegistry.Restore(snapshot);
            });
            complete &= RunPhase("HUD refresh", delegate {
                NudgeHud();
            });
        } finally {
            // During the pipeline the armed deferral stays in charge, so a side-effect destroy
            // cannot really kill a captured object. Only the junk cleanup destroys for real.
            DestroyJunk(junk, snapshot);
            DestroyInterceptor.UnparkCaptured(snapshot);
            // Restore-time callbacks (OnEnable, animator evaluation, HUD events) may
            // roll random values. Gameplay resumes from the saved stream.
            UnityEngine.Random.state = snapshot.UnityRandomState;
            snapshot.RngSession.Restore();
        }
        // End-of-frame continuations can execute synchronously. Their RNG draws
        // and new timers belong to resumed gameplay and must not be rolled back.
        complete &= RunPhase("restore coroutines", delegate {
            CoroutineTracker.Restore(snapshot);
        });
        complete &= RunPhase("restore pause", () => PausedCapture.Restore(leavingMenu));
        if (!complete) {
            throw new InvalidOperationException("One or more savestate phases failed. See the preceding log entries.");
        }
        Plugin.Log.LogInfo($"Savestate: restored slot {snapshot.Slot + 1}: {snapshot.PlainNodes.Count} nodes, {snapshot.GameObjects.Count} GameObjects, {snapshot.Coroutines.Count} coroutines");
    }

    // A native object destroyed outside the deferred path must not receive pause events.
    private static void PurgeDeadEventSubscribers() {
#if v1_2 || v1_3
        var listeners = CupheadTime.OnChangedEvent;
        if (listeners == null) {
            return;
        }
        Action[] actions = AccessTools.Field(listeners.GetType(), "actionList")?.GetValue(listeners) as Action[];
        if (actions != null) {
            for (int i = listeners.Count - 1; i >= 0; i--) {
                Action listener = actions[i];
                if (listener?.Target is UnityEngine.Object target && target == null) {
                    listeners.Remove(listener);
                }
            }
        }
#else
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
#endif
    }

    private static bool RunPhase(string name, Action phase) {
        try {
            phase();
            return true;
        } catch (Exception exception) {
            Plugin.Log.LogError($"Savestate: restore phase '{name}' failed: {exception}");
            return false;
        }
    }

    // Unity defers OnDestroy until after the restored world is live. A discarded
    // projectile's death event must not advance its restored owner's attack.
    // Keep callbacks local to the discarded hierarchy and ordinary cleanup.
    private static void DetachRestoredListeners(GameObject root, Snapshot snapshot) {
        foreach (MonoBehaviour script in root.GetComponentsInChildren<MonoBehaviour>(true)) {
            if (script == null || script.GetType().Assembly != typeof(Level).Assembly ||
                snapshot.Identity.Contains(script)) continue;
            foreach (FieldInfo field in FieldDumper.GetInstanceFields(script.GetType())) {
                if (!typeof(Delegate).IsAssignableFrom(field.FieldType) ||
                    !(field.GetValue(script) is Delegate callbacks)) continue;
                Delegate remaining = callbacks;
                foreach (Delegate handler in callbacks.GetInvocationList()) {
                    if (handler.Target is Component target && target != null && snapshot.Identity.Contains(target))
                        remaining = Delegate.Remove(remaining, handler);
                }
                if (!ReferenceEquals(remaining, callbacks)) field.SetValue(script, remaining);
            }
        }
    }

    private static void DestroyJunk(List<GameObject> junk, Snapshot snapshot) {
        DestroyInterceptor.ForceRealDestroys = true;
        try {
            foreach (GameObject gameObject in junk) {
                if (gameObject == null) {
                    continue;
                }
                try {
                    // A later slot may still own this object or a descendant. Keep
                    // the inactive subtree until no registered slot needs it.
                    if (!ContainsRetainedObject(gameObject.transform)) {
                        DetachRestoredListeners(gameObject, snapshot);
                        UnityEngine.Object.Destroy(gameObject);
                    }
                } catch (Exception exception) {
                    Plugin.Log.LogWarning($"Savestate: junk cleanup failed for {gameObject.name}: {exception.Message}");
                }
            }
        } finally {
            DestroyInterceptor.ForceRealDestroys = false;
        }
    }

    private static bool ContainsRetainedObject(Transform root) {
        if (DestroyInterceptor.IsRetained(root.gameObject)) {
            return true;
        }
        for (int i = 0; i < root.childCount; i++) {
            if (ContainsRetainedObject(root.GetChild(i))) {
                return true;
            }
        }
        return false;
    }

    // A parent animator can write sprites on any descendant during sampling.
    // Restore the actual end-of-frame values last, including null (blank frames).
    private static void RestoreSpriteVisuals(Snapshot snapshot) {
        foreach (GameObjectRecord go in snapshot.GameObjects) {
            foreach (ComponentRecord record in go.Components) {
                if (!(record.Component is SpriteRenderer sprite) || sprite == null) {
                    continue;
                }
                try {
                    ComponentPropertyTable.Restore(sprite, record.Props);
                    if (record.Enabled.HasValue) {
                        sprite.enabled = record.Enabled.Value;
                    }
                } catch (Exception exception) {
                    Plugin.Log.LogWarning($"Savestate: sprite restore failed on {sprite.name}: {exception.Message}");
                }
            }
        }
    }

    // Reactivation resets animator playback. Seek only after the hierarchy is live.
    private static void RestorePlayback(Snapshot snapshot) {
        foreach (GameObjectRecord goRecord in snapshot.GameObjects) {
            GameObject gameObject = goRecord.GameObject;
            if (gameObject == null) {
                continue;
            }
            foreach (ComponentRecord componentRecord in goRecord.Components) {
                if (componentRecord.Component == null ||
                    (componentRecord.Component is Animator animator && !animator.isActiveAndEnabled) ||
                    !(componentRecord.Component is Animator || componentRecord.Component is AudioSource || componentRecord.Component is ParticleSystem)) {
                    continue;
                }
                try {
                    ComponentPropertyTable.Restore(componentRecord.Component, componentRecord.Props, playback: true);
                } catch (Exception exception) {
                    Plugin.Log.LogWarning($"Savestate: playback restore failed on {gameObject.name}: {exception.Message}");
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
            // Components can be added to an existing host after capture. Disable
            // those separately, without taking the entire captured object down.
            foreach (Component component in gameObject.GetComponents<Component>()) {
                if (component != null && !snapshot.Identity.Contains(component) &&
                    !FieldDumper.IsModType(component.GetType())) {
                    DestroyInterceptor.HideForRestore(component);
                }
            }
            Transform transform = gameObject.transform;
            for (int i = transform.childCount - 1; i >= 0; i--) {
                ParkNewRecursive(transform.GetChild(i).gameObject, snapshot, junk);
            }
            return;
        }
        DestroyInterceptor.HideForRestore(gameObject);
        if (!junk.Contains(gameObject)) {
            junk.Add(gameObject);
        }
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
                string liveTag = gameObject.tag;
                if (liveTag != goRecord.Tag) {
                    ActivationReplay.ObserveReceiverTag(goRecord, liveTag);
                    gameObject.tag = goRecord.Tag;
                }
                if (gameObject.layer != goRecord.Layer) {
                    gameObject.layer = goRecord.Layer;
                }
                if (gameObject.isStatic != goRecord.IsStatic) {
                    gameObject.isStatic = goRecord.IsStatic;
                }
                foreach (ComponentRecord componentRecord in goRecord.Components) {
                    if (componentRecord.Component == null) {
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
                if (componentRecord.Component == null || componentRecord.Component is AudioSource ||
                    componentRecord.Component is ParticleSystem) {
                    continue;
                }
                try {
                    ComponentPropertyTable.Restore(componentRecord.Component, componentRecord.Props);
                } catch (Exception exception) {
                    Plugin.Log.LogWarning($"Savestate: failed to restore {componentRecord.Component.GetType().Name} on {gameObject.name}: {exception.Message}");
                }
            }
        }

        // Seed sprite defaults only for animators about to be re-enabled.
        AnimatorRegistry.PrepareSpriteDefaults(snapshot);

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
        // Walk children first. An animator binding on reactivation can use its
        // children's current activeSelf flags as defaults for unkeyed states.
        // Stage both on and off flags while the parent is still dormant, so a
        // later animation's hidden parts don't become the restored defaults.
        for (int i = snapshot.GameObjects.Count - 1; i >= 0; i--) {
            GameObjectRecord record = snapshot.GameObjects[i];
            GameObject gameObject = record.GameObject;
            if (gameObject == null || gameObject.activeSelf == record.ActiveSelf) {
                continue;
            }
            Transform parent = gameObject.transform.parent;
            if (!record.ActiveSelf || (parent != null && !parent.gameObject.activeInHierarchy)) {
                gameObject.SetActive(record.ActiveSelf);
            }
        }
        // Only wake live branches once their descendants are ready. Recheck
        // child flags in case a parent's OnEnable changed them.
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
    internal static void SetComponentEnabled(Component component, bool value) {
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
        ActivationReplay.Prune();
        CoroutineTracker.Prune();
        DestroyInterceptor.Prune();
        InvokeTracker.Prune();
        AnimatorRegistry.Prune();
    }
}
