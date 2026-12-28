using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class MainMenuUI : MonoBehaviour
{
    private const float SidebarWidth = 244f;
    private const float DetailBarHeight = 64f;

    private tk.TcpMenuHandler menuHandler;
    private GameObject scenesPage;
    private GameObject settingsPage;
    private GameObject sceneGrid;
    private Text selectedTitle;
    private RawImage selectedPreview;
    private Button loadButton;
    private Text loadButtonLabel;
    private Button settingsButton;
    private Image settingsButtonImage;
    private Text settingsButtonLabel;
    private Image settingsGearImage;
    private bool settingsHovered;
    private RectTransform detailRect;
    private RectTransform previewFrame;
    private Image previewBackground;
    private SettingsPanelUI settingsPanel;
    private Image rootImage;
    private Image libraryImage;
    private Image sceneScrollImage;
    private Image detailSurface;
    private Image settingsBackground;
    private readonly List<Image> hairlines = new List<Image>();
    private Camera glassCamera;
    private CameraClearFlags originalCameraClearFlags;
    private Color originalCameraBackground;
    private bool cameraSettingsSaved;
    private readonly List<SceneCardView> sceneCards = new List<SceneCardView>();
    private string selectedScenePath;
    private bool built;
    private int frameCount;

    private void Awake()
    {
        MacVibrancyWindow.StateChanged += OnGlassStateChanged;
        DonkeyUITheme.Changed += OnThemeChanged;
        Build();
    }

    private void Start()
    {
        ApplyAppearance();
    }

    private void OnEnable()
    {
        if (built)
            ApplyAppearance();
    }

    private void OnDisable()
    {
        MacVibrancyWindow.SetEnabled(false);
        RestoreCameraSettings();
    }

    private void OnDestroy()
    {
        MacVibrancyWindow.StateChanged -= OnGlassStateChanged;
        DonkeyUITheme.Changed -= OnThemeChanged;
        MacVibrancyWindow.SetEnabled(false);
        RestoreCameraSettings();
    }

    private void OnGlassStateChanged()
    {
        if (this != null)
            ApplySurfaceColors();
    }

    private void OnThemeChanged()
    {
        if (!built)
            return;
        DonkeyUITheme theme = DonkeyUITheme.Instance;
        MacVibrancyWindow.SetAppearanceLight(DonkeyUITheme.IsLight);
        foreach (Image line in hairlines)
        {
            if (line != null)
                line.color = theme.hairline;
        }
        if (selectedTitle != null)
        {
            selectedTitle.color = theme.text;
            selectedTitle.font = theme.font;
        }
        if (loadButton != null)
        {
            DonkeyUIFactory.ApplyButtonColors(loadButton, DonkeyUIElement.Role.PrimaryButton);
            loadButtonLabel = loadButton.GetComponentInChildren<Text>(true);
        }
        RefreshLocalizedLabels();
        ApplyAppearance();
    }

    private void RefreshLocalizedLabels()
    {
        if (settingsButtonLabel != null)
            settingsButtonLabel.text = DonkeyStrings.Get("Settings");
        if (loadButtonLabel != null)
            loadButtonLabel.text = DonkeyStrings.Get("LoadTrack");
    }

    private void Update()
    {
        if (!built)
            return;

        frameCount++;
        if (frameCount % 60 == 0)
            DonkeyUITheme.TickAutoFollow();

        UpdatePreviewLayout();

        bool meta = Input.GetKey(KeyCode.LeftMeta) || Input.GetKey(KeyCode.RightMeta);
        if (meta && Input.GetKeyDown(KeyCode.Comma))
        {
            if (settingsPage != null && settingsPage.activeSelf)
                ShowScenes();
            else
                ShowSettings();
            return;
        }

        if (scenesPage != null && scenesPage.activeSelf &&
            (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)))
        {
            GameObject current = EventSystem.current != null
                ? EventSystem.current.currentSelectedGameObject
                : null;
            if (current == null || current.GetComponent<InputField>() == null)
                LoadSelectedScene();
        }
    }

    private void Build()
    {
        if (built)
            return;
        built = true;

        Canvas canvas = GetComponent<Canvas>();
        if (canvas == null)
            return;

        menuHandler = FindObjectOfType<tk.TcpMenuHandler>();

        CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
        if (scaler == null)
            scaler = canvas.gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1600f, 900f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        for (int i = 0; i < transform.childCount; i++)
            transform.GetChild(i).gameObject.SetActive(false);

        MacVibrancyWindow.SetAppearanceLight(DonkeyUITheme.IsLight);

        Image root = DonkeyUIFactory.PlainImage("Donkey UI", transform);
        rootImage = root;
        MakeSquare(rootImage);
        DonkeyUIFactory.Stretch(root.rectTransform);
        root.rectTransform.SetAsLastSibling();

        BuildSidebar(root.rectTransform);

        RectTransform content = DonkeyUIFactory.Rect("Content", root.rectTransform);
        content.anchorMin = Vector2.zero;
        content.anchorMax = Vector2.one;
        content.offsetMin = new Vector2(SidebarWidth, 0f);
        content.offsetMax = Vector2.zero;

        scenesPage = DonkeyUIFactory.Rect("Scenes Page", content).gameObject;
        DonkeyUIFactory.Stretch(scenesPage.GetComponent<RectTransform>());
        BuildTrackDetail(scenesPage.GetComponent<RectTransform>());

        settingsPage = DonkeyUIFactory.Rect("Settings Page", content).gameObject;
        DonkeyUIFactory.Stretch(settingsPage.GetComponent<RectTransform>());
        settingsBackground = DonkeyUIFactory.PlainImage("Settings Background",
            settingsPage.GetComponent<RectTransform>());
        MakeSquare(settingsBackground);
        DonkeyUIFactory.Stretch(settingsBackground.rectTransform);
        settingsBackground.color = DonkeyUITheme.Instance.contentSurface;
        settingsBackground.raycastTarget = false;
        settingsPanel = settingsPage.AddComponent<SettingsPanelUI>();
        settingsPanel.Build(FindObjectOfType<GlobalStateEditor>(),
            FindObjectOfType<SceneLoader>(), this);

        if (menuHandler != null)
            menuHandler.ButtonGridLayout = sceneGrid;

        RefreshLocalizedLabels();
        ShowScenes();
        ApplyAppearance();
    }

    private void BuildSidebar(RectTransform parent)
    {
        DonkeyUITheme theme = DonkeyUITheme.Instance;

        Image library = DonkeyUIFactory.PlainImage("Track Library", parent);
        libraryImage = library;
        MakeSquare(libraryImage);
        library.raycastTarget = true;
        RectTransform libraryRect = library.rectTransform;
        libraryRect.anchorMin = Vector2.zero;
        libraryRect.anchorMax = new Vector2(0f, 1f);
        libraryRect.pivot = Vector2.zero;
        libraryRect.offsetMin = Vector2.zero;
        libraryRect.offsetMax = new Vector2(SidebarWidth, 0f);

        Image viewportImage = DonkeyUIFactory.PlainImage("Scene Scroll", libraryRect);
        sceneScrollImage = viewportImage;
        MakeSquare(sceneScrollImage);
        sceneScrollImage.color = new Color(1f, 1f, 1f, 0f);
        RectTransform viewport = viewportImage.rectTransform;
        DonkeyUIFactory.Stretch(viewport, 0f, 54f, 0f, 58f);
        viewportImage.raycastTarget = true;
        viewport.gameObject.AddComponent<RectMask2D>();

        RectTransform list = DonkeyUIFactory.Rect("Button Grid", viewport);
        sceneGrid = list.gameObject;
        list.anchorMin = new Vector2(0f, 1f);
        list.anchorMax = new Vector2(1f, 1f);
        list.pivot = new Vector2(0.5f, 1f);
        list.offsetMin = Vector2.zero;
        list.offsetMax = Vector2.zero;
        VerticalLayoutGroup vertical = DonkeyUIFactory.Vertical(list, 0, 3);
        vertical.padding = new RectOffset(8, 8, 2, 4);
        DonkeyUIFactory.FitContent(list);

        ScrollRect scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.content = list;
        scroll.viewport = viewport;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.inertia = false;
        scroll.scrollSensitivity = 28f;
        scroll.verticalNormalizedPosition = 1f;

        Image separator = DonkeyUIFactory.PlainImage("Sidebar Hairline", libraryRect);
        MakeSquare(separator);
        separator.color = theme.hairline;
        separator.raycastTarget = false;
        hairlines.Add(separator);
        RectTransform sepRect = separator.rectTransform;
        sepRect.anchorMin = new Vector2(1f, 0f);
        sepRect.anchorMax = Vector2.one;
        sepRect.pivot = Vector2.zero;
        sepRect.offsetMin = new Vector2(-1f, 0f);
        sepRect.offsetMax = new Vector2(0f, 0f);

        RectTransform footer = DonkeyUIFactory.Rect("Sidebar Footer", libraryRect);
        footer.anchorMin = Vector2.zero;
        footer.anchorMax = new Vector2(1f, 0f);
        footer.pivot = Vector2.zero;
        footer.offsetMin = new Vector2(8f, 8f);
        footer.offsetMax = new Vector2(-8f, 46f);

        settingsButtonImage = DonkeyUIFactory.PlainImage("Settings Row", footer);
        settingsButtonImage.pixelsPerUnitMultiplier = 2f;
        settingsButtonImage.color = Color.clear;
        DonkeyUIFactory.Stretch(settingsButtonImage.rectTransform);
        settingsButton = settingsButtonImage.gameObject.AddComponent<Button>();
        settingsButton.transition = Selectable.Transition.None;
        settingsButton.targetGraphic = settingsButtonImage;
        settingsButton.navigation = new Navigation { mode = Navigation.Mode.None };
        settingsButton.onClick.AddListener(() =>
        {
            if (settingsPage != null && settingsPage.activeSelf)
                ShowScenes();
            else
                ShowSettings();
        });

        EventTrigger trigger = settingsButtonImage.gameObject.AddComponent<EventTrigger>();
        EventTrigger.Entry enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
        enter.callback.AddListener(_ => { settingsHovered = true; RefreshSidebarVisuals(); });
        EventTrigger.Entry exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
        exit.callback.AddListener(_ => { settingsHovered = false; RefreshSidebarVisuals(); });
        trigger.triggers.Add(enter);
        trigger.triggers.Add(exit);

        RectTransform gearRect = DonkeyUIFactory.Rect("Gear", settingsButtonImage.rectTransform);
        gearRect.gameObject.AddComponent<CanvasRenderer>();
        settingsGearImage = gearRect.gameObject.AddComponent<Image>();
        settingsGearImage.sprite = DonkeyUIFactory.GearSprite();
        settingsGearImage.raycastTarget = false;
        DonkeyUIFactory.Anchor(gearRect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(12f, 0f), new Vector2(17f, 17f));

        settingsButtonLabel = DonkeyUIFactory.Text("Settings Label", settingsButtonImage.rectTransform,
            DonkeyStrings.Get("Settings"), DonkeyUIElement.Role.BodyText);
        DonkeyUIFactory.Stretch(settingsButtonLabel.rectTransform, 37f, 0f, 10f, 0f);
        settingsButtonLabel.alignment = TextAnchor.MiddleLeft;
        settingsButtonLabel.fontSize = 14;
        settingsButtonLabel.raycastTarget = false;
    }

    private void BuildTrackDetail(RectTransform parent)
    {
        detailRect = parent;

        detailSurface = DonkeyUIFactory.PlainImage("Detail Surface", parent);
        MakeSquare(detailSurface);
        DonkeyUIFactory.Stretch(detailSurface.rectTransform);
        detailSurface.color = DonkeyUITheme.Instance.contentSurface;
        detailSurface.raycastTarget = false;

        RectTransform previewRect = DonkeyUIFactory.Rect("Preview Frame", parent);
        previewFrame = previewRect;
        DonkeyUIFactory.Anchor(previewRect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, 32f), new Vector2(880f, 495f));
        previewRect.gameObject.AddComponent<CanvasRenderer>();
        previewBackground = previewRect.gameObject.AddComponent<Image>();
        previewBackground.sprite = DonkeyUITheme.Instance.RoundedRect;
        previewBackground.type = Image.Type.Sliced;
        previewBackground.pixelsPerUnitMultiplier = 2f;
        previewBackground.color = Color.black;
        previewBackground.raycastTarget = false;
        Mask previewMask = previewRect.gameObject.AddComponent<Mask>();
        previewMask.showMaskGraphic = true;

        RectTransform imageRect = DonkeyUIFactory.Rect("Preview", previewRect);
        DonkeyUIFactory.Stretch(imageRect);
        imageRect.gameObject.AddComponent<CanvasRenderer>();
        selectedPreview = imageRect.gameObject.AddComponent<RawImage>();
        selectedPreview.color = DonkeyUITheme.Instance.panel;
        selectedPreview.raycastTarget = false;

        RectTransform bar = DonkeyUIFactory.Rect("Detail Action Bar", parent);
        bar.anchorMin = Vector2.zero;
        bar.anchorMax = new Vector2(1f, 0f);
        bar.pivot = Vector2.zero;
        bar.offsetMin = Vector2.zero;
        bar.offsetMax = new Vector2(0f, DetailBarHeight);

        Image topLine = DonkeyUIFactory.PlainImage("Detail Bar Hairline", bar);
        MakeSquare(topLine);
        topLine.color = DonkeyUITheme.Instance.hairline;
        topLine.raycastTarget = false;
        hairlines.Add(topLine);
        RectTransform lineRect = topLine.rectTransform;
        lineRect.anchorMin = new Vector2(0f, 1f);
        lineRect.anchorMax = Vector2.one;
        lineRect.offsetMin = Vector2.zero;
        lineRect.offsetMax = Vector2.zero;

        selectedTitle = DonkeyUIFactory.Text("Selected Title", bar, "",
            DonkeyUIElement.Role.BodyText);
        DonkeyUIFactory.Anchor(selectedTitle.rectTransform, new Vector2(0f, 0.5f),
            new Vector2(0f, 0.5f), new Vector2(24f, 0f), new Vector2(640f, 34f));
        selectedTitle.fontSize = 16;
        selectedTitle.fontStyle = FontStyle.Normal;
        selectedTitle.alignment = TextAnchor.MiddleLeft;
        selectedTitle.horizontalOverflow = HorizontalWrapMode.Overflow;
        selectedTitle.raycastTarget = false;

        loadButton = DonkeyUIFactory.Button("Load Track", bar,
            DonkeyStrings.Get("LoadTrack"), DonkeyUIElement.Role.PrimaryButton);
        DonkeyUIFactory.Anchor(loadButton.GetComponent<RectTransform>(), new Vector2(1f, 0.5f),
            new Vector2(1f, 0.5f), new Vector2(-24f, 0f), new Vector2(136f, 34f));
        loadButtonLabel = loadButton.GetComponentInChildren<Text>(true);
        loadButton.onClick.AddListener(LoadSelectedScene);
        loadButton.interactable = false;
    }

    private void UpdatePreviewLayout()
    {
        if (previewFrame == null || detailRect == null)
            return;
        float stageHeight = Mathf.Max(120f, detailRect.rect.height - DetailBarHeight);
        float availW = Mathf.Max(100f, detailRect.rect.width - 48f);
        float availH = Mathf.Max(80f, stageHeight - 40f);
        float w = Mathf.Min(availW, availH * 16f / 9f);
        float h = w * 9f / 16f;
        previewFrame.sizeDelta = new Vector2(w, h);
        previewFrame.anchoredPosition = new Vector2(0f, DetailBarHeight * 0.5f);
    }

    public void RegisterScene(SceneCardView card)
    {
        if (card == null || sceneCards.Contains(card))
            return;
        sceneCards.Add(card);
        card.OpenAction = OpenCard;
        if (sceneCards.Count == 1)
            SelectScene(card);
        else
            RefreshSidebarVisuals();
    }

    public void SelectScene(SceneCardView card)
    {
        if (card == null)
            return;
        selectedScenePath = card.ScenePath;
        selectedTitle.text = card.DisplayName;
        if (card.PreviewTexture != null)
        {
            selectedPreview.texture = card.PreviewTexture;
            selectedPreview.color = Color.white;
        }
        else
        {
            selectedPreview.texture = null;
            selectedPreview.color = DonkeyUITheme.Instance.panel;
        }

        if (settingsPage != null && settingsPage.activeSelf)
            ShowScenes();
        else
            RefreshSidebarVisuals();
        loadButton.interactable = true;
    }

    private void OpenCard(SceneCardView card)
    {
        if (card == null)
            return;
        SelectScene(card);
        LoadSelectedScene();
    }

    private void LoadSelectedScene()
    {
        if (menuHandler == null || string.IsNullOrEmpty(selectedScenePath))
            return;
        loadButton.interactable = false;
        menuHandler.LoadScene(selectedScenePath);
    }

    private void RefreshSidebarVisuals()
    {
        DonkeyUITheme theme = DonkeyUITheme.Instance;
        bool inSettings = settingsPage != null && settingsPage.activeSelf;
        foreach (SceneCardView item in sceneCards)
        {
            if (item != null)
                item.SetHighlighted(!inSettings && item.ScenePath == selectedScenePath);
        }

        if (settingsButtonImage != null)
        {
            if (inSettings)
                settingsButtonImage.color = theme.accent;
            else if (settingsHovered)
                settingsButtonImage.color = DonkeyUITheme.IsLight ? new Color(0.84f, 0.85f, 0.88f, 1f) : new Color(0.24f, 0.26f, 0.3f, 1f);
            else
                settingsButtonImage.color = Color.clear;
        }
        if (settingsButtonLabel != null)
        {
            settingsButtonLabel.color = inSettings ? Color.white : theme.text;
            settingsButtonLabel.font = theme.font;
        }
        if (settingsGearImage != null)
            settingsGearImage.color = inSettings ? Color.white : theme.mutedText;
    }

    public void ApplyAppearance()
    {
        bool wantsGlass = MacVibrancyWindow.IsSupported && GlobalState.glassSidebar &&
                          libraryImage != null && libraryImage.gameObject.activeInHierarchy;
        MacVibrancyWindow.UpdateRegion(wantsGlass && libraryImage != null
            ? libraryImage.rectTransform
            : null);
        MacVibrancyWindow.SetEnabled(wantsGlass);
        ApplySurfaceColors();
        RefreshSidebarVisuals();
    }

    private void ApplySurfaceColors()
    {
        DonkeyUITheme theme = DonkeyUITheme.Instance;
        bool glassActive = MacVibrancyWindow.IsSupported && MacVibrancyWindow.IsActive &&
                           GlobalState.glassSidebar && libraryImage != null &&
                           libraryImage.gameObject.activeInHierarchy;

        if (detailSurface != null)
            detailSurface.color = theme.contentSurface;
        if (settingsBackground != null)
            settingsBackground.color = theme.contentSurface;
        if (sceneScrollImage != null)
            sceneScrollImage.color = new Color(1f, 1f, 1f, 0f);
        if (previewBackground != null)
            previewBackground.color = DonkeyUITheme.IsLight
                ? new Color(0.85f, 0.85f, 0.88f, 1f)
                : Color.black;


        if (glassActive)
        {
            SaveAndMakeCameraTransparent();
            if (rootImage != null)
                rootImage.color = new Color(theme.window.r, theme.window.g, theme.window.b, 0f);
            if (libraryImage != null)
                libraryImage.color = theme.glassSidebarTint;
        }
        else
        {
            RestoreCameraSettings();
            if (rootImage != null)
                rootImage.color = theme.window;
            if (libraryImage != null)
                libraryImage.color = theme.panel;
        }
    }

    private static void MakeSquare(Image image)
    {
        if (image == null)
            return;
        image.sprite = null;
        image.type = Image.Type.Simple;
    }

    private void SaveAndMakeCameraTransparent()
    {
        Camera camera = Camera.main;
        if (camera == null)
            return;
        if (cameraSettingsSaved && glassCamera != camera)
            RestoreCameraSettings();
        if (!cameraSettingsSaved)
        {
            glassCamera = camera;
            originalCameraClearFlags = camera.clearFlags;
            originalCameraBackground = camera.backgroundColor;
            cameraSettingsSaved = true;
        }
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
    }

    private void RestoreCameraSettings()
    {
        if (!cameraSettingsSaved)
            return;
        if (glassCamera != null)
        {
            glassCamera.clearFlags = originalCameraClearFlags;
            glassCamera.backgroundColor = originalCameraBackground;
        }
        cameraSettingsSaved = false;
    }

    public void ShowScenes()
    {
        if (scenesPage == null || settingsPage == null)
            return;
        scenesPage.SetActive(true);
        settingsPage.SetActive(false);
        RefreshLocalizedLabels();
        ApplyAppearance();
    }

    public void ShowSettings()
    {
        if (scenesPage == null || settingsPage == null)
            return;
        scenesPage.SetActive(false);
        settingsPage.SetActive(true);
        if (settingsPanel != null)
            settingsPanel.Refresh();
        ApplyAppearance();
    }
}
