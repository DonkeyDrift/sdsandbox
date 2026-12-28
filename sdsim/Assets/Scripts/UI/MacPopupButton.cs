using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class MacPopupButton : MonoBehaviour
{
    private static MacPopupButton openPopup;

    private Image faceImage;
    private Text valueText;
    private Image chevronImage;
    private Button faceButton;
    private string[] options;
    private Func<string> getter;
    private Action<string> setter;
    private Func<string, string> labelFor;
    private string currentValue;
    private GameObject backdropObject;
    private GameObject panelObject;

    public static bool AnyOpen
    {
        get { return openPopup != null; }
    }

    public static MacPopupButton Create(Transform parent, string name, string[] optionList,
        Func<string> get, Action<string> set, Func<string, string> labelFormatter = null)
    {
        Image face = DonkeyUIFactory.PlainImage(name, parent);
        face.color = Color.white;
        face.raycastTarget = true;

        Button button = face.gameObject.AddComponent<Button>();
        button.targetGraphic = face;
        button.navigation = new Navigation { mode = Navigation.Mode.None };

        Outline outline = face.gameObject.AddComponent<Outline>();
        outline.effectColor = DonkeyUITheme.Instance.inputBorder;
        outline.effectDistance = new Vector2(1f, 1f);

        LayoutElement layout = face.gameObject.AddComponent<LayoutElement>();
        layout.minWidth = 130f;
        layout.preferredWidth = 170f;
        layout.minHeight = 28f;
        layout.preferredHeight = 30f;
        layout.flexibleWidth = 0f;

        Text value = DonkeyUIFactory.Text("Value", face.rectTransform, "",
            DonkeyUIElement.Role.BodyText);
        DonkeyUIFactory.Stretch(value.rectTransform, 10f, 0f, 28f, 0f);
        value.alignment = TextAnchor.MiddleLeft;
        value.fontSize = 14;
        value.horizontalOverflow = HorizontalWrapMode.Overflow;
        value.raycastTarget = false;

        RectTransform chevronRect = DonkeyUIFactory.Rect("Chevron", face.rectTransform);
        chevronRect.gameObject.AddComponent<CanvasRenderer>();
        Image chevron = chevronRect.gameObject.AddComponent<Image>();
        chevron.sprite = DonkeyUIFactory.TriangleSprite();
        chevron.type = Image.Type.Simple;
        chevron.raycastTarget = false;
        DonkeyUIFactory.Anchor(chevronRect, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(-10f, -0.5f), new Vector2(10f, 7f));

        MacPopupButton popup = face.gameObject.AddComponent<MacPopupButton>();
        popup.faceImage = face;
        popup.faceButton = button;
        popup.valueText = value;
        popup.chevronImage = chevron;
        popup.options = optionList;
        popup.getter = get;
        popup.setter = set;
        popup.labelFor = labelFormatter;
        popup.ApplyTheme();
        popup.RefreshLabel();
        button.onClick.AddListener(popup.ToggleOpen);
        return popup;
    }

    public void ApplyTheme()
    {
        if (faceImage == null || faceButton == null)
            return;
        DonkeyUITheme theme = DonkeyUITheme.Instance;
        faceImage.color = Color.white;
        Color baseColor = theme.button;
        ColorBlock colors = faceButton.colors;
        colors.normalColor = baseColor;
        colors.highlightedColor = Color.Lerp(baseColor, DonkeyUITheme.IsLight ? Color.black : Color.white,
            DonkeyUITheme.IsLight ? 0.05f : 0.1f);
        colors.pressedColor = Color.Lerp(baseColor, Color.black, 0.15f);
        colors.selectedColor = baseColor;
        colors.disabledColor = theme.disabled;
        colors.fadeDuration = 0.06f;
        faceButton.colors = colors;

        Outline outline = faceImage.GetComponent<Outline>();
        if (outline != null)
            outline.effectColor = theme.inputBorder;
        if (chevronImage != null)
            chevronImage.color = theme.mutedText;
        if (valueText != null)
            valueText.color = theme.text;
        RefreshLabel();
    }

    public void RefreshLabel()
    {
        if (getter == null || valueText == null)
            return;
        currentValue = getter();
        valueText.text = labelFor != null ? labelFor(currentValue) : currentValue;
        valueText.color = DonkeyUITheme.Instance.text;
    }

    private void ToggleOpen()
    {
        if (panelObject != null)
            Close();
        else
            Open();
    }

    private void Open()
    {
        if (openPopup != null && openPopup != this)
            openPopup.Close();
        Close();

        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas != null)
            canvas = canvas.rootCanvas;
        if (canvas == null)
            return;

        openPopup = this;
        Transform host = canvas.transform;
        RectTransform rect = faceImage.rectTransform;
        DonkeyUITheme theme = DonkeyUITheme.Instance;

        Image backdropImage = DonkeyUIFactory.PlainImage("Dropdown Backdrop", host);
        backdropImage.sprite = null;
        DonkeyUIFactory.Stretch(backdropImage.rectTransform);
        backdropImage.color = new Color(0f, 0f, 0f, 0f);
        backdropImage.raycastTarget = true;
        Button backdropButton = backdropImage.gameObject.AddComponent<Button>();
        backdropButton.transition = Selectable.Transition.None;
        backdropButton.navigation = new Navigation { mode = Navigation.Mode.None };
        backdropButton.onClick.AddListener(Close);
        backdropObject = backdropImage.gameObject;

        string current = getter != null ? getter() : currentValue;
        List<string> items = new List<string>();
        if (options != null)
            items.AddRange(options);
        if (!string.IsNullOrEmpty(current) && !items.Contains(current))
            items.Add(current);
        if (items.Count == 0)
            items.Add(current ?? "");

        Image panel = DonkeyUIFactory.PlainImage("Dropdown Popup", host);
        panel.color = theme.popupSurface;
        panel.raycastTarget = true;
        panel.transform.SetAsLastSibling();
        Outline outline = panel.gameObject.AddComponent<Outline>();
        outline.effectColor = theme.inputBorder;
        outline.effectDistance = new Vector2(1f, 1f);
        Shadow shadow = panel.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.35f);
        shadow.effectDistance = new Vector2(0f, -3f);

        VerticalLayoutGroup layout = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(5, 5, 5, 5);
        layout.spacing = 2;
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        float rowHeight = 28f;
        float spacing = 2f;
        float totalHeight = items.Count * rowHeight + (items.Count - 1) * spacing + layout.padding.top + layout.padding.bottom;
        float faceWidth = rect.rect.width > 10f ? rect.rect.width : 150f;
        float scale = canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;
        float screenWidth = faceWidth * scale;
        float screenHeight = totalHeight * scale;

        RectTransform panelRect = panel.rectTransform;
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.zero;
        panelRect.pivot = new Vector2(0f, 1f);
        panelRect.sizeDelta = new Vector2(faceWidth, totalHeight);

        Vector3[] corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        float x = Mathf.Clamp(corners[0].x, 8f, Mathf.Max(8f, Screen.width - screenWidth - 8f));
        float belowTop = corners[0].y - 4f;
        float y;
        if (belowTop - screenHeight >= 8f)
            y = belowTop;
        else
            y = corners[1].y + 4f + screenHeight;
        panelRect.position = new Vector3(x, y, 0f);
        panelObject = panel.gameObject;

        foreach (string item in items)
        {
            string opt = item;
            bool selected = opt == current;
            Image rowImage = DonkeyUIFactory.PlainImage("Option", panelRect);
            rowImage.pixelsPerUnitMultiplier = 2.5f;
            rowImage.color = selected ? theme.accent : Color.clear;
            rowImage.raycastTarget = true;

            LayoutElement rowLayout = rowImage.gameObject.AddComponent<LayoutElement>();
            rowLayout.minHeight = rowHeight;
            rowLayout.preferredHeight = rowHeight;
            rowLayout.flexibleHeight = 0f;

            Button rowButton = rowImage.gameObject.AddComponent<Button>();
            rowButton.transition = Selectable.Transition.None;
            rowButton.targetGraphic = rowImage;
            rowButton.navigation = new Navigation { mode = Navigation.Mode.None };

            string display = labelFor != null ? labelFor(opt) : opt;
            Text label = DonkeyUIFactory.Text("Text", rowImage.rectTransform, display,
                DonkeyUIElement.Role.BodyText);
            DonkeyUIFactory.Stretch(label.rectTransform, 10f, 0f, 8f, 0f);
            label.alignment = TextAnchor.MiddleLeft;
            label.fontSize = 14;
            label.color = selected ? Color.white : theme.text;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.raycastTarget = false;

            EventTrigger trigger = rowImage.gameObject.AddComponent<EventTrigger>();
            EventTrigger.Entry enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            Image capturedRow = rowImage;
            bool capturedSelected = selected;
            enter.callback.AddListener(_ =>
            {
                capturedRow.color = capturedSelected ? theme.accent : theme.hoverFill;
            });
            EventTrigger.Entry exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ =>
            {
                capturedRow.color = capturedSelected ? theme.accent : Color.clear;
            });
            trigger.triggers.Add(enter);
            trigger.triggers.Add(exit);

            rowButton.onClick.AddListener(() =>
            {
                if (setter != null)
                    setter(opt);
                RefreshLabel();
                Close();
            });
        }
    }

    public static void CloseAll()
    {
        if (openPopup != null)
            openPopup.Close();
    }

    public void Close()
    {
        if (panelObject != null)
        {
            Destroy(panelObject);
            panelObject = null;
        }
        if (backdropObject != null)
        {
            Destroy(backdropObject);
            backdropObject = null;
        }
        if (openPopup == this)
            openPopup = null;
    }

    private void Update()
    {
        if (panelObject != null && Input.GetKeyDown(KeyCode.Escape))
            Close();
    }

    private void OnDisable()
    {
        Close();
    }

    private void OnDestroy()
    {
        Close();
    }
}
