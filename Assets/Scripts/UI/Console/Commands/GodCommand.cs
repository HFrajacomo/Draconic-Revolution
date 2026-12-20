/*
God: turns your invulnerable flag on or off. While on, nothing can damage you (TargetResolver.IsHittable)
	Monsters still chase you. The flag lasts until you leave the world
*/
public class GodCommand : ConsoleCommand {
	public GodCommand() : base("God",
		"Turns your invulnerability on or off",
		true){}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		string error;
		AbstractAI player = CombatCommandTargets.FindPlayer(context, out error);

		if(player == null)
			return ConsoleCommandResult.Fail(error);

		player.invulnerable = !player.invulnerable;
		return ConsoleCommandResult.Ok("God " + (player.invulnerable ? "on" : "off"));
	}
}
