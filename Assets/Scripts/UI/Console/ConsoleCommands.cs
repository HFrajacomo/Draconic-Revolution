/*
Runs the commands typed in the Admin Console
	No command exists yet, so everything is answered with INVALID_COMMAND. New commands are added in Execute
*/
public static class ConsoleCommands {
	private static readonly string INVALID_COMMAND = "Invalid command";

	public static ConsoleCommandResult Execute(string line){
		return ConsoleCommandResult.Fail(INVALID_COMMAND);
	}
}

// Answer of a command, shown in the Admin Console
public struct ConsoleCommandResult {
	public bool success;
	public string message;

	public ConsoleCommandResult(bool success, string message){
		this.success = success;
		this.message = message;
	}

	public static ConsoleCommandResult Ok(string message){return new ConsoleCommandResult(true, message);}
	public static ConsoleCommandResult Fail(string message){return new ConsoleCommandResult(false, message);}
}
