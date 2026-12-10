using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.IO;

public class GenPathFromDriving : MonoBehaviour {

	public GameObject carObj;
	public ICar car;
	private StreamWriter writer;
	public string outputFilename;
	public float sampleDist = 2.0f;
	Vector3 lastSample = Vector3.zero;

	void Awake()
	{
		car = carObj.GetComponent<ICar>();

		if(car != null)
		{
            // Resources 目录在构建产物中同样不保证存在(与 Logger 同款崩溃,#686)
            string resDir = Application.dataPath + "/Resources";
            System.IO.Directory.CreateDirectory(resDir);

            string filename = resDir + "/" + outputFilename;

			writer = new StreamWriter(filename);

			Debug.Log("Opening file for path at: " + filename);
		}

	}
	
	// Update is called once per frame
	void Update () 
	{
		if(writer != null)
		{
			Vector3 p = carObj.transform.position;

			if((p - lastSample).magnitude > sampleDist)
			{
				lastSample = p;
				writer.WriteLine(string.Format("{0},{1},{2}", p.x, p.y, p.z));
			}
		}
	}

	public void Shutdown()
	{
		if(writer != null)
		{
			writer.Close();
			writer = null;
		}
	}

	void OnDestroy()
	{
		Shutdown();
	}

}
