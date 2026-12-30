using System.Globalization;
using System.Text;

/*
Client only. Texts as searches compare them: "Lapis" finds "Lápis" and "stol" finds "Stół", whatever keyboard the player has
	Both the text that is searched and what the player typed must go through Simplify, and are then compared with string.Contains
*/
public static class SearchText{

	// Lower case, without accents and without spaces at the ends
	public static string Simplify(string text){
		StringBuilder builder = new StringBuilder(text.Length);
		string separated;

		// Halves of characters like emojis can't be normalized
		foreach(char c in text){
			if(!char.IsSurrogate(c))
				builder.Append(c);
		}

		// Separates the letters from their accents, which are then left out
		separated = builder.ToString().Normalize(NormalizationForm.FormD);
		builder.Clear();

		foreach(char c in separated){
			if(CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
				continue;

			// Letters that aren't made of another one and an accent
			switch(char.ToLowerInvariant(c)){
				case '\u0142': // Polish l with a stroke
					builder.Append('l');
					break;
				case '\u00DF': // German sharp s
					builder.Append("ss");
					break;
				default:
					builder.Append(char.ToLowerInvariant(c));
					break;
			}
		}

		return builder.ToString().Trim();
	}
}
