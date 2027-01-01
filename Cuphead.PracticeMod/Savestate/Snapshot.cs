using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Savestate;

/// <summary>
/// One captured world state. All captured objects are expected to still be alive when the
/// snapshot is restored (the destroy deferral keeps them alive while armed), so restore
/// writes everything back in place instead of remapping anything.
/// </summary>
internal sealed class Snapshot {
    public readonly string SceneName;
    public readonly int Slot;

    /// <summary>Every Unity object that existed at capture time; used to park new objects on restore.</summary>
    public readonly HashSet<Object> Identity = new HashSet<Object>(new ObjectIdComparer<Object>());

    public readonly List<GameObjectRecord> GameObjects = new List<GameObjectRecord>();
    public readonly List<PlainNode> PlainNodes = new List<PlainNode>();
    public readonly List<StaticNode> Statics = new List<StaticNode>();

    public Rng.RngState.SessionSnapshot RngSession = new Rng.RngState.SessionSnapshot();
    public Random.State UnityRandomState;
    public float TimeScale = 1f;
    public DialogueSnapshot Dialogue;
    public bool FrameAdvancePaused;
    public bool AudioPaused;
    public float CaptureTime;
    /// <summary>Live coroutines at capture time, in start order.</summary>
    public readonly List<CoroutineRecord> Coroutines = new List<CoroutineRecord>();
    public readonly List<Coroutine> PortableHandles = new List<Coroutine>();
    // Game fields may still hold the wrapper ticket after it handed off to a live coroutine.
    public readonly Dictionary<Coroutine, Coroutine> CoroutineAliases = new Dictionary<Coroutine, Coroutine>();
    public readonly Dictionary<Object, float> DestroyDelays = new Dictionary<Object, float>(new ObjectIdComparer<Object>());
    public readonly List<InvokeRecord> Invokes = new List<InvokeRecord>();
    public readonly List<TriggerRecord> PendingTriggers = new List<TriggerRecord>();
    public readonly List<CrossFadeRecord> PendingCrossFades = new List<CrossFadeRecord>();
    /// <summary>Objects awake (Awake ran) at capture time; the restore schedules replays only for</summary>
    /// <summary>captured inactive objects that awoke after this snapshot (during the rewound window).</summary>
    public readonly List<GameObject> AwokenPreCapture = new List<GameObject>();
    public readonly List<MonoBehaviour> UnstartedCollisionChildren = new List<MonoBehaviour>();
    /// <summary>Lazily built (node, field) slots whose captured value is a Unity object; the park-time
    /// live reference nulling scans only these instead of every field of every node.</summary>
    public List<KeyValuePair<PlainNode, System.Reflection.FieldInfo>> UnityRefSlots;
    public bool UnityRefSlotsBuilt;

    public Snapshot(string sceneName, int slot) {
        SceneName = sceneName;
        Slot = slot;
    }

    public bool IsValidForScene(string sceneName) {
        return SceneName == sceneName;
    }
}

internal sealed class GameObjectRecord {
    public readonly GameObject GameObject;
    public bool ActiveInHierarchy;
    public bool ActiveSelf;
    public string Tag;
    public int Layer;
    public bool IsStatic;
    public readonly List<ComponentRecord> Components = new List<ComponentRecord>();

    public GameObjectRecord(GameObject gameObject) {
        GameObject = gameObject;
    }
}

internal sealed class ComponentRecord {
    public readonly Component Component;
    /// <summary>Captured values of the component's C# fields.</summary>
    public readonly PlainNode Fields;
    /// <summary>Captured native properties in restore order.</summary>
    public readonly List<KeyValuePair<string, object>> Props = new List<KeyValuePair<string, object>>();
    /// <summary>Captured Behaviour.enabled; null for non-Behaviour components. The engine
    /// applies it around the property writes so enable/disable side effects see restored state.</summary>
    public bool? Enabled;

    public ComponentRecord(Component component, PlainNode fields) {
        Component = component;
        Fields = fields;
    }
}

/// <summary>A plain (non-Unity) object with its captured field values.</summary>
internal sealed class PlainNode {
    public readonly object Node;
    public readonly FieldInfo[] Fields;
    /// <summary>Null for array nodes, whose Values are the captured elements.</summary>
    public readonly object[] Values;
    public System.Array ShapedArray;

    public PlainNode(object node, FieldInfo[] fields, object[] values) {
        Node = node;
        Fields = fields;
        Values = values;
    }
}

internal sealed class StaticNode {
    public readonly FieldInfo Field;
    public readonly object Value;

    public StaticNode(FieldInfo field, object value) {
        Field = field;
        Value = value;
    }
}

internal sealed class CoroutineRecord {
    public readonly MonoBehaviour Behaviour;
    public readonly IEnumerator Enumerator;
    /// <summary>The engine ticket handle; fake-null once the coroutine completed since capture.</summary>
    public readonly Coroutine Handle;
    public string MethodName;
    public float? RemainingWait;
    /// <summary>Pending-yield chain: (enumerator level, captured Current value), outermost first.</summary>
    public readonly List<ChainLevel> Chain = new List<ChainLevel>();

    public CoroutineRecord(MonoBehaviour behaviour, IEnumerator enumerator, Coroutine handle) {
        Behaviour = behaviour;
        Enumerator = enumerator;
        Handle = handle;
    }
}

internal sealed class ChainLevel {
    public readonly IEnumerator Enumerator;
    public object CapturedCurrent;

    public ChainLevel(IEnumerator enumerator, object capturedCurrent) {
        Enumerator = enumerator;
        CapturedCurrent = capturedCurrent;
    }
}

internal sealed class InvokeRecord {
    public readonly MonoBehaviour Behaviour;
    public readonly string Method;
    public readonly float TargetTime;
    public readonly bool Repeating;
    public readonly float Period;

    public InvokeRecord(MonoBehaviour behaviour, string method, float targetTime, bool repeating, float period) {
        Behaviour = behaviour;
        Method = method;
        TargetTime = targetTime;
        Repeating = repeating;
        Period = period;
    }
}

internal sealed class TriggerRecord {
    public readonly Animator Animator;
    public readonly int Hash;

    public TriggerRecord(Animator animator, int hash) {
        Animator = animator;
        Hash = hash;
    }
}

internal sealed class CrossFadeRecord {
    public readonly Animator Animator;
    public readonly string StateName;
    public readonly float Duration;
    public readonly int Layer;
    public readonly bool FixedTime;

    public CrossFadeRecord(Animator animator, string stateName, float duration, int layer, bool fixedTime) {
        Animator = animator;
        StateName = stateName;
        Duration = duration;
        Layer = layer;
        FixedTime = fixedTime;
    }
}

/// <summary>Matches live Unity objects by native instance ID, even across managed wrappers.</summary>
internal sealed class ObjectIdComparer<T> : IEqualityComparer<T> where T : Object {
    public bool Equals(T a, T b) {
        if (ReferenceEquals(a, b)) {
            return true;
        }
        if ((object)a == null || (object)b == null) {
            return false;
        }
        return a.GetInstanceID() == b.GetInstanceID();
    }

    public int GetHashCode(T obj) {
        return (object)obj == null ? 0 : obj.GetInstanceID();
    }
}
