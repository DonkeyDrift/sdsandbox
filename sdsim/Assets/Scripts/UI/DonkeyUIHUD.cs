using UnityEngine;
using UnityEngine.UI;

public sealed class DonkeyUIHUD : MonoBehaviour
{
    private static readonly Color HudText = new Color(0.95f, 0.95f, 0.97f, 1f);
    private static readonly Color HudMuted = new Color(0.78f, 0.80f, 0.84f, 1f);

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
                label.color = HudText;
            if (label.fontSize < 12)
                label.fontSize = 12;
        }

        Image[] images = root.GetComponentsInChildren<Image>(true);
        foreach (Image image in images)
        {
            Color color = image.color;
            bool translucentWhite = color.r > 0.9f && color.g > 0.9f && color.b > 0.9f &&
                                    color.a < 0.95f;
            if (translucentWhite && image.GetComponentInParent<Button>() == null)
                image.color = ChipColor(0.80f);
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
            colors.highlightedColor = Color.white;
            colors.pressedColor = Color.white;
            colors.selectedColor = Color.white;
            colors.disabledColor = Color.white;
            toggle.colors = colors;
        }
    }

    private void StyleButton(Button button)
    {
        string buttonName = button.name.ToLowerInvariant();
        Color normal = new Color(0.23f, 0.24f, 0.27f, 1f);
        if (buttonName.Contains("stop"))
            normal = new Color(0.85f, 0.31f, 0.31f, 1f);
        else if (buttonName.Contains("start") || buttonName.Contains("continue"))
            normal = new Color(0.04f, 0.52f, 1f, 1f);
        else if (buttonName.Contains("nn") || buttonName.Contains("network"))
            normal = new Color(0.04f, 0.52f, 1f, 1f);

        Image target = button.targetGraphic as Image;
        if (target != null)
        {
            target.sprite = theme.RoundedRect;
            target.type = Image.Type.Sliced;
            target.pixelsPerUnitMultiplier = 2f;
            target.color = Color.white;
        }

        ColorBlock colors = button.colors;
        colors.normalColor = normal;
        colors.highlightedColor = Color.Lerp(normal, Color.white, 0.12f);
        colors.pressedColor = Color.Lerp(normal, Color.black, 0.18f);
        colors.selectedColor = normal;
        colors.disabledColor = new Color(0.22f, 0.23f, 0.26f, 1f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        if (target != null)
            target.CrossFadeColor(button.interactable ? colors.normalColor : colors.disabledColor,
                0f, true, true);

        Text[] labels = button.GetComponentsInChildren<Text>(true);
        foreach (Text label in labels)
        {
            label.font = theme.font;
            label.fontStyle = FontStyle.Normal;
            label.color = Color.white;
            label.resizeTextForBestFit = false;
            label.fontSize = 14;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Truncate;
        }
    }

    private void StyleSlider(Slider slider)
    {
        Image background = FindImage(slider.transform, "Background");
        Image fill = FindImage(slider.transform, "Fill");
        Image handle = FindImage(slider.transform, "Handle");
        if (background != null)
            background.color = new Color(0.24f, 0.25f, 0.29f, 1f);
        if (fill != null)
            fill.color = theme.accent;
        if (handle != null)
        {
            handle.sprite = DonkeyUIFactory.CircleSprite();
            handle.type = Image.Type.Simple;
            handle.color = Color.white;
        }

        ColorBlock colors = slider.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = Color.white;
        colors.pressedColor = Color.white;
        colors.selectedColor = Color.white;
        colors.disabledColor = theme.disabled;
        colors.fadeDuration = 0f;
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
            StylePanelBackground(stop, 0f);
            if (stop.GetComponent<Image>() != null) stop.GetComponent<Image>().raycastTarget = false;
            RectTransform rect = stop as RectTransform;
            if (rect != null)
            {
                if (rect.parent != null && rect.parent.GetComponent<LayoutGroup>() != null)
                    SetLayoutHeight(rect, 36f);
                else
                    SetFixedRect(rect, new Vector2(1f, 1f), new Vector2(-22f, -22f),
                        new Vector2(96f, 34f), new Vector2(1f, 1f));
            }
            Button button = stop.GetComponentInChildren<Button>(true);
            if (button != null)
            {
                StyleButton(button);
                if (button.transform.parent == stop)
                    DonkeyUIFactory.Stretch(button.GetComponent<RectTransform>(), 2f, 2f, 2f, 2f);
            }
            Text label = stop.GetComponentInChildren<Text>(true);
            if (label != null)
            {
                label.text = DonkeyStrings.Get("Stop");
                label.fontSize = 14;
            }
        }

        Transform exit = FindRecursive(transform, "ExitPanel");
        if (exit != null)
        {
            StylePanelBackground(exit, 0f);
            if (exit.GetComponent<Image>() != null) exit.GetComponent<Image>().raycastTarget = false;
            RectTransform rect = exit as RectTransform;
            if (rect != null)
            {
                if (rect.parent != null && rect.parent.GetComponent<LayoutGroup>() != null)
                    SetLayoutHeight(rect, 36f);
                else
                    SetFixedRect(rect, new Vector2(1f, 0f), new Vector2(-22f, 22f),
                        new Vector2(152f, 36f), new Vector2(1f, 0f));
            }
            Button button = exit.GetComponentInChildren<Button>(true);
            if (button != null)
            {
                StyleButton(button);
                if (button.transform.parent == exit)
                    DonkeyUIFactory.Stretch(button.GetComponent<RectTransform>(), 2f, 2f, 2f, 2f);
            }
            Text label = exit.GetComponentInChildren<Text>(true);
            if (label != null)
            {
                label.text = DonkeyStrings.Get("ExitToScenes");
                label.fontSize = 14;
            }
        }

        Transform pid = FindRecursive(transform, "PIDPanel");
        if (pid != null)
        {
            SetFixedRect(pid as RectTransform, new Vector2(0f, 0f), new Vector2(22f, 74f),
                new Vector2(250f, 210f), Vector2.zero);
            StylePanelBackground(pid, 0.80f);
            LayoutTextsInside(pid, 250f, 210f, 12f, 10f, 13);
        }

        Transform steering = FindRecursive(transform, "SteeringPanel");
        if (steering != null)
        {
            SetFixedRect(steering as RectTransform, new Vector2(0f, 1f), new Vector2(22f, -120f),
                new Vector2(196f, 96f), new Vector2(0f, 1f));
            StylePanelBackground(steering, 0.80f);
            LayoutTextsInside(steering, 196f, 96f, 12f, 8f, 13);
        }

        Transform fps = FindRecursive(transform, "FPSPanel");
        if (fps != null)
        {
            SetFixedRect(fps as RectTransform, new Vector2(0f, 1f), new Vector2(22f, -60f),
                new Vector2(196f, 50f), new Vector2(0f, 1f));
            StylePanelBackground(fps, 0.80f);
            LayoutTextsInside(fps, 196f, 50f, 12f, 6f, 13);
        }

        Transform timer = FindRecursive(transform, "TimerPanel");
        if (timer != null)
        {
            SetFixedRect(timer as RectTransform, Vector2.zero, new Vector2(22f, 20f),
                new Vector2(216f, 42f), Vector2.zero);
            StylePanelBackground(timer, 0f);
            if (timer.GetComponent<Image>() != null) timer.GetComponent<Image>().raycastTarget = false;
            string[] buttonNames = { "StartButton", "StopButton", "SplitButton", "ContinueButton" };
            foreach (string buttonName in buttonNames)
            {
                Transform button = FindRecursive(timer, buttonName);
                if (button != null)
                {
                    DonkeyUIFactory.Stretch(button as RectTransform, 2f, 2f, 2f, 2f);
                    Button b = button.GetComponent<Button>();
                    if (b != null)
                        StyleButton(b);
                }
            }
        }
    }

    private void StyleDriveMenu(Transform menu)
    {
        RectTransform rect = menu as RectTransform;
        rect.anchorMin = new Vector2(1f, 0f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(1f, 0.5f);
        rect.offsetMin = new Vector2(-294f, 22f);
        rect.offsetMax = new Vector2(-22f, -22f);
        StylePanelBackground(menu, 0.84f);

        VerticalLayoutGroup layout = menu.GetComponent<VerticalLayoutGroup>();
        if (layout != null)
        {
            layout.enabled = true;
            layout.padding = new RectOffset(14, 14, 14, 14);
            layout.spacing = 8f;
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
                StyleButton(button);
                LayoutElement element = child.GetComponent<LayoutElement>();
                if (element == null)
                    element = child.gameObject.AddComponent<LayoutElement>();
                element.minHeight = 34f;
                element.preferredHeight = 34f;
                Text label = child.GetComponentInChildren<Text>(true);
                if (label != null)
                {
                    label.text = DriveButtonLabel(child.name, label.text);
                    label.resizeTextForBestFit = false;
                    label.fontSize = 14;
                }
            }
        }

        MenuHandler handler = FindObjectOfType<MenuHandler>();
        if (handler != null && menu.Find("DriveStatus") == null)
        {
            RectTransform status = DonkeyUIFactory.Rect("DriveStatus", menu);
            LayoutElement statusLayout = status.gameObject.AddComponent<LayoutElement>();
            statusLayout.minHeight = 56f;
            statusLayout.preferredHeight = 56f;

            Text title = DonkeyUIFactory.Text("Title", status, DonkeyStrings.Get("DriveControls"),
                DonkeyUIElement.Role.BodyText);
            title.fontSize = 14;
            title.fontStyle = FontStyle.Bold;
            title.color = HudText;
            DonkeyUIFactory.Anchor(title.rectTransform, new Vector2(0f, 1f),
                new Vector2(0f, 1f), Vector2.zero, new Vector2(240f, 24f));

            Text mode = DonkeyUIFactory.Text("Mode", status, "Ready",
                DonkeyUIElement.Role.BodyText);
            mode.fontSize = 13;
            mode.color = HudMuted;
            DonkeyUIFactory.Anchor(mode.rectTransform, new Vector2(0f, 0f),
                Vector2.zero, new Vector2(0f, 2f), new Vector2(170f, 22f));

            Text recording = DonkeyUIFactory.Text("Recording", status, "",
                DonkeyUIElement.Role.BodyText);
            recording.fontSize = 12;
            recording.color = new Color(1f, 0.42f, 0.38f, 1f);
            recording.alignment = TextAnchor.MiddleRight;
            DonkeyUIFactory.Anchor(recording.rectTransform, new Vector2(1f, 0f),
                new Vector2(1f, 0f), new Vector2(0f, 2f), new Vector2(80f, 22f));

            status.SetAsFirstSibling();
            handler.BindStatus(mode, recording);
        }
    }

    private static void LayoutTextsInside(Transform panel, float width, float height,
        float padX, float padY, int fontSize)
    {
        if (panel == null)
            return;
        LayoutGroup group = panel.GetComponent<LayoutGroup>();
        if (group != null)
            group.enabled = false;
        ContentSizeFitter fitter = panel.GetComponent<ContentSizeFitter>();
        if (fitter != null)
            fitter.enabled = false;

        int count = 0;
        for (int i = 0; i < panel.childCount; i++)
        {
            if (panel.GetChild(i).GetComponent<Text>() != null)
                count++;
        }
        if (count == 0)
            return;

        float rowH = (height - padY * 2f) / count;
        int index = 0;
        for (int i = 0; i < panel.childCount; i++)
        {
            Text label = panel.GetChild(i).GetComponent<Text>();
            if (label == null)
                continue;
            label.font = DonkeyUITheme.Instance.font;
            label.fontSize = index == 0 && count <= 2 ? fontSize + 1 : fontSize;
            label.fontStyle = FontStyle.Normal;
            label.color = index == 0 || count > 2 ? HudText : HudMuted;
            label.alignment = TextAnchor.MiddleLeft;
            label.resizeTextForBestFit = false;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Truncate;

            RectTransform rt = label.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.offsetMin = new Vector2(padX, -(padY + (index + 1) * rowH - 1f));
            rt.offsetMax = new Vector2(-padX, -(padY + index * rowH));
            index++;
        }
    }

    private static void SetLayoutHeight(RectTransform rect, float height)
    {
        LayoutElement element = rect.GetComponent<LayoutElement>();
        if (element == null)
            element = rect.gameObject.AddComponent<LayoutElement>();
        element.minHeight = height;
        element.preferredHeight = height;
    }

    private static Color ChipColor(float alpha)
    {
        return new Color(0.10f, 0.11f, 0.13f, alpha);
    }

    private void StylePanelBackground(Transform panel, float alpha)
    {
        Image image = panel.GetComponent<Image>();
        if (image == null)
            return;
        image.sprite = theme.RoundedRect;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = 2f;
        image.color = ChipColor(alpha);
    }

    private static string DriveButtonLabel(string objectName, string fallback)
    {
        switch (objectName)
        {
            case "JustDrive_Joystick":
                return DonkeyStrings.Get("Manual");
            case "ManualTrainingData":
                return DonkeyStrings.Get("ManualRecord");
            case "JustDrive_PID":
                return "PID";
            case "GenerateTrainingData":
                return DonkeyStrings.Get("PidRecord");
            case "UseNNetworkSteering":
                return DonkeyStrings.Get("NeuralNetwork");
            case "Regen Track":
                return DonkeyStrings.Get("RegenerateTrack");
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
        LayoutGroup parentGroup = rect.parent != null
            ? rect.parent.GetComponent<LayoutGroup>()
            : null;
        if (parentGroup != null && parentGroup.enabled)
        {
            SetLayoutHeight(rect, size.y);
            return;
        }
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }
}
