using System;
using System.Runtime.InteropServices;
using UnityEngine;

// macOS App Nap 防护:Application.runInBackground 只保证 Unity 后台继续跑主循环,
// 阻止 App Nap 定时器合并/CPU 限流需持有 NSProcessInfo 活动令牌。
// 纯静态自举(BeforeSceneLoad),不创建额外 GameObject、不依赖 menu 场景、跨场景不重复初始化。
public static class MacBackgroundKeeper
{
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
    const string NativeLib = "MacBackgroundKeeper";

    [DllImport(NativeLib, EntryPoint = "MacBackgroundKeeper_Start")]
    private static extern int NativeStart();

    [DllImport(NativeLib, EntryPoint = "MacBackgroundKeeper_Stop")]
    private static extern int NativeStop();

    [DllImport(NativeLib, EntryPoint = "MacBackgroundKeeper_IsActive")]
    private static extern int NativeIsActive();

    [DllImport(NativeLib, EntryPoint = "MacBackgroundKeeper_SetPauseCallback")]
    private static extern int NativeSetPauseCallback(IntPtr cb);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PauseCallbackDelegate(int paused);

    // 必须静态持有委托引用防 GC 回收;原生 NSApplication 通知同步回调,避免建隐藏 MonoBehaviour。
    private static PauseCallbackDelegate pauseCallback;
#endif

    private static bool initialized;
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
    private static bool nativeActive;
#endif

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Initialize()
    {
        if (initialized)
            return;
        initialized = true;

        Application.runInBackground = true;
        Application.focusChanged += OnFocusChanged;

#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
        try
        {
            pauseCallback = OnNativePauseChanged;
            NativeSetPauseCallback(Marshal.GetFunctionPointerForDelegate(pauseCallback));
            nativeActive = NativeStart() != 0 && NativeIsActive() != 0;
            Application.quitting += Shutdown;
            AppDomain.CurrentDomain.DomainUnload += OnDomainUnload;
            Debug.Log("[MacBackgroundKeeper] Startup: runInBackground=True, nativeActivity=" + nativeActive);
        }
        catch (Exception e)
        {
            nativeActive = false;
            Debug.LogWarning("[MacBackgroundKeeper] Startup: runInBackground=True, native keeper unavailable: "
                             + e.GetType().Name + ": " + e.Message);
        }
#else
        Debug.Log("[MacBackgroundKeeper] Startup: runInBackground=True (native keeper skipped: editor or non-macOS standalone)");
#endif
    }

    private static void OnFocusChanged(bool focused)
    {
        Debug.Log("[MacBackgroundKeeper] OnApplicationFocus(focused=" + focused + ")");
    }

#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
    [AOT.MonoPInvokeCallback(typeof(PauseCallbackDelegate))]
    private static void OnNativePauseChanged(int paused)
    {
        try
        {
            // NSApplication resign-active / become-active 对应桌面端 OnApplicationPause 语义。
            Debug.Log("[MacBackgroundKeeper] OnApplicationPause(paused=" + (paused != 0) + ")");
        }
        catch (Exception)
        {
        }
    }

    private static void OnDomainUnload(object sender, EventArgs e)
    {
        Shutdown();
    }

    private static void Shutdown()
    {
        try
        {
            NativeSetPauseCallback(IntPtr.Zero);
            if (nativeActive)
            {
                NativeStop();
                nativeActive = false;
                Debug.Log("[MacBackgroundKeeper] Stopped native NSProcessInfo activity");
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MacBackgroundKeeper] Shutdown warning: " + e.Message);
        }
    }
#endif
}
