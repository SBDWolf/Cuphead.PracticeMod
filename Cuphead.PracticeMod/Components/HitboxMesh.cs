using System;
using System.Collections.Generic;
using UnityEngine;
using Colors = BepInEx.CupheadPracticeMod.Menu.MenuTheme.HitboxColors;
using Object = UnityEngine.Object;

namespace BepInEx.CupheadPracticeMod.Components;

// All colliders share a material and reusable vertex buffers. Keep the mesh on
// the plugin, outside the level hierarchy and the savestate object graph.
internal sealed class HitboxMesh : IDisposable {
    private readonly Transform parent;
    private readonly Material material;
    private readonly List<MeshFilter> batches = new();
    private readonly List<Vector3> vertices = new();
    private readonly List<Color32> colors = new();
    private readonly List<int> indices = new();
    private int used;
    private int sortingLayer;
    private float halfWidth;
    private Vector2[] path = new Vector2[64];
    private Vector2[] compositePath = new Vector2[64];
    private static readonly Vector2[] UnitCircle = MakeCircle();

    internal HitboxMesh(Transform parent) {
        this.parent = parent;
        material = new Material(Shader.Find("Sprites/Default")) { renderQueue = 5000 };
    }

    private static Vector2[] MakeCircle() {
        var points = new Vector2[32];
        for (int i = 0; i < points.Length; i++) {
            float angle = 2f * Mathf.PI * i / points.Length;
            points[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }
        return points;
    }

    internal void Begin(bool map, Vector2 center, Vector2 extent, bool obscure) {
        used = 0;
        badges.Clear();
        symbolScale = Menu.MenuTheme.HitboxSymbolScale * (map ? 0.01f : 1f);
        halfWidth = map ? 0.025f : 2.5f;
#if v1_0 || v1_1
        sortingLayer = SortingLayer.NameToID("Top");
#else
        sortingLayer = SortingLayer.NameToID(map ? "ForegroundEffects" : "Top");
#endif
        if (obscure) {
            Color32 black = Colors.Dimmer;
            Pair(center - extent, center + new Vector2(-extent.x, extent.y), black);
            Pair(center + new Vector2(extent.x, -extent.y), center + extent, black);
            Connect(0, 2);
        }
    }

    internal void DrawPlayerCenter(Vector2 center) {
        // Keep the dot visible over bright player sprites.
        const float radius = Menu.MenuTheme.PlayerCenterRadius;
        const float rim = Menu.MenuTheme.PlayerCenterBorder;
        DrawCircle(center, radius, Colors.SymbolBackground, rim);
        DrawCircle(center, radius * 0.5f, Colors.Player, radius * 0.5f);
    }

    // LevelCoin.Update compares each player's center to a fixed world-space radius.
    internal void DrawCoin(Vector2 center, bool details) {
        DrawCircle(center, 100f, Colors.Coin, halfWidth);
        if (details) badges.Add(new Badge { Position = marker, Traits = HitboxTraits.Coin });
    }

    internal void Draw(Collider2D collider, Color32 color, HitboxTraits traits) {
        if (color.a == 0) return;
        marker = new Vector2(0f, float.PositiveInfinity);
        mark = traits != HitboxTraits.None;
        Matrix4x4 matrix = collider.transform.localToWorldMatrix;
        Vector2 offset = collider.offset;
        if (collider is BoxCollider2D box) {
            Vector2 half = box.size * 0.5f;
            path[0] = matrix.MultiplyPoint3x4(offset - half);
            path[1] = matrix.MultiplyPoint3x4(offset + new Vector2(half.x, -half.y));
            path[2] = matrix.MultiplyPoint3x4(offset + half);
            path[3] = matrix.MultiplyPoint3x4(offset + new Vector2(-half.x, half.y));
            Stroke(4, true, color);
        } else if (collider is CircleCollider2D circle) {
            // Unity scales a physics circle uniformly, even on stretched sprites.
            Vector3 scale = collider.transform.lossyScale;
            float radius = circle.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y));
            DrawCircle(matrix.MultiplyPoint3x4(offset), radius, color, halfWidth);
        } else if (collider is CapsuleCollider2D capsule) {
            bool vertical = capsule.direction == CapsuleDirection2D.Vertical;
            Vector2 half = capsule.size * 0.5f;
            float radius = vertical ? half.x : half.y;
            float length = Mathf.Max(0f, (vertical ? half.y : half.x) - radius);
            int steps = UnitCircle.Length / 2;
            for (int i = 0; i <= steps; i++) {
                Vector2 p = UnitCircle[i] * radius + Vector2.up * length;
                if (!vertical) p = new Vector2(p.y, -p.x);
                path[i] = matrix.MultiplyPoint3x4(offset + p);
                path[i + steps + 1] = matrix.MultiplyPoint3x4(offset - p);
            }
            Stroke(2 * (steps + 1), true, color);
        } else if (collider is PolygonCollider2D polygon) {
            for (int i = 0; i < polygon.pathCount; i++) {
                Vector2[] points = polygon.GetPath(i);
                DrawPath(matrix, offset, points, points.Length, true, color);
            }
        } else if (collider is EdgeCollider2D edge) {
            Vector2[] points = edge.points;
            DrawPath(matrix, offset, points, points.Length, false, color);
        } else if (collider is CompositeCollider2D composite) {
            for (int i = 0; i < composite.pathCount; i++) {
                int count = composite.GetPathPointCount(i);
                if (compositePath.Length < count) Array.Resize(ref compositePath, count);
                count = composite.GetPath(i, compositePath);
                DrawPath(matrix, offset, compositePath, count, true, color);
            }
        }
        if (mark && !float.IsInfinity(marker.y)) badges.Add(new Badge { Position = marker, Traits = traits });
    }

    private struct Badge {
        internal Vector2 Position;
        internal HitboxTraits Traits;
    }

    private readonly List<Badge> badges = new();

    // Keep the symbols on the actual outline, opposite the optional receiver ID.
    // One small monochrome key per collider, independent of hue and background.
    private bool mark;
    private float symbolScale;
    private Vector2 marker;

    private void DrawTraits(HitboxTraits traits) {
        if (vertices.Count + 32 > 65532) Flush();
        if (traits == HitboxTraits.Coin) {
            Bar(0, 0, 7, 7, Colors.SymbolBackground);
            DrawCircle(marker, 4f * symbolScale, Colors.Symbol, 1.2f * symbolScale);
            return;
        }
        bool parry = (traits & HitboxTraits.Parry) != 0;
        bool contact = (traits & HitboxTraits.Contact) != 0;
        bool receiver = (traits & HitboxTraits.Receiver) != 0;
        bool meter = (traits & HitboxTraits.MeterOnly) != 0;
        bool solid = (traits & HitboxTraits.BlocksShots) != 0;
        int count = (parry ? 1 : 0) + (contact ? 1 : 0) + (receiver || meter ? 1 : 0);
        float x = -(count - 1) * 6f;
        const float y = 0f;
        Bar(0, y, count * 6f + 1f, 7f, Colors.SymbolBackground);
        if (parry) {
            SymbolPair(new Vector2(x - 5, y), new Vector2(x, y + 5), Colors.Symbol);
            SymbolPair(new Vector2(x, y - 5), new Vector2(x + 5, y), Colors.Symbol);
            Connect(vertices.Count - 4, vertices.Count - 2);
            x += 12;
        }
        if (receiver || meter) {
            if (receiver) {
                Bar(x, y, 5, 1.25f, Colors.Symbol);
                Bar(x, y, 1.25f, 5, Colors.Symbol);
            } else {
                Bar(x, y - 2.5f, 5, 1.25f, Colors.Symbol);
                Bar(x, y + 2.5f, 5, 1.25f, Colors.Symbol);
            }
            x += 12;
        }
        if (contact) {
            float bottom = solid ? y - 1 : y - 5;
            Vector2 tip = new Vector2(x, y + 5);
            SymbolPair(new Vector2(x - 5, bottom), tip, Colors.Symbol);
            SymbolPair(new Vector2(x + 5, bottom), tip, Colors.Symbol);
            Connect(vertices.Count - 4, vertices.Count - 2);
            if (solid) Bar(x, y - 4, 5, 1.25f, Colors.Symbol);
        }
    }

    private void Bar(float x, float y, float w, float h, Color32 color) {
        SymbolPair(new Vector2(x - w, y - h), new Vector2(x - w, y + h), color);
        SymbolPair(new Vector2(x + w, y - h), new Vector2(x + w, y + h), color);
        Connect(vertices.Count - 4, vertices.Count - 2);
    }

    private void SymbolPair(Vector2 a, Vector2 b, Color32 color) {
        Pair(marker + a * symbolScale, marker + b * symbolScale, color);
    }

    // Projectiles account for most outlines. Their normals are known in advance.
    private void DrawCircle(Vector2 center, float radius, Color32 color, float halfWidth) {
        if (radius <= 0f) return;
        marker = center - Vector2.up * radius;
        if (vertices.Count + UnitCircle.Length * 2 > 65532) Flush();
        int first = vertices.Count;
        float inner = Mathf.Max(0f, radius - halfWidth);
        foreach (Vector2 axis in UnitCircle) {
            Pair(center + axis * inner, center + axis * (radius + halfWidth), color);
            if (vertices.Count > first + 2) Connect(vertices.Count - 4, vertices.Count - 2);
        }
        Connect(vertices.Count - 2, first);
    }

    private void DrawPath(Matrix4x4 matrix, Vector2 offset, Vector2[] points, int count, bool closed, Color32 color) {
        if (path.Length < count) Array.Resize(ref path, count);
        for (int i = 0; i < count; i++) path[i] = matrix.MultiplyPoint3x4(offset + points[i]);
        Stroke(count, closed, color);
    }

    private static Vector2 Normal(Vector2 segment) {
        return new Vector2(-segment.y, segment.x).normalized;
    }

    // Join adjacent segments with a bounded miter so acute corners cannot
    // produce long spikes. Width stays constant even on mirrored/scaled actors.
    private void Stroke(int count, bool closed, Color32 color) {
        if (count < 2) return;
        if (path[count - 1] == path[0]) { count--; closed = true; }
        if (count < 2) return;
        Vector2 previous = Normal(closed ? path[0] - path[count - 1] : path[1] - path[0]);
        for (int i = 0; i <= (closed ? count : count - 1); i++) {
            int index = i % count;
            Vector2 p = path[index];
            if (mark && p.y < marker.y) {
                Vector2 end = path[(index + 1) % count];
                marker = (closed || index + 1 < count) && Mathf.Approximately(p.y, end.y) ? (p + end) * 0.5f : p;
            }
            Vector2 next = !closed && i == count - 1 ? previous : Normal(path[(index + 1) % count] - p);
            Vector2 miter = (previous + next).normalized;
            Vector2 delta = miter * (halfWidth / Mathf.Max(0.5f, Vector2.Dot(miter, next)));
            // Unity 5.6 uses 16-bit mesh indices. Carry the last pair across batches.
            if (vertices.Count >= 65532) {
                Vector3 a = vertices[vertices.Count - 2], b = vertices[vertices.Count - 1];
                Flush();
                if (i > 0) Pair(a, b, color);
            }
            Pair(p - delta, p + delta, color);
            if (i > 0) Connect(vertices.Count - 4, vertices.Count - 2);
            previous = next;
        }
    }

    private void Pair(Vector2 a, Vector2 b, Color32 color) {
        vertices.Add(a);
        vertices.Add(b);
        colors.Add(color);
        colors.Add(color);
    }

    private void Connect(int a, int b) {
        indices.Add(a);
        indices.Add(a + 1);
        indices.Add(b);
        indices.Add(b);
        indices.Add(a + 1);
        indices.Add(b + 1);
    }

    private void Flush() {
        if (vertices.Count == 0) return;
        if (used == batches.Count) {
            var obj = new GameObject("Practice hitboxes");
            obj.transform.SetParent(parent, false);
            var filter = obj.AddComponent<MeshFilter>();
            filter.sharedMesh = new Mesh();
            filter.sharedMesh.MarkDynamic();
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = 20000 + used;
            batches.Add(filter);
        }
        var batch = batches[used++];
        if (!batch.gameObject.activeSelf) batch.gameObject.SetActive(true);
        batch.GetComponent<MeshRenderer>().sortingLayerID = sortingLayer;
        Mesh mesh = batch.sharedMesh;
        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetTriangles(indices, 0);
        vertices.Clear();
        colors.Clear();
        indices.Clear();
    }

    internal void End() {
        // A later collider (e.g. a platform crossing a flame) can obscure a symbol.
        foreach (var badge in badges) {
            marker = badge.Position;
            DrawTraits(badge.Traits);
        }
        Flush();
        for (int i = used; i < batches.Count; i++) batches[i].gameObject.SetActive(false);
    }

    internal void Hide() {
        while (used > 0) batches[--used].gameObject.SetActive(false);
    }

    public void Dispose() {
        foreach (var batch in batches) {
            if (batch == null) continue;
            Object.Destroy(batch.sharedMesh);
            Object.Destroy(batch.gameObject);
        }
        Object.Destroy(material);
    }
}
