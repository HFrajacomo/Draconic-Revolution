using System.Text;

// Lists every command of the Admin Console with its syntax
public class HelpCommand : ConsoleCommand {
	public HelpCommand() : base("Help", "Lists every command of the console. Type a command followed by -h to see what it does and what its parameters are", false){}

	public override ConsoleCommandResult ExecuteClient(string[] args){
		StringBuilder builder = new StringBuilder("Commands (type a command followed by -h for its details):");
		ConsoleCommand[] commands = ConsoleCommands.GetCommands();

		for(int i=0; i < commands.Length; i++){
			builder.Append("\n  ").Append(commands[i].GetSyntax());

			if(commands[i].runsOnServer)
				builder.Append("  [Server]");
		}

		return ConsoleCommandResult.Ok(builder.ToString());
	}
}
