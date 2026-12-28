using UnityEngine;
using UnityEngine.UI;

public static class DonkeyUIFactory
{
    private static Sprite circleSprite;
    private static Sprite capsuleSprite;
    private static Sprite gearSprite;
    private static Sprite triangleSprite;

    public static RectTransform Rect(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    public static UnityEngine.UI.Image PlainImage(string name, Transform parent)
    {
        RectTransform rect = Rect(name, parent);
        CanvasRenderer renderer = rect.gameObject.AddComponent<CanvasRenderer>();
        renderer.cullTransparentMesh = false;
        UnityEngine.UI.Image image = rect.gameObject.AddComponent<UnityEngine.UI.Image>();
        image.sprite = DonkeyUITheme.Instance.RoundedRect;
        image.type = UnityEngine.UI.Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = 2f;
        return image;
    }

    public static UnityEngine.UI.Image Image(string name, Transform parent, DonkeyUIElement.Role role)
    {
        RectTransform rect = Rect(name, parent);
        CanvasRenderer renderer = rect.gameObject.AddComponent<CanvasRenderer>();
        renderer.cullTransparentMesh = false;
        UnityEngine.UI.Image image = rect.gameObject.AddComponent<UnityEngine.UI.Image>();
        DonkeyUIElement element = rect.gameObject.AddComponent<DonkeyUIElement>();
        element.role = role;
        element.Apply();
        return image;
    }

    public static Text Text(string name, Transform parent, string value,
        DonkeyUIElement.Role role = DonkeyUIElement.Role.BodyText)
    {
        RectTransform rect = Rect(name, parent);
        rect.gameObject.AddComponent<CanvasRenderer>();
        Text label = rect.gameObject.AddComponent<Text>();
        label.text = value;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        DonkeyUIElement element = rect.gameObject.AddComponent<DonkeyUIElement>();
        element.role = role;
        element.Apply();
        return label;
    }

    public static Button Button(string name, Transform parent, string value,
        DonkeyUIElement.Role role = DonkeyUIElement.Role.SecondaryButton)
    {
        UnityEngine.UI.Image image = PlainImage(name, parent);
        RectTransform rect = image.rectTransform;
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None };

        Text label = Text("Label", rect, value);
        Stretch(label.rectTransform, 10f, 0f, 10f, 0f);
        label.alignment = TextAnchor.MiddleCenter;
        label.fontSize = 14;
        label.fontStyle = FontStyle.Normal;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.raycastTarget = false;

        LayoutElement layout = rect.gameObject.AddComponent<LayoutElement>();
        layout.minHeight = 28f;
        layout.preferredHeight = 30f;

        ApplyButtonColors(button, role);
        return button;
    }

    public static void ApplyButtonColors(Button button, DonkeyUIElement.Role role)
    {
        if (button == null)
            return;
        DonkeyUITheme theme = DonkeyUITheme.Instance;
        UnityEngine.UI.Image image = button.targetGraphic as UnityEngine.UI.Image;
        if (image != null)
        {
            image.color = Color.white;
            image.sprite = theme.RoundedRect;
            image.type = UnityEngine.UI.Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 2f;
        }

        Color baseColor = theme.ForRole(role);
        ColorBlock colors = button.colors;
        colors.normalColor = baseColor;
        bool isLight = DonkeyUITheme.IsLight;
        colors.highlightedColor = Color.Lerp(baseColor, isLight ? Color.black : Color.white,
            isLight ? 0.06f : 0.12f);
        colors.pressedColor = Color.Lerp(baseColor, Color.black, 0.18f);
        colors.selectedColor = baseColor;
        colors.disabledColor = role == DonkeyUIElement.Role.PrimaryButton
            ? (isLight ? new Color(0.78f, 0.79f, 0.82f, 1f) : new Color(0.22f, 0.23f, 0.26f, 1f))
            : (isLight ? new Color(0.88f, 0.88f, 0.90f, 1f) : new Color(0.20f, 0.21f, 0.24f, 1f));
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        button.colors = colors;
        if (image != null)
            image.CrossFadeColor(button.interactable ? colors.normalColor : colors.disabledColor,
                0f, true, true);

        Text label = button.GetComponentInChildren<Text>(true);
        if (label != null)
            label.color = role == DonkeyUIElement.Role.PrimaryButton ? Color.white : theme.text;
    }

    public static Sprite CircleSprite()
    {
        if (circleSprite != null)
            return circleSprite;
        const int size = 64;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.hideFlags = HideFlags.HideAndDontSave;
        float center = (size - 1) * 0.5f;
        float radius = size * 0.5f - 1f;
        Color[] pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - center;
                float dy = y - center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(radius + 0.5f - dist);
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();
        circleSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 200f);
        return circleSprite;
    }

    public static Sprite CapsuleSprite()
    {
        if (capsuleSprite != null)
            return capsuleSprite;
        const int width = 64;
        const int height = 44;
        const float radius = 22f;
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
        tex.hideFlags = HideFlags.HideAndDontSave;
        Color[] pixels = new Color[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float qx = Mathf.Abs(x + 0.5f - width * 0.5f) - (width * 0.5f - radius);
                float qy = Mathf.Abs(y + 0.5f - height * 0.5f) - (height * 0.5f - radius);
                float dx = Mathf.Max(qx, 0f);
                float dy = Mathf.Max(qy, 0f);
                float dist = Mathf.Sqrt(dx * dx + dy * dy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
                float alpha = Mathf.Clamp01(0.5f - dist);
                pixels[y * width + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();
        capsuleSprite = Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f),
            200f, 0, SpriteMeshType.FullRect, new Vector4(22f, 22f, 22f, 22f));
        return capsuleSprite;
    }

    public static Sprite GearSprite()
    {
        if (gearSprite != null)
            return gearSprite;
        const int size = 48;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.hideFlags = HideFlags.HideAndDontSave;
        float center = (size - 1) * 0.5f;
        Color[] pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - center;
                float dy = y - center;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float angle = Mathf.Atan2(dy, dx);
                float wave = Mathf.Cos(angle * 8f);
                float tooth = Mathf.SmoothStep(-1f, 1f, wave * 2.2f);
                float outer = Mathf.Lerp(15.5f, 21f, tooth);
                float outerAlpha = Mathf.Clamp01(outer + 0.6f - r);
                float innerAlpha = Mathf.Clamp01(r - 7.5f + 0.6f);
                float alpha = outerAlpha * innerAlpha;
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();
        gearSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 200f);
        return gearSprite;
    }

    public static Sprite TriangleSprite()
    {
        if (triangleSprite != null)
            return triangleSprite;
        const int width = 24;
        const int height = 16;
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
        tex.hideFlags = HideFlags.HideAndDontSave;
        Color[] pixels = new Color[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float px = x + 0.5f;
                float py = y + 0.5f;
                float left = 4f + (14f - py) * 0.5f;
                float right = 20f - (14f - py) * 0.5f;
                float dx = Mathf.Min(px - left, right - px);
                float dy = py - 2f;
                float dist = Mathf.Min(dx, dy);
                pixels[y * width + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(dist));
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();
        triangleSprite = Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 200f);
        return triangleSprite;
    }

    public static void Stretch(RectTransform rect, float left = 0f, float bottom = 0f,
        float right = 0f, float top = 0f)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(-right, -top);
    }

    public static void Anchor(RectTransform rect, Vector2 anchor, Vector2 pivot,
        Vector2 position, Vector2 size)
    {
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    public static VerticalLayoutGroup Vertical(RectTransform rect, int padding = 10,
        int spacing = 10)
    {
        VerticalLayoutGroup layout = rect.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(padding, padding, padding, padding);
        layout.spacing = spacing;
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        return layout;
    }

    public static ContentSizeFitter FitContent(RectTransform rect)
    {
        ContentSizeFitter fitter = rect.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        return fitter;
    }
}
