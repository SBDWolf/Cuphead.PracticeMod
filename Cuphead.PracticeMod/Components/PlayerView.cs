using System;
using System.Collections.Generic;
using BepInEx.CupheadPracticeMod.Menu;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BepInEx.CupheadPracticeMod.Components;

// Render a second view without a second cull. In particular, even a camera that
// only writes to a texture can change Renderer.isVisible and thus enemy physics.
// DrawMesh submits geometry, never the game's Renderer or its visibility callbacks.
internal sealed class PlayerView : IDisposable {
    // Rumor's ceiling is 140 world units past the top of the normal view.
    // Leave room for shake and use a smaller return distance to avoid flicker.
    private const float FollowDistance = 180f;
    private const float ReturnDistance = 140f;
    private static PlayerView active;
    private readonly CommandBuffer commands = new() { name = "Independent Player Camera" };
    private readonly MaterialPropertyBlock properties = new();
    private readonly Dictionary<Sprite, Mesh> meshes = new();
    private readonly List<LayerItem> items = new();
    private readonly List<GameObject> roots = new();
    private readonly List<Renderer> renderers = new();
    private readonly List<Image> hudImages = new();
    private readonly List<Mesh> hudMeshes = new();
    private readonly VertexHelper vertices = new();
    private readonly Action<Image, VertexHelper> populateImage = (Action<Image, VertexHelper>)Delegate.CreateDelegate(
        typeof(Action<Image, VertexHelper>), HarmonyLib.AccessTools.Method(typeof(Image), "OnPopulateMesh", new[] { typeof(VertexHelper) }));
    private readonly int playerLayer = SortingLayer.NameToID("Player");
    private readonly Material border = new(Shader.Find("Sprites/Default")) { color = MenuTheme.OriginalCameraBounds };
    private readonly Mesh quad = new();
    private Camera attached;
    private float zoom = 1f;
    internal float Zoom { get => zoom; set => zoom = Mathf.Clamp(value, 0.1f, 10f); }

    internal PlayerView() {
        quad.vertices = new[] { new Vector3(-.5f,-.5f), new Vector3(-.5f,.5f), new Vector3(.5f,.5f), new Vector3(.5f,-.5f) };
        quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        active = this;
        Camera.onPreCull += BeforeCull;
    }

    internal void Reset() {
        Detach();
        commands.Clear();
        items.Clear();
        roots.Clear();
        renderers.Clear();
        hudImages.Clear();
        foreach (var mesh in hudMeshes) Object.Destroy(mesh);
        hudMeshes.Clear();
        foreach (var mesh in meshes.Values) Object.Destroy(mesh);
        meshes.Clear();
        zoom = 1f;
    }

    public void Dispose() {
        Camera.onPreCull -= BeforeCull;
        if (active == this) active = null;
        Reset();
        commands.Release();
        vertices.Dispose();
        Object.Destroy(quad);
        Object.Destroy(border);
    }

    private void Detach() {
        if (attached != null) attached.RemoveCommandBuffer(CameraEvent.BeforeImageEffects, commands);
        attached = null;
    }

    internal static bool TryGet(Camera camera, out Vector2 center, out float scale) {
        center = default;
        scale = 1f;
        if (active == null || CupheadLevelCamera.Current == null || CupheadLevelCamera.Current.camera != camera ||
            SceneLoader.CurrentlyLoading || Level.Current == null || Level.Current.Ending) return false;
        var player = PlayerManager.GetPlayer(PlayerId.PlayerOne);
        if (player == null || player.IsDead) player = PlayerManager.GetPlayer(PlayerId.PlayerTwo);
        if (player == null || player.IsDead || player.collider == null || !player.gameObject.activeInHierarchy) return false;
        // CameraCenter has side effects (platforming look-ahead). center does not.
        Vector3 target = player.center;
        Vector3 relative = target - camera.transform.position;
        float beyondX = Mathf.Abs(Vector3.Dot(relative, camera.transform.right)) - camera.orthographicSize * camera.aspect;
        float beyondY = Mathf.Abs(Vector3.Dot(relative, camera.transform.up)) - camera.orthographicSize;
        float threshold = active.attached == camera ? ReturnDistance : FollowDistance;
        if (Mathf.Max(beyondX, beyondY) <= threshold) return false;
        center = target;
        scale = active.zoom;
        return true;
    }

    private static Matrix4x4 Remap(Camera camera, Vector2 center, float scale) {
        Vector2 offset = (Vector2)camera.transform.position - center * scale;
        return Matrix4x4.TRS(offset, Quaternion.identity, new Vector3(scale, scale, 1f));
    }

    internal static Vector3 ScreenPoint(Camera camera, Vector3 world, Vector2 center, float scale) {
        if (active != null) {
            Vector2 point = (Vector2)camera.transform.position + ((Vector2)world - center) * scale;
            world.x = point.x;
            world.y = point.y;
        }
        return camera.WorldToScreenPoint(world);
    }

    private struct LayerItem : IComparable<LayerItem> {
        internal Renderer Renderer;
        internal int Layer, Order, Id;
        internal float Depth;

        public int CompareTo(LayerItem other) {
            int result = Layer.CompareTo(other.Layer);
            if (result == 0) result = Order.CompareTo(other.Order);
            if (result == 0) result = other.Depth.CompareTo(Depth);
            return result == 0 ? Id.CompareTo(other.Id) : result;
        }
    }

    private void BeforeCull(Camera camera) {
        if (camera != attached && (CupheadLevelCamera.Current == null || camera != CupheadLevelCamera.Current.camera)) return;
        if (!TryGet(camera, out var center, out float scale)) {
            if (attached != null) {
                Detach();
                commands.Clear();
            }
            return;
        }
        commands.Clear();
        var remap = Remap(camera, center, scale);
        float halfHeight = camera.orthographicSize / scale;
        Vector3 right = camera.transform.right * (halfHeight * camera.aspect);
        Vector3 up = camera.transform.up * halfHeight;
        Vector2 extent = new(Mathf.Abs(right.x) + Mathf.Abs(up.x), Mathf.Abs(right.y) + Mathf.Abs(up.y));
        items.Clear();
        // Include newly spawned and reactivated pool entries without tracking game
        // lifecycle events. Reuse the lists rather than allocating a scene array per frame.
        SceneManager.GetActiveScene().GetRootGameObjects(roots);
        var forward = camera.transform.forward;
        int mask = camera.cullingMask;
        foreach (var root in roots) Collect(root, center, extent, forward, mask, false);
        Collect(Plugin.Instance.gameObject, center, extent, forward, mask, true);
        items.Sort();
        commands.ClearRenderTarget(true, true, camera.backgroundColor);
        foreach (var item in items) Draw(item.Renderer, remap);
        DrawBounds(camera, remap, scale);
        DrawHud(camera);
        if (attached != camera) {
            Detach();
            camera.AddCommandBuffer(CameraEvent.BeforeImageEffects, commands);
            attached = camera;
        }
    }

    private void Collect(GameObject root, Vector2 center, Vector2 extent, Vector3 forward, int mask, bool overlay) {
        if (!root.activeInHierarchy) return;
        root.GetComponentsInChildren(false, renderers);
        foreach (var renderer in renderers) {
            if (!(renderer is SpriteRenderer || renderer is MeshRenderer) || !renderer.enabled ||
                (mask & (1 << renderer.gameObject.layer)) == 0) continue;
            Bounds bounds = renderer.bounds;
            Vector2 distance = (Vector2)bounds.center - center;
            if (Mathf.Abs(distance.x) > extent.x + bounds.extents.x ||
                Mathf.Abs(distance.y) > extent.y + bounds.extents.y) continue;
            // Foreground parallax can cover the entire route outside the intended
            // viewport. Keep the player readable there, just under the hitboxes.
            int layer = renderer.sortingLayerID;
            int priority = overlay ? int.MaxValue :
                layer == playerLayer ? int.MaxValue - 1 : SortingLayer.GetLayerValueFromID(layer);
            items.Add(new LayerItem {
                Renderer = renderer, Layer = priority,
                Order = renderer.sortingOrder, Id = renderer.GetInstanceID(), Depth = Vector3.Dot(bounds.center, forward)
            });
        }
    }

    // LevelHUD is drawn by the level camera, unlike the pause/menu UI. Rebuild
    // its image geometry at the original screen coordinates without reparenting
    // or changing its camera, canvas settings, animation state or materials.
    private void DrawHud(Camera camera) {
        var canvas = LevelHUD.Current != null ? LevelHUD.Current.Canvas : null;
        if (canvas == null || !canvas.isActiveAndEnabled || canvas.worldCamera != camera) return;
        canvas.GetComponentsInChildren(false, hudImages);
        int used = 0;
        foreach (var image in hudImages) {
            if (!image.enabled || image.overrideSprite == null || image.canvasRenderer.cull || image.depth < 0 || image.color.a <= 0f ||
                image.canvasRenderer.GetAlpha() <= 0f) continue;
            var mask = image.GetComponent<Mask>();
            if (mask != null && mask.isActiveAndEnabled && !mask.showMaskGraphic) continue;
            if (used == hudMeshes.Count) {
                var mesh = new Mesh();
                mesh.MarkDynamic();
                hudMeshes.Add(mesh);
            }
            vertices.Clear();
            populateImage(image, vertices);
            if (vertices.currentVertCount == 0) continue;
            var geometry = hudMeshes[used++];
            vertices.FillMesh(geometry);
            properties.Clear();
            properties.SetTexture("_MainTex", image.mainTexture);
            properties.SetColor("_Color", image.canvasRenderer.GetColor());
            commands.DrawMesh(geometry, image.transform.localToWorldMatrix, image.material, 0, -1, properties);
        }
    }

    private void Draw(Renderer renderer, Matrix4x4 remap) {
        var material = renderer.sharedMaterial;
        if (material == null) return;
        Matrix4x4 matrix = remap * renderer.transform.localToWorldMatrix;
        renderer.GetPropertyBlock(properties);
        Mesh mesh;
        if (renderer is SpriteRenderer sr) {
            Sprite sprite = sr.sprite;
            if (sprite == null || sprite.texture == null) return;
            if (!meshes.TryGetValue(sprite, out mesh)) {
                Vector2[] points = sprite.vertices;
                var vertices = new Vector3[points.Length];
                for (int i = 0; i < points.Length; i++) vertices[i] = points[i];
                mesh = new Mesh { vertices = vertices, uv = sprite.uv, triangles = Array.ConvertAll(sprite.triangles, x => (int)x) };
                mesh.UploadMeshData(true);
                meshes.Add(sprite, mesh);
            }
            if (sr.flipX || sr.flipY) matrix *= Matrix4x4.Scale(new Vector3(sr.flipX ? -1 : 1, sr.flipY ? -1 : 1, 1));
            properties.SetTexture("_MainTex", sprite.texture);
            properties.SetColor("_Color", sr.color);
        } else {
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return;
            mesh = filter.sharedMesh;
        }
        commands.DrawMesh(mesh, matrix, material, 0, -1, properties);
    }

    private void DrawBounds(Camera camera, Matrix4x4 remap, float scale) {
        float width = Mathf.Max(1f, MenuTheme.OriginalCameraLineWidth * camera.pixelHeight / 1080f)
            * 2f * camera.orthographicSize / (scale * Mathf.Max(1, camera.pixelHeight));
        float y = camera.orthographicSize, x = y * camera.aspect;
        var matrix = remap * camera.transform.localToWorldMatrix;
        for (int side = -1; side <= 1; side += 2) {
            commands.DrawMesh(quad, matrix * Matrix4x4.TRS(new Vector3(side * (x - width / 2f), 0),
                Quaternion.identity, new Vector3(width, y * 2, 1)), border);
            commands.DrawMesh(quad, matrix * Matrix4x4.TRS(new Vector3(0, side * (y - width / 2f)),
                Quaternion.identity, new Vector3(x * 2, width, 1)), border);
        }
    }
}
