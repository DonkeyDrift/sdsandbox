using UnityEngine;

[CreateAssetMenu(fileName = "DonkeyUITheme", menuName = "Donkey/UI Theme")]
public sealed class DonkeyUITheme : ScriptableObject
{
    public Color window = Hex("#1A1C1F");
    public Color panel = Hex("#26292E");
    public Color input = Hex("#262B30");
    public Color button = Hex("#4D4D4D");
    public Color accent = Hex("#3399CC");
    public Color text = Hex("#CCE6E6");
    public Color mutedText = Hex("#8B9A9A");
    public Color statusText = Hex("#999966");
    public Color success = Hex("#5CB85C");
    public Color warning = Hex("#F0AD4E");
    public Color danger = Hex("#D9534F");
    public Color disabled = Hex("#34373C");
    public Font font;

    private static DonkeyUITheme instance;

    public static DonkeyUITheme Instance
    {
        get
        {
            if (instance == null)
            {
                instance = Resources.Load<DonkeyUITheme>("UI/DonkeyUITheme");
                if (instance == null)
                    instance = CreateInstance<DonkeyUITheme>();
            }

            if (instance.font == null)
            {
#if UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
                instance.font = Font.CreateDynamicFontFromOSFont("Helvetica Neue", 16);
#else
                instance.font = Resources.Load<Font>("UI/LiberationSans");
#endif
                if (instance.font == null)
                    instance.font = Resources.Load<Font>("UI/LiberationSans");
                if (instance.font == null)
                    instance.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }

            return instance;
        }
    }

    public Sprite RoundedRect
    {
        get { return Resources.Load<Sprite>("UI/DonkeyRoundedRect"); }
    }

    public Color ForRole(DonkeyUIElement.Role role)
    {
        switch (role)
        {
            case DonkeyUIElement.Role.Window:
                return window;
            case DonkeyUIElement.Role.Panel:
            case DonkeyUIElement.Role.Field:
                return panel;
            case DonkeyUIElement.Role.Input:
            case DonkeyUIElement.Role.Toggle:
            case DonkeyUIElement.Role.Slider:
                return input;
            case DonkeyUIElement.Role.PrimaryButton:
                return accent;
            case DonkeyUIElement.Role.SuccessButton:
                return success;
            case DonkeyUIElement.Role.DangerButton:
                return danger;
            case DonkeyUIElement.Role.SecondaryButton:
                return button;
            default:
                return text;
        }
    }

    public static Color Hex(string value)
    {
        Color color;
        return ColorUtility.TryParseHtmlString(value, out color) ? color : Color.magenta;
    }
}
