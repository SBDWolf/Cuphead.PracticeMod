using System.Collections.Generic;
using System.Globalization;
using BepInEx.CupheadPracticeMod.Menu;
using UnityEngine;
using UnityEngine.UI;

namespace BepInEx.CupheadPracticeMod.Components;

internal sealed class ReceiverTags {
    private struct Tag {
        internal Rect Area;
        internal string Text;
        internal bool Health;
    }

    private sealed class Info {
        internal int Number;
        internal string Id;
        internal string Hp;
        private HitboxHealth? previous;
        private int lastFrame = -1;

        internal void Refresh(HitboxRenderer item) {
            if (lastFrame == Time.frameCount) return;
            lastFrame = Time.frameCount;
            var hp = item.Health;
            if (hp?.Current == previous?.Current && hp?.Maximum == previous?.Maximum &&
                hp?.CountsHits == previous?.CountsHits) return;
            previous = hp;
            Hp = hp.HasValue ? string.Format(CultureInfo.InvariantCulture,
                hp.Value.CountsHits ? "{0:0}/{1:0} Hits" : "{0:0.##}/{1:0.##} HP",
                hp.Value.Current, hp.Value.Maximum) : null;
        }
    }

    // Physics queries can change order every frame. Reserve space for older
    // receivers first, breaking ties between their shapes by collider ID.
    private struct Placement : System.IComparable<Placement> {
        internal Info Receiver;
        internal int ColliderId;
        internal Vector2 Anchor;

        public int CompareTo(Placement other) {
            int order = Receiver.Number.CompareTo(other.Receiver.Number);
            return order != 0 ? order : ColliderId.CompareTo(other.ColliderId);
        }
    }

    // Keep short IDs across temporary deactivation and overlay toggles without
    // holding references to receivers or their scene objects.
    private readonly Dictionary<int, Info> ids = new();
    private readonly List<Placement> placements = new();
    private Rect screen;
    private readonly List<Tag> frame = new();
    private readonly List<Text> labels = new();
    private Canvas canvas;
    private int displayed;
    private int fontSize;

    internal void Reset() {
        Hide();
        ids.Clear();
        ClearFrame();
    }

    internal void ClearFrame() {
        placements.Clear();
        frame.Clear();
    }

    internal void Add(Camera camera, Collider2D collider, int receiverId, HitboxRenderer item, Vector2 viewCenter, float viewScale) {
        Bounds bounds = collider.bounds;
        screen = camera.pixelRect;
        Vector2 center = PlayerView.ScreenPoint(camera, bounds.center, viewCenter, viewScale);
        float scale = screen.height * viewScale / (2f * camera.orthographicSize);
        Vector3 extents = bounds.extents;
        // Project both axes so tags stay upright during camera rotations.
        Vector3 right = camera.transform.right;
        Vector3 up = camera.transform.up;
        float dx = scale * (Mathf.Abs(right.x) * extents.x + Mathf.Abs(right.y) * extents.y);
        float dy = scale * (Mathf.Abs(up.x) * extents.x + Mathf.Abs(up.y) * extents.y);
        if (center.x + dx < screen.xMin || center.x - dx > screen.xMax ||
            center.y + dy < screen.yMin || center.y - dy > screen.yMax) return;

        if (!ids.TryGetValue(receiverId, out var info)) {
            int number = ids.Count + 1;
            info = new Info { Number = number, Id = "#" + number };
            ids.Add(receiverId, info);
        }
        info.Refresh(item);

        Vector2 anchor = center + Vector2.up * dy;
        if (collider is BoxCollider2D box) {
            // A rotated box's bounding rectangle can put its label far from
            // the actual outline. Pick the midpoint of the highest edge.
            Vector3 a = box.transform.TransformVector(Vector3.right * (box.size.x * 0.5f));
            Vector3 b = box.transform.TransformVector(Vector3.up * (box.size.y * 0.5f));
            Vector3 edge = Mathf.Abs(Vector3.Dot(a, up)) > Mathf.Abs(Vector3.Dot(b, up)) ? a : b;
            if (Vector3.Dot(edge, up) < 0f) edge = -edge;
            anchor = PlayerView.ScreenPoint(camera, box.transform.TransformPoint(box.offset) + edge, viewCenter, viewScale);
        }
        placements.Add(new Placement { Receiver = info, ColliderId = collider.GetInstanceID(), Anchor = anchor });
    }

    private void Place(Info info, Vector2 anchor) {
        float idWidth = Mathf.Ceil((info.Id.Length * 0.65f + 0.6f) * fontSize);
        float hpWidth = info.Hp == null ? 0f : Mathf.Ceil((info.Hp.Length * 0.65f + 0.6f) * fontSize);
        const float gap = 2f;
        float width = info.Hp == null ? idWidth : idWidth + gap + hpWidth;
        float height = Mathf.Ceil(1.3f * fontSize);
        float x = Mathf.Clamp(anchor.x - width / 2f, screen.xMin, screen.xMax - width);
        float top = Screen.height - screen.yMax;
        float bottom = Screen.height - screen.yMin - height;
        float y = Mathf.Clamp(Screen.height - anchor.y - height - 3f, top, bottom);
        Rect area = new Rect(Mathf.Round(x), Mathf.Round(y), width, height);
        // Try nearby rows for overlapping hitboxes, preferring the upper edge.
        for (int i = 1; i <= 2 * frame.Count && Overlaps(area); i++) {
            float candidate = y + (i % 2 == 1 ? -1 : 1) * ((i + 1) / 2) * (height + 2f);
            if (candidate >= top && candidate <= bottom) area.y = Mathf.Round(candidate);
        }
        // Position the pair as a unit so the ID always stays with its HP.
        area.width = idWidth;
        frame.Add(new Tag { Area = area, Text = info.Id });
        if (info.Hp != null) {
            area.x += idWidth + gap;
            area.width = hpWidth;
            frame.Add(new Tag { Area = area, Text = info.Hp, Health = true });
        }
    }

    private bool Overlaps(Rect area) {
        foreach (var tag in frame) if (tag.Area.Overlaps(area)) return true;
        return false;
    }

    internal void Hide() {
        while (displayed > 0) labels[--displayed].transform.parent.gameObject.SetActive(false);
    }

    internal void Draw(Transform owner) {
        if (placements.Count > 1) placements.Sort();
        fontSize = Mathf.Max(12, Mathf.RoundToInt(MenuTheme.ReceiverTagFontSize * screen.height / 1080f));
        foreach (var placement in placements) Place(placement.Receiver, placement.Anchor);
        while (displayed > frame.Count) labels[--displayed].transform.parent.gameObject.SetActive(false);
        for (int i = 0; i < frame.Count; i++) {
            if (i == labels.Count) labels.Add(CreateLabel(owner));
            Text label = labels[i];
            var panel = (RectTransform)label.transform.parent;
            Tag tag = frame[i];
            bool resize = i >= displayed || panel.sizeDelta != tag.Area.size;
            bool refresh = resize || label.text != tag.Text || label.fontSize != fontSize;
            panel.anchoredPosition = new Vector2(tag.Area.x, -tag.Area.y);
            panel.sizeDelta = tag.Area.size;
            label.fontSize = fontSize;
            label.color = tag.Health ? MenuTheme.HealthTagText : MenuTheme.ReceiverTagText;
            label.text = tag.Text;
            if (i >= displayed) panel.gameObject.SetActive(true);
            // willRenderCanvases can run after uGUI's normal rebuild. When a
            // receiver leaves the screen, its pooled panel moves immediately
            // but would otherwise show the old receiver's text for one frame.
            if (resize) panel.GetComponent<Image>().Rebuild(CanvasUpdate.PreRender);
            if (refresh) label.Rebuild(CanvasUpdate.PreRender);
        }
        displayed = frame.Count;
    }

    private Text CreateLabel(Transform owner) {
        if (canvas == null) {
            // Screen coordinates are already in pixels. Keep this below F7, without
            // a canvas scaler or raycaster, and reuse the labels across scenes.
            canvas = Ui.Create("ReceiverTags", owner).AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10000;
        }
        var panel = Ui.Create("Tag", canvas.transform);
        Ui.Panel(panel, MenuTheme.ReceiverTagBackground);
        var rect = Ui.Rect(panel);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
        var text = Ui.Create("Label", panel.transform);
        Ui.Stretch(text);
        Text label = Ui.Label(text, "", fontSize, MenuTheme.ReceiverTagText, TextAnchor.MiddleCenter);
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.fontStyle = FontStyle.Bold;
        return label;
    }
}
