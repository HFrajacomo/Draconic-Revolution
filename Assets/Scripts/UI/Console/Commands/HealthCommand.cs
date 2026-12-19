// Health: prints your health and poise as the Server has them, and whether God is on
public class HealthCommand : ConsoleCommand {
	public HealthCommand() : base("Health",
		"Shows your health and poise as the Server has them",
		true){}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		string error;
		AbstractAI player = CombatCommandTargets.FindPlayer(context, out error);
		CreatureSheet sheet;

		if(player == null)
			return ConsoleCommandResult.Fail(error);

		sheet = player.GetSheet();

		if(sheet == null)
			return ConsoleCommandResult.Fail("Your character sheet isn't loaded");

		return ConsoleCommandResult.Ok("Health " + sheet.GetHealth() + ", poise " + sheet.GetPoise() + (player.invulnerable ? " (God)" : ""));
	}
}
