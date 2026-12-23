using UnityEngine;
using UnityEngine.UI;

public static class DonkeyUIFactory
{
    public static RectTransform Rect(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        RectTransform rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    public static Image Image(string name, Transform parent, DonkeyUIElement.Role role)
    {
        RectTransform rect = Rect(name, parent);
        CanvasRenderer renderer = rect.gameObject.AddComponent<CanvasRenderer>();
        renderer.cullTransparentMesh = false;
        Image image = rect.gameObject.AddComponent<Image>();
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
        Image image = Image(name, parent, role);
        RectTransform rect = image.rectTransform;
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;

        Text label = Text("Label", rect, value);
        Stretch(label.rectTransform, 12f, 4f, 12f, 4f);
        label.alignment = TextAnchor.MiddleCenter;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;

        LayoutElement layout = rect.gameObject.AddComponent<LayoutElement>();
        layout.minHeight = 44f;
        layout.preferredHeight = 44f;

        DonkeyUIElement element = rect.gameObject.GetComponent<DonkeyUIElement>();
        element.Apply();
        return button;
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
