using SimpleFileBrowser;
using UnityEngine;
using UnityEngine.UI;

public static class DonkeyUIFileBrowser
{
    public static void Apply(FileBrowser browser)
    {
        if (browser == null)
            return;

        DonkeyUITheme theme = DonkeyUITheme.Instance;
        browser.normalFileColor = new Color(1f, 1f, 1f, 0.03f);
        browser.hoveredFileColor = new Color(0.2f, 0.6f, 0.8f, 0.28f);
        browser.selectedFileColor = new Color(0.2f, 0.6f, 0.8f, 0.72f);
        browser.wrongFilenameColor = theme.danger;

        CanvasScaler scaler = browser.GetComponentInChildren<CanvasScaler>(true);
        if (scaler != null)
        {
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
        }

        Text[] labels = browser.GetComponentsInChildren<Text>(true);
        foreach (Text label in labels)
        {
            label.font = theme.font;
            if (label.name == "Placeholder")
                label.color = theme.mutedText;
            else
                label.color = theme.text;
        }

        Button[] buttons = browser.GetComponentsInChildren<Button>(true);
        foreach (Button button in buttons)
        {
            ColorBlock colors = button.colors;
            colors.normalColor = button.name == "SubmitButton" ? theme.accent : theme.button;
            colors.highlightedColor = theme.accent;
            colors.pressedColor = theme.accent;
            colors.selectedColor = theme.accent;
            colors.disabledColor = theme.disabled;
            colors.fadeDuration = 0.12f;
            button.colors = colors;
        }

        InputField[] inputs = browser.GetComponentsInChildren<InputField>(true);
        foreach (InputField input in inputs)
        {
            Image background = input.GetComponent<Image>();
            if (background != null)
                background.color = theme.input;
            if (input.textComponent != null)
            {
                input.textComponent.font = theme.font;
                input.textComponent.color = theme.text;
            }
        }

        Transform window = FindRecursive(browser.transform, "SimpleFileBrowserWindow");
        if (window != null)
        {
            Image image = window.GetComponent<Image>();
            if (image != null)
            {
                image.sprite = theme.RoundedRect;
                image.type = Image.Type.Sliced;
                image.color = theme.window;
            }
        }

        StylePanel(browser.transform, "QuickLinks", theme.panel);
        StylePanel(browser.transform, "MidView", theme.panel);
        StylePanel(browser.transform, "BottomView", theme.panel);
    }

    private static void StylePanel(Transform root, string name, Color color)
    {
        Transform target = FindRecursive(root, name);
        if (target == null)
            return;
        Image image = target.GetComponent<Image>();
        if (image != null)
            image.color = color;
    }

    private static Transform FindRecursive(Transform root, string name)
    {
        if (root.name == name)
            return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform result = FindRecursive(root.GetChild(i), name);
            if (result != null)
                return result;
        }
        return null;
    }
}
