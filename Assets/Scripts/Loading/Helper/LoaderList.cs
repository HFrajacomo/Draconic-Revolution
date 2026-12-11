using System.Collections.Generic;
using UnityEngine;

// Reads the list files of the loaders: one codename per line. Empty lines and lines starting with '#' or ' ' are skipped
public static class LoaderList{
	public static List<string> Parse(string resourcePath, string listName){
		List<string> names = new List<string>();
		TextAsset textAsset = Resources.Load<TextAsset>(resourcePath);

		if(textAsset == null){
			Debug.LogError($"Couldn't locate the {listName} at Resources/{resourcePath}");
			Application.Quit();
			return names;
		}

		foreach(string line in textAsset.text.Replace("\r", "").Split("\n")){
			if(line.Length == 0)
				continue;
			if(line[0] == '#')
				continue;
			if(line[0] == ' ')
				continue;

			names.Add(line.Trim());
		}

		return names;
	}
}
