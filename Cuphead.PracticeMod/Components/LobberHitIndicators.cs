using System.Collections.Generic;
using BepInEx.CupheadPracticeMod.Config;
using BepInEx.CupheadPracticeMod.Menu;
using BepInEx.CupheadPracticeMod.Savestate;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace BepInEx.CupheadPracticeMod.Components;

[HarmonyPatch]
internal sealed class LobberHitIndicators : PluginComponent {
    private const float Duration = 0.7f;

    private sealed class Hit {
        internal int Projectile, Receiver, Tick, Count;
        internal Vector3 Position;
        internal float Age;
        internal string Text;
        internal float Offset;
    }

    private static readonly List<Hit> hits = new();
    private static bool show;
    private static int tick;
    private readonly List<Text> labels = new();
    private Canvas canvas;
    private int displayed;

    private void OnEnable() {
        Settings.OnKeyUpdate += OnKeys;
        SceneManager.activeSceneChanged += OnSceneChanged;
        SavestateManager.Restored += Clear;
    }

    private void OnDisable() {
        Settings.OnKeyUpdate -= OnKeys;
        SceneManager.activeSceneChanged -= OnSceneChanged;
        SavestateManager.Restored -= Clear;
        Clear();
    }

    private void OnSceneChanged(Scene previous, Scene next) => Clear();

    private static void OnKeys() {
        if (Settings.ToggleLobberMultiplier.IsDownEx()) show = !show;
    }

    private void Clear() {
        hits.Clear();
        while (displayed > 0) labels[--displayed].gameObject.SetActive(false);
    }

    // Physics can step more than once between rendered frames.
    private void FixedUpdate() => tick++;

    // checkCollision forwards only the GameObject to OnCollisionEnemy, which
    // then calls OnDealDamage synchronously. Capture the actual shape before
    // a child forwards the hit or the damage handler disables the collider.
    private static Vector2? impact;

    [HarmonyPatch(typeof(AbstractCollidableObject), "checkCollision")]
    [HarmonyPrefix]
    private static void CaptureImpact(AbstractCollidableObject __instance, Collider2D col, CollisionPhase phase) {
        if (phase != CollisionPhase.Enter || !(__instance is WeaponArcProjectileExplosion blast) ||
            !show || col == null || !col.CompareTag("Enemy")) return;

        // Check before TakeDamage can change phase or detach the damage handler.
        // Meter-only contacts still fire OnDealDamage, even with outlines off.
        impact = null;
        var receiver = col.GetComponent<DamageReceiver>();
        if (receiver == null) {
            var child = col.GetComponent<DamageReceiverChild>();
            if (child != null && child.enabled) receiver = child.Receiver;
        }
        if (receiver == null || new HitboxDamage.Listeners().MeterOnly(receiver)) return;

        var source = blast.GetComponent<Collider2D>();
        Vector2 center = source != null ? source.bounds.center : blast.transform.position;
        impact = center;
        if (source == null || col.OverlapPoint(center)) return;
        // Lobber blasts are circles. The target's surface point faces the blast.
        var distance = source.Distance(col);
        if (distance.isValid) impact = distance.pointB;
    }

    // The projectile can be destroyed before its blasts hit a replacement sprite.
    // Capture only its ID so lingering blasts retain their original shot identity.
    internal static void Track(WeaponArcProjectileExplosion explosion, int projectileId) {
        explosion.DamageDealer.OnDealDamage += (damage, receiver, dealer) => {
            if (damage > 0f && impact.HasValue) OnHit(projectileId, receiver, impact.Value);
        };
    }

    // A blast's zero-rate DamageDealer already filters repeat contacts with the
    // same receiver, including hits through multiple DamageReceiverChild objects.
    private static void OnHit(int projectileId, DamageReceiver receiver, Vector2 impact) {
        if (!show || receiver == null || receiver.type != DamageReceiver.Type.Enemy) return;
        int id = receiver.GetInstanceID();
        for (int i = hits.Count - 1; i >= 0 && hits[i].Tick == tick; i--) {
            if (hits[i].Projectile != projectileId || hits[i].Receiver != id) continue;
            hits[i].Count++;
            return;
        }

        hits.Add(new Hit { Projectile = projectileId, Receiver = id, Tick = tick, Count = 1, Position = impact });
    }

    private void LateUpdate() {
        if (hits.Count == 0) return;
        var view = CupheadLevelCamera.Current;
        if (!show || view == null || SceneLoader.CurrentlyLoading) {
            Clear();
            return;
        }

        Camera camera = view.camera;
        if (!PlayerView.TryGet(camera, out var center, out float viewScale)) center = camera.transform.position;
        float scale = camera.pixelHeight / 1080f;
        int size = Mathf.Max(14, Mathf.RoundToInt(MenuTheme.LobberHitFontSize * scale));
        float delta = PauseManager.state == PauseManager.State.Paused ? 0f : Time.deltaTime;
        int used = 0;
        for (int i = 0; i < hits.Count; i++) {
            Hit hit = hits[i];
            if (hit.Age >= Duration) {
                hits.RemoveAt(i--);
                continue;
            }
            if (used == labels.Count) labels.Add(CreateLabel());
            Text label = labels[used];
            if (used >= displayed) label.gameObject.SetActive(true);
            float t = hit.Age / Duration;
            Vector2 point = PlayerView.ScreenPoint(camera, hit.Position, center, viewScale);
            if (hit.Text == null) {
                hit.Text = hit.Count + "x";
                hit.Offset = StartOffset(point, camera.pixelRect, used, size, scale);
            }
            point.y += hit.Offset + t * MenuTheme.LobberHitRise * scale;
            label.rectTransform.anchoredPosition = point;
            label.fontSize = size;
            label.text = hit.Text;
            Color color = MenuTheme.LobberHitText;
            color.a *= 1f - t;
            label.color = color;
            hit.Age += delta;
            used++;
        }
        while (displayed > used) labels[--displayed].gameObject.SetActive(false);
        displayed = used;
    }

    // Reserve a row once so later counts don't jump when an older count fades.
    private float StartOffset(Vector2 point, Rect screen, int used, int size, float scale) {
        float top = screen.yMax - size - MenuTheme.LobberHitRise * scale;
        float y = Mathf.Clamp(point.y + size, screen.yMin + size, top);
        float step = size * (y > screen.center.y ? -1.15f : 1.15f);
        for (int j = 0; j < used; j++) {
            Vector2 other = labels[j].rectTransform.anchoredPosition;
            if (Mathf.Abs(point.x - other.x) < size * 2 && Mathf.Abs(y - other.y) < size) {
                y = other.y + step;
                j = -1;
            }
        }
        return y - point.y;
    }

    private Text CreateLabel() {
        if (canvas == null) {
            canvas = Ui.Create("LobberHits", transform).AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10001;
        }
        var go = Ui.Create("Count", canvas.transform);
        var rect = Ui.Rect(go);
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0.5f);
        var label = Ui.Label(go, "", MenuTheme.LobberHitFontSize, MenuTheme.LobberHitText, TextAnchor.MiddleCenter);
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.fontStyle = FontStyle.Bold;
        var outline = go.AddComponent<Outline>();
        outline.effectColor = MenuTheme.LobberHitOutline;
        outline.effectDistance = new Vector2(1f, -1f) * MenuTheme.LobberHitOutlineWidth;
        return label;
    }
}
