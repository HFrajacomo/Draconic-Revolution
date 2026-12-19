/*
Invulnerable: turns the invulnerable flag of the nearest MOB (within CombatCommandTargets.MOB_RADIUS) on or off
	While on, nothing can damage it, the Kill command included. The flag isn't saved
*/
public class InvulnerableCommand : ConsoleCommand {
	public InvulnerableCommand() : base("Invulnerable",
		"Turns the invulnerability of the nearest MOB on or off",
		true){}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		string error;
		MobAI mob = CombatCommandTargets.FindNearestMob(context, out error);

		if(mob == null)
			return ConsoleCommandResult.Fail(error);

		mob.invulnerable = !mob.invulnerable;
		return ConsoleCommandResult.Ok(mob.definition.name + " " + mob.entityCode + " is " + (mob.invulnerable ? "invulnerable" : "vulnerable again"));
	}
}
