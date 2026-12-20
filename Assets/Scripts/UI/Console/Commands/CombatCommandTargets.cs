using UnityEngine;

// Finds the entities the combat commands work on (Damage, Kill, Health, Heal, God, Invulnerable). Server side
public static class CombatCommandTargets {
	// MOBs farther than this from the player aren't found
	public static readonly float MOB_RADIUS = 16f;

	// The living MOB nearest to the player, within MOB_RADIUS. Null with an error when there is none
	public static MobAI FindNearestMob(ServerCommandContext context, out string error){
		AbstractAI player = FindPlayer(context, out error);
		MobAI best = null;
		float bestSqr = MOB_RADIUS * MOB_RADIUS;
		float sqr;

		if(player == null)
			return null;

		foreach(MobAI mob in context.server.entityHandler.GetMobs()){
			if(mob.markedForDelete || mob.brainState.dead)
				continue;

			sqr = (mob.position - player.position).sqrMagnitude;

			if(sqr > bestSqr)
				continue;

			best = mob;
			bestSqr = sqr;
		}

		error = best == null ? "No living MOB within " + MOB_RADIUS + " blocks" : null;
		return best;
	}

	// The entity of the player that typed the command
	public static AbstractAI FindPlayer(ServerCommandContext context, out string error){
		AbstractAI player;

		if(!context.server.entityHandler.registry.TryGet(new EntityKey(EntityType.PLAYER, context.accountID), out player) || player.markedForDelete){
			error = "Your player isn't in the world yet";
			return null;
		}

		error = null;
		return player;
	}

	public static string Describe(AbstractAI ai){
		CreatureSheet sheet = ai.GetSheet();

		if(sheet == null)
			return ai.definition.name;

		return ai.definition.name + " " + ai.entityCode + " (health " + sheet.GetHealth() + ", poise " + sheet.GetPoise() + ")";
	}
}
