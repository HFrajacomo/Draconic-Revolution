using System;

/*
A parameter of an Admin Console command
	name is shown in the syntax (SetTime <HH:MM>), description in the command's help (-h)
	options are the values suggested while typing it. Null when any value is accepted
	optionsProvider gives the options when they are only known after loading (entity names). It's asked every time, so it must be cheap
	optional parameters can be left out. They come after every required one, and are shown as [name]
*/
public class ConsoleParameter {
	public string name;
	public string description;
	public string[] options;
	public Func<string[]> optionsProvider;
	public bool optional;

	public ConsoleParameter(string name, string description, string[] options=null, bool optional=false){
		this.name = name;
		this.description = description;
		this.options = options;
		this.optional = optional;
	}

	public ConsoleParameter(string name, string description, Func<string[]> optionsProvider, bool optional=false){
		this.name = name;
		this.description = description;
		this.optionsProvider = optionsProvider;
		this.optional = optional;
	}

	// Suggested values, or null when any value is accepted
	public string[] GetOptions(){
		if(this.optionsProvider != null)
			return this.optionsProvider();

		return this.options;
	}

	// <name> or [name]
	public string GetDisplayName(){
		return this.optional ? "[" + this.name + "]" : "<" + this.name + ">";
	}
}
