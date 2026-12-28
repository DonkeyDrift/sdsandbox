using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

public static class MacVibrancyWindow
{
    private const string ObjCLibrary = "/usr/lib/libobjc.dylib";
    private const string SystemLibrary = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [StructLayout(LayoutKind.Sequential)]
    private struct NSRect
    {
        public double x;
        public double y;
        public double width;
        public double height;

        public NSRect(double x, double y, double width, double height)
        {
            this.x = x;
            this.y = y;
            this.width = width;
            this.height = height;
        }
    }

    private sealed class LayerState
    {
        public IntPtr view;
        public bool wantsLayer;
        public IntPtr layer;
        public bool layerOpaque;
        public IntPtr layerColor;
    }

    private sealed class WindowUnavailableException : Exception { }

    [DllImport(ObjCLibrary, EntryPoint = "objc_getClass", CharSet = CharSet.Ansi)]
    private static extern IntPtr ObjcGetClass(string name);

    [DllImport(ObjCLibrary, EntryPoint = "sel_registerName", CharSet = CharSet.Ansi)]
    private static extern IntPtr SelRegisterName(string name);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendMessage(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendMessageIndex(IntPtr receiver, IntPtr selector, ulong index);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void SendMessageVoid(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void SendMessageVoidPtr(IntPtr receiver, IntPtr selector, IntPtr value);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendMessagePtrArg(IntPtr receiver, IntPtr selector, IntPtr value);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void SendMessageBool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool value);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SendMessageBoolResult(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void SendMessageLong(IntPtr receiver, IntPtr selector, long value);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern long SendMessageLongResult(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void SendMessageDouble(IntPtr receiver, IntPtr selector, double value);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void SendMessageOrdering(IntPtr receiver, IntPtr selector,
        IntPtr view, long position, IntPtr relativeTo);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend_stret")]
    private static extern NSRect SendMessageRectStret(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern NSRect SendMessageRectArm64(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern void SendMessageRectVoid(IntPtr receiver, IntPtr selector, NSRect value);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendMessageInitWithFrame(IntPtr receiver, IntPtr selector, NSRect frame);

    [DllImport(SystemLibrary)]
    private static extern IntPtr CFRetain(IntPtr value);

    [DllImport(SystemLibrary)]
    private static extern void CFRelease(IntPtr value);

    private static readonly List<LayerState> layerStates = new List<LayerState>();
    private static bool supported = Application.platform == RuntimePlatform.OSXPlayer && !Application.isBatchMode;
    private static bool glassRequested;
    private static bool nativeActive;
    private static RectTransform sidebarRegion;
    private static VibrancyRunner runner;
    private static IntPtr window;
    private static IntPtr contentView;
    private static IntPtr effectParent;
    private static IntPtr effectView;
    private static IntPtr savedWindow;
    private static bool savedWindowOpaque;
    private static IntPtr savedWindowColor;
    private static bool windowStateSaved;

    public static bool IsSupported
    {
        get { return supported; }
    }

    public static bool IsActive
    {
        get { return supported && nativeActive; }
    }

    public static event Action StateChanged;

    public static void SetEnabled(bool value)
    {
        glassRequested = value;
        if (value)
        {
            if (!supported)
            {
                NotifyState();
                return;
            }
            EnsureRunner();
            runner.ApplyEnabled(true);
        }
        else if (runner != null)
        {
            runner.ApplyEnabled(false);
        }
        else
        {
            NotifyState();
        }
    }

    public static void UpdateRegion(RectTransform region)
    {
        sidebarRegion = region;
        if (runner != null)
            runner.ApplyRegionIfEnabled();
    }

    private static bool appearanceIsLight;

    public static void SetAppearanceLight(bool light)
    {
        appearanceIsLight = light;
        if (effectView != IntPtr.Zero)
            ApplyEffectAppearance();
    }

    private static void ApplyEffectAppearance()
    {
        IntPtr utf8 = Marshal.StringToHGlobalAnsi(appearanceIsLight
            ? "NSAppearanceNameAqua"
            : "NSAppearanceNameDarkAqua");
        IntPtr appearanceName = SendMessagePtrArg(ObjcGetClass("NSString"),
            SelRegisterName("stringWithUTF8String:"), utf8);
        Marshal.FreeHGlobal(utf8);
        IntPtr appearance = SendMessagePtrArg(ObjcGetClass("NSAppearance"),
            SelRegisterName("appearanceNamed:"), appearanceName);
        if (appearance != IntPtr.Zero)
            SendMessageVoidPtr(effectView, SelRegisterName("setAppearance:"), appearance);
    }

    private static void EnsureRunner()
    {
        if (runner != null)
            return;
        GameObject host = new GameObject("Mac Vibrancy Window");
        UnityEngine.Object.DontDestroyOnLoad(host);
        runner = host.AddComponent<VibrancyRunner>();
    }

    private static void EnableNative()
    {
        FindWindow();
        if (window == IntPtr.Zero || contentView == IntPtr.Zero)
            throw new WindowUnavailableException();

        SaveWindowState();
        ReassertWindowTransparency();

        if (effectView == IntPtr.Zero)
        {
            IntPtr effectClass = ObjcGetClass("NSVisualEffectView");
            if (effectClass == IntPtr.Zero)
                throw new InvalidOperationException("NSVisualEffectView class is unavailable.");
            effectView = SendMessage(effectClass, SelRegisterName("alloc"));
            effectView = SendMessageInitWithFrame(effectView, SelRegisterName("initWithFrame:"),
                new NSRect(0, 0, 1, 1));
            if (effectView == IntPtr.Zero)
                throw new InvalidOperationException("NSVisualEffectView init failed.");
            SendMessageLong(effectView, SelRegisterName("setMaterial:"), 7L);
            SendMessageLong(effectView, SelRegisterName("setBlendingMode:"), 0L);
            SendMessageLong(effectView, SelRegisterName("setState:"), 1L);
            SendMessageDouble(effectView, SelRegisterName("setAlphaValue:"), 0.88);
            ApplyEffectAppearance();
        }

        effectParent = SendMessage(contentView, SelRegisterName("superview"));
        if (effectParent == IntPtr.Zero)
            effectParent = contentView;
        SendMessageVoid(effectView, SelRegisterName("removeFromSuperview"));
        SendMessageOrdering(effectParent, SelRegisterName("addSubview:positioned:relativeTo:"),
            effectView, -1L, effectParent != contentView ? contentView : IntPtr.Zero);
        nativeActive = true;
        ApplyRegionToEffect(sidebarRegion);
    }

    private static void RebuildNative()
    {
        if (effectView != IntPtr.Zero)
        {
            SendMessageBool(effectView, SelRegisterName("setHidden:"), true);
            SendMessageVoid(effectView, SelRegisterName("removeFromSuperview"));
            SendMessageVoid(effectView, SelRegisterName("release"));
            effectView = IntPtr.Zero;
        }
        DisableNative();
        EnableNative();
    }

    private static void DisableNative()
    {
        if (effectView != IntPtr.Zero)
            SendMessageBool(effectView, SelRegisterName("setHidden:"), true);
        RestoreLayers();
        RestoreWindowState();
        nativeActive = false;
    }

    private static void SaveWindowState()
    {
        if (windowStateSaved && savedWindow == window)
            return;
        if (windowStateSaved)
            RestoreWindowState();
        savedWindow = window;
        savedWindowOpaque = SendMessageBoolResult(window, SelRegisterName("isOpaque"));
        IntPtr color = SendMessage(window, SelRegisterName("backgroundColor"));
        savedWindowColor = Retain(color);
        windowStateSaved = true;
    }

    private static void RestoreWindowState()
    {
        if (!windowStateSaved || savedWindow == IntPtr.Zero)
            return;
        if (savedWindowColor != IntPtr.Zero)
            SendMessageVoidPtr(savedWindow, SelRegisterName("setBackgroundColor:"), savedWindowColor);
        SendMessageBool(savedWindow, SelRegisterName("setOpaque:"), savedWindowOpaque);
        Release(savedWindowColor);
        savedWindowColor = IntPtr.Zero;
        windowStateSaved = false;
        savedWindow = IntPtr.Zero;
    }

    private static void SaveAndMakeViewsTransparent()
    {
        SaveAndMakeViewTransparent(contentView);
        IntPtr subviews = SendMessage(contentView, SelRegisterName("subviews"));
        if (subviews == IntPtr.Zero)
            return;
        long count = SendMessageLongResult(subviews, SelRegisterName("count"));
        for (long i = 0; i < count; i++)
        {
            IntPtr child = SendMessageIndex(subviews, SelRegisterName("objectAtIndex:"), (ulong)i);
            if (child != IntPtr.Zero && child != effectView)
                SaveAndMakeViewTransparent(child);
        }
    }

    private static void SaveAndMakeViewTransparent(IntPtr view)
    {
        bool wantsLayer = SendMessageBoolResult(view, SelRegisterName("wantsLayer"));
        SendMessageBool(view, SelRegisterName("setWantsLayer:"), true);
        IntPtr activeLayer = SendMessage(view, SelRegisterName("layer"));

        LayerState existing = layerStates.Find(item => item.view == view);
        if (existing == null)
        {
            layerStates.Add(new LayerState
            {
                view = RetainObjc(view),
                wantsLayer = wantsLayer,
                layer = RetainObjc(activeLayer),
                layerOpaque = activeLayer != IntPtr.Zero && SendMessageBoolResult(activeLayer, SelRegisterName("isOpaque")),
                layerColor = activeLayer != IntPtr.Zero ? Retain(SendMessage(activeLayer, SelRegisterName("backgroundColor"))) : IntPtr.Zero
            });
        }

        if (activeLayer == IntPtr.Zero)
            return;
        SendMessageBool(activeLayer, SelRegisterName("setOpaque:"), false);
        IntPtr clearCgColor = SendMessage(ClearColor(), SelRegisterName("CGColor"));
        SendMessageVoidPtr(activeLayer, SelRegisterName("setBackgroundColor:"), clearCgColor);
    }

    private static void RestoreLayers()
    {
        foreach (LayerState state in layerStates)
        {
            if (state.layer != IntPtr.Zero)
            {
                SendMessageVoidPtr(state.layer, SelRegisterName("setBackgroundColor:"), state.layerColor);
                SendMessageBool(state.layer, SelRegisterName("setOpaque:"), state.layerOpaque);
            }
            if (state.view != IntPtr.Zero)
                SendMessageBool(state.view, SelRegisterName("setWantsLayer:"), state.wantsLayer);
            ReleaseObjc(state.layer);
            ReleaseObjc(state.view);
            Release(state.layerColor);
        }
        layerStates.Clear();
    }

    private static void ReassertWindowTransparency()
    {
        if (window == IntPtr.Zero || contentView == IntPtr.Zero)
            return;
        SaveAndMakeViewsTransparent();
        SendMessageVoidPtr(window, SelRegisterName("setBackgroundColor:"), ClearColor());
        SendMessageBool(window, SelRegisterName("setOpaque:"), false);
    }

    private static void ApplyRegionToEffect(RectTransform region)
    {
        if (effectView == IntPtr.Zero)
            return;
        if (region == null || !region.gameObject.activeInHierarchy || contentView == IntPtr.Zero)
        {
            SendMessageBool(effectView, SelRegisterName("setHidden:"), true);
            return;
        }

        Vector3[] corners = new Vector3[4];
        region.GetWorldCorners(corners);
        float minX = Mathf.Min(Mathf.Min(corners[0].x, corners[1].x), Mathf.Min(corners[2].x, corners[3].x));
        float maxX = Mathf.Max(Mathf.Max(corners[0].x, corners[1].x), Mathf.Max(corners[2].x, corners[3].x));
        float minY = Mathf.Min(Mathf.Min(corners[0].y, corners[1].y), Mathf.Min(corners[2].y, corners[3].y));
        float maxY = Mathf.Max(Mathf.Max(corners[0].y, corners[1].y), Mathf.Max(corners[2].y, corners[3].y));

        NSRect bounds = SendRect(contentView, SelRegisterName("bounds"));
        if (bounds.width <= 0 || bounds.height <= 0 || Screen.width <= 0 || Screen.height <= 0)
        {
            SendMessageBool(effectView, SelRegisterName("setHidden:"), true);
            return;
        }

        double scaleX = bounds.width / Screen.width;
        double scaleY = bounds.height / Screen.height;
        bool flipped = SendMessageBoolResult(contentView, SelRegisterName("isFlipped"));
        NSRect contentRect = new NSRect(
            bounds.x + minX * scaleX,
            flipped ? bounds.y + bounds.height - maxY * scaleY : bounds.y + minY * scaleY,
            (maxX - minX) * scaleX,
            (maxY - minY) * scaleY);
        NSRect frame = effectParent != contentView
            ? SendRectFromView(effectParent, SelRegisterName("convertRect:fromView:"), contentRect, contentView)
            : contentRect;

        SendMessageRectVoid(effectView, SelRegisterName("setFrame:"), frame);
        SendMessageBool(effectView, SelRegisterName("setHidden:"), false);
    }

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend_stret")]
    private static extern NSRect SendMessageConvertRectStret(IntPtr receiver, IntPtr selector, NSRect rect, IntPtr fromView);

    [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static extern NSRect SendMessageConvertRectArm64(IntPtr receiver, IntPtr selector, NSRect rect, IntPtr fromView);

    private static NSRect SendRectFromView(IntPtr receiver, IntPtr selector, NSRect rect, IntPtr fromView)
    {
        return RuntimeInformation.ProcessArchitecture == Architecture.X64
            ? SendMessageConvertRectStret(receiver, selector, rect, fromView)
            : SendMessageConvertRectArm64(receiver, selector, rect, fromView);
    }

    private static NSRect SendRect(IntPtr receiver, IntPtr selector)
    {
        return RuntimeInformation.ProcessArchitecture == Architecture.X64
            ? SendMessageRectStret(receiver, selector)
            : SendMessageRectArm64(receiver, selector);
    }

    private static void FindWindow()
    {
        IntPtr application = SendMessage(ObjcGetClass("NSApplication"), SelRegisterName("sharedApplication"));
        IntPtr windows = SendMessage(application, SelRegisterName("windows"));
        long count = windows != IntPtr.Zero ? SendMessageLongResult(windows, SelRegisterName("count")) : 0;
        IntPtr newWindow = IntPtr.Zero;
        double bestArea = -1;
        for (long i = 0; i < count; i++)
        {
            IntPtr candidate = SendMessageIndex(windows, SelRegisterName("objectAtIndex:"), (ulong)i);
            if (candidate == IntPtr.Zero || !SendMessageBoolResult(candidate, SelRegisterName("isVisible")))
                continue;
            NSRect frame = SendRect(candidate, SelRegisterName("frame"));
            double area = frame.width * frame.height;
            if (area > bestArea)
            {
                bestArea = area;
                newWindow = candidate;
            }
        }

        if (windowStateSaved && savedWindow != newWindow)
            DisableNative();
        window = newWindow;
        contentView = window != IntPtr.Zero
            ? SendMessage(window, SelRegisterName("contentView"))
            : IntPtr.Zero;
    }

    private static IntPtr ClearColor()
    {
        return SendMessage(ObjcGetClass("NSColor"), SelRegisterName("clearColor"));
    }

    private static IntPtr Retain(IntPtr value)
    {
        return value != IntPtr.Zero ? CFRetain(value) : IntPtr.Zero;
    }

    private static void Release(IntPtr value)
    {
        if (value != IntPtr.Zero)
            CFRelease(value);
    }

    private static IntPtr RetainObjc(IntPtr value)
    {
        return value != IntPtr.Zero ? SendMessage(value, SelRegisterName("retain")) : IntPtr.Zero;
    }

    private static void ReleaseObjc(IntPtr value)
    {
        if (value != IntPtr.Zero)
            SendMessageVoid(value, SelRegisterName("release"));
    }

    private static void Fail(Exception exception)
    {
        supported = false;
        glassRequested = false;
        try { DisableNative(); } catch { }
        nativeActive = false;
        Debug.LogWarning("MacVibrancyWindow disabled native glass: " + exception.Message);
        NotifyState();
    }

    private static void NotifyState()
    {
        if (StateChanged != null)
            StateChanged();
    }

    private sealed class VibrancyRunner : MonoBehaviour
    {
        private bool nativeEnabled;
        private int frameCount;
        private int lastScreenWidth;
        private int lastScreenHeight;

        public void ApplyEnabled(bool value)
        {
            try
            {
                if (value)
                {
                    if (!nativeEnabled)
                    {
                        EnableNative();
                        nativeEnabled = true;
                        lastScreenWidth = Screen.width;
                        lastScreenHeight = Screen.height;
                        resizeRebuildPending = false;
                        NotifyState();
                    }
                    else
                    {
                        ReassertWindowTransparency();
                        ApplyRegionToEffect(sidebarRegion);
                    }
                }
                else
                {
                    resizeRebuildPending = false;
                    if (nativeEnabled)
                    {
                        DisableNative();
                        nativeEnabled = false;
                        NotifyState();
                    }
                }
            }
            catch (WindowUnavailableException)
            {
                nativeEnabled = false;
                try { DisableNative(); } catch { }
                NotifyState();
            }
            catch (Exception exception)
            {
                nativeEnabled = false;
                Fail(exception);
            }
        }

        public void ApplyRegionIfEnabled()
        {
            if (!IsSupported || !nativeEnabled || sidebarRegion == null)
                return;
            try
            {
                ApplyRegionToEffect(sidebarRegion);
            }
            catch (Exception exception)
            {
                nativeEnabled = false;
                Fail(exception);
            }
        }

        private bool resizeRebuildPending;
        private float resizeSettleTimer;

        private void Update()
        {
            frameCount++;
            if (!IsSupported)
                return;
            if (Screen.width != lastScreenWidth || Screen.height != lastScreenHeight)
            {
                lastScreenWidth = Screen.width;
                lastScreenHeight = Screen.height;
                if (nativeEnabled)
                {
                    resizeRebuildPending = true;
                    resizeSettleTimer = 0.25f;
                    ReassertWindowTransparency();
                    ApplyRegionIfEnabled();
                }
            }
            if (resizeRebuildPending)
            {
                resizeSettleTimer -= Time.unscaledDeltaTime;
                if (resizeSettleTimer <= 0f)
                {
                    resizeRebuildPending = false;
                    if (nativeEnabled && MacVibrancyWindow.glassRequested)
                    {
                        try
                        {
                            RebuildNative();
                            NotifyState();
                        }
                        catch (WindowUnavailableException)
                        {
                            nativeEnabled = false;
                            try { DisableNative(); } catch { }
                            NotifyState();
                        }
                        catch (Exception exception)
                        {
                            nativeEnabled = false;
                            Fail(exception);
                        }
                    }
                }
            }
            if (frameCount % 30 != 0)
                return;
            if (MacVibrancyWindow.glassRequested != nativeEnabled)
                ApplyEnabled(MacVibrancyWindow.glassRequested);
            else if (nativeEnabled)
            {
                ReassertWindowTransparency();
                ApplyRegionIfEnabled();
            }
        }

        private void OnDestroy()
        {
            try { DisableNative(); } catch { }
        }
    }
}
