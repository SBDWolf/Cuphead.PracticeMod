using System.Collections;
using System.Globalization;
using BepInEx.CupheadPracticeMod.Menu;
using UnityEngine;

namespace BepInEx.CupheadPracticeMod.Components;

public class Toast : PluginComponent {
    private static Toast instance;
    private string text = "";
    private string slotName, fittedText;
    private int fittedWidth;

    private static GUIStyle textStyle = new() {
        alignment = TextAnchor.LowerLeft,
        fontSize = 20,
        normal = {
            textColor = Color.white,
        },
        padding = new RectOffset(25, 0, 0, 25),
    };

    public static void Show(string text) {
        instance.StopAllCoroutines();
        instance.text = text;
        instance.slotName = null;
        instance.fittedText = null;
        instance.StartCoroutine(ClearToast());
    }

    internal static void ShowSlot(string message, string name) {
        Show(message);
        instance.slotName = name;
    }

    private static IEnumerator ClearToast() {
        if (Time.timeScale == 0f) yield return new WaitForSecondsRealtime(1f);
        else yield return new WaitForSeconds(1f);
        instance.text = "";
    }

    private void Awake() {
        if (!Equals(instance, this)) {
            instance = this;
        }
    }

    private void OnGUI() {
        if (text.Length > 0) {
            int width = slotName == null ? 400 : Mathf.Min(Screen.width, MenuTheme.SlotToastWidth);
            if (slotName != null && (fittedText == null || width != fittedWidth)) {
                fittedWidth = width;
                fittedText = text + "\n" + FitName(slotName, width);
            }
            DrawTextWithOutline(new Rect(0, Screen.height - 100, width, 100), fittedText ?? text, textStyle, Color.black, Color.white, 0);
        }
    }

    private static string FitName(string name, int width) {
        var content = new GUIContent(name);
        if (textStyle.CalcSize(content).x <= width) return name;
        int[] starts = StringInfo.ParseCombiningCharacters(name);
        int low = 0, high = starts.Length;
        while (low + 1 < high) {
            int mid = (low + high) / 2;
            content.text = name.Substring(0, starts[mid]) + "...";
            if (textStyle.CalcSize(content).x <= width) low = mid;
            else high = mid;
        }
        return name.Substring(0, starts[low]) + "...";
    }

    // http://answers.unity.com/answers/1386982/view.html
    private static void DrawTextWithOutline(Rect centerRect, string text, GUIStyle style, Color borderColor, Color innerColor, int borderWidth) {
        // assign the border color
        style.normal.textColor = borderColor;

        // draw an outline color copy to the left and up from original
        Rect modRect = centerRect;
        modRect.x -= borderWidth;
        modRect.y -= borderWidth;
        GUI.Label(modRect, text, style);


        // stamp copies from the top left corner to the top right corner
        while (modRect.x <= centerRect.x + borderWidth) {
            modRect.x++;
            GUI.Label(modRect, text, style);
        }

        // stamp copies from the top right corner to the bottom right corner
        while (modRect.y <= centerRect.y + borderWidth) {
            modRect.y++;
            GUI.Label(modRect, text, style);
        }

        // stamp copies from the bottom right corner to the bottom left corner
        while (modRect.x >= centerRect.x - borderWidth) {
            modRect.x--;
            GUI.Label(modRect, text, style);
        }

        // stamp copies from the bottom left corner to the top left corner
        while (modRect.y >= centerRect.y - borderWidth) {
            modRect.y--;
            GUI.Label(modRect, text, style);
        }

        // draw the inner color version in the center
        style.normal.textColor = innerColor;
        GUI.Label(centerRect, text, style);
    }
}
