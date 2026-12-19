using System;

/*
The damage of the attacker's main weapon, times multiplier (type "WeaponDamage")
	Players: the weapon in the main hand of their equipment (BattleStyleDeterminator.GetMainWeapon). 0 when unarmed
	Other entities have no equipment: 0
*/
[AIDoc("Damage of the attacker's main weapon × multiplier. 0 for monsters and unarmed players")]
[Serializable]
public class DT_WeaponDamage : DamageTerm{
	[AIDoc("Multiplies the weapon's damage")]
	public float multiplier;

	public override float Evaluate(AbstractAI attacker, CreatureSheet sheet){
		BaseWeapon weapon;

		if(attacker == null || attacker.type != EntityType.PLAYER)
			return 0f;

		weapon = BattleStyleDeterminator.GetMainWeapon(attacker.GetChunkLoader(), attacker.entityCode);

		if(weapon == null)
			return 0f;

		return weapon.damage * this.multiplier;
	}
}
