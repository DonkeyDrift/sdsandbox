using System;
using System.Runtime.InteropServices;
using UnityEngine;

public static class DonkeyStrings
{
    private const string ObjCLibrary = "/usr/lib/libobjc.dylib";

    [DllImport(ObjCLibrary, EntryPoint = "objc_getClass", CharSet = CharSet.Ansi)]
    private static extern System.IntPtr ObjcGetClass(string name);

    [DllImport(ObjCLibrary, EntryPoint = "sel_registerName", CharSet = CharSet.Ansi)]
    private static extern System.IntPtr SelRegisterName(string name);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern System.IntPtr SendMessage(System.IntPtr receiver, System.IntPtr selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern System.IntPtr SendMessagePtrArg(System.IntPtr receiver, System.IntPtr selector, System.IntPtr arg);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern System.IntPtr SendMessageIndex(System.IntPtr receiver, System.IntPtr selector, ulong index);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern long SendMessageLongResult(System.IntPtr receiver, System.IntPtr selector);

    public static string LanguageMode { get; private set; } = "auto";
    public static bool IsChinese { get; private set; }

    public static void SetLanguageMode(string mode)
    {
        if (mode != "en" && mode != "zh")
            mode = "auto";
        LanguageMode = mode;
        IsChinese = ResolveChinese(mode);
    }

    public static bool IsSystemChinese()
    {
        if (Application.platform == RuntimePlatform.OSXPlayer || Application.platform == RuntimePlatform.OSXEditor)
        {
            IntPtr langs = SendMessage(ObjcGetClass("NSLocale"), SelRegisterName("preferredLanguages"));
            long count = langs != System.IntPtr.Zero
                ? SendMessageLongResult(langs, SelRegisterName("count"))
                : 0L;
            if (count > 0L)
            {
                IntPtr first = SendMessageIndex(langs, SelRegisterName("objectAtIndex:"), 0UL);
                if (first != System.IntPtr.Zero)
                {
                    System.IntPtr utf8 = SendMessage(first, SelRegisterName("UTF8String"));
                    string lang = Marshal.PtrToStringAnsi(utf8);
                    if (!string.IsNullOrEmpty(lang))
                        return lang.ToLowerInvariant().StartsWith("zh");
                }
            }
        }
        return Application.systemLanguage == SystemLanguage.ChineseSimplified;
    }

    private static bool ResolveChinese(string mode)
    {
        if (mode == "zh")
            return true;
        if (mode == "en")
            return false;
        return IsSystemChinese();
    }

    public static string Get(string key)
    {
        if (!IsChinese)
            return En(key);
        return Zh(key);
    }

    private static string En(string key)
    {
        switch (key)
        {
            case "Settings": return "Settings";
            case "Appearance": return "Appearance";
            case "Theme": return "Theme";
            case "Language": return "Language";
            case "FrostedSidebar": return "Frosted Sidebar";
            case "Auto": return "Auto";
            case "Light": return "Light";
            case "Dark": return "Dark";
            case "Save": return "Save";
            case "UnsavedHint": return "Click Save to apply your changes.";
            case "LoadTrack": return "Load Track";
            case "Connection": return "Connection";
            case "PublicPort": return "Public port";
            case "PrivatePort": return "Private API port";
            case "PrivateKey": return "Private API key";
            case "Show": return "Show";
            case "Hide": return "Hide";
            case "Randomize": return "Randomize";
            case "Performance": return "Performance";
            case "FpsLimit": return "FPS limit";
            case "TimeScale": return "Time scale";
            case "Timeout": return "Timeout (seconds)";
            case "MaxSplit": return "Max split screen";
            case "WorldGen": return "World Generation";
            case "GenTrees": return "Generate trees";
            case "GenCones": return "Generate random cones";
            case "RandomLight": return "Random light";
            case "UseSeed": return "Use fixed seed";
            case "Seed": return "Seed";
            case "DrivingTelemetry": return "Driving & Telemetry";
            case "ExtTelemetry": return "Extended telemetry";
            case "RaceCameras": return "Race cameras";
            case "OverheadCam": return "Overhead camera";
            case "DrawLidar": return "Draw LiDAR";
            case "PaceCar": return "Pace car";
            case "ManualDriving": return "Manual driving";
            case "StorageSystem": return "Storage & System";
            case "LogDir": return "Log directory";
            case "Browse": return "Browse";
            case "Version": return "Installed version";
            case "DownloadUpdate": return "Download update";
            case "DriveControls": return "Drive Controls";
            case "Manual": return "Manual";
            case "ManualRecord": return "Manual + Record";
            case "NeuralNetwork": return "Neural Network";
            case "PidRecord": return "PID + Record";
            case "RegenerateTrack": return "Regenerate Track";
            case "ExitToScenes": return "Exit to Scenes";
            case "Stop": return "Stop";
            default: return key;
        }
    }

    private static string Zh(string key)
    {
        switch (key)
        {
            case "Settings": return "设置";
            case "Appearance": return "外观";
            case "Theme": return "主题模式";
            case "Language": return "语言";
            case "FrostedSidebar": return "毛玻璃侧边栏";
            case "Auto": return "跟随系统";
            case "Light": return "浅色";
            case "Dark": return "深色";
            case "Save": return "保存";
            case "UnsavedHint": return "更改尚未保存，点击保存后生效。";
            case "LoadTrack": return "加载赛道";
            case "Connection": return "连接";
            case "PublicPort": return "对外端口";
            case "PrivatePort": return "私有 API 端口";
            case "PrivateKey": return "私有 API 密钥";
            case "Show": return "显示";
            case "Hide": return "隐藏";
            case "Randomize": return "随机生成";
            case "Performance": return "性能";
            case "FpsLimit": return "帧率上限";
            case "TimeScale": return "时间缩放";
            case "Timeout": return "超时时间（秒）";
            case "MaxSplit": return "最大分屏数";
            case "WorldGen": return "场景生成";
            case "GenTrees": return "生成树木";
            case "GenCones": return "生成随机锥桶";
            case "RandomLight": return "随机光照";
            case "UseSeed": return "使用固定随机种子";
            case "Seed": return "随机种子";
            case "DrivingTelemetry": return "驾驶与遥测";
            case "ExtTelemetry": return "扩展遥测";
            case "RaceCameras": return "竞速视角";
            case "OverheadCam": return "俯视相机";
            case "DrawLidar": return "显示激光雷达";
            case "PaceCar": return "领航车模式";
            case "ManualDriving": return "手动驾驶";
            case "StorageSystem": return "存储与系统";
            case "LogDir": return "日志目录";
            case "Browse": return "浏览";
            case "Version": return "当前版本";
            case "DownloadUpdate": return "下载更新";
            case "DriveControls": return "驾驶控制";
            case "Manual": return "手动驾驶";
            case "ManualRecord": return "手动并录制";
            case "NeuralNetwork": return "神经网络";
            case "PidRecord": return "PID 并录制";
            case "RegenerateTrack": return "重新生成赛道";
            case "ExitToScenes": return "返回选道";
            case "Stop": return "停止";
            default: return En(key);
        }
    }
}
