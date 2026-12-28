using System.Globalization;
using UnityEngine;

/*
Client only. Colors as text, the way they're copied and pasted. Colors are opaque: opacity is never written or read
	Written: #RRGGBB
	Read: #RRGGBB, RRGGBB, #RGB, RGB, "146, 140, 70" and "rgb(146, 140, 70)"
*/
public static class ColorText{
	// Longer texts can't be a color. The clipboard can hold a whole document
	private static readonly int MAX_LENGTH = 64;
	private static readonly string RGB_START = "rgb(";
	private static readonly string RGB_END = ")";


	public static string ToHex(Color32 color){
		return $"#{color.r:X2}{color.g:X2}{color.b:X2}";
	}

	// False if the text isn't a color
	public static bool TryParse(string text, out Color32 color){
		color = new Color32(0, 0, 0, 255);

		if(string.IsNullOrEmpty(text) || text.Length > MAX_LENGTH)
			return false;

		text = text.Trim();
		return TryParseHex(text, ref color) || TryParseNumbers(text, ref color);
	}

	private static bool TryParseHex(string text, ref Color32 color){
		int code;

		if(text.StartsWith("#"))
			text = text.Substring(1);

		// #RGB is short for #RRGGBB
		if(text.Length == 3)
			text = new string(new char[]{text[0], text[0], text[1], text[1], text[2], text[2]});

		if(text.Length != 6 || !int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
			return false;

		color = new Color32((byte)(code >> 16), (byte)(code >> 8), (byte)code, 255);
		return true;
	}

	private static bool TryParseNumbers(string text, ref Color32 color){
		string[] parts;
		byte r, g, b;

		if(text.StartsWith(RGB_START, System.StringComparison.OrdinalIgnoreCase) && text.EndsWith(RGB_END))
			text = text.Substring(RGB_START.Length, text.Length - RGB_START.Length - RGB_END.Length);

		parts = text.Split(',');

		if(parts.Length != 3 || !TryParseByte(parts[0], out r) || !TryParseByte(parts[1], out g) || !TryParseByte(parts[2], out b))
			return false;

		color = new Color32(r, g, b, 255);
		return true;
	}

	private static bool TryParseByte(string text, out byte value){
		return byte.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value);
	}
}
