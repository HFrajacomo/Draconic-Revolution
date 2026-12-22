using UnityEngine;
using TMPro;

/*
Client only. The one place that says which fonts the game uses
	Title: Jacquard 24, a pixel blackletter for the game's name, screen titles and big headings
	Body: Jersey 15, a pixel font for everything else (menus, HUD, inventory, tooltips, console)
	Both are SIL Open Font License fonts in Resources/Fonts/<Font>/, each next to its OFL.txt, whose text must ship with the game

	Texts in the scenes get these fonts from Editor Tools/Fonts/Apply Game Fonts (GameFontsSetup), texts built in code ask for them here
	Both fonts are drawn smaller than Poppins and LiberationSans, the fonts they replaced, at the same font size. So a font size keeps
	meaning the same visual size, the TMP font assets are scaled up by the SIZE_SCALE values (Face Info > Scale), and the legacy Text sizes
	in the scenes were multiplied by them once, when the tool swapped their font
*/
public static class GameFonts{
	// Resources paths of the TMP font assets (made by GameFontsSetup) and of the font files (used by legacy UI Text)
	public static readonly string TITLE_FONT_PATH = "Fonts/Jacquard24/Jacquard24 SDF";
	public static readonly string BODY_FONT_PATH = "Fonts/Jersey15/Jersey15 SDF";
	public static readonly string TITLE_FONT_FILE_PATH = "Fonts/Jacquard24/Jacquard24-Regular";
	public static readonly string BODY_FONT_FILE_PATH = "Fonts/Jersey15/Jersey15-Regular";

	// Cap height of the replaced fonts (Poppins 0.698 em, LiberationSans 0.688 em) over the new fonts' (Jacquard 24 0.581 em, Jersey 15 0.556 em)
	public static readonly float TITLE_SIZE_SCALE = 1.2f;
	public static readonly float BODY_SIZE_SCALE = 1.25f;

	private static TMP_FontAsset title;
	private static TMP_FontAsset body;


	// Font for the game's name, screen titles and big headings
	public static TMP_FontAsset Title(){
		if(GameFonts.title == null)
			GameFonts.title = Load(TITLE_FONT_PATH);

		return GameFonts.title;
	}

	// Font for every other text
	public static TMP_FontAsset Body(){
		if(GameFonts.body == null)
			GameFonts.body = Load(BODY_FONT_PATH);

		return GameFonts.body;
	}

	// Falls back to TMP's default font, so a missing asset shows text in the wrong font, not no text
	private static TMP_FontAsset Load(string path){
		TMP_FontAsset font = Resources.Load<TMP_FontAsset>(path);

		if(font == null){
			Debug.LogError($"[GameFonts] Resources/{path} was not found. Run Editor Tools/Fonts/Apply Game Fonts in the Editor");
			font = TMP_Settings.defaultFontAsset;
		}

		return font;
	}
}
