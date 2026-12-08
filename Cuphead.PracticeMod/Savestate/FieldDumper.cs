using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using BepInEx.CupheadPracticeMod.Components;
using BepInEx.CupheadPracticeMod.Rng;

namespace BepInEx.CupheadPracticeMod.Savestate;

internal sealed class ReferenceComparer : IEqualityComparer<object> {
    public new bool Equals(object a, object b) {
        return ReferenceEquals(a, b);
    }

    public int GetHashCode(object obj) {
        return RuntimeHelpers.GetHashCode(obj);
    }
}

/// <summary>
/// Reflection engine that captures and restores plain C# state: component fields, the
/// transitive object graph behind them, and static fields. Unity objects are handled by
/// the property mirror; this dumper covers everything managed.
/// </summary>
internal static class FieldDumper {
    internal const int MaxNodes = 400000;

    private static readonly Dictionary<Type, FieldInfo[]> InstanceFieldsCache = new Dictionary<Type, FieldInfo[]>();
    private static readonly Dictionary<Type, FieldInfo[]> StaticFieldsCache = new Dictionary<Type, FieldInfo[]>();
    private static Type[] staticFieldTypes;
    internal static bool WarnedNodeCap;
    internal static bool WarnedMultiDimArray;

    /// <summary>
    /// Namespaces whose object state is never part of a savestate (input, text meshing,
    /// dialogue, tooling). Values from them are written back by reference but not walked.
    /// </summary>
    internal static readonly string[] ExcludedNamespacePrefixes = {
        "Rewired", "TMPro", "DialoguerCore", "DialoguerEditor", "BepInEx", "HarmonyLib", "Harmony",
        "Mono.", "MonoMod", "Iced", "System.Threading", "System.Reflection", "System.Runtime",
    };

    public static readonly ReferenceComparer RefComparer = new ReferenceComparer();

    public static bool IsModType(Type type) {
        string ns = type.Namespace;
        return ns != null && ns.StartsWith("BepInEx");
    }

    /// <summary>
    /// Only objects carrying a PluginComponent (the plugin host subtree) are mod-owned.
    /// Diagnostic add-ons the mod places on game objects (HitboxRenderer etc.) must not
    /// disqualify them: gameplay state lives on those objects.
    /// </summary>
    public static bool IsModObject(GameObject gameObject) {
        Component[] components = gameObject.GetComponents<Component>();
        foreach (Component component in components) {
            if ((object)component != null && component is PluginComponent) {
                return true;
            }
        }
        return false;
    }

    internal static bool TypeNamespaceStartsWith(Type type, string prefix) {
        string ns = type.Namespace;
        return ns != null && ns.StartsWith(prefix);
    }

    internal static bool IsExcludedType(Type type) {
        if (type.IsArray) {
            // Type.Namespace leaks the element namespace for arrays (a Coroutine[]
            // reports "UnityEngine"), which wrongly excludes handle lists and other
            // Unity-reference arrays from the graph. Arrays are plain managed
            // reference storage: only mod-side element types stay excluded.
            return IsModType(type.GetElementType());
        }
        if (IsModType(type) && IsCompilerGeneratedIterator(type)) {
            // Mod-side replacement-coroutine state machines are game-state carriers: their
            // hoisted locals (spawner side, counters, targets) are part of the world and
            // must be captured, or a load resumes them with pre-load timeline values.
            return false;
        }
        if (TypeNamespaceStartsWith(type, "UnityEngine") || IsModType(type)) {
            return true;
        }
        string ns = type.Namespace;
        if (ns == null) {
            return false;
        }
        foreach (string prefix in ExcludedNamespacePrefixes) {
            if (ns.StartsWith(prefix)) {
                return true;
            }
        }
        return false;
    }
    /// <summary>Compiler-generated iterator classes (Roslyn d__, mcs c__Iterator) hold hoisted coroutine state.</summary>
    internal static bool IsCompilerGeneratedIterator(Type type) {
        return type.IsNested && type.Name != null && type.Name.Contains("<") && type.Name.Contains(">");
    }


    internal static bool IsLeafValueType(Type type) {
        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) ||
            type == typeof(IntPtr) || type == typeof(UIntPtr) || type == typeof(Type)) {
            return true;
        }
        // Pure-data Unity structs: covered by writing the boxed struct back.
        return type == typeof(Vector2) || type == typeof(Vector3) || type == typeof(Vector4) ||
               type == typeof(Quaternion) || type == typeof(Color) || type == typeof(Color32) ||
               type == typeof(Rect) || type == typeof(Bounds) || type == typeof(Matrix4x4) ||
               type == typeof(LayerMask);
    }

    internal static bool IsLeafObject(object value) {
        if (value == null) {
            return true;
        }
        Type type = value.GetType();
        return IsLeafValueType(type) || typeof(UnityEngine.Object).IsAssignableFrom(type) ||
               typeof(Delegate).IsAssignableFrom(type) || IsExcludedType(type);
    }

    public static FieldInfo[] GetInstanceFields(Type type) {
        FieldInfo[] cached;
        if (InstanceFieldsCache.TryGetValue(type, out cached)) {
            return cached;
        }

        List<FieldInfo> fields = new List<FieldInfo>();
        Type current = type;
        while (current != null && current != typeof(object) && !TypeNamespaceStartsWith(current, "UnityEngine")) {
            foreach (FieldInfo field in current.GetFields(BindingFlags.Public | BindingFlags.NonPublic |
                                                          BindingFlags.Instance | BindingFlags.DeclaredOnly)) {
                if (field.IsLiteral || field.FieldType.IsPointer) {
                    continue;
                }
                fields.Add(field);
            }
            current = current.BaseType;
        }

        cached = fields.ToArray();
        InstanceFieldsCache[type] = cached;
        return cached;
    }

    private static FieldInfo[] GetStaticFields(Type type) {
        FieldInfo[] cached;
        if (StaticFieldsCache.TryGetValue(type, out cached)) {
            return cached;
        }

        List<FieldInfo> fields = new List<FieldInfo>();
        foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic |
                                                   BindingFlags.Static | BindingFlags.DeclaredOnly)) {
            if (field.IsLiteral || field.IsInitOnly || field.FieldType.IsPointer || field.FieldType.IsByRef) {
                continue;
            }
            if (field.GetCustomAttributes(typeof(ThreadStaticAttribute), false).Length > 0) {
                continue;
            }
            fields.Add(field);
        }

        cached = fields.ToArray();
        StaticFieldsCache[type] = cached;
        return cached;
    }

    /// <summary>Game assembly types (plus explicitly included mod state) that own snapshotted statics.</summary>
    private static Type[] GetStaticFieldTypes() {
        if (staticFieldTypes != null) {
            return staticFieldTypes;
        }

        List<Type> types = new List<Type>();
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies()) {
            string name = assembly.GetName().Name;
            if (name == null || !name.StartsWith("Assembly-CSharp")) {
                continue;
            }
            foreach (Type type in SafeGetTypes(assembly)) {
                // Generic statics (AssetLoader`1.Instance) cannot be late-bound; skip them.
                if (IsExcludedType(type) || type.ContainsGenericParameters) {
                    continue;
                }
                types.Add(type);
            }
        }
        // Explicit mod-side session state.
        types.Add(typeof(RngState));
        types.Add(typeof(DebugInfo));

        staticFieldTypes = types.ToArray();
        return staticFieldTypes;
    }

    private static IEnumerable<Type> SafeGetTypes(Assembly assembly) {
        try {
            return assembly.GetTypes();
        } catch (ReflectionTypeLoadException) {
            return new Type[0];
        }
    }

    /// <summary>Captures every snapshotted static field.</summary>
    public static void CaptureStatics(GraphWalker walker) {
        Snapshot snapshot = walker.Snapshot;
        foreach (Type type in GetStaticFieldTypes()) {
            foreach (FieldInfo field in GetStaticFields(type)) {
                object value;
                try {
                    value = field.GetValue(null);
                } catch (Exception) {
                    value = null;
                }
                walker.DiscoverValue(value);
                snapshot.Statics.Add(new StaticNode(field, value));
            }
        }
    }

    public static void RestoreStatics(Snapshot snapshot) {
        foreach (StaticNode node in snapshot.Statics) {
            try {
                node.Field.SetValue(null, node.Value);
            } catch (Exception exception) {
                Plugin.Log.LogWarning($"Savestate: failed to restore static {node.Field.DeclaringType?.Name}.{node.Field.Name}: {exception.Message}");
            }
        }
    }

    public static void RestorePlainNodes(Snapshot snapshot) {
        // Struct values are self-contained boxes and references are identity-stable, so any
        // write order is correct; reverse keeps nested data landing after its parents.
        int playerNodes = 0;
        int motorNodes = 0;
        int sallyNodes = 0;
        for (int i = snapshot.PlainNodes.Count - 1; i >= 0; i--) {
            PlainNode node = snapshot.PlainNodes[i];
            if (node.Node is AbstractPlayerController) {
                playerNodes++;
            } else if (node.Node is LevelPlayerMotor) {
                motorNodes++;
            } else if (node.Node is DevilLevelPlatform) {
                sallyNodes++;
            }
            try {
                if (node.Fields == null) {
                    Array array = (Array)node.Node;
                    for (int index = 0; index < node.Values.Length; index++) {
                        array.SetValue(node.Values[index], index);
                    }
                } else {
                    for (int index = 0; index < node.Fields.Length; index++) {
                        try {
                            node.Fields[index].SetValue(node.Node, node.Values[index]);
                        } catch (Exception) {
                            // Skip fields the runtime refuses to write (rare runtime-managed fields).
                        }
                    }
                }
            } catch (Exception exception) {
                Plugin.Log.LogWarning($"Savestate: failed to restore node {node.Node?.GetType().Name}: {exception.Message}");
            }
        }
        Plugin.Log.LogInfo($"Savestate: field nodes written: player {playerNodes}, motor {motorNodes}, platform {sallyNodes}");
    }
}

/// <summary>Per-capture graph walker; deduplicates nodes so cycles terminate.</summary>
internal sealed class GraphWalker {
    public readonly Snapshot Snapshot;
    private readonly Dictionary<object, PlainNode> visited = new Dictionary<object, PlainNode>(FieldDumper.RefComparer);

    public GraphWalker(Snapshot snapshot) {
        Snapshot = snapshot;
    }

    public PlainNode CaptureComponent(Component component) {
        return RecordNode(component);
    }

    /// <summary>
    /// Discovers everything reachable behind one value. Unity objects are leaves here (the
    /// scene walk owns them); struct values ride inside their owning box; only class/array
    /// members become nodes.
    /// </summary>
    public void DiscoverValue(object value) {
        if (value == null) {
            return;
        }
        Type type = value.GetType();
        if (type.IsValueType) {
            DiscoverStructFields(value);
            return;
        }
        if (typeof(UnityEngine.Object).IsAssignableFrom(type) || FieldDumper.IsLeafObject(value)) {
            return;
        }
        RecordNode(value);
    }

    private PlainNode RecordNode(object node) {
        PlainNode existing;
        if (visited.TryGetValue(node, out existing)) {
            return existing;
        }
        if (Snapshot.PlainNodes.Count >= FieldDumper.MaxNodes) {
            if (!FieldDumper.WarnedNodeCap) {
                FieldDumper.WarnedNodeCap = true;
                Plugin.Log.LogWarning("Savestate: object graph node cap reached; dump is partial");
            }
            visited[node] = null;
            return null;
        }

        PlainNode record;
        if (node is Array array) {
            if (array.Rank != 1) {
                if (!FieldDumper.WarnedMultiDimArray) {
                    FieldDumper.WarnedMultiDimArray = true;
                    Plugin.Log.LogWarning("Savestate: multi-dimensional arrays are not snapshotted");
                }
                visited[node] = null;
                return null;
            }
            object[] values = new object[array.Length];
            visited[node] = record = new PlainNode(array, null, values);
            Snapshot.PlainNodes.Add(record);
            for (int i = 0; i < array.Length; i++) {
                object element = array.GetValue(i);
                values[i] = element;
                DiscoverValue(element);
            }
            return record;
        }

        FieldInfo[] fields = FieldDumper.GetInstanceFields(node.GetType());
        object[] fieldValues = new object[fields.Length];
        visited[node] = record = new PlainNode(node, fields, fieldValues);
        Snapshot.PlainNodes.Add(record);
        for (int i = 0; i < fields.Length; i++) {
            object value;
            try {
                value = fields[i].GetValue(node);
            } catch (Exception) {
                value = null;
            }
            fieldValues[i] = value;
            DiscoverValue(value);
        }
        return record;
    }

    /// <summary>
    /// Recurses into a struct purely to discover class/array nodes behind it; the struct
    /// itself is restored by writing its captured box back to the owning field.
    /// </summary>
    private void DiscoverStructFields(object boxedStruct) {
        Type type = boxedStruct.GetType();
        if (FieldDumper.IsLeafValueType(type) || FieldDumper.IsExcludedType(type)) {
            return;
        }
        Type current = type;
        while (current != null && current != typeof(object) && current != typeof(ValueType) &&
               !FieldDumper.TypeNamespaceStartsWith(current, "UnityEngine")) {
            foreach (FieldInfo field in current.GetFields(BindingFlags.Public | BindingFlags.NonPublic |
                                                          BindingFlags.Instance | BindingFlags.DeclaredOnly)) {
                if (field.IsLiteral || field.FieldType.IsPointer) {
                    continue;
                }
                object value;
                try {
                    value = field.GetValue(boxedStruct);
                } catch (Exception) {
                    continue;
                }
                if (value == null) {
                    continue;
                }
                Type fieldType = value.GetType();
                if (FieldDumper.IsLeafValueType(fieldType) || typeof(UnityEngine.Object).IsAssignableFrom(fieldType) ||
                    typeof(Delegate).IsAssignableFrom(fieldType) || FieldDumper.IsExcludedType(fieldType)) {
                    continue;
                }
                if (fieldType.IsValueType) {
                    DiscoverStructFields(value);
                } else {
                    RecordNode(value);
                }
            }
            current = current.BaseType;
        }
    }
}
