using System;
using System.Collections.Generic;
using BepInEx.CupheadPracticeMod.Config;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BepInEx.CupheadPracticeMod.Components;

public class HitboxRendererController : PluginComponent {
    private bool show;
    private bool hidePlatforms;
    private bool obscureScreen;
    private bool showInfo;
    private readonly ReceiverTags tags = new();
    private Collider2D[] results = new Collider2D[128];
    private readonly ContactFilter2D filter = new ContactFilter2D().NoFilter();
    private readonly Dictionary<Collider2D, HitboxRenderer> visible = new();
    private readonly List<Collider2D> expired = new();
    private HitboxMesh outlines;
    private LevelCoin[] coins;
    private bool pendingRender;
    private bool overlayVisible;

    private void Awake() {
        Settings.OnKeyUpdate += OnKeys;
        SceneManager.activeSceneChanged += OnSceneChanged;
    }

    private void OnEnable() => Canvas.willRenderCanvases += BeforeRender;

    private void OnDisable() {
        Canvas.willRenderCanvases -= BeforeRender;
        HideOverlay();
    }

    private void HideOverlay() {
        pendingRender = false;
        overlayVisible = false;
        tags.Hide();
        visible.Clear();
        outlines?.Hide();
    }

    private void OnDestroy() {
        Settings.OnKeyUpdate -= OnKeys;
        SceneManager.activeSceneChanged -= OnSceneChanged;
        outlines?.Dispose();
    }

    private void OnSceneChanged(Scene previous, Scene next) {
        HideOverlay();
        coins = null;
        tags.Reset();
        HitboxHealth.Reset();
    }

    private void OnKeys() {
        if (Settings.Hitboxes.IsDownEx()) show = !show;
        if (Settings.PlatformHitboxes.IsDownEx()) hidePlatforms = !hidePlatforms;
        if (Settings.HighlightingHitboxes.IsDownEx()) obscureScreen = !obscureScreen;
        if (Settings.HitboxInfo.IsDownEx()) showInfo = !showInfo;
    }

    // Ignore early canvas refreshes (e.g. F7 search scrolling) during Update.
    private void LateUpdate() {
        pendingRender = show;
        if (!show && overlayVisible) HideOverlay();
    }

    // Newly spawned objects can disable their colliders in Start after LateUpdate.
    // Sample once after initialization, while both UI tags and world meshes can
    // still reach this frame. Camera.onPreCull is too late for the overlay canvas.
    private void BeforeRender() {
        if (!pendingRender) return;
        pendingRender = false;
        bool map = Map.Current != null;
        AbstractCupheadGameCamera view = map ? (AbstractCupheadGameCamera)CupheadMapCamera.Current : CupheadLevelCamera.Current;
        if (view == null) view = CupheadShopCamera.Current;
        if (view == null) view = CupheadCutsceneCamera.Current;
        if (view == null || view.camera == null || !view.camera.isActiveAndEnabled) {
            HideOverlay();
            return;
        }
        overlayVisible = true;
        DrawOverlay(view, map);
    }

    private void DrawOverlay(AbstractCupheadGameCamera view, bool map) {
        tags.ClearFrame();
        // Query live shapes, including triggers. This also sees pooled objects and
        // children activated after Awake, without adding anything to game objects.
        if (!PlayerView.TryGet(view.camera, out var center, out float scale)) center = view.transform.position;
        // A square covers camera rotation and a margin for fast-moving objects.
        Vector2 extent = Vector2.one * (view.camera.orthographicSize * 2.25f / scale);
        int count;
        while ((count = Physics2D.OverlapArea(center - extent, center + extent, filter, results)) == results.Length) {
            Array.Resize(ref results, results.Length * 2);
        }

        outlines ??= new HitboxMesh(transform);
        outlines.Begin(map, center, extent, obscureScreen && (map || Level.Current != null));
        // The loader stays active until its fade or iris has fully opened.
        bool details = showInfo && !SceneLoader.CurrentlyLoading;
        int frame = Time.frameCount;
        for (int i = 0; i < count; i++) {
            Collider2D collider = results[i];
            results[i] = null;
            if (collider == null || !collider.isActiveAndEnabled) continue;
            if (!visible.TryGetValue(collider, out var item)) {
                item = new HitboxRenderer(collider);
                visible.Add(collider, item);
            }
            item.LastSeen = frame;
            if (hidePlatforms && item.IsPlatform) continue;
            Color color = item.ColorForFrame(out var receiver);
            outlines.Draw(collider, color, details ? item.Traits : HitboxTraits.None);
            if (details && receiver != null)
                tags.Add(view.camera, collider, receiver.GetInstanceID(), item, center, scale);
        }
        // Level coins are placed with the scene and have no pickup collider.
        // Keep the references through collection so savestates can revive them.
        if (!map && Level.Current != null && !SceneLoader.CurrentlyLoading) {
            coins ??= FindObjectsOfType<LevelCoin>();
            foreach (var coin in coins) {
                if (coin != null && !coin._collected && coin.gameObject.activeInHierarchy && HitboxDamage.GameplayEnabled(coin))
                    outlines.DrawCoin(coin.transform.position, details);
            }
            // Draw last so the pickup boundary never covers the player's center.
            DrawPlayerCenter(PlayerId.PlayerOne);
            DrawPlayerCenter(PlayerId.PlayerTwo);
        }
        outlines.End();
        tags.Draw(transform);

        // Avoid keeping destroyed projectiles, old scenes or pooled color state.
        foreach (var pair in visible) {
            if (pair.Value.LastSeen != frame) expired.Add(pair.Key);
        }
        foreach (var key in expired) visible.Remove(key);
        expired.Clear();
    }

    private void DrawPlayerCenter(PlayerId id) {
        var player = PlayerManager.GetPlayer(id);
        if (player != null && player.collider != null && player.collider.isActiveAndEnabled)
            outlines.DrawPlayerCenter(player.center);
    }
}
