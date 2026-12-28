using System;
using System.Collections.Generic;
using SimpleFileBrowser;
using UnityEngine;
using UnityEngine.UI;

public sealed class SettingsPanelUI : MonoBehaviour
{
    private const float MaxFormWidth = 680f;

    private sealed class SegmentItem
    {
        public string mode;
        public Image image;
        public Text label;
    }

    private sealed class Draft
    {
        public string port;
        public string privatePort;
        public string fps;
        public string timeScale;
        public string timeOut;
        public string maxSplitScreen;
        public string privateKey;
        public string seed;
        public string kp;
        public string kd;
        public string ki;
        public string logPath;
        public string theme;
        public string language;
        public bool generateTrees;
        public bool generateRandomCones;
        public bool randomLight;
        public bool useSeed;
        public bool extendedTelemetry;
        public bool raceCameras;
        public bool overheadCamera;
        public bool drawLidar;
        public bool paceCar;
        public bool manualDriving;
        public bool glassSidebar;
    }

    private GlobalStateEditor settings;
    private MainMenuUI mainMenu;
    private readonly List<Action> refreshers = new List<Action>();
    private readonly List<Action> textRefreshers = new List<Action>();
    private readonly List<Text> normalLabels = new List<Text>();
    private readonly List<Text> mutedLabels = new List<Text>();
    private readonly List<InputField> inputFields = new List<InputField>();
    private readonly List<Image> hairlines = new List<Image>();
    private readonly List<MacPopupButton> dropdowns = new List<MacPopupButton>();
    private readonly List<NativeSwitch> switches = new List<NativeSwitch>();
    private readonly List<KeyValuePair<Button, DonkeyUIElement.Role>> pushButtons =
        new List<KeyValuePair<Button, DonkeyUIElement.Role>>();
    private readonly List<SegmentItem> segments = new List<SegmentItem>();
    private Image segmentContainer;
    private Image barBackground;
    private RectTransform viewportRect;
    private RectTransform contentRect;
    private RectTransform barContentRect;
    private RectTransform titleRect;

    private readonly Draft draft = new Draft();
    private GameObject paceOptions;
    private GameObject pidOptions;
    private GameObject seedRow;
    private GameObject glassSidebarRow;
    private InputField privateKeyInput;
    private Button showKeyButton;
    private Button updateButton;
    private Button applyButton;
    private Text applyLabel;
    private Text logPathValue;
    private Text versionValue;
    private Text dirtyLabel;
    private bool showPrivateKey;
    private bool dirty;
    private bool built;

    public void Build(GlobalStateEditor settingsSource, SceneLoader loader, MainMenuUI menu)
    {
        if (built)
            return;
        built = true;
        settings = settingsSource;
        mainMenu = menu;

        DonkeyUITheme.Changed += OnThemeChanged;

        titleRect = DonkeyUIFactory.Text("Settings Title", transform,
            DonkeyStrings.Get("Settings"), DonkeyUIElement.Role.TitleText).rectTransform;
        Text titleLabel = titleRect.GetComponent<Text>();
        titleLabel.fontSize = 22;
        titleLabel.alignment = TextAnchor.MiddleLeft;
        titleLabel.raycastTarget = false;
        titleRect.anchorMin = new Vector2(0.5f, 1f);
        titleRect.anchorMax = new Vector2(0.5f, 1f);
        titleRect.pivot = new Vector2(0f, 1f);
        titleRect.sizeDelta = new Vector2(MaxFormWidth, 34f);
        normalLabels.Add(titleLabel);
        textRefreshers.Add(() => titleLabel.text = DonkeyStrings.Get("Settings"));

        if (settings == null)
        {
            Text missing = DonkeyUIFactory.Text("Missing Settings", transform,
                "Settings controller is unavailable.", DonkeyUIElement.Role.MutedText);
            DonkeyUIFactory.Anchor(missing.rectTransform, new Vector2(0f, 1f),
                new Vector2(0f, 1f), new Vector2(28f, -80f), new Vector2(600f, 44f));
            return;
        }

        CaptureDraft();

        Image viewportImage = DonkeyUIFactory.PlainImage("Settings Scroll", transform);
        MakeSquare(viewportImage);
        viewportImage.color = new Color(1f, 1f, 1f, 0f);
        viewportRect = viewportImage.rectTransform;
        DonkeyUIFactory.Stretch(viewportRect, 20f, 70f, 20f, 62f);
        viewportImage.raycastTarget = true;
        viewportRect.gameObject.AddComponent<RectMask2D>();

        contentRect = DonkeyUIFactory.Rect("Settings Content", viewportRect);
        contentRect.anchorMin = new Vector2(0.5f, 1f);
        contentRect.anchorMax = new Vector2(0.5f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.anchoredPosition = Vector2.zero;
        contentRect.sizeDelta = new Vector2(MaxFormWidth, 0f);
        DonkeyUIFactory.Vertical(contentRect, 0, 12);
        DonkeyUIFactory.FitContent(contentRect);

        ScrollRect scroll = viewportRect.gameObject.AddComponent<ScrollRect>();
        scroll.content = contentRect;
        scroll.viewport = viewportRect;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.inertia = false;
        scroll.scrollSensitivity = 28f;
        scroll.verticalNormalizedPosition = 1f;

        BuildAppearance(contentRect);
        BuildConnection(contentRect);
        BuildPerformance(contentRect);
        BuildWorld(contentRect);
        BuildDriving(contentRect);
        BuildStorage(contentRect);
        BuildApplyBar(transform);
        Refresh();
        ApplyThemeColors();
    }

    private void BuildAppearance(Transform parent)
    {
        Transform section = Section(parent, "Appearance");

        RectTransform row = Row(section, "Theme Row");
        Text label = RowLabel(row, "Theme");
        textRefreshers.Add(() => label.text = DonkeyStrings.Get("Theme"));
        AddLayout(label.gameObject, 180f, 1f);
        BuildThemeSegmented(row);

        string[] langOptions = { "auto", "en", "zh" };
        AddDropdownRow(section, "Language", "Language", langOptions,
            190f, () => draft.language, value => { draft.language = value; MarkDirty(); },
            LanguageLabel);

        if (MacVibrancyWindow.IsSupported)
        {
            glassSidebarRow = AddToggleRow(section, "FrostedSidebar", () => draft.glassSidebar,
                value => { draft.glassSidebar = value; MarkDirty(); }).gameObject;
        }
    }

    private static string LanguageLabel(string value)
    {
        if (value == "en")
            return "English";
        if (value == "zh")
            return "简体中文";
        return DonkeyStrings.Get("Auto");
    }

    private static string ThemeLabel(string mode)
    {
        if (mode == "light")
            return DonkeyStrings.Get("Light");
        if (mode == "dark")
            return DonkeyStrings.Get("Dark");
        return DonkeyStrings.Get("Auto");
    }

    private void BuildThemeSegmented(Transform row)
    {
        Image container = DonkeyUIFactory.PlainImage("Theme Segmented", row);
        segmentContainer = container;
        container.color = DonkeyUITheme.Instance.segmentBg;
        container.raycastTarget = true;
        HorizontalLayoutGroup layout = container.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(2, 2, 2, 2);
        layout.spacing = 2;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = true;

        LayoutElement layoutElement = container.gameObject.AddComponent<LayoutElement>();
        layoutElement.minWidth = 240f;
        layoutElement.preferredWidth = 250f;
        layoutElement.minHeight = 28f;
        layoutElement.preferredHeight = 30f;
        layoutElement.flexibleWidth = 0f;

        string[] modes = { "auto", "light", "dark" };
        foreach (string mode in modes)
        {
            string capturedMode = mode;
            Image segImage = DonkeyUIFactory.PlainImage("Segment " + mode, container.rectTransform);
            segImage.pixelsPerUnitMultiplier = 2.4f;
            segImage.raycastTarget = true;
            Button segButton = segImage.gameObject.AddComponent<Button>();
            segButton.transition = Selectable.Transition.None;
            segButton.targetGraphic = segImage;
            segButton.navigation = new Navigation { mode = Navigation.Mode.None };

            Text segLabel = DonkeyUIFactory.Text("Text", segImage.rectTransform,
                ThemeLabel(capturedMode), DonkeyUIElement.Role.BodyText);
            DonkeyUIFactory.Stretch(segLabel.rectTransform);
            segLabel.alignment = TextAnchor.MiddleCenter;
            segLabel.fontSize = 13;
            segLabel.fontStyle = FontStyle.Normal;
            segLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            segLabel.raycastTarget = false;

            segButton.onClick.AddListener(() =>
            {
                draft.theme = capturedMode;
                RefreshSegmentVisuals();
                MarkDirty();
            });
            segments.Add(new SegmentItem { mode = mode, image = segImage, label = segLabel });
        }
        RefreshSegmentVisuals();
    }

    private void RefreshSegmentVisuals()
    {
        DonkeyUITheme theme = DonkeyUITheme.Instance;
        if (segmentContainer != null)
            segmentContainer.color = theme.segmentBg;
        foreach (SegmentItem item in segments)
        {
            bool active = item.mode == draft.theme;
            item.image.color = active ? theme.segmentActive : Color.clear;
            item.label.color = active ? theme.text : theme.mutedText;
            item.label.font = theme.font;
            item.label.text = ThemeLabel(item.mode);
        }
    }

    private void BuildConnection(Transform parent)
    {
        Transform section = Section(parent, "Connection");
        AddTextRow(section, "PublicPort", () => draft.port,
            value => { draft.port = value; MarkDirty(); });
        AddTextRow(section, "PrivatePort", () => draft.privatePort,
            value => { draft.privatePort = value; MarkDirty(); });
        AddPrivateKeyRow(section);
    }

    private void BuildPerformance(Transform parent)
    {
        Transform section = Section(parent, "Performance");
        AddDropdownRow(section, "FpsLimit", "FPS limit",
            new[] { "30", "60", "90", "120", "144", "240" },
            150f, () => draft.fps, value => { draft.fps = value; MarkDirty(); }, null);
        AddDropdownRow(section, "TimeScale", "Time scale",
            new[] { "0.25", "0.5", "1", "1.5", "2" },
            150f, () => draft.timeScale, value => { draft.timeScale = value; MarkDirty(); }, null);
        AddDropdownRow(section, "Timeout", "Timeout (seconds)",
            new[] { "30", "60", "120", "180", "300", "600" },
            150f, () => draft.timeOut, value => { draft.timeOut = value; MarkDirty(); }, null);
        AddDropdownRow(section, "MaxSplit", "Max split screen",
            new[] { "1", "2", "3", "4", "6", "8" },
            150f, () => draft.maxSplitScreen, value => { draft.maxSplitScreen = value; MarkDirty(); }, null);
    }

    private void BuildWorld(Transform parent)
    {
        Transform section = Section(parent, "WorldGen");
        AddToggleRow(section, "GenTrees", () => draft.generateTrees,
            value => { draft.generateTrees = value; MarkDirty(); });
        AddToggleRow(section, "GenCones", () => draft.generateRandomCones,
            value => { draft.generateRandomCones = value; MarkDirty(); });
        AddToggleRow(section, "RandomLight", () => draft.randomLight,
            value => { draft.randomLight = value; MarkDirty(); });
        AddToggleRow(section, "UseSeed", () => draft.useSeed,
            value => { draft.useSeed = value; MarkDirty(); UpdateConditionalRows(); });
        seedRow = AddTextRow(section, "Seed", () => draft.seed,
            value => { draft.seed = value; MarkDirty(); }).gameObject;
    }

    private void BuildDriving(Transform parent)
    {
        Transform section = Section(parent, "DrivingTelemetry");
        AddToggleRow(section, "ExtTelemetry", () => draft.extendedTelemetry,
            value => { draft.extendedTelemetry = value; MarkDirty(); });
        AddToggleRow(section, "RaceCameras", () => draft.raceCameras,
            value => { draft.raceCameras = value; MarkDirty(); });
        AddToggleRow(section, "OverheadCam", () => draft.overheadCamera,
            value => { draft.overheadCamera = value; MarkDirty(); });
        AddToggleRow(section, "DrawLidar", () => draft.drawLidar,
            value => { draft.drawLidar = value; MarkDirty(); });
        AddToggleRow(section, "PaceCar", () => draft.paceCar,
            value => { draft.paceCar = value; MarkDirty(); UpdateConditionalRows(); });

        paceOptions = DonkeyUIFactory.Rect("Pace Options", section).gameObject;
        DonkeyUIFactory.Vertical(paceOptions.GetComponent<RectTransform>(), 0, 0);
        DonkeyUIFactory.FitContent(paceOptions.GetComponent<RectTransform>());
        AddLayout(paceOptions, 0f, 1f, 0f, 0f);
        AddToggleRow(paceOptions.transform, "ManualDriving", () => draft.manualDriving,
            value => { draft.manualDriving = value; MarkDirty(); UpdateConditionalRows(); });

        pidOptions = DonkeyUIFactory.Rect("PID Options", paceOptions.transform).gameObject;
        DonkeyUIFactory.Vertical(pidOptions.GetComponent<RectTransform>(), 0, 0);
        DonkeyUIFactory.FitContent(pidOptions.GetComponent<RectTransform>());
        AddLayout(pidOptions, 0f, 1f, 0f, 0f);
        AddTextRow(pidOptions.transform, "PID Kp", () => draft.kp,
            value => { draft.kp = value; MarkDirty(); }, "PID Kp");
        AddTextRow(pidOptions.transform, "PID Kd", () => draft.kd,
            value => { draft.kd = value; MarkDirty(); }, "PID Kd");
        AddTextRow(pidOptions.transform, "PID Ki", () => draft.ki,
            value => { draft.ki = value; MarkDirty(); }, "PID Ki");
    }

    private void BuildStorage(Transform parent)
    {
        Transform section = Section(parent, "StorageSystem");
        RectTransform row = Row(section, "Log Directory Row");
        Text label = RowLabel(row, "LogDir");
        AddLayout(label.gameObject, 180f, 1f);
        logPathValue = DonkeyUIFactory.Text("Log Path Value", row, draft.logPath,
            DonkeyUIElement.Role.MutedText);
        logPathValue.alignment = TextAnchor.MiddleRight;
        logPathValue.horizontalOverflow = HorizontalWrapMode.Overflow;
        logPathValue.raycastTarget = false;
        mutedLabels.Add(logPathValue);
        AddLayout(logPathValue.gameObject, 120f, 1f);
        Button browse = MakePushButton(row, "Browse", "Browse",
            DonkeyUIElement.Role.SecondaryButton, 74f);
        browse.onClick.AddListener(BrowseLogDirectory);

        RectTransform versionRow = Row(section, "Version Row");
        Text versionLabel = RowLabel(versionRow, "Version");
        AddLayout(versionLabel.gameObject, 180f, 1f);
        versionValue = DonkeyUIFactory.Text("Version Value", versionRow, GlobalState.version,
            DonkeyUIElement.Role.MutedText);
        versionValue.alignment = TextAnchor.MiddleRight;
        versionValue.horizontalOverflow = HorizontalWrapMode.Overflow;
        versionValue.raycastTarget = false;
        mutedLabels.Add(versionValue);
        AddLayout(versionValue.gameObject, 200f, 1f);
        updateButton = MakePushButton(versionRow, "Download Update", "DownloadUpdate",
            DonkeyUIElement.Role.PrimaryButton, 150f);
        updateButton.onClick.AddListener(() => settings.OpenLatestVersion());
    }

    private void BuildApplyBar(Transform parent)
    {
        RectTransform bar = DonkeyUIFactory.Rect("Save Bar", parent);
        bar.anchorMin = Vector2.zero;
        bar.anchorMax = new Vector2(1f, 0f);
        bar.pivot = Vector2.zero;
        bar.offsetMin = Vector2.zero;
        bar.offsetMax = new Vector2(0f, 70f);

        bar.gameObject.AddComponent<CanvasRenderer>();
        barBackground = bar.gameObject.AddComponent<Image>();
        barBackground.color = DonkeyUITheme.Instance.contentSurface;
        barBackground.raycastTarget = false;
        MakeSquare(barBackground);

        Image topLine = DonkeyUIFactory.PlainImage("Save Bar Divider", bar);
        MakeSquare(topLine);
        topLine.color = DonkeyUITheme.Instance.hairline;
        topLine.raycastTarget = false;
        hairlines.Add(topLine);
        RectTransform lineRect = topLine.rectTransform;
        lineRect.anchorMin = new Vector2(0f, 1f);
        lineRect.anchorMax = Vector2.one;
        lineRect.offsetMin = Vector2.zero;
        lineRect.offsetMax = Vector2.zero;

        barContentRect = DonkeyUIFactory.Rect("Save Bar Content", bar);
        barContentRect.anchorMin = new Vector2(0.5f, 0f);
        barContentRect.anchorMax = new Vector2(0.5f, 0f);
        barContentRect.pivot = new Vector2(0.5f, 0f);
        barContentRect.anchoredPosition = Vector2.zero;
        barContentRect.sizeDelta = new Vector2(MaxFormWidth, 70f);

        applyButton = MakePushButton(barContentRect, "Save Settings", "Save",
            DonkeyUIElement.Role.PrimaryButton, 100f);
        DonkeyUIFactory.Anchor(applyButton.GetComponent<RectTransform>(), new Vector2(1f, 0.5f),
            new Vector2(1f, 0.5f), Vector2.zero, new Vector2(100f, 32f));
        applyLabel = applyButton.GetComponentInChildren<Text>();
        applyButton.onClick.AddListener(ApplyChanges);

        dirtyLabel = DonkeyUIFactory.Text("Unsaved Notice", barContentRect,
            DonkeyStrings.Get("UnsavedHint"), DonkeyUIElement.Role.MutedText);
        DonkeyUIFactory.Anchor(dirtyLabel.rectTransform, new Vector2(1f, 0.5f),
            new Vector2(1f, 0.5f), new Vector2(-114f, 0f), new Vector2(440f, 30f));
        dirtyLabel.alignment = TextAnchor.MiddleRight;
        dirtyLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
        dirtyLabel.raycastTarget = false;
        mutedLabels.Add(dirtyLabel);
        textRefreshers.Add(() => dirtyLabel.text = DonkeyStrings.Get("UnsavedHint"));
    }

    private void BrowseLogDirectory()
    {
        FileBrowser.ShowLoadDialog(path =>
        {
            draft.logPath = path;
            if (logPathValue != null)
                logPathValue.text = path;
            MarkDirty();
        }, () => { }, true, null, "Select Log Folder", "Select");
        DonkeyUIFileBrowser.Apply(FindObjectOfType<FileBrowser>());
    }

    private void AddPrivateKeyRow(Transform parent)
    {
        RectTransform row = Row(parent, "Private Key Row");
        Text label = RowLabel(row, "PrivateKey");
        AddLayout(label.gameObject, 180f, 1f);
        privateKeyInput = AddInput(row, draft.privateKey,
            value => { draft.privateKey = value; MarkDirty(); });
        AddLayout(privateKeyInput.gameObject, 180f, 0f);
        privateKeyInput.contentType = InputField.ContentType.Password;

        showKeyButton = MakePushButton(row, "Show Key", "Show",
            DonkeyUIElement.Role.SecondaryButton, 60f);
        showKeyButton.onClick.AddListener(() =>
        {
            showPrivateKey = !showPrivateKey;
            UpdatePrivateKeyVisibility();
        });

        Button randomize = MakePushButton(row, "Randomize Key", "Randomize",
            DonkeyUIElement.Role.SecondaryButton, 92f);
        randomize.onClick.AddListener(() =>
        {
            draft.privateKey = UnityEngine.Random.Range(10000000, 99999999).ToString();
            privateKeyInput.SetTextWithoutNotify(draft.privateKey);
            MarkDirty();
        });
        refreshers.Add(() => privateKeyInput.SetTextWithoutNotify(draft.privateKey));
    }

    private Transform Section(Transform parent, string key)
    {
        RectTransform rect = DonkeyUIFactory.Rect(key + " Section", parent);
        DonkeyUIFactory.Vertical(rect, 0, 0);
        DonkeyUIFactory.FitContent(rect);
        AddLayout(rect.gameObject, 0f, 1f);

        Text heading = DonkeyUIFactory.Text("Heading", rect, DonkeyStrings.Get(key),
            DonkeyUIElement.Role.MutedText);
        heading.fontSize = 12;
        heading.fontStyle = FontStyle.Bold;
        heading.color = DonkeyUITheme.Instance.mutedText;
        heading.alignment = TextAnchor.LowerLeft;
        heading.raycastTarget = false;
        mutedLabels.Add(heading);
        textRefreshers.Add(() => heading.text = DonkeyStrings.Get(key));
        AddLayout(heading.gameObject, 0f, 1f, 30f, 30f);
        return rect;
    }

    private RectTransform AddTextRow(Transform parent, string key, Func<string> getter,
        Action<string> setter, string literalLabel = null)
    {
        RectTransform row = Row(parent, key + " Row");
        Text caption = RowLabel(row, key, literalLabel);
        AddLayout(caption.gameObject, 180f, 1f);
        InputField input = AddInput(row, getter(), setter);
        AddLayout(input.gameObject, 180f, 0f);
        refreshers.Add(() => input.SetTextWithoutNotify(getter()));
        return row;
    }

    private RectTransform AddDropdownRow(Transform parent, string key, string objectLabel,
        string[] options, float width, Func<string> getter, Action<string> setter,
        Func<string, string> labelFor)
    {
        RectTransform row = Row(parent, objectLabel + " Row");
        Text caption = RowLabel(row, key);
        AddLayout(caption.gameObject, 180f, 1f);
        MacPopupButton dropdown = MacPopupButton.Create(row, objectLabel + " Dropdown",
            options, getter, setter, labelFor);
        LayoutElement dl = dropdown.GetComponent<LayoutElement>();
        if (dl != null)
            dl.preferredWidth = width;
        dropdowns.Add(dropdown);
        refreshers.Add(dropdown.RefreshLabel);
        return row;
    }

    private RectTransform AddToggleRow(Transform parent, string key, Func<bool> getter,
        Action<bool> setter)
    {
        RectTransform row = Row(parent, key + " Row");
        Text caption = RowLabel(row, key);
        AddLayout(caption.gameObject, 180f, 1f);

        NativeSwitch control = NativeSwitch.Create(row, key + " Switch", getter());
        control.Toggle.onValueChanged.AddListener(value => setter(value));
        switches.Add(control);
        refreshers.Add(() => control.SetIsOnWithoutNotify(getter()));
        return row;
    }

    private InputField AddInput(Transform parent, string value, Action<string> setter)
    {
        Image background = DonkeyUIFactory.PlainImage("Input", parent);
        background.color = DonkeyUITheme.Instance.input;
        Outline outline = background.gameObject.AddComponent<Outline>();
        outline.effectColor = DonkeyUITheme.Instance.inputBorder;
        outline.effectDistance = new Vector2(1f, 1f);

        InputField input = background.gameObject.AddComponent<InputField>();
        input.targetGraphic = background;
        input.navigation = new Navigation { mode = Navigation.Mode.None };
        input.lineType = InputField.LineType.SingleLine;
        ColorBlock colors = input.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = Color.white;
        colors.pressedColor = Color.white;
        colors.selectedColor = Color.white;
        colors.disabledColor = Color.white;
        colors.fadeDuration = 0f;
        input.colors = colors;
        input.selectionColor = new Color(0.04f, 0.52f, 1f, 0.35f);

        Text entry = DonkeyUIFactory.Text("Text", background.rectTransform, "");
        DonkeyUIFactory.Stretch(entry.rectTransform, 10f, 0f, 10f, 0f);
        entry.alignment = TextAnchor.MiddleLeft;
        entry.fontSize = 14;
        entry.supportRichText = false;
        entry.raycastTarget = false;
        entry.verticalOverflow = VerticalWrapMode.Truncate;
        entry.color = DonkeyUITheme.Instance.text;
        normalLabels.Add(entry);
        input.textComponent = entry;
        input.text = value;
        input.onValueChanged.AddListener(v => setter(v));
        inputFields.Add(input);
        return input;
    }

    private Button MakePushButton(Transform parent, string name, string textKey,
        DonkeyUIElement.Role role, float width)
    {
        string initialText = LocalizedKeyOrLiteral(textKey);
        Button button = DonkeyUIFactory.Button(name, parent, initialText, role);
        AddLayout(button.gameObject, width, 0f, 30f, 28f);
        LayoutElement el = button.GetComponent<LayoutElement>();
        if (el != null)
            el.flexibleHeight = 0f;
        pushButtons.Add(new KeyValuePair<Button, DonkeyUIElement.Role>(button, role));
        Text label = button.GetComponentInChildren<Text>(true);
        if (label != null && IsLocalizationKey(textKey))
            textRefreshers.Add(() => label.text = DonkeyStrings.Get(textKey));
        return button;
    }

    private static bool IsLocalizationKey(string value)
    {
        switch (value)
        {
            case "Browse":
            case "Save":
            case "Show":
            case "DownloadUpdate":
            case "Randomize":
                return true;
            default:
                return false;
        }
    }

    private static string LocalizedKeyOrLiteral(string value)
    {
        return IsLocalizationKey(value) ? DonkeyStrings.Get(value) : value;
    }

    private RectTransform Row(Transform parent, string name)
    {
        RectTransform row = DonkeyUIFactory.Rect(name, parent);
        HorizontalLayoutGroup layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 10f;
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        AddLayout(row.gameObject, 0f, 1f, 38f, 38f);

        Image divider = DonkeyUIFactory.PlainImage("Divider", row);
        MakeSquare(divider);
        divider.color = DonkeyUITheme.Instance.hairline;
        divider.raycastTarget = false;
        LayoutElement dividerLayout = divider.gameObject.AddComponent<LayoutElement>();
        dividerLayout.ignoreLayout = true;
        RectTransform dRect = divider.rectTransform;
        dRect.anchorMin = Vector2.zero;
        dRect.anchorMax = new Vector2(1f, 0f);
        dRect.pivot = Vector2.zero;
        dRect.offsetMin = new Vector2(0f, 0f);
        dRect.offsetMax = new Vector2(0f, 1f);
        hairlines.Add(divider);
        return row;
    }

    private Text RowLabel(Transform parent, string key, string literal = null)
    {
        string text = literal ?? DonkeyStrings.Get(key);
        Text label = DonkeyUIFactory.Text("Label", parent, text,
            DonkeyUIElement.Role.BodyText);
        label.alignment = TextAnchor.MiddleLeft;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.raycastTarget = false;
        normalLabels.Add(label);
        if (literal == null)
            textRefreshers.Add(() => label.text = DonkeyStrings.Get(key));
        return label;
    }

    private void ApplyThemeColors()
    {
        DonkeyUITheme theme = DonkeyUITheme.Instance;
        foreach (Text label in normalLabels)
        {
            if (label != null)
            {
                label.color = theme.text;
                label.font = theme.font;
            }
        }
        foreach (Text label in mutedLabels)
        {
            if (label != null)
            {
                label.color = theme.mutedText;
                label.font = theme.font;
            }
        }
        foreach (InputField input in inputFields)
        {
            if (input == null)
                continue;
            Image img = input.GetComponent<Image>();
            if (img != null)
                img.color = theme.input;
            Outline outline = input.GetComponent<Outline>();
            if (outline != null)
                outline.effectColor = theme.inputBorder;
        }
        foreach (Image line in hairlines)
        {
            if (line != null)
                line.color = theme.hairline;
        }
        foreach (MacPopupButton dropdown in dropdowns)
        {
            if (dropdown != null)
                dropdown.ApplyTheme();
        }
        foreach (NativeSwitch control in switches)
        {
            if (control != null)
                control.RefreshTheme();
        }
        foreach (KeyValuePair<Button, DonkeyUIElement.Role> kv in pushButtons)
        {
            if (kv.Key != null)
                DonkeyUIFactory.ApplyButtonColors(kv.Key, kv.Value);
        }
        if (barBackground != null)
            barBackground.color = theme.contentSurface;
        RefreshSegmentVisuals();
    }

    private void RefreshLocalizedTexts()
    {
        foreach (Action refresh in textRefreshers)
            refresh();
        foreach (SegmentItem item in segments)
        {
            if (item.label != null)
                item.label.text = ThemeLabel(item.mode);
        }
        if (applyLabel != null)
            applyLabel.text = DonkeyStrings.Get("Save");
    }

    private void OnThemeChanged()
    {
        if (!built)
            return;
        MacPopupButton.CloseAll();
        ApplyThemeColors();
        RefreshLocalizedTexts();
        foreach (Action refresh in refreshers)
            refresh();
        UpdatePrivateKeyVisibility();
        SetDirty(dirty);
    }

    private static void MakeSquare(Image image)
    {
        if (image == null)
            return;
        image.sprite = null;
        image.type = Image.Type.Simple;
    }

    private static LayoutElement AddLayout(GameObject go, float preferredWidth,
        float flexibleWidth, float preferredHeight = 0f, float minHeight = 0f)
    {
        LayoutElement layout = go.GetComponent<LayoutElement>();
        if (layout == null)
            layout = go.AddComponent<LayoutElement>();
        if (preferredWidth > 0f)
            layout.preferredWidth = preferredWidth;
        layout.flexibleWidth = flexibleWidth;
        if (preferredHeight > 0f)
            layout.preferredHeight = preferredHeight;
        if (minHeight > 0f)
            layout.minHeight = minHeight;
        return layout;
    }

    public void Refresh()
    {
        if (!built || settings == null)
            return;
        CaptureDraft();
        foreach (Action refresh in refreshers)
            refresh();
        UpdateConditionalRows();
        UpdatePrivateKeyVisibility();
        if (glassSidebarRow != null)
            glassSidebarRow.SetActive(MacVibrancyWindow.IsSupported);
        if (logPathValue != null)
            logPathValue.text = draft.logPath;
        if (versionValue != null)
        {
            versionValue.text = GlobalState.version;
            if (!string.IsNullOrEmpty(settings.LatestVersion))
                versionValue.text += "  ·  Latest: " + settings.LatestVersion;
        }
        if (updateButton != null)
            updateButton.gameObject.SetActive(settings.HasUpdate);
        ApplyThemeColors();
        RefreshLocalizedTexts();
        SetDirty(false);
    }

    private void CaptureDraft()
    {
        draft.port = settings.port.ToString();
        draft.privatePort = settings.portPrivateAPI.ToString();
        draft.fps = settings.fps.ToString();
        draft.timeScale = settings.timeScale.ToString();
        draft.timeOut = settings.timeOut.ToString();
        draft.maxSplitScreen = settings.maxSplitScreen.ToString();
        draft.privateKey = settings.privateKey;
        draft.seed = settings.seed.ToString();
        draft.kp = settings.kp.ToString();
        draft.kd = settings.kd.ToString();
        draft.ki = settings.ki.ToString();
        draft.logPath = GlobalState.log_path;
        draft.theme = DonkeyUITheme.ThemeMode;
        draft.language = DonkeyStrings.LanguageMode;
        draft.generateTrees = settings.generateTrees;
        draft.generateRandomCones = settings.generateRandomCones;
        draft.randomLight = settings.randomLight;
        draft.useSeed = settings.useSeed;
        draft.extendedTelemetry = settings.extendedTelemetry;
        draft.raceCameras = settings.raceCameras;
        draft.overheadCamera = settings.overheadCamera;
        draft.drawLidar = settings.drawLidar;
        draft.paceCar = settings.paceCar;
        draft.manualDriving = settings.manualDriving;
        draft.glassSidebar = settings.glassSidebar;
    }

    private void ApplyChanges()
    {
        SetInt(draft.port, value => settings.port = value);
        SetInt(draft.privatePort, value => settings.portPrivateAPI = value);
        SetInt(draft.fps, value => settings.fps = value);
        SetFloat(draft.timeScale, value => settings.timeScale = value);
        SetFloat(draft.timeOut, value => settings.timeOut = value);
        SetInt(draft.maxSplitScreen, value => settings.maxSplitScreen = value);
        settings.privateKey = draft.privateKey;
        SetInt(draft.seed, value => settings.seed = value);
        SetFloat(draft.kp, value => settings.kp = value);
        SetFloat(draft.kd, value => settings.kd = value);
        SetFloat(draft.ki, value => settings.ki = value);
        settings.generateTrees = draft.generateTrees;
        settings.generateRandomCones = draft.generateRandomCones;
        settings.randomLight = draft.randomLight;
        settings.useSeed = draft.useSeed;
        settings.extendedTelemetry = draft.extendedTelemetry;
        settings.raceCameras = draft.raceCameras;
        settings.overheadCamera = draft.overheadCamera;
        settings.drawLidar = draft.drawLidar;
        settings.paceCar = draft.paceCar;
        settings.manualDriving = draft.manualDriving;
        GlobalState.log_path = draft.logPath;
        settings.glassSidebar = draft.glassSidebar;
        settings.SaveSettings();

        MacPopupButton.CloseAll();
        DonkeyUITheme.ApplyPreferences(draft.theme, draft.language, true);

        CaptureDraft();
        foreach (Action refresh in refreshers)
            refresh();
        if (logPathValue != null)
            logPathValue.text = draft.logPath;
        if (mainMenu != null)
            mainMenu.ApplyAppearance();
        SetDirty(false);
    }

    private void MarkDirty()
    {
        SetDirty(true);
    }

    private void SetDirty(bool value)
    {
        dirty = value;
        if (applyButton != null)
            applyButton.interactable = dirty;
        if (applyLabel != null)
            applyLabel.color = value ? Color.white : DonkeyUITheme.Instance.mutedText;
        if (dirtyLabel != null)
            dirtyLabel.gameObject.SetActive(dirty);
    }

    private void UpdateConditionalRows()
    {
        if (paceOptions != null)
            paceOptions.SetActive(draft.paceCar);
        if (pidOptions != null)
            pidOptions.SetActive(draft.paceCar && !draft.manualDriving);
        if (seedRow != null)
            seedRow.SetActive(draft.useSeed);
    }

    private void UpdatePrivateKeyVisibility()
    {
        if (privateKeyInput == null)
            return;
        privateKeyInput.contentType = showPrivateKey
            ? InputField.ContentType.Standard
            : InputField.ContentType.Password;
        privateKeyInput.SetTextWithoutNotify(privateKeyInput.text);
        Text buttonLabel = showKeyButton.GetComponentInChildren<Text>();
        if (buttonLabel != null)
            buttonLabel.text = DonkeyStrings.Get(showPrivateKey ? "Hide" : "Show");
    }

    private void Update()
    {
        if (!built || settings == null)
            return;

        if (viewportRect != null && contentRect != null)
        {
            float colW = Mathf.Min(MaxFormWidth, Mathf.Max(300f, viewportRect.rect.width - 24f));
            if (Mathf.Abs(contentRect.sizeDelta.x - colW) > 0.1f)
                contentRect.sizeDelta = new Vector2(colW, contentRect.sizeDelta.y);
            if (barContentRect != null && Mathf.Abs(barContentRect.sizeDelta.x - colW) > 0.1f)
                barContentRect.sizeDelta = new Vector2(colW, 70f);
            if (titleRect != null)
            {
                titleRect.anchoredPosition = new Vector2(-colW * 0.5f, -18f);
                titleRect.sizeDelta = new Vector2(colW, 34f);
            }
        }

        if (glassSidebarRow != null && glassSidebarRow.activeSelf != MacVibrancyWindow.IsSupported)
            glassSidebarRow.SetActive(MacVibrancyWindow.IsSupported);
        if (updateButton != null && updateButton.gameObject.activeSelf != settings.HasUpdate)
            updateButton.gameObject.SetActive(settings.HasUpdate);
        if (versionValue != null && !string.IsNullOrEmpty(settings.LatestVersion) &&
            !versionValue.text.Contains(settings.LatestVersion))
            versionValue.text = GlobalState.version + "  ·  Latest: " + settings.LatestVersion;
    }

    private void OnDestroy()
    {
        DonkeyUITheme.Changed -= OnThemeChanged;
    }

    private static void SetInt(string value, Action<int> setter)
    {
        int parsed;
        if (int.TryParse(value, out parsed))
            setter(parsed);
    }

    private static void SetFloat(string value, Action<float> setter)
    {
        float parsed;
        if (float.TryParse(value, out parsed))
            setter(parsed);
    }
}
