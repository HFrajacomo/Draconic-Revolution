using System;

// The attacker's final value of an attribute (with equipment and effects), times multiplier, plus flat (type "Attribute")
[AIDoc("An attribute of the attacker's sheet × multiplier + flat. Every monster's basic melee is Strength × 2")]
[Serializable]
public class DT_Attribute : DamageTerm{
	[AIDoc("Attribute of the attacker's sheet"), AIEnum(typeof(AttributeName))]
	public string attribute;
	[AIDoc("Multiplies the attribute")]
	public float multiplier;
	[AIDoc("Added after the multiplier. Also used alone when the attacker has no sheet"), AIOptional]
	public float flat;

	[NonSerialized] private AttributeName attributeName;


	public override void PostDeserialize(string context){
		if(!Enum.TryParse(this.attribute, out this.attributeName) || !Enum.IsDefined(typeof(AttributeName), this.attributeName))
			throw new DeserializationErrorException($"[DT_Attribute] {context}: attribute {this.attribute} isn't an AttributeName");
	}

	public override float Evaluate(AbstractAI attacker, CreatureSheet sheet){
		if(sheet == null)
			return this.flat;

		return GetAttribute(sheet, this.attributeName) * this.multiplier + this.flat;
	}

	public override float Estimate(CreatureSheet sheet, BaseWeapon mainWeapon){
		return Evaluate(null, sheet);
	}

	// Final value of an attribute of a sheet
	public static int GetAttribute(CreatureSheet sheet, AttributeName name){
		switch(name){
			case AttributeName.STRENGTH:
				return sheet.GetStrength().GetFinal();
			case AttributeName.PRECISION:
				return sheet.GetPrecision().GetFinal();
			case AttributeName.VITALITY:
				return sheet.GetVitality().GetFinal();
			case AttributeName.EVASION:
				return sheet.GetEvasion().GetFinal();
			case AttributeName.MAGIC:
				return sheet.GetMagic().GetFinal();
			case AttributeName.CHARISMA:
				return sheet.GetCharisma().GetFinal();
			case AttributeName.FIRE_RESISTANCE:
				return sheet.GetFireResistance().GetFinal();
			case AttributeName.ICE_RESISTANCE:
				return sheet.GetColdResistance().GetFinal();
			case AttributeName.LIGHTNING_RESISTANCE:
				return sheet.GetLightningResistance().GetFinal();
			case AttributeName.POISON_RESISTANCE:
				return sheet.GetPoisonResistance().GetFinal();
			case AttributeName.CURSE_RESISTANCE:
				return sheet.GetCurseResistance().GetFinal();
			case AttributeName.SPEED:
				return sheet.GetSpeed().GetFinal();
			default:
				return 0;
		}
	}
}
