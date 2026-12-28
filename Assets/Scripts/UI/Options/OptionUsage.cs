using System;
using System.Collections.Generic;
using UnityEngine;

/*
Client only. How much of the graphics card, the processor and their memories each value of a setting uses, shown in Options. They're estimates, written by
hand in Resources/UI/OPTIONS_USAGE.json, which is read when Options first asks for one
*/
public static class OptionUsage{
	private static readonly string USAGE_RESPATH = "UI/OPTIONS_USAGE";

	private static Dictionary<string, OptionUsageProfile> profiles;


	// The rating of a value of a setting. Nothing at all if the file doesn't have the setting, which is reported once
	public static OptionRating Get(string name, int value){
		OptionUsageProfile profile;

		if(profiles == null)
			Load();

		if(!profiles.TryGetValue(name, out profile)){
			Debug.LogError($"[OptionUsage] Resources/{USAGE_RESPATH} has no setting \"{name}\"");
			profile = new OptionUsageProfile();
			profiles.Add(name, profile);
		}

		return profile.Get(value);
	}

	private static void Load(){
		TextAsset json = Resources.Load<TextAsset>(USAGE_RESPATH);

		profiles = new Dictionary<string, OptionUsageProfile>();

		if(json == null){
			Debug.LogError($"[OptionUsage] Resources/{USAGE_RESPATH} was not found");
			return;
		}

		foreach(OptionUsageProfile profile in JsonUtility.FromJson<OptionUsageFile>(JsonFormatter.RemoveComments(json.text)).settings)
			profiles[profile.name] = profile;
	}

	// Root of the file
	[Serializable]
	private class OptionUsageFile{
		public OptionUsageProfile[] settings = new OptionUsageProfile[0];
	}
}
