using System;
using UnityEngine;

/*
Client only. Tuning of the wind streaks (see WindStreakRenderer and Game Details/Wind_Streaks.md)
	Every parameter is explained in the commented Resources/VFX/WIND_STREAKS.json. Values out of range are brought back into it
	A section missing from the file keeps the values written here
*/
[Serializable]
public class WindStreakSettings{
	public WindStreakAmountSettings amount = new WindStreakAmountSettings();
	public WindStreakPlaceSettings place = new WindStreakPlaceSettings();
	public WindStreakShapeSettings shape = new WindStreakShapeSettings();
	public WindStreakLookSettings look = new WindStreakLookSettings();

	public static readonly string RESPATH = "VFX/WIND_STREAKS";


	// Null (logged) if the file is missing or can't be read, so no streaks are drawn
	public static WindStreakSettings Load(){
		TextAsset file = Resources.Load<TextAsset>(RESPATH);
		WindStreakSettings settings;

		if(file == null){
			Debug.LogError($"[WindStreakSettings] Resources/{RESPATH}.json is missing: no wind streaks are drawn");
			return null;
		}

		try{
			settings = JsonUtility.FromJson<WindStreakSettings>(JsonFormatter.RemoveComments(file.text));
		}
		catch(Exception e){
			Debug.LogError($"[WindStreakSettings] Resources/{RESPATH}.json couldn't be read, so no wind streaks are drawn: {e.Message}");
			return null;
		}

		settings.amount.Validate();
		settings.place.Validate();
		settings.shape.Validate();
		settings.look.Validate();

		return settings;
	}
}

[Serializable]
public class WindStreakAmountSettings{
	public float minWind = 0.2f;
	public float fullWind = 0.7f;
	public float steadyPerSecond = 0.375f;
	public float gustPerSecond = 9f;
	public float rainFactor = 0.5f;
	public int maxStreaks = 21;

	// Two triangles between each pair of points must fit in a 16-bit index buffer
	private static readonly int MAX_STREAKS = 64;

	public void Validate(){
		this.minWind = Mathf.Clamp01(this.minWind);
		this.fullWind = Mathf.Max(this.fullWind, this.minWind + 0.01f);
		this.steadyPerSecond = Mathf.Max(this.steadyPerSecond, 0f);
		this.gustPerSecond = Mathf.Max(this.gustPerSecond, 0f);
		this.rainFactor = Mathf.Clamp01(this.rainFactor);
		this.maxStreaks = Mathf.Clamp(this.maxStreaks, 1, MAX_STREAKS);
	}
}

[Serializable]
public class WindStreakPlaceSettings{
	public float minDistance = 5f;
	public float maxDistance = 18f;
	public float minHeight = -1f;
	public float maxHeight = 6f;
	public float minCameraDistance = 3f;
	public int minLight = 8;
	public float enclosedOpenness = 0.05f;
	public float openOpenness = 0.35f;

	public void Validate(){
		this.minDistance = Mathf.Max(this.minDistance, 1f);
		this.maxDistance = Mathf.Max(this.maxDistance, this.minDistance);
		this.maxHeight = Mathf.Max(this.maxHeight, this.minHeight);
		this.minCameraDistance = Mathf.Max(this.minCameraDistance, 0.5f);
		this.minLight = Mathf.Clamp(this.minLight, 0, 15);
		this.enclosedOpenness = Mathf.Clamp01(this.enclosedOpenness);
		this.openOpenness = Mathf.Max(this.openOpenness, this.enclosedOpenness + 0.01f);
	}
}

[Serializable]
public class WindStreakShapeSettings{
	public float minPathLength = 14f;
	public float maxPathLength = 24f;
	public float minVisibleLength = 5f;
	public float maxVisibleLength = 10f;
	public float width = 0.04f;
	public float waveHeight = 0.5f;
	public float waveLength = 12f;
	public float loopChance = 0.15f;
	public float gustLoopChance = 0.25f;
	public float minLoopRadius = 0.5f;
	public float maxLoopRadius = 1.1f;

	public void Validate(){
		this.minPathLength = Mathf.Max(this.minPathLength, 2f);
		this.maxPathLength = Mathf.Max(this.maxPathLength, this.minPathLength);
		this.minVisibleLength = Mathf.Max(this.minVisibleLength, 0.5f);
		this.maxVisibleLength = Mathf.Max(this.maxVisibleLength, this.minVisibleLength);
		this.width = Mathf.Max(this.width, 0.001f);
		this.waveHeight = Mathf.Max(this.waveHeight, 0f);
		this.waveLength = Mathf.Max(this.waveLength, 1f);
		this.loopChance = Mathf.Clamp01(this.loopChance);
		this.gustLoopChance = Mathf.Clamp01(this.gustLoopChance);
		this.minLoopRadius = Mathf.Max(this.minLoopRadius, 0.1f);
		this.maxLoopRadius = Mathf.Max(this.maxLoopRadius, this.minLoopRadius);
	}
}

[Serializable]
public class WindStreakLookSettings{
	public string color = "#FFFFFF";
	public float opacity = 0.35f;
	public float minSpeed = 6f;
	public float maxSpeed = 20f;
	public float minPixelWidth = 2f;
	public float fadeSeconds = 0.5f;

	// color, parsed
	[NonSerialized] public Color tint = Color.white;

	public void Validate(){
		if(string.IsNullOrEmpty(this.color) || !ColorUtility.TryParseHtmlString(this.color, out this.tint))
			this.tint = Color.white;

		this.opacity = Mathf.Clamp01(this.opacity);
		this.minSpeed = Mathf.Max(this.minSpeed, 0.5f);
		this.maxSpeed = Mathf.Max(this.maxSpeed, this.minSpeed);
		this.minPixelWidth = Mathf.Max(this.minPixelWidth, 0f);
		this.fadeSeconds = Mathf.Max(this.fadeSeconds, 0.01f);
	}
}
