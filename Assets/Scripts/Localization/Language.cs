using System.Collections.Generic;
using System.Globalization;

/*
One language the game can be shown in, read by LocalizationLoader from Resources/Localization/<code>/
	code: its folder name and the value saved in config.cfg (en, pt-BR, es)
	name: how it is written in the language itself, shown in the Options dropdown (English, Português (Brasil), Español)
	fallback: the language asked when a text is missing here (English when empty)
	culture: how numbers are written (12.5 in English, 12,5 in Portuguese), and the alphabet that sorts items by name
	texts: every key of every table of the language, with its text
*/
public class Language{
	public string code;
	public string name;
	public string fallback;
	public CultureInfo culture;
	public Dictionary<string, string> texts = new Dictionary<string, string>();

	public Language(string code){
		this.code = code;
		this.name = code;
		this.fallback = "";
		this.culture = CultureInfo.InvariantCulture;
	}
}
