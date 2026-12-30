using System.Collections.Generic;
using UnityEngine;

/*
Client only. The look of the game's UI, picked in Options > Game > UI Theme and saved in config.cfg (ui_theme)
	A theme is a folder of Resources/UI/Themes, listed in THEME_LIST:
		THEME.json   its colors, as "name": "#RRGGBB" or "#RRGGBBAA"
		*.png        its pictures
	The default theme has everything. A picture or color that another theme doesn't have comes from it, so a theme only holds what it changes
	Every UI made in this style asks for its pictures and colors here, and never keeps its own: the journal (through JournalArt), the hotbars and the
	color picker of Character Creation
	A UI takes the theme when it's built. A UI of the Menu scene must build itself again if GetCurrent() changed since. Inside a world the theme can
	change too (GameMenu), and GameSettingsApplier.RebuildUI then builds the UIs of the world again: a new one must be added there
See SOPs/add_new_ui_theme.md
*/
public static class UITheme{
	public static readonly string DEFAULT_THEME = "wood";
	private static readonly string THEMES_RESPATH = "UI/Themes/";
	private static readonly string THEME_LIST_RESPATH = "UI/Themes/THEME_LIST";
	private static readonly string THEME_FILE = "THEME";
	private static readonly Color MISSING_COLOR = Color.magenta;

	private static string current = DEFAULT_THEME;
	private static List<string> themes;

	// Of the current theme, loaded when first asked for. The ones that came from the default theme are kept here too
	private static Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
	private static Dictionary<string, Color> colors;


	// Codes (folder names) of every theme, in the order of the arrows of UI Theme, in Options. Their names are the texts "ui_theme.<code>"
	public static IReadOnlyList<string> GetThemes(){
		if(themes == null)
			themes = LoaderList.Parse(THEME_LIST_RESPATH, "THEME_LIST");

		return themes;
	}

	public static bool HasTheme(string code){
		foreach(string theme in GetThemes()){
			if(theme == code)
				return true;
		}

		return false;
	}

	public static string GetCurrent(){return current;}

	// Used by the UIs built from now on. Use Configurations.SetUITheme, which also checks the code and saves the option
	public static void SetTheme(string code){
		if(code == current)
			return;

		current = code;
		sprites.Clear();
		colors = null;
	}

	// A picture of the current theme. null (a plain rectangle) if the default theme doesn't have it either, which is reported once
	public static Sprite GetSprite(string name){
		Sprite sprite;

		if(!sprites.TryGetValue(name, out sprite)){
			sprite = Resources.Load<Sprite>(THEMES_RESPATH + current + "/" + name);

			if(sprite == null && current != DEFAULT_THEME)
				sprite = Resources.Load<Sprite>(THEMES_RESPATH + DEFAULT_THEME + "/" + name);

			if(sprite == null)
				Debug.LogError($"[UITheme] Resources/{THEMES_RESPATH}{DEFAULT_THEME}/{name} was not found or isn't imported as a Sprite");

			sprites.Add(name, sprite);
		}

		return sprite;
	}

	// A color of the current theme. Magenta if the default theme doesn't have it either, which is reported once
	public static Color GetColor(string name){
		Color color;

		if(colors == null)
			LoadColors();

		if(!colors.TryGetValue(name, out color)){
			Debug.LogError($"[UITheme] Resources/{THEMES_RESPATH}{DEFAULT_THEME}/{THEME_FILE}.json has no color \"{name}\"");
			color = MISSING_COLOR;
			colors.Add(name, color);
		}

		return color;
	}

	// The default theme's colors, then the current theme's over them
	private static void LoadColors(){
		colors = new Dictionary<string, Color>();
		ReadColors(DEFAULT_THEME);

		if(current != DEFAULT_THEME)
			ReadColors(current);
	}

	private static void ReadColors(string theme){
		TextAsset file = Resources.Load<TextAsset>(THEMES_RESPATH + theme + "/" + THEME_FILE);
		List<string> errors = new List<string>();
		Color color;

		if(file == null){
			Debug.LogError($"[UITheme] Resources/{THEMES_RESPATH}{theme}/{THEME_FILE}.json was not found");
			return;
		}

		foreach(KeyValuePair<string, string> pair in LocalizationTable.Parse(file.text, $"{theme}/{THEME_FILE}.json", errors)){
			if(ColorUtility.TryParseHtmlString(pair.Value, out color))
				colors[pair.Key] = color;
			else
				errors.Add($"{theme}/{THEME_FILE}.json: \"{pair.Value}\" of \"{pair.Key}\" isn't a color like #RRGGBB");
		}

		foreach(string error in errors)
			Debug.LogError("[UITheme] " + error);
	}
}
