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

        GameObject Line(string message, float top, float height, int size, Color color) {
            var line = Ui.Create("Label", panel.transform);
            Ui.Band(line, top, height);
            Ui.Rect(line).sizeDelta -= Vector2.right * MenuTheme.Padding * 4f;
            Ui.Label(line, message, size, color, TextAnchor.MiddleCenter);
            return line;
        }

        Line("Unrecognized Savestate Creator", 12f, 50f, MenuTheme.FontSizeTitle, MenuTheme.Accent);
        Line("You haven't trusted this creator before.", 64f, 32f, MenuTheme.FontSizeLabel, MenuTheme.Text);
        Line("Malicious savestates may run harmful code on your computer.\nOnly continue if you trust the person who provided this file.",
            104f, 68f, MenuTheme.FontSizeLabel, MenuTheme.Text);
        Line("Future savestates from this creator will load without confirmation.",
            182f, 36f, MenuTheme.FontSizeButton, MenuTheme.TextDim);
        var hint = Line("Compare this fingerprint with the creator’s to confirm who made this savestate.",
            222f + MenuTheme.TrustFingerprintGap, 32f, MenuTheme.FontSizeButton, MenuTheme.TextDim);
        var key = Line(fingerprint, 254f + MenuTheme.TrustFingerprintGap, 64f, MenuTheme.FontSizeLabel, MenuTheme.Accent);
        key.name = "Fingerprint";
        hint.SetActive(false);
        key.SetActive(false);

        GameObject Choice(string name, Action action, int side) {
            Vector2 size = MenuTheme.TrustButtonSize;
            var button = Ui.TextButton(panel.transform, name, name, size.x, size.y, action, MenuTheme.FontSizeButton);
            var rect = Ui.Rect(button);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(side * (size.x + MenuTheme.Padding * 2f),
                size.y / 2f + MenuTheme.Padding * 2f);
            return button;
        }
        Choice("Cancel", cancel, -1);
        GameObject toggle = null;
        toggle = Choice("Show Fingerprint", () => {
            bool show = !key.activeSelf;
            hint.SetActive(show);
            key.SetActive(show);
            Ui.Rect(panel).sizeDelta = MenuTheme.TrustDialogSize +
                Vector2.up * (show ? MenuTheme.TrustFingerprintHeight : 0f);
            toggle.GetComponentInChildren<Text>().text = show ? "Hide Fingerprint" : "Show Fingerprint";
        }, 0);
        Choice("Trust and Load", approve, 1);
        return root;
    }
}
