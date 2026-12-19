using UnityEngine;

/*
The stats of one monster, owned by its MobAI (Server). The same stats as a player's (see CreatureSheet), with no equipment nor skills
	Built from the definition's MonsterStats with full bars. The current bars are saved with the MOB (EntityFileHandler)
	Maximums always come from the definition, so a monster that was rebalanced keeps its saved bars clamped to the new maximums
*/
public class MonsterSheet : CreatureSheet{
	private EntityDefinition definition;


	private MonsterSheet(EntityDefinition definition) : base(){
		this.definition = definition;
	}

	public static MonsterSheet Create(EntityDefinition definition){
		MonsterStats stats = definition.stats;
		MonsterSheet sheet = new MonsterSheet(definition);

		sheet.SetStrength(new Attribute((short)stats.strength));
		sheet.SetPrecision(new Attribute((short)stats.precision));
		sheet.SetVitality(new Attribute((short)stats.vitality));
		sheet.SetEvasion(new Attribute((short)stats.evasion));
		sheet.SetMagic(new Attribute((short)stats.magic));
		sheet.SetCharisma(new Attribute((short)stats.charisma));

		sheet.SetFireResistance(new Attribute((short)stats.fireResistance));
		sheet.SetColdResistance(new Attribute((short)stats.coldResistance));
		sheet.SetLightningResistance(new Attribute((short)stats.lightningResistance));
		sheet.SetPoisonResistance(new Attribute((short)stats.poisonResistance));
		sheet.SetCurseResistance(new Attribute((short)stats.curseResistance));
		sheet.SetSpeed(new Attribute((short)stats.speed));

		sheet.SetHealth(new DepletableAttribute(stats.maxHealth));
		sheet.SetMana(new DepletableAttribute(stats.maxMana));
		sheet.SetPower(new DepletableAttribute(stats.maxPower));
		sheet.SetSanity(new DepletableAttribute(stats.maxSanity));
		sheet.SetProtection(new DepletableAttribute(stats.maxProtection));
		sheet.SetPoise(new DepletableAttribute(stats.maxPoise));

		sheet.SetPhysicalDefense((ushort)stats.physicalDefense);
		sheet.SetMagicalDefense((ushort)stats.magicalDefense);
		sheet.SetDamageReductionMultiplier(stats.damageReductionMultiplier);
		sheet.SetHasBlood(stats.hasBlood);
		sheet.SetIsImortal(stats.isImmortal);

		return sheet;
	}

	public EntityDefinition GetDefinition(){return this.definition;}
	public string GetName(){return this.definition.name;}

	// Restores the current bars of a saved MOB
	public void LoadBars(MonsterBars bars){
		SetHealth(Restore(GetHealth(), bars.health));
		SetMana(Restore(GetMana(), bars.mana));
		SetPower(Restore(GetPower(), bars.power));
		SetSanity(Restore(GetSanity(), bars.sanity));
		SetProtection(Restore(GetProtection(), bars.protection));
		SetPoise(Restore(GetPoise(), bars.poise));
	}

	// The current bars, as saved
	public MonsterBars GetBars(){
		return new MonsterBars(GetHealth().GetCurrentValue(), GetMana().GetCurrentValue(), GetPower().GetCurrentValue(),
			GetSanity().GetCurrentValue(), GetProtection().GetCurrentValue(), GetPoise().GetCurrentValue());
	}

	private static DepletableAttribute Restore(DepletableAttribute bar, ushort current){
		return new DepletableAttribute((ushort)Mathf.Min(current, bar.GetMaximumValue()), bar.GetMaximumValue(), bar.GetZeroFlag());
	}
}
