using System;
using UnityEngine;
using UnityEngine.UI;

namespace BepInEx.CupheadPracticeMod.Menu;

internal sealed class UiFormName {
    private static UiFormName active;
    private readonly RectTransform root;
    private readonly Image field;
    private readonly Text label, action;
    private readonly UiCaret caret;
    private readonly Color normal;
    private readonly Func<string, string> save;
    private string name;
    private UiTextBuffer buffer;
    private bool selectAll;

    public UiFormName(GameObject area, string initial, bool enabled, Func<string, string> save) {
        root = Ui.Rect(area);
        name = initial;
        this.save = save;
        normal = enabled ? MenuTheme.Text : MenuTheme.TextDim;
        GameObject box = Ui.Create("NameField", root);
        Ui.Stretch(box);
        Ui.Rect(box).offsetMax = new Vector2(-MenuTheme.RenameButtonWidth - MenuTheme.Padding, 0f);
        Ui.MakeButton(box, Begin, Color.clear);
        field = box.GetComponent<Image>();
        label = Ui.RowLabel(box, "", MenuTheme.FontSizeLabel, normal, 4f, 4f);
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        caret = UiCaret.Create(label.transform, "Caret");
        GameObject button = Ui.TextButton(root, "Rename", "Rename", MenuTheme.RenameButtonWidth,
            root.rect.height, () => { if (active == this) Finish(true); else Begin(); }, MenuTheme.FontSizeSmall);
        Ui.PlaceRight(button, 0f);
        action = button.GetComponentInChildren<Text>();
        Draw();
    }

    private void Begin() {
        if (active == this) return;
        Finish(true);
        UiTextEdit.Cancel();
        UiPasteBox.Cancel();
        active = this;
        buffer = new UiTextBuffer(name, Math.Max(64, name.Length), false);
        selectAll = true;
        Draw();
    }

    private void Draw() {
        bool editing = active == this;
        action.text = editing ? "Done" : "Rename";
        field.color = editing ? (selectAll ? MenuTheme.TextSelection : MenuTheme.FormNameEditing) : Color.clear;
        label.color = editing ? MenuTheme.Text : normal;
        label.fontSize = MenuTheme.FontSizeLabel;
        if (editing) {
            UiSingleLine.Draw(label, caret, buffer.Text, buffer.CaretIndex, !selectAll);
        } else {
            caret.SetEditing(false);
            label.text = name;
            float width = UiCaret.MeasureText(label, name);
            if (width > label.rectTransform.rect.width && width > 0) {
                label.fontSize = Mathf.Max(MenuTheme.FontSizeTiny,
                    Mathf.FloorToInt(label.fontSize * label.rectTransform.rect.width / width));
                UiSingleLine.Draw(label, caret, name, 0, false);
            }
        }
    }

    public static void Finish(bool commit) {
        UiFormName editor = active;
        active = null;
        if (editor == null || editor.root == null) return;
        if (commit) editor.name = editor.save(editor.buffer.Text);
        editor.buffer = null;
        editor.Draw();
    }

    public static bool Tick() {
        if (active == null) return false;
        if (active.root == null) {
            active = null;
            return false;
        }
        if (Input.GetMouseButtonDown(0) &&
            !RectTransformUtility.RectangleContainsScreenPoint(active.root, Input.mousePosition, null)) {
            Finish(true);
            return false;
        }
        if (Input.GetKeyDown(KeyCode.Escape)) Finish(false);
        else if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) Finish(true);
        else if (UiSingleLine.Edit(active.buffer, ref active.selectAll)) active.Draw();
        return true;
    }
}
