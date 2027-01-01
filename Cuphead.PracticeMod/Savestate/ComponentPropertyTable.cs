using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// Native-property mirror for components: everything Unity keeps on the C++ side
/// (transforms, colors, animator state, audio playback, collider geometry, ...) that a
/// field dump cannot reach. Behaviour.enabled is intentionally handled by the engine so
/// enable/disable side effects can be ordered around the property writes.
/// </summary>
internal static class ComponentPropertyTable {
    private static readonly HashSet<System.Type> warnedTypes = new HashSet<System.Type>();

    public static void Capture(Component component, List<KeyValuePair<string, object>> props, List<TriggerRecord> pendingTriggers) {
        System.Type type = component.GetType();
        bool known = false;

        if (component is Transform transform) {
            known = true;
            props.Add(P("localPosition", transform.localPosition));
            props.Add(P("localRotation", transform.localRotation));
            props.Add(P("localScale", transform.localScale));
            props.Add(P("parent", (object)transform.parent ?? null));
            props.Add(P("siblingIndex", transform.GetSiblingIndex()));
            if (transform is RectTransform rect) {
                props.Add(P("anchorMin", rect.anchorMin));
                props.Add(P("anchorMax", rect.anchorMax));
                props.Add(P("pivot", rect.pivot));
                props.Add(P("sizeDelta", rect.sizeDelta));
                props.Add(P("anchoredPosition", rect.anchoredPosition));
            }
        }

        if (component is Camera camera) {
            known = true;
            props.Add(P("orthographic", camera.orthographic));
            props.Add(P("orthographicSize", camera.orthographicSize));
            props.Add(P("aspect", camera.aspect));
            props.Add(P("backgroundColor", camera.backgroundColor));
            props.Add(P("cullingMask", camera.cullingMask));
            props.Add(P("clearFlags", camera.clearFlags));
            props.Add(P("depth", camera.depth));
            props.Add(P("rect", camera.rect));
            props.Add(P("targetTexture", camera.targetTexture));
        }

        if (component is Animator animator) {
            known = true;
            CaptureAnimator(animator, props, pendingTriggers);
        }

        if (component is AudioSource audio) {
            known = true;
            props.Add(P("clip", audio.clip));
            props.Add(P("time", audio.time));
            props.Add(P("isPlaying", audio.isPlaying || PausedCapture.WasPlaying(audio)));
            props.Add(P("pitch", audio.pitch));
            props.Add(P("volume", audio.volume));
            props.Add(P("loop", audio.loop));
            props.Add(P("mute", audio.mute));
            props.Add(P("panStereo", audio.panStereo));
        }

        if (component is Rigidbody2D body) {
            known = true;
            props.Add(P("velocity", body.velocity));
            props.Add(P("angularVelocity", body.angularVelocity));
            props.Add(P("bodyType", body.bodyType));
            props.Add(P("simulated", body.simulated));
            props.Add(P("mass", body.mass));
            props.Add(P("useAutoMass", body.useAutoMass));
            props.Add(P("gravityScale", body.gravityScale));
            props.Add(P("drag", body.drag));
            props.Add(P("angularDrag", body.angularDrag));
            props.Add(P("constraints", body.constraints));
            props.Add(P("position", body.position));
            props.Add(P("rotation", body.rotation));
            props.Add(P("sleeping", body.IsSleeping()));
        }

        if (component is Collider2D collider) {
            known = true;
            props.Add(P("isTrigger", collider.isTrigger));
            props.Add(P("sharedMaterial", collider.sharedMaterial));
            if (collider is BoxCollider2D box) {
                props.Add(P("size", box.size));
                props.Add(P("offset", box.offset));
                props.Add(P("edgeRadius", box.edgeRadius));
            } else if (collider is CircleCollider2D circle) {
                props.Add(P("radius", circle.radius));
                props.Add(P("offset", circle.offset));
            } else if (collider is CapsuleCollider2D capsule) {
                props.Add(P("size", capsule.size));
                props.Add(P("offset", capsule.offset));
                props.Add(P("direction", capsule.direction));
            } else if (collider is EdgeCollider2D edge) {
                props.Add(P("points", edge.points));
                props.Add(P("offset", edge.offset));
            } else if (collider is PolygonCollider2D polygon) {
                props.Add(P("pathCount", polygon.pathCount));
                for (int path = 0; path < polygon.pathCount; path++) {
                    props.Add(P("path" + path, polygon.GetPath(path)));
                }
                props.Add(P("offset", polygon.offset));
            }
        }

        if (component is SpriteRenderer spriteRenderer) {
            known = true;
            props.Add(P("sprite", spriteRenderer.sprite));
            // Noncombat scenes can swap the player's shader as well as tint.
            // Read sharedMaterial so capturing never instantiates a material.
            if (Level.Current.type == Level.Type.Tutorial &&
                spriteRenderer.GetComponentInParent<AbstractPlayerController>() != null)
                props.Add(P("playerMaterial", spriteRenderer.sharedMaterial));
            props.Add(P("color", spriteRenderer.color));
            props.Add(P("sortingLayerID", spriteRenderer.sortingLayerID));
            props.Add(P("sortingOrder", spriteRenderer.sortingOrder));
            props.Add(P("flipX", spriteRenderer.flipX));
            props.Add(P("flipY", spriteRenderer.flipY));
            props.Add(P("size", spriteRenderer.size));
            props.Add(P("drawMode", spriteRenderer.drawMode));
        }

        if (component is Image image) {
            known = true;
            props.Add(P("sprite", image.sprite));
            props.Add(P("color", image.color));
            props.Add(P("fillAmount", image.fillAmount));
            props.Add(P("raycastTarget", image.raycastTarget));
        }

        if (component is Text text) {
            known = true;
            props.Add(P("text", text.text));
            props.Add(P("color", text.color));
            props.Add(P("fontSize", text.fontSize));
            props.Add(P("raycastTarget", text.raycastTarget));
        }

        if (component is Canvas canvas) {
            known = true;
            props.Add(P("sortingOrder", canvas.sortingOrder));
            props.Add(P("overrideSorting", canvas.overrideSorting));
            props.Add(P("sortingLayerID", canvas.sortingLayerID));
        }

        if (component is CanvasGroup canvasGroup) {
            known = true;
            props.Add(P("alpha", canvasGroup.alpha));
            props.Add(P("interactable", canvasGroup.interactable));
            props.Add(P("blocksRaycasts", canvasGroup.blocksRaycasts));
            props.Add(P("ignoreParentGroups", canvasGroup.ignoreParentGroups));
        }

        if (component is ParticleSystem particles) {
            known = true;
            props.Add(P("isPlaying", particles.isPlaying));
            props.Add(P("isPaused", particles.isPaused));
            props.Add(P("time", particles.time));
        }

        // Generic fallback for any other Renderer: sorting and material instances.
        if (!known && component is Renderer renderer) {
            known = true;
            props.Add(P("sortingLayerID", renderer.sortingLayerID));
            props.Add(P("sortingOrder", renderer.sortingOrder));
            props.Add(P("materials", renderer.sharedMaterials));
        }

        if (!known && !warnedTypes.Contains(type)) {
            warnedTypes.Add(type);
            Plugin.Log.LogDebug($"Savestate: no native-property mirror for {type.Name}; fields only");
        }
    }

    public static void Restore(Component component, List<KeyValuePair<string, object>> props, bool playback = false) {
        Dictionary<string, object> byName = new Dictionary<string, object>();
        foreach (KeyValuePair<string, object> pair in props) {
            byName[pair.Key] = pair.Value;
        }

        if (component is Transform transform) {
            object parentValue;
            if (byName.TryGetValue("parent", out parentValue)) {
                Transform parent = parentValue as Transform;
                if (!ReferenceEquals(transform.parent, parent)) {
                    transform.SetParent(parent, false);
                }
            }
            object value;
            if (byName.TryGetValue("localPosition", out value)) {
                transform.localPosition = (Vector3)value;
            }
            if (byName.TryGetValue("localRotation", out value)) {
                transform.localRotation = (Quaternion)value;
            }
            if (byName.TryGetValue("localScale", out value)) {
                transform.localScale = (Vector3)value;
            }
            if (byName.TryGetValue("siblingIndex", out value)) {
                transform.SetSiblingIndex((int)value);
            }
            if (transform is RectTransform rect) {
                if (byName.TryGetValue("anchorMin", out value)) {
                    rect.anchorMin = (Vector2)value;
                }
                if (byName.TryGetValue("anchorMax", out value)) {
                    rect.anchorMax = (Vector2)value;
                }
                if (byName.TryGetValue("pivot", out value)) {
                    rect.pivot = (Vector2)value;
                }
                if (byName.TryGetValue("sizeDelta", out value)) {
                    rect.sizeDelta = (Vector2)value;
                }
                if (byName.TryGetValue("anchoredPosition", out value)) {
                    rect.anchoredPosition = (Vector2)value;
                }
            }
        }

        if (component is Camera camera) {
            object value;
            if (byName.TryGetValue("orthographic", out value)) {
                camera.orthographic = (bool)value;
            }
            if (byName.TryGetValue("orthographicSize", out value)) {
                camera.orthographicSize = (float)value;
            }
            if (byName.TryGetValue("aspect", out value)) {
                camera.aspect = (float)value;
            }
            if (byName.TryGetValue("backgroundColor", out value)) {
                camera.backgroundColor = (Color)value;
            }
            if (byName.TryGetValue("cullingMask", out value)) {
                camera.cullingMask = (int)value;
            }
            if (byName.TryGetValue("clearFlags", out value)) {
                camera.clearFlags = (CameraClearFlags)value;
            }
            if (byName.TryGetValue("depth", out value)) {
                camera.depth = (float)value;
            }
            if (byName.TryGetValue("rect", out value)) {
                camera.rect = (Rect)value;
            }
            if (byName.TryGetValue("targetTexture", out value)) {
                camera.targetTexture = (RenderTexture)value;
            }
        }

        if (component is Animator animator) {
            RestoreAnimator(animator, byName, playback);
        }

        if (component is AudioSource audio) {
            object value;
            if (byName.TryGetValue("pitch", out value)) {
                audio.pitch = (float)value;
            }
            if (byName.TryGetValue("volume", out value)) {
                audio.volume = (float)value;
            }
            if (byName.TryGetValue("loop", out value)) {
                audio.loop = (bool)value;
            }
            if (byName.TryGetValue("mute", out value)) {
                audio.mute = (bool)value;
            }
            if (byName.TryGetValue("panStereo", out value)) {
                audio.panStereo = (float)value;
            }
            bool wasPlaying = false;
            float time = 0f;
            AudioClip clip = null;
            if (byName.TryGetValue("clip", out value)) {
                clip = (AudioClip)value;
            }
            if (byName.TryGetValue("time", out value)) {
                time = (float)value;
            }
            if (byName.TryGetValue("isPlaying", out value)) {
                wasPlaying = (bool)value;
            }
            if (!ReferenceEquals(audio.clip, clip)) {
                audio.clip = clip;
            }
            if (wasPlaying) {
                if (!audio.isPlaying) {
                    audio.Play();
                }
                if (clip != null) {
                    audio.time = time;
                }
            } else {
                if (audio.isPlaying) {
                    audio.Stop();
                }
                if (clip != null) {
                    audio.time = time;
                }
            }
        }

        if (component is Rigidbody2D body) {
            object value;
            if (byName.TryGetValue("bodyType", out value)) {
                body.bodyType = (RigidbodyType2D)value;
            }
            if (byName.TryGetValue("simulated", out value)) {
                body.simulated = (bool)value;
            }
            if (byName.TryGetValue("useAutoMass", out value)) {
                body.useAutoMass = (bool)value;
            }
            if (!body.useAutoMass && byName.TryGetValue("mass", out value) && body.mass != (float)value) {
                body.mass = (float)value;
            }
            if (byName.TryGetValue("position", out value)) {
                body.position = (Vector2)value;
            }
            if (byName.TryGetValue("rotation", out value)) {
                body.rotation = (float)value;
            }
            if (byName.TryGetValue("gravityScale", out value)) {
                body.gravityScale = (float)value;
            }
            if (byName.TryGetValue("drag", out value)) {
                body.drag = (float)value;
            }
            if (byName.TryGetValue("angularDrag", out value)) {
                body.angularDrag = (float)value;
            }
            if (byName.TryGetValue("constraints", out value)) {
                body.constraints = (RigidbodyConstraints2D)value;
            }
            if (byName.TryGetValue("velocity", out value)) {
                body.velocity = (Vector2)value;
            }
            if (byName.TryGetValue("angularVelocity", out value)) {
                body.angularVelocity = (float)value;
            }
            if (byName.TryGetValue("sleeping", out value)) {
                if ((bool)value) {
                    body.Sleep();
                } else {
                    body.WakeUp();
                }
            }
        }

        if (component is Collider2D collider) {
            object value;
            if (byName.TryGetValue("isTrigger", out value)) {
                collider.isTrigger = (bool)value;
            }
            if (byName.TryGetValue("sharedMaterial", out value)) {
                collider.sharedMaterial = (PhysicsMaterial2D)value;
            }
            if (collider is BoxCollider2D box) {
                if (byName.TryGetValue("size", out value)) {
                    box.size = (Vector2)value;
                }
                if (byName.TryGetValue("offset", out value)) {
                    box.offset = (Vector2)value;
                }
                if (byName.TryGetValue("edgeRadius", out value)) {
                    box.edgeRadius = (float)value;
                }
            } else if (collider is CircleCollider2D circle) {
                if (byName.TryGetValue("radius", out value)) {
                    circle.radius = (float)value;
                }
                if (byName.TryGetValue("offset", out value)) {
                    circle.offset = (Vector2)value;
                }
            } else if (collider is CapsuleCollider2D capsule) {
                if (byName.TryGetValue("size", out value)) {
                    capsule.size = (Vector2)value;
                }
                if (byName.TryGetValue("offset", out value)) {
                    capsule.offset = (Vector2)value;
                }
                if (byName.TryGetValue("direction", out value)) {
                    capsule.direction = (CapsuleDirection2D)value;
                }
            } else if (collider is EdgeCollider2D edge) {
                if (byName.TryGetValue("points", out value)) {
                    edge.points = (Vector2[])value;
                }
                if (byName.TryGetValue("offset", out value)) {
                    edge.offset = (Vector2)value;
                }
            } else if (collider is PolygonCollider2D polygon) {
                if (byName.TryGetValue("pathCount", out value)) {
                    // SetPath can only address existing paths, so the count must be resized first.
                    polygon.pathCount = (int)value;
                    for (int path = 0; path < (int)value; path++) {
                        object pathValue;
                        if (byName.TryGetValue("path" + path, out pathValue)) {
                            polygon.SetPath(path, (Vector2[])pathValue);
                        }
                    }
                }
                if (byName.TryGetValue("offset", out value)) {
                    polygon.offset = (Vector2)value;
                }
            }
        }

        if (component is SpriteRenderer spriteRenderer) {
            object value;
            if (byName.TryGetValue("sprite", out value)) {
                spriteRenderer.sprite = (Sprite)value;
            }
            if (byName.TryGetValue("playerMaterial", out value) && value is Material material && material != null)
                spriteRenderer.sharedMaterial = material;
            if (byName.TryGetValue("color", out value)) {
                spriteRenderer.color = (Color)value;
            }
            if (byName.TryGetValue("sortingLayerID", out value)) {
                spriteRenderer.sortingLayerID = (int)value;
            }
            if (byName.TryGetValue("sortingOrder", out value)) {
                spriteRenderer.sortingOrder = (int)value;
            }
            if (byName.TryGetValue("flipX", out value)) {
                spriteRenderer.flipX = (bool)value;
            }
            if (byName.TryGetValue("flipY", out value)) {
                spriteRenderer.flipY = (bool)value;
            }
            if (byName.TryGetValue("size", out value)) {
                spriteRenderer.size = (Vector2)value;
            }
            if (byName.TryGetValue("drawMode", out value)) {
                spriteRenderer.drawMode = (SpriteDrawMode)value;
            }
        }

        if (component is Image image) {
            object value;
            if (byName.TryGetValue("sprite", out value)) {
                image.sprite = (Sprite)value;
            }
            if (byName.TryGetValue("color", out value)) {
                image.color = (Color)value;
            }
            if (byName.TryGetValue("fillAmount", out value)) {
                image.fillAmount = (float)value;
            }
            if (byName.TryGetValue("raycastTarget", out value)) {
                image.raycastTarget = (bool)value;
            }
        }

        if (component is Text text) {
            object value;
            if (byName.TryGetValue("text", out value)) {
                text.text = (string)value;
            }
            if (byName.TryGetValue("color", out value)) {
                text.color = (Color)value;
            }
            if (byName.TryGetValue("fontSize", out value)) {
                text.fontSize = (int)value;
            }
            if (byName.TryGetValue("raycastTarget", out value)) {
                text.raycastTarget = (bool)value;
            }
        }

        if (component is Canvas canvas) {
            object value;
            if (byName.TryGetValue("sortingOrder", out value)) {
                canvas.sortingOrder = (int)value;
            }
            if (byName.TryGetValue("overrideSorting", out value)) {
                canvas.overrideSorting = (bool)value;
            }
            if (byName.TryGetValue("sortingLayerID", out value)) {
                canvas.sortingLayerID = (int)value;
            }
        }

        if (component is CanvasGroup canvasGroup) {
            object value;
            if (byName.TryGetValue("alpha", out value)) {
                canvasGroup.alpha = (float)value;
            }
            if (byName.TryGetValue("interactable", out value)) {
                canvasGroup.interactable = (bool)value;
            }
            if (byName.TryGetValue("blocksRaycasts", out value)) {
                canvasGroup.blocksRaycasts = (bool)value;
            }
            if (byName.TryGetValue("ignoreParentGroups", out value)) {
                canvasGroup.ignoreParentGroups = (bool)value;
            }
        }

        if (component is ParticleSystem particles) {
            object value;
            bool wasPlaying = false;
            bool wasPaused = false;
            float time = 0f;
            if (byName.TryGetValue("isPlaying", out value)) {
                wasPlaying = (bool)value;
            }
            if (byName.TryGetValue("isPaused", out value)) {
                wasPaused = (bool)value;
            }
            if (byName.TryGetValue("time", out value)) {
                time = (float)value;
            }
            if (wasPlaying) {
                if (!particles.isPlaying) {
                    particles.Play(false);
                }
                particles.time = time;
            } else if (wasPaused) {
                if (!particles.isPaused) {
                    particles.Pause(false);
                }
                particles.time = time;
            } else if (particles.isPlaying || particles.isPaused) {
                particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        if (component is Renderer renderer && !(component is SpriteRenderer)) {
            object value;
            if (byName.TryGetValue("sortingLayerID", out value)) {
                renderer.sortingLayerID = (int)value;
            }
            if (byName.TryGetValue("sortingOrder", out value)) {
                renderer.sortingOrder = (int)value;
            }
            if (byName.TryGetValue("materials", out value)) {
                renderer.sharedMaterials = (Material[])value;
            }
        }
    }

    private static void CaptureAnimator(Animator animator, List<KeyValuePair<string, object>> props, List<TriggerRecord> pendingTriggers) {
        props.Add(P("speed", animator.speed));
        props.Add(P("updateMode", animator.updateMode));
        props.Add(P("cullingMode", animator.cullingMode));
        props.Add(P("controller", animator.runtimeAnimatorController));

        AnimatorControllerParameter[] parameters = animator.parameters;
        for (int i = 0; i < parameters.Length; i++) {
            AnimatorControllerParameter parameter = parameters[i];
            switch (parameter.type) {
                case AnimatorControllerParameterType.Float:
                    props.Add(P("paramF" + parameter.nameHash, animator.GetFloat(parameter.nameHash)));
                    break;
                case AnimatorControllerParameterType.Int:
                    props.Add(P("paramI" + parameter.nameHash, animator.GetInteger(parameter.nameHash)));
                    break;
                case AnimatorControllerParameterType.Bool:
                    props.Add(P("paramB" + parameter.nameHash, animator.GetBool(parameter.nameHash)));
                    break;
                case AnimatorControllerParameterType.Trigger:
                    // Triggers stay set until consumed, even across a long exit-time wait.
                    // Replay only the latched bits after the restore-time Update(0) pass.
                    if (animator.GetBool(parameter.nameHash)) {
                        pendingTriggers.Add(new TriggerRecord(animator, parameter.nameHash));
                    }
                    break;
            }
        }

        int layers = animator.layerCount;
        for (int layer = 0; layer < layers; layer++) {
            props.Add(P("layerWeight" + layer, animator.GetLayerWeight(layer)));
            AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(layer);
            if (state.fullPathHash != 0) {
                // Mid-transition captures normalize to the destination: a plain Play() of the
                // source cancels the in-flight transition and the animator may then re-pick a
                // different transition than vanilla had locked in.
                int stateHash = state.fullPathHash;
                float stateTime = state.normalizedTime;
                if (animator.IsInTransition(layer)) {
                    AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(layer);
                    if (next.fullPathHash != 0) {
                        stateHash = next.fullPathHash;
                        stateTime = next.normalizedTime;
                    }
                }
                props.Add(P("layerState" + layer, stateHash));
                props.Add(P("layerTime" + layer, stateTime));
            }
        }
    }

    private static void RestoreAnimator(Animator animator, Dictionary<string, object> byName, bool playback) {
        object value;
        object controllerValue;
        if (byName.TryGetValue("controller", out controllerValue)) {
            RuntimeAnimatorController controller = (RuntimeAnimatorController)controllerValue;
            if (!ReferenceEquals(animator.runtimeAnimatorController, controller)) {
                animator.runtimeAnimatorController = controller;
            }
        }
        if (byName.TryGetValue("speed", out value)) {
            animator.speed = (float)value;
        }
        if (byName.TryGetValue("updateMode", out value)) {
            animator.updateMode = (AnimatorUpdateMode)value;
        }
        if (byName.TryGetValue("cullingMode", out value)) {
            animator.cullingMode = (AnimatorCullingMode)value;
        }

        // Configure the controller before activation. Seeking here can evaluate a
        // half-restored hierarchy and activation would discard that playback anyway.
        if (!playback || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null) {
            return;
        }

        AnimatorControllerParameter[] parameters = animator.parameters;
        // The restore is in-place, so live animators may still hold triggers set by the
        // pre-restore timeline (e.g. an attack that started after the capture). Clearing
        // them keeps the rewound world from consuming triggers its captured state predates.
        for (int i = 0; i < parameters.Length; i++) {
            if (parameters[i].type == AnimatorControllerParameterType.Trigger) {
                animator.ResetTrigger(parameters[i].nameHash);
            }
        }
        for (int i = 0; i < parameters.Length; i++) {
            AnimatorControllerParameter parameter = parameters[i];
            switch (parameter.type) {
                case AnimatorControllerParameterType.Float: {
                    object captured;
                    if (byName.TryGetValue("paramF" + parameter.nameHash, out captured)) {
                        animator.SetFloat(parameter.nameHash, (float)captured);
                    }
                    break;
                }
                case AnimatorControllerParameterType.Int: {
                    object captured;
                    if (byName.TryGetValue("paramI" + parameter.nameHash, out captured)) {
                        animator.SetInteger(parameter.nameHash, (int)captured);
                    }
                    break;
                }
                case AnimatorControllerParameterType.Bool: {
                    object captured;
                    if (byName.TryGetValue("paramB" + parameter.nameHash, out captured)) {
                        animator.SetBool(parameter.nameHash, (bool)captured);
                    }
                    break;
                }
            }
        }

        // A layer muted since capture must contribute when we seek its state.
        int layers = animator.layerCount;
        for (int layer = 0; layer < layers; layer++) {
            object weightValue;
            if (byName.TryGetValue("layerWeight" + layer, out weightValue)) {
                animator.SetLayerWeight(layer, (float)weightValue);
            }
        }

        // Synchronized layers share the source state machine. A full path
        // includes the layer name, so independent layers can both play "Idle".
        HashSet<int> played = new HashSet<int>();
        for (int layer = 0; layer < layers; layer++) {
            object hashValue;
            object timeValue;
            if (byName.TryGetValue("layerState" + layer, out hashValue) &&
                byName.TryGetValue("layerTime" + layer, out timeValue) &&
                played.Add((int)hashValue)) {
                animator.Play((int)hashValue, layer, (float)timeValue);
            }
        }

        // Sampling a saved frame must not dispatch its animation events again.
        bool fireEvents = animator.fireEvents;
        try {
            animator.fireEvents = false;
            animator.Update(0f);
        } finally {
            animator.fireEvents = fireEvents;
        }
        for (int layer = 0; layer < layers; layer++) {
            object hashValue;
            if (byName.TryGetValue("layerState" + layer, out hashValue)) {
                int capturedHash = (int)hashValue;
                int liveHash = animator.GetCurrentAnimatorStateInfo(layer).fullPathHash;
                if (liveHash != capturedHash) {
                    Plugin.Log.LogWarning($"Savestate: animator '{animator.name}' layer {layer} state mismatch: captured {capturedHash} live {liveHash}");
                }
            }
        }
    }

    private static KeyValuePair<string, object> P(string name, object value) {
        return new KeyValuePair<string, object>(name, value);
    }
}
