using System;
using System.Collections.Generic;
using System.Reflection;
using DialoguerCore;
using DialoguerEditor;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace BepInEx.CupheadPracticeMod.Savestate;

// Dialoguer keeps one process-wide script library. Store a cursor into it,
// never the library or its scene-wide event subscriber lists.
internal sealed class DialogueSnapshot {
    private static readonly Type Manager = typeof(DialoguerDialogueManager);
    private static readonly FieldInfo Dialogue = AccessTools.Field(Manager, "dialogue");
    private static readonly FieldInfo Phase = AccessTools.Field(Manager, "currentPhase");
    private static readonly FieldInfo Callback = AccessTools.Field(Manager, "onEndCallback");
    private static readonly FieldInfo Library = AccessTools.Field(typeof(DialoguerDataManager), "_data");
    private static readonly AbstractDialoguePhase.PhaseCompleteHandler Advance =
        (AbstractDialoguePhase.PhaseCompleteHandler)Delegate.CreateDelegate(
            typeof(AbstractDialoguePhase.PhaseCompleteHandler), AccessTools.Method(Manager, "phaseComplete"));

    internal static bool Active {
        get {
            if (Dialogue.GetValue(null) != null) return true;
            // CutScene_cr marks the interaction active before moving the players.
            // Dialoguer itself starts only after the walk and opening animation.
            foreach (var point in UnityEngine.Object.FindObjectsOfType<DialogueInteractionPoint>())
                if (point.conversationIsActive && point.gameObject.scene == Level.Current.gameObject.scene)
                    return true;
            return false;
        }
    }

    private int script = -1;
    private int line;
    private DialoguerVariables locals;
    private DialoguerCallback callback;
    private readonly List<Global> globals = new List<Global>();
    private readonly List<BubbleText> texts = new List<BubbleText>();
    private HorizontalOrVerticalLayoutGroup layout;
    private int left, right, top, bottom;
    private float spacing;

    internal static DialogueSnapshot Capture(Snapshot snapshot) {
        if (!Dialoguer.ready) return null;
        var state = new DialogueSnapshot();
        var current = (DialoguerDialogue)Dialogue.GetValue(null);
        var scripts = ((DialoguerData)Library.GetValue(null)).dialogues;
        if (current != null) {
            state.script = scripts.IndexOf(current);
            state.line = current.phases.IndexOf((AbstractDialoguePhase)Phase.GetValue(null));
            state.locals = current.localVariables.Clone();
            state.callback = (DialoguerCallback)Callback.GetValue(null);
            if (state.script < 0 || state.line < 0) throw new InvalidOperationException("Unknown dialogue cursor");
            state.IncludeGlobals(current);
        }
        foreach (var record in snapshot.GameObjects)
            foreach (var entry in record.Components)
                if (entry.Component is DialogueInteractionPoint point) {
                    int id = (int)point.dialogueInteraction;
                    if (id >= 0 && id < scripts.Count) state.IncludeGlobals(scripts[id]);
                }

        var bubble = SpeechBubble.Instance;
        if (bubble != null) {
            // Different versions use one or two columns. Leave TMP's native
            // meshes and materials with their live owners.
            foreach (var field in FieldDumper.GetInstanceFields(typeof(SpeechBubble))) {
                if (field.FieldType.Name == "TextMeshProUGUI" && field.GetValue(bubble) is Component text)
                    state.texts.Add(new BubbleText(text));
            }
            state.layout = AccessTools.Field(typeof(SpeechBubble), "layout").GetValue(bubble) as HorizontalOrVerticalLayoutGroup;
            if (state.layout != null) {
                var padding = state.layout.padding;
                state.left = padding.left;
                state.right = padding.right;
                state.top = padding.top;
                state.bottom = padding.bottom;
                state.spacing = state.layout.spacing;
            }
        }
        return state;
    }

    private DialoguerDialogue Script => script < 0 ? null : DialoguerDataManager.GetDialogueById(script);

    internal static void Validate(DialogueSnapshot state) {
        if (state == null || state.script < 0) return;
        var dialogue = state.Script;
        if (dialogue == null || state.line < 0 || state.line >= dialogue.phases.Count ||
            state.locals == null || (!(dialogue.phases[state.line] is TextPhase) &&
                                     !(dialogue.phases[state.line] is WaitPhase)))
            throw new PortableCompatibilityException("Incompatible dialogue phase");
    }

    internal static void Restore(Snapshot snapshot) {
        // EndDialogue and StartDialogue would dispatch rewards, queue
        // transitions and run the first line again. Silently replace the cursor.
        var state = snapshot.Dialogue;
        (Phase.GetValue(null) as AbstractDialoguePhase)?.resetEvents();
        var current = state?.Script;
        var phase = current?.phases[state.line];
        Dialogue.SetValue(null, current);
        Phase.SetValue(null, phase);
        Callback.SetValue(null, state?.callback);
        LeaveScene();
        if (state == null) return; // Old, conversation-free slot.
        original = Swap(state.globals);
        if (current != null) {
            current.localVariables = state.locals.Clone();
            phase.resetEvents();
            phase.onPhaseComplete += Advance;
            // Do not call Start on a wait. Its timer is already in the scene.
            AccessTools.Method(typeof(AbstractDialoguePhase), "Reset").Invoke(phase, null);
            AccessTools.Field(typeof(AbstractDialoguePhase), "_localVariables").SetValue(phase, current.localVariables);
            AccessTools.Field(typeof(AbstractDialoguePhase), "_state").SetValue(phase, PhaseState.Start);
            if (phase is WaitPhase wait)
                foreach (var record in snapshot.GameObjects)
                    foreach (var entry in record.Components)
                        if (entry.Component is WaitPhaseComponent timer && timer.go) timer.phase = wait;
        }
        foreach (var text in state.texts) text.Apply();
        if (state.layout != null) {
            state.layout.padding = new RectOffset(state.left, state.right, state.top, state.bottom);
            state.layout.spacing = state.spacing;
            LayoutRebuilder.MarkLayoutForRebuild((RectTransform)state.layout.transform);
        }
    }

    private sealed class BubbleText {
        private readonly Component target;
        private readonly string content;
        private readonly bool autoSize;
        internal BubbleText(Component target) {
            this.target = target;
            content = (string)AccessTools.Property(target.GetType(), "text").GetValue(target, null);
            autoSize = (bool)AccessTools.Property(target.GetType(), "enableAutoSizing").GetValue(target, null);
        }

        internal void Apply() {
            if (target == null) return;
            AccessTools.Property(target.GetType(), "text").SetValue(target, content, null);
            AccessTools.Property(target.GetType(), "enableAutoSizing").SetValue(target, autoSize, null);
        }
    }

    // Only include flags referenced by this scene's conversations. A shared
    // slot must never import an entire profile's dialogue history.
    private void IncludeGlobals(DialoguerDialogue dialogue) {
        foreach (var phase in dialogue.phases) {
            if (phase is ConditionalPhase test && test.scope == VariableEditorScopes.Global)
                Include(test.type, test.variableId);
            if (phase is SetVariablePhase set && set.scope == VariableEditorScopes.Global)
                Include(set.type, set.variableId);
        }
    }

    private void Include(VariableEditorTypes type, int id) {
        foreach (var flag in globals)
            if (flag.Type == type && flag.Id == id) return;
        globals.Add(new Global(type, id));
    }

    private sealed class Global {
        internal readonly VariableEditorTypes Type;
        internal readonly int Id;
        private readonly object value;

        internal Global(VariableEditorTypes type, int id) {
            Type = type;
            Id = id;
            switch (type) {
                case VariableEditorTypes.Boolean: value = Dialoguer.GetGlobalBoolean(id); break;
                case VariableEditorTypes.Float: value = Dialoguer.GetGlobalFloat(id); break;
                case VariableEditorTypes.String: value = Dialoguer.GetGlobalString(id); break;
            }
        }

        internal void Apply() {
            switch (Type) {
                case VariableEditorTypes.Boolean: Dialoguer.SetGlobalBoolean(Id, (bool)value); break;
                case VariableEditorTypes.Float: Dialoguer.SetGlobalFloat(Id, (float)value); break;
                case VariableEditorTypes.String: Dialoguer.SetGlobalString(Id, (string)value); break;
            }
        }
    }

    private static List<Global> original;

    private static List<Global> Swap(List<Global> flags) {
        if (flags == null || flags.Count == 0) return null;
        var previous = new List<Global>();
        foreach (var flag in flags) previous.Add(new Global(flag.Type, flag.Id));
        foreach (var flag in flags) flag.Apply();
        return previous;
    }

    // A profile write can happen inside a dialogue callback. Put the real
    // values back before the existing stage-load overrides run.
    [HarmonyPatch]
    private static class SaveGuard {
        private static IEnumerable<MethodBase> TargetMethods() {
            yield return AccessTools.Method(typeof(PlayerData), "SaveCurrentFile");
            // A failed cloud save can retry directly through Save.
            yield return AccessTools.Method(typeof(PlayerData), "Save", new[] { typeof(int) });
        }

        private sealed class SavedFlags {
            internal List<Global> Original, Live;
        }

        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void Prefix(out SavedFlags __state) {
            __state = null;
            if (original == null) return;
            __state = new SavedFlags { Original = original, Live = Swap(original) };
            original = null; // Nested Save must respect the other load overrides.
        }

        [HarmonyFinalizer]
        private static void Finalizer(SavedFlags __state) {
            if (__state == null) return;
            original = __state.Original;
            foreach (var flag in __state.Live) flag.Apply();
        }
    }

    internal static void LeaveScene() {
        if (original == null) return;
        foreach (var flag in original) flag.Apply();
        original = null;
    }
}
