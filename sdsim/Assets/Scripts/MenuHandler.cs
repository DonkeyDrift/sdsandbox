using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityStandardAssets.Vehicles.Car;

public class MenuHandler : MonoBehaviour {

    public GameObject PIDContoller;
    public GameObject Logger;
    public GameObject NetworkSteering;
    public GameObject menuPanel;
    public GameObject stopPanel;
    public GameObject exitPanel;
    public GameObject carJSControl;
    public GameObject PIDControls;
    public TrainingManager trainingManager;

    private Text modeText;
    private Text recordingText;

    public void BindStatus(Text mode, Text recording)
    {
        modeText = mode;
        recordingText = recording;
        RefreshStatus();
    }

    public void RefreshStatus()
    {
        if (modeText != null)
        {
            string mode = "Ready";
            if (NetworkSteering != null && NetworkSteering.activeSelf)
                mode = "Neural Network";
            else if (carJSControl != null && carJSControl.activeSelf)
                mode = "Manual";
            else if (PIDContoller != null && PIDContoller.activeSelf)
                mode = "PID";
            modeText.text = mode;
        }

        if (recordingText != null)
        {
            bool recording = Logger != null && Logger.activeSelf;
            recordingText.text = recording ? "REC" : "";
            recordingText.color = recording
                ? DonkeyUITheme.Instance.warning
                : DonkeyUITheme.Instance.mutedText;
        }
    }

    public void Awake()
    {
        //auto link
        Canvas canvas = GameObject.FindObjectOfType<Canvas>();
        menuPanel = getChildGameObject(canvas.gameObject, "Panel Menu");
        stopPanel = getChildGameObject(canvas.gameObject, "StopPanel");
        exitPanel = getChildGameObject(canvas.gameObject, "ExitPanel");
        PIDControls = getChildGameObject(canvas.gameObject, "PIDPanel");

        menuPanel.SetActive(true);
        stopPanel.SetActive(false);
        exitPanel.SetActive(true);
        RefreshStatus();
    }
    static public GameObject getChildGameObject(GameObject fromGameObject, string withName)
    {
        //Author: Isaac Dart, June-13.
        Transform[] ts = fromGameObject.transform.GetComponentsInChildren<Transform>(true);
        foreach (Transform t in ts) if (t.gameObject.name == withName) return t.gameObject;

        Debug.LogError("Failed to find: " + withName);
        return null;
    }

    public void OnPidGenerateTrainingData()
	{
        if(Logger != null)
		    Logger.SetActive(true);
        
		if(PIDContoller != null)
			PIDContoller.SetActive(true);

		if(carJSControl != null)
			carJSControl.SetActive(false);

		if(PIDControls != null)
			PIDControls.SetActive(true);
	
		menuPanel.SetActive(false);
        stopPanel.SetActive(true);
        exitPanel.SetActive(false);
        RefreshStatus();
    }

	public void OnManualGenerateTrainingData()
	{
		if(Logger != null)
		    Logger.SetActive(true);
        
		if(PIDContoller != null)
			PIDContoller.SetActive(false);

		if(carJSControl != null)
			carJSControl.SetActive(true);

		if(PIDControls != null)
			PIDControls.SetActive(false);
	
		menuPanel.SetActive(false);
        stopPanel.SetActive(true);
        exitPanel.SetActive(false);
        RefreshStatus();
    }

	public void OnUseNNNetworkSteering()
	{
		if(carJSControl != null)
			carJSControl.SetActive(false);

		if(PIDControls != null)
			PIDControls.SetActive(false);
		
		if(NetworkSteering != null)    
            NetworkSteering.SetActive(true);

		menuPanel.SetActive(false);
        stopPanel.SetActive(true);
        exitPanel.SetActive(false);
        RefreshStatus();

        CarSpawner spawner = GameObject.FindObjectOfType<CarSpawner>();

        if (spawner)
            spawner.RemoveGhostCars();
    }

	public void OnPidDrive()
	{
		if(PIDContoller != null)
			PIDContoller.SetActive(true);

		if(carJSControl != null)
			carJSControl.SetActive(false);

		if(PIDControls != null)
			PIDControls.SetActive(true);

		menuPanel.SetActive(false);
        stopPanel.SetActive(true);
        exitPanel.SetActive(false);
        RefreshStatus();
    }

	public void OnManualDrive()
	{
		if(PIDContoller != null)
			PIDContoller.SetActive(false);

		if(carJSControl != null)
			carJSControl.SetActive(true);

		if(PIDControls != null)
			PIDControls.SetActive(false);

		menuPanel.SetActive(false);
        stopPanel.SetActive(true);
        exitPanel.SetActive(false);
        RefreshStatus();
    }

    public void OnNextTrack()
	{
		if(trainingManager != null)
			trainingManager.OnMenuNextTrack();
    }

    public void OnRegenTrack()
	{
		if(trainingManager != null)
			trainingManager.OnMenuRegenTrack();
    }

    public void OnStop()
    {
        if (PIDContoller != null)
            PIDContoller.SetActive(false);

        if (carJSControl != null)
            carJSControl.SetActive(false);

		if(PIDControls != null)
			PIDControls.SetActive(false);

        if(Logger != null)
		    Logger.SetActive(false);

        if(NetworkSteering != null)    
            NetworkSteering.SetActive(false);

        menuPanel.SetActive(true);
        stopPanel.SetActive(false);
        exitPanel.SetActive(true);
        RefreshStatus();

        CarSpawner spawner = GameObject.FindObjectOfType<CarSpawner>();

        if (spawner)
            spawner.EnsureOneCar();
    }

}
