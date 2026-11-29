using System.Collections.Generic;
using UnityEngine;

// Loads the ambient profiles registered in AMBIENT_LIST. Only the client draws ambiences
public class AmbientLoader : BaseLoader{
	private static readonly string AMBIENCE_RESPATH = "World Generation/Ambience/";
	private static readonly string AMBIENCE_LIST_RESPATH = "World Generation/Ambience/AMBIENT_LIST";

	private static bool isClient;
	private static Dictionary<string, AmbientPreset> presets = new Dictionary<string, AmbientPreset>();

	public AmbientLoader(bool client){
		isClient = client;
	}

	public override bool Load(){
		if(!isClient)
			return false;

		bool failed = false;
		TextAsset textAsset;
		AmbientProfile profile;
		AmbientPreset preset;

		foreach(string name in LoaderList.Parse(AMBIENCE_LIST_RESPATH, "AMBIENT_LIST")){
			textAsset = Resources.Load<TextAsset>($"{AMBIENCE_RESPATH}{name}");

			if(textAsset == null){
				Debug.LogError($"Ambience codename: {name} has no JSON information and wasn't loaded");
				failed = true;
				continue;
			}

			profile = JsonUtility.FromJson<AmbientProfile>(JsonFormatter.RemoveComments(textAsset.text));

			try{
				preset = new AmbientPreset(name, profile, (string message) => {
					Debug.LogError($"[Ambience {name}] {message}");
					failed = true;
				});
			}
			catch(System.Exception e){
				Debug.LogError($"[Ambience {name}] is missing a section or value: {e.Message}");
				failed = true;
				continue;
			}

			presets.Add(name, preset);
		}

		if(failed)
			Application.Quit();

		return !failed;
	}

	public static bool Has(string name){return presets.ContainsKey(name);}
	public static AmbientPreset Get(string name){return presets[name];}
}
