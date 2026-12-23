using System;
using System.Collections.Generic;
using BepInEx.CupheadPracticeMod.Config;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Components;

public class HitboxRendererController : PluginComponent {
    private bool show = true;
    private bool hidePlatforms;
    private bool obscureScreen;
    private Collider2D[] results = new Collider2D[128];
    private readonly ContactFilter2D filter = new ContactFilter2D().NoFilter();
    private readonly Dictionary<Collider2D, HitboxRenderer> visible = new();
    private readonly List<Collider2D> expired = new();
    private HitboxMesh outlines;

    private void Awake() {
        Settings.OnKeyUpdate += OnKeys;
    }

    private void OnDestroy() {
        Settings.OnKeyUpdate -= OnKeys;
        outlines?.Dispose();
    }

    private void OnKeys() {
        if (Settings.Hitboxes.IsDownEx()) show = !show;
        if (Settings.PlatformHitboxes.IsDownEx()) hidePlatforms = !hidePlatforms;
        if (Settings.HighlightingHitboxes.IsDownEx()) obscureScreen = !obscureScreen;
    }

    private void LateUpdate() {
        bool map = Map.Current != null;
        AbstractCupheadGameCamera view = map ? (AbstractCupheadGameCamera)CupheadMapCamera.Current : CupheadLevelCamera.Current;
        if (view == null) view = CupheadShopCamera.Current;
        if (view == null) view = CupheadCutsceneCamera.Current;
        if (!show || view == null) {
            if (visible.Count > 0) visible.Clear();
            outlines?.Hide();
            return;
        }

        // Query live shapes, including triggers. This also sees pooled objects and
        // children activated after Awake, without adding anything to game objects.
        Vector2 center = view.transform.position;
        // A square covers camera rotation and a margin for fast-moving objects.
        Vector2 extent = Vector2.one * (view.camera.orthographicSize * 2.25f);
        int count;
        while ((count = Physics2D.OverlapArea(center - extent, center + extent, filter, results)) == results.Length) {
            Array.Resize(ref results, results.Length * 2);
        }

        outlines ??= new HitboxMesh(transform);
        outlines.Begin(map, center, extent, obscureScreen && (map || Level.Current != null));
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
            if (!hidePlatforms || !item.IsPlatform) outlines.Draw(collider, item.ColorForFrame());
        }
        outlines.End();

        // Avoid keeping destroyed projectiles, old scenes or pooled color state.
        foreach (var pair in visible) {
            if (pair.Value.LastSeen != frame) expired.Add(pair.Key);
        }
        foreach (var key in expired) visible.Remove(key);
        expired.Clear();
    }
}
