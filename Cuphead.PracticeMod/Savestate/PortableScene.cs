using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace BepInEx.CupheadPracticeMod.Savestate;

// A preorder table gives every scene object and component a file-local identity.
// Match by parent, name, component signature and occurrence, never by instance ID.
internal sealed class PortableScene {
    private readonly Dictionary<Object, int> ids = new Dictionary<Object, int>(new ObjectIdComparer<Object>());
    private readonly List<Object> objects = new List<Object>();
    private readonly Dictionary<Type, Dictionary<string, List<Object>>> assets = new Dictionary<Type, Dictionary<string, List<Object>>>();
    private readonly List<GameObject> created = new List<GameObject>();
    private readonly Dictionary<string, List<GameObject>> live = new Dictionary<string, List<GameObject>>();
    private readonly Dictionary<string, List<GameObject>> templates = new Dictionary<string, List<GameObject>>();

    private void Add(Object obj) {
        ids.Add(obj, objects.Count);
        objects.Add(obj);
    }

    internal void Write(BinaryWriter w, Snapshot snapshot, PortableSchema schema) {
        w.Write(snapshot.GameObjects.Count);
        foreach (var record in snapshot.GameObjects) {
            var go = record.GameObject;
            var parent = go.transform.parent;
            w.Write(parent != null && ids.TryGetValue(parent.gameObject, out int index) ? index : -1);
            w.Write(go.name);
            Add(go);
            w.Write(record.Components.Count);
            foreach (var c in record.Components) {
                w.Write(schema.ComponentId(c.Component.GetType()));
                Add(c.Component);
            }
        }
    }

    private static string BaseName(string name) => name.Replace("(Clone)", "").TrimEnd();

    private static bool Matches(GameObject go, Type[] types) {
        foreach (var type in types) {
            if (type.Assembly == typeof(Level).Assembly && go.GetComponent(type) == null) return false;
        }
        return true;
    }

    private GameObject Recreate(string name, Type[] types, Transform parent) {
        // Moving platforms and other actors change parent during play. The
        // transform pass will put these objects back under the saved parent.
        if (live.TryGetValue(name, out var existing)) {
            foreach (var item in existing) {
                if (item != null && !ids.ContainsKey(item) && !DestroyInterceptor.IsParked(item) &&
                    Matches(item, types) && item.GetComponents<Component>().Length == types.Length) return item;
            }
        }
        GameObject go = null;
        if (templates.TryGetValue(BaseName(name), out var candidates)) {
            foreach (var candidate in candidates) {
                if (candidate == null || !Matches(candidate, types)) continue;
                go = Object.Instantiate(candidate, parent, false);
                break;
            }
        }
        if (go == null) {
            // Lazily created hosts (for example ObjectPool) have no prefab.
            // Missing authored clones need their native setup and assets.
            foreach (var type in types) {
                if (typeof(Level).IsAssignableFrom(type) ||
                    (name.Contains("(Clone)") && type.Assembly == typeof(Level).Assembly))
                    throw new IOException("Missing prefab for " + name + " (" + type.Name + ")");
            }
            go = types[0] == typeof(RectTransform) ? new GameObject(name, typeof(RectTransform)) : new GameObject(name);
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            // Native dependencies (in particular concrete collider types) have
            // to exist before adding scripts with RequireComponent attributes.
            foreach (var type in types) {
                if (!typeof(Transform).IsAssignableFrom(type) && !typeof(MonoBehaviour).IsAssignableFrom(type))
                    go.AddComponent(type);
            }
        }
        created.Add(go);
        go.name = name;
        return go;
    }

    internal void Rollback() {
        foreach (var go in created) if (go != null) Object.Destroy(go);
    }

    internal int Read(BinaryReader r, Snapshot snapshot, PortableSchema schema) {
        var activeScene = SceneManager.GetActiveScene();
        var roots = new List<GameObject>(activeScene.GetRootGameObjects());
        roots.AddRange(DestroyInterceptor.GetAliveDontDestroyRoots());
        foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>()) {
            if (go == null) continue;
            bool isLive = go.scene.IsValid();
            if (isLive && go.scene != activeScene) {
                // Script Engine can start after DontDestroyOnLoad ran. Look up
                // existing persistent roots for binding without enrolling every
                // process-wide service in capture or cleanup.
                if (go.transform.parent == null && go.scene.name == "DontDestroyOnLoad" &&
                    !roots.Contains(go) && !FieldDumper.IsModObject(go)) roots.Add(go);
                continue;
            }
            var table = isLive ? live : templates;
            string key = isLive ? go.name : BaseName(go.name);
            if (!table.TryGetValue(key, out var list)) table[key] = list = new List<GameObject>();
            list.Add(go);
        }
        int count = r.ReadInt32();
        for (int i = 0; i < count; i++) {
            int p = r.ReadInt32();
            Transform parent = p < 0 ? null : ((GameObject)objects[p]).transform;
            string name = r.ReadString();
            var types = new Type[r.ReadInt32()];
            for (int j = 0; j < types.Length; j++) types[j] = schema.TypeAt(r.ReadInt32());
            GameObject go = null;
            int length = parent == null ? roots.Count : parent.childCount;
            for (int j = 0; j < length; j++) {
                var candidate = parent == null ? roots[j] : parent.GetChild(j).gameObject;
                if (candidate != null && !ids.ContainsKey(candidate) && candidate.name == name &&
                    !DestroyInterceptor.IsParked(candidate) && Matches(candidate, types)) {
                    go = candidate;
                    break;
                }
            }
            if (go == null && Array.IndexOf(types, typeof(SceneLoader)) >= 0)
                throw new IOException("Cannot bind the running scene loader");
            if (go == null) go = Recreate(name, types, parent);
            Add(go);
            snapshot.Identity.Add(go);
            foreach (var type in types) {
                Component match = null;
                foreach (var component in go.GetComponents(type)) {
                    if (component != null && component.GetType() == type && !ids.ContainsKey(component)) {
                        match = component;
                        break;
                    }
                }
                if (match == null) {
                    match = go.AddComponent(type);
                    if (match == null) throw new IOException("Missing component " + name + "/" + type);
                }
                Add(match);
                snapshot.Identity.Add(match);
            }
        }
        return count;
    }

    private static string AssetKey(Object obj) {
        var go = obj as GameObject;
        if (obj is Component c) go = c.gameObject;
        if (go == null) return obj.name;
        string path = go.name;
        for (var t = go.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
        return (go.scene.IsValid() ? "scene/" : "prefab/") + path;
    }

    private List<Object> Find(Type type, string key) {
        if (!assets.TryGetValue(type, out var index)) {
            assets[type] = index = new Dictionary<string, List<Object>>();
            foreach (var obj in Resources.FindObjectsOfTypeAll(type)) {
                if (obj == null || obj.GetType() != type) continue;
                string path = AssetKey(obj);
                if (!index.TryGetValue(path, out var values)) index[path] = values = new List<Object>();
                values.Add(obj);
            }
        }
        return index.TryGetValue(key, out var result) ? result : null;
    }

    internal void WriteReference(BinaryWriter w, Object obj) {
        if (ids.TryGetValue(obj, out int id)) {
            w.Write(id);
            return;
        }
        w.Write(-1);
        string key = AssetKey(obj);
        w.Write(key);
        w.Write(Find(obj.GetType(), key)?.IndexOf(obj) ?? 0);
    }

    internal Object ReadReference(BinaryReader r, Type type) {
        int id = r.ReadInt32();
        if (id >= 0) return objects[id];
        string key = r.ReadString();
        int index = r.ReadInt32();
        var values = Find(type, key);
        if (values == null) return null;
        return values[index >= 0 && index < values.Count ? index : 0];
    }
}
