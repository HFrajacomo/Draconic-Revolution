using System;

/*
One part of the amount of a Damage or Heal effect (its "terms", which are summed). Picked by "type" (see AITypeRegistry.DAMAGE_TERMS)
	Evaluated when the attack hits, over the attacker's CreatureSheet (null when the attacker has none, like console damage)
	New formula pieces are a new DamageTerm class plus its Add<T> in the registry
*/
[Serializable]
public abstract class DamageTerm{
	public string type;

	public virtual void PostDeserialize(string context){}

	public abstract float Evaluate(AbstractAI attacker, CreatureSheet sheet);
}
