using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.CupheadPracticeMod.Config;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BepInEx.CupheadPracticeMod.Menu;

internal sealed class ControlsPage {
    private sealed class BindingRow {
        public ConfigEntry<KeyboardShortcut> Entry;
        public Image Button;
        public Text Caption;
    }

    // Unity reports a controller press both as JoystickButtonN and as a
    // device-specific Joystick1ButtonN, etc. Capture the portable code once.
    private static readonly KeyCode[] Codes = Enum.GetValues(typeof(KeyCode)).Cast<KeyCode>()
        .Where(k => k != KeyCode.None && k < KeyCode.Joystick1Button0)
        .Distinct().OrderBy(k => IsModifier(k) ? 0 : 1).ToArray();

    private readonly RectTransform content;
    private readonly float buttonWidth;
    private readonly List<BindingRow> rows = new();
    private readonly List<KeyCode> pressed = new();
    private float y;
    private BindingRow listening;
    private int startFrame;
    private bool mixed;

    public bool Listening => listening != null;

    public ControlsPage(RectTransform content, float width) {
        this.content = content;
        buttonWidth = Mathf.Min(MenuTheme.BindButtonMaxWidth, width * 0.36f);
    }

    public static void BuildHeader(GameObject row) {
        Ui.RowLabel(row, "Controls", MenuTheme.FontSizeLabel, MenuTheme.Text, MenuTheme.Padding,
            2 * MenuTheme.BindLegendWidth + 3 * MenuTheme.Padding);
        Legend(row, "Duplicate", MenuTheme.BindDuplicateBg, MenuTheme.BindLegendWidth + 2 * MenuTheme.Padding);
        Legend(row, "Unbound", MenuTheme.BindUnassignedBg, MenuTheme.Padding);
    }

    private static void Legend(GameObject row, string label, Color color, float right) {
        GameObject badge = Ui.Create(label, row.transform);
        Ui.Rect(badge).sizeDelta = new Vector2(MenuTheme.BindLegendWidth, MenuTheme.ControlSize);
        Ui.PlaceRight(badge, right);
        Ui.Panel(badge, color);
        GameObject text = Ui.Create("Label", badge.transform);
        Ui.Stretch(text);
        Ui.Label(text, label, MenuTheme.FontSizeSmall, MenuTheme.Text, TextAnchor.MiddleCenter);
    }

    private SearchIndex index;
    private string section;

    internal static void IndexSettings(SearchIndex index) {
        new ControlsPage(null, 0f) { index = index }.Build();
    }

    public float Build() {
        Section("Practice");
        Add("Quick Restart", Settings.QuickRestart);
        Add("Level Selector", Settings.LevelSelector);
        Add("Invincibility", Settings.Invincibility);
        Add("No Damage", Settings.NoDamage);
        Add("No Damage or Knockback", Settings.NoDamageOrKnockback);
        Add("Toggle Damage Multiplier", Settings.X10Damage);
        Add("Gain 1 EX Card", Settings.Gain1ExCard);
        Add("Gain 5 EX Cards", Settings.Gain5ExCards);
        Add("Clear Charms and Supers", Settings.ClearCharmsSupers);
        Add("Add Coin", Settings.AddCurrency);
        Add("Remove Coin", Settings.ReduceCurrency);

        Section("Savestates");
        Add("Save State", Settings.SaveState);
        Add("Load State", Settings.LoadState);
        Add("Previous Slot", Settings.SavestateSlotDecrement);
        Add("Next Slot", Settings.SavestateSlotIncrement);
        Add("Back 10 Slots", Settings.SavestateSlotDecrementTen);
        Add("Forward 10 Slots", Settings.SavestateSlotIncrementTen);

        if (Settings.RecordingSupported) {
            Section("Recording");
            Add("Save Last Level Recording", Settings.SaveRecording);
        }

        Section("Game Speed");
        Add("Fast Forward", Settings.FastForward);
        Add("Decrease Game Speed", Settings.DecreaseSpeed);
        Add("Increase Game Speed", Settings.IncreaseSpeed);
        Add("Reset Game Speed", Settings.ResetSpeed);
        Add("Pause or Resume", Settings.PauseResume);
        Add("Frame Advance", Settings.FrameAdvance);
        Add("Switch Frame Limit", Settings.SwapBetweenFrameLimit);

        Section("Display");
        Add("Toggle Frame Counter", Settings.ToggleFrameCounter);
        Add("Switch HUD Panel", Settings.ToggleBetweenPanels);
        Add("Hitboxes", Settings.Hitboxes);
        Add("Platform Hitboxes", Settings.PlatformHitboxes);
        Add("Highlight Hitboxes", Settings.HighlightingHitboxes);
        Add("Hitbox Info", Settings.HitboxInfo);
        Add("Lobber EX multiplier display", Settings.ToggleLobberMultiplier);
        Add(Settings.PlayerCameraLabel, Settings.TogglePlayerCamera);
        Add("Zoom In", Settings.CameraZoomIn);
        Add("Zoom Out", Settings.CameraZoomOut);
        Add("Reset Zoom", Settings.CameraZoomReset);
        if (index == null) Refresh();
        return y;
    }

    private void Section(string title) {
        section = title;
        if (index != null) return;
        GameObject row = Ui.Row(content, title, MenuTheme.SectionBg, y, MenuTheme.SectionHeight);
        Ui.RowLabel(row, title, MenuTheme.FontSizeLabel, MenuTheme.WindowBg, MenuTheme.Padding, MenuTheme.Padding);
        y += MenuTheme.SectionHeight + MenuTheme.BindRowGap;
    }

    private void Add(string label, ConfigEntry<KeyboardShortcut> entry) {
        if (index != null) {
            index.Utility("Controls", section, label, label,
                entry.Value.MainKey == KeyCode.None ? "Unbound" : Format(Keys(entry.Value)));
            return;
        }
        GameObject row = Ui.Row(content, label, rows.Count % 2 == 0 ? MenuTheme.RowBg : MenuTheme.RowBgAlt,
            y, MenuTheme.RowHeight);
        y += MenuTheme.RowHeight + MenuTheme.BindRowGap;
        BindingRow binding = new BindingRow { Entry = entry };
        rows.Add(binding);
        float right = MenuTheme.Padding;
        Ui.PlaceRight(Ui.TextButton(row.transform, "Default", "Default", MenuTheme.BindActionWidth,
            MenuTheme.ControlSize, () => Set(binding, (KeyboardShortcut)entry.DefaultValue), MenuTheme.FontSizeButton), right);
        right += MenuTheme.BindActionWidth + MenuTheme.Padding;
        Ui.PlaceRight(Ui.TextButton(row.transform, "Clear", "Clear", MenuTheme.BindActionWidth,
            MenuTheme.ControlSize, () => Set(binding, KeyboardShortcut.Empty), MenuTheme.FontSizeButton), right);
        right += MenuTheme.BindActionWidth + MenuTheme.Padding;
        GameObject button = Ui.TextButton(row.transform, "Shortcut", "", buttonWidth, MenuTheme.ControlSize,
            () => Listen(binding), MenuTheme.FontSizeButton);
        Ui.PlaceRight(button, right);
        binding.Button = button.GetComponent<Image>();
        binding.Caption = button.GetComponentInChildren<Text>(true);
        binding.Caption.resizeTextForBestFit = true;
        binding.Caption.resizeTextMinSize = MenuTheme.FontSizeTiny;
        binding.Caption.resizeTextMaxSize = MenuTheme.FontSizeButton;
        Ui.RowLabel(row, label, MenuTheme.FontSizeLabel, MenuTheme.Text, MenuTheme.Padding,
            right + buttonWidth + MenuTheme.Padding);
    }

    private void Listen(BindingRow row) {
        Cancel();
        listening = row;
        startFrame = Time.frameCount;
        row.Button.color = MenuTheme.BindListeningBg;
        row.Caption.text = "Press keys or buttons...";
        if (EventSystem.current != null) {
            EventSystem.current.SetSelectedGameObject(null);
        }
    }

    public void Tick() {
        if (Time.frameCount == startFrame) {
            return;
        }
        if (Input.GetKeyDown(KeyCode.Escape)) {
            Cancel();
            return;
        }
        foreach (KeyCode key in Codes) {
            if (Input.GetKeyDown(key)) {
                Press(key);
            }
        }
        if (pressed.Count == 0 || pressed.Any(Input.GetKey)) {
            return;
        }
        if (mixed) {
            pressed.Clear();
            mixed = false;
            return;
        }
        // Store the last key as the BepInEx trigger and the rest as modifiers.
        KeyCode main = pressed[pressed.Count - 1];
        Set(listening, new KeyboardShortcut(main, pressed.Take(pressed.Count - 1).ToArray()));
    }

    private void Press(KeyCode key) {
        if (pressed.Contains(key)) {
            return;
        }
        if (pressed.Count > 0 && IsController(key) != IsController(pressed[0])) {
            mixed = true;
        }
        pressed.Add(key);
        listening.Caption.text = mixed ? "Use only one device type" : Format(pressed);
        listening.Button.color = mixed ? MenuTheme.BindDuplicateBg : MenuTheme.BindListeningBg;
    }

    private void Set(BindingRow row, KeyboardShortcut value) {
        row.Entry.Value = value;
        Cancel();
    }

    public void Cancel() {
        pressed.Clear();
        mixed = false;
        listening = null;
        Refresh();
    }

    private static bool IsController(KeyCode key) => key >= KeyCode.JoystickButton0;
    private static bool IsModifier(KeyCode key) => key >= KeyCode.RightShift && key <= KeyCode.AltGr;

    private static string KeyName(KeyCode key) {
        if (key >= KeyCode.Alpha0 && key <= KeyCode.Alpha9) {
            return (key - KeyCode.Alpha0).ToString();
        }
        if (IsController(key) && key < KeyCode.Joystick1Button0) {
            return "Button " + (key - KeyCode.JoystickButton0);
        }
        return key.ToString().Replace("Control", "Ctrl");
    }

    private static string Format(IEnumerable<KeyCode> keys) =>
        string.Join(" + ", keys.Select(KeyName).ToArray());

    private static IEnumerable<KeyCode> Keys(KeyboardShortcut value) =>
        value.Modifiers.Concat(new[] { value.MainKey });

    private static string Identity(KeyboardShortcut value) =>
        string.Join(",", Keys(value).OrderBy(k => k).Select(k => ((int)k).ToString()).ToArray());

    private void Refresh() {
        string menu = Identity(Settings.RngMenu.Value);
        var counts = rows.Select(r => Identity(r.Entry.Value)).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
        foreach (BindingRow row in rows) {
            KeyboardShortcut value = row.Entry.Value;
            bool empty = value.MainKey == KeyCode.None;
            string key = Identity(value);
            row.Button.color = empty ? MenuTheme.BindUnassignedBg :
                counts[key] > 1 || key == menu ? MenuTheme.BindDuplicateBg : MenuTheme.ButtonBg;
            row.Caption.text = empty ? "Unbound" : Format(Keys(value)) + (key == menu ? " (Menu)" : "");
        }
    }
}
