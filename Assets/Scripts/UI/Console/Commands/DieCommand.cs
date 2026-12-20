/*
Die: kills the player who typed it at once, whatever its health
	It dies like a player killed in a fight: its inventory drops, the death screen shows and it respawns at the world spawn
	(see PlayerAI.Die). Fails while God is on, since God makes the player unhittable
*/
public class DieCommand : ConsoleCommand {
	public DieCommand() : base("Die",
		"Kills your own player",
		true){}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		string error;
		AbstractAI player = CombatCommandTargets.FindPlayer(context, out error);

		if(player == null)
			return ConsoleCommandResult.Fail(error);
		if(player.brainState.dead)
			return ConsoleCommandResult.Fail("You're already dead");

		if(!context.server.entityHandler.combat.KillNow(player))
			return ConsoleCommandResult.Fail("You can't die while God is on");

		return ConsoleCommandResult.Ok("You died");
	}
}
