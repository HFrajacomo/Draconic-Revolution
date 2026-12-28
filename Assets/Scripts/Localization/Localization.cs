using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

/*
Client only. Turns a text key into the text of the language the player chose
	Every text the player reads has a key, like "menu.main.singleplayer", and every language has a text for it in its tables
	(Resources/Localization/<code>/*.json, loaded at boot by LocalizationLoader). Code asks for texts here:
		Localization.Get("death.title")                  -> "You died" / "Você morreu" / "Has muerto"
		Localization.Format("death.respawn_in", seconds) -> "Respawning in 5", with {0} replaced by seconds
	Texts in the scenes have a LocalizedText component instead, which asks for its key when shown and when the language changes

	A key missing in the chosen language is asked to its fallback language, then to English. A key missing everywhere shows as [key],
	so it can't go unnoticed in a test, and is logged once
	The language is chosen in Options > Game > Language (OptionsMenu) and saved in config.cfg as "language" (Configurations)
*/
public static class Localization{
	public static readonly string DEFAULT_LANGUAGE = "en";

	// Called after the language changed, so whatever shows text can show it again
	public static event Action LanguageChanged;

	private static List<Language> languages = new List<Language>();
	private static Dictionary<string, Language> byCode = new Dictionary<string, Language>();
	private static Language current;
	private static Language english;
	private static HashSet<string> reportedMissing = new HashSet<string>();
	// Longest chain of fallbacks followed, so two languages falling back to each other can't loop
	private static readonly int MAX_FALLBACKS = 4;


	// Called by LocalizationLoader once every table was read. Starts in English, until Configurations applies the saved language
	public static void Register(List<Language> loaded){
		languages = loaded;
		byCode.Clear();
		reportedMissing.Clear();

		foreach(Language language in languages)
			byCode[language.code] = language;

		byCode.TryGetValue(DEFAULT_LANGUAGE, out english);
		current = english;

		if(current == null && languages.Count > 0)
			current = languages[0];
	}

	// False on the Server and in scenes opened without the Loader: LocalizedText then leaves the scene's own text
	public static bool IsLoaded(){return current != null;}

	public static string CurrentCode(){return current != null ? current.code : DEFAULT_LANGUAGE;}

	public static CultureInfo CurrentCulture(){return current != null ? current.culture : CultureInfo.InvariantCulture;}

	// Every language, in LANGUAGE_LIST order (the order of the list in Options)
	public static IReadOnlyList<Language> GetLanguages(){return languages;}

	public static bool HasLanguage(string code){return code != null && byCode.ContainsKey(code);}

	// Shows the game in another language. False, and nothing changes, if it doesn't exist
	public static bool SetLanguage(string code){
		Language language;

		if(code == null || !byCode.TryGetValue(code, out language))
			return false;

		if(language == current)
			return true;

		current = language;

		if(LanguageChanged != null)
			LanguageChanged();

		return true;
	}

	// The text of a key in the current language
	public static string Get(string key){
		string text;

		if(TryGet(key, out text))
			return text;

		ReportMissing(key);
		return "[" + key + "]";
	}

	// The text of a key with its {0}, {1}... replaced by the values, numbers written the language's way
	public static string Format(string key, params object[] values){
		string text = Get(key);

		try{
			return string.Format(CurrentCulture(), text, values);
		}
		catch(FormatException){
			if(reportedMissing.Add("format:" + CurrentCode() + ":" + key))
				Debug.LogError($"[Localization] The {CurrentCode()} text of \"{key}\" has a broken {{}} placeholder: \"{text}\"");

			return text;
		}
	}

	/*
	For content that has its own English name (items, blocks, clothing): the translation if there is one, else that name.
	Content's English text stays in its own file (an item's JSON "name"), so it's never copied into the en tables
	*/
	public static string GetOr(string key, string sourceText){
		string text;

		if(TryGet(key, out text))
			return text;

		return sourceText;
	}

	/*
	A name written the way keys are: lowercase words joined by _, anything that isn't a letter or digit dropped
		"Chaotic Evil" -> "chaotic_evil", "<No Top>" -> "no_top", "Basic with Gloves" -> "basic_with_gloves"
	*/
	public static string KeyName(string name){
		StringBuilder builder = new StringBuilder();
		bool pendingSeparator = false;

		if(name == null)
			return "";

		foreach(char c in name.ToLowerInvariant()){
			if(char.IsLetterOrDigit(c)){
				if(pendingSeparator && builder.Length > 0)
					builder.Append('_');

				builder.Append(c);
				pendingSeparator = false;
			}
			else{
				pendingSeparator = true;
			}
		}

		return builder.ToString();
	}

	// The current language, then its fallbacks, then English
	public static bool TryGet(string key, out string text){
		Language language = current;
		int steps = 0;

		text = null;

		if(key == null)
			return false;

		while(language != null && steps <= MAX_FALLBACKS){
			if(language.texts.TryGetValue(key, out text))
				return true;

			if(string.IsNullOrEmpty(language.fallback) || !byCode.TryGetValue(language.fallback, out language))
				break;

			steps++;
		}

		return english != null && english.texts.TryGetValue(key, out text);
	}

	private static void ReportMissing(string key){
		if(IsLoaded() && reportedMissing.Add(key))
			Debug.LogWarning($"[Localization] No text for the key \"{key}\" in {CurrentCode()} nor in English. Add it to Resources/Localization/{DEFAULT_LANGUAGE}/");
	}
}
