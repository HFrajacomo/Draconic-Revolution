using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

/*
Client only. Reads every language of Resources/Localization/LANGUAGE_LIST and gives them to Localization
	A language is a folder named after its code:
		LANGUAGE.json   its name, number culture and fallback language (see Language)
		*.json          its tables of "key": "text" (see LocalizationTable). Any file in the folder is read, so a new table needs no code
	English (en) is required: it's the last fallback of every key
	Checks, logged as errors: unreadable lines, a key in two tables of a language, and a translation whose {0} {1}... differ from English's.
	Keys missing in a translation are only counted here: DevScripts/Localization/localization_check.py lists them
*/
public class LocalizationLoader : BaseLoader{
	private static readonly string LOCALIZATION_RESPATH = "Localization/";
	private static readonly string LANGUAGE_LIST_RESPATH = "Localization/LANGUAGE_LIST";
	private static readonly string LANGUAGE_FILE = "LANGUAGE";
	private static readonly Regex PLACEHOLDER = new Regex(@"\{(\d+)[^}]*\}");

	private bool isClient;

	public LocalizationLoader(bool client){
		this.isClient = client;
	}

	public override bool Load(){
		List<string> codes;
		List<Language> languages = new List<Language>();
		List<string> errors = new List<string>();
		Language english = null;

		// The Server never shows text to a player
		if(!this.isClient)
			return true;

		codes = LoaderList.Parse(LANGUAGE_LIST_RESPATH, "LANGUAGE_LIST");

		foreach(string code in codes){
			Language language = LoadLanguage(code, errors);

			if(language == null)
				continue;

			languages.Add(language);

			if(code == Localization.DEFAULT_LANGUAGE)
				english = language;
		}

		if(english == null){
			Debug.LogError($"[LocalizationLoader] LANGUAGE_LIST has no \"{Localization.DEFAULT_LANGUAGE}\" folder: English is required, it's every text's last fallback");
			return false;
		}

		foreach(Language language in languages){
			if(language != english)
				CompareWithEnglish(language, english, errors);
		}

		foreach(string error in errors)
			Debug.LogError("[LocalizationLoader] " + error);

		Localization.Register(languages);
		return errors.Count == 0;
	}

	private Language LoadLanguage(string code, List<string> errors){
		TextAsset[] files = Resources.LoadAll<TextAsset>(LOCALIZATION_RESPATH + code);
		Language language = new Language(code);
		bool hasLanguageFile = false;

		if(files.Length == 0){
			errors.Add($"LANGUAGE_LIST names \"{code}\", but Resources/{LOCALIZATION_RESPATH}{code}/ has no files");
			return null;
		}

		foreach(TextAsset file in files){
			string fileName = $"{code}/{file.name}.json";
			List<KeyValuePair<string, string>> pairs = LocalizationTable.Parse(file.text, fileName, errors);

			if(file.name == LANGUAGE_FILE){
				hasLanguageFile = true;
				ReadLanguageInfo(language, pairs, fileName, errors);
				continue;
			}

			foreach(KeyValuePair<string, string> pair in pairs){
				if(language.texts.ContainsKey(pair.Key))
					errors.Add($"{fileName}: key \"{pair.Key}\" is also in another table of {code}");
				else
					language.texts.Add(pair.Key, pair.Value);
			}
		}

		if(!hasLanguageFile)
			errors.Add($"{code}/ has no {LANGUAGE_FILE}.json: its name in the Options dropdown will be \"{code}\"");

		return language;
	}

	private void ReadLanguageInfo(Language language, List<KeyValuePair<string, string>> pairs, string fileName, List<string> errors){
		foreach(KeyValuePair<string, string> pair in pairs){
			switch(pair.Key){
				case "name":
					language.name = pair.Value;
					break;
				case "fallback":
					language.fallback = pair.Value;
					break;
				case "culture":
					try{
						language.culture = CultureInfo.GetCultureInfo(pair.Value);
					}
					catch(CultureNotFoundException){
						errors.Add($"{fileName}: unknown culture \"{pair.Value}\", numbers will be written the neutral way");
					}
					break;
				default:
					errors.Add($"{fileName}: unknown field \"{pair.Key}\"");
					break;
			}
		}
	}

	// A translation must fill the same {0} {1}... as English, or Format would show the wrong values or fail
	private void CompareWithEnglish(Language language, Language english, List<string> errors){
		int missing = 0;

		foreach(KeyValuePair<string, string> pair in english.texts){
			string translated;

			if(!language.texts.TryGetValue(pair.Key, out translated)){
				missing++;
				continue;
			}

			if(GetPlaceholders(pair.Value) != GetPlaceholders(translated))
				errors.Add($"{language.code}: \"{pair.Key}\" has the placeholders {GetPlaceholders(translated)} but English has {GetPlaceholders(pair.Value)}");
		}

		if(missing > 0)
			Debug.LogWarning($"[LocalizationLoader] {language.code} lacks {missing} English keys, shown in English. Run DevScripts/Localization/localization_check.py to list them");
	}

	// The placeholder numbers of a text, sorted, like "{0}{1}"
	private static string GetPlaceholders(string text){
		SortedSet<int> numbers = new SortedSet<int>();
		string result = "";

		foreach(Match match in PLACEHOLDER.Matches(text))
			numbers.Add(int.Parse(match.Groups[1].Value));

		foreach(int number in numbers)
			result += "{" + number + "}";

		return result.Length > 0 ? result : "none";
	}
}
