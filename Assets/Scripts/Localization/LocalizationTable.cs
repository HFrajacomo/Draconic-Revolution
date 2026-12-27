using System.Collections.Generic;
using System.Globalization;
using System.Text;

/*
Reads one translation table, or the colors of a UI theme (UITheme): a flat JSON object of "key": "text" pairs, with // and /* *\/ comments allowed between the pairs
	{
		// Main menu
		"menu.main.singleplayer": "Singleplayer",
		"death.respawn_in": "Respawning in {0}",    // {0}: seconds left
	}
	A trailing comma is fine. Strings understand \" \\ \n \t \/ and \uXXXX. Comment marks inside a string are text, so "http://..." is safe
	(JsonFormatter.RemoveComments would cut it, and JsonUtility can't read a dictionary, which is why this small reader exists)
	Problems are added to errors as "file (line N): what is wrong", and the pairs read before the problem are kept
*/
public static class LocalizationTable{
	// Pairs in file order. A key that appears twice keeps its first text, and the second is reported
	public static List<KeyValuePair<string, string>> Parse(string text, string file, List<string> errors){
		List<KeyValuePair<string, string>> pairs = new List<KeyValuePair<string, string>>();
		HashSet<string> seen = new HashSet<string>();
		Reader reader = new Reader(text, file, errors);
		string key, value;

		reader.SkipBlank();

		if(!reader.Expect('{'))
			return pairs;

		while(true){
			reader.SkipBlank();

			if(reader.AtEnd()){
				reader.Error("the file ends before its closing }");
				return pairs;
			}

			if(reader.Peek() == '}')
				return pairs;

			if(!reader.ReadString(out key))
				return pairs;

			reader.SkipBlank();

			if(!reader.Expect(':'))
				return pairs;

			reader.SkipBlank();

			if(!reader.ReadString(out value))
				return pairs;

			if(seen.Add(key))
				pairs.Add(new KeyValuePair<string, string>(key, value));
			else
				reader.Error($"key \"{key}\" appears twice, the second one is ignored");

			reader.SkipBlank();

			if(reader.Peek() == ',')
				reader.Advance();
			else if(reader.Peek() != '}'){
				reader.Error("expected , or } after a text");
				return pairs;
			}
		}
	}

	// Walks the text one character at a time, counting lines for the error messages
	private class Reader{
		private string text;
		private string file;
		private List<string> errors;
		private int position = 0;
		private int line = 1;

		public Reader(string text, string file, List<string> errors){
			this.text = text ?? "";
			this.file = file;
			this.errors = errors;

			// A UTF-8 byte order mark at the start is not text
			if(this.text.Length > 0 && this.text[0] == '\uFEFF')
				this.position = 1;
		}

		public bool AtEnd(){return this.position >= this.text.Length;}
		public char Peek(){return AtEnd() ? '\0' : this.text[this.position];}

		public void Advance(){
			if(this.text[this.position] == '\n')
				this.line++;

			this.position++;
		}

		public void Error(string message){
			this.errors.Add($"{this.file} (line {this.line}): {message}");
		}

		public bool Expect(char c){
			if(Peek() == c){
				Advance();
				return true;
			}

			Error($"expected {c}");
			return false;
		}

		// Skips spaces, line breaks and comments
		public void SkipBlank(){
			while(!AtEnd()){
				char c = Peek();

				if(char.IsWhiteSpace(c)){
					Advance();
				}
				else if(c == '/' && this.position + 1 < this.text.Length && this.text[this.position + 1] == '/'){
					while(!AtEnd() && Peek() != '\n')
						Advance();
				}
				else if(c == '/' && this.position + 1 < this.text.Length && this.text[this.position + 1] == '*'){
					Advance();
					Advance();

					while(!AtEnd() && !(Peek() == '*' && this.position + 1 < this.text.Length && this.text[this.position + 1] == '/'))
						Advance();

					if(AtEnd()){
						Error("a /* comment is never closed");
						return;
					}

					Advance();
					Advance();
				}
				else{
					return;
				}
			}
		}

		public bool ReadString(out string value){
			StringBuilder builder = new StringBuilder();
			char c;

			value = null;

			if(Peek() != '"'){
				Error("expected a text in \"quotes\"");
				return false;
			}

			Advance();

			while(true){
				if(AtEnd()){
					Error("a text is never closed with \"");
					return false;
				}

				c = Peek();

				if(c == '"'){
					Advance();
					value = builder.ToString();
					return true;
				}

				if(c == '\n'){
					Error("a text can't span lines: write \\n for a line break");
					return false;
				}

				if(c != '\\'){
					builder.Append(c);
					Advance();
					continue;
				}

				Advance();

				if(AtEnd())
					continue;

				c = Peek();
				Advance();

				switch(c){
					case 'n': builder.Append('\n'); break;
					case 't': builder.Append('\t'); break;
					case 'r': break;
					case '"': builder.Append('"'); break;
					case '\\': builder.Append('\\'); break;
					case '/': builder.Append('/'); break;
					case 'u':
						if(this.position + 4 <= this.text.Length && int.TryParse(this.text.Substring(this.position, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int unicode)){
							builder.Append((char)unicode);

							for(int i = 0; i < 4; i++)
								Advance();
						}
						else{
							Error("\\u must be followed by 4 hexadecimal digits");
						}
						break;
					default:
						Error($"unknown escape \\{c}");
						break;
				}
			}
		}
	}
}
