using System;
using UnityEngine;

/*
The stats of a monster (the "stats" of a MOB EntityDefinition). Every MOB of the definition starts with a MonsterSheet built from these
	Attributes and resistances are base values, like a player's. speed is the Speed attribute: walking speed = 2 + speed/5 blocks per second
	health and poise are derived from vitality with the player formulas (SecondaryAttributeCalculator) unless the JSON gives them
	mana, power, sanity and protection are maximums, 0 when absent: monsters have no skills to derive them from
	damageReductionMultiplier is 1 and hasBlood is true when absent
	"Absent" means the key isn't in the JSON at all, so 0 can still be given on purpose
*/
[Serializable]
public class MonsterStats{
	public int strength;
	public int precision;
	public int vitality;
	public int evasion;
	public int magic;
	public int charisma;

	public int fireResistance;
	public int coldResistance;
	public int lightningResistance;
	public int poisonResistance;
	public int curseResistance;
	public int speed;

	public int health;
	public int poise;
	public int mana;
	public int power;
	public int sanity;
	public int protection;

	public int physicalDefense;
	public int magicalDefense;
	public float damageReductionMultiplier;

	public bool hasBlood;
	public bool isImmortal;

	// Maximums of the bars, after deriving the absent ones
	[NonSerialized] public ushort maxHealth;
	[NonSerialized] public ushort maxPoise;
	[NonSerialized] public ushort maxMana;
	[NonSerialized] public ushort maxPower;
	[NonSerialized] public ushort maxSanity;
	[NonSerialized] public ushort maxProtection;

	// Which keys the JSON had (JsonUtility can't tell an absent key from 0 or false)
	[NonSerialized] private bool hasHealth;
	[NonSerialized] private bool hasPoise;
	[NonSerialized] private bool hasDamageReduction;
	[NonSerialized] private bool hasBloodKey;


	// Called with the raw "stats" object, right after JsonUtility filled the fields
	public void ReadPresentKeys(string statsJson){
		this.hasHealth = PolymorphicJson.GetValue(statsJson, "health") != null;
		this.hasPoise = PolymorphicJson.GetValue(statsJson, "poise") != null;
		this.hasDamageReduction = PolymorphicJson.GetValue(statsJson, "damageReductionMultiplier") != null;
		this.hasBloodKey = PolymorphicJson.GetValue(statsJson, "hasBlood") != null;
	}

	public void PostDeserialize(EntityDefinition definition){
		string context = definition.name + ".stats";

		CheckAttribute(this.strength, "strength", context);
		CheckAttribute(this.precision, "precision", context);
		CheckAttribute(this.vitality, "vitality", context);
		CheckAttribute(this.evasion, "evasion", context);
		CheckAttribute(this.magic, "magic", context);
		CheckAttribute(this.charisma, "charisma", context);
		CheckAttribute(this.fireResistance, "fireResistance", context);
		CheckAttribute(this.coldResistance, "coldResistance", context);
		CheckAttribute(this.lightningResistance, "lightningResistance", context);
		CheckAttribute(this.poisonResistance, "poisonResistance", context);
		CheckAttribute(this.curseResistance, "curseResistance", context);
		CheckAttribute(this.speed, "speed", context);

		this.maxHealth = this.hasHealth ? ToBar(this.health, "health", context) : SecondaryAttributeCalculator.CalculateHealth((short)this.vitality);
		this.maxPoise = this.hasPoise ? ToBar(this.poise, "poise", context) : SecondaryAttributeCalculator.CalculatePoise((short)this.vitality);
		this.maxMana = ToBar(this.mana, "mana", context);
		this.maxPower = ToBar(this.power, "power", context);
		this.maxSanity = ToBar(this.sanity, "sanity", context);
		this.maxProtection = ToBar(this.protection, "protection", context);

		if(this.maxHealth == 0)
			throw new DeserializationErrorException($"[MonsterStats] {context}: health must be bigger than 0");

		ToBar(this.physicalDefense, "physicalDefense", context);
		ToBar(this.magicalDefense, "magicalDefense", context);

		if(!this.hasDamageReduction)
			this.damageReductionMultiplier = 1f;
		else if(this.damageReductionMultiplier < 0f)
			throw new DeserializationErrorException($"[MonsterStats] {context}: damageReductionMultiplier can't be negative");

		if(!this.hasBloodKey)
			this.hasBlood = true;
	}

	// Attributes are stored as shorts
	private static void CheckAttribute(int value, string name, string context){
		if(value < short.MinValue || value > short.MaxValue)
			throw new DeserializationErrorException($"[MonsterStats] {context}: {name} must be between {short.MinValue} and {short.MaxValue}");
	}

	// Bars and defenses are stored as ushorts
	private static ushort ToBar(int value, string name, string context){
		if(value < 0 || value > ushort.MaxValue)
			throw new DeserializationErrorException($"[MonsterStats] {context}: {name} must be between 0 and {ushort.MaxValue}");

		return (ushort)value;
	}
}
