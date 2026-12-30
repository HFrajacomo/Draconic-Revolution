using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

/*
Client only. The keys that can be picked in Options > Controls, and their names
	A key that writes a character has the name it has in the active keyboard layout of the system, which can change while playing. The others (Space, the
	arrows, the buttons of the mouse...) have a text in every language, "key.<name>"
*/
public static class KeyNames{
	public static readonly string KEYBOARD = "<Keyboard>/";
	public static readonly string MOUSE = "<Mouse>/";
	public static readonly string WHEEL_UP = MOUSE + "scroll/up";
	public static readonly string WHEEL_DOWN = MOUSE + "scroll/down";
	// The only ones that Windows gives to games
	public static readonly string[] MOUSE_BUTTONS = {"leftButton", "rightButton", "middleButton", "backButton", "forwardButton"};

	private static readonly string TEXT_PREFIX = "key.";
	private static readonly string NUMPAD = "numpad";

	// Characters of the American keyboard, for the keys whose own can't be shown
	private static readonly Dictionary<string, string> AMERICAN_CHARACTERS = new Dictionary<string, string>(){
		{"backquote", "`"}, {"quote", "'"}, {"semicolon", ";"}, {"comma", ","}, {"period", "."}, {"slash", "/"}, {"backslash", "\\"},
		{"leftBracket", "["}, {"rightBracket", "]"}, {"minus", "-"}, {"equals", "="}
	};
	private static readonly Dictionary<string, string> NUMPAD_CHARACTERS = new Dictionary<string, string>(){
		{"Divide", "/"}, {"Multiply", "*"}, {"Plus", "+"}, {"Minus", "-"}, {"Period", "."}, {"Equals", "="}
	};


	// Whether a key can be given to an action. The system opens its own menus with the Windows keys, and players' music has the media ones
	public static bool CanBePicked(KeyControl key){
		return key.keyCode != Key.LeftMeta && key.keyCode != Key.RightMeta && !key.synthetic && !key.name.StartsWith("media");
	}

	public static string GetPath(KeyControl key){return KEYBOARD + key.name;}

	// Whether a path is a key that can be picked. Without a keyboard there is nothing to compare it with, so it's accepted
	public static bool Exists(string path){
		KeyControl key;

		if(path == WHEEL_UP || path == WHEEL_DOWN)
			return true;
		if(path.StartsWith(MOUSE))
			return Array.IndexOf(MOUSE_BUTTONS, path.Substring(MOUSE.Length)) >= 0;
		if(!path.StartsWith(KEYBOARD))
			return false;

		key = FindKey(path);
		return Keyboard.current == null || (key != null && CanBePicked(key));
	}

	// The name of a key, for the player
	public static string Get(string path){
		string name;
		KeyControl key;

		if(path.StartsWith(MOUSE))
			return Localization.Get(TEXT_PREFIX + "mouse." + path.Substring(MOUSE.Length).Replace('/', '_').ToLowerInvariant());

		name = path.Substring(KEYBOARD.Length);
		key = FindKey(path);

		if(IsCharacter(name))
			return key != null && CanBeShown(key.displayName) ? key.displayName : GetAmericanName(name);
		if(IsFunction(name))
			return name.ToUpperInvariant();
		if(name.StartsWith(NUMPAD) && name != "numpadEnter")
			return Localization.Format(TEXT_PREFIX + NUMPAD, GetNumpadCharacter(name.Substring(NUMPAD.Length)));

		return Localization.Get(TEXT_PREFIX + name.ToLowerInvariant());
	}

	private static KeyControl FindKey(string path){
		if(Keyboard.current == null)
			return null;

		foreach(KeyControl key in Keyboard.current.allKeys){
			if(string.Equals(GetPath(key), path, StringComparison.OrdinalIgnoreCase))
				return key;
		}

		return null;
	}

	// Letters, digits, symbols, and the extra keys of the keyboards of some countries
	private static bool IsCharacter(string name){
		return name.Length == 1 || AMERICAN_CHARACTERS.ContainsKey(name) || name.StartsWith("OEM");
	}

	// F1 to F24
	private static bool IsFunction(string name){
		return name.Length > 1 && name[0] == 'f' && char.IsDigit(name[1]);
	}

	private static string GetAmericanName(string name){
		string character;

		return AMERICAN_CHARACTERS.TryGetValue(name, out character) ? character : name.ToUpperInvariant();
	}

	private static string GetNumpadCharacter(string name){
		string character;

		return NUMPAD_CHARACTERS.TryGetValue(name, out character) ? character : name;
	}

	// The font of the game only has Latin letters
	private static bool CanBeShown(string name){
		if(string.IsNullOrWhiteSpace(name))
			return false;

		foreach(char character in name){
			if(!GameFonts.Body().HasCharacter(character))
				return false;
		}

		return true;
	}
}
