using System;

/*
Changes the kind of damage an attack deals when one kind of entity uses it (an element of "attackOverrides" of an EntityDefinition)
	So one attack file (like BASE_DamageOnTouch) serves monsters that hit with different damage types and elements
	At load, the entity gets its own variant of the attack (AttackDefinition.CreateVariant): a copy whose Damage effects use these values.
	Its Attack actions and TargetInRange triggers use the variant (EntityDefinition.GetAttack). It keeps the attack's code, so cooldowns,
	PLAYERATTACK and client visuals are the same, and projectiles carry it to where they land, even after their thrower died
	Applies to every Damage effect of the attack. A value left out (or empty) keeps the attack's own
*/
[AIDoc("Changes the damage type and element of an attack when this entity uses it, without touching the attack file. Applies to every Damage effect of the attack")]
[Serializable]
public class AttackOverride{
	[AIDoc("Attack of Resources/Combat/Attacks this entity uses (Attack actions, TargetInRange attackReady)"), AIRef("ATTACK")]
	public string attack;
	[AIDoc("Replaces the attackType of its Damage effects: SLASH, PIERCE and BLUNT use physical defense, MAGIC magical defense, TRUE none. Left out: the attack's own"), AIEnum(typeof(AttackType)), AIOptional]
	public string attackType;
	[AIDoc("Replaces the element of its Damage effects: decides the resistance that reduces them. NONE is never resisted. Left out: the attack's own"), AIEnum(typeof(Element)), AIOptional]
	public string element;

	[NonSerialized] public bool hasAttackType;
	[NonSerialized] public bool hasElement;
	[NonSerialized] public AttackType parsedType;
	[NonSerialized] public Element parsedElement;
	// The entity's variant of the attack, made in PostDeserialize
	[NonSerialized] public AttackDefinition variant;
	// Whether an action or trigger of the entity asked for it (EntityDefinition.GetAttack). An unused override is a mistake
	[NonSerialized] public bool used;


	public void PostDeserialize(EntityDefinition entity, int index){
		string context = $"Entity {entity.name}.attackOverrides[{index}]";
		AttackDefinition baseAttack;

		if(string.IsNullOrEmpty(this.attack))
			throw new DeserializationErrorException($"[AttackOverride] {context} has no attack");

		this.hasAttackType = !string.IsNullOrEmpty(this.attackType);
		this.hasElement = !string.IsNullOrEmpty(this.element);

		if(this.hasAttackType && (!Enum.TryParse(this.attackType, out this.parsedType) || !Enum.IsDefined(typeof(AttackType), this.parsedType)))
			throw new DeserializationErrorException($"[AttackOverride] {context}: attackType {this.attackType} isn't SLASH, PIERCE, BLUNT, MAGIC or TRUE");
		if(this.hasElement && (!Enum.TryParse(this.element, out this.parsedElement) || !Enum.IsDefined(typeof(Element), this.parsedElement)))
			throw new DeserializationErrorException($"[AttackOverride] {context}: element {this.element} isn't NONE, FIRE, COLD, LIGHTNING, POISON, CURSE or VOXEL_BREAK");
		if(!this.hasAttackType && !this.hasElement)
			throw new DeserializationErrorException($"[AttackOverride] {context} ({this.attack}) changes nothing: give it an attackType, an element or both");

		baseAttack = AttackLoader.Find(this.attack, context);
		this.variant = baseAttack.CreateVariant(this, context);
		this.used = false;
	}
}
