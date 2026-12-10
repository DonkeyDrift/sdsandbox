using System.Collections;
using System.Collections.Generic;
using UnityEngine.Networking;
using UnityEngine;

public class VersionCheck : MonoBehaviour
{

    // 本 fork 的发布通道是 DonkeyDrift/gym-donkeycar(与 donkey-sim-update 更新器
    // 同源);原实现指向 upstream tawnkramer/gym-donkeycar 的 latest,与本 fork
    // 发布无关,更新横幅会把用户引去下载错误仓库的包(2026-12-10 修正)。
    // pre-release 不会出现在 /releases/latest 端点,故枚举 /releases 列表,
    // 按语义版本自选最新 tag(与更新器的 pre-release 可见性处理一致)。
    private string releasesApi = "https://api.github.com/repos/DonkeyDrift/gym-donkeycar/releases";
    private string releasesPage = "https://github.com/DonkeyDrift/gym-donkeycar/releases";
    public string latest;

    void Awake()
    {
        StartCoroutine(GetRequest());
    }

    IEnumerator GetRequest()
    {
        using (UnityWebRequest webRequest = UnityWebRequest.Get(releasesApi))
        {
            webRequest.SetRequestHeader("Accept", "application/vnd.github+json");
            webRequest.SetRequestHeader("User-Agent", "donkey-sim-version-check");
            yield return webRequest.SendWebRequest();

            if (webRequest.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning("[VersionCheck] release lookup failed: " + webRequest.error);
                latest = "";
                yield break;
            }

            latest = NewestTag(webRequest.downloadHandler.text);
        }
    }

    // 枚举 releases,选语义版本最大的 tag。解析失败不弹横幅(返回空)。
    static string NewestTag(string json)
    {
        string bestTag = null;
        string bestKey = null;
        try
        {
            JSONObject root = new JSONObject(json);
            if (root == null || root.type != JSONObject.Type.ARRAY)
                return "";

            foreach (JSONObject entry in root.list)
            {
                JSONObject tagField = entry != null ? entry.GetField("tag_name") : null;
                string tag = tagField != null ? tagField.str : null;
                if (string.IsNullOrEmpty(tag))
                    continue;

                string key = SemverKey(tag);
                if (bestKey == null || string.CompareOrdinal(key, bestKey) > 0)
                {
                    bestKey = key;
                    bestTag = tag;
                }
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[VersionCheck] cannot parse releases: " + e.Message);
            return "";
        }
        return bestTag ?? "";
    }

    // 零填充三段数字键,兼容 "v1.4.3" 与 "v25.06.10" 两种历史 tag 形式。
    static string SemverKey(string tag)
    {
        string t = tag.TrimStart('v', 'V');
        string[] parts = t.Split('.');
        int major = 0, minor = 0, patch = 0;
        if (parts.Length > 0) { int.TryParse(parts[0], out major); }
        if (parts.Length > 1) { int.TryParse(parts[1], out minor); }
        if (parts.Length > 2) { int.TryParse(parts[2], out patch); }
        return major.ToString("D8") + "." + minor.ToString("D8") + "." + patch.ToString("D8");
    }

    // 仅当远程 tag 语义版本严格大于当前版本时视为有新版本;纯字符串不等比较
    // 在不同版本号方案之间会让横幅常亮(2026-12-10 修正)。
    public static bool IsNewer(string remoteTag, string currentTag)
    {
        if (string.IsNullOrEmpty(remoteTag))
            return false;
        return string.CompareOrdinal(SemverKey(remoteTag), SemverKey(currentTag)) > 0;
    }

    public void GetLatestVersion()
    {
        // open the URL in a web browser
        Application.OpenURL(releasesPage);
    }
}
