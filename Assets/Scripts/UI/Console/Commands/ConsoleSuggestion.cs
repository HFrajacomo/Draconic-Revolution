/*
A row of the Admin Console's suggestion box (see ConsoleCommands.GetSuggestions)
	display is rich text built only from command definitions, never from typed text
	completion replaces the word being typed when the row is accepted with Tab. Null for rows that only show the syntax
*/
public struct ConsoleSuggestion {
	public string display;
	public string completion;

	public ConsoleSuggestion(string display, string completion){
		this.display = display;
		this.completion = completion;
	}

	public bool IsSelectable(){return this.completion != null;}
}
