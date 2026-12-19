using System;
using System.Collections.Generic;
using BepInEx.CupheadPracticeMod.Config;
using BepInEx.CupheadPracticeMod.Rng;
using UnityEngine;
using UnityEngine.UI;

namespace BepInEx.CupheadPracticeMod.Menu;

internal sealed class MenuSearch {
    private readonly SearchIndex index = new();
    private readonly RngPage page;
    private readonly Action navigated;
    private readonly GameObject field, clear, overlay, tabs, scroll;
    private readonly Text input, count;
    private readonly UiCaret caret;
    private readonly Image[] filters = new Image[4];
    private readonly List<Row> pool = new();
    private List<SearchResult> results = new();
    private UiTextBuffer buffer = new("", 100, false);
    private int selected, first, filter, visible;
    private bool focused;
    private float highlightUntil;
    private bool formsEnabled;
    private string profile, lastDestination;
    private bool Showing => overlay.activeSelf;
    private Level.Mode? Filter => filter == 0 ? (Level.Mode?)null : SearchIndex.Modes[filter - 1];

    public MenuSearch(GameObject window, Transform header, float right, GameObject tabs, GameObject scroll,
        RngPage page, Action navigated) {
        this.page = page;
        this.tabs = tabs;
        this.scroll = scroll;
        this.navigated = navigated;
        field = Ui.Create("Search", header);
        Ui.Rect(field).sizeDelta = new Vector2(MenuTheme.SearchWidth, MenuTheme.ControlSize);
        Ui.PlaceRight(field, right);
        Ui.MakeButton(field, Focus, MenuTheme.SearchField);
        input = Ui.RowLabel(field, "", MenuTheme.FontSizeButton, MenuTheme.Text, MenuTheme.Padding, MenuTheme.ControlSize);
        input.horizontalOverflow = HorizontalWrapMode.Overflow;
        caret = UiCaret.Create(input.transform, "Caret");
        clear = Ui.TextButton(field.transform, "Clear", "X", MenuTheme.ControlSize, MenuTheme.ControlSize,
            () => Reset(true), MenuTheme.FontSizeSmall);
        Ui.PlaceRight(clear, 0f);

        overlay = Ui.Create("SearchResults", window.transform);
        Ui.Stretch(overlay);
        Ui.Rect(overlay).offsetMin = new Vector2(MenuTheme.SidebarWidth, MenuTheme.FooterHeight);
        Ui.Rect(overlay).offsetMax = new Vector2(0f, -MenuTheme.HeaderHeight);
        Ui.Panel(overlay, MenuTheme.WindowBg).raycastTarget = true;
        GameObject bar = Ui.Row(overlay.transform, "Filters", MenuTheme.CardBg, 0, MenuTheme.DifficultyTabsHeight);
        count = Ui.RowLabel(bar, "", MenuTheme.FontSizeSmall, MenuTheme.Text, MenuTheme.Padding, 4 * MenuTheme.SearchModeWidth);
        float offset = MenuTheme.Padding;
        for (int i = 3; i >= 0; i--) {
            int id = i;
            string label = i == 0 ? "All" : SearchIndex.Labels[i - 1];
            GameObject button = Button(bar, label, () => { filter = id; Find(false); }, ref offset, MenuTheme.SearchModeWidth);
            filters[i] = button.GetComponent<Image>();
        }
        overlay.SetActive(false);
    }

    private static GameObject Button(GameObject row, string label, Action action, ref float offset, float width) {
        GameObject go = Ui.TextButton(row.transform, label, label, width - 4f, MenuTheme.ControlSize, action, MenuTheme.FontSizeSmall);
        Ui.PlaceRight(go, offset);
        offset += width;
        return go;
    }

    public void Layout(float width) {
        Ui.Rect(field).sizeDelta = new Vector2(width, MenuTheme.ControlSize);
        visible = Mathf.Max(1, Mathf.FloorToInt((Ui.Rect(overlay).rect.height - MenuTheme.DifficultyTabsHeight) / MenuTheme.SearchRowHeight));
        while (pool.Count < visible) pool.Add(new Row(this, pool.Count));
        DrawInput();
        if (Showing) Draw();
    }

    private void Show(bool value) {
        if (Showing == value) return;
        UiTooltip.Hide();
        tabs.SetActive(!value);
        scroll.SetActive(!value);
        overlay.SetActive(value);
    }

    public void Reset(bool focus) {
        buffer = new UiTextBuffer("", 100, false);
        focused = focus;
        lastDestination = null;
        filter = first = selected = 0;
        Show(false);
        DrawInput();
    }

    private void Focus() {
        UiTextEdit.Cancel();
        UiPasteBox.Cancel();
        focused = true;
        if (!Showing && buffer.Length > 0) Find(true);
        DrawInput();
    }

    private void DrawInput() {
        clear.SetActive(buffer.Length > 0);
        caret.SetEditing(focused);
        string value = buffer.Text;
        int pos = buffer.CaretIndex;
        if (!focused && !Showing && value.Length > 0) {
            value = "Back to results  /  " + value;
            pos = 0;
        }
        float width = Mathf.Max(1, input.rectTransform.rect.width - 4f);
        while (pos > 0 && UiCaret.MeasureText(input, value.Substring(0, pos)) > width) {
            value = value.Substring(1);
            pos--;
        }
        while (value.Length > pos && UiCaret.MeasureText(input, value) > width)
            value = value.Substring(0, value.Length - 1);
        input.text = buffer.Length == 0 ? "Search (Ctrl+F)" : value;
        input.color = buffer.Length == 0 ? MenuTheme.TextDim : focused ? MenuTheme.Text : MenuTheme.Accent;
        if (focused) {
            caret.PositionSingleLine(input, value, pos);
            caret.ResetBlink();
        }
    }

    private void Find(bool resume) {
        if (!Showing || formsEnabled != Settings.EnablePatternForms.Value || profile != RngProfiles.ActiveName) {
            index.Refresh();
            formsEnabled = Settings.EnablePatternForms.Value;
            profile = RngProfiles.ActiveName;
        }
        results = index.Find(buffer.Text, Filter, page.PreferredMode);
        if (!resume) selected = first = 0;
        else if (lastDestination != null) selected = results.FindIndex(r => r.Entry.Destination == lastDestination);
        Show(true);
        Select(selected);
    }

    private void Draw() {
        selected = Mathf.Clamp(selected, 0, Mathf.Max(0, results.Count - 1));
        first = Mathf.Clamp(first, 0, Mathf.Max(0, results.Count - visible));
        UiTooltip.Hide();
        count.text = results.Count == 0 ? "No matches" : (selected + 1) + " / " + results.Count + "    Up / Down to select    Enter to open    Esc to clear";
        for (int i = 0; i < filters.Length; i++)
            filters[i].color = filter == i ? MenuTheme.SearchSelected : MenuTheme.ButtonBg;
        for (int i = 0; i < pool.Count; i++)
            pool[i].Bind(i < visible && first + i < results.Count ? results[first + i] : null, first + i == selected);
    }

    private void Select(int position) {
        selected = Mathf.Clamp(position, 0, Mathf.Max(0, results.Count - 1));
        first = Mathf.Clamp(first, selected - visible + 1, selected);
        Draw();
    }

    private void Open(SearchResult result, SearchEntry entry) {
        lastDestination = entry.Destination;
        selected = results.IndexOf(result);
        int form = result.Form;
        if (entry.Spot != null && Settings.EnablePatternForms.Value && form < 0) {
            RngFormSet set = RngProfiles.GetFormSet(entry.StageKey, entry.Mode);
            int n = set == null ? 0 : set.Forms.Count;
            if (n > 1) {
                bool collapse = result.Entry == entry && selected + 1 < results.Count && results[selected + 1].Form >= 0;
                results.RemoveAll(r => r.Form >= 0);
                selected = results.IndexOf(result);
                result.Entry = entry;
                if (!collapse) {
                    for (int i = 0; i < n; i++)
                        results.Insert(selected + 1 + i, new SearchResult { Entry = entry, Form = i, Detail = entry.FormLabel(set.Forms[i]) });
                    Select(selected + 1);
                } else Draw();
                return;
            }
            if (n == 1) form = 0;
        }

        focused = false;
        Show(false);
        DrawInput();
        page.Jump(entry, form);
        highlightUntil = Time.unscaledTime + MenuTheme.SearchHighlightSeconds;
        navigated();
    }

    public bool Tick() {
        if (highlightUntil > 0 && Time.unscaledTime >= highlightUntil) {
            page.ClearHighlight();
            highlightUntil = 0;
        }
        if (Showing && (formsEnabled != Settings.EnablePatternForms.Value || profile != RngProfiles.ActiveName))
            Find(false);
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        if (UiTextEdit.IsEditing || UiPasteBox.IsEditing) {
            if (focused) { focused = false; DrawInput(); }
            return false;
        }
        if (ctrl && Input.GetKeyDown(KeyCode.F)) { Focus(); return true; }
        if (Input.GetKeyDown(KeyCode.Escape) && buffer.Length > 0) { Reset(true); return true; }
        if (focused && !Showing && Input.GetMouseButtonDown(0) &&
            !RectTransformUtility.RectangleContainsScreenPoint(Ui.Rect(field), Input.mousePosition, null)) {
            focused = false;
            DrawInput();
        }
        if (!focused) return false;
        if (Showing && results.Count > 0) {
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) {
                Open(results[selected], results[selected].Entry);
                return true;
            }
            if (Input.GetKeyDown(KeyCode.DownArrow)) Select(selected + 1);
            if (Input.GetKeyDown(KeyCode.UpArrow)) Select(selected - 1);
            if (Input.GetKeyDown(KeyCode.PageDown)) Select(selected + visible);
            if (Input.GetKeyDown(KeyCode.PageUp)) Select(selected - visible);
            if (Input.mouseScrollDelta.y != 0 && RectTransformUtility.RectangleContainsScreenPoint(Ui.Rect(overlay), Input.mousePosition, null)) {
                first = Mathf.Clamp(first - Mathf.RoundToInt(Input.mouseScrollDelta.y * 3), 0, Mathf.Max(0, results.Count - visible));
                Select(Mathf.Clamp(selected, first, first + visible - 1));
            }
        }
        string before = buffer.Text;
        int oldPos = buffer.CaretIndex;
        if (Input.GetKeyDown(KeyCode.LeftArrow)) buffer.MoveLeft();
        if (Input.GetKeyDown(KeyCode.RightArrow)) buffer.MoveRight();
        if (Input.GetKeyDown(KeyCode.Home)) buffer.MoveToDocumentStart();
        if (Input.GetKeyDown(KeyCode.End)) buffer.MoveToDocumentEnd();
        if (Input.GetKeyDown(KeyCode.Backspace)) buffer.Backspace();
        if (Input.GetKeyDown(KeyCode.Delete)) buffer.Delete();
        string typed = ctrl ? (Input.GetKeyDown(KeyCode.V) ? GUIUtility.systemCopyBuffer : "") : Input.inputString;
        foreach (char c in typed ?? "") if (!char.IsControl(c)) buffer.Insert(c.ToString());
        if (before != buffer.Text) {
            if (buffer.Length == 0) Reset(true);
            else Find(false);
        }
        if (before != buffer.Text || oldPos != buffer.CaretIndex) DrawInput();
        return false;
    }

    // Only the visible rows have Unity objects, even for single-letter queries.
    private sealed class Row {
        private readonly GameObject root, load;
        private readonly GameObject[] modes = new GameObject[3];
        private readonly Text title, context;
        private SearchResult result;
        private readonly UiTooltip loadHint, matchHint;
        private readonly RngPage page;

        public Row(MenuSearch owner, int slot) {
            page = owner.page;
            root = Ui.Row(owner.overlay.transform, "Result", MenuTheme.RowBg,
                MenuTheme.DifficultyTabsHeight + slot * MenuTheme.SearchRowHeight, MenuTheme.SearchRowHeight - 2f);
            Ui.MakeButton(root, () => owner.Open(result, result.Entry), MenuTheme.RowBg);
            float offset = MenuTheme.Padding;
            load = Button(root, "Load Stage", () => owner.page.LoadResult(result.Entry), ref offset, MenuTheme.SearchLoadWidth);
            loadHint = load.AddComponent<UiTooltip>();
            matchHint = root.AddComponent<UiTooltip>();
            for (int i = 2; i >= 0; i--) {
                Level.Mode mode = SearchIndex.Modes[i];
                modes[i] = Button(root, SearchIndex.Labels[i], () => owner.Open(result, result.Modes[mode]), ref offset, MenuTheme.SearchModeWidth);
            }
            title = Ui.RowLabel(root, "", MenuTheme.FontSizeLabel, MenuTheme.Text, MenuTheme.Padding, offset);
            context = Ui.RowLabel(root, "", MenuTheme.FontSizeSmall, MenuTheme.TextDim, MenuTheme.Padding, offset);
            title.rectTransform.anchoredPosition += Vector2.up * 12f;
            context.rectTransform.anchoredPosition -= Vector2.up * 12f;
            foreach (Text label in new[] { title, context }) {
                label.rectTransform.sizeDelta += Vector2.up * 26f;
                label.verticalOverflow = VerticalWrapMode.Truncate;
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = MenuTheme.FontSizeTiny;
                label.resizeTextMaxSize = label.fontSize;
            }
        }

        public void Bind(SearchResult row, bool selected) {
            result = row;
            root.SetActive(row != null);
            if (row == null) return;
            SearchEntry e = row.Entry;
            root.GetComponent<Image>().color = selected ? MenuTheme.SearchSelected : MenuTheme.RowBg;
            title.text = row.Form >= 0 ? "      " + row.Detail : e.Title;
            context.text = e.Context + (row.Form >= 0 ? " / " + e.Title : string.IsNullOrEmpty(row.Detail) ? "" : "   -   " + row.Detail);
            load.SetActive(e.IsStage);
            if (e.IsStage) loadHint.HintText = page.DescribeLoad(e);
            matchHint.enabled = !e.IsStage && context.text.Length > 70;
            if (matchHint.enabled) {
                matchHint.HintText = context.text;
                context.text = context.text.Substring(0, 67) + "...";
            }
            for (int i = 0; i < modes.Length; i++) {
                Level.Mode mode = SearchIndex.Modes[i];
                modes[i].SetActive(e.Stage != null && row.Modes.ContainsKey(mode));
                modes[i].GetComponent<Image>().color = e.Mode == mode ? MenuTheme.SectionBg : MenuTheme.ButtonBg;
            }
        }
    }
}
