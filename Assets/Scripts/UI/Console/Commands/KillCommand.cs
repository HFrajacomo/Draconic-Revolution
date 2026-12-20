/*
Kill: kills the nearest MOB (within CombatCommandTargets.MOB_RADIUS) at once, whatever its health and isImmortal
	It dies like any MOB: it falls, lies and sinks into the ground (see CombatSystem.KillNow and AbstractAI.TickDeath)
*/
public class KillCommand : ConsoleCommand {
	public KillCommand() : base("Kill",
		"Kills the nearest MOB",
		true){}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		string error;
		MobAI mob = CombatCommandTargets.FindNearestMob(context, out error);
		string name;

		if(mob == null)
			return ConsoleCommandResult.Fail(error);

		name = mob.definition.name + " " + mob.entityCode;

		if(!context.server.entityHandler.combat.KillNow(mob))
			return ConsoleCommandResult.Fail(name + " can't be killed (invulnerable)");

		return ConsoleCommandResult.Ok("Killed " + name);
	}
}
