using System;

/*
What an attack does to each target it hits. Picked by "type" from an AttackDefinition's "effects" (see AITypeRegistry.ATTACK_EFFECTS)
	Build runs at the moment of the hit and makes one DamagePacket, which the CombatSystem resolves at the end of the entity tick
	Effects that hold polymorphic children (the terms of Damage and Heal) read them in Parse
*/
[Serializable]
public abstract class AttackEffect{
	public string type;

	// Reads the polymorphic parts of the effect's JSON (comments already removed)
	public virtual void Parse(string json, string context){}

	public virtual void PostDeserialize(AttackDefinition attack, string context){}

	// Makes the packet of one hit. False when the effect does nothing to this target
	public abstract bool Build(in AttackHit hit, out DamagePacket packet);
}
