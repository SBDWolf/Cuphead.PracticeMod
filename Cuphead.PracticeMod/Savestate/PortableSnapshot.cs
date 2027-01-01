using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using BepInEx.CupheadPracticeMod.Components;

namespace BepInEx.CupheadPracticeMod.Savestate;

// A portable slot contains bytes only. No Unity references survive scene teardown.
internal sealed class PortableSnapshot {
    internal readonly Levels LevelId;
    internal readonly Level.Mode Mode;
    internal readonly string Scene;
    internal readonly bool Multiplayer;
    internal readonly byte[] Data;

    internal PortableSnapshot(byte[] data) {
        Data = data;
        using (var r = new BinaryReader(new MemoryStream(data))) {
            string source = r.ReadString();
            if (source != Build)
                throw new PortableCompatibilityException(source.StartsWith("CPM1/")
                    ? "Old savestate format. Please recreate this slot."
                    : "Incompatible savestate format or Cuphead build");
            LevelId = (Levels)r.ReadInt32();
            Mode = (Level.Mode)r.ReadInt32();
            Scene = r.ReadString();
            Multiplayer = r.ReadBoolean();
            // Only the newly supported Die House needs a location discriminator.
            // A renamed or shared file must still match the active island.
            if (LevelId == Levels.DiceGate && (Scenes)r.ReadInt32() != PlayerData.Data.CurrentMap)
                throw new PortableCompatibilityException("Savestate belongs to a different Die House");
            body = (int)r.BaseStream.Position;
        }
    }

    private readonly int body;
    // Bump the format for incompatible wire or restore semantics. The schema
    // separately checks the actual types used by this slot across mod releases.
    private static readonly string Build = "CPM2/" + typeof(Level).Module.ModuleVersionId;

    internal static bool RestoreScriptFields(Type type) =>
        type.Assembly == typeof(Level).Assembly && !FieldDumper.IsExcludedType(type);

    internal static bool GameplayStatic(FieldInfo field) {
        Type owner = field.DeclaringType;
        // Never import the profile, file selection, platform services, device
        // bindings or scene loader from another run.
        if (owner == typeof(PlayerManager)) return field.Name == "players" || field.Name.StartsWith("On");
        return owner == typeof(CupheadTime) || owner == typeof(PauseManager) ||
            owner == typeof(DebugInfo) || typeof(Level).IsAssignableFrom(owner) ||
            typeof(AbstractPlayerController).IsAssignableFrom(owner) ||
            owner.Name.Contains("Level") || owner.Name.StartsWith("PlayerStats") ||
            owner.Name.StartsWith("Projectile") || owner.Name.StartsWith("Damage");
    }

    internal static PortableSnapshot Capture(Snapshot s) {
        var scene = new PortableScene();
        using (var stream = new MemoryStream())
        using (var w = new BinaryWriter(stream)) {
            w.Write(Build);
            w.Write((int)Level.Current.CurrentLevel);
            w.Write((int)Level.Current.mode);
            w.Write(s.SceneName);
            w.Write(PlayerManager.Multiplayer);
            if (Level.Current.CurrentLevel == Levels.DiceGate) w.Write((int)PlayerData.Data.CurrentMap);
            var schema = new PortableSchema();
            scene.Write(w, s, schema);
            var graph = new PortableGraph(scene, schema, output: w);
            foreach (var record in s.GameObjects) {
                graph.Write(record.GameObject);
                w.Write(record.ActiveInHierarchy);
                w.Write(record.ActiveSelf);
                w.Write(record.Tag);
                w.Write(record.Layer);
                w.Write(record.IsStatic);
                w.Write(record.Components.Count);
                foreach (var c in record.Components) {
                    graph.Write(c.Component);
                    graph.Write(c.Enabled);
                    graph.Write(c.Props);
                    if (c.Fields == null) throw new IOException("Incomplete component capture");
                    if (RestoreScriptFields(c.Component.GetType()))
                        foreach (var value in c.Fields.Values) graph.Write(value);
                }
            }
            foreach (var entry in s.Statics) {
                if (!GameplayStatic(entry.Field)) continue;
                w.Write(true);
                w.Write(schema.AddStatic(entry.Field));
                graph.Write(entry.Value);
            }
            w.Write(false);
            graph.Write(s.UnityRandomState);
            graph.Write(s.RngSession);
            w.Write(s.CaptureTime);
            w.Write(s.TimeScale);
            w.Write(s.AudioPaused);
            graph.Write(s.Coroutines);
            graph.Write(s.CoroutineAliases);
            graph.Write(s.DestroyDelays);
            graph.Write(s.Invokes);
            graph.Write(s.PendingTriggers);
            graph.Write(s.PendingCrossFades);
            graph.Write(s.AwokenPreCapture);
            graph.Write(s.UnstartedCollisionChildren);
            // Optional extension. Earlier saves stored only the running speed.
            if (s.FrameAdvancePaused || s.Dialogue != null) w.Write(s.FrameAdvancePaused);
            if (s.Dialogue != null) graph.Write(s.Dialogue);
            int end = checked((int)stream.Position);
            schema.Write(w);
            w.Write(end);
            w.Flush();
            return new PortableSnapshot(stream.ToArray());
        }
    }

    // Third-party components like TextMeshPro own instance-specific meshes
    // and materials. Replacing their caches with assets matched by name can
    // cause two components to destroy the same native resource at unload.
    internal Snapshot Bind(int slot) {
        var scene = new PortableScene();
        var s = new Snapshot(Scene, slot);
        var walker = new GraphWalker(s);
        try {
            using (var r = new BinaryReader(new MemoryStream(Data))) {
                // Resolve the entire schema before scene.Read can instantiate anything.
                r.BaseStream.Position = Data.Length - sizeof(int);
                int end = r.ReadInt32();
                if (end < body || end >= Data.Length - sizeof(int)) throw new IOException("Invalid schema offset");
                r.BaseStream.Position = end;
                var schema = PortableSchema.Read(r);
                if (r.BaseStream.Position != Data.Length - sizeof(int)) throw new IOException("Invalid schema length");
                r.BaseStream.Position = body;
                int objectCount = scene.Read(r, s, schema);
                var graph = new PortableGraph(scene, schema, input: r);
                for (int objectIndex = 0; objectIndex < objectCount; objectIndex++) {
                    var record = new GameObjectRecord((GameObject)graph.Read()) {
                        ActiveInHierarchy = r.ReadBoolean(), ActiveSelf = r.ReadBoolean(),
                        Tag = r.ReadString(), Layer = r.ReadInt32(), IsStatic = r.ReadBoolean()
                    };
                    // Consume older loader records to preserve graph IDs, but
                    // leave the live transition controller and its UI untouched.
                    bool loader = record.GameObject.transform.root.GetComponent<SceneLoader>() != null;
                    if (!loader) s.GameObjects.Add(record);
                    int count = r.ReadInt32();
                    for (int i = 0; i < count; i++) {
                        Component component = (Component)graph.Read();
                        var fields = schema.ComponentFields(component.GetType());
                        var node = new PlainNode(component, fields, new object[fields.Length]);
                        if (!loader) s.PlainNodes.Add(node);
                        var c = new ComponentRecord(component, node) { Enabled = (bool?)graph.Read() };
                        c.Props.AddRange((List<KeyValuePair<string, object>>)graph.Read());
                        record.Components.Add(c);
                        for (int j = 0; j < fields.Length; j++) {
                            object value = graph.Read(fields[j].GetValue(component));
                            // A destroyed child has a managed wrapper in the original
                            // registry but becomes a real null across scene loads.
                            // OnDestroy unsubscribes from every remaining entry.
                            if (component is AbstractCollidableObject && value is List<CollisionChild> children)
                                children.RemoveAll(child => child == null);
                            node.Values[j] = value;
                            if (!loader) walker.DiscoverValue(value);
                        }
                    }
                }
                while (r.ReadBoolean()) {
                    var field = schema.StaticAt(r.ReadInt32());
                    object value = graph.Read(field.GetValue(null));
                    s.Statics.Add(new StaticNode(field, value));
                    walker.DiscoverValue(value);
                }
                s.UnityRandomState = (UnityEngine.Random.State)graph.Read();
                s.RngSession = (Rng.RngState.SessionSnapshot)graph.Read();
                s.RngSession.Rebase();
                s.CaptureTime = r.ReadSingle();
                s.TimeScale = r.ReadSingle();
                s.AudioPaused = r.ReadBoolean();
                s.Coroutines.AddRange((List<CoroutineRecord>)graph.Read());
                foreach (var coroutine in s.Coroutines)
                    foreach (var level in coroutine.Chain) walker.DiscoverValue(level.Enumerator);
                foreach (var pair in (Dictionary<Coroutine, Coroutine>)graph.Read()) s.CoroutineAliases.Add(pair.Key, pair.Value);
                foreach (var pair in (Dictionary<UnityEngine.Object, float>)graph.Read()) s.DestroyDelays.Add(pair.Key, pair.Value);
                s.Invokes.AddRange((List<InvokeRecord>)graph.Read());
                s.PendingTriggers.AddRange((List<TriggerRecord>)graph.Read());
                s.PendingCrossFades.AddRange((List<CrossFadeRecord>)graph.Read());
                s.AwokenPreCapture.AddRange((List<GameObject>)graph.Read());
                s.UnstartedCollisionChildren.AddRange((List<MonoBehaviour>)graph.Read());
                if (r.BaseStream.Position < end) s.FrameAdvancePaused = r.ReadBoolean();
                if (r.BaseStream.Position < end && Level.Current.type == Level.Type.Tutorial)
                    s.Dialogue = (DialogueSnapshot)graph.Read();
                if (r.BaseStream.Position != end) throw new IOException("Incomplete snapshot");
                s.PortableHandles.AddRange(graph.Handles);
                return s;
            }
        } catch {
            scene.Rollback();
            throw;
        }
    }
}
