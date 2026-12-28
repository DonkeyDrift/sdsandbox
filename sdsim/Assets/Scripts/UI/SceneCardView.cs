using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class SceneCardView : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
    IPointerClickHandler
{
    private Button button;
    private Image background;
    private Text label;
    private RawImage preview;
    private bool selected;
    private bool hovered;

    public string ScenePath { get; private set; }
    public string DisplayName { get { return label.text; } }
    public Texture2D PreviewTexture { get { return preview.texture as Texture2D; } }
    public Action<SceneCardView> OpenAction { get; set; }

    public void Bind(string scenePath, string displayName, Texture2D texture,
        Action<SceneCardView> onSelect)
    {
        EnsureReferences();
        ScenePath = scenePath;
        name = displayName;

        DonkeyUITheme theme = DonkeyUITheme.Instance;
        label.text = PrettyName(displayName);
        label.font = theme.font;
        label.fontSize = 15;
        label.fontStyle = FontStyle.Normal;
        label.color = theme.text;
        label.alignment = TextAnchor.MiddleLeft;
        label.resizeTextForBestFit = false;
        label.raycastTarget = false;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Truncate;

        if (texture != null)
            preview.texture = texture;
        preview.color = Color.white;
        preview.raycastTarget = false;

        DonkeyUIElement rootElement = GetComponent<DonkeyUIElement>();
        if (rootElement != null)
            Destroy(rootElement);

        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.targetGraphic = background;
        button.onClick.RemoveAllListeners();
        if (onSelect != null)
            button.onClick.AddListener(() => onSelect(this));

        background.sprite = theme.RoundedRect;
        background.type = Image.Type.Sliced;
        background.pixelsPerUnitMultiplier = 2f;
        background.color = Color.clear;
        background.raycastTarget = true;

        LayoutElement layout = GetComponent<LayoutElement>();
        if (layout == null)
            layout = gameObject.AddComponent<LayoutElement>();
        layout.minWidth = 0f;
        layout.minHeight = 46f;
        layout.preferredWidth = 220f;
        layout.preferredHeight = 50f;
        layout.flexibleWidth = 1f;

        RectTransform card = transform as RectTransform;
        if (card != null)
            card.localScale = Vector3.one;

        DonkeyUIFactory.Anchor(preview.rectTransform, new Vector2(0f, 0.5f),
            new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(68f, 38f));

        RectTransform labelRect = label.rectTransform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(86f, 3f);
        labelRect.offsetMax = new Vector2(-8f, -3f);

        selected = false;
        hovered = false;
        gameObject.SetActive(true);
        RefreshVisual();
    }

    public void SetSelected(bool value)
    {
        SetHighlighted(value);
    }

    public void SetHighlighted(bool value)
    {
        selected = value;
        RefreshVisual();
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        hovered = true;
        RefreshVisual();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        hovered = false;
        RefreshVisual();
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData != null && eventData.clickCount == 2 && OpenAction != null)
            OpenAction(this);
    }

    private void OnEnable()
    {
        DonkeyUITheme.Changed += OnThemeChanged;
        RefreshVisual();
    }

    private void OnDisable()
    {
        DonkeyUITheme.Changed -= OnThemeChanged;
    }

    private void OnThemeChanged()
    {
        if (label != null)
            label.font = DonkeyUITheme.Instance.font;
        RefreshVisual();
    }

    private void RefreshVisual()
    {
        if (background == null || label == null)
            return;
        DonkeyUITheme theme = DonkeyUITheme.Instance;
        if (selected)
            background.color = theme.accent;
        else if (hovered)
            background.color = DonkeyUITheme.IsLight ? new Color(0.84f, 0.85f, 0.88f, 1f) : new Color(0.24f, 0.26f, 0.3f, 1f);
        else
            background.color = Color.clear;
        label.color = selected ? Color.white : theme.text;
    }

    private void EnsureReferences()
    {
        if (button == null)
            button = GetComponent<Button>();
        if (button == null)
            button = gameObject.AddComponent<Button>();
        if (background == null)
            background = GetComponent<Image>();
        if (label == null)
            label = GetComponentInChildren<Text>(true);
        if (preview == null)
            preview = GetComponentInChildren<RawImage>(true);

        if (background == null)
        {
            gameObject.AddComponent<CanvasRenderer>();
            background = gameObject.AddComponent<Image>();
        }
        if (label == null)
            label = DonkeyUIFactory.Text("Text", transform, "");
        if (preview == null)
        {
            RectTransform rect = DonkeyUIFactory.Rect("RawImage", transform);
            rect.gameObject.AddComponent<CanvasRenderer>();
            preview = rect.gameObject.AddComponent<RawImage>();
        }
    }

    private static string PrettyName(string sceneName)
    {
        switch (sceneName)
        {
            case "generated_road":
                return "Generated Road";
            case "generated_track":
                return "Generated Track";
            case "sparkfun_avc":
                return "SparkFun AVC";
            case "roboracingleague_1":
                return "Robot Racing";
            case "mini_monaco":
                return "Mini Monaco";
            case "circuit_launch":
                return "Circuit Launch";
            case "mountain_track":
                return "Mountain Track";
            case "warehouse":
                return "Warehouse";
            case "waveshare":
                return "Waveshare";
            case "warren":
                return "Warren";
            default:
                string[] words = sceneName.Split('_');
                for (int i = 0; i < words.Length; i++)
                {
                    if (string.IsNullOrEmpty(words[i]))
                        continue;
                    words[i] = char.ToUpperInvariant(words[i][0]) + words[i].Substring(1);
                }
                return string.Join(" ", words);
        }
    }
}
