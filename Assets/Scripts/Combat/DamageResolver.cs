using UnityEngine;

/*
The damage formula, split in stages so each one can be replaced on its own. Damage and healing go through it in order:
	1. Offense (when the attack hits): the sum of the effect's terms over the attacker's sheet, taken at that moment
	2. Dealing modifiers (when the attack hits): the attacker's special effects. Empty hook for now
	3. Mitigation (when the packet is resolved): the target's defense and resistance. A PLACEHOLDER formula, see Mitigate
	4. Receiving modifiers (when the packet is resolved): the target's special effects. Empty hook for now
	5. Apply (CombatSystem): writes the bars. Players and immortal targets stop at their minimum health
	Voxels go through stages 1 and 2 like creatures, then ResolveVoxel instead of 3 and 4
	The formulas aren't designed yet: every stage is one method here, so they can change without touching attacks or the CombatSystem
	See Game Details/Combat.md
*/
public static class DamageResolver{
	// Resistances are percentages, clamped to this (100: immune, -100: double damage)
	private static readonly float MAX_RESISTANCE = 100f;
	// Defense halves damage at this value (amount × DEFENSE_SCALE / (DEFENSE_SCALE + defense))
	private static readonly float DEFENSE_SCALE = 100f;


	// Stage 1: the raw amount of a Damage or Heal effect. Never negative
	public static float Offense(DamageTerm[] terms, AbstractAI attacker){
		CreatureSheet sheet = attacker != null ? attacker.GetSheet() : null;
		float total = 0f;

		for(int i=0; i < terms.Length; i++)
			total += terms[i].Evaluate(attacker, sheet);

		return total > 0f ? total : 0f;
	}

	// Stage 1 for the local player's client (action tooltips): the same sum over their sheet and the weapon in their main hand. Never negative
	public static float EstimateOffense(DamageTerm[] terms, CreatureSheet sheet, BaseWeapon mainWeapon){
		float total = 0f;

		for(int i=0; i < terms.Length; i++)
			total += terms[i].Estimate(sheet, mainWeapon);

		return total > 0f ? total : 0f;
	}

	// Stage 2: modifiers of the attacker (buffs, critical hits). Changes the packet before it's queued. Empty for now
	public static void ApplyDealingModifiers(ref DamagePacket packet, AbstractAI attacker){}

	// Stages 3 and 4, and the rounding: the damage a DAMAGE packet deals to a target. 0 when it was fully resisted
	public static int Resolve(in DamagePacket packet, AbstractAI target, CreatureSheet sheet){
		float amount = Mitigate(in packet, sheet);

		ApplyReceivingModifiers(in packet, target, ref amount);

		if(amount <= 0f)
			return 0;

		// A hit that wasn't fully resisted always deals at least 1
		return Mathf.Max(1, Mathf.RoundToInt(amount));
	}

	/*
	Stage 3. PLACEHOLDER until the damage formulas are designed:
		amount × 100 / (100 + defense) × (1 - resistance / 100) × damageReductionMultiplier
		defense: physical for SLASH, PIERCE and BLUNT, magical for MAGIC, none for TRUE (or FLAG_IGNORE_DEFENSE)
		resistance: the sheet's resistance to the element, clamped to -100..100. NONE has no resistance
	*/
	public static float Mitigate(in DamagePacket packet, CreatureSheet sheet){
		float defense = GetDefense(sheet, packet.attackType);
		float resistance = Mathf.Clamp(GetResistance(sheet, packet.element), -MAX_RESISTANCE, MAX_RESISTANCE);
		float amount = packet.amount;

		if((packet.flags & DamagePacket.FLAG_IGNORE_DEFENSE) != 0)
			defense = 0f;

		amount *= DEFENSE_SCALE / (DEFENSE_SCALE + Mathf.Max(0f, defense));
		amount *= 1f - resistance / MAX_RESISTANCE;
		amount *= sheet.GetDamageReductionMultiplier();

		return amount;
	}

	// Stage 4: modifiers of the target (shields, curses). Changes the amount after mitigation. Empty for now
	public static void ApplyReceivingModifiers(in DamagePacket packet, AbstractAI target, ref float amount){}

	/*
	PLACEHOLDER, like Mitigate: the damage a VOXEL packet deals to a voxel. Rounded up, so a hit that wasn't fully resisted deals at least 1
		amount × (VOXEL_BREAK ? 1 : voxelNonBreakMultiplier) × (missingLevel ? voxelMissingLevelMultiplier : 1) × 100 / (100 + defense) × (1 - resistance / 100)
		missingLevel: the attacker is a player without the skill level the voxel needs (Server.IsMissingNode)
		defense and resistance come from the voxel's JSON (VoxelDefense). Air, liquids and indestructible voxels take nothing
	*/
	public static int ResolveVoxel(in DamagePacket packet, ushort block, bool missingLevel){
		VoxelDefense defense;
		float amount = packet.amount;
		float resistance;
		float armor;

		if(block == 0 || amount <= 0f || VoxelLoader.CheckLiquid(block) || VoxelLoader.IsIndestructible(block))
			return 0;

		defense = VoxelLoader.GetDefense(block);
		armor = (packet.flags & DamagePacket.FLAG_IGNORE_DEFENSE) != 0 ? 0f : defense.GetDefense(packet.attackType);
		resistance = Mathf.Clamp(defense.GetResistance(packet.element), -MAX_RESISTANCE, MAX_RESISTANCE);

		if(packet.element != Element.VOXEL_BREAK)
			amount *= AttackLoader.GetConfig().voxelNonBreakMultiplier;
		if(missingLevel)
			amount *= AttackLoader.GetConfig().voxelMissingLevelMultiplier;

		amount *= DEFENSE_SCALE / (DEFENSE_SCALE + Mathf.Max(0f, armor));
		amount *= 1f - resistance / MAX_RESISTANCE;

		if(amount <= 0f)
			return 0;

		// The small offset keeps float noise (10.0000001) from rounding up to the next point
		return Mathf.Max(1, Mathf.CeilToInt(amount - 0.0001f));
	}

	// The amount a HEAL packet heals
	public static int ResolveHeal(in DamagePacket packet){
		if(packet.amount <= 0f)
			return 0;

		return Mathf.Max(1, Mathf.RoundToInt(packet.amount));
	}

	public static float GetDefense(CreatureSheet sheet, AttackType type){
		switch(type){
			case AttackType.SLASH:
			case AttackType.PIERCE:
			case AttackType.BLUNT:
				return sheet.GetPhysicalDefense();
			case AttackType.MAGIC:
				return sheet.GetMagicalDefense();
			default:
				return 0f;
		}
	}

	public static float GetResistance(CreatureSheet sheet, Element element){
		switch(element){
			case Element.FIRE:
				return sheet.GetFireResistance().GetFinal();
			case Element.COLD:
				return sheet.GetColdResistance().GetFinal();
			case Element.LIGHTNING:
				return sheet.GetLightningResistance().GetFinal();
			case Element.POISON:
				return sheet.GetPoisonResistance().GetFinal();
			case Element.CURSE:
				return sheet.GetCurseResistance().GetFinal();
			// NONE, and VOXEL_BREAK (creatures don't resist tools: only voxels do, see ResolveVoxel)
			default:
				return 0f;
		}
	}
}
