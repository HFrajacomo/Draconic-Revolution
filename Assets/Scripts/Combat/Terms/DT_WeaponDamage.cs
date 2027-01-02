using System;

/*
The damage of the attacker's main weapon, times multiplier (type "WeaponDamage")
	Players: the weapon in the main hand of their equipment (BattleStyleDeterminator.GetMainWeaponSlot). 0 when unarmed, or when the weapon is broken
	Other entities have no equipment: 0
*/
[AIDoc("Damage of the attacker's main weapon × multiplier. 0 for monsters, unarmed players and broken weapons")]
[Serializable]
public class DT_WeaponDamage : DamageTerm{
	[AIDoc("Multiplies the weapon's damage")]
	public float multiplier;

	public override float Evaluate(AbstractAI attacker, CreatureSheet sheet){
		BaseWeaponPlayerInventorySlot slot;

		if(attacker == null || attacker.type != EntityType.PLAYER)
			return 0f;

		slot = BattleStyleDeterminator.GetMainWeaponSlot(attacker.GetChunkLoader(), attacker.entityCode);

		if(slot == null || slot.IsBroken())
			return 0f;

		return slot.GetWeapon().damage * this.multiplier;
	}

	public override float Estimate(CreatureSheet sheet, BaseWeapon mainWeapon){
		if(mainWeapon == null || mainWeapon.IsBroken())
			return 0f;

		return mainWeapon.damage * this.multiplier;
	}
}
