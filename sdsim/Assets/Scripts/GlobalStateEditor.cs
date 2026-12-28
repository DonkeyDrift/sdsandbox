using UnityEngine;

public class GlobalStateEditor : MonoBehaviour
{
    public Rect rect;

    public int port
    {
        get { return GlobalState.port; }
        set { GlobalState.port = value; }
    }
    public int portPrivateAPI
    {
        get { return GlobalState.portPrivateAPI; }
        set { GlobalState.portPrivateAPI = value; }
    }
    public int fps
    {
        get { return GlobalState.fps; }
        set { GlobalState.fps = value; }
    }
    public int maxSplitScreen
    {
        get { return GlobalState.maxSplitScreen; }
        set { GlobalState.maxSplitScreen = value; }
    }
    public bool generateTrees
    {
        get { return GlobalState.generateTrees; }
        set { GlobalState.generateTrees = value; }
    }
    public bool extendedTelemetry
    {
        get { return GlobalState.extendedTelemetry; }
        set { GlobalState.extendedTelemetry = value; }
    }
    public bool generateRandomCones
    {
        get { return GlobalState.generateRandomCones; }
        set { GlobalState.generateRandomCones = value; }
    }
    public bool randomLight
    {
        get { return GlobalState.randomLight; }
        set { GlobalState.randomLight = value; }
    }
    public bool raceCameras
    {
        get { return GlobalState.raceCameras; }
        set { GlobalState.raceCameras = value; }
    }
    public bool overheadCamera
    {
        get { return GlobalState.overheadCamera; }
        set { GlobalState.overheadCamera = value; }
    }
    public bool drawLidar
    {
        get { return GlobalState.drawLidar; }
        set { GlobalState.drawLidar = value; }
    }
    public bool paceCar
    {
        get { return GlobalState.paceCar; }
        set { GlobalState.paceCar = value; }
    }
    public bool manualDriving
    {
        get { return GlobalState.manualDriving; }
        set { GlobalState.manualDriving = value; }
    }
    public float kp
    {
        get { return GlobalState.kp; }
        set { GlobalState.kp = value; }
    }
    public float kd
    {
        get { return GlobalState.kd; }
        set { GlobalState.kd = value; }
    }
    public float ki
    {
        get { return GlobalState.ki; }
        set { GlobalState.ki = value; }
    }
    public bool useSeed
    {
        get { return GlobalState.useSeed; }
        set { GlobalState.useSeed = value; }
    }
    public int seed
    {
        get { return GlobalState.seed; }
        set { GlobalState.seed = value; }
    }
    public string privateKey
    {
        get { return GlobalState.privateKey; }
        set { GlobalState.privateKey = value; }
    }
    public string additionnalContentPath
    {
        get { return GlobalState.additionnalContentPath; }
        set { GlobalState.additionnalContentPath = value; }
    }
    public float timeScale
    {
        get { return GlobalState.timeScale; }
        set { GlobalState.timeScale = value; Time.timeScale = value; }
    }
    public float timeOut
    {
        get { return GlobalState.timeOut; }
        set { GlobalState.timeOut = value; }
    }

    public bool HasUpdate
    {
        get { return versionCheck != null && VersionCheck.IsNewer(versionCheck.latest, GlobalState.version); }
    }

    public string LatestVersion
    {
        get { return versionCheck != null ? versionCheck.latest : ""; }
    }

    public bool glassSidebar
    {
        get { return GlobalState.glassSidebar; }
        set { GlobalState.glassSidebar = value; }
    }

    private VersionCheck versionCheck;

    private void Awake()
    {
        LoadPlayerPrefs();
        SaveToPlayerPrefs();
        versionCheck = gameObject.GetComponent<VersionCheck>();
        Application.runInBackground = true;
        Application.targetFrameRate = GlobalState.fps;
    }

    public void SaveSettings()
    {
        SaveToPlayerPrefs();
    }

    public void RandomizeKey()
    {
        RandomizePrivateKey();
    }

    public void OpenLatestVersion()
    {
        if (versionCheck != null)
            versionCheck.GetLatestVersion();
    }

    private void SaveToPlayerPrefs()
    {
        PlayerPrefs.SetInt("port", port);
        PlayerPrefs.SetInt("portPrivateAPI", portPrivateAPI);
        PlayerPrefs.SetInt("fps", fps);
        PlayerPrefs.SetFloat("timeScale", timeScale);
        PlayerPrefs.SetFloat("timeOut", timeOut);
        PlayerPrefs.SetInt("maxSplitScreen", maxSplitScreen);
        PlayerPrefs.SetInt("generateTrees", generateTrees ? 1 : 0);
        PlayerPrefs.SetInt("extendedTelemetry", extendedTelemetry ? 1 : 0);
        PlayerPrefs.SetInt("generateRandomCones", generateRandomCones ? 1 : 0);
        PlayerPrefs.SetInt("randomLight", randomLight ? 1 : 0);
        PlayerPrefs.SetInt("raceCameras", raceCameras ? 1 : 0);
        PlayerPrefs.SetInt("overheadCamera", overheadCamera ? 1 : 0);
        PlayerPrefs.SetInt("drawLidar", drawLidar ? 1 : 0);
        PlayerPrefs.SetInt("paceCar", paceCar ? 1 : 0);
        PlayerPrefs.SetInt("manualDriving", manualDriving ? 1 : 0);
        PlayerPrefs.SetFloat("kp", kp);
        PlayerPrefs.SetFloat("kd", kd);
        PlayerPrefs.SetFloat("ki", ki);
        PlayerPrefs.SetInt("useSeed", useSeed ? 1 : 0);
        PlayerPrefs.SetString("privateKey", privateKey);
        PlayerPrefs.SetString("log_path", GlobalState.log_path);
        PlayerPrefs.SetInt("glassSidebar", glassSidebar ? 1 : 0);
        PlayerPrefs.Save();
    }

    private void LoadPlayerPrefs()
    {
        port = PlayerPrefs.GetInt("port", port);
        portPrivateAPI = PlayerPrefs.GetInt("portPrivateAPI", portPrivateAPI);
        fps = PlayerPrefs.GetInt("fps", fps);
        timeScale = PlayerPrefs.GetFloat("timeScale", timeScale);
        timeOut = PlayerPrefs.GetFloat("timeOut", timeOut);
        maxSplitScreen = PlayerPrefs.GetInt("maxSplitScreen", maxSplitScreen);
        generateTrees = PlayerPrefs.GetInt("generateTrees", generateTrees ? 1 : 0) == 1;
        extendedTelemetry = PlayerPrefs.GetInt("extendedTelemetry", extendedTelemetry ? 1 : 0) == 1;
        generateRandomCones = PlayerPrefs.GetInt("generateRandomCones", generateRandomCones ? 1 : 0) == 1;
        randomLight = PlayerPrefs.GetInt("randomLight", randomLight ? 1 : 0) == 1;
        raceCameras = PlayerPrefs.GetInt("raceCameras", raceCameras ? 1 : 0) == 1;
        overheadCamera = PlayerPrefs.GetInt("overheadCamera", overheadCamera ? 1 : 0) == 1;
        drawLidar = PlayerPrefs.GetInt("drawLidar", drawLidar ? 1 : 0) == 1;
        paceCar = PlayerPrefs.GetInt("paceCar", paceCar ? 1 : 0) == 1;
        manualDriving = PlayerPrefs.GetInt("manualDriving", manualDriving ? 1 : 0) == 1;
        kp = PlayerPrefs.GetFloat("kp", kp);
        kd = PlayerPrefs.GetFloat("kd", kd);
        ki = PlayerPrefs.GetFloat("ki", ki);
        useSeed = PlayerPrefs.GetInt("useSeed", useSeed ? 1 : 0) == 1;
        privateKey = PlayerPrefs.GetString("privateKey", Random.Range(10000000, 99999999).ToString());
        GlobalState.log_path = PlayerPrefs.GetString("log_path", GlobalState.log_path);
        glassSidebar = PlayerPrefs.GetInt("glassSidebar", glassSidebar ? 1 : 0) == 1;
        additionnalContentPath = Application.streamingAssetsPath;
    }

    private void RandomizePrivateKey()
    {
        privateKey = Random.Range(10000000, 99999999).ToString();
        PlayerPrefs.SetString("privateKey", privateKey);
        PlayerPrefs.Save();
    }
}
