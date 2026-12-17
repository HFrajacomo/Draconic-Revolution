/*
A parameter of an Admin Console command
	name is shown in the syntax (SetTime <HH:MM>), description in the command's help (-h)
	options are the values suggested while typing it. Null when any value is accepted
*/
public class ConsoleParameter {
	public string name;
	public string description;
	public string[] options;

	public ConsoleParameter(string name, string description, string[] options=null){
		this.name = name;
		this.description = description;
		this.options = options;
	}
}
