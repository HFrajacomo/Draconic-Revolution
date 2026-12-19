using System.Text;

/*
A command of the Admin Console (see ConsoleCommands, which registers and runs them)
	Client commands run in ExecuteClient. Server commands are validated by the client, sent to the Server (CONSOLECOMMAND) and validated again there before ExecuteServer,
	since the Server never trusts a client. The -h flag (help) is handled by ConsoleCommands for every command

	To add a command: subclass this, give it a name, description and parameters, check the values of its arguments in ValidateArguments,
	run it in ExecuteClient or ExecuteServer, and add it to ConsoleCommands.COMMANDS
*/
public abstract class ConsoleCommand {
	public string name;
	public string description;
	public bool runsOnServer;
	public ConsoleParameter[] parameters;

	protected ConsoleCommand(string name, string description, bool runsOnServer, params ConsoleParameter[] parameters){
		this.name = name;
		this.description = description;
		this.runsOnServer = runsOnServer;
		this.parameters = parameters;
	}

	// Checks the arguments without running the command. error explains what is wrong
	public bool Validate(string[] args, out string error){
		int required = GetRequiredCount();
		int total = this.parameters.Length;

		if(args.Length < required || args.Length > total){
			if(required == total)
				error = this.name + " takes " + total + (total == 1 ? " parameter" : " parameters") + ", but got " + args.Length;
			else
				error = this.name + " takes " + required + " to " + total + " parameters, but got " + args.Length;

			return false;
		}

		return ValidateArguments(args, out error);
	}

	// Parameters that can't be left out (the ones before the first optional one)
	public int GetRequiredCount(){
		for(int i=0; i < this.parameters.Length; i++){
			if(this.parameters[i].optional)
				return i;
		}

		return this.parameters.Length;
	}

	// Checks the values of the arguments. Their count was already checked: optional ones may be missing
	protected virtual bool ValidateArguments(string[] args, out string error){
		error = null;
		return true;
	}

	public virtual ConsoleCommandResult ExecuteClient(string[] args){
		return ConsoleCommandResult.Fail(this.name + " runs on the Server");
	}

	public virtual ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		return ConsoleCommandResult.Fail(this.name + " doesn't run on the Server");
	}

	// SetTime <HH:MM>, Spawn <entity> [count]
	public string GetSyntax(){
		StringBuilder builder = new StringBuilder(this.name);

		for(int i=0; i < this.parameters.Length; i++)
			builder.Append(' ').Append(this.parameters[i].GetDisplayName());

		return builder.ToString();
	}

	// Description, syntax and every parameter. Shown by the -h flag
	public string GetHelp(){
		StringBuilder builder = new StringBuilder();

		builder.Append(GetSyntax()).Append('\n');
		builder.Append("  ").Append(this.description);

		if(this.parameters.Length > 0)
			builder.Append("\nParameters:");

		for(int i=0; i < this.parameters.Length; i++){
			string[] options = this.parameters[i].GetOptions();

			builder.Append("\n  ").Append(this.parameters[i].GetDisplayName()).Append("  ").Append(this.parameters[i].description);

			if(this.parameters[i].optional)
				builder.Append(" (optional)");
			if(options != null)
				builder.Append("\n      Values: ").Append(string.Join(", ", options));
		}

		builder.Append("\nFlags:\n  -h  Shows this help");

		return builder.ToString();
	}
}
