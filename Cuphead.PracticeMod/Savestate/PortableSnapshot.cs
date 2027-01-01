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
            // Narrow migration for the last release that captured SceneLoader. These
            // builds have identical field layouts and method tokens. Remove this
            // exception before changing either, including compiler-generated members.
#if v1_0
            const string previousBuild = "09861da7-5549-4e4c-ab24-7c407b20e146";
#elif v1_1
            const string previousBuild = "7b4b8ad1-311b-42b3-92fd-62581f9db42a";
#elif v1_2
            const string previousBuild = "d0f566fa-6471-4a32-ab9f-0fd3d62d00a1";
#else
            const string previousBuild = "4d91e339-5177-4a29-8694-ffef5be60eee";
#endif
            string source = r.ReadString();
            if (source != Build && source != "CPM1/" + typeof(Level).Module.ModuleVersionId + "/" + previousBuild)
                throw new IOException("Incompatible game or mod build");
            LevelId = (Levels)r.ReadInt32();
            Mode = (Level.Mode)r.ReadInt32();
            Scene = r.ReadString();
            Multiplayer = r.ReadBoolean();
            body = (int)r.BaseStream.Position;
        }
    }

    private readonly int body;
    private static readonly string Build = "CPM1/" + typeof(Level).Module.ModuleVersionId + "/" +
        typeof(PortableSnapshot).Module.ModuleVersionId;

    private static bool GameplayStatic(FieldInfo field) {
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
            scene.Write(w, s);
            var graph = new PortableGraph(scene, output: w);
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
                    if (RestoreScriptFields(c.Component))
                        foreach (var value in c.Fields.Values) graph.Write(value);
                }
            }
            foreach (var entry in s.Statics) {
                if (!GameplayStatic(entry.Field)) continue;
                w.Write(true);
                graph.Write(entry.Field.DeclaringType);
                w.Write(entry.Field.Name);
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
            w.Flush();
            return new PortableSnapshot(stream.ToArray());
        }
    }

    // Third-party components like TextMeshPro own instance-specific meshes
    // and materials. Replacing their caches with assets matched by name can
    // cause two components to destroy the same native resource at unload.
    private static readonly FieldInfo[] NoFields = new FieldInfo[0];
    private static bool RestoreScriptFields(Component component) =>
        component.GetType().Assembly == typeof(Level).Assembly &&
        !FieldDumper.IsExcludedType(component.GetType());

    internal Snapshot Bind(int slot) {
        var scene = new PortableScene();
        var s = new Snapshot(Scene, slot);
        var walker = new GraphWalker(s);
        try {
            using (var r = new BinaryReader(new MemoryStream(Data))) {
                r.BaseStream.Position = body;
                int objectCount = scene.Read(r, s);
                var graph = new PortableGraph(scene, input: r);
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
                        var fields = RestoreScriptFields(component)
                            ? FieldDumper.GetInstanceFields(component.GetType()) : NoFields;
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
                    Type owner = (Type)graph.Read();
                    var field = owner.GetField(r.ReadString(), BindingFlags.DeclaredOnly | BindingFlags.Static |
                        BindingFlags.Public | BindingFlags.NonPublic);
                    if (!GameplayStatic(field)) throw new IOException("Unexpected static");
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
                if (r.BaseStream.Position != Data.Length) throw new IOException("Incomplete snapshot");
                s.PortableHandles.AddRange(graph.Handles);
                return s;
            }
        } catch {
            scene.Rollback();
            throw;
        }
    }
}
