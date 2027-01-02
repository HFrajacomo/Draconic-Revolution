/*
A row of the Admin Console's suggestion box (see ConsoleCommands.GetSuggestions)
	display is rich text built only from command definitions, never from typed text
	completion replaces the word being typed when the row is accepted with Tab. Null for rows that only show the syntax
	typedWords is how many words it replaces: 0 after a space, and more than 1 in names with spaces (GiveCommand)
*/
public struct ConsoleSuggestion {
	public string display;
	public string completion;
	public int typedWords;

	public ConsoleSuggestion(string display, string completion, int typedWords){
		this.display = display;
		this.completion = completion;
		this.typedWords = typedWords;
	}

	public bool IsSelectable(){return this.completion != null;}
}
