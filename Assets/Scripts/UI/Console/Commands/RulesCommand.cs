using System.Text;

// Rules: lists every rule of the world, its value and what it does (see WorldRules, SetRule)
public class RulesCommand : ConsoleCommand {
	public RulesCommand() : base("Rules",
		"Lists the rules of this world and their values",
		true){}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		WorldRules rules = context.cl.worldRules;
		StringBuilder builder = new StringBuilder();

		if(rules == null)
			return ConsoleCommandResult.Fail("The world's rules aren't loaded yet");

		for(int i=0; i < WorldRules.NAMES.Length; i++){
			if(i > 0)
				builder.Append('\n');

			builder.Append(WorldRules.NAMES[i]).Append(" = ").Append(rules.Get(WorldRules.NAMES[i]));
			builder.Append("  (").Append(WorldRules.GetDescription(WorldRules.NAMES[i])).Append(')');
		}

		return ConsoleCommandResult.Ok(builder.ToString());
	}
}
