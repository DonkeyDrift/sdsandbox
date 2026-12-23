using System;
using System.Collections.Generic;
using SimpleFileBrowser;
using UnityEngine;
using UnityEngine.UI;

public sealed class SettingsPanelUI : MonoBehaviour
{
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
    }

    private GlobalStateEditor settings;
    private readonly List<Action> refreshers = new List<Action>();
    private readonly Draft draft = new Draft();
    private GameObject paceOptions;
    private GameObject pidOptions;
    private GameObject seedRow;
    private InputField privateKeyInput;
    private Button showKeyButton;
    private Button updateButton;
    private Button applyButton;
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

        Text title = DonkeyUIFactory.Text("Settings Title", transform, "Settings",
            DonkeyUIElement.Role.TitleText);
        DonkeyUIFactory.Anchor(title.rectTransform, new Vector2(0f, 1f),
            new Vector2(0f, 1f), new Vector2(24f, -26f), new Vector2(400f, 36f));

        if (settings == null)
        {
            Text missing = DonkeyUIFactory.Text("Missing Settings", transform,
                "Settings controller is unavailable.", DonkeyUIElement.Role.MutedText);
            DonkeyUIFactory.Anchor(missing.rectTransform, new Vector2(0f, 1f),
                new Vector2(0f, 1f), new Vector2(24f, -90f), new Vector2(600f, 44f));
            return;
        }

        CaptureDraft();

        Image viewportImage = DonkeyUIFactory.Image("Settings Scroll", transform,
            DonkeyUIElement.Role.Window);
        RectTransform viewport = viewportImage.rectTransform;
        DonkeyUIFactory.Stretch(viewport, 24f, 74f, 24f, 68f);
        Mask mask = viewport.gameObject.AddComponent<Mask>();
        mask.showMaskGraphic = false;

        RectTransform content = DonkeyUIFactory.Rect("Settings Content", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.offsetMin = Vector2.zero;
        content.offsetMax = Vector2.zero;
        DonkeyUIFactory.Vertical(content, 20, 14);
        DonkeyUIFactory.FitContent(content);

        ScrollRect scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.content = content;
        scroll.viewport = viewport;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.inertia = false;
        scroll.scrollSensitivity = 32f;
        scroll.verticalNormalizedPosition = 1f;

        BuildConnection(content);
        BuildPerformance(content);
        BuildWorld(content);
        BuildDriving(content);
        BuildStorage(content);
        BuildApplyBar(transform);
        Refresh();
    }

    private void BuildConnection(Transform parent)
    {
        Transform section = Section(parent, "Connection");
        AddTextRow(section, "Public port", () => draft.port,
            value => { draft.port = value; MarkDirty(); });
        AddTextRow(section, "Private API port", () => draft.privatePort,
            value => { draft.privatePort = value; MarkDirty(); });
        AddPrivateKeyRow(section);
    }

    private void BuildPerformance(Transform parent)
    {
        Transform section = Section(parent, "Performance");
        AddTextRow(section, "FPS limit", () => draft.fps,
            value => { draft.fps = value; MarkDirty(); });
        AddTextRow(section, "Time scale", () => draft.timeScale,
            value => { draft.timeScale = value; MarkDirty(); });
        AddTextRow(section, "Timeout (seconds)", () => draft.timeOut,
            value => { draft.timeOut = value; MarkDirty(); });
        AddTextRow(section, "Max split screen", () => draft.maxSplitScreen,
            value => { draft.maxSplitScreen = value; MarkDirty(); });
    }

    private void BuildWorld(Transform parent)
    {
        Transform section = Section(parent, "World Generation");
        AddToggleRow(section, "Generate trees", () => draft.generateTrees,
            value => { draft.generateTrees = value; MarkDirty(); });
        AddToggleRow(section, "Generate random cones", () => draft.generateRandomCones,
            value => { draft.generateRandomCones = value; MarkDirty(); });
        AddToggleRow(section, "Random light", () => draft.randomLight,
            value => { draft.randomLight = value; MarkDirty(); });
        AddToggleRow(section, "Use fixed seed", () => draft.useSeed,
            value => { draft.useSeed = value; MarkDirty(); UpdateConditionalRows(); });
        seedRow = AddTextRow(section, "Seed", () => draft.seed,
            value => { draft.seed = value; MarkDirty(); }).gameObject;
    }

    private void BuildDriving(Transform parent)
    {
        Transform section = Section(parent, "Driving & Telemetry");
        AddToggleRow(section, "Extended telemetry", () => draft.extendedTelemetry,
            value => { draft.extendedTelemetry = value; MarkDirty(); });
        AddToggleRow(section, "Race cameras", () => draft.raceCameras,
            value => { draft.raceCameras = value; MarkDirty(); });
        AddToggleRow(section, "Overhead camera", () => draft.overheadCamera,
            value => { draft.overheadCamera = value; MarkDirty(); });
        AddToggleRow(section, "Draw LiDAR", () => draft.drawLidar,
            value => { draft.drawLidar = value; MarkDirty(); });
        AddToggleRow(section, "Pace car", () => draft.paceCar,
            value => { draft.paceCar = value; MarkDirty(); UpdateConditionalRows(); });

        paceOptions = DonkeyUIFactory.Rect("Pace Options", section).gameObject;
        DonkeyUIFactory.Vertical(paceOptions.GetComponent<RectTransform>(), 0, 8);
        DonkeyUIFactory.FitContent(paceOptions.GetComponent<RectTransform>());
        AddLayout(paceOptions, 0f, 0f, 1f);
        AddToggleRow(paceOptions.transform, "Manual driving", () => draft.manualDriving,
            value => { draft.manualDriving = value; MarkDirty(); UpdateConditionalRows(); });

        pidOptions = DonkeyUIFactory.Rect("PID Options", paceOptions.transform).gameObject;
        DonkeyUIFactory.Vertical(pidOptions.GetComponent<RectTransform>(), 0, 8);
        DonkeyUIFactory.FitContent(pidOptions.GetComponent<RectTransform>());
        AddLayout(pidOptions, 0f, 0f, 1f);
        AddTextRow(pidOptions.transform, "PID Kp", () => draft.kp,
            value => { draft.kp = value; MarkDirty(); });
        AddTextRow(pidOptions.transform, "PID Kd", () => draft.kd,
            value => { draft.kd = value; MarkDirty(); });
        AddTextRow(pidOptions.transform, "PID Ki", () => draft.ki,
            value => { draft.ki = value; MarkDirty(); });
    }

    private void BuildStorage(Transform parent)
    {
        Transform section = Section(parent, "Storage & System");
        RectTransform row = Row(section, "Log Directory Row", 52f);
        Text label = RowLabel(row, "Log directory");
        AddLayout(label.gameObject, 260f, 1f);
        logPathValue = DonkeyUIFactory.Text("Log Path Value", row, draft.logPath,
            DonkeyUIElement.Role.BodyText);
        logPathValue.alignment = TextAnchor.MiddleRight;
        AddLayout(logPathValue.gameObject, 320f, 1f);
        Button browse = DonkeyUIFactory.Button("Browse Log Directory", row, "Browse");
        AddLayout(browse.gameObject, 120f, 0f);
        browse.onClick.AddListener(BrowseLogDirectory);

        RectTransform versionRow = Row(section, "Version Row", 52f);
        Text versionLabel = RowLabel(versionRow, "Installed version");
        AddLayout(versionLabel.gameObject, 260f, 1f);
        versionValue = DonkeyUIFactory.Text("Version Value", versionRow, GlobalState.version,
            DonkeyUIElement.Role.MutedText);
        AddLayout(versionValue.gameObject, 240f, 1f);
        updateButton = DonkeyUIFactory.Button("Download Update", versionRow, "Download update",
            DonkeyUIElement.Role.PrimaryButton);
        AddLayout(updateButton.gameObject, 200f, 0f);
        updateButton.onClick.AddListener(() => settings.OpenLatestVersion());
    }

    private void BuildApplyBar(Transform parent)
    {
        RectTransform bar = DonkeyUIFactory.Rect("Apply Bar", parent);
        DonkeyUIFactory.Anchor(bar, Vector2.zero, Vector2.zero,
            new Vector2(24f, 12f), new Vector2(720f, 52f));
        applyButton = DonkeyUIFactory.Button("Apply Settings", bar, "Apply",
            DonkeyUIElement.Role.PrimaryButton);
        DonkeyUIFactory.Anchor(applyButton.GetComponent<RectTransform>(), Vector2.zero,
            Vector2.zero, Vector2.zero, new Vector2(200f, 44f));
        applyButton.onClick.AddListener(ApplyChanges);

        dirtyLabel = DonkeyUIFactory.Text("Unsaved Notice", bar,
            "Select Apply to save and apply your changes.", DonkeyUIElement.Role.MutedText);
        DonkeyUIFactory.Anchor(dirtyLabel.rectTransform, new Vector2(0f, 0.5f),
            new Vector2(0f, 0.5f), new Vector2(224f, 0f), new Vector2(480f, 36f));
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
        RectTransform row = Row(parent, "Private Key Row", 52f);
        Text label = RowLabel(row, "Private API key");
        AddLayout(label.gameObject, 260f, 1f);
        privateKeyInput = AddInput(row, draft.privateKey,
            value => { draft.privateKey = value; MarkDirty(); });
        AddLayout(privateKeyInput.gameObject, 300f, 1f);
        privateKeyInput.contentType = InputField.ContentType.Password;

        showKeyButton = DonkeyUIFactory.Button("Show Key", row, "Show");
        AddLayout(showKeyButton.gameObject, 100f, 0f);
        showKeyButton.onClick.AddListener(() =>
        {
            showPrivateKey = !showPrivateKey;
            UpdatePrivateKeyVisibility();
        });

        Button randomize = DonkeyUIFactory.Button("Randomize Key", row, "Randomize");
        AddLayout(randomize.gameObject, 140f, 0f);
        randomize.onClick.AddListener(() =>
        {
            draft.privateKey = UnityEngine.Random.Range(10000000, 99999999).ToString();
            privateKeyInput.SetTextWithoutNotify(draft.privateKey);
            MarkDirty();
        });
        refreshers.Add(() => privateKeyInput.SetTextWithoutNotify(draft.privateKey));
    }

    private Transform Section(Transform parent, string title)
    {
        Image panel = DonkeyUIFactory.Image(title + " Section", parent,
            DonkeyUIElement.Role.Panel);
        RectTransform rect = panel.rectTransform;
        DonkeyUIFactory.Vertical(rect, 16, 8);
        DonkeyUIFactory.FitContent(rect);
        AddLayout(rect.gameObject, 0f, 0f, 1f);

        Text heading = DonkeyUIFactory.Text("Heading", rect, title,
            DonkeyUIElement.Role.AccentText);
        heading.fontSize = 20;
        AddLayout(heading.gameObject, 0f, 0f, 1f, 30f);
        return rect;
    }

    private RectTransform AddTextRow(Transform parent, string label, Func<string> getter,
        Action<string> setter)
    {
        RectTransform row = Row(parent, label + " Row", 52f);
        Text caption = RowLabel(row, label);
        AddLayout(caption.gameObject, 300f, 1f);
        InputField input = AddInput(row, getter(), setter);
        AddLayout(input.gameObject, 300f, 1f);
        refreshers.Add(() => input.SetTextWithoutNotify(getter()));
        return row;
    }

    private RectTransform AddToggleRow(Transform parent, string label, Func<bool> getter,
        Action<bool> setter)
    {
        RectTransform row = Row(parent, label + " Row", 48f);
        Text caption = RowLabel(row, label);
        AddLayout(caption.gameObject, 300f, 1f);

        Image background = DonkeyUIFactory.Image(label + " Toggle", row,
            DonkeyUIElement.Role.Toggle);
        AddLayout(background.gameObject, 44f, 0f, 0f, 36f);
        Toggle toggle = background.gameObject.AddComponent<Toggle>();
        toggle.targetGraphic = background;
        ColorBlock toggleColors = toggle.colors;
        toggleColors.normalColor = Color.white;
        toggleColors.highlightedColor = Color.white;
        toggleColors.pressedColor = Color.white;
        toggleColors.selectedColor = Color.white;
        toggleColors.disabledColor = DonkeyUITheme.Instance.disabled;
        toggleColors.fadeDuration = 0f;
        toggle.colors = toggleColors;

        Image check = DonkeyUIFactory.Image("Check", background.rectTransform,
            DonkeyUIElement.Role.PrimaryButton);
        DonkeyUIFactory.Stretch(check.rectTransform, 7f, 7f, 7f, 7f);
        check.raycastTarget = false;
        toggle.graphic = check;
        toggle.isOn = getter();
        toggle.onValueChanged.AddListener(value =>
        {
            setter(value);
            background.color = value ? DonkeyUITheme.Instance.accent : DonkeyUITheme.Instance.input;
        });
        background.color = toggle.isOn ? DonkeyUITheme.Instance.accent : DonkeyUITheme.Instance.input;
        refreshers.Add(() =>
        {
            toggle.SetIsOnWithoutNotify(getter());
            background.color = toggle.isOn ? DonkeyUITheme.Instance.accent : DonkeyUITheme.Instance.input;
        });
        return row;
    }

    private InputField AddInput(Transform parent, string value, Action<string> setter)
    {
        Image background = DonkeyUIFactory.Image("Input", parent, DonkeyUIElement.Role.Input);
        LayoutElement inputLayout = background.gameObject.AddComponent<LayoutElement>();
        inputLayout.minHeight = 44f;
        inputLayout.preferredHeight = 44f;
        InputField input = background.gameObject.AddComponent<InputField>();
        input.targetGraphic = background;
        input.lineType = InputField.LineType.SingleLine;

        Text entry = DonkeyUIFactory.Text("Text", background.rectTransform, "");
        DonkeyUIFactory.Stretch(entry.rectTransform, 12f, 4f, 12f, 4f);
        entry.alignment = TextAnchor.MiddleLeft;
        entry.supportRichText = false;
        input.textComponent = entry;
        input.text = value;
        input.onValueChanged.AddListener(valueChanged => setter(valueChanged));
        return input;
    }

    private static RectTransform Row(Transform parent, string name, float height)
    {
        RectTransform row = DonkeyUIFactory.Rect(name, parent);
        HorizontalLayoutGroup layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 12f;
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        AddLayout(row.gameObject, 0f, 0f, 1f, height);
        return row;
    }

    private static Text RowLabel(Transform parent, string value)
    {
        Text label = DonkeyUIFactory.Text("Label", parent, value,
            DonkeyUIElement.Role.BodyText);
        label.alignment = TextAnchor.MiddleLeft;
        return label;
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
        settings.SaveSettings();
        CaptureDraft();
        foreach (Action refresh in refreshers)
            refresh();
        if (logPathValue != null)
            logPathValue.text = draft.logPath;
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
        buttonLabel.text = showPrivateKey ? "Hide" : "Show";
    }

    private void Update()
    {
        if (!built || settings == null)
            return;
        if (updateButton != null && updateButton.gameObject.activeSelf != settings.HasUpdate)
            updateButton.gameObject.SetActive(settings.HasUpdate);
        if (versionValue != null && !string.IsNullOrEmpty(settings.LatestVersion) &&
            !versionValue.text.Contains(settings.LatestVersion))
            versionValue.text = GlobalState.version + "  ·  Latest: " + settings.LatestVersion;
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
