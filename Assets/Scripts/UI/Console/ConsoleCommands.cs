using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/*
Registers and runs the commands of the Admin Console (see ConsoleCommand and Game Details/Admin_Console.md)
	Command names and option values are case-insensitive. Any command followed by -h prints its help instead of running

	Client commands run at once. Server commands are validated, sent to the Server (CONSOLECOMMAND) and answered with CONSOLERESULT.
	The Server parses, validates and checks the permission of the player again (ExecuteOnServer): it never trusts the client
*/
public static class ConsoleCommands {
	private static readonly string HELP_FLAG = "-h";
	private static readonly string HELP_FLAG_DESCRIPTION = "Shows what the command does";
	private static readonly char[] SEPARATORS = new char[]{' ', '\t'};

	private static readonly ConsoleCommand[] COMMANDS = new ConsoleCommand[]{
		new HelpCommand(),
		new SetTimeCommand(),
		new SetWeatherCommand(),
		new SpawnCommand(),
		new DespawnCommand(),
		new EntitiesCommand(),
		new SpawnInfoCommand(),
		new DamageCommand(),
		new KillCommand(),
		new DieCommand(),
		new HealthCommand(),
		new HealCommand(),
		new GodCommand(),
		new InvulnerableCommand(),
		new SeeHitAreaCommand(),
		new SeeHitboxesCommand(),
		new SeeTrailPointsCommand(),
		new ChunkCullingCommand(),
		new SetRuleCommand(),
		new RulesCommand()
	};

	// Suggestion box colors (rich text)
	private static readonly string NAME_COLOR = "#FFFFFF";
	private static readonly string PARAMETER_COLOR = "#9A9A9A";
	private static readonly string HIGHLIGHT_COLOR = "#FFD24D";
	private static readonly string DESCRIPTION_COLOR = "#7A7A7A";

	// Connection to the world, set by the ChunkLoader while the player is in one
	private static Client client;

	public static void SetClient(Client newClient){ConsoleCommands.client = newClient;}

	public static ConsoleCommand[] GetCommands(){return COMMANDS;}

	public static ConsoleCommand Find(string name){
		for(int i=0; i < COMMANDS.Length; i++){
			if(string.Equals(COMMANDS[i].name, name, StringComparison.OrdinalIgnoreCase))
				return COMMANDS[i];
		}

		return null;
	}

	/*
	=========================================================================
	Running
	*/

	// Runs a line typed in the client's console. Server commands return Pending: their answer comes later (see ShowResult)
	public static ConsoleCommandResult Execute(string line){
		string[] args;
		string error;
		ConsoleCommand command = Parse(line, out args);

		if(command == null)
			return ConsoleCommandResult.Fail("Invalid command. Type Help to list the commands");

		if(HasHelpFlag(args))
			return ConsoleCommandResult.Ok(command.GetHelp());

		if(!command.Validate(args, out error))
			return ConsoleCommandResult.Fail(error + "\nUsage: " + command.GetSyntax() + "   (" + command.name + " -h for help)");

		if(!command.runsOnServer)
			return command.ExecuteClient(args);

		if(ConsoleCommands.client == null)
			return ConsoleCommandResult.Fail("Not connected to a world");

		NetMessage message = new NetMessage(NetCode.CONSOLECOMMAND);
		message.SendConsoleCommand(line);
		ConsoleCommands.client.Send(message);

		return ConsoleCommandResult.Pending();
	}

	// Runs a Server command sent by a player. Everything is checked again, since the client can't be trusted
	public static ConsoleCommandResult ExecuteOnServer(string line, ServerCommandContext context){
		string[] args;
		string error;
		ConsoleCommand command = Parse(line, out args);

		if(command == null || !command.runsOnServer)
			return ConsoleCommandResult.Fail("Invalid command");

		if(!context.server.IsAdmin(context.accountID))
			return ConsoleCommandResult.Fail("Permission denied: this server doesn't list you as an admin");

		if(HasHelpFlag(args))
			return ConsoleCommandResult.Ok(command.GetHelp());

		if(!command.Validate(args, out error))
			return ConsoleCommandResult.Fail(error);

		Debug.Log("[Console] " + context.accountID + " ran: " + line);

		try{
			return command.ExecuteServer(args, context);
		}
		catch(Exception e){
			Debug.LogException(e);
			return ConsoleCommandResult.Fail(command.name + " failed: " + e.Message);
		}
	}

	// Shows the answer of a command in the console. Pending results have nothing to show yet
	public static void ShowResult(ConsoleCommandResult result){
		if(string.IsNullOrEmpty(result.message))
			return;

		ConsoleLog.AddConsole(result.success ? ConsoleEntryType.COMMAND_OUTPUT : ConsoleEntryType.COMMAND_ERROR, result.message);
	}

	public static string[] Tokenize(string line){
		if(line == null)
			return new string[0];

		return line.Split(SEPARATORS, StringSplitOptions.RemoveEmptyEntries);
	}

	// The command of a line and its arguments. Null if the line is empty or the command doesn't exist
	private static ConsoleCommand Parse(string line, out string[] args){
		string[] tokens = Tokenize(line);

		args = new string[0];

		if(tokens.Length == 0)
			return null;

		args = new string[tokens.Length - 1];
		Array.Copy(tokens, 1, args, 0, args.Length);

		return Find(tokens[0]);
	}

	private static bool HasHelpFlag(string[] args){
		for(int i=0; i < args.Length; i++){
			if(args[i] == HELP_FLAG)
				return true;
		}

		return false;
	}

	/*
	=========================================================================
	Suggestions
	*/

	/*
	Suggestions for a line being typed:
		- First word: every command whose name starts with it, with its syntax and description
		- After it: the syntax of the command with the parameter being typed highlighted, then that parameter's values (and -h) that start with the typed word
	*/
	public static void GetSuggestions(string line, List<ConsoleSuggestion> output){
		output.Clear();

		string[] tokens = Tokenize(line);

		if(tokens.Length == 0)
			return;

		bool endsWithSpace = char.IsWhiteSpace(line[line.Length-1]);
		int wordIndex = endsWithSpace ? tokens.Length : tokens.Length - 1;
		string partial = endsWithSpace ? "" : tokens[tokens.Length-1];

		if(wordIndex == 0){
			for(int i=0; i < COMMANDS.Length; i++){
				if(COMMANDS[i].name.StartsWith(partial, StringComparison.OrdinalIgnoreCase))
					output.Add(new ConsoleSuggestion(FormatCommand(COMMANDS[i], -1, true), COMMANDS[i].name));
			}

			return;
		}

		ConsoleCommand command = Find(tokens[0]);

		if(command == null)
			return;

		int parameterIndex = wordIndex - 1;
		output.Add(new ConsoleSuggestion(FormatCommand(command, parameterIndex, false), null));

		string[] options = parameterIndex < command.parameters.Length ? command.parameters[parameterIndex].GetOptions() : null;

		if(options != null){
			for(int i=0; i < options.Length; i++){
				if(options[i].StartsWith(partial, StringComparison.OrdinalIgnoreCase))
					output.Add(new ConsoleSuggestion(options[i], options[i]));
			}
		}

		if(parameterIndex == 0 && HELP_FLAG.StartsWith(partial, StringComparison.OrdinalIgnoreCase))
			output.Add(new ConsoleSuggestion(HELP_FLAG + Colorize("  " + HELP_FLAG_DESCRIPTION, DESCRIPTION_COLOR), HELP_FLAG));
	}

	// The line with the word being typed replaced by a suggestion, followed by a space for the next word
	public static string Complete(string line, ConsoleSuggestion suggestion){
		int start = line.Length;

		while(start > 0 && !char.IsWhiteSpace(line[start-1]))
			start--;

		return line.Substring(0, start) + suggestion.completion + " ";
	}

	// Name and parameters, with one parameter highlighted, then the command's description or the highlighted parameter's
	private static string FormatCommand(ConsoleCommand command, int highlight, bool withDescription){
		StringBuilder builder = new StringBuilder();

		builder.Append("<b>").Append(Colorize(command.name, NAME_COLOR)).Append("</b>");

		for(int i=0; i < command.parameters.Length; i++){
			string parameter = " <noparse>" + command.parameters[i].GetDisplayName() + "</noparse>";
			builder.Append(Colorize(parameter, i == highlight ? HIGHLIGHT_COLOR : PARAMETER_COLOR));
		}

		if(withDescription)
			builder.Append(Colorize("  " + command.description, DESCRIPTION_COLOR));
		else if(highlight >= 0 && highlight < command.parameters.Length)
			builder.Append(Colorize("  " + command.parameters[highlight].description, DESCRIPTION_COLOR));

		return builder.ToString();
	}

	private static string Colorize(string text, string color){
		return "<color=" + color + ">" + text + "</color>";
	}
}
