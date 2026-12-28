using System;
using System.Runtime.InteropServices;
using UnityEngine;

[CreateAssetMenu(fileName = "DonkeyUITheme", menuName = "Donkey/UI Theme")]
public sealed class DonkeyUITheme : ScriptableObject
{
    private const string ObjCLibrary = "/usr/lib/libobjc.dylib";

    [DllImport(ObjCLibrary, EntryPoint = "objc_getClass", CharSet = CharSet.Ansi)]
    private static extern IntPtr ObjcGetClass(string name);

    [DllImport(ObjCLibrary, EntryPoint = "sel_registerName", CharSet = CharSet.Ansi)]
    private static extern IntPtr SelRegisterName(string name);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendMessage(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendMessagePtrArg(IntPtr receiver, IntPtr selector, IntPtr arg);

    public Color window = Hex("#1C1D20");
    public Color glassSidebarTint = new Color(0f, 0f, 0f, 0f);
    public Color contentSurface = Hex("#1E1F23");
    public Color panel = Hex("#26292E");
    public Color input = Hex("#2C2F36");
    public Color button = Hex("#3A3D44");
    public Color accent = Hex("#0A84FF");
    public Color text = Hex("#ECECEE");
    public Color mutedText = Hex("#8E8E93");
    public Color statusText = Hex("#999966");
    public Color success = Hex("#5CB85C");
    public Color warning = Hex("#F0AD4E");
    public Color danger = Hex("#D9534F");
    public Color disabled = Hex("#34373C");
    public Font font;

    public static string ThemeMode { get; private set; } = "auto";
    public static bool IsLight { get; private set; }
    public static event Action Changed;

    private bool currentIsLight;

    public Color hairline
    {
        get { return currentIsLight ? new Color(0f, 0f, 0f, 0.08f) : new Color(1f, 1f, 1f, 0.06f); }
    }

    public Color inputBorder
    {
        get { return currentIsLight ? new Color(0f, 0f, 0f, 0.16f) : new Color(1f, 1f, 1f, 0.10f); }
    }

    public Color hoverFill
    {
        get { return currentIsLight ? new Color(0f, 0f, 0f, 0.06f) : new Color(1f, 1f, 1f, 0.08f); }
    }

    public Color switchOff
    {
        get { return currentIsLight ? new Color(0.79f, 0.79f, 0.82f, 1f) : new Color(0.29f, 0.30f, 0.33f, 1f); }
    }

    public Color segmentBg
    {
        get { return currentIsLight ? new Color(0.88f, 0.88f, 0.90f, 1f) : new Color(0.15f, 0.16f, 0.18f, 1f); }
    }

    public Color segmentActive
    {
        get { return currentIsLight ? Color.white : new Color(0.36f, 0.38f, 0.43f, 1f); }
    }

    public Color popupSurface
    {
        get { return currentIsLight ? new Color(0.97f, 0.97f, 0.98f, 1f) : new Color(0.18f, 0.19f, 0.22f, 1f); }
    }

    private static DonkeyUITheme instance;
#if UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
    private static Font macSystemFont;
#endif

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

#if UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            if (macSystemFont == null)
                macSystemFont = Font.CreateDynamicFontFromOSFont(".AppleSystemUIFont", 14);
            if (macSystemFont != null)
            {
                instance.font = macSystemFont;
                return instance;
            }
#endif

            if (instance.font == null)
                instance.font = Resources.Load<Font>("UI/LiberationSans");
            if (instance.font == null)
                instance.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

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

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void InitializePreferences()
    {
        string themeMode = GetCommandLineValue("-uiTheme") ?? PlayerPrefs.GetString("uiTheme", "auto");
        string langMode = GetCommandLineValue("-uiLanguage") ?? PlayerPrefs.GetString("uiLanguage", "auto");
        ApplyPreferences(themeMode, langMode, false);
    }

    private static string GetCommandLineValue(string flag)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == flag)
                return args[i + 1];
        }
        return null;
    }

    public static void ApplyPreferences(string themeMode, string langMode, bool save)
    {
        if (themeMode != "light" && themeMode != "dark")
            themeMode = "auto";
        if (langMode != "en" && langMode != "zh")
            langMode = "auto";

        ThemeMode = themeMode;
        IsLight = ResolveLight(themeMode);
        DonkeyStrings.SetLanguageMode(langMode);

        Instance.ApplyPalette(IsLight);

        if (save)
        {
            PlayerPrefs.SetString("uiTheme", ThemeMode);
            PlayerPrefs.SetString("uiLanguage", DonkeyStrings.LanguageMode);
            PlayerPrefs.Save();
        }

        if (Changed != null)
            Changed();
    }

    public static void TickAutoFollow()
    {
        bool themeChanged = ThemeMode == "auto" && ResolveLight("auto") != IsLight;
        bool langChanged = DonkeyStrings.LanguageMode == "auto" &&
                           DonkeyStrings.IsSystemChinese() != DonkeyStrings.IsChinese;
        if (themeChanged || langChanged)
            ApplyPreferences(ThemeMode, DonkeyStrings.LanguageMode, false);
    }

    private static bool ResolveLight(string mode)
    {
        if (mode == "light")
            return true;
        if (mode == "dark")
            return false;
        return !IsSystemDarkMode();
    }

    private static bool IsSystemDarkMode()
    {
        if (Application.platform == RuntimePlatform.OSXPlayer || Application.platform == RuntimePlatform.OSXEditor)
        {
            IntPtr defaults = SendMessage(ObjcGetClass("NSUserDefaults"),
                SelRegisterName("standardUserDefaults"));
            IntPtr utf8 = Marshal.StringToHGlobalAnsi("AppleInterfaceStyle");
            IntPtr nsKey = SendMessagePtrArg(ObjcGetClass("NSString"),
                SelRegisterName("stringWithUTF8String:"), utf8);
            Marshal.FreeHGlobal(utf8);
            IntPtr value = defaults != IntPtr.Zero
                ? SendMessagePtrArg(defaults, SelRegisterName("stringForKey:"), nsKey)
                : IntPtr.Zero;
            if (value == IntPtr.Zero)
                return false;
            IntPtr strPtr = SendMessage(value, SelRegisterName("UTF8String"));
            string style = strPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(strPtr) : null;
            return string.Equals(style, "Dark", StringComparison.OrdinalIgnoreCase);
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        try
        {
            object value = Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1);
            if (value is int lightValue)
                return lightValue == 0;
        }
        catch { }
#endif
        return false;
    }

    private void ApplyPalette(bool light)
    {
        currentIsLight = light;
        if (light)
        {
            window = Hex("#EBECEF");
            glassSidebarTint = new Color(0f, 0f, 0f, 0f);
            contentSurface = Hex("#F6F6F8");
            panel = Hex("#EBECEF");
            input = Hex("#FFFFFF");
            button = Hex("#E9E9EE");
            accent = Hex("#007AFF");
            text = Hex("#1D1D1F");
            mutedText = Hex("#6E6E73");
            disabled = Hex("#D8D8DE");
        }
        else
        {
            window = Hex("#1C1D20");
            glassSidebarTint = new Color(0f, 0f, 0f, 0f);
            contentSurface = Hex("#1E1F23");
            panel = Hex("#26292E");
            input = Hex("#2C2F36");
            button = Hex("#3A3D44");
            accent = Hex("#0A84FF");
            text = Hex("#ECECEE");
            mutedText = Hex("#8E8E93");
            disabled = Hex("#34373C");
        }
    }
}
