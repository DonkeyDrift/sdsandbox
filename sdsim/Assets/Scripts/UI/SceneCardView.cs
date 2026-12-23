using System;
using UnityEngine;
using UnityEngine.UI;

public sealed class SceneCardView : MonoBehaviour
{
    private Button button;
    private Text label;
    private RawImage preview;
    private Image selectionBar;
    private bool selected;

    public string ScenePath { get; private set; }
    public string DisplayName { get { return label.text; } }
    public Texture2D PreviewTexture { get { return preview.texture as Texture2D; } }

    public void Bind(string scenePath, string displayName, Texture2D texture,
        Action<SceneCardView> onSelect)
    {
        EnsureReferences();
        ScenePath = scenePath;
        name = displayName;
        label.text = PrettyName(displayName);
        label.font = DonkeyUITheme.Instance.font;
        label.fontSize = 16;
        label.color = DonkeyUITheme.Instance.text;
        label.alignment = TextAnchor.MiddleLeft;
        label.resizeTextForBestFit = false;
        label.raycastTarget = false;

        if (texture != null)
            preview.texture = texture;
        preview.color = Color.white;
        preview.raycastTarget = false;

        button.onClick.RemoveAllListeners();
        if (onSelect != null)
            button.onClick.AddListener(() => onSelect(this));

        Image background = GetComponent<Image>();
        if (background != null)
        {
            background.sprite = null;
            background.color = Color.white;
            button.targetGraphic = background;
        }

        LayoutElement layout = GetComponent<LayoutElement>();
        if (layout == null)
            layout = gameObject.AddComponent<LayoutElement>();
        layout.minWidth = 0f;
        layout.minHeight = 76f;
        layout.preferredWidth = 260f;
        layout.preferredHeight = 76f;
        layout.flexibleWidth = 1f;

        RectTransform card = transform as RectTransform;
        if (card != null)
            card.localScale = Vector3.one;

        DonkeyUIFactory.Anchor(preview.rectTransform, new Vector2(0f, 0.5f),
            new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(112f, 63f));

        RectTransform labelRect = label.rectTransform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(140f, 8f);
        labelRect.offsetMax = new Vector2(-12f, -8f);

        if (selectionBar == null)
        {
            selectionBar = DonkeyUIFactory.Image("Selection", card,
                DonkeyUIElement.Role.PrimaryButton);
            selectionBar.color = DonkeyUITheme.Instance.accent;
            selectionBar.raycastTarget = false;
            RectTransform barRect = selectionBar.rectTransform;
            barRect.anchorMin = Vector2.zero;
            barRect.anchorMax = new Vector2(0f, 1f);
            barRect.offsetMin = Vector2.zero;
            barRect.offsetMax = new Vector2(3f, 0f);
        }

        SetSelected(false);
        gameObject.SetActive(true);
    }

    public void SetSelected(bool value)
    {
        selected = value;
        if (selectionBar != null)
            selectionBar.gameObject.SetActive(selected);

        Color normal = selected
            ? new Color(0.2f, 0.6f, 0.8f, 0.18f)
            : new Color(1f, 1f, 1f, 0f);
        ColorBlock colors = button.colors;
        colors.normalColor = normal;
        colors.highlightedColor = new Color(1f, 1f, 1f, 0.08f);
        colors.pressedColor = new Color(0.2f, 0.6f, 0.8f, 0.3f);
        colors.selectedColor = new Color(0.2f, 0.6f, 0.8f, 0.24f);
        colors.disabledColor = DonkeyUITheme.Instance.disabled;
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        button.navigation = Navigation.defaultNavigation;
    }

    private void EnsureReferences()
    {
        if (button == null)
            button = GetComponent<Button>();
        if (button == null)
            button = gameObject.AddComponent<Button>();
        if (label == null)
            label = GetComponentInChildren<Text>(true);
        if (preview == null)
            preview = GetComponentInChildren<RawImage>(true);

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
