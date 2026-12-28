using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace DonkeySimUpdate
{
    /// <summary>
    /// Hides the macOS window title bar while keeping the native traffic-light
    /// buttons untouched (standard size and position): sets
    /// NSFullSizeContentView + titlebarAppearsTransparent + titleVisibility
    /// hidden on every titled window via the objc runtime.
    ///
    /// Activation paths:
    ///   - released packages: Cecil-injected Install at CarRecovery.Update
    ///     (called every frame; idempotent) — a loose DLL's
    ///     [RuntimeInitializeOnLoadMethod] never fires in a built player;
    ///   - source builds: InstallDefault below (compiled into
    ///     Assembly-CSharp, so the attribute works there).
    /// </summary>
    public static class MacTitleBarHider
    {
        private const string ObjCLibrary = "/usr/lib/libobjc.dylib";

        [DllImport(ObjCLibrary, EntryPoint = "objc_getClass", CharSet = CharSet.Ansi)]
        private static extern IntPtr ObjcGetClass(string name);

        [DllImport(ObjCLibrary, EntryPoint = "sel_registerName", CharSet = CharSet.Ansi)]
        private static extern IntPtr SelRegisterName(string name);

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
        private static extern IntPtr SendMessage(IntPtr receiver, IntPtr selector);

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
        private static extern ulong SendMessageUlong(IntPtr receiver, IntPtr selector);

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
        private static extern IntPtr SendMessageIndex(IntPtr receiver, IntPtr selector, ulong index);

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
        private static extern void SendMessageUlongVoid(IntPtr receiver, IntPtr selector, ulong value);

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
        private static extern void SendMessageBool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool value);

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool SendMessageBoolResult(IntPtr receiver, IntPtr selector);

        private const ulong Titled = 1UL << 0;
        private const ulong FullSizeContentView = 1UL << 15;
        private const ulong NSWindowTitleHidden = 1UL;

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

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend_stret")]
        private static extern NSRect SendMessageRectStret(IntPtr receiver, IntPtr selector);

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
        private static extern NSRect SendMessageRectArm64(IntPtr receiver, IntPtr selector);

        private static NSRect SendRect(IntPtr receiver, IntPtr selector)
        {
            return System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture ==
                   System.Runtime.InteropServices.Architecture.X64
                ? SendMessageRectStret(receiver, selector)
                : SendMessageRectArm64(receiver, selector);
        }

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
        private static extern void SendMessageRectBool(IntPtr receiver, IntPtr selector,
            NSRect value, [MarshalAs(UnmanagedType.I1)] bool display);

        [StructLayout(LayoutKind.Sequential)]
        private struct NSPoint
        {
            public double x;
            public double y;

            public NSPoint(double x, double y)
            {
                this.x = x;
                this.y = y;
            }
        }

        [DllImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
        private static extern void SendMessagePoint(IntPtr receiver, IntPtr selector, NSPoint value);

        private static TitleBarReapplier reapplier;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InstallDefault()
        {
            Install(null);
        }

        public static void Install(object _)
        {
            if (Application.platform != RuntimePlatform.OSXPlayer)
            {
                return;
            }

            if (reapplier != null)
            {
                return;
            }

            GameObject gameObject = new GameObject("Mac Title Bar Hider");
            UnityEngine.Object.DontDestroyOnLoad(gameObject);
            reapplier = gameObject.AddComponent<TitleBarReapplier>();
            reapplier.ApplyNow();
        }

        private static int ApplyToWindows(bool report)
        {
            int hidden = 0;
            try
            {
                IntPtr application = SendMessage(ObjcGetClass("NSApplication"), SelRegisterName("sharedApplication"));
                if (application == IntPtr.Zero)
                {
                    if (report)
                    {
                        Debug.LogWarning("MacTitleBarHider: NSApplication.sharedApplication returned null");
                    }

                    return 0;
                }

                IntPtr windows = SendMessage(application, SelRegisterName("windows"));
                if (windows == IntPtr.Zero)
                {
                    if (report)
                    {
                        Debug.LogWarning("MacTitleBarHider: NSApplication.windows returned null");
                    }

                    return 0;
                }

                ulong count = SendMessageUlong(windows, SelRegisterName("count"));
                if (count == 0)
                {
                    if (report)
                    {
                        Debug.LogWarning("MacTitleBarHider: no windows, title bar not hidden");
                    }

                    return 0;
                }

                IntPtr objectAtIndexSelector = SelRegisterName("objectAtIndex:");
                IntPtr styleMaskSelector = SelRegisterName("styleMask");
                IntPtr titleVisibilitySelector = SelRegisterName("titleVisibility");
                IntPtr setStyleMaskSelector = SelRegisterName("setStyleMask:");
                IntPtr setTitlebarAppearsTransparentSelector = SelRegisterName("setTitlebarAppearsTransparent:");
                IntPtr setTitleVisibilitySelector = SelRegisterName("setTitleVisibility:");

                for (ulong i = 0; i < count; i++)
                {
                    IntPtr window = SendMessageIndex(windows, objectAtIndexSelector, i);
                    if (window == IntPtr.Zero)
                    {
                        continue;
                    }

                    ulong mask = SendMessageUlong(window, styleMaskSelector);
                    if ((mask & Titled) == 0)
                    {
                        continue;
                    }

                    bool needsFix = (mask & FullSizeContentView) == 0;
                    ulong titleVisibility = SendMessageUlong(window, titleVisibilitySelector);
                    if (titleVisibility != NSWindowTitleHidden)
                    {
                        needsFix = true;
                    }

                    if (needsFix)
                    {
                        if ((mask & FullSizeContentView) == 0)
                        {
                            SendMessageUlongVoid(window, setStyleMaskSelector, mask | FullSizeContentView);
                        }

                        SendMessageBool(window, setTitlebarAppearsTransparentSelector, true);
                        SendMessageUlongVoid(window, setTitleVisibilitySelector, NSWindowTitleHidden);
                        if (report)
                        {
                            CenterOnVisibleScreen(window);
                            InsetTrafficLights(window);
                        }
                        if (report)
                        {
                            Debug.Log(
                                "MacTitleBarHider: hid title bar on window " + i +
                                " (styleMask=0x" + mask.ToString("X") + ", titleVisibility=" + titleVisibility + ")");
                        }
                    }

                    if (SendMessageBoolResult(window, SelRegisterName("isMiniaturized")))
                    {
                        SendMessageUlongVoid(window, SelRegisterName("deminiaturize:"), 0);
                    }

                    hidden++;
                }
            }
            catch (Exception exception)
            {
                Debug.LogWarning("MacTitleBarHider: failed: " + exception.Message);
            }

            return hidden;
        }

        private static void CenterOnVisibleScreen(IntPtr window)
        {
            IntPtr screen = SendMessage(window, SelRegisterName("screen"));
            if (screen == IntPtr.Zero)
                screen = SendMessage(ObjcGetClass("NSScreen"), SelRegisterName("mainScreen"));
            if (screen == IntPtr.Zero)
                return;

            NSRect visible = SendRect(screen, SelRegisterName("visibleFrame"));
            double width = visible.width * 0.96;
            double height = visible.height * 0.96;
            NSRect frame = new NSRect(
                visible.x + (visible.width - width) * 0.5,
                visible.y + (visible.height - height) * 0.5,
                width,
                height);
            SendMessageRectBool(window, SelRegisterName("setFrame:display:"), frame, true);
        }

        private static void InsetTrafficLights(IntPtr window)
        {
            IntPtr buttonSelector = SelRegisterName("standardWindowButton:");
            IntPtr frameSelector = SelRegisterName("frame");
            IntPtr setOriginSelector = SelRegisterName("setFrameOrigin:");
            for (ulong buttonType = 0; buttonType <= 2; buttonType++)
            {
                IntPtr button = SendMessageIndex(window, buttonSelector, buttonType);
                if (button == IntPtr.Zero)
                    continue;
                NSRect frame = SendRect(button, frameSelector);
                SendMessagePoint(button, setOriginSelector,
                    new NSPoint(frame.x + 12.0, frame.y - 6.0));
            }
        }

        private sealed class TitleBarReapplier : MonoBehaviour
        {
            private int frames;

            public void ApplyNow()
            {
                int hidden = ApplyToWindows(true);
                Debug.Log("MacTitleBarHider: applied to " + hidden + " window(s)");
            }

            private void Update()
            {
                frames++;
                if (frames % 30 != 0)
                {
                    return;
                }

                ApplyToWindows(false);
            }
        }
    }
}
