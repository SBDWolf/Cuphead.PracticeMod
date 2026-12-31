using System;
using UnityEngine;
using UnityEngine.UI;

namespace BepInEx.CupheadPracticeMod.Menu;

internal static class SavestateTrustDialog {
    internal static GameObject Create(string fingerprint, Action cancel, Action approve) {
        var root = new GameObject("SavestateTrust", typeof(RectTransform), typeof(ModUiRoot),
            typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        UnityEngine.Object.DontDestroyOnLoad(root);
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30001;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = Vector2.one * MenuTheme.ReferenceHeight;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

        var backdrop = Ui.Create("Backdrop", root.transform);
        Ui.Stretch(backdrop);
        Ui.Panel(backdrop, MenuTheme.Backdrop).raycastTarget = true;
        var panel = Ui.Create("Confirmation", root.transform);
        Ui.Rect(panel).sizeDelta = MenuTheme.TrustDialogSize;
        Ui.Panel(panel, MenuTheme.WindowBg);

        void Line(string message, float top, float height, int size, Color color) {
            var line = Ui.Create("Label", panel.transform);
            Ui.Band(line, top, height);
            Ui.Rect(line).sizeDelta -= Vector2.right * MenuTheme.Padding * 4f;
            Ui.Label(line, message, size, color, TextAnchor.MiddleCenter);
        }

        Line("Unrecognized Savestate Creator", 12f, 50f, MenuTheme.FontSizeTitle, MenuTheme.Accent);
        Line("A malicious savestate may run harmful code on your computer.\nOnly continue if you trust the creator.",
            66f, 64f, MenuTheme.FontSizeLabel, MenuTheme.Text);
        Line("Verify this fingerprint with the creator before loading.",
            142f, 30f, MenuTheme.FontSizeButton, MenuTheme.TextDim);
        Line(fingerprint, 176f, 64f, MenuTheme.FontSizeLabel, MenuTheme.Accent);
        Line("This also trusts future savestates signed by the same key.",
            254f, 32f, MenuTheme.FontSizeButton, MenuTheme.Text);

        void Choice(string name, Action action, int side) {
            Vector2 size = MenuTheme.TrustButtonSize;
            var button = Ui.TextButton(panel.transform, name, name, size.x, size.y, action, MenuTheme.FontSizeButton);
            Ui.Rect(button).anchoredPosition = new Vector2(side * (size.x / 2f + MenuTheme.Padding),
                (size.y - MenuTheme.TrustDialogSize.y) / 2f + MenuTheme.Padding * 3f);
        }
        Choice("Cancel", cancel, -1);
        Choice("Trust and Load", approve, 1);
        return root;
    }
}
