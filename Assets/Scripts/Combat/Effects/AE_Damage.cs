using System;
using System.Collections.Generic;

/*
Damages the target (type "Damage")
	The amount is the sum of the terms over the attacker's sheet (DamageResolver.Offense). The target's defense against attackType
	and its resistance to element reduce it when the packet is resolved (DamageResolver.Mitigate). poise is taken from the target's poise
	It's the only effect that reaches voxels (BuildVoxel): the voxel's defense and resistance reduce it (DamageResolver.ResolveVoxel)
*/
[AIDoc("Damages the target: the sum of the terms, reduced by its defense against attackType and its resistance to element")]
[Serializable]
public class AE_Damage : AttackEffect{
	[AIDoc("Decides the defense that reduces it: SLASH, PIERCE and BLUNT use physical defense, MAGIC magical defense, TRUE none"), AIEnum(typeof(AttackType))]
	public string attackType;
	[AIDoc("Decides the resistance that reduces it. NONE is never resisted. VOXEL_BREAK (tools like pickaxes) isn't resisted by creatures, only by voxels"), AIEnum(typeof(Element))]
	public string element;
	[AIDoc("Poise taken from the target. At 0 poise a monster is staggered"), AIOptional]
	public float poise;

	[AIDoc("Parts of the amount, summed"), AIChild("damageTerm")]
	[NonSerialized] public DamageTerm[] terms;
	[NonSerialized] private AttackType parsedType;
	[NonSerialized] private Element parsedElement;


	public override void Parse(string json, string context){
		this.terms = ParseTerms(json, context);
	}

	public override void PostDeserialize(AttackDefinition attack, string context){
		if(!Enum.TryParse(this.attackType, out this.parsedType) || !Enum.IsDefined(typeof(AttackType), this.parsedType))
			throw new DeserializationErrorException($"[AE_Damage] {context}: attackType {this.attackType} isn't SLASH, PIERCE, BLUNT, MAGIC or TRUE");
		if(string.IsNullOrEmpty(this.element))
			this.parsedElement = Element.NONE;
		else if(!Enum.TryParse(this.element, out this.parsedElement) || !Enum.IsDefined(typeof(Element), this.parsedElement))
			throw new DeserializationErrorException($"[AE_Damage] {context}: element {this.element} isn't NONE, FIRE, COLD, LIGHTNING, POISON, CURSE or VOXEL_BREAK");
		if(this.terms.Length == 0)
			throw new DeserializationErrorException($"[AE_Damage] {context} has no terms: its amount would always be 0");
		if(this.poise < 0f)
			throw new DeserializationErrorException($"[AE_Damage] {context}: poise can't be negative");

		for(int i=0; i < this.terms.Length; i++)
			this.terms[i].PostDeserialize($"{context}.terms[{i}]");
	}

	public override bool Build(in AttackHit hit, out DamagePacket packet){
		packet = new DamagePacket(DamagePacketKind.DAMAGE, hit.attacker, hit.target, hit.GetAttackCode(), hit.hitPoint);
		packet.attackType = this.parsedType;
		packet.element = this.parsedElement;
		packet.amount = GetAmount(hit.snapshot, this.terms, hit.attacker);
		packet.poise = this.poise;

		if(hit.attacker != null)
			DamageResolver.ApplyDealingModifiers(ref packet, hit.attacker);
		return true;
	}

	public override bool BuildVoxel(in VoxelHit hit, out DamagePacket packet){
		packet = new DamagePacket(in hit);
		packet.attackType = this.parsedType;
		packet.element = this.parsedElement;
		packet.amount = GetAmount(hit.snapshot, this.terms, hit.attacker);

		if(hit.attacker != null)
			DamageResolver.ApplyDealingModifiers(ref packet, hit.attacker);
		return packet.amount > 0f;
	}

	public override float Snapshot(AbstractAI attacker){
		return DamageResolver.Offense(this.terms, attacker);
	}

	// A copy with the override's attackType and element (each one only when given). The terms are shared: they hold no state
	public override AttackEffect CreateVariant(AttackOverride attackOverride){
		AE_Damage variant = (AE_Damage)MemberwiseClone();

		if(attackOverride.hasAttackType){
			variant.attackType = attackOverride.attackType;
			variant.parsedType = attackOverride.parsedType;
		}
		if(attackOverride.hasElement){
			variant.element = attackOverride.element;
			variant.parsedElement = attackOverride.parsedElement;
		}

		return variant;
	}

	public override float EstimateDamage(CreatureSheet sheet, BaseWeapon mainWeapon){
		return DamageResolver.EstimateOffense(this.terms, sheet, mainWeapon);
	}

	// The terms of a Damage or Heal effect
	public static DamageTerm[] ParseTerms(string json, string context){
		List<string> elements = PolymorphicJson.SplitArray(PolymorphicJson.GetValue(json, "terms"));
		DamageTerm[] result = new DamageTerm[elements.Count];

		for(int i=0; i < elements.Count; i++)
			result[i] = AITypeRegistry.CreateDamageTerm(elements[i], $"{context}.terms[{i}]");

		return result;
	}
}
