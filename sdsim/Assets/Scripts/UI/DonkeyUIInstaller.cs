using System;
using SimpleFileBrowser;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class DonkeyUIInstaller
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Initialize()
    {
        ConfigureWindow();
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static void ConfigureWindow()
    {
        if (Application.isBatchMode || Application.platform == RuntimePlatform.OSXPlayer)
            return;
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "-screen-width")
                return;
        }

        int width = Mathf.Min(2560, Display.main.systemWidth);
        int height = Mathf.Min(1440, Display.main.systemHeight);
        Screen.SetResolution(width, height, false);
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == "menu")
        {
            Canvas canvas = UnityEngine.Object.FindObjectOfType<Canvas>();
            if (canvas != null && canvas.GetComponent<MainMenuUI>() == null)
                canvas.gameObject.AddComponent<MainMenuUI>();
            return;
        }

        Canvas[] canvases = UnityEngine.Object.FindObjectsOfType<Canvas>();
        foreach (Canvas canvas in canvases)
        {
            if (canvas.GetComponent<FileBrowser>() != null ||
                canvas.GetComponent<DonkeyUIHUD>() != null)
                continue;
            canvas.gameObject.AddComponent<DonkeyUIHUD>();
        }
    }
}
