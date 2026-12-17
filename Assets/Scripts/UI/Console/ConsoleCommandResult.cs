/*
Answer of a command, shown in the Admin Console
	Pending results have no message: the command went to the Server, whose answer (CONSOLERESULT) is shown when it arrives
	Messages can have many lines
*/
public struct ConsoleCommandResult {
	public bool success;
	public string message;

	public ConsoleCommandResult(bool success, string message){
		this.success = success;
		this.message = message;
	}

	public static ConsoleCommandResult Ok(string message){return new ConsoleCommandResult(true, message);}
	public static ConsoleCommandResult Fail(string message){return new ConsoleCommandResult(false, message);}
	public static ConsoleCommandResult Pending(){return new ConsoleCommandResult(true, null);}
	public static ConsoleCommandResult FromServer(bool success, string message){return new ConsoleCommandResult(success, message);}
}
