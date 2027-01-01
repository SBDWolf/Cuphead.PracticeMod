using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using BepInEx.Configuration;
using BepInEx.CupheadPracticeMod.Config;
using BepInEx.CupheadPracticeMod.Savestate;
using UnityEngine;
using UnityEngine.UI;
using static BepInEx.CupheadPracticeMod.Config.Settings;
using static BepInEx.CupheadPracticeMod.Config.SettingsEnums;

namespace BepInEx.CupheadPracticeMod.Menu;

/// <summary>Static, non-collapsible editors for the mod's global BepInEx settings.</summary>
internal sealed class GlobalSettingsPage {
    private const float Gap = RngCardUi.Gap;
    private const float CycleWidth = 280f;
    private const float SentinelLabelWidth = 90f;

    private readonly RectTransform content;
    private readonly float contentWidth;
    private int rowIndex;
    private static LobberCritSettings lastLobberChoice = LobberCritSettings.Always;
#if v1_3
    private static RelicLevels lastRelicChoice = RelicLevels.BrokenRelic;
#endif

    public GlobalSettingsPage(RectTransform content, float contentWidth) {
        this.content = content;
        this.contentWidth = contentWidth;
    }

    private SearchIndex index;
    private string section;

    internal static void IndexSettings(SearchIndex index) {
        new GlobalSettingsPage(null, 0f) { index = index }.Build();
    }

    public float Build() {
        rowIndex = 0;
        float y = 0f;

        y = AddSection(y, "General");
        y = AddToggle(y, "MuteInBackground", MuteInBackground, "Mute In Background");
        y = AddToggle(y, "RunInBackground", RunInBackground, "Run In Background");
        y = AddToggle(y, "IgnoreInputWhenLoseFocus", IgnoreInputWhenLoseFocus, "Ignore Input When Lose Focus");
        y = AddToggle(y, "PauseGameWhileMenuOpen", PauseGameWhileMenuOpen, "Pause Game While Menu Is Open");
        y = AddToggle(y, "SkipTitleScreen", SkipTitleScreen, "Skip Title Screen");
#if v1_2 || v1_3
        y = AddToggle(y, "PracticeSaveMugman", PracticeSaveMugman, "Use Mugman on Practice Save");
#endif

        y = AddSection(y, "Gameplay");
        y = AddSentinelEnum(y, "LobberExCrit", GuaranteeLobberExCrit, "Lobber EX Crit",
            LobberCritSettings.Random, lastLobberChoice, value => lastLobberChoice = value, "Random?", randomStyle: true);
        y = AddSlider(y, "DamageMultiplier", DamageMultiplier, "Damage Multiplier", 0f, 10000f, 1f);
        y = AddToggle(y, "AllowRecollectCoins", AllowRecollectCoins, "Allow Recollect Coins");
        y = AddToggle(y, "LoopLastScene", LoopLastScene, "Loop Last Scene");

        y = AddSection(y, "Camera");
        y = AddToggle(y, "IndependentPlayerCamera", IndependentPlayerCamera, PlayerCameraLabel);

        y = AddSection(y, "Fast Forward");
        y = AddToggle(y, "FastForwardToggle", FastForwardToggle, "Toggle Fast Forward?");
        y = AddToggle(y, "FastForwardFixedStep", FastForwardFixedStep, FastForwardFixedStepLabel);
        y = AddSlider(y, "FastForwardSpeed", FastForwardSpeed, "Fast Forward Speed", 0f, 100f, 0.1f);

        y = AddSection(y, "Info HUD");
        y = AddToggle(y, "RTATime", RTATime, "RTA Time");
        y = AddToggle(y, "IGTTime", IGTTime, "IGT Time");
        y = AddToggle(y, "WeaponCooldowns", WeaponCooldowns, "Weapon Cooldowns");
        y = AddToggle(y, "OnEXWeaponCooldown", OnEXWeaponCooldown, "Weapon Cooldown on EX");
        y = AddToggle(y, "Goal", Goal, "Goal");
        y = AddToggle(y, "Parries", Parries, "Parries");
        y = AddToggle(y, "Supers", Supers, "Supers");
        y = AddToggle(y, "Damage", Damage, "Damage");
        y = AddToggle(y, "CurrentRank", CurrentRank, "Current Rank");
        y = AddToggle(y, "Difficulty", Difficulty, "Difficulty");
        y = AddToggle(y, "DmgMultiplier", DmgMultiplier, "Damage Multiplier");
        y = AddToggle(y, "PlayerCount", PlayerCount, "Player Count");
        y = AddToggle(y, "CurrentScene", CurrentScene, "Current Scene");
        y = AddToggle(y, "ScreenCoordinates", ScreenCoordinates, "Screen Coordinates");
        y = AddToggle(y, "JumpFrames", JumpFrames, "Jump Frames");
        y = AddToggle(y, "QuadEXOffset", QuadEXOffset, "Goopy/Werner Quad Feedback");
        y = AddToggle(y, "MausoleumVictorySkip", MausoleumVictorySkip, "Mausoleum Feedback");

        y = AddSection(y, "Level Select");
        y = AddToggle(y, "ShowUnusedLevels", ShowUnusedLevels, "Show Unused Levels / Items");

#if v1_3
        y = AddSection(y, "DLC");
        y = AddSentinelEnum(y, "RelicLevel", RelicLevel, "Relic Level",
            RelicLevels.Default, lastRelicChoice, value => lastRelicChoice = value, "Default?");
#endif

        y = AddSection(y, "Savestates");
        UiCheck diskCheck = null;
        y = AddToggle(y, "PersistSavestates", PersistSavestates, "Make Savestates Persist across Scene Changes",
            on => {
                if (!on) diskCheck?.Set(false);
                diskCheck?.SetInteractable(on);
            });
        diskCheck = AddToggleRow(ref y, "SaveSavestatesToDisk", SaveSavestatesToDisk, "Save Savestates to Disk");
        diskCheck?.SetInteractable(PersistSavestates.Value);
        y = AddToggle(y, "SavestateRerollHotdogRng", SavestateRerollHotdogRng, "Re-randomize Hotdog RNG (Funfair Fever)");
        y = AddToggle(y, "SavestateRerollShrimpRng", SavestateRerollShrimpRng, "Re-randomize Shrimp RNG (Perilous Piers)");
        y = AddFingerprint(y);

        y = AddSection(y, "Recording");
        if (!RecordingSupported) {
            const string label = "Level Replay Buffer unavailable on MacOS";
            if (index != null) index.Utility("Globals", section, label, "Global_RecordLevels");
            else Ui.AddCheckboxRow(AddRow(y, "RecordLevels"), "RecordLevels", label, false, null).SetInteractable(false);
            return y + MenuTheme.RowHeight + 2f;
        }
        Action<bool> setEnabled = null;
        y = AddToggle(y, "RecordLevels", RecordLevels, "Enable Level Replay Buffer", on => setEnabled?.Invoke(on));
        Choice("RecordingHeight", "Recording Resolution", RecordingHeight, RecordingHeights,
            v => v == 0 ? "Native" : (v == 480 ? 854 : v * 16 / 9) + " x " + v);
        Choice("RecordingFps", "Recording Framerate", RecordingFps, RecordingRates, v => v + " FPS");
        Choice("RecordingMbps", "Recording Bitrate", RecordingMbps, RecordingBitrates, v => v + " Mbps");
        Choice("RecordingPreset", "Encoding Preset", RecordingPreset, RecordingPresets, v => v);
        Choice("RecordingLimit", "Replay Buffer Memory Limit", RecordingLimit, RecordingLimits, v => v + " MB");
        var audio = AddToggleRow(ref y, "RecordAudio", RecordAudio, "Record Game Audio");
        if (index == null) {
            setEnabled += audio.SetInteractable;
            setEnabled(RecordLevels.Value);
            var status = AddRow(y, "RecordingStatus");
            Ui.RowLabel(status, "", MenuTheme.FontSizeLabel, MenuTheme.TextDim, MenuTheme.Padding, MenuTheme.Padding);
            status.AddComponent<RecordingStatus>();
            y += MenuTheme.RowHeight + 2f;
        }

        return y;

        void Choice<T>(string id, string label, ConfigEntry<T> entry, T[] values, Func<T, string> format) {
            if (index != null) {
                index.Utility("Globals", section, label, "Global_" + id, Array.ConvertAll(values, v => format(v)));
                return;
            }
            var row = AddRow(y, id);
            var title = Ui.RowLabel(row, label, MenuTheme.FontSizeLabel, MenuTheme.Text, MenuTheme.Padding, CycleWidth + MenuTheme.Padding);
            UiCycle cycle = null;
            void Change(int step) {
                int next = (Array.IndexOf(values, entry.Value) + step + values.Length) % values.Length;
                entry.Value = values[next];
                cycle.SetText(format(entry.Value));
            }
            cycle = UiCycle.Create(row.transform, id, CycleWidth, MenuTheme.ControlSize, format(entry.Value),
                () => Change(-1), () => Change(1));
            Ui.PlaceRight(cycle.Root, MenuTheme.Padding);
            setEnabled += on => {
                cycle.SetInteractable(on);
                title.color = on ? MenuTheme.Text : MenuTheme.TextDim;
            };
            y += MenuTheme.RowHeight + 2f;
        }
    }

    private float AddFingerprint(float y) {
        const string id = "SavestateFingerprint";
        if (index != null) {
            index.Utility("Globals", section, FingerprintRow.Show, "Global_" + id, FingerprintRow.CopyTitle);
            return y;
        }
        var row = AddRow(y, id);
        var display = row.AddComponent<FingerprintRow>();
        float width = MenuTheme.TrustButtonSize.x;
        display.Label = Ui.RowLabel(row, FingerprintRow.Title, MenuTheme.FontSizeLabel,
            MenuTheme.Text, MenuTheme.Padding, width * 2f + MenuTheme.Padding * 3f);
        var button = Ui.TextButton(row.transform, id, FingerprintRow.Show, width, MenuTheme.ControlSize,
            display.Toggle, MenuTheme.FontSizeButton);
        display.ButtonLabel = button.GetComponentInChildren<Text>();
        Ui.PlaceRight(button, MenuTheme.Padding);
        display.CopyButton = Ui.TextButton(row.transform, "CopyFingerprint", FingerprintRow.CopyTitle,
            width, MenuTheme.ControlSize, display.Copy, MenuTheme.FontSizeButton);
        Ui.PlaceRight(display.CopyButton, width + MenuTheme.Padding * 2f);
        display.CopyButton.SetActive(false);
        display.enabled = false;
        return y + MenuTheme.RowHeight + 2f;
    }

    private sealed class FingerprintRow : MonoBehaviour {
        internal const string Title = "Your Savestate Fingerprint";
        internal const string Show = "Show Fingerprint";
        internal const string CopyTitle = "Copy Fingerprint";
        internal Text Label, ButtonLabel;
        internal GameObject CopyButton;
        private bool visible, requested;
        private volatile string result;
        private float copiedUntil;

        internal void Toggle() {
            visible = !visible;
            ButtonLabel.text = visible ? "Hide Fingerprint" : Show;
            Label.fontSize = visible ? MenuTheme.FontSizeSmall : MenuTheme.FontSizeLabel;
            Label.text = visible ? "Preparing fingerprint..." : Title;
            CopyButton.SetActive(false);
            copiedUntil = 0f;
            if (visible && !requested) {
                requested = true;
                SavestateFiles.Prepare(onPrepared: value => result = value ?? "");
            }
            enabled = visible;
        }

        internal void Copy() {
            if (!visible || string.IsNullOrEmpty(result)) return;
            GUIUtility.systemCopyBuffer = result;
            CopyButton.GetComponentInChildren<Text>().text = "Copied!";
            copiedUntil = Time.unscaledTime + 1.5f;
            enabled = true;
        }

        private void Update() {
            if (result == null || Time.unscaledTime < copiedUntil) return;
            Label.text = result.Length == 0 ? "Fingerprint unavailable (see log)" : result;
            if (result.Length != 0) {
                CopyButton.SetActive(true);
                CopyButton.GetComponentInChildren<Text>().text = CopyTitle;
            }
            enabled = false;
        }
    }

    private sealed class RecordingStatus : MonoBehaviour {
        private string last;
        private void Update() {
            string value = Recording.LevelRecorder.Status;
            if (value == last) return;
            last = value;
            GetComponentInChildren<Text>().text = "Recorder: " + value;
        }
    }

    private float AddSection(float y, string label) {
        section = label;
        if (index != null) return y;
        GameObject row = Ui.Row(content, "GlobalSection_" + label, MenuTheme.SectionBg, y, MenuTheme.SectionHeight);
        Ui.RowLabel(row, label, MenuTheme.FontSizeLabel, MenuTheme.WindowBg, MenuTheme.Padding, MenuTheme.Padding);
        return y + MenuTheme.SectionHeight + Gap;
    }

    private GameObject AddRow(float y, string id) {
        rowIndex++;
        return Ui.Row(content, "Global_" + id, rowIndex % 2 == 0 ? MenuTheme.RowBgAlt : MenuTheme.RowBg,
            y, MenuTheme.RowHeight);
    }

    private float AddToggle(float y, string id, ConfigEntry<bool> setting, string label, Action<bool> changed = null) {
        AddToggleRow(ref y, id, setting, label, changed);
        return y;
    }

    private UiCheck AddToggleRow(ref float y, string id, ConfigEntry<bool> setting, string label, Action<bool> changed = null) {
        if (index != null) {
            index.Utility("Globals", section, label, "Global_" + id);
            return null;
        }
        GameObject row = AddRow(y, id);
        y += MenuTheme.RowHeight + 2f;
        return Ui.AddCheckboxRow(row, id, label, setting.Value, on => {
            setting.Value = on;
            changed?.Invoke(on);
        });
    }

    private float AddSentinelEnum<T>(float y, string id, ConfigEntry<T> setting, string label,
        T sentinel, T fallback, Action<T> remember, string sentinelLabel, bool randomStyle = false) where T : struct, IConvertible {
        List<T> options = new List<T>();
        foreach (T value in (T[])Enum.GetValues(typeof(T))) {
            if (!EqualityComparer<T>.Default.Equals(value, sentinel)) {
                options.Add(value);
            }
        }
        if (options.Count == 0) {
            return y;
        }

        if (index != null) {
            index.Utility("Globals", section, label, "Global_" + id, options.ConvertAll(value => DescribeEnum(value)).ToArray());
            return y;
        }
        T current = setting.Value;
        bool usesSentinel = EqualityComparer<T>.Default.Equals(current, sentinel);
        T rememberedChoice = usesSentinel ? fallback : current;
        int selectedIndex = options.IndexOf(rememberedChoice);
        if (selectedIndex < 0) {
            selectedIndex = 0;
            rememberedChoice = options[selectedIndex];
        }
        if (remember != null) {
            remember(rememberedChoice);
        }

        GameObject row = AddRow(y, id);
        float controlsWidth = CycleWidth + SentinelLabelWidth + MenuTheme.CheckSize + 30f;
        Ui.RowLabel(row, label, MenuTheme.FontSizeLabel, MenuTheme.Text, MenuTheme.Padding,
            controlsWidth + MenuTheme.Padding);

        UiCycle cycle = null;
        UiCheck sentinelCheck = UiCheck.Create(row.transform, id + "_Sentinel", MenuTheme.CheckSize,
            usesSentinel, on => {
                usesSentinel = on;
                setting.Value = on ? sentinel : options[selectedIndex];
                if (cycle != null) {
                    cycle.SetInteractable(!on);
                }
            }, randomStyle: randomStyle);
        Ui.PlaceRight(sentinelCheck.Root, MenuTheme.Padding + CycleWidth + SentinelLabelWidth + 10f);

        GameObject sentinelLabelGo = Ui.Create("SentinelLabel", row.transform);
        Ui.PlaceRight(sentinelLabelGo, MenuTheme.Padding + CycleWidth + 8f);
        RectTransform sentinelLabelRect = Ui.Rect(sentinelLabelGo);
        sentinelLabelRect.sizeDelta = new Vector2(SentinelLabelWidth, 24f);
        Ui.Label(sentinelLabelGo, sentinelLabel, MenuTheme.FontSizeSmall,
            randomStyle ? MenuTheme.RandomCheckText : MenuTheme.TextDim, TextAnchor.MiddleRight);

        cycle = UiCycle.Create(row.transform, id + "_Cycle", CycleWidth, MenuTheme.ControlSize,
            DescribeEnum(rememberedChoice), () => Cycle(-1), () => Cycle(1));
        Ui.PlaceRight(cycle.Root, MenuTheme.Padding);
        cycle.SetInteractable(!usesSentinel);

        void Cycle(int direction) {
            if (usesSentinel) {
                return;
            }
            selectedIndex = (selectedIndex + direction + options.Count) % options.Count;
            rememberedChoice = options[selectedIndex];
            setting.Value = rememberedChoice;
            if (remember != null) {
                remember(rememberedChoice);
            }
            cycle.SetText(DescribeEnum(setting.Value));
        }

        return y + MenuTheme.RowHeight + 2f;
    }

    private float AddSlider(float y, string id, ConfigEntry<float> setting, string label,
        float min, float max, float step) {
        if (index != null) {
            index.Utility("Globals", section, label, "Global_" + id);
            return y;
        }
        float initial = Mathf.Clamp(setting.Value, min, max);
        if (setting.Value != initial) {
            setting.Value = initial;
        }

        GameObject row = AddRow(y, id);
        float width = Mathf.Clamp(contentWidth - 300f, 320f, MenuTheme.SliderWidth);
        UiSliderField slider = null;
        slider = UiSliderField.Create(row.transform, id, width, 36f, min, max, step, step, 2,
            initial, false, null, null, drag => { }, () => setting.Value = slider.Value, null);
        Ui.PlaceRight(slider.Root, MenuTheme.Padding);
        Ui.RowLabel(row, label, MenuTheme.FontSizeLabel, MenuTheme.Text, MenuTheme.Padding,
            width + MenuTheme.Padding + 12f);
        return y + MenuTheme.RowHeight + 2f;
    }

    private static string DescribeEnum<T>(T value) {
        FieldInfo field = typeof(T).GetField(value.ToString());
        DescriptionAttribute description = field == null
            ? null
            : (DescriptionAttribute)Attribute.GetCustomAttribute(field, typeof(DescriptionAttribute));
        return description != null ? description.Description : value.ToString();
    }
}
