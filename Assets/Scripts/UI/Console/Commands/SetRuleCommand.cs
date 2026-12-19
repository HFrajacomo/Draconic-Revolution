/*
SetRule <rule> <value>: changes a rule of the world and saves it in its rules.cfg (see WorldRules)
	Takes effect at once and survives restarts. Rules lists every rule and its value
*/
public class SetRuleCommand : ConsoleCommand {
	public SetRuleCommand() : base("SetRule",
		"Changes a rule of this world and saves it",
		true,
		new ConsoleParameter("rule", "Rule to change (Rules lists them)", WorldRules.NAMES),
		new ConsoleParameter("value", "New value of the rule")){}

	protected override bool ValidateArguments(string[] args, out string error){
		if(WorldRules.FindName(args[0]) == null){
			error = "\"" + args[0] + "\" is not a rule. Rules: " + string.Join(", ", WorldRules.NAMES);
			return false;
		}

		error = null;
		return true;
	}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		WorldRules rules = context.cl.worldRules;
		string name = WorldRules.FindName(args[0]);
		string error;

		if(rules == null)
			return ConsoleCommandResult.Fail("The world's rules aren't loaded yet");
		if(!rules.TrySet(name, args[1], out error))
			return ConsoleCommandResult.Fail(error);

		rules.Save();
		return ConsoleCommandResult.Ok(name + " is now " + rules.Get(name));
	}
}
