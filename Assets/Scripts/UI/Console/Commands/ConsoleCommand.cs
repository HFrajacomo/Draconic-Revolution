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
		if(args.Length != this.parameters.Length){
			error = this.name + " takes " + this.parameters.Length + (this.parameters.Length == 1 ? " parameter" : " parameters") + ", but got " + args.Length;
			return false;
		}

		return ValidateArguments(args, out error);
	}

	// Checks the values of the arguments. Their count was already checked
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

	// SetTime <HH:MM>
	public string GetSyntax(){
		StringBuilder builder = new StringBuilder(this.name);

		for(int i=0; i < this.parameters.Length; i++)
			builder.Append(" <").Append(this.parameters[i].name).Append('>');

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
			builder.Append("\n  <").Append(this.parameters[i].name).Append(">  ").Append(this.parameters[i].description);

			if(this.parameters[i].options != null)
				builder.Append("\n      Values: ").Append(string.Join(", ", this.parameters[i].options));
		}

		builder.Append("\nFlags:\n  -h  Shows this help");

		return builder.ToString();
	}
}
