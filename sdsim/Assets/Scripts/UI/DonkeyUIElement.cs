using UnityEngine;
using UnityEngine.UI;

public sealed class DonkeyUIElement : MonoBehaviour
{
    public enum Role
    {
        Window,
        Panel,
        Field,
        Input,
        Toggle,
        Slider,
        SecondaryButton,
        PrimaryButton,
        SuccessButton,
        DangerButton,
        TitleText,
        BodyText,
        MutedText,
        AccentText
    }

    public Role role = Role.BodyText;

    private void Awake()
    {
        Apply();
    }

    public void Apply()
    {
        DonkeyUITheme theme = DonkeyUITheme.Instance;
        Image image = GetComponent<Image>();
        Text label = GetComponent<Text>();
        Selectable selectable = GetComponent<Selectable>();

        if (image != null)
        {
            if (role != Role.TitleText && role != Role.BodyText &&
                role != Role.MutedText && role != Role.AccentText)
            {
                image.sprite = theme.RoundedRect;
                image.type = Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = 2f;
            }

            image.color = IsButton(role) ? Color.white : theme.ForRole(role);
        }

        if (label != null)
        {
            label.font = theme.font;
            label.resizeTextForBestFit = false;
            label.supportRichText = false;
            label.verticalOverflow = VerticalWrapMode.Truncate;

            switch (role)
            {
                case Role.TitleText:
                    label.color = theme.text;
                    label.fontSize = 22;
                    label.fontStyle = FontStyle.Bold;
                    label.alignment = TextAnchor.MiddleLeft;
                    break;
                case Role.MutedText:
                    label.color = theme.mutedText;
                    label.fontSize = 12;
                    label.fontStyle = FontStyle.Normal;
                    label.alignment = TextAnchor.MiddleLeft;
                    break;
                case Role.AccentText:
                    label.color = theme.accent;
                    label.fontSize = 14;
                    label.fontStyle = FontStyle.Bold;
                    label.alignment = TextAnchor.MiddleLeft;
                    break;
                default:
                    label.color = theme.text;
                    label.fontSize = 14;
                    label.fontStyle = FontStyle.Normal;
                    label.alignment = TextAnchor.MiddleLeft;
                    break;
            }
        }

        if (selectable != null)
        {
            if (IsButton(role))
            {
                Color baseColor = theme.ForRole(role);
                ColorBlock colors = selectable.colors;
                colors.normalColor = baseColor;
                colors.highlightedColor = Color.Lerp(baseColor, Color.white, 0.12f);
                colors.pressedColor = Color.Lerp(baseColor, Color.black, 0.18f);
                colors.selectedColor = baseColor;
                colors.disabledColor = role == Role.PrimaryButton
                    ? new Color(0.22f, 0.23f, 0.26f, 1f)
                    : new Color(0.20f, 0.21f, 0.24f, 1f);
                colors.colorMultiplier = 1f;
                colors.fadeDuration = 0.08f;
                selectable.colors = colors;
            }
            else
            {
                ColorBlock colors = selectable.colors;
                colors.normalColor = Color.white;
                colors.highlightedColor = Color.white;
                colors.pressedColor = Color.white;
                colors.selectedColor = Color.white;
                colors.disabledColor = Color.white;
                colors.fadeDuration = 0f;
                selectable.colors = colors;
            }
        }
    }

    private static bool IsButton(Role value)
    {
        return value == Role.SecondaryButton || value == Role.PrimaryButton ||
               value == Role.SuccessButton || value == Role.DangerButton;
    }
}
