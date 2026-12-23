using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class MainMenuUI : MonoBehaviour
{
    private tk.TcpMenuHandler menuHandler;
    private SceneLoader sceneLoader;
    private GlobalStateEditor settings;
    private GameObject scenesPage;
    private GameObject settingsPage;
    private GameObject sceneGrid;
    private Text selectedTitle;
    private RawImage selectedPreview;
    private Button loadButton;
    private Button scenesButton;
    private Button settingsButton;
    private SettingsPanelUI settingsPanel;
    private readonly List<SceneCardView> sceneCards = new List<SceneCardView>();
    private string selectedScenePath;
    private bool built;

    private void Awake()
    {
        Build();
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
        sceneLoader = FindObjectOfType<SceneLoader>();
        settings = FindObjectOfType<GlobalStateEditor>();

        CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
        if (scaler == null)
            scaler = canvas.gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1600f, 900f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        for (int i = 0; i < transform.childCount; i++)
            transform.GetChild(i).gameObject.SetActive(false);

        Image root = DonkeyUIFactory.Image("Donkey UI", transform,
            DonkeyUIElement.Role.Window);
        DonkeyUIFactory.Stretch(root.rectTransform);
        root.rectTransform.SetAsLastSibling();

        BuildHeader(root.rectTransform);

        RectTransform content = DonkeyUIFactory.Rect("Content", root.rectTransform);
        DonkeyUIFactory.Stretch(content, 0f, 0f, 0f, 64f);

        scenesPage = DonkeyUIFactory.Rect("Scenes Page", content).gameObject;
        DonkeyUIFactory.Stretch(scenesPage.GetComponent<RectTransform>());
        BuildScenesPage(scenesPage.GetComponent<RectTransform>());

        settingsPage = DonkeyUIFactory.Rect("Settings Page", content).gameObject;
        DonkeyUIFactory.Stretch(settingsPage.GetComponent<RectTransform>());
        settingsPanel = settingsPage.AddComponent<SettingsPanelUI>();
        settingsPanel.Build(settings, sceneLoader, this);

        if (menuHandler != null)
            menuHandler.ButtonGridLayout = sceneGrid;

        ShowScenes();
    }

    private void BuildHeader(Transform parent)
    {
        Image header = DonkeyUIFactory.Image("Header", parent, DonkeyUIElement.Role.Window);
        RectTransform rect = header.rectTransform;
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.offsetMin = new Vector2(0f, -64f);
        rect.offsetMax = Vector2.zero;

        Text brand = DonkeyUIFactory.Text("Brand", rect, "DonkeySim",
            DonkeyUIElement.Role.TitleText);
        DonkeyUIFactory.Anchor(brand.rectTransform, new Vector2(0f, 0.5f),
            new Vector2(0f, 0.5f), new Vector2(160f, 0f), new Vector2(220f, 36f));

        scenesButton = DonkeyUIFactory.Button("Scenes Tab", rect, "Tracks",
            DonkeyUIElement.Role.PrimaryButton);
        DonkeyUIFactory.Anchor(scenesButton.GetComponent<RectTransform>(), new Vector2(0f, 0.5f),
            new Vector2(0f, 0.5f), new Vector2(310f, 0f), new Vector2(116f, 38f));
        scenesButton.onClick.AddListener(ShowScenes);

        settingsButton = DonkeyUIFactory.Button("Settings Tab", rect, "Settings");
        DonkeyUIFactory.Anchor(settingsButton.GetComponent<RectTransform>(), new Vector2(0f, 0.5f),
            new Vector2(0f, 0.5f), new Vector2(438f, 0f), new Vector2(116f, 38f));
        settingsButton.onClick.AddListener(ShowSettings);

        Image separator = DonkeyUIFactory.Image("Header Separator", rect,
            DonkeyUIElement.Role.Field);
        RectTransform separatorRect = separator.rectTransform;
        separatorRect.anchorMin = new Vector2(0f, 0f);
        separatorRect.anchorMax = new Vector2(1f, 0f);
        separatorRect.offsetMin = Vector2.zero;
        separatorRect.offsetMax = new Vector2(0f, 1f);
        separator.raycastTarget = false;
    }

    private void BuildScenesPage(RectTransform parent)
    {
        Image library = DonkeyUIFactory.Image("Track Library", parent,
            DonkeyUIElement.Role.Field);
        RectTransform libraryRect = library.rectTransform;
        libraryRect.anchorMin = Vector2.zero;
        libraryRect.anchorMax = new Vector2(0f, 1f);
        libraryRect.pivot = Vector2.zero;
        libraryRect.offsetMin = Vector2.zero;
        libraryRect.offsetMax = new Vector2(300f, 0f);

        Image viewportImage = DonkeyUIFactory.Image("Scene Scroll", libraryRect,
            DonkeyUIElement.Role.Field);
        RectTransform viewport = viewportImage.rectTransform;
        DonkeyUIFactory.Stretch(viewport);
        viewportImage.raycastTarget = true;
        Mask mask = viewport.gameObject.AddComponent<Mask>();
        mask.showMaskGraphic = false;

        RectTransform list = DonkeyUIFactory.Rect("Button Grid", viewport);
        sceneGrid = list.gameObject;
        list.anchorMin = new Vector2(0f, 1f);
        list.anchorMax = new Vector2(1f, 1f);
        list.pivot = new Vector2(0.5f, 1f);
        list.offsetMin = Vector2.zero;
        list.offsetMax = Vector2.zero;
        DonkeyUIFactory.Vertical(list, 0, 2);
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

        RectTransform detail = DonkeyUIFactory.Rect("Track Detail", parent);
        detail.anchorMin = Vector2.zero;
        detail.anchorMax = Vector2.one;
        detail.offsetMin = new Vector2(300f, 0f);
        detail.offsetMax = Vector2.zero;

        RectTransform previewRect = DonkeyUIFactory.Rect("Preview Frame", detail);
        DonkeyUIFactory.Anchor(previewRect, new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f), new Vector2(0f, -28f), new Vector2(880f, 495f));
        previewRect.gameObject.AddComponent<CanvasRenderer>();
        Image previewBackground = previewRect.gameObject.AddComponent<Image>();
        previewBackground.sprite = DonkeyUITheme.Instance.RoundedRect;
        previewBackground.type = Image.Type.Sliced;
        previewBackground.color = Color.black;
        Mask previewMask = previewRect.gameObject.AddComponent<Mask>();
        previewMask.showMaskGraphic = true;

        RectTransform imageRect = DonkeyUIFactory.Rect("Preview", previewRect);
        DonkeyUIFactory.Stretch(imageRect);
        imageRect.gameObject.AddComponent<CanvasRenderer>();
        selectedPreview = imageRect.gameObject.AddComponent<RawImage>();
        selectedPreview.color = DonkeyUITheme.Instance.panel;
        selectedPreview.raycastTarget = false;

        selectedTitle = DonkeyUIFactory.Text("Selected Title", detail, "",
            DonkeyUIElement.Role.TitleText);
        DonkeyUIFactory.Anchor(selectedTitle.rectTransform, new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f), new Vector2(0f, -560f), new Vector2(760f, 48f));
        selectedTitle.alignment = TextAnchor.MiddleCenter;

        loadButton = DonkeyUIFactory.Button("Load Track", detail, "Load Track",
            DonkeyUIElement.Role.PrimaryButton);
        DonkeyUIFactory.Anchor(loadButton.GetComponent<RectTransform>(), new Vector2(1f, 0f),
            new Vector2(1f, 0f), new Vector2(-28f, 28f), new Vector2(200f, 44f));
        loadButton.onClick.AddListener(LoadSelectedScene);
        loadButton.interactable = false;
    }

    public void RegisterScene(SceneCardView card)
    {
        if (card == null || sceneCards.Contains(card))
            return;
        sceneCards.Add(card);
        if (sceneCards.Count == 1)
            SelectScene(card);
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

        foreach (SceneCardView item in sceneCards)
            item.SetSelected(item == card);
        loadButton.interactable = true;
    }

    private void LoadSelectedScene()
    {
        if (menuHandler == null || string.IsNullOrEmpty(selectedScenePath))
            return;
        loadButton.interactable = false;
        menuHandler.LoadScene(selectedScenePath);
    }

    public void ShowScenes()
    {
        if (scenesPage == null || settingsPage == null)
            return;
        scenesPage.SetActive(true);
        settingsPage.SetActive(false);
        if (EventSystem.current != null && scenesButton != null)
            EventSystem.current.SetSelectedGameObject(scenesButton.gameObject);
    }

    public void ShowSettings()
    {
        if (scenesPage == null || settingsPage == null)
            return;
        scenesPage.SetActive(false);
        settingsPage.SetActive(true);
        if (settingsPanel != null)
            settingsPanel.Refresh();
        if (EventSystem.current != null && settingsButton != null)
            EventSystem.current.SetSelectedGameObject(settingsButton.gameObject);
    }
}
