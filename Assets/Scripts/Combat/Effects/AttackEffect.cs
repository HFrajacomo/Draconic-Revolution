using System;

/*
What an attack does to each target it hits. Picked by "type" from an AttackDefinition's "effects" (see AITypeRegistry.ATTACK_EFFECTS)
	Build runs at the moment of the hit and makes one DamagePacket, which the CombatSystem resolves at the end of the entity tick
	BuildVoxel does the same for a voxel the attack hit (only Damage reaches voxels)
	Snapshot: the amount the effect would deal, taken when a projectile is launched, so it still lands with the thrower's stats
	after the thrower changed or died. Hits carry these amounts by effect index (AttackHit.snapshot, VoxelHit.snapshot)
	Effects that hold polymorphic children (the terms of Damage and Heal) read them in Parse
*/
[Serializable]
public abstract class AttackEffect{
	public string type;

	// Position in its attack's effects (set by AttackDefinition.PostDeserialize): its entry in snapshots
	[NonSerialized] public int index;

	// Reads the polymorphic parts of the effect's JSON (comments already removed)
	public virtual void Parse(string json, string context){}

	public virtual void PostDeserialize(AttackDefinition attack, string context){}

	// Makes the packet of one hit. False when the effect does nothing to this target
	public abstract bool Build(in AttackHit hit, out DamagePacket packet);

	// Makes the packet of a voxel hit. False when the effect does nothing to voxels
	public virtual bool BuildVoxel(in VoxelHit hit, out DamagePacket packet){
		packet = default(DamagePacket);
		return false;
	}

	// The amount the effect deals, taken from the attacker now (0 for effects that have no amount)
	public virtual float Snapshot(AbstractAI attacker){return 0f;}
	// This effect as used by an entity with an AttackOverride (AttackDefinition.CreateVariant). Effects the override doesn't change return themselves
	public virtual AttackEffect CreateVariant(AttackOverride attackOverride){return this;}
	// Damage this effect deals before the target's defenses, for the local player (client, action tooltips). 0 for effects that don't damage
	public virtual float EstimateDamage(CreatureSheet sheet, BaseWeapon mainWeapon){return 0f;}

	// The amount of a hit: its snapshot when it has one, otherwise from the attacker's sheet now
	protected float GetAmount(float[] snapshot, DamageTerm[] terms, AbstractAI attacker){
		if(snapshot != null && this.index < snapshot.Length)
			return snapshot[this.index];

		return DamageResolver.Offense(terms, attacker);
	}
}
