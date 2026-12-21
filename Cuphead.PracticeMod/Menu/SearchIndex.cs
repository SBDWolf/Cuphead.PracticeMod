using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.CupheadPracticeMod.Components;
using BepInEx.CupheadPracticeMod.Config;
using BepInEx.CupheadPracticeMod.Rng;
using Random = UnityEngine.Random;

namespace BepInEx.CupheadPracticeMod.Menu;

// One document per visible destination and difficulty. Merge only AFTER matching,
// so a term found in an Expert option never offers a Regular shortcut.
internal sealed class SearchEntry {
    public string Page, Title, Context, Target, Hint;
    public StageDefinition Stage;
    public Level.Mode Mode;
    public RngSpot Spot;
    public RngOption[] Options;
    public int Form = -1;
    public bool IsStage => Stage != null && Target == null;
    public string Destination => Page + "|" + Target + "|" + Title;
    public string StageKey => RngSpots.StageOfPage(Page);

    private string title, compactTitle, context, hint, shortcut;
    private string[] choices, normalized;
    public void Prepare(string[] values, string aliases) {
        title = Normalize(Title);
        compactTitle = title.Replace(" ", "");
        context = Normalize(Context + " " + aliases);
        hint = Normalize(Hint);
        choices = values;
        normalized = Array.ConvertAll(values, Normalize);
        if (Page == "Controls" && values.Length > 0)
            shortcut = normalized[0].Replace("leftctrl", "ctrl").Replace("rightctrl", "ctrl");
    }

    internal static string Normalize(string value) {
        if (string.IsNullOrEmpty(value)) return "";
        StringBuilder text = new StringBuilder();
        foreach (char c in value) {
            if (char.IsLetterOrDigit(c)) text.Append(char.ToLowerInvariant(c));
            else if (c != '\'' && c != '’' && c != '.' && text.Length > 0 && text[text.Length - 1] != ' ') text.Append(' ');
        }
        return text.ToString().Trim();
    }

    public int Match(string query, string[] terms, out string detail) {
        detail = null;
        if (shortcut != null && (shortcut == query || shortcut.Replace(" ", "") == query)) {
            detail = choices[0];
            return 0;
        }
        int score = title == query ? 0 : title.StartsWith(query, StringComparison.Ordinal) ? 1 : 2;
        foreach (string term in terms) {
            if (title.Contains(term) || compactTitle.Contains(term)) continue;
            if (context.Contains(term)) {
                score = Math.Max(score, 3);
                continue;
            }
            int i = 0;
            while (i < normalized.Length && !normalized[i].Contains(term)) i++;
            if (i < normalized.Length) {
                if (score < 4) detail = choices[i];
                score = Math.Max(score, 4);
            } else if (hint.Contains(term)) {
                score = 5;
                detail = Hint;
            } else return -1;
        }
        return score;
    }

    public string FormLabel(RngForm form) {
        string key = Spot.Key(Mode);
        string value = "Random";
        if (form.Sequences.ContainsKey(key)) value = "Sequence";
        else if (form.Assignments.TryGetValue(key, out RngFormValue pin)) {
            value = pin.IsFloat ? pin.FloatValue.ToString("0.###") : "Configured";
            if (!pin.IsFloat && Options != null)
                foreach (RngOption option in Options)
                    if (option.Value == pin.IntValue) value = option.Label;
        }
        return form.Name + (form.Enabled ? "" : " (disabled)") + "  -  " + value;
    }
}

internal sealed class SearchResult {
    public readonly Dictionary<Level.Mode, SearchEntry> Modes = new();
    public SearchEntry Entry;
    public int Score, Order;
    public string Detail;
    public int Form = -1;
}

internal sealed class SearchIndex {
    internal static readonly Level.Mode[] Modes = { Level.Mode.Easy, Level.Mode.Normal, Level.Mode.Hard };
    internal static readonly string[] Labels = { "Simple", "Regular", "Expert" };
    private readonly List<SearchEntry> entries = new();
    private int staticCount;

    public void Utility(string page, string section, string title, string target, params string[] choices) {
        Add(new SearchEntry { Page = page, Title = title, Target = target, Context = page + " / " + section },
            page == "Controls" ? "keybind shortcut hotkey" : "", choices);
    }

    private void Add(SearchEntry entry, string aliases, params string[] choices) {
        entry.Prepare(choices, aliases);
        entries.Add(entry);
    }

    private void Equipment<T>(string group, string slot, T[] items, Func<T, string> name) {
        Utility("Equipment", slot, "None", group + "_None");
        foreach (T item in items) Utility("Equipment", slot, name(item), group + "_" + item);
    }

    private void AddStage(StageDefinition stage, string group, Level.Mode mode) {
        string aliases = stage.Label.Replace(" ", "") + (stage.DicePalace ? " king dice" : "");
        if (stage.Id == "Dragon") aliases += " dragon";
        if (stage.Id == "FlyingMermaid") aliases += " mermaid";
        if (stage.Id == "Frogs") aliases += " frogs";
        if (stage.Id == "Pirate") aliases += " pirate";
        Add(new SearchEntry { Stage = stage, Page = stage.Id, Mode = mode, Title = stage.Label, Context = group + " / Load Stage" }, aliases);
        void Header(string target, string label, string extra, params string[] values) {
            Add(new SearchEntry { Stage = stage, Page = stage.Id, Mode = mode, Title = label,
                Context = stage.Label + " / Load options", Target = target }, aliases + " " + extra, values);
        }
        if (stage.DicePalace) {
            Header("DiceSuper", "Super", "starting ex meter");
            Header("DiceHP", "HP", "starting health");
            if (stage.Id == RngSpots.DiceMainPage)
                Header("DiceStartingSpot", "Spot", "starting space board", DicePalaceLoadOptions.StartingSpaceLabels);
        } else if (stage.OptionsKind == StageOptionsKind.DiceGate) {
            Header("DiceGatePassage", "Passage", "", "Blocked", "Open");
            Header("DiceGateLocation", "Location", "", "Isle 1", "Isle 2");
        } else if (stage.OptionsKind == StageOptionsKind.House) {
            Header("HouseCutscene", "Cutscene", "intro opening", "With", "Without");
        } else if (stage.OptionsKind == StageOptionsKind.Scoreboard) {
            Header("ScoreboardNewBest", "New Best", "");
            Header("ScoreboardCoinsGroup", "Coin", "coins");
            Header("ScoreboardSuperGroup", "Super", "ex meter");
            Header("ScoreboardParriesGroup", "Parries", "parry");
            Header("ScoreboardHPGroup", "HP", "health");
            Header("ScoreboardTimeGroup", "Time", "");
            Header("ScoreboardVariant", "Type", "", "Boss", "Run & Gun");
        }

        foreach (RngSpot spot in RngSpots.All) {
            if (RngSpots.PageOf(spot.Id) != stage.Id || !spot.IsAvailable(mode)) continue;
            if (spot.CompoundSecondary && spot.UiFor(mode) != RngUi.Radio) continue;
            RngOption[] options = spot.Options?.Invoke(mode);
            if (options != null && options.Length < 2 && string.IsNullOrEmpty(spot.CompoundWith)) continue;
            List<string> choices = new();
            void Include(RngOption[] list) {
                if (list == null) return;
                foreach (RngOption option in list)
                    if (option.Selectable && !choices.Contains(option.Label)) choices.Add(option.Label);
            }
            Include(options);
            if (stage.Id == "FlyingMermaid" && choices.Exists(label => label.Contains("Ghosts")))
                choices.Add("Ghosts (Yell)");
            string title = spot.Label;
            if (!string.IsNullOrEmpty(spot.CompoundWith)) {
                RngSpot secondary = RngSpots.FindForMode(spot.CompoundWith, mode);
                if (secondary == null || secondary.UiFor(mode) == RngUi.Radio) continue;
                if (spot.UiFor(mode) == RngUi.IndexedPattern) title = secondary.Label;
                choices.Add(secondary.Label);
                choices.Add(spot.Label);
                choices.Add(spot.CompoundPrimaryLabel);
                choices.Add(spot.CompoundSecondaryLabel);
                if (spot.CompoundSecondStart != null)
                    choices.Add(RngSpots.FindForMode(spot.CompoundSecondStart, mode)?.Label);
                if (spot.CompoundStartOptions != null && options != null) {
                    foreach (RngOption order in options)
                        if (order.Selectable) Include(spot.CompoundStartOptions(mode, order.Value));
                } else Include(secondary.Options?.Invoke(mode));
            }
            string phase = SearchEntry.Normalize(spot.Group).Replace("phase ", "p");
            Add(new SearchEntry { Stage = stage, Page = stage.Id, Mode = mode, Title = title,
                Context = stage.Label + " / " + spot.Group, Target = spot.Id, Spot = spot, Options = options, Hint = spot.Hint },
                aliases + " " + phase + " rng", choices.ToArray());
        }
    }

    public void Refresh() {
        if (staticCount == 0) {
            // Game property readers can consume random draws even when only enumerating labels.
            var state = Random.state;
            try {
                entries.Clear();
                foreach (string page in new[] { "Globals", "Controls", "Equipment" })
                    Add(new SearchEntry { Page = page, Title = page, Context = "Menu" }, "");
                GlobalSettingsPage.IndexSettings(this);
                Equipment("Weapon1", "Weapon 1", EquipmentCatalog.Weapons, EquipmentCatalog.WeaponName);
                Equipment("Weapon2", "Weapon 2", EquipmentCatalog.Weapons, EquipmentCatalog.WeaponName);
                Equipment("Super", "Super", EquipmentCatalog.Supers, EquipmentCatalog.SuperName);
                Equipment("Charm", "Charm", EquipmentCatalog.Charms, EquipmentCatalog.CharmName);
                foreach (StageGroup group in StageCatalog.Groups)
                    foreach (StageDefinition stage in group.Stages)
                        foreach (Level.Mode mode in Modes)
                            if (!stage.FixedMode.HasValue || stage.FixedMode == mode) AddStage(stage, group.Label, mode);
                staticCount = entries.Count;
            } finally { Random.state = state; }
        }
        entries.RemoveRange(staticCount, entries.Count - staticCount);
        ControlsPage.IndexSettings(this);
        if (!Settings.EnablePatternForms.Value) return;
        HashSet<string> visited = new();
        for (int i = 0; i < staticCount; i++) {
            SearchEntry e = entries[i];
            if (e.Spot == null || !visited.Add(e.Page + ":" + e.Mode)) continue;
            RngFormSet set = RngProfiles.GetFormSet(e.StageKey, e.Mode);
            if (set == null) continue;
            for (int f = 0; f < set.Forms.Count; f++)
                Add(new SearchEntry { Stage = e.Stage, Page = e.Page, Title = set.Forms[f].Name,
                    Target = "Form_" + f, Mode = e.Mode, Form = f, Context = e.Stage.Label + " / Pattern Forms" }, "");
        }
    }

    public List<SearchResult> Find(string input, Level.Mode? filter, Level.Mode preferred) {
        List<SearchResult> results = new();
        string query = SearchEntry.Normalize(input);
        if (query.Length == 0) return results;
        string[] terms = query.Split(' ');
        Dictionary<string, SearchResult> grouped = new();
        Dictionary<string, int> rank = new(), order = new();
        foreach (SearchEntry e in entries) {
            if (filter.HasValue && e.Stage != null && e.Mode != filter.Value) continue;
            int score = e.Match(query, terms, out string detail);
            if (score < 0) continue;
            string key = e.Destination;
            if (!grouped.TryGetValue(key, out SearchResult row)) {
                row = new SearchResult { Entry = e, Score = score, Order = results.Count, Detail = detail };
                grouped.Add(key, row);
                results.Add(row);
            }
            row.Modes[e.Mode] = e;
            if (score < row.Score) { row.Score = score; row.Detail = detail; }
            if (!order.ContainsKey(e.Page)) order.Add(e.Page, order.Count);
            if (!rank.ContainsKey(e.Page) || rank[e.Page] > score) rank[e.Page] = score;
        }
        Level.Mode[] priority = { preferred, Level.Mode.Normal, Level.Mode.Hard, Level.Mode.Easy };
        foreach (SearchResult row in results) {
            foreach (Level.Mode mode in priority)
                if (row.Modes.TryGetValue(mode, out SearchEntry e)) { row.Entry = e; break; }
        }
        results.Sort((a,b) => {
            int diff = rank[a.Entry.Page] - rank[b.Entry.Page];
            if (diff == 0) diff = order[a.Entry.Page] - order[b.Entry.Page];
            if (diff == 0) diff = a.Score - b.Score;
            return diff == 0 ? a.Order - b.Order : diff;
        });
        return results;
    }
}
