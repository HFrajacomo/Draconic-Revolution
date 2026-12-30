/*
Decides who an attack can hit, and how entities regard each other. Used by every hit (AttackDelivery) and by perceptions (EF_Relation)
	It asks three questions, in order:
	1. Can the target be hit at all right now? (IsHittable) Only looks at the target:
		no CreatureSheet (dropped items, projectiles): never. Dead (BrainState.dead): never
		invulnerable (its definition, or the runtime flag of spawn protection, the God command, cutscenes): never
		Heals only need the target to be alive (IsAlive), so an invulnerable one can still be healed (CombatSystem.ResolvePacket)
		stats.isImmortal is hittable: it takes damage, knockback and poise, but its health stops at 1 (DamageResolver.Apply)
	2. What is the attacker's relation to the target? (GetRelation) The first layer that answers wins:
		self → personal relations → player groups → reputation → faction table → world rules
		Only self and the faction table answer today. The other layers are empty slots, called in order, so adding one later
		doesn't change attacks or brains (see Game Details/Combat.md)
	3. Does the attack hit that relation? (AttackDefinition.relationMask, and hitSelf for SELF)
*/
public static class TargetResolver{
	// Question 1
	public static bool IsHittable(AbstractAI target){
		if(!IsAlive(target))
			return false;
		if(target.invulnerable || target.definition.invulnerable)
			return false;

		return true;
	}

	// It's in the world, has health and isn't dead. Invulnerable targets count
	public static bool IsAlive(AbstractAI target){
		if(target == null || target.markedForDelete)
			return false;
		if(target.GetSheet() == null)
			return false;
		if(target.brainState.dead)
			return false;

		return true;
	}

	/*
	Question 2 for a hit whose attacker may be gone (a projectile whose thrower died): the faction it was thrown by decides.
	A living attacker goes through every layer, like GetRelation. No attacker and no faction (-1): hostile to everything
	*/
	public static FactionRelation GetRelation(AbstractAI attacker, int attackerFaction, AbstractAI target){
		if(attacker != null)
			return GetRelation(attacker, target);
		if(attackerFaction < 0)
			return FactionRelation.HOSTILE;

		return FactionTable.Get(attackerFaction, target.definition.factionIndex);
	}

	// Question 2. attacker null (console commands, the world) is hostile to everything
	public static FactionRelation GetRelation(AbstractAI attacker, AbstractAI target){
		FactionRelation relation;

		if(attacker == null)
			return FactionRelation.HOSTILE;
		if(attacker == target)
			return FactionRelation.SELF;

		if(TryPersonalRelation(attacker, target, out relation))
			return relation;
		if(TryGroupRelation(attacker, target, out relation))
			return relation;
		if(TryReputation(attacker, target, out relation))
			return relation;

		relation = FactionTable.Get(attacker.definition.factionIndex, target.definition.factionIndex);

		return ApplyWorldRules(attacker, target, relation);
	}

	// All three questions, plus the attack's target types
	public static bool CanHit(AttackDefinition attack, AbstractAI attacker, AbstractAI target){
		return CanHit(attack, attacker, attacker != null ? attacker.definition.factionIndex : -1, target);
	}

	// The same, for an attacker that may be gone (null) but whose faction is known
	public static bool CanHit(AttackDefinition attack, AbstractAI attacker, int attackerFaction, AbstractAI target){
		FactionRelation relation;

		if(!attack.HitsType(target.type))
			return false;
		if(!IsHittable(target))
			return false;

		relation = GetRelation(attacker, attackerFaction, target);

		if(relation == FactionRelation.SELF)
			return attack.hitSelf;

		return attack.HitsRelation(relation);
	}

	// Layers that are empty slots for now ------------------

	/*
	Timed relations between two entities, set by what happens between them: hitting a NEUTRAL villager makes it HOSTILE to the
	attacker only, for a while. Not implemented yet
	*/
	private static bool TryPersonalRelation(AbstractAI attacker, AbstractAI target, out FactionRelation relation){
		relation = FactionRelation.NEUTRAL;
		return false;
	}

	// Player groups: members of a party are ALLY, players in a duel are HOSTILE while it lasts. Not implemented yet
	private static bool TryGroupRelation(AbstractAI attacker, AbstractAI target, out FactionRelation relation){
		relation = FactionRelation.NEUTRAL;
		return false;
	}

	// A player's standing with a faction moves the relation (low standing with a city makes its guards HOSTILE). Not implemented yet
	private static bool TryReputation(AbstractAI attacker, AbstractAI target, out FactionRelation relation){
		relation = FactionRelation.NEUTRAL;
		return false;
	}

	/*
	Rules of the world or server that clamp relations, like a PvP setting that makes players never HOSTILE to each other,
	or safe zones. Not implemented yet: PLAYERS→PLAYERS is ALLY in FACTIONS.json, so there's no PvP
	*/
	private static FactionRelation ApplyWorldRules(AbstractAI attacker, AbstractAI target, FactionRelation relation){
		return relation;
	}
}
