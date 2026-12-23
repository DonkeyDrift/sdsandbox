using UnityEngine;
using UnityEngine.UI;

public sealed class DonkeyUIHUD : MonoBehaviour
{
    private DonkeyUITheme theme;

    private void Awake()
    {
        theme = DonkeyUITheme.Instance;
        CanvasScaler scaler = GetComponent<CanvasScaler>();
        if (scaler != null && scaler.uiScaleMode == CanvasScaler.ScaleMode.ConstantPixelSize)
        {
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1600f, 900f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
        }

        ApplyTheme(transform);
        ApplyPanelLayout();
    }

    public static void Refresh(GameObject root)
    {
        if (root == null)
            return;
        DonkeyUIHUD hud = root.GetComponent<DonkeyUIHUD>();
        if (hud == null)
            hud = root.AddComponent<DonkeyUIHUD>();
        else
            hud.ApplyTheme(root.transform);
    }

    private void ApplyTheme(Transform root)
    {
        Text[] labels = root.GetComponentsInChildren<Text>(true);
        foreach (Text label in labels)
        {
            label.font = theme.font;
            if (IsDefaultDarkText(label.color))
                label.color = theme.text;
            if (label.fontSize < 14)
                label.fontSize = 14;
        }

        Image[] images = root.GetComponentsInChildren<Image>(true);
        foreach (Image image in images)
        {
            Color color = image.color;
            bool translucentWhite = color.r > 0.9f && color.g > 0.9f && color.b > 0.9f &&
                                    color.a < 0.95f;
            if (translucentWhite && image.GetComponentInParent<Button>() == null)
            {
                Color panelColor = theme.window;
                panelColor.a = 0.88f;
                image.color = panelColor;
            }
        }

        Button[] buttons = root.GetComponentsInChildren<Button>(true);
        foreach (Button button in buttons)
            StyleButton(button);

        Slider[] sliders = root.GetComponentsInChildren<Slider>(true);
        foreach (Slider slider in sliders)
            StyleSlider(slider);

        Toggle[] toggles = root.GetComponentsInChildren<Toggle>(true);
        foreach (Toggle toggle in toggles)
        {
            ColorBlock colors = toggle.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = theme.accent;
            colors.pressedColor = theme.accent;
            colors.selectedColor = theme.accent;
            colors.disabledColor = theme.disabled;
            toggle.colors = colors;
        }
    }

    private void StyleButton(Button button)
    {
        string buttonName = button.name.ToLowerInvariant();
        Color normal = theme.button;
        if (buttonName.Contains("stop"))
            normal = theme.danger;
        else if (buttonName.Contains("start") || buttonName.Contains("continue"))
            normal = theme.success;
        else if (buttonName.Contains("nn") || buttonName.Contains("network"))
            normal = theme.accent;

        Image target = button.targetGraphic as Image;
        if (target != null)
        {
            target.sprite = theme.RoundedRect;
            target.type = Image.Type.Sliced;
            target.color = Color.white;
        }

        ColorBlock colors = button.colors;
        colors.normalColor = normal;
        colors.highlightedColor = theme.accent;
        colors.pressedColor = theme.accent;
        colors.selectedColor = theme.accent;
        colors.disabledColor = theme.disabled;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.12f;
        button.colors = colors;

        Text[] labels = button.GetComponentsInChildren<Text>(true);
        foreach (Text label in labels)
        {
            label.font = theme.font;
            label.color = theme.text;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 12;
            label.resizeTextMaxSize = 18;
        }
    }

    private void StyleSlider(Slider slider)
    {
        Image background = FindImage(slider.transform, "Background");
        Image fill = FindImage(slider.transform, "Fill");
        Image handle = FindImage(slider.transform, "Handle");
        if (background != null)
            background.color = theme.input;
        if (fill != null)
            fill.color = theme.accent;
        if (handle != null)
        {
            handle.sprite = theme.RoundedRect;
            handle.type = Image.Type.Sliced;
            handle.color = theme.button;
        }

        ColorBlock colors = slider.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = theme.accent;
        colors.pressedColor = theme.accent;
        colors.selectedColor = theme.accent;
        colors.disabledColor = theme.disabled;
        colors.fadeDuration = 0.12f;
        slider.colors = colors;
    }

    private void ApplyPanelLayout()
    {
        Transform menu = FindRecursive(transform, "Panel Menu");
        if (menu != null)
            StyleDriveMenu(menu);

        Transform stop = FindRecursive(transform, "StopPanel");
        if (stop != null)
        {
            RectTransform rect = stop as RectTransform;
            SetFixedRect(rect, new Vector2(1f, 1f), Vector2.zero,
                new Vector2(190f, 60f), new Vector2(1f, 1f));
            Button button = stop.GetComponentInChildren<Button>(true);
            if (button != null)
                DonkeyUIFactory.Stretch(button.GetComponent<RectTransform>());
            Text label = stop.GetComponentInChildren<Text>(true);
            if (label != null)
                label.text = "Stop";
        }

        Transform exit = FindRecursive(transform, "ExitPanel");
        if (exit != null)
        {
            RectTransform rect = exit as RectTransform;
            SetFixedRect(rect, new Vector2(1f, 0f), Vector2.zero,
                new Vector2(210f, 54f), new Vector2(1f, 0f));
            Button button = exit.GetComponentInChildren<Button>(true);
            if (button != null)
                DonkeyUIFactory.Stretch(button.GetComponent<RectTransform>());
            Text label = exit.GetComponentInChildren<Text>(true);
            if (label != null)
            {
                label.text = "Exit to Scenes";
                label.fontSize = 16;
            }
        }

        Transform pid = FindRecursive(transform, "PIDPanel");
        if (pid != null)
        {
            SetFixedRect(pid as RectTransform, new Vector2(0f, 0f), new Vector2(0f, 80f),
                new Vector2(360f, 290f), Vector2.zero);
            StylePanelBackground(pid, 0.94f);
        }

        Transform steering = FindRecursive(transform, "SteeringPanel");
        if (steering != null)
        {
            SetFixedRect(steering as RectTransform, new Vector2(0f, 1f), new Vector2(0f, -80f),
                new Vector2(330f, 120f), new Vector2(0f, 1f));
            StylePanelBackground(steering, 0.88f);
            Text[] steeringLabels = steering.GetComponentsInChildren<Text>(true);
            foreach (Text label in steeringLabels)
            {
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = 12;
                label.resizeTextMaxSize = 22;
            }
        }

        Transform fps = FindRecursive(transform, "FPSPanel");
        if (fps != null)
        {
            SetFixedRect(fps as RectTransform, new Vector2(0f, 1f), Vector2.zero,
                new Vector2(220f, 70f), new Vector2(0f, 1f));
            StylePanelBackground(fps, 0.78f);
        }

        Transform timer = FindRecursive(transform, "TimerPanel");
        if (timer != null)
        {
            SetFixedRect(timer as RectTransform, Vector2.zero, Vector2.zero,
                new Vector2(320f, 70f), Vector2.zero);
            StylePanelBackground(timer, 0.92f);
            string[] buttonNames = { "StartButton", "StopButton", "SplitButton", "ContinueButton" };
            foreach (string buttonName in buttonNames)
            {
                Transform button = FindRecursive(timer, buttonName);
                if (button != null)
                    DonkeyUIFactory.Stretch(button as RectTransform);
            }
        }
    }

    private void StyleDriveMenu(Transform menu)
    {
        RectTransform rect = menu as RectTransform;
        rect.anchorMin = new Vector2(1f, 0f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(1f, 0.5f);
        rect.offsetMin = new Vector2(-340f, 0f);
        rect.offsetMax = Vector2.zero;
        StylePanelBackground(menu, 0.96f);

        VerticalLayoutGroup layout = menu.GetComponent<VerticalLayoutGroup>();
        if (layout != null)
        {
            layout.padding = new RectOffset(16, 16, 16, 16);
            layout.spacing = 10f;
            layout.childControlWidth = true;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
        }

        for (int i = 0; i < menu.childCount; i++)
        {
            Transform child = menu.GetChild(i);
            Button button = child.GetComponent<Button>();
            if (button != null)
            {
                LayoutElement element = child.GetComponent<LayoutElement>();
                if (element == null)
                    element = child.gameObject.AddComponent<LayoutElement>();
                element.minHeight = 44f;
                element.preferredHeight = 48f;
                Text label = child.GetComponentInChildren<Text>(true);
                if (label != null)
                {
                    label.text = DriveButtonLabel(child.name, label.text);
                    label.resizeTextForBestFit = false;
                    label.fontSize = 16;
                }
            }
        }

        MenuHandler handler = FindObjectOfType<MenuHandler>();
        if (handler != null && menu.Find("DriveStatus") == null)
        {
            RectTransform status = DonkeyUIFactory.Rect("DriveStatus", menu);
            LayoutElement statusLayout = status.gameObject.AddComponent<LayoutElement>();
            statusLayout.minHeight = 76f;
            statusLayout.preferredHeight = 76f;

            Text title = DonkeyUIFactory.Text("Title", status, "Drive Controls",
                DonkeyUIElement.Role.AccentText);
            title.fontSize = 20;
            DonkeyUIFactory.Anchor(title.rectTransform, new Vector2(0f, 1f),
                new Vector2(0f, 1f), Vector2.zero, new Vector2(280f, 30f));

            Text mode = DonkeyUIFactory.Text("Mode", status, "Ready",
                DonkeyUIElement.Role.BodyText);
            DonkeyUIFactory.Anchor(mode.rectTransform, new Vector2(0f, 0f),
                Vector2.zero, new Vector2(0f, 8f), new Vector2(190f, 28f));

            Text recording = DonkeyUIFactory.Text("Recording", status, "",
                DonkeyUIElement.Role.MutedText);
            recording.alignment = TextAnchor.MiddleRight;
            recording.fontStyle = FontStyle.Bold;
            DonkeyUIFactory.Anchor(recording.rectTransform, new Vector2(1f, 0f),
                new Vector2(1f, 0f), new Vector2(0f, 8f), new Vector2(80f, 28f));

            status.SetAsFirstSibling();
            handler.BindStatus(mode, recording);
        }
    }

    private void StylePanelBackground(Transform panel, float alpha)
    {
        Image image = panel.GetComponent<Image>();
        if (image == null)
            return;
        image.sprite = theme.RoundedRect;
        image.type = Image.Type.Sliced;
        Color color = theme.window;
        color.a = alpha;
        image.color = color;
    }

    private static string DriveButtonLabel(string objectName, string fallback)
    {
        switch (objectName)
        {
            case "JustDrive_Joystick":
                return "Manual";
            case "ManualTrainingData":
                return "Manual + Record";
            case "JustDrive_PID":
                return "PID";
            case "GenerateTrainingData":
                return "PID + Record";
            case "UseNNetworkSteering":
                return "Neural Network";
            case "Regen Track":
                return "Regenerate Track";
            default:
                return fallback;
        }
    }

    private static bool IsDefaultDarkText(Color color)
    {
        return color.r < 0.35f && color.g < 0.35f && color.b < 0.35f;
    }

    private static Image FindImage(Transform root, string name)
    {
        Transform result = FindRecursive(root, name);
        return result != null ? result.GetComponent<Image>() : null;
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

    private static void SetFixedRect(RectTransform rect, Vector2 anchor, Vector2 position,
        Vector2 size, Vector2 pivot)
    {
        if (rect == null)
            return;
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }
}
