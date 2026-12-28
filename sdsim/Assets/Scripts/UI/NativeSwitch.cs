using UnityEngine;
using UnityEngine.UI;

public sealed class NativeSwitch : MonoBehaviour
{
    private const float TrackWidth = 38f;
    private const float KnobSize = 18f;

    private Toggle toggle;
    private Image trackImage;
    private Image knobImage;
    private RectTransform knobRect;
    private float anim;
    private bool targetOn;

    public Toggle Toggle { get { return toggle; } }

    public static NativeSwitch Create(Transform parent, string name, bool initial)
    {
        Image track = DonkeyUIFactory.PlainImage(name, parent);
        track.sprite = DonkeyUIFactory.CapsuleSprite();
        track.type = Image.Type.Sliced;
        track.pixelsPerUnitMultiplier = 1f;
        track.raycastTarget = true;

        LayoutElement layout = track.gameObject.AddComponent<LayoutElement>();
        layout.minWidth = TrackWidth;
        layout.preferredWidth = TrackWidth;
        layout.minHeight = 22f;
        layout.preferredHeight = 22f;
        layout.flexibleWidth = 0f;
        layout.flexibleHeight = 0f;

        Toggle toggle = track.gameObject.AddComponent<Toggle>();
        toggle.transition = Selectable.Transition.None;
        toggle.targetGraphic = track;
        toggle.graphic = null;
        toggle.navigation = new Navigation { mode = Navigation.Mode.None };
        toggle.SetIsOnWithoutNotify(initial);

        RectTransform knob = DonkeyUIFactory.Rect("Knob", track.rectTransform);
        knob.gameObject.AddComponent<CanvasRenderer>();
        Image knobImage = knob.gameObject.AddComponent<Image>();
        knobImage.sprite = DonkeyUIFactory.CircleSprite();
        knobImage.type = Image.Type.Simple;
        knobImage.color = Color.white;
        knobImage.raycastTarget = false;
        knob.anchorMin = new Vector2(0f, 0.5f);
        knob.anchorMax = new Vector2(0f, 0.5f);
        knob.pivot = new Vector2(0.5f, 0.5f);
        knob.sizeDelta = new Vector2(KnobSize, KnobSize);
        knob.anchoredPosition = new Vector2(KnobCenterMin, 0f);

        NativeSwitch control = track.gameObject.AddComponent<NativeSwitch>();
        control.toggle = toggle;
        control.trackImage = track;
        control.knobImage = knobImage;
        control.knobRect = knob;
        control.targetOn = initial;
        control.anim = initial ? 1f : 0f;
        control.ApplyFrame(control.anim);
        toggle.onValueChanged.AddListener(control.OnToggleChanged);
        return control;
    }

    public void SetIsOnWithoutNotify(bool value)
    {
        if (toggle != null)
            toggle.SetIsOnWithoutNotify(value);
        targetOn = value;
        anim = value ? 1f : 0f;
        ApplyFrame(anim);
    }

    public void RefreshTheme()
    {
        ApplyFrame(anim);
    }

    private void OnToggleChanged(bool value)
    {
        targetOn = value;
    }

    private void Update()
    {
        float target = targetOn ? 1f : 0f;
        if (Mathf.Abs(anim - target) < 0.001f)
            return;
        anim = Mathf.MoveTowards(anim, target, Time.unscaledDeltaTime * 14f);
        ApplyFrame(anim);
    }

    private const float KnobCenterMin = 2f + KnobSize * 0.5f;

    private void ApplyFrame(float t)
    {
        if (trackImage == null || knobRect == null)
            return;
        trackImage.color = Color.Lerp(DonkeyUITheme.Instance.switchOff,
            DonkeyUITheme.Instance.accent, t);
        if (knobImage != null)
            knobImage.color = Color.white;
        float maxCenter = TrackWidth - 2f - KnobSize * 0.5f;
        float x = Mathf.Lerp(KnobCenterMin, maxCenter, t);
        knobRect.anchoredPosition = new Vector2(x, 0f);
    }
}
