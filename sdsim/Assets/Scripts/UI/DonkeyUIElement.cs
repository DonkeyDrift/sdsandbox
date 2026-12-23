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
            }

            image.color = IsButton(role) ? Color.white : theme.ForRole(role);
        }

        if (label != null)
        {
            label.font = theme.font;
            label.resizeTextForBestFit = false;
            label.supportRichText = true;
            label.verticalOverflow = VerticalWrapMode.Truncate;

            switch (role)
            {
                case Role.TitleText:
                    label.color = theme.text;
                    label.fontSize = 28;
                    label.fontStyle = FontStyle.Bold;
                    label.alignment = TextAnchor.MiddleLeft;
                    break;
                case Role.MutedText:
                    label.color = theme.mutedText;
                    label.fontSize = 13;
                    label.alignment = TextAnchor.MiddleLeft;
                    break;
                case Role.AccentText:
                    label.color = theme.accent;
                    label.fontSize = 16;
                    label.fontStyle = FontStyle.Bold;
                    label.alignment = TextAnchor.MiddleLeft;
                    break;
                default:
                    label.color = theme.text;
                    label.fontSize = 16;
                    label.alignment = TextAnchor.MiddleLeft;
                    break;
            }
        }

        if (selectable != null)
        {
            ColorBlock colors = selectable.colors;
            Color normal = theme.ForRole(role);
            colors.normalColor = IsButton(role) ? normal : Color.white;
            colors.highlightedColor = role == Role.SecondaryButton ? theme.accent : normal;
            colors.pressedColor = theme.accent;
            colors.selectedColor = theme.accent;
            colors.disabledColor = theme.disabled;
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.12f;
            selectable.colors = colors;
        }
    }

    private static bool IsButton(Role value)
    {
        return value == Role.SecondaryButton || value == Role.PrimaryButton ||
               value == Role.SuccessButton || value == Role.DangerButton;
    }
}
