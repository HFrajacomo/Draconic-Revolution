using System;

/*
One part of the amount of a Damage or Heal effect (its "terms", which are summed). Picked by "type" (see AITypeRegistry.DAMAGE_TERMS)
	Evaluated when the attack hits, over the attacker's CreatureSheet (null when the attacker has none, like console damage)
	Estimate is the same formula for the local player's client, which has no AbstractAI of its own: action tooltips show it
	New formula pieces are a new DamageTerm class plus its Add<T> in the registry, and must give both
*/
[Serializable]
public abstract class DamageTerm{
	public string type;

	public virtual void PostDeserialize(string context){}

	public abstract float Evaluate(AbstractAI attacker, CreatureSheet sheet);

	// The same amount for the local player (client): their sheet (null before it's received) and the weapon in their main hand (null when unarmed)
	public abstract float Estimate(CreatureSheet sheet, BaseWeapon mainWeapon);
}
