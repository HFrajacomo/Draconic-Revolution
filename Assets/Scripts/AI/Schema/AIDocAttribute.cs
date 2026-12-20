using System;

/*
Description of an AI class or of one of its JSON fields, for the AI Editor (DevScripts/AIEditor)
	The editor shows it as help, and writes it as the comment of a field it adds to a JSON file
	Every type of the AITypeRegistry and every JSON field must have one: the AISchemaExporter warns about the missing ones
	Metadata only: nothing reads it at runtime
*/
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Field, Inherited = false)]
public class AIDocAttribute : System.Attribute{
	public readonly string text;

	public AIDocAttribute(string text){
		this.text = text;
	}
}
