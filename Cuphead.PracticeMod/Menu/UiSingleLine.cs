using UnityEngine;
using UnityEngine.UI;

namespace BepInEx.CupheadPracticeMod.Menu;

// Single-line keyboard and horizontal scrolling behavior shared by search and form names.
internal static class UiSingleLine {
    public static bool Edit(UiTextBuffer buffer, ref bool selectAll) {
        string before = buffer.Text;
        int oldPos = buffer.CaretIndex;
        bool selected = selectAll;
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        if (ctrl && Input.GetKeyDown(KeyCode.A)) {
            selectAll = true;
            buffer.MoveToDocumentEnd();
        } else if (Input.GetKeyDown(KeyCode.Home) || Input.GetKeyDown(KeyCode.End) ||
                   Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.RightArrow)) {
            if (Input.GetKeyDown(KeyCode.Home)) buffer.MoveToDocumentStart();
            else if (Input.GetKeyDown(KeyCode.End)) buffer.MoveToDocumentEnd();
            else if (Input.GetKeyDown(KeyCode.LeftArrow)) buffer.MoveTo(selectAll ? 0 : oldPos - 1);
            else buffer.MoveTo(selectAll ? buffer.Length : oldPos + 1);
            selectAll = false;
        } else {
            bool back = Input.GetKeyDown(KeyCode.Backspace);
            bool delete = Input.GetKeyDown(KeyCode.Delete);
            string typed = ctrl ? (Input.GetKeyDown(KeyCode.V) ? GUIUtility.systemCopyBuffer : "") : Input.inputString;
            if (selectAll && (back || delete)) {
                buffer.Clear();
                selectAll = false;
            }
            if (back) buffer.Backspace();
            if (delete) buffer.Delete();
            foreach (char c in typed ?? "") {
                if (char.IsControl(c)) continue;
                if (selectAll) {
                    buffer.Clear();
                    selectAll = false;
                }
                buffer.Insert(c.ToString());
            }
        }
        return selected != selectAll || before != buffer.Text || oldPos != buffer.CaretIndex;
    }

    public static void Draw(Text label, UiCaret caret, string value, int pos, bool editing) {
        float width = Mathf.Max(1, label.rectTransform.rect.width - 4f);
        while (pos > 0 && UiCaret.MeasureText(label, value.Substring(0, pos)) > width) {
            value = value.Substring(1);
            pos--;
        }
        while (value.Length > pos && UiCaret.MeasureText(label, value) > width)
            value = value.Substring(0, value.Length - 1);
        label.text = value;
        caret.SetEditing(editing);
        if (editing) {
            caret.PositionSingleLine(label, value, pos);
            caret.ResetBlink();
        }
    }
}
